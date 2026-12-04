namespace MasterPOS.Application.Sales;

/// <summary>One till payout row in the register — amount, reason, who drew it,
/// the cash-out account it was booked to, and the auto-posted journal.</summary>
public record PayoutDto(
    Guid Id, string PayoutNumber, DateOnly PayoutDate, DateTime PayoutDateUtc, decimal Amount,
    string Reason, string? ReceivedByName, string? CashierName, string? TerminalName,
    Guid AccountId, string AccountName, Guid? JournalEntryId, DateTime? VoidedAtUtc);

/// <summary>New till payout. <c>AccountId</c> is the Debit side of the auto
/// journal (a live non-group chart account); omit it to default to the "Cash
/// Out" expense account (created if missing).</summary>
public record CreatePayoutRequest(
    decimal Amount, string Reason, string? ReceivedByName, string? TerminalName, Guid? AccountId = null);