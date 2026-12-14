using NyanDesk.Protocol;

namespace NyanDesk.Server.Http;

/// <summary>
/// Builds the uniform error envelopes of the control-plane slice. Authentication
/// failures always collapse into code 1012 so callers cannot distinguish a
/// missing device from a wrong key or a stale timestamp.
/// </summary>
public static class ApiErrors
{
    /// <summary>401 with error code 1012.</summary>
    public static IResult AuthenticationFailed() =>
        Create(StatusCodes.Status401Unauthorized, ProtocolErrorCode.AuthFailed, "authentication failed");

    /// <summary>429 with error code 1003.</summary>
    public static IResult RateLimited() =>
        Create(StatusCodes.Status429TooManyRequests, ProtocolErrorCode.RateLimited, "too many attempts");

    /// <summary>409 with error code 1001 for a device code owned by another key.</summary>
    public static IResult DeviceCodeCollision() =>
        Create(StatusCodes.Status409Conflict, ProtocolErrorCode.InvalidCode, "device code collision");

    /// <summary>400 with error code 1016 for an unusable request body.</summary>
    public static IResult InvalidRequest(string message) =>
        Create(StatusCodes.Status400BadRequest, ProtocolErrorCode.Internal, message);

    private static IResult Create(int statusCode, ProtocolErrorCode code, string message) =>
        Results.Json(
            new ErrorEnvelope(new ErrorBody((int)code, message)),
            ApiJson.Options,
            statusCode: statusCode);
}
