using MasterPOS.Domain.Auth;

namespace MasterPOS.Application.Auth;

/// <summary>
/// Issues the signed access token for an authenticated user. Implemented in
/// the Api layer, where the signing key / issuer / audience configuration
/// lives — Application stays unaware of JWT specifics.
/// </summary>
public interface ITokenService
{
    (string Token, DateTime ExpiresAtUtc) CreateAccessToken(User user, string roleName);

    /// <summary>Phase 3 print-agent credential (PRINT-AGENT-PROTOCOL §4.2):
    /// a long-lived token scoped to one (company, branch, device) triple and
    /// tagged <c>typ=agent</c> so the global AgentTokenGuard keeps it off
    /// every user endpoint. Long expiry is safe because revocation is the
    /// DeviceBindings row, checked per request — not the token clock.</summary>
    (string Token, DateTime ExpiresAtUtc) CreateAgentToken(
        Guid agentId, Guid companyId, Guid branchId, string deviceId);
}
