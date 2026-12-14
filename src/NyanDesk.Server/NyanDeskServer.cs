using NyanDesk.Protocol;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Signal;

namespace NyanDesk.Server;

/// <summary>
/// Composition root for the control-plane server. <see cref="Build"/> is public so
/// tests can host the server in-process, bind to <c>127.0.0.1:0</c> and read the
/// assigned port from <c>app.Urls</c> after <c>StartAsync</c>.
/// </summary>
public static class NyanDeskServer
{
    /// <summary>Creates a configured but not started <see cref="WebApplication"/>.</summary>
    public static WebApplication Build(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Urls.Count == 0)
        {
            throw new ArgumentException("At least one listen URL is required.", nameof(options));
        }

        ServerDataLayout.EnsureDirectory(options.DataDirectory);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(NyanDeskServer).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.WebHost.UseUrls([.. options.Urls]);
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<AdminKeyStore>();
        builder.Services.AddSingleton(static provider => new DeviceRegistry(
            ServerDataLayout.GetDevicesFilePath(provider.GetRequiredService<ServerOptions>().DataDirectory),
            provider.GetRequiredService<ILogger<DeviceRegistry>>()));
        builder.Services.AddSingleton<TokenStore>();
        builder.Services.AddSingleton<FailureRateLimiter>();
        builder.Services.AddHostedService<ServerKeyBootstrapService>();

        WebApplication app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });

        app.MapGet(DeviceEndpoints.HealthPath, DeviceEndpoints.Health);
        app.MapPost(DeviceEndpoints.RegisterPath, DeviceEndpoints.RegisterAsync);
        app.MapPost(DeviceEndpoints.ServerKeyPath, DeviceEndpoints.AuthenticateAsync);
        app.Map(ProtocolConstants.SignalPath, SignalEndpoint.HandleAsync);

        return app;
    }
}
