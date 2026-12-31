using Microsoft.AspNetCore.Http;
using NyanDesk.Server.Tls;

namespace NyanDesk.Server.Tests;

public sealed class TlsSettingsTests
{
    [Fact]
    public void ListenerPlanner_DefaultsToRedirectAndDualTracks()
    {
        IReadOnlyList<ServerListener> dual = ServerListenerPlanner.Plan(
            ["https://0.0.0.0:443", "https://0.0.0.0:8443"],
            Port80Policy.Redirect);
        Assert.Equal(3, dual.Count);
        ServerListener web = Assert.Single(dual, listener => listener.IsHttps && listener.Port == 443);
        Assert.Equal(ServerTlsTrack.Web, web.Track);
        ServerListener privateListener = Assert.Single(dual, listener => listener.IsHttps && listener.Port == 8443);
        Assert.Equal(ServerTlsTrack.Private, privateListener.Track);
        ServerListener redirect = Assert.Single(dual, listener => listener.IsPort80);
        Assert.Equal(80, redirect.Port);
        Assert.False(redirect.IsHttps);

        IReadOnlyList<ServerListener> off = ServerListenerPlanner.Plan(
            ["https://0.0.0.0:443"],
            Port80Policy.Off);
        Assert.DoesNotContain(off, listener => listener.IsPort80);
        Assert.Single(off);

        IReadOnlyList<ServerListener> stripped = ServerListenerPlanner.Plan(
            ["https://0.0.0.0:443", "http://0.0.0.0:80"],
            Port80Policy.Off);
        Assert.DoesNotContain(stripped, listener => listener.IsPort80);

        IReadOnlyList<ServerListener> ephemeral = ServerListenerPlanner.Plan(
            ["https://127.0.0.1:0"],
            Port80Policy.Redirect);
        ServerListener single = Assert.Single(ephemeral);
        Assert.True(single.IsHttps);
        Assert.Equal(ServerTlsTrack.Web, single.Track);
        Assert.False(single.IsPort80);
    }

    [Fact]
    public async Task Port80Gate_RedirectsOnlyAndNeverCallsBusinessPipeline()
    {
        using var temp = new TempDirectory();
        var options = ServerTestHost.CreateOptions(temp.Path);
        using var manager = new ServerTlsManager(options, enableTls: false);
        var middleware = new Port80GateMiddleware(_ =>
        {
            throw new InvalidOperationException("port-80 requests must not reach business endpoints.");
        }, manager);
        Assert.Equal(Port80Policy.Redirect, manager.Port80Policy);

        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("desk.example.com", 80);
        context.Request.Path = "/app/settings";
        context.Request.QueryString = new QueryString("?tab=connection");
        context.Connection.LocalPort = 80;

        await middleware.InvokeAsync(context);
        Assert.Equal(StatusCodes.Status301MovedPermanently, context.Response.StatusCode);
        Assert.Equal(
            "https://desk.example.com/app/settings?tab=connection",
            context.Response.Headers.Location.ToString());

        var ipv6 = new DefaultHttpContext();
        ipv6.Request.Scheme = "http";
        ipv6.Request.Host = new HostString("[::1]:80");
        ipv6.Request.Path = "/";
        ipv6.Connection.LocalPort = 80;
        await middleware.InvokeAsync(ipv6);
        Assert.Equal("https://[::1]/", ipv6.Response.Headers.Location.ToString());

        await manager.UpdatePort80PolicyAsync("off", "desk.example.com");
        Assert.Equal(Port80Policy.Off, manager.Port80Policy);
        var disabled = new DefaultHttpContext();
        disabled.Request.Scheme = "http";
        disabled.Request.Host = new HostString("desk.example.com", 80);
        disabled.Request.Path = "/app/";
        disabled.Connection.LocalPort = 80;
        await middleware.InvokeAsync(disabled);
        Assert.Equal(StatusCodes.Status404NotFound, disabled.Response.StatusCode);
        Assert.Empty(disabled.Response.Headers.Location.ToString());

        int called = 0;
        var passthrough = new Port80GateMiddleware(_ =>
        {
            called++;
            return Task.CompletedTask;
        }, manager);
        var normal = new DefaultHttpContext();
        normal.Request.Scheme = "https";
        normal.Connection.LocalPort = 443;
        await passthrough.InvokeAsync(normal);
        Assert.Equal(1, called);
    }

    [Fact]
    public async Task TlsSettingsStore_DefaultsAndReservedAcmeFields()
    {
        using var temp = new TempDirectory();
        var store = new ServerTlsSettingsStore(temp.Path);
        ServerTlsSettings defaults = store.Load();
        Assert.Equal(ServerTlsSettingsStore.ModeSelfSigned, defaults.CertificateMode);
        Assert.Equal(ServerTlsSettingsStore.Port80Redirect, defaults.Port80Policy);
        Assert.False(defaults.Acme.Enabled);
        Assert.Equal("http-01", defaults.Acme.Challenge);
        Assert.Empty(defaults.Acme.Domains);

        var custom = new ServerTlsSettings
        {
            CertificateMode = ServerTlsSettingsStore.ModePublicDomain,
            Port80Policy = ServerTlsSettingsStore.Port80Off,
            Acme = new AcmeReservedSettings
            {
                Enabled = true,
                Email = "ops@example.com",
                Domains = ["desk.example.com", " "],
                DirectoryUrl = "https://acme.example/directory",
            },
        };
        await store.SaveAsync(custom);
        ServerTlsSettings reloaded = store.Load();
        Assert.Equal(ServerTlsSettingsStore.ModePublicDomain, reloaded.CertificateMode);
        Assert.Equal(ServerTlsSettingsStore.Port80Off, reloaded.Port80Policy);
        Assert.False(reloaded.Acme.Enabled);
        Assert.Equal("ops@example.com", reloaded.Acme.Email);
        Assert.Equal(["desk.example.com"], reloaded.Acme.Domains);
        Assert.Equal("https://acme.example/directory", reloaded.Acme.DirectoryUrl);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(store.FilePath));
        }
    }
}
