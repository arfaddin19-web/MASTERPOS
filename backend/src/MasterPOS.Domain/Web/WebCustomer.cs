using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Web;

/// <summary>A website account. Deliberately a SEPARATE identity from
/// <c>Auth.Users</c>: those are staff logins with a role and a permission
/// matrix, and a member of the public must never get one.
///
/// Every account is linked to a <see cref="Party"/> (PartyType.Customer) so
/// the customer still shows up in MPOS's customer list, on the bill, and in
/// loyalty — the website is another front on the same master, not a silo.
/// PartyId is written at registration (the service creates the Party) and is
/// never re-pointed.</summary>
public class WebCustomer : CompanyOwnedEntity
{
    public Guid PartyId { get; set; }

    /// <summary>Login id. Lower-cased and unique per company — two customers
    /// in different tenants may share an address, hence the composite index
    /// rather than a global unique.</summary>
    public string Email { get; set; } = null!;

    /// <summary>ASP.NET Identity-style PBKDF2 hash from
    /// <c>PasswordHasher<WebCustomer></c>. Never the raw password.</summary>
    public string PasswordHash { get; set; } = null!;

    public string? Phone { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Shown on the account page and used to greet the customer.
    /// Mirrors Party.Name at creation; either can be edited later.</summary>
    public string Name { get; set; } = null!;

    public DateTime? LastLoginAtUtc { get; set; }

    public Party Party { get; set; } = null!;
}
