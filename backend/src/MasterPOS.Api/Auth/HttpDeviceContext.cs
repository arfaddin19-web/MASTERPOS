using MasterPOS.Application.Common;

namespace MasterPOS.Api.Auth;

/// <summary>
/// Reads <see cref="IDeviceContext"/> off the request's <c>X-Device-Id</c>
/// header — the per-browser-profile UUID the frontend mints in localStorage
/// and attaches to every call. Absent header (tests, scripts, stale cached
/// builds) yields null, which enforcement treats as "unlocked legacy client".
/// </summary>
public class HttpDeviceContext : IDeviceContext
{
    public const string HeaderName = "X-Device-Id";

    private readonly IHttpContextAccessor _accessor;

    public HttpDeviceContext(IHttpContextAccessor accessor) => _accessor = accessor;

    public string? DeviceId
    {
        get
        {
            var value = _accessor.HttpContext?.Request.Headers[HeaderName].ToString();
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();
            // Cap at the column width so a hostile header can never reach the
            // binder as an oversized parameter; anything longer simply cannot
            // match a real (<=64 char) binding either.
            return value.Length > 64 ? null : value;
        }
    }
}