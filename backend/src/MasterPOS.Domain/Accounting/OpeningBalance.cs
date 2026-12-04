using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;

namespace MasterPOS.Domain.Accounting;

/// <summary>
/// The "Opening Balance (Party, Accounts)" transaction — exactly one of
/// PartyId/AccountId is set (enforced by CK_OpeningBalances_ExactlyOneTarget
/// in the database), so it shows as its own transaction in reports rather
/// than being silently baked into a master record.
/// Rows are written in groups that share one voucher number ("OP-3-83/84")
/// + as-of date + narration, so one Opening Balance voucher can carry many
/// party/account lines at once — see OpeningBalanceService.CreateVoucherAsync.
/// </summary>
public class OpeningBalance : CompanyOwnedEntity
{
    /// <summary>The voucher this line belongs to ("OP-3-83/84") — shared by
    /// every line entered on the same Opening Balance form.</summary>
    public string VoucherNumber { get; set; } = null!;

    public Guid? PartyId { get; set; }
    public Guid? AccountId { get; set; }
    public decimal Amount { get; set; }
    public BalanceType BalanceType { get; set; }
    public DateOnly AsOfDate { get; set; }

    /// <summary>Optional note stamped on every line of the voucher.</summary>
    public string? Narration { get; set; }

    public Party? Party { get; set; }
    public ChartOfAccount? Account { get; set; }
}
