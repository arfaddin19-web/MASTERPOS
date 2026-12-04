namespace MasterPOS.Application.Masters;

/// <summary>This browser/device is locked to one register. Returned by the
/// registration gate and used by the POS to pin its terminal.</summary>
public record DeviceBindingDto(Guid Id, Guid BranchId, string DeviceId, string TerminalName, DateTime BoundAtUtc);

/// <summary>First-time registration (no existing binding) or a deliberate
/// re-register. <paramref name="Pin"/> is the Settings PIN — required only
/// when the company already has at least one registered device AND a Settings
/// PIN is configured (see DeviceBindingService.BindAsync).</summary>
public record BindDeviceRequest(string TerminalName, string? Pin = null);

/// <summary>Releases this device so it can be re-registered (or retired).
/// Same PIN rule as binding.</summary>
public record UnbindDeviceRequest(string? Pin = null);