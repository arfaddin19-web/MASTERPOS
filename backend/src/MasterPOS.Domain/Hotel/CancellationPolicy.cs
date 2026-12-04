using MasterPOS.Domain.Common;

namespace MasterPOS.Domain.Hotel;

/// <summary>Cancellation policy master (design recap 3.5). Only one default
/// policy per company. A fixed-amount charge is in the base currency and is
/// converted with the booking day's rate for foreign-currency bookings.</summary>
public class CancellationPolicy : CompanyOwnedEntity
{
    public string Name { get; set; } = null!;

    public FreeCancelUnit FreeCancelUnit { get; set; } = FreeCancelUnit.Days;

    /// <summary>How many days/hours before arrival cancellation is free.
    /// 0 = never free.</summary>
    public int FreeCancelValue { get; set; }

    public CancellationChargeType LateChargeType { get; set; }
    public decimal? LateChargeValue { get; set; }

    public CancellationChargeType NoShowChargeType { get; set; }
    public decimal? NoShowChargeValue { get; set; }

    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}
