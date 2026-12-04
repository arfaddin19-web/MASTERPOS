import { useQuery } from '@tanstack/react-query';
import { getPayrollSettings } from '../api/workforce';
import { salaryMonthLabel, type SalaryCalendar } from './format';

/** Company salary calendar (AD or BS), shared by every workforce screen via
 *  the 'payroll-settings' query key — set once under Salary Structure →
 *  Payroll Settings. 'BS' switches date pickers, day labels and month names
 *  over to Bikram Sambat across attendance, leave, advances, roster & payroll. */
export function useSalaryCalendar() {
  const { data } = useQuery({ queryKey: ['payroll-settings'], queryFn: getPayrollSettings });
  const calendar: SalaryCalendar = data?.calendarType === 'BS' ? 'BS' : 'AD';
  return {
    calendar,
    monthLabel: (month: number) => salaryMonthLabel(month, calendar),
  };
}