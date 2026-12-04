namespace MasterPOS.Application.Accounting;

// ---- Chart of Accounts ----

public record ChartOfAccountDto(
    Guid Id, string Name, string AccountType, Guid? ParentAccountId, string? ParentAccountName, bool IsSystemAccount, bool IsGroup);

public record UpsertChartOfAccountRequest(string Name, string AccountType, Guid? ParentAccountId, bool IsGroup);

// ---- Journal Entries ----

public record JournalEntryLineDto(
    Guid Id, Guid AccountId, string AccountName, decimal DebitAmount, decimal CreditAmount, string? LineNarration);

public record AddJournalEntryLineRequest(Guid AccountId, decimal DebitAmount, decimal CreditAmount, string? LineNarration);

public record JournalEntryDto(
    Guid Id, string JournalNumber, DateOnly EntryDate, string? Narration, string Status,
    decimal TotalDebit, decimal TotalCredit, IReadOnlyList<JournalEntryLineDto> Lines);

public record CreateJournalEntryRequest(DateOnly EntryDate, string? Narration);

public record UpdateJournalEntryRequest(DateOnly EntryDate, string? Narration, IReadOnlyList<AddJournalEntryLineRequest> Lines);

/// <summary>Preview of the next manual JV- number, shown on the New Journal
/// Entry form before anything is saved (nothing is reserved — the real number
/// is claimed when the entry posts).</summary>
public record NextJournalNumberDto(string JournalNumber);

// ---- Party Payments ----

public record PartyPaymentDto(
    Guid Id, Guid PartyId, string PartyName, string Direction, decimal Amount, string PaymentMode,
    string VoucherNumber, string? ReferenceType, Guid? ReferenceId, DateOnly PaymentDate, string? Narration,
    string? ChequeBankName, string? ChequeNumber, DateOnly? ChequeDate);

public record CreatePartyPaymentRequest(
    Guid PartyId, string Direction, decimal Amount, string PaymentMode,
    string? ReferenceType, Guid? ReferenceId, DateOnly PaymentDate, string? Narration,
    string? ChequeBankName, string? ChequeNumber, DateOnly? ChequeDate,
    Guid? BankAccountId = null);

/// <summary>Preview of the next PV-/RV- voucher number for one direction,
/// shown on the New Payment/Receipt Voucher form before anything is saved.</summary>
public record NextPartyPaymentVoucherNumberDto(string VoucherNumber);

// ---- Outstanding Cheques / deposit ----

/// <summary>One undeposited / uncleared cheque. Received cheques sit in
/// Cheques in Hand until deposited (a POS sale or a party payment received
/// in); issued cheques sit in the Cheques Issued liability until the bank
/// honours them. `Direction` is always 'Received' for order cheques and stays
/// null-tagged by source for party ones ('Paid' = you issued it, 'Received' =
/// you took it) so the screen can offer the right action per row.</summary>
public record OutstandingChequeDto(
    Guid ChequeId, string Source, string? Direction,
    string BankName, string ChequeNumber, DateOnly? ChequeDate,
    decimal Amount,
    string ReceivedFrom, // order number, or party name
    DateOnly ReceivedDate,
    DateOnly? MaturityDate); // cheque date (when it can be deposited)

// ---- Opening Balances ----

public record OpeningBalanceDto(
    Guid Id, Guid? PartyId, string? PartyName, Guid? AccountId, string? AccountName,
    decimal Amount, string BalanceType, DateOnly AsOfDate);

public record UpsertOpeningBalanceRequest(Guid? PartyId, Guid? AccountId, decimal Amount, string BalanceType, DateOnly AsOfDate);

/// <summary>One line of an Opening Balance voucher (exactly one target set).</summary>
public record OpeningBalanceVoucherLineDto(
    Guid Id, Guid? PartyId, string? PartyName, Guid? AccountId, string? AccountName,
    decimal Amount, string BalanceType);

/// <summary>A whole Opening Balance voucher: every row sharing one "OP-…"
/// number, one as-of date and one narration.</summary>
public record OpeningBalanceVoucherDto(
    string VoucherNumber, DateOnly AsOfDate, string? Narration,
    decimal TotalDebit, decimal TotalCredit,
    IReadOnlyList<OpeningBalanceVoucherLineDto> Lines);

/// <summary>One row of the Opening Balance voucher list.</summary>
public record OpeningBalanceVoucherSummaryDto(
    string VoucherNumber, DateOnly AsOfDate, string? Narration,
    int LineCount, decimal TotalDebit, decimal TotalCredit);

public record CreateOpeningBalanceVoucherLineRequest(
    Guid? PartyId, Guid? AccountId, decimal Amount, string BalanceType);

public record CreateOpeningBalanceVoucherRequest(
    DateOnly AsOfDate, string? Narration, IReadOnlyList<CreateOpeningBalanceVoucherLineRequest> Lines);

/// <summary>Preview of the next OP-{n}-{FY} number for the New Opening Balance
/// form — nothing is reserved, the real number is claimed on save.</summary>
public record NextOpeningBalanceNumberDto(string VoucherNumber);

// ---- Saved Reconciliations ----

public record ReconciliationSaveRequest(
    string Kind, DateOnly AsOfDate, Guid? RefId, string? RefName,
    decimal BookBalance, decimal DepositsInTransit, decimal OutstandingIssued,
    decimal ClosingBalance, decimal Adjustments, decimal EnteredBalance, bool IsReconciled);

public record ReconciliationSavedDto(
    Guid Id, string Kind, DateOnly AsOfDate, Guid? RefId, string? RefName,
    decimal BookBalance, decimal DepositsInTransit, decimal OutstandingIssued,
    decimal ClosingBalance, decimal Adjustments, decimal EnteredBalance, bool IsReconciled,
    DateTime SavedAtUtc, string? SavedBy);

// ---- Contra (Tally F6: cash ↔ bank) ----

/// <summary>A transfer between two of the company's OWN asset ledgers — Cash
/// to Bank, Bank to eSewa, Cheques in Hand to Bank — posted as one journal:
/// Dr the receiving ledger, Cr the paying one. Both sides must be leaf Asset
/// ledgers, which is what makes this a movement of money rather than an
/// expense.</summary>
public record CreateContraRequest(
    DateOnly Date, Guid FromAccountId, Guid ToAccountId, decimal Amount, string? Narration = null);

public record ContraDto(
    Guid JournalEntryId, string JournalNumber, DateOnly Date,
    Guid FromAccountId, string FromAccountName, Guid ToAccountId, string ToAccountName,
    decimal Amount, string? Narration);
