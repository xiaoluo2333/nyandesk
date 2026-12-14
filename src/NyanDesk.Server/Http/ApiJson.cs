using System.Text.Json;
using System.Text.Json.Serialization;

namespace NyanDesk.Server.Http;

/// <summary>Uniform HTTP error body defined by the control-plane slice.</summary>
/// <param name="Code">Numeric <c>ProtocolErrorCode</c>.</param>
/// <param name="Message">Short human-readable message; never carries diagnostics.</param>
/// <param name="DiagnosticId">Optional correlation id, omitted when absent.</param>
public sealed record ErrorBody(int Code, string Message, string? DiagnosticId = null);

/// <summary>Envelope for <see cref="ErrorBody"/>.</summary>
/// <param name="Error">The error payload.</param>
public sealed record ErrorEnvelope(ErrorBody Error);

/// <summary>Shared JSON options for control API requests and responses.</summary>
public static class ApiJson
{
    /// <summary>Web-default (camelCase) options that omit null members.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 8,
    };

    /// <summary>Deserializes a request body, returning <c>null</c> when it is malformed.</summary>
    public static T? TryDeserialize<T>(ReadOnlySpan<byte> body)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
