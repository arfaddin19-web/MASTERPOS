using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Appointments;

/// <summary>One client booking on the shop's daily schedule (barber/salon
/// appointment module). The operator enters it by hand when a client books —
/// phone/walk-in — so all fields are plain snapshots: the service is free text
/// (not a Product FK) and the barber is a free-text StaffName (not an Employee
/// FK), which keeps booking usable before any master data exists. The
/// optional ChargeAmount is report-only revenue (the sale itself still happens
/// at the POS — no stock/invoice link).</summary>
public class Appointment : CompanyOwnedEntity
{
    public Guid? BranchId { get; set; }

    public DateOnly AppointmentDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    /// <summary>Client name as given when booking (snapshotted, never a FK).</summary>
    public string ClientName { get; set; } = null!;
    public string? Phone { get; set; }

    /// <summary>Free-text service: "Haircut", "Beard trim + facial"...</summary>
    public string ServiceName { get; set; } = null!;

    /// <summary>Whose time is blocked — the barber/hairdresser. Empty means
    /// the shop's default chair (overlap checks bucket null/blank together).</summary>
    public string? StaffName { get; set; }

    /// <summary>Agreed charge for this visit, report-only (0 or null = not
    /// recorded). Never posted to any ledger.</summary>
    public decimal? ChargeAmount { get; set; }

    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;

    public string? Notes { get; set; }
}
