using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

// HMS Banquet (section-3 slice 5) — the dropped dbo.Banquet* tables from
// AddHotelModule, rebuilt properly in the Hotel schema with the module's
// conventions: CompanyId everywhere, string enum + CHECK, NEWSEQUENTIALID.

/// <summary>A banquet hall — the physical space an event is booked into.</summary>
public class BanquetHall : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public int Capacity { get; set; }

    /// <summary>Free text — floor/wing ("Ground floor, east wing").</summary>
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A priced event/catering package (e.g. "Wedding Pack A").
/// The price is the package's list price — every booking still carries its
/// own negotiated <see cref="BanquetBooking.Rate"/>.</summary>
public class BanquetPackage : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>One event booking. A hall takes ONE booking per date (the
/// conflict guard refuses a double-book regardless of start/end times —
/// half-day turnarounds are a policy decision for later).</summary>
public class BanquetBooking : CompanyOwnedEntity
{
    public Guid BanquetHallId { get; set; }
    public Guid? BanquetPackageId { get; set; }

    /// <summary>The event itself ("Sharma Wedding").</summary>
    public string EventName { get; set; } = null!;

    public string CustomerName { get; set; } = null!;
    public string Phone { get; set; } = null!;

    /// <summary>Optional link to the party master (a corporate account).
    /// Soft link on purpose, like the city ledger's — the booking must
    /// survive the party being renamed or removed.</summary>
    public Guid? PartyId { get; set; }

    public DateOnly EventDate { get; set; }
    public TimeOnly? StartTime { get; set; }
    public TimeOnly? EndTime { get; set; }

    public int ExpectedPax { get; set; }
    public BanquetBookingStatus Status { get; set; } = BanquetBookingStatus.Booked;

    /// <summary>Negotiated total for the event (base currency).</summary>
    public decimal Rate { get; set; }

    /// <summary>Advance TERMS recorded against the booking. The money itself
    /// is collected outside the folio flow (v1) — this is what was agreed,
    /// shown on the booking for the desk to collect by hand.</summary>
    public decimal AdvanceAmount { get; set; }

    public string? Notes { get; set; }

    public BanquetHall Hall { get; set; } = null!;
    public BanquetPackage? Package { get; set; }
}
