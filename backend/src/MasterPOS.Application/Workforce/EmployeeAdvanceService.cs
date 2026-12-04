using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

public class EmployeeAdvanceService : IEmployeeAdvanceService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;

    public EmployeeAdvanceService(MasterPosDbContext db, ICurrentUserContext currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<EmployeeAdvanceDto> CreateAsync(CreateEmployeeAdvanceRequest request, CancellationToken ct = default)
    {
        if (request.Amount <= 0)
            throw new AppException("Amount must be greater than zero.");

        var employee = await _db.Employees
            .SingleOrDefaultAsync(e => e.Id == request.EmployeeId && e.CompanyId == _currentUser.CompanyId && !e.IsDeleted, ct);
        if (employee is null)
            throw new AppException("The selected employee does not exist.");

        var mode = NormalizeMode(request.PaymentMode ?? "Cash");
        var advance = new EmployeeAdvance
        {
            EmployeeId = request.EmployeeId,
            Amount = request.Amount,
            AdvanceDate = request.AdvanceDate,
            Reason = request.Reason,
            PaymentMode = mode,
            Status = AdvanceStatus.Open,
        };
        _db.EmployeeAdvances.Add(advance);
        await _db.SaveChangesAsync(ct);

        await PostDisbursementAsync(employee, advance, mode, ct);

        return ToDto(await GetOwnedAsync(advance.Id, ct));
    }

    public async Task<EmployeeAdvanceDto> RecordRecoveryAsync(Guid id, RecordAdvanceRecoveryRequest request, CancellationToken ct = default)
    {
        var advance = await GetOwnedAsync(id, ct);
        if (advance.Status == AdvanceStatus.Recovered)
            throw new AppException("This advance is already fully recovered.");
        if (request.Amount <= 0)
            throw new AppException("Recovery amount must be greater than zero.");

        var balance = advance.Amount - advance.AmountRecovered;
        if (request.Amount > balance)
            throw new AppException($"Recovery of Rs. {request.Amount:0.00} exceeds the outstanding balance of Rs. {balance:0.00}.");

        var mode = NormalizeMode(request.PaymentMode ?? "Cash");
        advance.AmountRecovered += request.Amount;
        advance.Status = advance.AmountRecovered >= advance.Amount ? AdvanceStatus.Recovered : AdvanceStatus.PartiallyRecovered;

        var recovery = new EmployeeAdvanceRecovery
        {
            AdvanceId = advance.Id,
            Amount = request.Amount,
            RecoveryDate = DateOnly.FromDateTime(DateTime.UtcNow),
            PaymentMode = mode,
        };
        _db.EmployeeAdvanceRecoveries.Add(recovery);
        await _db.SaveChangesAsync(ct);

        await PostRecoveryAsync(advance, mode, request.Amount, ct);

        return ToDto(advance);
    }

    public async Task<IReadOnlyList<EmployeeAdvanceDto>> ListAsync(
        Guid? employeeId = null, string? status = null, string? duesType = null, CancellationToken ct = default)
    {
        var query = _db.EmployeeAdvances
            .Include(a => a.Employee)
            .Include(a => a.Recoveries)
            .Where(a => a.Employee.CompanyId == _currentUser.CompanyId && !a.IsDeleted);

        if (employeeId is { } e) query = query.Where(a => a.EmployeeId == e);
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<AdvanceStatus>(status, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown status '{status}'.");
            query = query.Where(a => a.Status == parsed);
        }
        if (!string.IsNullOrWhiteSpace(duesType))
        {
            if (!Enum.TryParse<DuesType>(duesType, ignoreCase: true, out var parsed))
                throw new AppException($"Unknown due type '{duesType}'.");
            query = query.Where(a => a.DuesType == parsed);
        }

        var advances = await query.OrderByDescending(a => a.AdvanceDate).ThenBy(a => a.DuesType == DuesType.Advance ? 0 : 1).ToListAsync(ct);
        return advances.Select(ToDto).ToList();
    }

    private async Task<EmployeeAdvance> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var advance = await _db.EmployeeAdvances
            .Include(a => a.Employee)
            .Include(a => a.Recoveries)
            .SingleOrDefaultAsync(a => a.Id == id && a.Employee.CompanyId == _currentUser.CompanyId && !a.IsDeleted, ct);
        return advance ?? throw new AppException("Employee advance not found.");
    }

    /// <summary>Money out — the advance handed over. Dr Employee Advances
    /// (the receivable grows), Cr the account the money came from: Cash drawer,
    /// Cheques Issued for a chequed advance, or Bank for every other channel
    /// (transfer, Fonepay, eSewa, Khalti, card).</summary>
    private async Task PostDisbursementAsync(Employee employee, EmployeeAdvance advance, string mode, CancellationToken ct)
    {
        var advanceAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Employee Advances", AccountType.Asset, ct);
        var sourceAccount = await GetOutflowAccountAsync(mode, ct);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var lines = new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
        {
            (advanceAccount.Id, advance.Amount, 0m, $"Advance to {advance.Employee?.FullName ?? employee.FullName}"),
            (sourceAccount.Id, 0m, advance.Amount, $"{mode} disbursed"),
        };
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, employee.BranchId, journalNumber,
            $"Employee advance to {employee.FullName} — Rs. {advance.Amount:0.00}", lines,
            VoucherTypes.Advance, null);
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Money back in — a recovery on the due. Dr Cash / Bank / Cheques
    /// in Hand for the channel the employee paid through, Cr the receivable it
    /// settles: Employee Advances for a cash advance, Staff Credit Receivable
    /// for a staff-dining credit.</summary>
    private async Task PostRecoveryAsync(EmployeeAdvance advance, string mode, decimal amount, CancellationToken ct)
    {
        var settleAccount = await AutopostJournalWriter.GetAccountAsync(
            _db, _currentUser.CompanyId,
            advance.DuesType == DuesType.StaffCredit ? "Staff Credit Receivable" : "Employee Advances",
            AccountType.Asset, ct);
        var inflowAccount = await GetInflowAccountAsync(mode, ct);

        var journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
        var lines = new List<(Guid AccountId, decimal Debit, decimal Credit, string? Narration)>
        {
            (inflowAccount.Id, amount, 0m, $"{mode} received"),
            (settleAccount.Id, 0m, amount,
                advance.DuesType == DuesType.StaffCredit ? "Staff credit recovered" : "Advance recovered"),
        };
        var entry = AutopostJournalWriter.BuildEntry(
            _currentUser.CompanyId, advance.Employee.BranchId, journalNumber,
            $"{(advance.DuesType == DuesType.StaffCredit ? "Staff credit" : "Advance")} recovery from {advance.Employee.FullName}",
            lines, VoucherTypes.Advance, null);
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The account this advance's money was taken from (money out):
    /// Cash, Cheques Issued for a chequed advance, or Bank for everything else.</summary>
    private async Task<ChartOfAccount> GetOutflowAccountAsync(string mode, CancellationToken ct)
    {
        if (IsCash(mode))
            return await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
        if (IsCheque(mode))
            return await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques Issued", AccountType.Liability, ct);
        return await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
    }

    /// <summary>The account a recovery's money lands in (money in): Cash,
    /// Cheques in Hand for a cheque received, or Bank for every other channel.</summary>
    private async Task<ChartOfAccount> GetInflowAccountAsync(string mode, CancellationToken ct)
    {
        if (IsCash(mode))
            return await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
        if (IsCheque(mode))
            return await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques in Hand", AccountType.Asset, ct);
        return await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
    }

    private static bool IsCash(string mode) => mode.Contains("cash", StringComparison.OrdinalIgnoreCase);
    private static bool IsCheque(string mode) =>
        mode.Contains("cheque", StringComparison.OrdinalIgnoreCase)
        || mode.Equals("pdc", StringComparison.OrdinalIgnoreCase)
        || mode.Contains("chq", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeMode(string mode)
    {
        var trimmed = mode.Trim();
        if (trimmed.Length == 0) return "Cash";
        if (IsCheque(trimmed)) return "Cheque";
        return trimmed;
    }

    private static EmployeeAdvanceDto ToDto(EmployeeAdvance a) => new(
        a.Id, a.EmployeeId, a.Employee.FullName, a.Amount, a.AdvanceDate, a.Reason,
        a.AmountRecovered, a.Amount - a.AmountRecovered, a.Status.ToString(),
        a.DuesType.ToString(), a.OrderId, a.PaymentMode,
        a.Recoveries.OrderByDescending(r => r.RecoveryDate).Select(r => new EmployeeAdvanceRecoveryDto(r.Id, r.Amount, r.RecoveryDate, r.PaymentMode)).ToList());
}