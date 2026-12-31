using System.Text.Json;
using System.Text.Json.Serialization;
using NyanDesk.Core.Certificates;

namespace NyanDesk.Server.Tls;

/// <summary>Policy applied to the plain HTTP listener on port 80.</summary>
public enum Port80Policy
{
    /// <summary>Only answer with a 301 redirect to HTTPS on port 443; no business endpoints.</summary>
    Redirect,
    /// <summary>Do not listen on port 80 (a runtime toggle stops answering immediately).</summary>
    Off,
}

/// <summary>Reserved ACME configuration fields; automatic issuance is not implemented in this slice.</summary>
public sealed record AcmeReservedSettings
{
    /// <summary>Reserved switch; must stay false until ACME issuance is implemented.</summary>
    public bool Enabled { get; init; }

    /// <summary>Reserved ACME account contact email.</summary>
    public string? Email { get; init; }

    /// <summary>Reserved list of domains for ACME issuance.</summary>
    public IReadOnlyList<string> Domains { get; init; } = [];

    /// <summary>Reserved ACME directory URL.</summary>
    public string? DirectoryUrl { get; init; }

    /// <summary>Reserved challenge type; HTTP-01 is the only documented placeholder.</summary>
    public string? Challenge { get; init; } = "http-01";
}

/// <summary>Persisted server TLS and port-80 settings under <c>&lt;data&gt;/tls-settings.json</c>.</summary>
public sealed class ServerTlsSettings
{
    /// <summary>Certificate track code: <c>self_signed</c>, <c>public_ip</c> or <c>public_domain</c>.</summary>
    public string CertificateMode { get; set; } = ServerTlsSettingsStore.ModeSelfSigned;

    /// <summary>Port 80 policy code: <c>redirect</c> or <c>off</c>.</summary>
    public string Port80Policy { get; set; } = ServerTlsSettingsStore.Port80Redirect;

    /// <summary>Reserved ACME fields stored for future automatic issuance.</summary>
    public AcmeReservedSettings Acme { get; set; } = new();
}

/// <summary>Loads and saves <see cref="ServerTlsSettings"/> with 0600 permissions.</summary>
public sealed class ServerTlsSettingsStore
{
    /// <summary>File name below the server data directory.</summary>
    public const string FileName = "tls-settings.json";

    /// <summary>Mode code for the local self-signed certificate.</summary>
    public const string ModeSelfSigned = "self_signed";

    /// <summary>Mode code for an imported public certificate covering an IP address.</summary>
    public const string ModePublicIp = "public_ip";

    /// <summary>Mode code for an imported public certificate covering a domain.</summary>
    public const string ModePublicDomain = "public_domain";

    /// <summary>Port 80 policy code: redirect only.</summary>
    public const string Port80Redirect = "redirect";

    /// <summary>Port 80 policy code: disabled.</summary>
    public const string Port80Off = "off";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly string _path;

    /// <summary>Creates a store rooted at <paramref name="dataDirectory"/>.</summary>
    public ServerTlsSettingsStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _path = Path.Combine(Path.GetFullPath(dataDirectory), FileName);
    }

    /// <summary>Full path of the settings file.</summary>
    public string FilePath => _path;

    /// <summary>Loads settings, falling back to defaults when the file is absent or invalid.</summary>
    public ServerTlsSettings Load()
    {
        if (!File.Exists(_path))
        {
            return new ServerTlsSettings();
        }

        try
        {
            ServerTlsSettings? loaded = JsonSerializer.Deserialize<ServerTlsSettings>(
                File.ReadAllBytes(_path),
                JsonOptions);
            if (loaded is null)
            {
                return new ServerTlsSettings();
            }

            return Normalize(loaded);
        }
        catch (JsonException)
        {
            return new ServerTlsSettings();
        }
        catch (IOException)
        {
            return new ServerTlsSettings();
        }
        catch (UnauthorizedAccessException)
        {
            return new ServerTlsSettings();
        }
    }

    /// <summary>Persists settings atomically with 0600 permissions.</summary>
    public async Task SaveAsync(ServerTlsSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ServerTlsSettings normalized = Normalize(settings);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(normalized, JsonOptions);
        await ServerDataLayout.WriteFileAtomicAsync(_path, payload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Normalizes unknown mode/policy codes back to safe defaults.</summary>
    public static ServerTlsSettings Normalize(ServerTlsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var acme = settings.Acme ?? new AcmeReservedSettings();
        return new ServerTlsSettings
        {
            CertificateMode = ToCode(ParseMode(settings.CertificateMode)),
            Port80Policy = ToCode(ParsePort80Policy(settings.Port80Policy)),
            Acme = new AcmeReservedSettings
            {
                Enabled = false,
                Email = acme.Email,
                Domains = [.. (acme.Domains ?? []).Where(static domain => !string.IsNullOrWhiteSpace(domain))],
                DirectoryUrl = acme.DirectoryUrl,
                Challenge = string.IsNullOrWhiteSpace(acme.Challenge) ? "http-01" : acme.Challenge,
            },
        };
    }

    /// <summary>Parses a persisted mode code.</summary>
    public static ServerCertificateKind ParseMode(string? value) => value switch
    {
        ModePublicIp => ServerCertificateKind.PublicIp,
        ModePublicDomain => ServerCertificateKind.PublicDomain,
        _ => ServerCertificateKind.SelfSigned,
    };

    /// <summary>Converts a certificate kind to its persisted code.</summary>
    public static string ToCode(ServerCertificateKind kind) => kind switch
    {
        ServerCertificateKind.PublicIp => ModePublicIp,
        ServerCertificateKind.PublicDomain => ModePublicDomain,
        _ => ModeSelfSigned,
    };

    /// <summary>Parses a persisted port-80 policy code.</summary>
    public static Port80Policy ParsePort80Policy(string? value) =>
        string.Equals(value, Port80Off, StringComparison.OrdinalIgnoreCase)
            ? Port80Policy.Off
            : Port80Policy.Redirect;

    /// <summary>Converts a port-80 policy to its persisted code.</summary>
    public static string ToCode(Port80Policy policy) =>
        policy == Port80Policy.Off ? Port80Off : Port80Redirect;

    /// <summary>Copies settings so rollback never mutates the active snapshot.</summary>
    public static ServerTlsSettings Clone(ServerTlsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ServerTlsSettings
        {
            CertificateMode = settings.CertificateMode,
            Port80Policy = settings.Port80Policy,
            Acme = new AcmeReservedSettings
            {
                Enabled = settings.Acme.Enabled,
                Email = settings.Acme.Email,
                Domains = [.. settings.Acme.Domains],
                DirectoryUrl = settings.Acme.DirectoryUrl,
                Challenge = settings.Acme.Challenge,
            },
        };
    }
}
