using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Core.Storage;
using NyanDesk.Ipc;

namespace NyanDesk.Service;

/// <summary>
/// Entry point for the NyanDesk service host. Runs as a Windows service on
/// Windows and as a systemd-managed console host on Linux; diagnostics are
/// available on both.
/// </summary>
public static class Program
{
    /// <summary>SCM service name.</summary>
    public const string ServiceName = "NyanDesk";

    /// <summary>Runs the service or a diagnostic command.</summary>
    public static async Task<int> Main(string[] args)
    {
        ServiceOptions options;
        try
        {
            options = ServiceOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            PrintUsage();
            return 2;
        }

        if (options.ShowHelp)
        {
            PrintUsage();
            return 0;
        }

        if (options.PrintIdentity)
        {
            return await PrintIdentityAsync(options).ConfigureAwait(false);
        }

        if (options.QueryIdentity)
        {
            return await QueryIdentityAsync().ConfigureAwait(false);
        }

        if (options.QueryServerLogin)
        {
            return await QueryServerLoginAsync().ConfigureAwait(false);
        }

        return await RunServiceAsync(options).ConfigureAwait(false);
    }

    private static async Task<int> QueryServerLoginAsync()
    {
        try
        {
            await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(
                IpcServerEndpoint.Resolve(),
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            ServerLoginStatePayload state = await client.GetServerLoginStateAsync().ConfigureAwait(false);

            Console.WriteLine("loggedIn=" + (state.IsLoggedIn ? "true" : "false"));
            Console.WriteLine("server=" + (state.ServerUrl ?? string.Empty));
            Console.WriteLine("serverHost=" + (state.ServerHost ?? string.Empty));
            Console.WriteLine("keyMasked=" + (state.KeyMasked ?? string.Empty));
            Console.WriteLine("keyFingerprint=" + (state.KeyFingerprint ?? string.Empty));
            Console.WriteLine(
                "loggedInAt=" + (state.LoggedInAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty));
            Console.WriteLine("deviceFingerprint=" + state.DeviceFingerprint);
            return 0;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException
            or IpcRemoteException or IpcProtocolException)
        {
            Console.Error.WriteLine("The local service is not reachable or has no server login state.");
            return 5;
        }
    }

    private static async Task<int> QueryIdentityAsync()
    {
        try
        {
            await using IpcClientConnection client = await IpcClientConnection.ConnectAsync(
                IpcServerEndpoint.Resolve(),
                TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            IdentityResultPayload identity = await client.GetIdentityAsync().ConfigureAwait(false);
            DeviceCode code = DeviceCode.Parse(identity.DeviceCode);

            Console.WriteLine("deviceCode=" + code.ToDisplayString());
            Console.WriteLine("deviceCodeCompact=" + identity.DeviceCode);
            Console.WriteLine("publicKey=" + identity.PublicKey);
            Console.WriteLine("fingerprint=" + identity.Fingerprint);
            Console.WriteLine(
                "collisionCounter=" + identity.CollisionCounter.ToString(CultureInfo.InvariantCulture));
            return 0;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException
            or IpcRemoteException or IpcProtocolException)
        {
            Console.Error.WriteLine("The local service is not reachable or has no identity.");
            return 5;
        }
    }

    private static async Task<int> PrintIdentityAsync(ServiceOptions options)
    {
        string root = options.DataRoot ?? ServiceDataLayout.DefaultRoot;
        try
        {
            ServiceDataLayout.EnsureDataDirectory(root);
            using FileMasterKeyProvider? keyProvider = CreateKeyProvider(root);
            IDeviceIdentityStore store = SecretStoreFactory.CreateDeviceIdentityStore(root, keyProvider);
            using var identityService = new DeviceIdentityService(store);
            DeviceIdentityInfo info = await identityService.GetOrCreateAsync().ConfigureAwait(false);

            Console.WriteLine("deviceCode=" + info.DeviceCodeDisplay);
            Console.WriteLine("deviceCodeCompact=" + info.DeviceCodeCompact);
            Console.WriteLine("publicKey=" + info.PublicKeyBase64);
            Console.WriteLine("fingerprint=" + info.FingerprintHex);
            Console.WriteLine(
                "collisionCounter=" + info.CollisionCounter.ToString(CultureInfo.InvariantCulture));
            return 0;
        }
        catch (DeviceIdentityStoreException)
        {
            Console.Error.WriteLine("Device identity is unavailable.");
            return 3;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Access to the data directory was denied.");
            return 4;
        }
    }

    private static async Task<int> RunServiceAsync(ServiceOptions options)
    {
        string root = options.DataRoot ?? ServiceDataLayout.DefaultRoot;
        try
        {
            ServiceDataLayout.EnsureDataDirectory(root);
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Unable to create or protect the data directory. Run with sufficient privileges.");
            return 4;
        }

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = [],
            ContentRootPath = AppContext.BaseDirectory,
        });

        if (OperatingSystem.IsWindows())
        {
            builder.Services.AddWindowsService(serviceOptions => serviceOptions.ServiceName = ServiceName);
        }

        builder.Logging.SetMinimumLevel(LogLevel.Information);

        RegisterSecretStores(builder.Services, root);
        builder.Services.AddSingleton<DeviceIdentityService>();
        builder.Services.AddSingleton<ServerLoginService>();
        builder.Services.AddSingleton(serviceProvider => new ServiceServerTlsClient(
            root,
            serviceProvider.GetRequiredService<ServerLoginService>()));
        builder.Services.AddSingleton<IIpcRequestHandler, ServiceIpcHandler>();
        builder.Services.AddSingleton(serviceProvider =>
        {
            var handler = serviceProvider.GetRequiredService<IIpcRequestHandler>();
            var logger = serviceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("NyanDesk.Ipc");
            return new IpcServer(
                IpcServerEndpoint.Resolve(),
                handler,
                message => logger.LogDebug("IPC event {IpcEvent}", message));
        });
        builder.Services.AddHostedService<IpcServerHostedService>();

        using IHost host = builder.Build();
        await host.RunAsync().ConfigureAwait(false);
        return 0;
    }

    private static void RegisterSecretStores(IServiceCollection services, string root)
    {
        if (OperatingSystem.IsWindows())
        {
            services.AddSingleton(_ => SecretStoreFactory.CreateDeviceIdentityStore(root));
            services.AddSingleton(_ => SecretStoreFactory.CreateServerLoginStateStore(root));
            return;
        }

        services.AddSingleton<IEncryptionKeyProvider>(
            _ => new FileMasterKeyProvider(ServiceDataLayout.GetMasterKeyFilePath(root)));
        services.AddSingleton(serviceProvider =>
        {
            var keyProvider = serviceProvider.GetRequiredService<IEncryptionKeyProvider>();
            return SecretStoreFactory.CreateDeviceIdentityStore(root, keyProvider);
        });
        services.AddSingleton(serviceProvider =>
        {
            var keyProvider = serviceProvider.GetRequiredService<IEncryptionKeyProvider>();
            return SecretStoreFactory.CreateServerLoginStateStore(root, keyProvider);
        });
    }

    private static FileMasterKeyProvider? CreateKeyProvider(string root) =>
        OperatingSystem.IsWindows()
            ? null
            : new FileMasterKeyProvider(ServiceDataLayout.GetMasterKeyFilePath(root));

    private static void PrintUsage()
    {
        Console.WriteLine("NyanDesk.Service");
        Console.WriteLine("用法:");
        Console.WriteLine("  NyanDesk.Service                              作为系统服务运行（Windows SCM / systemd）");
        Console.WriteLine("  NyanDesk.Service --console                    以控制台模式运行（本机调试）");
        Console.WriteLine("  NyanDesk.Service --print-identity [--data-dir <路径>]");
        Console.WriteLine("  NyanDesk.Service --query-identity             查询已运行服务的设备码");
        Console.WriteLine("  NyanDesk.Service --query-server-login         查询服务器密钥登录状态（密钥仅显示掩码）");
        Console.WriteLine("  NyanDesk.Service --help");
        Console.WriteLine(
            OperatingSystem.IsWindows()
                ? "说明: 设备私钥与服务器密钥以 DPAPI 加密保存；设备码是公开标识。"
                : "说明: 设备私钥与服务器密钥以 AES-256-GCM 加密保存，主密钥位于 <数据目录>/secrets/master.key。");
    }

    private sealed class ServiceOptions
    {
        public string? DataRoot { get; private init; }

        public bool PrintIdentity { get; private init; }

        public bool QueryIdentity { get; private init; }

        public bool QueryServerLogin { get; private init; }

        public bool ShowHelp { get; private init; }

        public static ServiceOptions Parse(string[] args)
        {
            string? dataRoot = null;
            bool printIdentity = false;
            bool queryIdentity = false;
            bool queryServerLogin = false;
            bool showHelp = false;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                switch (arg)
                {
                    case "--data-dir":
                        if (i + 1 >= args.Length)
                        {
                            throw new ArgumentException("--data-dir 需要一个路径参数。");
                        }

                        dataRoot = Path.GetFullPath(args[++i]);
                        break;

                    case "--print-identity":
                        printIdentity = true;
                        break;

                    case "--query-identity":
                        queryIdentity = true;
                        break;

                    case "--query-server-login":
                        queryServerLogin = true;
                        break;

                    case "--console":
                        break;

                    case "--help":
                    case "-h":
                        showHelp = true;
                        break;

                    default:
                        throw new ArgumentException($"未知参数: {arg}");
                }
            }

            return new ServiceOptions
            {
                DataRoot = dataRoot,
                PrintIdentity = printIdentity,
                QueryIdentity = queryIdentity,
                QueryServerLogin = queryServerLogin,
                ShowHelp = showHelp,
            };
        }
    }
}
