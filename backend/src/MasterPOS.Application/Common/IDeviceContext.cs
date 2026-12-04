namespace MasterPOS.Application.Common;

/// <summary>
/// The calling device's identity for the current request — the <c>X-Device--Id</c>
/// header the frontend mints once per browser profile (see frontend
/// lib/device.ts) and attaches to every API call. Implemented in the Api layer
/// (the only place that knows about HttpContext), exactly like
/// <see cref="ITokenService"/>'s sibling <c>ICurrentUserContext</c>.
///
/// Null means "no device identity": scripts, tests and pre-upgrade cached
/// frontends don't send the header, and every enforcement point treats that as
/// the legacy no-lock path instead of breaking them.
/// </summary>
public interface IDeviceContext
{
    /// <summary>The raw header value, or null when absent. Consumers must
    /// validate length/format before persisting (see DeviceBindingService).</summary>
    string? DeviceId { get; }
}