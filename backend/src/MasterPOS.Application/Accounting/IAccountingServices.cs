namespace MasterPOS.Application.Accounting;

public interface IChartOfAccountService
{
    Task<ChartOfAccountDto> CreateAsync(UpsertChartOfAccountRequest request, CancellationToken ct = default);
    Task<ChartOfAccountDto> UpdateAsync(Guid id, UpsertChartOfAccountRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ChartOfAccountDto>> ListAsync(CancellationToken ct = default);
    /// <summary>Seeds a standard minimal chart (Cash, Bank, Accounts
    /// Receivable/Payable, Sales, Purchase, VAT Payable, Opening Balance
    /// Equity), marked IsSystemAccount — only when the company has none yet.</summary>
    Task<IReadOnlyList<ChartOfAccountDto>> SeedDefaultsAsync(CancellationToken ct = default);
}

/// <summary>Manual double-entry bookkeeping. Draft while lines are being
/// built; Post is the one-way step that requires total debits to equal
/// total credits — the fundamental double-entry rule, checked here since
/// no single-row CHECK constraint can enforce it across a whole entry.</summary>
public interface IJournalEntryService
{
    Task<JournalEntryDto> CreateAsync(CreateJournalEntryRequest request, CancellationToken ct = default);
    Task<JournalEntryDto> AddLineAsync(Guid journalEntryId, AddJournalEntryLineRequest request, CancellationToken ct = default);
    Task<JournalEntryDto> RemoveLineAsync(Guid journalEntryId, Guid lineId, CancellationToken ct = default);
    Task<JournalEntryDto> PostAsync(Guid id, CancellationToken ct = default);
    /// <summary>Replaces a posted (or draft) entry's lines in place, keeping
    /// the same JV- number, so correcting a voucher never consumes a new one.</summary>
    Task<JournalEntryDto> UpdateAsync(Guid id, UpdateJournalEntryRequest request, CancellationToken ct = default);
    Task<JournalEntryDto> CancelAsync(Guid id, CancellationToken ct = default);
    /// <summary>Voids a posted journal by posting a reversal (the original's
    /// lines mirrored) and marking the original Cancelled with a link to the
    /// reversal — the ledger nets back to zero while both vouchers stay in
    /// the register for audit.</summary>
    Task<JournalEntryDto> VoidAsync(Guid id, CancellationToken ct = default);
    Task<JournalEntryDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<JournalEntryDto>> ListAsync(string? status = null, CancellationToken ct = default);
    /// <summary>Preview of the next manual JV- number (read-only max+1 over
    /// the JV- space, nothing reserved) so the New Journal Entry form can
    /// show the number the entry will claim when it posts.</summary>
    Task<NextJournalNumberDto> GetNextNumberAsync(CancellationToken ct = default);
}

/// <summary>The "Payment Entry" transaction — settling a party's balance
/// independent of a specific order. Immutable once recorded, like
/// StockLedgerEntry/OrderPayment — no update/delete, only Create/Get/List.
/// A PurchaseInvoice reference also advances that invoice's own AmountPaid,
/// so the two views of "how much has been paid" never drift apart.</summary>
public interface IPartyPaymentService
{
    Task<PartyPaymentDto> CreateAsync(CreatePartyPaymentRequest request, CancellationToken ct = default);
    Task<PartyPaymentDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<PartyPaymentDto>> ListAsync(Guid? partyId = null, CancellationToken ct = default);
    /// <summary>Preview of the next PV-/RV- voucher number for a direction
    /// ('Paid' | 'Received') so the New Payment/Receipt Voucher form can show
    /// the number before anything is saved.</summary>
    Task<NextPartyPaymentVoucherNumberDto> GetNextNumberAsync(string direction, CancellationToken ct = default);
    /// <summary>Voids a recorded payment by posting a reversal (same amount,
    /// opposite direction) and honouring any invoice it had advanced, so the
    /// party ledger, cash/bank books and invoice balance all net back to
    /// zero while both vouchers stay in the register for audit.</summary>
    Task<PartyPaymentDto> VoidAsync(Guid id, CancellationToken ct = default);
}

public interface IOpeningBalanceService
{
    Task<OpeningBalanceDto> CreateAsync(UpsertOpeningBalanceRequest request, CancellationToken ct = default);
    Task<OpeningBalanceDto> UpdateAsync(Guid id, UpsertOpeningBalanceRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<OpeningBalanceDto>> ListAsync(CancellationToken ct = default);

    /// <summary>Preview of the next OP-{n}-{FY} voucher number (read-only max+1,
    /// nothing reserved) so the New Opening Balance form can show the number the
    /// voucher will claim when it saves.</summary>
    Task<NextOpeningBalanceNumberDto> GetNextNumberAsync(DateOnly asOfDate, CancellationToken ct = default);
    /// <summary>Saves a whole voucher — many party/account lines under one
    /// OP- number, one as-of date, one narration — in a single call.</summary>
    Task<OpeningBalanceVoucherDto> CreateVoucherAsync(CreateOpeningBalanceVoucherRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<OpeningBalanceVoucherSummaryDto>> ListVouchersAsync(CancellationToken ct = default);
    Task<OpeningBalanceVoucherDto> GetVoucherAsync(string voucherNumber, CancellationToken ct = default);
    /// <summary>Soft-deletes every line sharing the voucher number.</summary>
    Task DeleteVoucherAsync(string voucherNumber, CancellationToken ct = default);
}

/// <summary>Cheque treasury: received cheques sit in "Cheques in Hand" until
/// deposited (Dr Bank / Cr Cheques in Hand); issued cheques sit in the
/// "Cheques Issued" liability until the bank honours them (Dr Cheques Issued /
/// Cr Bank). ListOutstanding/ListDeposited cover received cheques from POS
/// sales and party payments; ListCleared covers issued party-payment cheques
/// the bank has already paid out.</summary>
public interface IChequeDepositService
{
    Task<IReadOnlyList<OutstandingChequeDto>> ListOutstandingAsync(CancellationToken ct = default);
    Task<OutstandingChequeDto> DepositAsync(Guid chequeId, string source, CancellationToken ct = default);
    Task<IReadOnlyList<OutstandingChequeDto>> ListDepositedAsync(CancellationToken ct = default);
    Task<IReadOnlyList<OutstandingChequeDto>> ListClearedAsync(CancellationToken ct = default);
    Task<OutstandingChequeDto> ClearAsync(Guid chequeId, string source, CancellationToken ct = default);
}

/// <summary>Saves bank/party reconciliation statements so they can be
/// re-opened later and printed — a paper trail of what was reconciled, with
/// the entered balances and the snapshot balances that were on screen.</summary>
public interface IReconciliationService
{
    Task<IReadOnlyList<ReconciliationSavedDto>> ListAsync(string kind, CancellationToken ct = default);
    Task<ReconciliationSavedDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<ReconciliationSavedDto> SaveAsync(ReconciliationSaveRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Contra vouchers — Tally's F6: a transfer between two of the
/// company's own asset ledgers (Cash ↔ Bank, Bank ↔ eSewa, Cheques in Hand
/// → Bank) that touches neither income nor expense. Posts immediately as one
/// journal under the shared JE- number space, so it can never collide with a
/// sale, purchase or manual entry, and is labelled <c>Contra</c> in the
/// register and the Day Book.</summary>
public interface IContraVoucherService
{
    Task<ContraDto> CreateAsync(CreateContraRequest request, CancellationToken ct = default);

    /// <summary>Most recent contra vouchers, newest first.</summary>
    Task<IReadOnlyList<ContraDto>> ListAsync(int take = 50, CancellationToken ct = default);
}
