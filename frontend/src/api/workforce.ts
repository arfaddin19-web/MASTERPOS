import { apiClient } from './client';
import type {
  AttendanceDto,
  AttendanceFinalizationDto,
  AttendanceReviewRowDto,
  EmployeeAdvanceDto,
  EmployeeContractDto,
  EmployeeDepartmentDto,
  EmployeeDto,
  EmployeeSalaryStructureDto,
  LeaveRequestDto,
  MaritalStatus,
  PayrollBankAccountDto,
  PayrollPayslipsDto,
  PayrollRunDto,
  PayrollSettingsDto,
  RosterDto,
  SalaryComponentDto,
  ShiftDefinitionDto,
  ShiftSegmentDto,
  TaxSlabDto,
  TodayAttendanceRowDto,
} from './types';

// ---- Employees ----

export async function listEmployees(activeOnly = false) {
  const { data } = await apiClient.get<EmployeeDto[]>('/workforce/employees', { params: { activeOnly } });
  return data;
}

export interface CreateEmployeeRequest {
  branchId: string;
  fullName: string;
  roleTitle?: string | null;
  phone?: string | null;
  joinDate: string;
  basicSalary: number;
  shiftStart?: string | null;
  shiftEnd?: string | null;
  maritalStatus?: MaritalStatus | null;
  departmentId?: string | null;
}

export interface UpdateEmployeeRequest {
  fullName: string;
  roleTitle?: string | null;
  phone?: string | null;
  basicSalary: number;
  shiftStart?: string | null;
  shiftEnd?: string | null;
  maritalStatus: MaritalStatus;
  departmentId?: string | null;
}

export async function createEmployee(request: CreateEmployeeRequest) {
  const { data } = await apiClient.post<EmployeeDto>('/workforce/employees', request);
  return data;
}

export async function updateEmployee(id: string, request: UpdateEmployeeRequest) {
  const { data } = await apiClient.put<EmployeeDto>(`/workforce/employees/${id}`, request);
  return data;
}

export async function setEmployeeActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<EmployeeDto>(`/workforce/employees/${id}/active`, { isActive });
  return data;
}

export async function deleteEmployee(id: string) {
  await apiClient.delete(`/workforce/employees/${id}`);
}

// ---- Employee Departments ----

export async function listDepartments(activeOnly = false) {
  const { data } = await apiClient.get<EmployeeDepartmentDto[]>('/workforce/departments', { params: { activeOnly } });
  return data;
}

export async function createDepartment(name: string) {
  const { data } = await apiClient.post<EmployeeDepartmentDto>('/workforce/departments', { name });
  return data;
}

// ---- Attendance ----

export async function listAttendance(params?: { employeeId?: string; fromDate?: string; toDate?: string }) {
  const { data } = await apiClient.get<AttendanceDto[]>('/workforce/attendance', { params });
  return data;
}

export async function getTodayAttendance() {
  const { data } = await apiClient.get<TodayAttendanceRowDto[]>('/workforce/attendance/today');
  return data;
}

export async function checkIn(employeeId: string) {
  const { data } = await apiClient.post<AttendanceDto>('/workforce/attendance/check-in', { employeeId });
  return data;
}

export async function checkOut(attendanceId: string) {
  const { data } = await apiClient.post<AttendanceDto>(`/workforce/attendance/${attendanceId}/check-out`);
  return data;
}

export async function markAttendance(request: {
  employeeId: string;
  attendanceDate: string;
  status: string;
  checkInAtUtc?: string | null;
  checkOutAtUtc?: string | null;
  overtimeHours: number;
}) {
  const { data } = await apiClient.post<AttendanceDto>('/workforce/attendance/mark', request);
  return data;
}

// ---- Attendance finalisation ----

export async function getMonthAttendanceReview(month: number, year: number) {
  const { data } = await apiClient.get<AttendanceReviewRowDto[]>('/workforce/attendance/monthly-review', { params: { month, year } });
  return data;
}

export async function updateMonthlyAttendance(request: {
  employeeId: string;
  periodMonth: number;
  periodYear: number;
  presentDays: number;
  lateDays: number;
  absentDays: number;
  leaveDays: number;
}) {
  const { data } = await apiClient.post<AttendanceReviewRowDto>('/workforce/attendance/monthly-update', request);
  return data;
}

export async function finalizeAttendance(request: { employeeIds: string[]; periodMonth: number; periodYear: number }) {
  const { data } = await apiClient.post<AttendanceFinalizationDto[]>('/workforce/attendance/finalize', request);
  return data;
}

export async function reopenAttendance(request: { employeeId: string; periodMonth: number; periodYear: number; reason: string }) {
  const { data } = await apiClient.post<AttendanceFinalizationDto>('/workforce/attendance/reopen', request);
  return data;
}

// ---- Leave ----

export async function listLeaveRequests(params?: { employeeId?: string; status?: string }) {
  const { data } = await apiClient.get<LeaveRequestDto[]>('/workforce/leave-requests', { params });
  return data;
}

export async function createLeaveRequest(request: { employeeId: string; leaveType: string; fromDate: string; toDate: string; reason?: string | null }) {
  const { data } = await apiClient.post<LeaveRequestDto>('/workforce/leave-requests', request);
  return data;
}

export async function approveLeave(id: string) {
  const { data } = await apiClient.post<LeaveRequestDto>(`/workforce/leave-requests/${id}/approve`);
  return data;
}

export async function rejectLeave(id: string) {
  const { data } = await apiClient.post<LeaveRequestDto>(`/workforce/leave-requests/${id}/reject`);
  return data;
}

export async function cancelLeave(id: string) {
  const { data } = await apiClient.post<LeaveRequestDto>(`/workforce/leave-requests/${id}/cancel`);
  return data;
}

// ---- Employee Advances ----

export async function listAdvances(params?: { employeeId?: string; status?: string; duesType?: string }) {
  const { data } = await apiClient.get<EmployeeAdvanceDto[]>('/workforce/advances', { params });
  return data;
}

export async function createAdvance(request: { employeeId: string; amount: number; advanceDate: string; reason?: string | null; paymentMode?: string | null }) {
  const { data } = await apiClient.post<EmployeeAdvanceDto>('/workforce/advances', request);
  return data;
}

export async function recoverAdvance(id: string, amount: number, paymentMode?: string | null) {
  const { data } = await apiClient.post<EmployeeAdvanceDto>(`/workforce/advances/${id}/recover`, { amount, paymentMode });
  return data;
}

// ---- Payroll Settings & Tax Slabs ----

export async function getPayrollSettings() {
  const { data } = await apiClient.get<PayrollSettingsDto>('/workforce/payroll-settings');
  return data;
}

export async function updatePayrollSettings(request: PayrollSettingsDto) {
  const { data } = await apiClient.put<PayrollSettingsDto>('/workforce/payroll-settings', request);
  return data;
}

export async function listTaxSlabs() {
  const { data } = await apiClient.get<TaxSlabDto[]>('/workforce/tax-slabs');
  return data;
}

export async function createTaxSlab(request: { maritalStatus: MaritalStatus; lowerBound: number; upperBound?: number | null; ratePercent: number }) {
  const { data } = await apiClient.post<TaxSlabDto>('/workforce/tax-slabs', request);
  return data;
}

export async function deleteTaxSlab(id: string) {
  await apiClient.delete(`/workforce/tax-slabs/${id}`);
}

export async function seedDefaultTaxSlabs() {
  const { data } = await apiClient.post<TaxSlabDto[]>('/workforce/tax-slabs/seed-defaults');
  return data;
}

// ---- Payroll Runs ----

export async function listPayrollRuns(branchId?: string) {
  const { data } = await apiClient.get<PayrollRunDto[]>('/workforce/payroll-runs', { params: { branchId } });
  return data;
}

export async function getPayrollRun(id: string) {
  const { data } = await apiClient.get<PayrollRunDto>(`/workforce/payroll-runs/${id}`);
  return data;
}

export async function createPayrollRun(request: { branchId: string; periodMonth: number; periodYear: number; runType?: string; employeeIds?: string[] }) {
  const { data } = await apiClient.post<PayrollRunDto>('/workforce/payroll-runs', request);
  return data;
}

export async function recomputePayrollRun(id: string) {
  const { data } = await apiClient.post<PayrollRunDto>(`/workforce/payroll-runs/${id}/recompute`);
  return data;
}

export async function calculatePayrollRun(id: string) {
  const { data } = await apiClient.post<PayrollRunDto>(`/workforce/payroll-runs/${id}/calculate`);
  return data;
}

export async function reviewPayrollRun(id: string) {
  const { data } = await apiClient.post<PayrollRunDto>(`/workforce/payroll-runs/${id}/review`);
  return data;
}

export async function approvePayrollRun(id: string) {
  const { data } = await apiClient.post<PayrollRunDto>(`/workforce/payroll-runs/${id}/approve`);
  return data;
}

export async function payPayrollRun(id: string, request: { paymentMode: string; bankAccountId?: string | null }) {
  const { data } = await apiClient.post<PayrollRunDto>(`/workforce/payroll-runs/${id}/pay`, request);
  return data;
}

export async function listPayrollBankAccounts() {
  const { data } = await apiClient.get<PayrollBankAccountDto[]>('/workforce/payroll-runs/bank-accounts');
  return data;
}

export async function cancelPayrollRun(id: string) {
  const { data } = await apiClient.post<PayrollRunDto>(`/workforce/payroll-runs/${id}/cancel`);
  return data;
}

export async function getPayrollPayslips(id: string) {
  const { data } = await apiClient.get<PayrollPayslipsDto>(`/workforce/payroll-runs/${id}/payslips`);
  return data;
}

// ---- Employee Contracts ----

export type EmployeeContractType = 'Probation' | 'Permanent' | 'FixedTerm' | 'Temporary' | 'Intern';

export interface CreateEmployeeContractRequest {
  employeeId: string;
  contractType: EmployeeContractType;
  designation?: string | null;
  startDate: string;
  endDate?: string | null;
  resignationDate?: string | null;
  notes?: string | null;
}

export interface UpdateEmployeeContractRequest {
  contractType: EmployeeContractType;
  designation?: string | null;
  startDate: string;
  endDate?: string | null;
  resignationDate?: string | null;
  notes?: string | null;
}

export async function listContracts(params?: { employeeId?: string; activeOnly?: boolean }) {
  const { data } = await apiClient.get<EmployeeContractDto[]>('/workforce/contracts', { params });
  return data;
}

export async function createContract(request: CreateEmployeeContractRequest) {
  const { data } = await apiClient.post<EmployeeContractDto>('/workforce/contracts', request);
  return data;
}

export async function updateContract(id: string, request: UpdateEmployeeContractRequest) {
  const { data } = await apiClient.put<EmployeeContractDto>(`/workforce/contracts/${id}`, request);
  return data;
}

export async function deleteContract(id: string) {
  await apiClient.delete(`/workforce/contracts/${id}`);
}

// ---- Shift Definitions & Roster ----

export interface UpsertShiftRequest {
  name: string;
  /** One entry per working block; envelope start/end is derived server-side. */
  segments: ShiftSegmentDto[];
  isActive: boolean;
}

export async function listShifts() {
  const { data } = await apiClient.get<ShiftDefinitionDto[]>('/workforce/shifts');
  return data;
}

export async function createShift(request: UpsertShiftRequest) {
  const { data } = await apiClient.post<ShiftDefinitionDto>('/workforce/shifts', request);
  return data;
}

export async function updateShift(id: string, request: UpsertShiftRequest) {
  const { data } = await apiClient.put<ShiftDefinitionDto>(`/workforce/shifts/${id}`, request);
  return data;
}

export async function deleteShift(id: string) {
  await apiClient.delete(`/workforce/shifts/${id}`);
}

export async function listRoster(params: { fromDate: string; toDate: string; employeeId?: string }) {
  const { data } = await apiClient.get<RosterDto[]>('/workforce/roster', { params });
  return data;
}

export async function assignRoster(request: { employeeId: string; shiftId: string; rosterDate: string }) {
  const { data } = await apiClient.post<RosterDto>('/workforce/roster', request);
  return data;
}

export async function bulkAssignRoster(request: { employeeId: string; shiftId: string; fromDate: string; toDate: string }) {
  const { data } = await apiClient.post<number>('/workforce/roster/bulk', {
    shiftId: request.shiftId,
    fromDate: request.fromDate,
    toDate: request.toDate,
    employeeIds: [request.employeeId],
  });
  return data;
}

export async function deleteRoster(employeeId: string, rosterDate: string) {
  await apiClient.delete(`/workforce/roster/${employeeId}/${rosterDate}`);
}

// ---- Salary Components & Employee Structure ----

export interface UpsertSalaryComponentRequest {
  name: string;
  componentType: 'Earning' | 'Deduction';
  isPercent: boolean;
  value: number;
  isActive: boolean;
}

export async function listSalaryComponents() {
  const { data } = await apiClient.get<SalaryComponentDto[]>('/workforce/salary-components');
  return data;
}

export async function createSalaryComponent(request: UpsertSalaryComponentRequest) {
  const { data } = await apiClient.post<SalaryComponentDto>('/workforce/salary-components', request);
  return data;
}

export async function updateSalaryComponent(id: string, request: UpsertSalaryComponentRequest) {
  const { data } = await apiClient.put<SalaryComponentDto>(`/workforce/salary-components/${id}`, request);
  return data;
}

export async function deleteSalaryComponent(id: string) {
  await apiClient.delete(`/workforce/salary-components/${id}`);
}

export async function getEmployeeSalaryStructure(employeeId: string) {
  const { data } = await apiClient.get<EmployeeSalaryStructureDto>('/workforce/salary-structure', { params: { employeeId } });
  return data;
}

export async function saveEmployeeSalaryStructure(employeeId: string, items: { componentId: string; value: number }[]) {
  const { data } = await apiClient.post<EmployeeSalaryStructureDto>('/workforce/salary-structure', { employeeId, items });
  return data;
}

export async function listEmployeeSalaryStructures() {
  const { data } = await apiClient.get<EmployeeSalaryStructureDto[]>('/workforce/salary-structure/all');
  return data;
}

export async function applySalaryComponentToAll(request: { salaryComponentId: string; value: number }) {
  const { data } = await apiClient.post<number>('/workforce/salary-structure/apply-all', request);
  return data;
}
