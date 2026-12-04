using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Guest master (HMS Phase 2). Deliberately separate from the
/// restaurant Customer/Party master — a guest carries nationality, ID and
/// visa details, VIP/do-not-rent flags and a loyalty balance. Nationality is
/// free text in v1 (no country table yet).</summary>
public class Guest : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    public string GuestName { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public string? Email { get; set; }

    /// <summary>Nationality, free text in v1 (e.g. "Nepal", "Italy").</summary>
    public string? Nationality { get; set; }
    public string? City { get; set; }
    public DateOnly? DateOfBirth { get; set; }

    public GuestIdType? IdType { get; set; }
    public string? IdNumber { get; set; }

    public string? VisaType { get; set; }
    public string? VisaNumber { get; set; }
    public DateOnly? VisaExpiry { get; set; }

    /// <summary>Company or travel agent the guest is booked through (free text).</summary>
    public string? Company { get; set; }

    public bool IsVip { get; set; }
    public bool IsDoNotRent { get; set; }
    public string? DoNotRentReason { get; set; }
    public string? Preferences { get; set; }
    public decimal LoyaltyPoints { get; set; }
    public bool IsActive { get; set; } = true;
}
