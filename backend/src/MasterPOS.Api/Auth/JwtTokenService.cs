using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using MasterPOS.Application.Auth;
using MasterPOS.Domain.Auth;
using Microsoft.IdentityModel.Tokens;

namespace MasterPOS.Api.Auth;

/// <summary>
/// The Api-layer implementation of Application's <see cref="ITokenService"/>
/// — this is the only place the JWT signing key / issuer / audience
/// configuration is read.
/// </summary>
public class JwtTokenService : ITokenService
{
    private readonly IConfiguration _config;

    public JwtTokenService(IConfiguration config) => _config = config;

    public (string Token, DateTime ExpiresAtUtc) CreateAccessToken(User user, string roleName)
    {
        var jwt = _config.GetSection("Jwt");
        var signingKey = jwt["SigningKey"]
            ?? throw new InvalidOperationException("Jwt:SigningKey is not configured.");
        var expiryMinutes = int.TryParse(jwt["ExpiryMinutes"], out var m) ? m : 480;

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Role, roleName),
            new("companyId", user.CompanyId.ToString()),
        };
        if (user.DefaultBranchId is { } branchId)
            claims.Add(new Claim("branchId", branchId.ToString()));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiresAtUtc = DateTime.UtcNow.AddMinutes(expiryMinutes);

        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            expires: expiresAtUtc,
            signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAtUtc);
    }

    public (string Token, DateTime ExpiresAtUtc) CreateAgentToken(
        Guid agentId, Guid companyId, Guid branchId, string deviceId)
    {
        var jwt = _config.GetSection("Jwt");
        var signingKey = jwt["SigningKey"]
            ?? throw new InvalidOperationException("Jwt:SigningKey is not configured.");

        // Same signing key + issuer/audience as user tokens (one validation
        // pipeline), but a different SHAPE:
        //  - typ=agent is what AgentTokenGuardFilter keys on to refuse this
        //    token on every non-agent endpoint (protocol §4.3);
        //  - role=Agent is what [Authorize(Roles="Agent")] demands, so no
        //    user token can enter the agent endpoints either;
        //  - no permission-matrix claims: the agent never passes login.
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, agentId.ToString()),
            new("agentId", agentId.ToString()),
            new("companyId", companyId.ToString()),
            new("branchId", branchId.ToString()),
            new("deviceId", deviceId),
            new("typ", "agent"),
            new(ClaimTypes.Role, "Agent"),
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        // One year: revocation is the DeviceBindings row checked on every
        // request (§4.4), so the token clock is only a backstop — and an
        // unattended shop box must never wake up to an expired credential
        // nobody is around to renew.
        var expiresAtUtc = DateTime.UtcNow.AddDays(365);

        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            expires: expiresAtUtc,
            signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAtUtc);
    }

    public (string Token, DateTime ExpiresAtUtc) CreateWebToken(
        Guid webUserId, Guid companyId, Guid branchId, string? email)
    {
        var jwt = _config.GetSection("Jwt");
        var signingKey = jwt["SigningKey"]
            ?? throw new InvalidOperationException("Jwt:SigningKey is not configured.");

        // Same signing key / issuer / audience as every other token (one
        // validation pipeline), different SHAPE — exactly how the print
        // agent's credential is differentiated:
        //  - typ=web is what WebTokenGuardFilter keys on to refuse this token
        //    on every non-web endpoint, the mirror of AgentTokenGuardFilter;
        //  - role=Web lets the web controller demand it while still refusing
        //    ordinary staff tokens (and vice versa);
        //  - sub is a REAL Auth.Users row (the tenant's website service user),
        //    because Order.CashierUserId and AuditTrail.ModifiedByUserId are
        //    both foreign keys to Users — a synthetic id here 500s the whole
        //    save, which is the failure the print agent hit with binding ids;
        //  - no permission-matrix claims: the website never renders the staff
        //    UI and its endpoints carry no RequireFeature/permission gates.
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, webUserId.ToString()),
            new(ClaimTypes.Name, email ?? "website"),
            new("companyId", companyId.ToString()),
            new("branchId", branchId.ToString()),
            new("typ", "web"),
            new(ClaimTypes.Role, "Web"),
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        // 12 hours: long enough to browse a menu and complete a checkout on a
        // phone, short enough that a leaked URL token is not a standing
        // credential. Refreshing costs one anonymous POST /api/web/session.
        var expiresAtUtc = DateTime.UtcNow.AddHours(12);

        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            expires: expiresAtUtc,
            signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAtUtc);
    }
}
