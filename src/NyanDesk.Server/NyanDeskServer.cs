using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using NyanDesk.Protocol;
using NyanDesk.Protocol.Transport;
using NyanDesk.Server.Admin;
using NyanDesk.Server.Auth;
using NyanDesk.Server.Crypto;
using NyanDesk.Server.Data;
using NyanDesk.Server.Devices;
using NyanDesk.Server.Endpoints;
using NyanDesk.Server.Logging;
using NyanDesk.Server.Relay;
using NyanDesk.Server.Sessions;
using NyanDesk.Server.Signal;
using NyanDesk.Server.Storage;
using NyanDesk.Server.Tls;
using NyanDesk.Server.Web;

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

        var serverLogHub = new AdminServerLogHub();
        var serverLogFile = new ServerLogFile(
            ServerDataLayout.GetServerLogFilePath(options.DataDirectory),
            serverLogHub);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ApplicationName = typeof(NyanDeskServer).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });

        bool usesHttps = options.Urls.Any(static url =>
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        var tlsManager = new ServerTlsManager(options, usesHttps);
        IReadOnlyList<ServerListener> listeners = ServerListenerPlanner.Plan(
            options.Urls,
            tlsManager.Port80Policy);
        tlsManager.SetPort80Listening(listeners.Any(static listener => listener.IsPort80));

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            foreach (ServerListener listener in listeners)
            {
                IPAddress address = ServerListenerPlanner.ResolveBindAddress(listener.Host);
                kestrel.Listen(address, listener.Port, listenOptions =>
                {
                    if (!listener.IsHttps)
                    {
                        return;
                    }

                    ServerTlsTrack track = listener.Track;
                    X509Certificate2 initialCertificate = track == ServerTlsTrack.Web
                        ? tlsManager.GetWebServerCertificate()
                        : tlsManager.GetPrivateServerCertificate();
                    listenOptions.UseHttps(https =>
                    {
                        https.ServerCertificate = initialCertificate;
                        https.SslProtocols = SslProtocols.Tls13;
                        https.OnAuthenticate = (_, sslOptions) =>
                        {
                            sslOptions.ServerCertificate = null;
                            sslOptions.ServerCertificateContext = track == ServerTlsTrack.Web
                                ? tlsManager.GetWebCertificateContext()
                                : tlsManager.GetPrivateCertificateContext();
                        };
                    });
                });
            }
        });

        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddProvider(new ServerLogLoggerProvider(serverLogFile));

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(tlsManager);
        builder.Services.AddSingleton<AdminKeyStore>();

        StorageOptions storage = options.Storage;
        if (storage.UsesPostgres)
        {
            string connectionString = storage.PostgresConnectionString!;
            builder.Services.AddSingleton(_ => new PostgresStorage(connectionString));
            builder.Services.AddSingleton<PostgresMigrator>();
            builder.Services.AddHostedService<PostgresInitializationService>();
            builder.Services.AddSingleton<IDeviceStore>(static provider => new PostgresDeviceStore(
                provider.GetRequiredService<PostgresStorage>().DataSource,
                provider.GetRequiredService<ILogger<PostgresDeviceStore>>()));
            builder.Services.AddSingleton<IAuditStore>(static provider =>
                new PostgresAuditStore(provider.GetRequiredService<PostgresStorage>().DataSource));
        }
        else
        {
            builder.Services.AddSingleton(static provider => new DeviceRegistry(
                ServerDataLayout.GetDevicesFilePath(provider.GetRequiredService<ServerOptions>().DataDirectory),
                provider.GetRequiredService<ILogger<DeviceRegistry>>()));
            builder.Services.AddSingleton<IDeviceStore>(static provider =>
                provider.GetRequiredService<DeviceRegistry>());
            builder.Services.AddSingleton<IAuditStore>(static provider => new JsonAuditStore(
                ServerDataLayout.GetAuditFilePath(provider.GetRequiredService<ServerOptions>().DataDirectory)));
        }

        builder.Services.AddSingleton<AdminEntry>();
        builder.Services.AddSingleton<AdminSessionStore>();
        builder.Services.AddSingleton(serverLogHub);
        builder.Services.AddSingleton(serverLogFile);
        builder.Services.AddSingleton<AuditLog>();
        builder.Services.AddSingleton<TokenStore>();
        builder.Services.AddSingleton<FailureRateLimiter>();
        builder.Services.AddSingleton<SessionStore>();
        builder.Services.AddSingleton<SessionTokenStore>();
        builder.Services.AddSingleton<RelayTokenStore>();
        builder.Services.AddSingleton<RelayHub>();
        builder.Services.AddSingleton<DataChannelHub>();
        builder.Services.AddSingleton<SignalHub>();
        builder.Services.AddSingleton<WebSessionStore>();
        builder.Services.AddSingleton<WebKernelCatalog>();
        builder.Services.AddHostedService<ServerKeyBootstrapService>();
        builder.Services.AddHostedService<AdminEntryAnnouncementService>();

        WebApplication app = builder.Build();
        app.Lifetime.ApplicationStopped.Register(tlsManager.Dispose);
        if (usesHttps)
        {
            ServerTlsStatusView tlsStatus = tlsManager.GetStatus(Environment.MachineName);
            app.Logger.LogInformation(
                "TLS 1.3 enabled: mode {Mode}; server certificate SHA-256 {ServerFingerprint}; CA SHA-256 {CaFingerprint}; port80 policy {Port80Policy} (listening={Port80Listening}).",
                tlsStatus.Mode,
                tlsStatus.Certificate?.ServerFingerprint ?? "-",
                tlsStatus.PrivateCaFingerprint ?? "-",
                tlsStatus.Port80Policy,
                tlsStatus.Port80Listening);
            if (!string.IsNullOrEmpty(tlsStatus.LastError))
            {
                app.Logger.LogWarning("TLS fallback: {Error}", tlsStatus.LastError);
            }
        }

        AdminEntry adminEntry = app.Services.GetRequiredService<AdminEntry>();
        app.UseMiddleware<Port80GateMiddleware>();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        AdminEndpoints.Configure(app, options, adminEntry);
        WebEndpoints.Configure(app, options);

        QuicSupportInfo quic = QuicSupport.Current;
        app.Logger.LogInformation(
            quic.IsSupported
                ? "QUIC is available ({Reason}); the WebSocket data plane remains the default."
                : "QUIC is unavailable ({Reason}); using the WebSocket data plane.",
            quic.Reason);

        app.MapGet(DeviceEndpoints.HealthPath, DeviceEndpoints.Health);
        app.MapPost(DeviceEndpoints.RegisterPath, DeviceEndpoints.RegisterAsync);
        app.MapPost(DeviceEndpoints.ServerKeyPath, DeviceEndpoints.AuthenticateAsync);
        app.Map(ProtocolConstants.SignalPath, SignalEndpoint.HandleAsync);

        app.MapPost(SessionEndpoints.SessionsPath, SessionEndpoints.CreateAsync);
        app.MapGet(SessionEndpoints.SessionsPath + "/{sessionId}", SessionEndpoints.Get);
        app.MapPost(
            SessionEndpoints.SessionsPath + "/{sessionId}" + SessionEndpoints.ApproveSuffix,
            SessionEndpoints.ApproveAsync);
        app.MapPost(
            SessionEndpoints.SessionsPath + "/{sessionId}" + SessionEndpoints.CandidatesSuffix,
            SessionEndpoints.AddCandidates);
        app.MapGet(
            SessionEndpoints.SessionsPath + "/{sessionId}" + SessionEndpoints.IceSuffix,
            SessionEndpoints.GetIce);
        app.MapPost(
            SessionEndpoints.SessionsPath + "/{sessionId}" + SessionEndpoints.CloseSuffix,
            SessionEndpoints.CloseAsync);
        app.MapPost(SessionEndpoints.RelayTokenPath, SessionEndpoints.IssueRelayToken);
        app.Map(RelayEndpoint.Path, RelayEndpoint.HandleAsync);
        app.Map(DataEndpoint.Path, DataEndpoint.HandleAsync);
        AdminEndpoints.Map(app, options, adminEntry);
        WebEndpoints.Map(app, options);
        TlsSettingsEndpoints.Map(app);
        TlsControlEndpoints.Map(app);
        CertificateEndpoints.Map(app, options);

        return app;
    }
}
