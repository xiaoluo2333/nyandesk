using NyanDesk.Core.Devices;
using NyanDesk.Core.Servers;
using NyanDesk.Ipc;

namespace NyanDesk.Service;

/// <summary>Maps Core identity and server-login state to the IPC contract.</summary>
public sealed class ServiceIpcHandler : IIpcRequestHandler
{
    private readonly DeviceIdentityService _identityService;
    private readonly ServerLoginService _loginService;
    private readonly ServiceServerTlsClient _serverTlsClient;

    public ServiceIpcHandler(
        DeviceIdentityService identityService,
        ServerLoginService loginService,
        ServiceServerTlsClient serverTlsClient)
    {
        ArgumentNullException.ThrowIfNull(identityService);
        ArgumentNullException.ThrowIfNull(loginService);
        ArgumentNullException.ThrowIfNull(serverTlsClient);
        _identityService = identityService;
        _loginService = loginService;
        _serverTlsClient = serverTlsClient;
    }

    /// <inheritdoc />
    public async ValueTask<IdentityResultPayload> GetIdentityAsync(CancellationToken cancellationToken)
    {
        DeviceIdentityInfo info = await _identityService.GetOrCreateAsync(cancellationToken).ConfigureAwait(false);
        return new IdentityResultPayload(
            info.DeviceCodeCompact,
            info.PublicKeyBase64,
            info.FingerprintHex,
            info.CollisionCounter);
    }

    /// <inheritdoc />
    public async ValueTask<ServerLoginStatePayload> GetServerLoginStateAsync(CancellationToken cancellationToken)
    {
        try
        {
            ServerLoginState state = await _loginService.GetStateAsync(cancellationToken).ConfigureAwait(false);
            return ToPayload(state);
        }
        catch (ServerLoginException ex)
        {
            throw MapError(ex);
        }
    }

    /// <inheritdoc />
    public async ValueTask<ServerLoginStatePayload> ServerKeyLoginAsync(
        ServerLoginRequestPayload request,
        CancellationToken cancellationToken)
    {
        try
        {
            ServerLoginState state = await _loginService.LoginAsync(
                new ServerLoginRequest(request.ServerUrl, request.ServerKey),
                cancellationToken).ConfigureAwait(false);
            return ToPayload(state);
        }
        catch (ServerLoginException ex)
        {
            throw MapError(ex);
        }
    }

    /// <inheritdoc />
    public async ValueTask<ServerLoginStatePayload> ServerLogoutAsync(CancellationToken cancellationToken)
    {
        try
        {
            ServerLoginState state = await _loginService.LogoutAsync(cancellationToken).ConfigureAwait(false);
            return ToPayload(state);
        }
        catch (ServerLoginException ex)
        {
            throw MapError(ex);
        }
    }

    /// <inheritdoc />
    public ValueTask<ServerTlsResultPayload> ServerTlsAsync(
        ServerTlsRequestPayload request,
        CancellationToken cancellationToken) =>
        new(_serverTlsClient.ExecuteAsync(request, cancellationToken));

    private static ServerLoginStatePayload ToPayload(ServerLoginState state) =>
        new(
            state.IsLoggedIn,
            state.ServerUrl,
            state.ServerHost,
            state.KeyMasked,
            state.KeyFingerprintHex,
            state.LoggedInAtUtc,
            state.DeviceFingerprintHex);

    private static IpcRemoteException MapError(ServerLoginException ex) =>
        new(
            ex.Error switch
            {
                ServerLoginError.InvalidServerUrl => IpcErrorCodes.ServerUrlInvalid,
                ServerLoginError.InvalidServerKey => IpcErrorCodes.ServerKeyInvalid,
                ServerLoginError.IdentityUnavailable => IpcErrorCodes.IdentityUnavailable,
                ServerLoginError.NotLoggedIn => IpcErrorCodes.ServerLoginUnavailable,
                _ => IpcErrorCodes.ServerLoginUnavailable,
            },
            ex.Message);
}
