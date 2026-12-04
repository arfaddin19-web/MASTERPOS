using MasterPOS.Application.Common;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Workforce;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Workforce;

/// <summary>
/// Drives the Payroll tab's "Run Payroll" button (Monthly) and the separate
/// once-a-year Festival Bonus batch (FestivalBonus) — same PayrollRun/
/// PayrollRunLine shape, different calculations. A Monthly run computes one
/// line per active employee: Basic earned per attended day (Present/Late/
/// OnLeave) ÷ calendar days in the month — no attendance records means nothing
/// earned for the period — plus Overtime from Attendance.OvertimeHours (only
/// when PayrollSettings.OvertimeEnabled), PF/SSF employee+employer rates
/// (only when enabled), TDS via the company's own TaxSlabs table (only when
/// enabled), and an Advance deduction capped at that line's own gross pay —
/// with the staff dining tab (DuesType.StaffCredit) folded in the same way
/// whenever PayrollSettings.StaffCreditDeductionEnabled says so. Every rate/
/// toggle comes from PayrollSettings, read live at compute time — nothing here
/// is a hardcoded policy. A run moves Draft → Calculated → Reviewed → Approved →
/// Paid; it can be recomputed until it is Approved, and only a Paid run
/// actually recovers the advances + staff credits and posts the journal.
/// </summary>
public class PayrollRunService : IPayrollRunService
{
    // Standard-day assumption for turning a daily rate into an hourly OT
    // rate. No shift-hours-per-day policy exists elsewhere in the schema,
    // so it's a documented default, not a guess hidden in the math.
    private const decimal StandardHoursPerDay = 8m;

    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public PayrollRunService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    public async Task<PayrollRunDto> CreateAsync(CreatePayrollRunRequest request, CancellationToken ct = default)
    {
        if (request.PeriodMonth is < 1 or > 12)
            throw new AppException("Period month must be between 1 and 12.");
        var runType = ParseRunType(request.RunType);

        if (!await _db.Branches.AnyAsync(b => b.Id == request.BranchId && b.CompanyId == _currentUser.CompanyId && !b.IsDeleted, ct))
            throw new AppException("The selected branch does not exist.");

        var settings = await GetOrCreateSettingsAsync(ct);
        if (runType == PayrollRunType.FestivalBonus && !settings.FestivalBonusEnabled)
            throw new AppException("Festival Bonus is turned off in Payroll Settings — enable it first.");

        // A scoped run (a chosen employee list) is what pays a late salary or a
        // resigned employee's settlement. It may only cover staff who are not
        // already inside an existing run for the period, or paying it would
        // double-pay them. The full-month run keeps its one-run-per-period rule.
        var requestedIds = (request.EmployeeIds ?? Array.Empty<Guid>())
            .Where(id => id != Guid.Empty).Distinct().ToList();
        var existingRuns = await _db.PayrollRuns
            .Where(r => r.BranchId == request.BranchId && r.PeriodYear == request.PeriodYear &&
                r.PeriodMonth == request.PeriodMonth && r.RunType == runType && !r.IsDeleted &&
                r.Status != PayrollRunStatus.Cancelled)
            .Include(r => r.Lines)
            .ToListAsync(ct);
        if (requestedIds.Count == 0)
        {
            if (existingRuns.Count > 0)
                throw new AppException($"A {runType} run for {request.PeriodMonth:00}/{request.PeriodYear} already exists for this branch.");
        }
        else
        {
            var alreadyCovered = existingRuns.SelectMany(r => r.Lines).Select(l => l.EmployeeId).Intersect(requestedIds).ToList();
            if (alreadyCovered.Count > 0)
            {
                var names = await _db.Employees
                    .Where(e => alreadyCovered.Contains(e.Id))
                    .Select(e => e.FullName)
                    .ToListAsync(ct);
                throw new AppException($"{string.Join(", ", names)} already have a {runType} run for " +
                    $"{request.PeriodMonth:00}/{request.PeriodYear} — cancel that run first.");
            }
        }

        var run = new PayrollRun
        {
            CompanyId = _currentUser.CompanyId,
            BranchId = request.BranchId,
            PeriodMonth = request.PeriodMonth,
            PeriodYear = request.PeriodYear,
            RunType = runType,
            Status = PayrollRunStatus.Draft,
        };
        _db.PayrollRuns.Add(run);
        await _db.SaveChangesAsync(ct);

        await GenerateLinesAsync(run, settings, requestedIds, ct);
        return ToDto(await GetOwnedAsync(run.Id, ct));
    }

    public async Task<PayrollRunDto> RecomputeAsync(Guid id, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(id, ct);
        EnsureRecomputable(run);
        var settings = await GetOrCreateSettingsAsync(ct);

        // Recompute the run's own employees — a scoped run must never silently
        // expand into a full-month run for everyone else.
        var lineEmployeeIds = run.Lines.Select(l => l.EmployeeId).Distinct().ToList();

        _db.PayrollRunLines.RemoveRange(run.Lines);
        await _db.SaveChangesAsync(ct);

        await GenerateLinesAsync(run, settings, lineEmployeeIds, ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<PayrollRunDto> CalculateAsync(Guid id, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(id, ct);
        EnsureExactly(run, PayrollRunStatus.Draft, "calculated");
        if (run.Lines.Count == 0)
            throw new AppException("This run has no lines to calculate — recompute it first.");

        run.Status = PayrollRunStatus.Calculated;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Calculated", "Workforce.PayrollRuns", run.Id,
            $"calculated {run.RunType} payroll for {run.PeriodMonth:00}/{run.PeriodYear}", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<PayrollRunDto> ReviewAsync(Guid id, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(id, ct);
        EnsureExactly(run, PayrollRunStatus.Calculated, "reviewed");
        if (run.Lines.Count == 0)
            throw new AppException("This run has no lines to review — recompute it first.");

        run.Status = PayrollRunStatus.Reviewed;
        run.ReviewedByUserId = _currentUser.UserId;
        run.ReviewedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Reviewed", "Workforce.PayrollRuns", run.Id,
            $"reviewed {run.RunType} payroll for {run.PeriodMonth:00}/{run.PeriodYear}", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<PayrollRunDto> ApproveAsync(Guid id, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(id, ct);
        EnsureExactly(run, PayrollRunStatus.Reviewed, "approved");
        await EnsureCanApproveAsync(ct);
        ValidateNoPendingLines(run);

        run.Status = PayrollRunStatus.Approved;
        run.ApprovedByUserId = _currentUser.UserId;
        run.ApprovedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Approved", "Workforce.PayrollRuns", run.Id,
            $"approved {run.RunType} payroll for {run.PeriodMonth:00}/{run.PeriodYear}", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<PayrollRunDto> PayAsync(Guid id, PayPayrollRunRequest request, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(id, ct);
        EnsureExactly(run, PayrollRunStatus.Approved, "paid");
        await EnsureCanApproveAsync(ct);
        if (run.Lines.Count == 0)
            throw new AppException("This run has no lines to pay — recompute it first.");

        // The disbursement choice — Cash credits the Cash ledger, Bank credits
        // the chosen bank ledger account.
        var mode = string.IsNullOrWhiteSpace(request.PaymentMode) ? "Cash" : request.PaymentMode.Trim();
        if (mode is not ("Cash" or "Bank"))
            throw new AppException("Payment mode must be Cash or Bank.");
        Guid? bankAccountId = null;
        if (mode == "Bank")
        {
            if (request.BankAccountId is null || request.BankAccountId == Guid.Empty)
                throw new AppException("Select a bank account to pay from.");
            var allowed = (await ListBankAccountsAsync(ct)).Select(a => a.Id).ToHashSet();
            if (!allowed.Contains(request.BankAccountId.Value))
                throw new AppException("The selected account is not a bank ledger account.");
            bankAccountId = request.BankAccountId.Value;
        }

        // A Monthly run is a full-month settlement: it can only be paid once
        // every day of the period has passed. Festival Bonus is a once-a-year
        // payment and isn't month-gated by definition. A scoped run — one
        // employee paid late or a resigned employee's settlement — covers fewer
        // people than the branch's active headcount and can be paid anytime:
        // its salary is for days already worked, not the whole month.
        if (run.RunType == PayrollRunType.Monthly)
        {
            var activeCount = await _db.Employees.CountAsync(e =>
                e.CompanyId == _currentUser.CompanyId && e.BranchId == run.BranchId && e.IsActive && !e.IsDeleted, ct);
            var isFullRun = activeCount > 0 && run.Lines.Count >= activeCount;
            if (isFullRun)
            {
                var periodEnd = new DateOnly(run.PeriodYear, run.PeriodMonth,
                    DateTime.DaysInMonth(run.PeriodYear, run.PeriodMonth));
                if (DateOnly.FromDateTime(DateTime.UtcNow) < periodEnd)
                    throw new AppException($"The {run.PeriodMonth:00}/{run.PeriodYear} payroll period has not ended yet — " +
                        "payroll can only be paid after the month is complete.");
            }
        }

        // Everything about paying moves money: dues recovery, the payroll
        // journal and the status flip must land together or not at all — an
        // entry that recovers advances but fails to post the journal would
        // leave the books out of balance with the run half-paid.
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        foreach (var line in run.Lines.Where(l => l.AdvanceDeductionAmount > 0))
            await RecoverDuesAsync(line.EmployeeId, line.AdvanceDeductionAmount, DuesType.Advance, ct);
        foreach (var line in run.Lines.Where(l => l.StaffCreditDeductionAmount > 0))
            await RecoverDuesAsync(line.EmployeeId, line.StaffCreditDeductionAmount, DuesType.StaffCredit, ct);

        run.Status = PayrollRunStatus.Paid;
        run.RunAtUtc = DateTime.UtcNow;
        run.PaidAtUtc = DateTime.UtcNow;
        run.PaymentMode = mode;
        await _db.SaveChangesAsync(ct);

        await PostPayrollJournalAsync(run, bankAccountId, ct);
        await tx.CommitAsync(ct);

        await _auditLogger.LogAsync("Paid", "Workforce.PayrollRuns", run.Id,
            $"paid {run.RunType} payroll for {run.PeriodMonth:00}/{run.PeriodYear} from {mode}", ct);

        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<PayrollRunDto> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(id, ct);
        if (run.Status is not (PayrollRunStatus.Draft or PayrollRunStatus.Calculated or PayrollRunStatus.Reviewed))
            throw new AppException($"This payroll run is {run.Status} and can no longer be cancelled.");

        run.Status = PayrollRunStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Cancelled", "Workforce.PayrollRuns", run.Id,
            $"cancelled {run.RunType} payroll run for {run.PeriodMonth:00}/{run.PeriodYear}", ct);
        return ToDto(await GetOwnedAsync(id, ct));
    }

    public async Task<PayrollRunDto> GetAsync(Guid id, CancellationToken ct = default)
        => ToDto(await GetOwnedAsync(id, ct));

    public async Task<IReadOnlyList<PayrollRunDto>> ListAsync(Guid? branchId = null, CancellationToken ct = default)
    {
        var query = _db.PayrollRuns
            .Include(r => r.Branch)
            .Include(r => r.Lines).ThenInclude(l => l.Employee)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted);
        if (branchId is { } b) query = query.Where(r => r.BranchId == b);

        var runs = await query.OrderByDescending(r => r.PeriodYear).ThenByDescending(r => r.PeriodMonth).ToListAsync(ct);
        return runs.Select(ToDto).ToList();
    }

    public async Task<PayrollPayslipsDto> GetPayslipsAsync(Guid runId, CancellationToken ct = default)
    {
        var run = await GetOwnedAsync(runId, ct);
        var company = await _db.Companies.SingleOrDefaultAsync(c => c.Id == _currentUser.CompanyId, ct)
            ?? throw new AppException("Company profile not found.");

        var taxLabel = company.TaxRegistrationType == TaxRegistrationType.Vat ? "VAT No." : "PAN No.";
        var payslips = run.Lines
            .OrderBy(l => l.Employee.FullName)
            .Select(l => new PayrollPayslipDto(
                l.EmployeeId, l.Employee.FullName, l.Employee.RoleTitle,
                l.Employee.MaritalStatus.ToString(), l.Employee.JoinDate, l.Employee.BasicSalary,
                l.BasicAmount, l.LossOfPayAmount, l.LateDeductionAmount,
                l.AllowancesAmount, l.OvertimeAmount, l.DeductionsAmount,
                l.AdvanceDeductionAmount, l.StaffCreditDeductionAmount,
                l.PfEmployeeAmount, l.PfEmployerAmount,
                l.SsfEmployeeAmount, l.SsfEmployerAmount, l.TdsAmount, l.NetPayAmount,
                l.PaidDays, l.AbsentDays, l.TotalDays, l.LineStatus.ToString()))
            .ToList();

        return new PayrollPayslipsDto(
            run.Id, run.RunType.ToString(), run.PeriodMonth, run.PeriodYear,
            run.Status.ToString(), run.RunAtUtc,
            company.Name, taxLabel, company.VatRegistrationNumber,
            run.Branch.Name, run.Branch.City, run.Branch.Address, run.Branch.Phone,
            payslips);
    }

    /// <summary>Recovers `amount` from the employee's oldest outstanding dues of
    /// one type first (FIFO by date), spreading it across as many as needed.
    /// Cash advances and staff dining credits are walked separately so the
    /// per-type deduction amounts published on the run line are exactly the
    /// amounts recovered into each ledger, whichever recovery order the
    /// employee's debts happened to fall in.</summary>
    private async Task RecoverDuesAsync(Guid employeeId, decimal amount, DuesType duesType, CancellationToken ct)
    {
        var openDues = await _db.EmployeeAdvances
            .Where(a => a.EmployeeId == employeeId && a.DuesType == duesType
                && a.Status != AdvanceStatus.Recovered && !a.IsDeleted)
            .OrderBy(a => a.AdvanceDate)
            .ToListAsync(ct);

        var remaining = amount;
        foreach (var due in openDues)
        {
            if (remaining <= 0) break;
            var balance = due.Amount - due.AmountRecovered;
            var recover = Math.Min(balance, remaining);
            due.AmountRecovered += recover;
            due.Status = due.AmountRecovered >= due.Amount ? AdvanceStatus.Recovered : AdvanceStatus.PartiallyRecovered;
            remaining -= recover;
        }
    }

    /// <summary>
    /// Posts the completed run as a single, immediately-posted journal entry:
    /// debit the full cost of employment (gross wages + employer PF/SSF),
    /// credit bank/cash for the net pay actually disbursed, credit the PF,
    /// SSF and TDS liability accounts for every withheld employee + employer
    /// contribution, and credit Employee Advances for the amounts recovered
    /// from outstanding advances this period. The cash line is the balancing
    /// residual so a cent of per-line rounding across the run can never throw
    /// the entry out of balance. The chart accounts are created on demand,
    /// so auto-posting works even before the Chart of Accounts is fully set up.
    /// </summary>
    private async Task PostPayrollJournalAsync(PayrollRun run, Guid? bankAccountId, CancellationToken ct)
    {
        var grossWages = run.Lines.Sum(l => l.BasicAmount + l.AllowancesAmount + l.OvertimeAmount);
        var employeePf = run.Lines.Sum(l => l.PfEmployeeAmount);
        var employerPf = run.Lines.Sum(l => l.PfEmployerAmount);
        var employeeSsf = run.Lines.Sum(l => l.SsfEmployeeAmount);
        var employerSsf = run.Lines.Sum(l => l.SsfEmployerAmount);
        var tds = run.Lines.Sum(l => l.TdsAmount);
        var advances = run.Lines.Sum(l => l.AdvanceDeductionAmount);
        var staffCredits = run.Lines.Sum(l => l.StaffCreditDeductionAmount);

        var wagesToDebit = Math.Round(grossWages + employerPf + employerSsf, 2);
        var pfToCredit = Math.Round(employeePf + employerPf, 2);
        var ssfToCredit = Math.Round(employeeSsf + employerSsf, 2);
        var tdsToCredit = Math.Round(tds, 2);
        var advancesToCredit = Math.Round(advances, 2);
        var staffCreditsToCredit = Math.Round(staffCredits, 2);
        // Whatever this total came to, the difference lands on bank/cash, so
        // debits always equal credits — never fails a posting over rounding.
        var bankToCredit = wagesToDebit - (pfToCredit + ssfToCredit + tdsToCredit + advancesToCredit + staffCreditsToCredit);

        // Nothing earned, nothing withheld, nothing to post — a zero payroll
        // needs no entry (and every line would violate OneSided anyway).
        if (wagesToDebit == 0m) return;

        var wagesAccount = await GetOrCreateAccountAsync("Salaries & Wages", AccountType.Expense, ct);
        var pfAccount = await GetOrCreateAccountAsync("PF Payable", AccountType.Liability, ct);
        var ssfAccount = await GetOrCreateAccountAsync("SSF Payable", AccountType.Liability, ct);
        var tdsAccount = await GetOrCreateAccountAsync("TDS Payable", AccountType.Liability, ct);
        var advancesAccount = await GetOrCreateAccountAsync("Employee Advances", AccountType.Asset, ct);
        var staffCreditAccount = await GetOrCreateAccountAsync("Staff Credit Receivable", AccountType.Asset, ct);
        // The disbursement credit: Cash by default, or the bank ledger the
        // approver chose at pay time. The account is already validated in
        // PayAsync, so this is a straight lookup.
        var outAccount = bankAccountId is null
            ? await GetOrCreateAccountAsync("Cash", AccountType.Asset, ct)
            : await _db.ChartOfAccounts.SingleAsync(a => a.Id == bankAccountId, ct);
        var outName = bankAccountId is null ? "Cash" : outAccount.Name;

        // Only non-zero legs are emitted — a zero-amount credit line would
        // break the one-sided-legs rule on the journal entry table.
        var lines = new List<JournalEntryLine>
        {
            new() { Id = Guid.NewGuid(), AccountId = wagesAccount.Id, DebitAmount = wagesToDebit, LineNarration = "Gross wages + employer PF/SSF" },
        };
        if (bankToCredit > 0m)
            lines.Add(new() { Id = Guid.NewGuid(), AccountId = outAccount.Id, CreditAmount = bankToCredit, LineNarration = $"Net salary paid — {outName}" });
        if (pfToCredit > 0m)
            lines.Add(new() { Id = Guid.NewGuid(), AccountId = pfAccount.Id, CreditAmount = pfToCredit, LineNarration = "PF withheld + employer" });
        if (ssfToCredit > 0m)
            lines.Add(new() { Id = Guid.NewGuid(), AccountId = ssfAccount.Id, CreditAmount = ssfToCredit, LineNarration = "SSF withheld + employer" });
        if (tdsToCredit > 0m)
            lines.Add(new() { Id = Guid.NewGuid(), AccountId = tdsAccount.Id, CreditAmount = tdsToCredit, LineNarration = "TDS withheld" });
        if (advancesToCredit > 0m)
            lines.Add(new() { Id = Guid.NewGuid(), AccountId = advancesAccount.Id, CreditAmount = advancesToCredit, LineNarration = "Advances recovered" });
        if (staffCreditsToCredit > 0m)
            lines.Add(new() { Id = Guid.NewGuid(), AccountId = staffCreditAccount.Id, CreditAmount = staffCreditsToCredit, LineNarration = "Staff dining credit recovered" });

        var entry = new JournalEntry
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            BranchId = run.BranchId,
            JournalNumber = await GenerateJournalNumberAsync(ct),
            EntryDate = DateOnly.FromDateTime(DateTime.UtcNow),
            Narration = $"Payroll {run.RunType} — {run.PeriodMonth:00}/{run.PeriodYear} ({run.Lines.Count} employee(s))",
            VoucherType = VoucherTypes.Payroll,
            Status = DocumentStatus.Posted,
            Lines = lines,
        };
        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id,
            $"auto-posted payroll journal {entry.JournalNumber} (Rs. {wagesToDebit:0.00})", ct);
    }

    /// <summary>Finds a live chart account by name for this company, or
    /// creates one (non-system) when absent — the "auto" in auto-posting.</summary>
    private async Task<ChartOfAccount> GetOrCreateAccountAsync(string name, AccountType type, CancellationToken ct)
    {
        var account = await _db.ChartOfAccounts
            .SingleOrDefaultAsync(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted && a.Name == name, ct);
        if (account is not null) return account;

        account = new ChartOfAccount
        {
            Id = Guid.NewGuid(),
            CompanyId = _currentUser.CompanyId,
            Name = name,
            AccountType = type,
        };
        _db.ChartOfAccounts.Add(account);
        await _db.SaveChangesAsync(ct);
        return account;
    }

    /// <summary>Shares the manual entry numbering space — the same "JE-" prefix
    /// and default offset JournalEntryService uses — so the two writers can
    /// never collide on a number.</summary>
    private async Task<string> GenerateJournalNumberAsync(CancellationToken ct)
    {
        const string prefix = "JE-";
        var companyId = _currentUser.CompanyId;
        var numbers = await _db.JournalEntries
            .Where(j => j.CompanyId == companyId && j.JournalNumber.StartsWith(prefix))
            .Select(j => j.JournalNumber)
            .ToListAsync(ct);

        var next = numbers
            .Select(n => int.TryParse(n.AsSpan(prefix.Length), out var num) ? num : 0)
            .DefaultIfEmpty(400)
            .Max() + 1;

        return $"{prefix}{next}";
    }

    private async Task GenerateLinesAsync(PayrollRun run, PayrollSettings settings, IReadOnlyList<Guid>? requestedEmployeeIds, CancellationToken ct)
    {
        List<Employee> employees;
        if (requestedEmployeeIds is null || requestedEmployeeIds.Count == 0)
        {
            employees = await _db.Employees
                .Where(e => e.CompanyId == _currentUser.CompanyId && e.BranchId == run.BranchId && e.IsActive && !e.IsDeleted)
                .ToListAsync(ct);
        }
        else
        {
            var ids = requestedEmployeeIds.Distinct().ToList();
            employees = await _db.Employees
                .Where(e => e.CompanyId == _currentUser.CompanyId && e.BranchId == run.BranchId && ids.Contains(e.Id) && !e.IsDeleted)
                .ToListAsync(ct);
            var missing = ids.Where(id => employees.All(e => e.Id != id)).ToList();
            if (missing.Count > 0)
                throw new AppException("One or more selected employees were not found on this branch.");
        }
        if (employees.Count == 0) return;

        if (run.RunType == PayrollRunType.FestivalBonus)
        {
            await GenerateFestivalBonusLinesAsync(run, employees, settings, ct);
            return;
        }

        var daysInMonth = DateTime.DaysInMonth(run.PeriodYear, run.PeriodMonth);
        var periodStart = new DateOnly(run.PeriodYear, run.PeriodMonth, 1);
        var periodEnd = new DateOnly(run.PeriodYear, run.PeriodMonth, daysInMonth);

        var employeeIds = employees.Select(e => e.Id).ToList();
        // Only finalized attendance is the official payroll source — the whole
        // "finalize the month, then run payroll" rule. Employees whose month
        // hasn't been verified & locked get a pending line with nothing earned.
        var finalizedEmployeeIds = (await _db.AttendanceFinalizations
            .Where(f => employeeIds.Contains(f.EmployeeId) && f.PeriodMonth == run.PeriodMonth
                && f.PeriodYear == run.PeriodYear && f.Status == AttendanceFinalizationStatus.Finalized && !f.IsDeleted)
            .Select(f => f.EmployeeId)
            .ToListAsync(ct))
            .ToHashSet();
        var attendanceByEmployee = (await _db.Attendances
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.AttendanceDate >= periodStart && a.AttendanceDate <= periodEnd && !a.IsDeleted)
            .ToListAsync(ct))
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var outstandingAdvanceByEmployee = (await _db.EmployeeAdvances
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.DuesType == DuesType.Advance
                && a.Status != AdvanceStatus.Recovered && !a.IsDeleted)
            .ToListAsync(ct))
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount - a.AmountRecovered));
        var outstandingCreditByEmployee = (await _db.EmployeeAdvances
            .Where(a => employeeIds.Contains(a.EmployeeId) && a.DuesType == DuesType.StaffCredit
                && a.Status != AdvanceStatus.Recovered && !a.IsDeleted)
            .ToListAsync(ct))
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount - a.AmountRecovered));
        var salaryStructureByEmployee = (await _db.EmployeeSalaryStructures
            .Include(s => s.SalaryComponent)
            .Where(s => employeeIds.Contains(s.EmployeeId) && !s.IsDeleted &&
                s.SalaryComponent.IsActive && !s.SalaryComponent.IsDeleted)
            .ToListAsync(ct))
            .GroupBy(s => s.EmployeeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var taxSlabs = settings.TdsEnabled
            ? await _db.TaxSlabs.Where(s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted).OrderBy(s => s.LowerBound).ToListAsync(ct)
            : new List<TaxSlab>();

        foreach (var employee in employees)
        {
            var records = attendanceByEmployee.GetValueOrDefault(employee.Id, new List<Attendance>());
            // Payroll only ever reads the finalized month — unverified attendance
            // is "AttendancePending" (nothing earned) no matter how many days have
            // been marked. Once finalized, Basic is the FULL monthly basic and
            // whatever the worked days didn't earn is spelled out as an explicit
            // Loss of Pay deduction (marked Absent + unmarked days, all equally
            // unpaid), so the payslip reads "Basic (full) − LOP" instead of a
            // mysterious pre-shrunk Basic. Late marks keep their full paid day
            // but are additionally charged per-late-minute past the grace period.
            var isFinalized = finalizedEmployeeIds.Contains(employee.Id);
            var paidDays = isFinalized
                ? records.Count(a => a.Status is AttendanceStatus.Present or AttendanceStatus.Late or AttendanceStatus.OnLeave)
                : 0;
            var absentCount = isFinalized
                ? records.Count(a => a.Status == AttendanceStatus.Absent)
                : 0;
            var overtimeHours = records.Sum(a => a.OvertimeHours);

            var dailyRate = daysInMonth > 0 ? employee.BasicSalary / daysInMonth : 0m;
            var basicAmount = isFinalized ? employee.BasicSalary : 0m;
            var lossOfPayAmount = isFinalized
                ? Math.Max(0m, Math.Round((daysInMonth - paidDays) * dailyRate, 2))
                : 0m;
            var lateDeductionAmount = isFinalized
                ? ComputeLateDeduction(records, employee.ShiftStart, dailyRate, settings.LateGraceMinutes)
                : 0m;
            // The earned slice of Basic — full Basic minus Loss of Pay — is the
            // base the statutory percentages (PF/SSF) and tax sit on.
            var earnedBasic = Math.Max(0m, basicAmount - lossOfPayAmount);

            var overtimeAmount = 0m;
            if (settings.OvertimeEnabled && isFinalized)
            {
                var otHourRate = Math.Round(dailyRate / StandardHoursPerDay * settings.OvertimeMultiplier, 2);
                overtimeAmount = Math.Round(overtimeHours * otHourRate, 2);
            }

            // The employee's salary structure: Earnings fold into allowances,
            // Deductions reduce pay before net — both live on the run line.
            var structureRows = salaryStructureByEmployee.GetValueOrDefault(employee.Id, new List<EmployeeSalaryStructure>());
            var allowances = structureRows
                .Where(r => r.SalaryComponent.ComponentType == SalaryComponentType.Earning)
                .Sum(r => r.SalaryComponent.IsPercent ? employee.BasicSalary * r.Value / 100m : r.Value);
            var deductions = structureRows
                .Where(r => r.SalaryComponent.ComponentType == SalaryComponentType.Deduction)
                .Sum(r => r.SalaryComponent.IsPercent ? employee.BasicSalary * r.Value / 100m : r.Value);
            var allowancesAmount = isFinalized ? Math.Round(allowances, 2) : 0m;
            var deductionsAmount = isFinalized ? Math.Round(deductions, 2) : 0m;

            decimal pfEmployeeAmount = 0m, pfEmployerAmount = 0m;
            if (settings.PfEnabled)
            {
                pfEmployeeAmount = Math.Round(earnedBasic * settings.PfEmployeePercent / 100m, 2);
                pfEmployerAmount = Math.Round(earnedBasic * settings.PfEmployerPercent / 100m, 2);
            }

            decimal ssfEmployeeAmount = 0m, ssfEmployerAmount = 0m;
            if (settings.SsfEnabled)
            {
                ssfEmployeeAmount = Math.Round(earnedBasic * settings.SsfEmployeePercent / 100m, 2);
                ssfEmployerAmount = Math.Round(earnedBasic * settings.SsfEmployerPercent / 100m, 2);
            }

            var tdsAmount = 0m;
            if (settings.TdsEnabled)
            {
                // PF/SSF employee contributions are pre-tax deductible — a
                // standard, defensible simplification, not a guess: both
                // schemes exist specifically as tax-advantaged retirement
                // savings under Nepali law.
                var monthlyTaxable = Math.Max(0m, earnedBasic + allowancesAmount + overtimeAmount - pfEmployeeAmount - ssfEmployeeAmount);
                tdsAmount = ComputeMonthlyTds(monthlyTaxable, employee.MaritalStatus, taxSlabs);
            }

            var grossEarnings = basicAmount + allowancesAmount + overtimeAmount;
            var unpaidDeductions = lossOfPayAmount + lateDeductionAmount;
            // Everything the employee owes folds into one capped deduction:
            // cash advances always count; the staff dining tab only when the
            // company turned on payroll recovery for it. Deducting advances
            // first keeps the cash debt ahead in line, the rest pays credits.
            var outstandingAdvance = outstandingAdvanceByEmployee.GetValueOrDefault(employee.Id, 0m);
            var outstandingCredit = settings.StaffCreditDeductionEnabled
                ? outstandingCreditByEmployee.GetValueOrDefault(employee.Id, 0m)
                : 0m;
            var beforeDues = Math.Max(0m,
                grossEarnings - unpaidDeductions - pfEmployeeAmount - ssfEmployeeAmount - tdsAmount - deductionsAmount);
            var totalDeduction = Math.Min(outstandingAdvance + outstandingCredit, beforeDues);
            var advanceDeduction = Math.Min(outstandingAdvance, totalDeduction);
            var creditDeduction = totalDeduction - advanceDeduction;
            var netPayAmount = beforeDues - totalDeduction;

            var lineStatus = !isFinalized
                ? PayrollLineStatus.AttendancePending
                : lossOfPayAmount > 0m
                    ? PayrollLineStatus.LeaveDeduction
                    : PayrollLineStatus.Ready;

            _db.PayrollRunLines.Add(new PayrollRunLine
            {
                PayrollRunId = run.Id,
                EmployeeId = employee.Id,
                BasicAmount = basicAmount,
                LossOfPayAmount = lossOfPayAmount,
                LateDeductionAmount = lateDeductionAmount,
                AllowancesAmount = allowancesAmount,
                DeductionsAmount = deductionsAmount,
                OvertimeAmount = overtimeAmount,
                PfEmployeeAmount = pfEmployeeAmount,
                PfEmployerAmount = pfEmployerAmount,
                SsfEmployeeAmount = ssfEmployeeAmount,
                SsfEmployerAmount = ssfEmployerAmount,
                TdsAmount = tdsAmount,
                AdvanceDeductionAmount = advanceDeduction,
                StaffCreditDeductionAmount = creditDeduction,
                NetPayAmount = netPayAmount,
                PaidDays = paidDays,
                AbsentDays = absentCount,
                TotalDays = daysInMonth,
                LineStatus = lineStatus,
            });
        }

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Minute-wise late-charge deduction: every Late record with a
    /// recorded check-in time is measured against the employee's shift start;
    /// minutes inside the grace window cost nothing, everything past it is
    /// charged at the employee's monthly salary per minute (daily rate ÷
    /// standard hours ÷ 60), and one occurrence can never lose more than a
    /// single day's pay. Late marks without a check-in time (e.g. manually
    /// logged with no clocked time) earn the paid day with no minute charge —
    /// there's no evidence to charge against. Returns the rounded total for
    /// the employee's month.</summary>
    private static decimal ComputeLateDeduction(
        IReadOnlyList<Attendance> records, TimeOnly? shiftStart, decimal dailyRate, int graceMinutes)
    {
        if (shiftStart is not { } start) return 0m;
        var minuteRate = dailyRate / StandardHoursPerDay / 60m;
        if (minuteRate <= 0m) return 0m;
        var maxWorkMinutes = (long)(StandardHoursPerDay * 60m);

        decimal total = 0m;
        foreach (var late in records.Where(r => r.Status == AttendanceStatus.Late && r.CheckInAtUtc != null))
        {
            // Real check-ins live in UTC; manually entered times arrive as
            // wall-clock (Unspecified kind). Either way, compare in local time.
            var checkIn = late.CheckInAtUtc!.Value.Kind == DateTimeKind.Utc
                ? late.CheckInAtUtc.Value.ToLocalTime()
                : late.CheckInAtUtc.Value;

            var minutes = (decimal)(checkIn.TimeOfDay - start.ToTimeSpan()).TotalMinutes;
            if (minutes < 0m)
            {
                // A night-shift start rolls over midnight, so a late arrival
                // can land earlier in wall-clock than the start time; a day
                // shift never can (that's just arriving early = on time).
                minutes = start.Hour >= 12 ? minutes + 1440m : 0m;
            }
            if (minutes <= 0m) continue;

            var penalty = Math.Max(0m, minutes - graceMinutes);
            if (penalty <= 0m) continue;

            var capped = Math.Min(penalty, maxWorkMinutes);
            total += capped * minuteRate;
        }
        return Math.Round(total, 2);
    }

    /// <summary>Annualizes this month's taxable pay (×12), walks the
    /// progressive slab table for the employee's marital status, then
    /// divides the resulting annual tax back down to a monthly figure. This
    /// is the standard small-business simplification — it assumes the
    /// month's pay repeats all year — not a cumulative year-to-date
    /// withholding calculation; a bonus month will over-withhold slightly
    /// and true up at year end, same as most simple payroll tools.</summary>
    private static decimal ComputeMonthlyTds(decimal monthlyTaxable, MaritalStatus status, List<TaxSlab> allSlabs)
    {
        var slabs = allSlabs.Where(s => s.MaritalStatus == status).OrderBy(s => s.LowerBound).ToList();
        if (slabs.Count == 0) return 0m;

        var annualTaxable = monthlyTaxable * 12m;
        var annualTax = 0m;
        foreach (var slab in slabs)
        {
            if (annualTaxable <= slab.LowerBound) break;
            var bandTop = slab.UpperBound is { } upper ? Math.Min(upper, annualTaxable) : annualTaxable;
            var bandAmount = bandTop - slab.LowerBound;
            if (bandAmount <= 0) continue;
            annualTax += bandAmount * slab.RatePercent / 100m;
        }

        return Math.Round(annualTax / 12m, 2);
    }

    /// <summary>The once-a-year Festival Bonus batch — no attendance/OT/PF/
    /// SSF/TDS logic at all, just Basic Salary × FestivalBonusPercent per
    /// active employee, carried in AllowancesAmount since a bonus is exactly
    /// that: an allowance, not wages.</summary>
    private Task GenerateFestivalBonusLinesAsync(PayrollRun run, List<Employee> employees, PayrollSettings settings, CancellationToken ct)
    {
        foreach (var employee in employees)
        {
            var bonus = Math.Round(employee.BasicSalary * settings.FestivalBonusPercent / 100m, 2);
            _db.PayrollRunLines.Add(new PayrollRunLine
            {
                PayrollRunId = run.Id,
                EmployeeId = employee.Id,
                BasicAmount = 0m,
                AllowancesAmount = bonus,
                NetPayAmount = bonus,
                LineStatus = PayrollLineStatus.Ready,
            });
        }
        return _db.SaveChangesAsync(ct);
    }

    private async Task<PayrollSettings> GetOrCreateSettingsAsync(CancellationToken ct)
    {
        var settings = await _db.PayrollSettings.SingleOrDefaultAsync(
            s => s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct);
        if (settings is not null) return settings;

        settings = new PayrollSettings { CompanyId = _currentUser.CompanyId };
        _db.PayrollSettings.Add(settings);
        await _db.SaveChangesAsync(ct);
        return settings;
    }

    /// <summary>Every ledger account the "paid from Bank" choice may credit:
    /// the Bank root account plus each sub-account hanging underneath it in
    /// the chart of accounts (the wallet bank books read in reconciliation).</summary>
    public async Task<IReadOnlyList<PayrollBankAccountDto>> ListBankAccountsAsync(CancellationToken ct = default)
    {
        var all = await _db.ChartOfAccounts
            .Where(a => a.CompanyId == _currentUser.CompanyId && !a.IsDeleted)
            .Select(a => new { a.Id, a.Name, a.AccountType, a.ParentAccountId })
            .ToListAsync(ct);

        var root = all.FirstOrDefault(a => a.Name == "Bank" && a.AccountType == AccountType.Asset);
        if (root is null) return Array.Empty<PayrollBankAccountDto>();

        var result = new List<PayrollBankAccountDto> { new(root.Id, root.Name) };
        void Walk(Guid? parentId)
        {
            foreach (var child in all.Where(c => c.ParentAccountId == parentId).OrderBy(c => c.Name))
            {
                result.Add(new PayrollBankAccountDto(child.Id, child.Name));
                Walk(child.Id);
            }
        }
        Walk(root.Id);
        return result;
    }

    private static PayrollRunType ParseRunType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return PayrollRunType.Monthly;
        if (!Enum.TryParse<PayrollRunType>(value, ignoreCase: true, out var parsed))
            throw new AppException($"Unknown run type '{value}'.");
        return parsed;
    }

    private static void EnsureExactly(PayrollRun run, PayrollRunStatus expected, string action)
    {
        if (run.Status != expected)
            throw new AppException($"This payroll run is {run.Status} — it can only be {action} when {expected}.");
    }

    private static void EnsureRecomputable(PayrollRun run)
    {
        if (run.Status is not (PayrollRunStatus.Draft or PayrollRunStatus.Calculated or PayrollRunStatus.Reviewed))
            throw new AppException($"This payroll run is {run.Status} and can no longer be changed.");
    }

    private static void ValidateNoPendingLines(PayrollRun run)
    {
        var pending = run.Lines.Where(l => l.LineStatus == PayrollLineStatus.AttendancePending).ToList();
        if (pending.Count == 0) return;
        var names = string.Join(", ", pending.Select(l => l.Employee.FullName));
        throw new AppException($"Cannot approve — attendance is not finalized for: {names}. " +
            "Verify those months under Attendance › Monthly Review & Finalize, then recompute.");
    }

    /// <summary>Separation of responsibilities: approving/paying a run is the
    /// authorizer's act, gated on the caller's role carrying the Workforce
    /// approval permission — the same gate the attendance finalize/reopen flow
    /// enforces.</summary>
    private async Task EnsureCanApproveAsync(CancellationToken ct)
    {
        var roleId = await _db.Users
            .Where(u => u.Id == _currentUser.UserId && !u.IsDeleted)
            .Select(u => u.RoleId)
            .SingleOrDefaultAsync(ct);
        if (roleId == Guid.Empty)
            throw new AppException("The approval permission could not be verified for your user.");
        var canApprove = await _db.RolePermissions.AnyAsync(
            p => p.RoleId == roleId && p.Feature == PermissionFeature.Payroll && p.CanApprove, ct);
        if (!canApprove)
            throw new AppException("You need the Payroll approval permission to approve payroll.");
    }

    private async Task<PayrollRun> GetOwnedAsync(Guid id, CancellationToken ct)
    {
        var run = await _db.PayrollRuns
            .Include(r => r.Branch)
            .Include(r => r.Lines).ThenInclude(l => l.Employee)
            .SingleOrDefaultAsync(r => r.Id == id && r.CompanyId == _currentUser.CompanyId && !r.IsDeleted, ct);
        return run ?? throw new AppException("Payroll run not found.");
    }

    private static PayrollRunDto ToDto(PayrollRun r)
    {
        var lines = r.Lines
            .OrderBy(l => l.Employee.FullName)
            .Select(l => new PayrollRunLineDto(
                l.Id, l.EmployeeId, l.Employee.FullName, l.Employee.RoleTitle,
                l.BasicAmount, l.LossOfPayAmount, l.LateDeductionAmount,
                l.AllowancesAmount, l.OvertimeAmount, l.DeductionsAmount,
                l.PfEmployeeAmount, l.PfEmployerAmount, l.SsfEmployeeAmount, l.SsfEmployerAmount,
                l.TdsAmount, l.AdvanceDeductionAmount, l.StaffCreditDeductionAmount, l.NetPayAmount, l.LineStatus.ToString(),
                l.PaidDays, l.AbsentDays, l.TotalDays))
            .ToList();

        var gross = r.Lines.Sum(l => l.BasicAmount + l.AllowancesAmount + l.OvertimeAmount);
        var net = r.Lines.Sum(l => l.NetPayAmount);

        return new PayrollRunDto(r.Id, r.BranchId, r.Branch.Name, r.PeriodMonth, r.PeriodYear, r.RunType.ToString(),
            r.Status.ToString(), r.RunAtUtc, r.ReviewedAtUtc, r.ApprovedAtUtc, r.PaidAtUtc, r.PaymentMode, gross, net, lines);
    }
}
