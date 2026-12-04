namespace MasterPOS.Application.Auth;

public interface IAuthService
{
    /// <summary><paramref name="host"/> is the request's Host header — the
    /// branded-subdomain tenant hint Cloud resolves before the org field
    /// (OnPrem ignores it entirely).</summary>
    Task<LoginResponse> LoginAsync(LoginRequest request, string? host, CancellationToken ct = default);
}
