import { AppShell } from '../components/AppShell';
import { PageActionBar } from '../components/Shared';
import type { ReactNode } from 'react';
import { EmployeesTab } from './workforce/EmployeesTab';
import { AttendanceTab } from './workforce/AttendanceTab';
import { ShiftsRosterTab } from './workforce/ShiftsRosterTab';
import { SalaryStructureTab } from './workforce/SalaryStructureTab';
import { LeaveTab } from './workforce/LeaveTab';
import { AdvancesTab } from './workforce/AdvancesTab';
import { PayrollTab } from './workforce/PayrollTab';

function PayrollTxnShell({ title, children }: { title: string; children: ReactNode }) {
  return (
    <AppShell noTopbar contentClass="txn-content">
      <div className="txn-page">
        <PageActionBar title={title} />
        {children}
      </div>
    </AppShell>
  );
}

export function PayrollEmployeesPage() {
  return <PayrollTxnShell title="Employees"><EmployeesTab /></PayrollTxnShell>;
}
export function PayrollAttendancePage() {
  return <PayrollTxnShell title="Attendance"><AttendanceTab /></PayrollTxnShell>;
}
export function PayrollShiftsRosterPage() {
  return <PayrollTxnShell title="Shifts & Roster"><ShiftsRosterTab /></PayrollTxnShell>;
}
export function PayrollSalaryStructurePage() {
  return <PayrollTxnShell title="Salary Structure"><SalaryStructureTab /></PayrollTxnShell>;
}
export function PayrollExitPage() {
  return (
    <PayrollTxnShell title="Exit & Final Settlement">
      <div className="card muted">Final settlement &amp; exit checklist — coming in the settlement phase.</div>
    </PayrollTxnShell>
  );
}
export function PayrollLeavePage() {
  return <PayrollTxnShell title="Leave Management"><LeaveTab /></PayrollTxnShell>;
}
export function PayrollAdvancesPage() {
  return <PayrollTxnShell title="Advances"><AdvancesTab /></PayrollTxnShell>;
}
export function PayrollPage() {
  return <PayrollTxnShell title="Payroll"><PayrollTab /></PayrollTxnShell>;
}
