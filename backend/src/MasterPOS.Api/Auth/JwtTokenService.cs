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
}
