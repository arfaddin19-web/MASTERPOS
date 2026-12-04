namespace MasterPOS.Application.Workforce;

// ---- Employee ----

public record EmployeeDto(
    Guid Id, Guid BranchId, string BranchName,
    string FullName, string? RoleTitle, string? Phone, DateOnly JoinDate,
    decimal BasicSalary, TimeOnly? ShiftStart, TimeOnly? ShiftEnd, string MaritalStatus, bool IsActive,
    string? LinkedUsername = null, Guid? DepartmentId = null, string? DepartmentName = null);

public record CreateEmployeeRequest(
    Guid BranchId, string FullName, string? RoleTitle, string? Phone, DateOnly JoinDate,
    decimal BasicSalary, TimeOnly? ShiftStart, TimeOnly? ShiftEnd, string? MaritalStatus, Guid? DepartmentId = null);

public record UpdateEmployeeRequest(
    string FullName, string? RoleTitle, string? Phone,
    decimal BasicSalary, TimeOnly? ShiftStart, TimeOnly? ShiftEnd, string MaritalStatus, Guid? DepartmentId = null);

public record SetEmployeeActiveRequest(bool IsActive);

// ---- Employee departments ----

public record EmployeeDepartmentDto(Guid Id, string Name, bool IsActive);

public record CreateEmployeeDepartmentRequest(string Name);

// ---- Attendance ----

public record AttendanceDto(
    Guid Id, Guid EmployeeId, string EmployeeName, DateOnly AttendanceDate,
    DateTime? CheckInAtUtc, DateTime? CheckOutAtUtc, string Status, decimal OvertimeHours);

public record CheckInRequest(Guid EmployeeId);

public record MarkAttendanceRequest(
    Guid EmployeeId, DateOnly AttendanceDate, string Status,
    DateTime? CheckInAtUtc, DateTime? CheckOutAtUtc, decimal OvertimeHours);

/// <summary>One row of the "Today's Attendance Snapshot" — every active employee in
/// the caller's branch, left-joined with today's Attendance row where one exists.
/// Status is null when the employee hasn't been marked yet today and isn't on
/// approved leave either — the UI shows that as "—", not as "Absent". ShiftStart/
/// ShiftEnd/ShiftName reflect the day's roster shift when one is assigned, and the
/// employee's own default shift otherwise.</summary>
public record TodayAttendanceRowDto(
    Guid EmployeeId, string EmployeeName, TimeOnly? ShiftStart, TimeOnly? ShiftEnd,
    DateTime? CheckInAtUtc, DateTime? CheckOutAtUtc, decimal? OvertimeHours, string? Status, string? ShiftName,
    decimal? StandardHours = null);

// ---- Attendance finalisation ----

/// <summary>One employee's verified/locked status for a (Employee, Month, Year).
/// Open (no row) means the month's attendance can still be edited and has never
/// been verified; Finalized locks it for payroll; Reopened records that an
/// authorized user unlocked it again after finalisation, with who/when/why.</summary>
public record AttendanceFinalizationDto(
    Guid EmployeeId, string EmployeeName, byte PeriodMonth, short PeriodYear, string Status,
    Guid? FinalizedByUserId, DateTime? FinalizedAtUtc, Guid? ReopenedByUserId, DateTime? ReopenedAtUtc,
    string? ReopenReason);

/// <summary>One row of the monthly attendance review — the employee's attendance
/// summary for the month plus its verification status. This is what the manager
/// reviews before clicking finalize. Column semantics: PresentDays counts every
/// worked day (a late arrival is still a worked day); LateDays is how many of
/// those worked days were late — a sub-count, never an extra day. MarkedDays =
/// Present + Absent + Leave (the number of days with a recorded verdict).</summary>
public record AttendanceReviewRowDto(
    Guid EmployeeId, string EmployeeName, string Status,
    int PresentDays, int LateDays, int AbsentDays, int LeaveDays, int MarkedDays, decimal OvertimeHours,
    DateTime? FinalizedAtUtc, DateTime? ReopenedAtUtc);

public record FinalizeAttendanceRequest(IReadOnlyList<Guid> EmployeeIds, byte PeriodMonth, short PeriodYear);

/// <summary>A manager's bulk correction of one employee's month from the
/// Monthly Review page — "set Present to 26, Late 2" (26 worked days, two of
/// them late). PresentDays is the total worked days including late arrivals;
/// LateDays must stay ≤ PresentDays. The counts are reconciled against the
/// stored per-day records: any day whose status no longer appears in the new
/// totals is switched (or unmarked); empty days are filled in date order until
/// each bucket is full. Only months that are not finalized can be edited.</summary>
public record UpdateMonthlyAttendanceRequest(
    Guid EmployeeId, byte PeriodMonth, short PeriodYear,
    int PresentDays, int LateDays, int AbsentDays, int LeaveDays);

public record ReopenAttendanceRequest(Guid EmployeeId, byte PeriodMonth, short PeriodYear, string? Reason);

// ---- Leave ----

public record LeaveRequestDto(
    Guid Id, Guid EmployeeId, string EmployeeName, string LeaveType,
    DateOnly FromDate, DateOnly ToDate, string Status, Guid? ApprovedByUserId, string? Reason);

public record CreateLeaveRequestRequest(Guid EmployeeId, string LeaveType, DateOnly FromDate, DateOnly ToDate, string? Reason);

// ---- Employee Advance ----

public record EmployeeAdvanceRecoveryDto(Guid Id, decimal Amount, DateOnly RecoveryDate, string? PaymentMode);

public record EmployeeAdvanceDto(
    Guid Id, Guid EmployeeId, string EmployeeName, decimal Amount, DateOnly AdvanceDate,
    string? Reason, decimal AmountRecovered, decimal Balance, string Status, string DuesType = "Advance", Guid? OrderId = null,
    string? PaymentMode = null, IReadOnlyList<EmployeeAdvanceRecoveryDto>? Recoveries = null);

public record CreateEmployeeAdvanceRequest(Guid EmployeeId, decimal Amount, DateOnly AdvanceDate, string? Reason, string? PaymentMode);

public record RecordAdvanceRecoveryRequest(decimal Amount, string? PaymentMode);

// ---- Payroll Settings ----

public record PayrollSettingsDto(
    bool OvertimeEnabled, decimal OvertimeMultiplier,
    bool PfEnabled, decimal PfEmployeePercent, decimal PfEmployerPercent,
    bool SsfEnabled, decimal SsfEmployeePercent, decimal SsfEmployerPercent,
    bool TdsEnabled,
    bool FestivalBonusEnabled, decimal FestivalBonusPercent,
    bool StaffCreditDeductionEnabled = false, int LateGraceMinutes = 10,
    string CalendarType = "AD");

public record UpdatePayrollSettingsRequest(
    bool OvertimeEnabled, decimal OvertimeMultiplier,
    bool PfEnabled, decimal PfEmployeePercent, decimal PfEmployerPercent,
    bool SsfEnabled, decimal SsfEmployeePercent, decimal SsfEmployerPercent,
    bool TdsEnabled,
    bool FestivalBonusEnabled, decimal FestivalBonusPercent,
    bool StaffCreditDeductionEnabled = false, int LateGraceMinutes = 10,
    string CalendarType = "AD");

// ---- Tax Slabs ----

public record TaxSlabDto(Guid Id, string MaritalStatus, decimal LowerBound, decimal? UpperBound, decimal RatePercent);

public record UpsertTaxSlabRequest(string MaritalStatus, decimal LowerBound, decimal? UpperBound, decimal RatePercent);

// ---- Payroll Run ----

public record PayrollRunLineDto(
    Guid Id, Guid EmployeeId, string EmployeeName, string? RoleTitle,
    decimal BasicAmount, decimal LossOfPayAmount, decimal LateDeductionAmount,
    decimal AllowancesAmount, decimal OvertimeAmount, decimal DeductionsAmount,
    decimal PfEmployeeAmount, decimal PfEmployerAmount, decimal SsfEmployeeAmount, decimal SsfEmployerAmount,
    decimal TdsAmount, decimal AdvanceDeductionAmount, decimal StaffCreditDeductionAmount, decimal NetPayAmount, string LineStatus,
    int PaidDays, int AbsentDays, int TotalDays);

public record PayrollRunDto(
    Guid Id, Guid BranchId, string BranchName, byte PeriodMonth, short PeriodYear, string RunType,
    string Status, DateTime? RunAtUtc, DateTime? ReviewedAtUtc, DateTime? ApprovedAtUtc, DateTime? PaidAtUtc,
    string? PaymentMode,
    decimal GrossPayroll, decimal NetPayroll,
    IReadOnlyList<PayrollRunLineDto> Lines);

/// <summary>Creates a Draft run. When EmployeeIds is null or empty the run
/// covers every active employee currently on the branch (the full-month run);
/// when it lists employees the run is scoped to exactly those — a late,
/// separate payment or a resignation settlement — and explicitly-selected
/// inactive (resigned) staff are included instead of skipped. A scoped run may
/// only use employees not already covered by an existing run for the period.</summary>
public record CreatePayrollRunRequest(
    Guid BranchId, byte PeriodMonth, short PeriodYear, string? RunType, IReadOnlyList<Guid>? EmployeeIds = null);

/// <summary>The approved run's disbursement choice made at pay time: Net pay is
/// credited to the Cash account, or to the chosen bank ledger account.</summary>
public record PayPayrollRunRequest(string? PaymentMode, Guid? BankAccountId);

/// <summary>One account the payroll "paid from Bank" dialog may credit — the
/// Bank root ledger account plus every sub-account hanging underneath it.</summary>
public record PayrollBankAccountDto(Guid Id, string Name);

// ---- Employee Contract ----

/// <summary>Status is derived, never stored: Active (hasn't resigned and the
/// end date hasn't passed), Expired (end date is in the past), or Resigned.</summary>
public record EmployeeContractDto(
    Guid Id, Guid EmployeeId, string EmployeeName, string ContractType, string? Designation,
    DateOnly StartDate, DateOnly? EndDate, DateOnly? ResignationDate, string Status, string? Notes);

public record CreateEmployeeContractRequest(
    Guid EmployeeId, string ContractType, string? Designation, DateOnly StartDate,
    DateOnly? EndDate, DateOnly? ResignationDate, string? Notes);

public record UpdateEmployeeContractRequest(
    string ContractType, string? Designation, DateOnly StartDate,
    DateOnly? EndDate, DateOnly? ResignationDate, string? Notes);

// ---- Shift & Roster ----

public record ShiftSegmentDto(int Sequence, TimeOnly StartTime, TimeOnly EndTime);

public record ShiftDefinitionDto(Guid Id, string Name, TimeOnly StartTime, TimeOnly EndTime, bool IsActive,
    IReadOnlyList<ShiftSegmentDto> Segments, decimal StandardHours);

public record UpsertShiftRequest(string Name, IReadOnlyList<ShiftSegmentDto> Segments, bool IsActive);

public record RosterDto(Guid Id, Guid EmployeeId, string EmployeeName, Guid ShiftId, string ShiftName,
    TimeOnly StartTime, TimeOnly EndTime, DateOnly RosterDate);

public record AssignRosterRequest(Guid EmployeeId, Guid ShiftId, DateOnly RosterDate);

public record BulkAssignRosterRequest(Guid ShiftId, DateOnly FromDate, DateOnly ToDate, IReadOnlyList<Guid> EmployeeIds);

// ---- Salary Structure ----

public record SalaryComponentDto(Guid Id, string Name, string ComponentType, bool IsPercent, decimal Value, bool IsActive);

public record UpsertSalaryComponentRequest(string Name, string ComponentType, bool IsPercent, decimal Value, bool IsActive);

public record EmployeeSalaryComponentRowDto(
    Guid Id, Guid ComponentId, string Name, string ComponentType, bool IsPercent, decimal Value, decimal ComputedAmount);

/// <summary>The full structure of one employee: every bound component with its
/// computed monthly amount, plus the running totals payroll folds into the run.</summary>
public record EmployeeSalaryStructureDto(
    Guid EmployeeId, string EmployeeName, decimal BasicSalary,
    IReadOnlyList<EmployeeSalaryComponentRowDto> Components, decimal TotalEarnings, decimal TotalDeductions);

public record EmployeeSalaryRowRequest(Guid ComponentId, decimal Value);

public record UpsertEmployeeSalaryStructureRequest(Guid EmployeeId, IReadOnlyList<EmployeeSalaryRowRequest> Items);

/// <summary>Bulks the same component+value onto every active employee in the
/// company — the "give everyone the same allowance" convenience. Employees who
/// already carry the component get their value overwritten instead of receiving
/// duplicate rows.</summary>
public record ApplySalaryComponentToAllRequest(Guid SalaryComponentId, decimal Value);

// ---- Payslips ----

/// <summary>The printable payslip bundle for one run — company/branch letterhead
/// once at the top plus one PayrollPayslipDto per employee line.</summary>
public record PayrollPayslipsDto(
    Guid RunId, string RunType, byte PeriodMonth, short PeriodYear, string RunStatus, DateTime? RunAtUtc,
    string CompanyName, string TaxLabel, string? TaxRegistrationNumber,
    string BranchName, string? BranchCity, string? BranchAddress, string? BranchPhone,
    IReadOnlyList<PayrollPayslipDto> Payslips);

/// <summary>One employee's payslip — the employee's identity block plus the
/// exact per-line figures the run computed and posted (so a payslip always
/// reproduces what payroll actually paid).</summary>
public record PayrollPayslipDto(
    Guid EmployeeId, string EmployeeName, string? RoleTitle, string MaritalStatus, DateOnly JoinDate, decimal BasicSalary,
    decimal BasicAmount, decimal LossOfPayAmount, decimal LateDeductionAmount,
    decimal AllowancesAmount, decimal OvertimeAmount, decimal DeductionsAmount, decimal AdvanceDeductionAmount,
    decimal StaffCreditDeductionAmount, decimal PfEmployeeAmount, decimal PfEmployerAmount, decimal SsfEmployeeAmount, decimal SsfEmployerAmount,
    decimal TdsAmount, decimal NetPayAmount, int PaidDays, int AbsentDays, int TotalDays, string LineStatus);
