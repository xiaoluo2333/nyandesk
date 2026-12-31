using NyanDesk.Protocol.Input;

namespace NyanDesk.Kernel.Input;

/// <summary>Result of ordered input backend probing.</summary>
public sealed record InputBackendSelection(
    bool HasBackend,
    InputBackendProbe? Selected,
    IReadOnlyList<InputBackendProbe> Probes,
    InputFailureReason FailureReason,
    string? FailureDetail)
{
    /// <summary>Status label shown in diagnostics.</summary>
    public string StatusLabel => HasBackend ? "输入可用" : "输入不可用";

    /// <summary>Explicit reason text for degraded states.</summary>
    public string? StatusDetail => HasBackend ? Selected?.Detail : FailureDetail ?? InputReasonText.Describe(FailureReason);
}

/// <summary>Probes input injection backends in order and selects the first available one.</summary>
public static class InputBackendSelector
{
    /// <summary>Runs every probe, converts exceptions to explicit reasons, and selects in list order.</summary>
    public static InputBackendSelection Select(IEnumerable<IInputInjectionBackend> backends)
    {
        ArgumentNullException.ThrowIfNull(backends);

        var probes = new List<InputBackendProbe>();
        InputBackendProbe? selected = null;

        foreach (IInputInjectionBackend backend in backends)
        {
            InputBackendProbe probe = ProbeSafely(backend);
            probes.Add(probe);
            if (selected is null && probe.Available)
            {
                selected = probe;
            }
        }

        if (selected is not null)
        {
            return new InputBackendSelection(true, selected, probes, InputFailureReason.None, null);
        }

        InputFailureReason reason = probes.Count == 0
            ? InputFailureReason.InitializationFailed
            : probes.FirstOrDefault(static probe => probe.Reason != InputFailureReason.None)?.Reason
                ?? InputFailureReason.InitializationFailed;
        string detail = probes.Count == 0
            ? "未配置任何输入后端"
            : string.Join(
                "；",
                probes.Select(static probe =>
                {
                    string reasonText = !string.IsNullOrWhiteSpace(probe.Detail)
                        ? probe.Detail
                        : InputReasonText.Describe(probe.Reason);
                    return $"{probe.Label}：{reasonText}";
                }));
        return new InputBackendSelection(false, null, probes, reason, detail);
    }

    /// <summary>Injects events through the selected backend, converting missing backends or exceptions to results.</summary>
    public static InputInjectionResult Inject(
        InputBackendSelection selection,
        IEnumerable<IInputInjectionBackend> backends,
        IReadOnlyList<InputEvent> events,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(backends);
        ArgumentNullException.ThrowIfNull(events);

        if (!selection.HasBackend || selection.Selected is null)
        {
            return InputInjectionResult.Failed(
                selection.Selected?.Kind ?? InputBackendKind.SendInput,
                selection.FailureReason,
                selection.FailureDetail);
        }

        IInputInjectionBackend? backend = backends.FirstOrDefault(item => item.Id == selection.Selected.BackendId);
        if (backend is null)
        {
            return InputInjectionResult.Failed(
                selection.Selected.Kind,
                InputFailureReason.ComponentUnavailable,
                "选中的输入后端已不可用");
        }

        try
        {
            return backend.Inject(events, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return InputInjectionResult.Failed(selection.Selected.Kind, InputFailureReason.InitializationFailed, "输入注入已取消");
        }
        catch (Exception ex)
        {
            string message = ex.Message.ReplaceLineEndings(" ").Trim();
            if (message.Length > 200)
            {
                message = message[..200] + "…";
            }

            return InputInjectionResult.Failed(
                selection.Selected.Kind,
                InputFailureReason.DeviceError,
                $"注入异常：{ex.GetType().Name}：{(message.Length == 0 ? "无详细信息" : message)}");
        }
    }

    private static InputBackendProbe ProbeSafely(IInputInjectionBackend backend)
    {
        try
        {
            InputBackendProbe probe = backend.Probe() ?? InputBackendProbe.Unavailable(
                backend.Kind,
                backend.Id,
                backend.Label,
                InputFailureReason.InitializationFailed,
                "输入后端未返回探测结果");
            return probe with { Kind = backend.Kind, BackendId = backend.Id, Label = backend.Label };
        }
        catch (Exception ex)
        {
            return InputBackendProbe.FromException(backend.Kind, backend.Id, backend.Label, ex);
        }
    }
}

/// <summary>Thin adapter-backed input backend used for future driver and privileged service backends.</summary>
public sealed class AdapterInputBackend : IInputInjectionBackend
{
    private readonly InputBackendProbe _unavailableProbe;
    private readonly Func<InputBackendProbe> _probeAdapter;
    private readonly Func<IReadOnlyList<InputEvent>, CancellationToken, InputInjectionResult> _injectAdapter;

    /// <summary>Creates an adapter-backed input backend.</summary>
    public AdapterInputBackend(
        InputBackendKind kind,
        string id,
        string label,
        Func<InputBackendProbe>? probeAdapter,
        Func<IReadOnlyList<InputEvent>, CancellationToken, InputInjectionResult>? injectAdapter,
        InputFailureReason unavailableReason,
        string unavailableDetail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        Kind = kind;
        Id = id;
        Label = label;
        _probeAdapter = probeAdapter ?? (() => InputBackendProbe.Unavailable(kind, id, label, unavailableReason, unavailableDetail));
        _injectAdapter = injectAdapter ?? ((_, _) => InputInjectionResult.Failed(kind, unavailableReason, unavailableDetail));
        _unavailableProbe = InputBackendProbe.Unavailable(kind, id, label, unavailableReason, unavailableDetail);
    }

    /// <inheritdoc />
    public InputBackendKind Kind { get; }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public string Label { get; }

    /// <inheritdoc />
    public InputBackendProbe Probe()
    {
        InputBackendProbe probe = _probeAdapter();
        return probe with { Kind = Kind, BackendId = Id, Label = Label };
    }

    /// <inheritdoc />
    public InputInjectionResult Inject(IReadOnlyList<InputEvent> events, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (!Probe().Available)
        {
            return InputInjectionResult.Failed(Kind, _unavailableProbe.Reason, _unavailableProbe.Detail);
        }

        InputInjectionResult result = _injectAdapter(events, cancellationToken);
        return result with { Kind = Kind };
    }
}

/// <summary>Default input backend order for the shared kernel (platform stubs report explicit reasons).</summary>
public static class InputBackendCatalog
{
    /// <summary>
    /// Builds the ordered default backend list: SendInput, optional virtual HID
    /// driver, privileged service. None requires a kernel driver at install time.
    /// </summary>
    public static IReadOnlyList<IInputInjectionBackend> CreateDefaultBackends() =>
    [
        new StaticInputBackend(
            InputBackendKind.SendInput,
            "sendinput",
            InputReasonText.DescribeKind(InputBackendKind.SendInput),
            available: false,
            InputFailureReason.PlatformUnsupported,
            "仅 Windows 支持 SendInput（Windows 实现已编写，待 Windows 验收）"),
        new AdapterInputBackend(
            InputBackendKind.VirtualHidDriver,
            "virtual-hid",
            InputReasonText.DescribeKind(InputBackendKind.VirtualHidDriver),
            probeAdapter: null,
            injectAdapter: null,
            InputFailureReason.DriverNotInstalled,
            Drivers.DriverPolicy.VirtualInputNotInstalledDetail),
        new AdapterInputBackend(
            InputBackendKind.PrivilegedService,
            "privileged-service",
            InputReasonText.DescribeKind(InputBackendKind.PrivilegedService),
            probeAdapter: null,
            injectAdapter: null,
            InputFailureReason.PrivilegedServiceUnavailable,
            Drivers.DriverPolicy.PrivilegedServiceUnavailableDetail),
    ];
}
