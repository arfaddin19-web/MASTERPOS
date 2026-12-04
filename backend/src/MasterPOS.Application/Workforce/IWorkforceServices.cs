namespace MasterPOS.Application.Workforce;

public interface IEmployeeService
{
    Task<EmployeeDto> CreateAsync(CreateEmployeeRequest request, CancellationToken ct = default);
    Task<EmployeeDto> UpdateAsync(Guid id, UpdateEmployeeRequest request, CancellationToken ct = default);
    Task<EmployeeDto> SetActiveAsync(Guid id, SetEmployeeActiveRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<EmployeeDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<EmployeeDto>> ListAsync(bool activeOnly = false, CancellationToken ct = default);
}

public interface IAttendanceService
{
    Task<AttendanceDto> CheckInAsync(CheckInRequest request, CancellationToken ct = default);
    Task<AttendanceDto> CheckOutAsync(Guid id, CancellationToken ct = default);
    /// <summary>Manual back-office mark/correction. Upserts — a second call for
    /// the same employee + date updates the existing row instead of failing on
    /// the (EmployeeId, AttendanceDate) unique index.</summary>
    Task<AttendanceDto> MarkAsync(MarkAttendanceRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<AttendanceDto>> ListAsync(
        Guid? employeeId = null, DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default);
    /// <summary>The "Today's Attendance Snapshot" card — every active employee
    /// in the caller's branch, whether or not they've been marked yet today.</summary>
    Task<IReadOnlyList<TodayAttendanceRowDto>> GetTodaySnapshotAsync(CancellationToken ct = default);
    /// <summary>The monthly attendance review — one summary row per active
    /// employee in the caller's branch (present/late/absent/leave counts, OT,
    /// marked days) plus that employee-month's verification status. This is
    /// what a manager reviews before locking the month.</summary>
    Task<IReadOnlyList<AttendanceReviewRowDto>> GetMonthlyReviewAsync(byte periodMonth, short periodYear, CancellationToken ct = default);
    /// <summary>Bulk-correction of one employee-month's status counts from the
    /// Monthly Review page (Present/Late/Absent/Leave). Only valid while the
    /// month is not finalized for that employee. Returns the refreshed row.</summary>
    Task<AttendanceReviewRowDto> UpdateMonthlyAsync(UpdateMonthlyAttendanceRequest request, CancellationToken ct = default);
    /// <summary>Verifies & locks the given employees' attendance for the month —
    /// the step that makes it the official payroll source and blocks further
    /// edits. Creating the row again (after a reopen) re-locks it.</summary>
    Task<IReadOnlyList<AttendanceFinalizationDto>> FinalizeAsync(FinalizeAttendanceRequest request, CancellationToken ct = default);
    /// <summary>Unlocks one employee-month that was finalized, tracked (who, when,
    /// reason). Editing becomes possible again until the next finalize.</summary>
    Task<AttendanceFinalizationDto> ReopenAsync(ReopenAttendanceRequest request, CancellationToken ct = default);
}

public interface ILeaveRequestService
{
    Task<LeaveRequestDto> CreateAsync(CreateLeaveRequestRequest request, CancellationToken ct = default);
    Task<LeaveRequestDto> ApproveAsync(Guid id, CancellationToken ct = default);
    Task<LeaveRequestDto> RejectAsync(Guid id, CancellationToken ct = default);
    Task<LeaveRequestDto> CancelAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<LeaveRequestDto>> ListAsync(Guid? employeeId = null, string? status = null, CancellationToken ct = default);
}

public interface IEmployeeAdvanceService
{
    Task<EmployeeAdvanceDto> CreateAsync(CreateEmployeeAdvanceRequest request, CancellationToken ct = default);
    Task<EmployeeAdvanceDto> RecordRecoveryAsync(Guid id, RecordAdvanceRecoveryRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<EmployeeAdvanceDto>> ListAsync(Guid? employeeId = null, string? status = null, string? duesType = null, CancellationToken ct = default);
}

public interface IPayrollSettingsService
{
    /// <summary>Auto-creates a default (everything off except Overtime) row
    /// on first access — there's no explicit "initialize settings" step,
    /// same as how a fresh install works before anyone visits the screen.</summary>
    Task<PayrollSettingsDto> GetAsync(CancellationToken ct = default);
    Task<PayrollSettingsDto> UpdateAsync(UpdatePayrollSettingsRequest request, CancellationToken ct = default);
}

public interface ITaxSlabService
{
    Task<IReadOnlyList<TaxSlabDto>> ListAsync(CancellationToken ct = default);
    Task<TaxSlabDto> CreateAsync(UpsertTaxSlabRequest request, CancellationToken ct = default);
    Task<TaxSlabDto> UpdateAsync(Guid id, UpsertTaxSlabRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    /// <summary>Seeds a commonly-cited recent Nepal slab structure — only
    /// when the company has zero slabs configured (never overwrites an
    /// admin's own edits). A starting point to verify against the current
    /// fiscal year's official rates, not a guarantee of them.</summary>
    Task<IReadOnlyList<TaxSlabDto>> SeedDefaultsAsync(CancellationToken ct = default);
}

public interface IPayrollRunService
{
    /// <summary>Creates the Draft run and computes the run's employee lines in
    /// the same call — the "Run Payroll" button's one action. With no employee
    /// selection the run covers every active employee; a scoped selection pays
    /// only the named staff (late payments, resignations).</summary>
    Task<PayrollRunDto> CreateAsync(CreatePayrollRunRequest request, CancellationToken ct = default);
    /// <summary>Re-runs the calculation for a run that has not been approved,
    /// picking up any attendance/advance changes recorded since it ran. Allowed
    /// while Draft, Calculated or Reviewed — an Approved (or Paid) run is final.
    /// Recompute always keeps the run's own employees, so a scoped run never
    /// expands to other staff.</summary>
    Task<PayrollRunDto> RecomputeAsync(Guid id, CancellationToken ct = default);
    /// <summary>Draft → Calculated: the calculator fixes the numbers. A run
    /// with no lines must be recomputed first.</summary>
    Task<PayrollRunDto> CalculateAsync(Guid id, CancellationToken ct = default);
    /// <summary>Calculated → Reviewed: an authorized user records that the
    /// calculated figures were checked (tracked with Reviewer).</summary>
    Task<PayrollRunDto> ReviewAsync(Guid id, CancellationToken ct = default);
    /// <summary>Reviewed → Approved: requires the Workforce approval
    /// permission and that every line's attendance month is finalized (no
    /// AttendancePending lines). Freezes the figures — no further recompute.</summary>
    Task<PayrollRunDto> ApproveAsync(Guid id, CancellationToken ct = default);
    /// <summary>Approved → Paid: the payment step. Takes the disbursement
    /// choice (Cash or a chosen bank ledger account), recovers each line's
    /// advance and staff-credit deductions, posts the payroll journal crediting
    /// that account and marks the run paid. One-way and terminal.</summary>
    Task<PayrollRunDto> PayAsync(Guid id, PayPayrollRunRequest request, CancellationToken ct = default);
    /// <summary>Draft/Calculated/Reviewed → Cancelled. Nothing has been paid, so
    /// the run can simply be discarded.</summary>
    Task<PayrollRunDto> CancelAsync(Guid id, CancellationToken ct = default);
    Task<PayrollRunDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<PayrollRunDto>> ListAsync(Guid? branchId = null, CancellationToken ct = default);
    /// <summary>The ledger accounts the "paid from Bank" option may credit —
    /// the Bank root account plus its sub-accounts in the chart of accounts.</summary>
    Task<IReadOnlyList<PayrollBankAccountDto>> ListBankAccountsAsync(CancellationToken ct = default);
    /// <summary>Builds the printable payslip bundle for a run — company/branch
    /// letterhead plus one payslip per employee line. Works for any status, so
    /// payslips can be previewed before approving.</summary>
    Task<PayrollPayslipsDto> GetPayslipsAsync(Guid runId, CancellationToken ct = default);
}

public interface IEmployeeContractService
{
    Task<IReadOnlyList<EmployeeContractDto>> ListAsync(Guid? employeeId = null, bool activeOnly = false, CancellationToken ct = default);
    Task<EmployeeContractDto> CreateAsync(CreateEmployeeContractRequest request, CancellationToken ct = default);
    Task<EmployeeContractDto> UpdateAsync(Guid id, UpdateEmployeeContractRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IShiftRosterService
{
    Task<IReadOnlyList<ShiftDefinitionDto>> ListShiftsAsync(CancellationToken ct = default);
    Task<ShiftDefinitionDto> CreateShiftAsync(UpsertShiftRequest request, CancellationToken ct = default);
    Task<ShiftDefinitionDto> UpdateShiftAsync(Guid id, UpsertShiftRequest request, CancellationToken ct = default);
    Task DeleteShiftAsync(Guid id, CancellationToken ct = default);
    /// <summary>Upserts an employee's shift for one day (never duplicates).</summary>
    Task<RosterDto> AssignAsync(AssignRosterRequest request, CancellationToken ct = default);
    /// <summary>Applies one shift to many employees across a date range.</summary>
    Task<int> BulkAssignAsync(BulkAssignRosterRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid employeeId, DateOnly rosterDate, CancellationToken ct = default);
    Task<IReadOnlyList<RosterDto>> ListRosterAsync(DateOnly fromDate, DateOnly toDate, Guid? employeeId = null, CancellationToken ct = default);
}

public interface ISalaryStructureService
{
    Task<IReadOnlyList<SalaryComponentDto>> ListComponentsAsync(CancellationToken ct = default);
    Task<SalaryComponentDto> CreateComponentAsync(UpsertSalaryComponentRequest request, CancellationToken ct = default);
    Task<SalaryComponentDto> UpdateComponentAsync(Guid id, UpsertSalaryComponentRequest request, CancellationToken ct = default);
    Task DeleteComponentAsync(Guid id, CancellationToken ct = default);
    Task<EmployeeSalaryStructureDto> GetEmployeeStructureAsync(Guid employeeId, CancellationToken ct = default);
    Task<EmployeeSalaryStructureDto> SaveEmployeeStructureAsync(UpsertEmployeeSalaryStructureRequest request, CancellationToken ct = default);
    /// <summary>Every active employee with their current structure, in one
    /// call — the matrix view so an admin can set components employee by
    /// employee without N round-trips.</summary>
    Task<IReadOnlyList<EmployeeSalaryStructureDto>> ListAllEmployeeStructuresAsync(CancellationToken ct = default);
    /// <summary>Applies one component+value to every active employee.</summary>
    Task<int> ApplyComponentToAllAsync(ApplySalaryComponentToAllRequest request, CancellationToken ct = default);
}
