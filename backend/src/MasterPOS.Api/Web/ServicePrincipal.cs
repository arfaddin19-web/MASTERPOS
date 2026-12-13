using System.Security.Claims;
using System.Security.Cryptography;
using MasterPOS.Domain.Auth;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;

namespace MasterPOS.Api.Web;

/// <summary>
/// The shared "website" service principal — how an ANONYMOUS public surface
/// (website ordering, the booking engine) runs the ordinary, guarded services.
///
/// The hotel/order services read the tenant and user off
/// <see cref="MasterPOS.Application.Common.ICurrentUserContext"/>, which for an
/// anonymous request has no principal to read. Rather than reimplementing
/// order numbering, availability rules or reservation numbering without the
/// guards — the kind of duplication that rots — both surfaces mint THIS
/// principal server-side: a dedicated service user (random-throwaway password
/// hash, a role with no permissions, so even a successful login as it would do
/// nothing), scoped to the company/branch resolved from configuration — never
/// from the caller — and it lives only for the current request.
/// </summary>
internal static class ServicePrincipal
{
    public const string ServiceUsername = "website";
    private const string ServiceRoleName = "Website";
    private const string ServiceFullName = "Website Orders";

    /// <summary>The dedicated "website" service user. Created once, on first
    /// use, so every bill, reservation and audit row carries a real FK-able
    /// user that a human never signs in as: its password is a random hash with
    /// no known plaintext, so the login form cannot reach it even by guessing.</summary>
    public static async Task<Guid> EnsureServiceUserAsync(
        MasterPosDbContext db, IPasswordHasher<User> passwordHasher, Guid companyId, Guid branchId, CancellationToken ct)
    {
        var existing = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.CompanyId == companyId && !u.IsDeleted && u.Username == ServiceUsername, ct);
        if (existing != null)
        {
            if (!existing.IsActive || existing.DefaultBranchId != branchId)
            {
                var toFix = await db.Users.FirstAsync(
                    u => u.Id == existing.Id && !u.IsDeleted, ct);
                toFix.IsActive = true;
                toFix.DefaultBranchId = branchId;
                await db.SaveChangesAsync(ct);
            }
            return existing.Id;
        }

        var role = await db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.CompanyId == companyId && !r.IsDeleted && r.Name == ServiceRoleName, ct);
        if (role == null)
        {
            // Deliberately a role with NO permissions: nothing in the request
            // pipeline asks this user for permission (there is no [Authorize]),
            // and if somebody ever did sign in as "website" they would be able
            // to do nothing. DefaultRolesService backfills the explicit
            // no-access rows when the roles screen next opens.
            role = new Role { CompanyId = companyId, Name = ServiceRoleName, IsSystemRole = false };
            db.Roles.Add(role);
            await db.SaveChangesAsync(ct);
        }

        var user = new User
        {
            CompanyId = companyId,
            RoleId = role.Id,
            FullName = ServiceFullName,
            Username = ServiceUsername,
            // Real Identity-format hash of a 32-byte random value: no one
            // knows the plaintext, so the stored hash is valid but useless.
            PasswordHash = passwordHasher.HashPassword(
                new User { Username = ServiceUsername },
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            DefaultBranchId = branchId,
            IsActive = true,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return user.Id;
    }

    /// <summary>Builds the service principal on the CURRENT request. Called
    /// only after the company/branch/service user have been resolved from
    /// configuration — none of it comes from the caller.</summary>
    public static void Impersonate(HttpContext http, Guid companyId, Guid branchId, Guid userId)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("companyId", companyId.ToString()),
            new Claim("branchId", branchId.ToString()),
            new Claim("typ", "web"),
            new Claim("role", "Web"),
        }, authenticationType: "WebOrders");

        http.User = new ClaimsPrincipal(identity);
        // The branch memo (HttpCurrentUserContext) may already hold a value
        // from an earlier read on this request — clear it so the claims win.
        http.Items.Remove("masterpos.resolvedBranchId");
    }
}
