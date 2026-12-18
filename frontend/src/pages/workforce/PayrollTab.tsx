import { Fragment, useEffect, useMemo, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '../../auth/AuthContext';
import {
  approvePayrollRun,
  calculatePayrollRun,
  cancelPayrollRun,
  createPayrollRun,
  getPayrollPayslips,
  getPayrollSettings,
  listEmployees,
  listPayrollBankAccounts,
  listPayrollRuns,
  payPayrollRun,
  recomputePayrollRun,
  reviewPayrollRun,
} from '../../api/workforce';
import type { EmployeeDto, PayrollBankAccountDto, PayrollPayslipDto, PayrollRunDto, PayrollSettingsDto } from '../../api/types';
import { Banner, Modal, useBanner } from '../../components/Shared';
import { formatDateTime, formatRs, rupeesToWords, salaryMonthLabel, salaryPeriodLabel } from '../../lib/format';
import { toBsDate } from '../../lib/nepaliDate';

const STATUS_BADGE: Record<string, string> = {
  Draft: 'badge-gold',
  Calculated: 'badge-gold',
  Reviewed: 'badge-gold',
  Approved: 'badge-success',
  Paid: 'badge-success',
  Cancelled: 'badge-danger',
};

interface PayslipHeader {
  companyName: string;
  taxLabel: string;
  taxRegistrationNumber: string | null;
  branchName: string;
  branchCity: string | null;
  branchAddress: string | null;
  branchPhone: string | null;
  periodLabel: string;
  runType: string;
}

function PayslipCard({ ps, header, settings }: { ps: PayrollPayslipDto; header: PayslipHeader; settings: PayrollSettingsDto | null }) {
  const isFestival = header.runType === 'FestivalBonus';
  const gross = ps.basicAmount + ps.allowancesAmount + ps.overtimeAmount;
  const deductions = ps.deductionsAmount + ps.pfEmployeeAmount + ps.ssfEmployeeAmount + ps.tdsAmount + ps.advanceDeductionAmount + ps.staffCreditDeductionAmount + ps.lossOfPayAmount + ps.lateDeductionAmount;
  // Same visibility rules as the run-lines grid in PayrollTab.RunLinesTable:
  // statutory rows appear only when the matching payroll setting is on, and
  // value rows only when the payslip actually carries a non-zero amount.
  const showOt = settings ? settings.overtimeEnabled : true;
  const showPf = settings ? settings.pfEnabled : true;
  const showSsf = settings ? settings.ssfEnabled : true;
  const showTds = settings ? settings.tdsEnabled : true;
  const showAllowances = isFestival || ps.allowancesAmount > 0;
  const showAdvance = ps.advanceDeductionAmount > 0;
  const showStaffCredit = settings ? settings.staffCreditDeductionEnabled || ps.staffCreditDeductionAmount > 0 : true;
  const showDeductions = ps.deductionsAmount > 0;
  const unpaidDays = ps.totalDays - ps.paidDays;
  return (
    <div className="payslip">
      <div className="ps-head">
        <div className="ps-company">{header.companyName}</div>
        <div className="ps-meta">
          {header.branchName}
          {header.branchCity ? `, ${header.branchCity}` : ''}
          {header.branchAddress ? ` · ${header.branchAddress}` : ''}
          {header.branchPhone ? ` · ${header.branchPhone}` : ''}
          {header.taxRegistrationNumber ? ` · ${header.taxLabel} ${header.taxRegistrationNumber}` : ''}
        </div>
        <div className="ps-title">PAY SLIP</div>
        <div className="ps-period">{header.periodLabel} — {header.runType}</div>
      </div>

      <div className="ps-employee">
        <div>Employee <b>{ps.employeeName}</b></div>
        <div>Designation <b>{ps.roleTitle ?? '—'}</b></div>
        <div>Salary Period <b>{header.periodLabel}</b></div>
      </div>

      <div className="ps-tables">
        <table>
          <thead>
            <tr>
              <th>Earnings</th>
              <th style={{ textAlign: 'right' }}>Amount</th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <td>Basic Salary <span className="ps-employer-note">({ps.basicSalary} / month)</span></td>
              <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.basicAmount)}</td>
            </tr>
            {ps.totalDays > 0 && (
              <tr>
                <td>Days Attended <span className="ps-employer-note">({ps.paidDays} of {ps.totalDays}{unpaidDays > 0 ? ` · ${unpaidDays} unpaid` : ''}{ps.lateDeductionAmount > 0 ? ' · late deduction' : ''})</span></td>
                <td style={{ textAlign: 'right' }} className="tabular">—</td>
              </tr>
            )}
            {showAllowances && (
              <tr>
                <td>Allowances</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.allowancesAmount)}</td>
              </tr>
            )}
            {showOt && (
              <tr>
                <td>Overtime</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.overtimeAmount)}</td>
              </tr>
            )}
            <tr className="total-row">
              <td>Gross Earnings</td>
              <td style={{ textAlign: 'right' }} className="tabular">{formatRs(gross)}</td>
            </tr>
          </tbody>
        </table>
        <table>
          <thead>
            <tr>
              <th>Deductions</th>
              <th style={{ textAlign: 'right' }}>Amount</th>
            </tr>
          </thead>
          <tbody>
            {ps.lossOfPayAmount > 0 && (
              <tr>
                <td>Loss of Pay <span className="ps-employer-note">({unpaidDays} unpaid day{unpaidDays === 1 ? '' : 's'})</span></td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.lossOfPayAmount)}</td>
              </tr>
            )}
            {ps.lateDeductionAmount > 0 && (
              <tr>
                <td>Late Deduction</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.lateDeductionAmount)}</td>
              </tr>
            )}
            {showPf && (
              <tr>
                <td>Provident Fund (Employee) <span className="ps-employer-note">(Employer {formatRs(ps.pfEmployerAmount)})</span></td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.pfEmployeeAmount)}</td>
              </tr>
            )}
            {showSsf && (
              <tr>
                <td>SSF (Employee) <span className="ps-employer-note">(Employer {formatRs(ps.ssfEmployerAmount)})</span></td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.ssfEmployeeAmount)}</td>
              </tr>
            )}
            {showTds && (
              <tr>
                <td>TDS (Income Tax)</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.tdsAmount)}</td>
              </tr>
            )}
            {showAdvance && (
              <tr>
                <td>Advance Recovered</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.advanceDeductionAmount)}</td>
              </tr>
            )}
            {showStaffCredit && (
              <tr>
                <td>Staff Credit Recovered</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.staffCreditDeductionAmount)}</td>
              </tr>
            )}
            {showDeductions && (
              <tr>
                <td>Other Deductions</td>
                <td style={{ textAlign: 'right' }} className="tabular">{formatRs(ps.deductionsAmount)}</td>
              </tr>
            )}
            <tr className="total-row">
              <td>Total Deductions</td>
              <td style={{ textAlign: 'right' }} className="tabular">{formatRs(deductions)}</td>
            </tr>
          </tbody>
        </table>
      </div>

      <div className="ps-net">
        <span className="ps-net-line">
          Total Earnings {formatRs(gross)}&nbsp;&nbsp;−&nbsp;&nbsp;Total Deductions {formatRs(deductions)}&nbsp;&nbsp;=&nbsp;&nbsp;Net Salary Payable
        </span>
        <div className="ps-net-amt tabular">{formatRs(ps.netPayAmount)}</div>
      </div>

      <div className="ps-foot">
        <span>Amount in words — Rupees <b>{rupeesToWords(ps.netPayAmount)} Only</b></span>
      </div>
    </div>
  );
}

export function PayrollTab() {
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { banner, fail, succeed, clear } = useBanner();
  const now = new Date();
  const [periodMonth, setPeriodMonth] = useState(now.getMonth() + 1);
  const [periodYear, setPeriodYear] = useState(now.getFullYear());
  const [runType, setRunType] = useState<'Monthly' | 'FestivalBonus'>('Monthly');
const [expandedRunId, setExpandedRunId] = useState<string | null>(null);
  const [payslipRunId, setPayslipRunId] = useState<string | null>(null);
  const [payslipScope, setPayslipScope] = useState<string>('all');
  const [selectedEmployeeIds, setSelectedEmployeeIds] = useState<string[]>([]);
  const [payTarget, setPayTarget] = useState<{ id: string; periodLabel: string } | null>(null);
  const [payMode, setPayMode] = useState<'Cash' | 'Bank'>('Cash');
  const [payBankAccountId, setPayBankAccountId] = useState<string>('');
  const [employeesOpen, setEmployeesOpen] = useState(false);
  const employeeWrapRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (!employeesOpen) return;
    const onDown = (e: MouseEvent) => {
      if (employeeWrapRef.current && !employeeWrapRef.current.contains(e.target as Node)) setEmployeesOpen(false);
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [employeesOpen]);

  function toggleEmployee(id: string) {
    setSelectedEmployeeIds((prev) => (prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]));
  }

  const settingsQuery = useQuery({ queryKey: ['payroll-settings'], queryFn: getPayrollSettings });
  const calendar = settingsQuery.data?.calendarType ?? 'AD';
  useEffect(() => {
    const nowAd = new Date();
    if (calendar === 'BS' && periodYear < 2056) {
      const todayBs = toBsDate(nowAd);
      setPeriodMonth(todayBs.month);
      setPeriodYear(todayBs.year);
    } else if (calendar === 'AD' && periodYear >= 2056) {
      setPeriodMonth(nowAd.getMonth() + 1);
      setPeriodYear(nowAd.getFullYear());
    }
  }, [calendar]); // eslint-disable-line react-hooks/exhaustive-deps
  const runsQuery = useQuery({ queryKey: ['payroll-runs'], queryFn: () => listPayrollRuns() });
  const employeesQuery = useQuery({
    queryKey: ['employees', 'all'],
    queryFn: () => listEmployees(false),
    enabled: !!session?.defaultBranchId,
  });
  const bankAccountsQuery = useQuery({
    queryKey: ['payroll-bank-accounts'],
    queryFn: listPayrollBankAccounts,
    enabled: !!payTarget && payMode === 'Bank',
  });
  const payslipsQuery = useQuery({
    queryKey: ['payroll-payslips', payslipRunId],
    queryFn: () => getPayrollPayslips(payslipRunId!),
    enabled: !!payslipRunId,
  });

  const createRunMutation = useMutation({
    mutationFn: () => {
      if (!session?.defaultBranchId) throw new Error('No branch on this session.');
      return createPayrollRun({
        branchId: session.defaultBranchId,
        periodMonth,
        periodYear,
        runType,
        employeeIds: selectedEmployeeIds.length > 0 ? selectedEmployeeIds : undefined,
      });
    },
    onSuccess: (run) => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      setExpandedRunId(run.id);
      setSelectedEmployeeIds([]);
      setEmployeesOpen(false);
      succeed(
        selectedEmployeeIds.length > 0
          ? `Scoped run created for ${selectedEmployeeIds.length} employee${selectedEmployeeIds.length === 1 ? '' : 's'} — ${salaryPeriodLabel(run.periodMonth, run.periodYear, calendar)}.`
          : `${run.runType} run for ${salaryPeriodLabel(run.periodMonth, run.periodYear, calendar)} created.`
      );
    },
    onError: fail,
  });

  const recomputeMutation = useMutation({
    mutationFn: (id: string) => recomputePayrollRun(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      succeed('Recomputed.');
    },
    onError: fail,
  });

  const calculateMutation = useMutation({
    mutationFn: (id: string) => calculatePayrollRun(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      succeed('Run calculated — figures are now fixed.');
    },
    onError: fail,
  });

  const reviewMutation = useMutation({
    mutationFn: (id: string) => reviewPayrollRun(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      succeed('Run reviewed.');
    },
    onError: fail,
  });

  const approveMutation = useMutation({
    mutationFn: (id: string) => approvePayrollRun(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      succeed('Run approved — figures are now frozen.');
    },
    onError: fail,
  });

  const payMutation = useMutation({
    mutationFn: ({ id, paymentMode, bankAccountId }: { id: string; paymentMode: string; bankAccountId?: string | null }) =>
      payPayrollRun(id, { paymentMode, bankAccountId }),
    onSuccess: (run) => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      setPayTarget(null);
      succeed(
        run.paymentMode === 'Bank'
          ? 'Run paid via Bank — journal posted & advances/staff credit recovered.'
          : 'Run paid in Cash — journal posted & advances/staff credit recovered.'
      );
    },
    onError: fail,
  });

  const cancelMutation = useMutation({
    mutationFn: (id: string) => cancelPayrollRun(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      succeed('Run cancelled.');
    },
    onError: fail,
  });

  const runs = runsQuery.data ?? [];
  const branchEmployees: EmployeeDto[] = useMemo(
    () => (employeesQuery.data ?? []).filter((e) => e.branchId === session?.defaultBranchId),
    [employeesQuery.data, session?.defaultBranchId]
  );
  const totalGross = runs.reduce((s, r) => s + r.grossPayroll, 0);
  const totalNet = runs.reduce((s, r) => s + r.netPayroll, 0);
  const headcount = new Set(runs.flatMap((r) => r.lines.map((l) => l.employeeId))).size;

  return (
    <>
      <Banner banner={banner} onClear={clear} />

      <div className="kpi-grid">
        <div className="card">
          <div className="kpi-label">Payroll Runs</div>
          <div className="kpi-num tabular">{runs.length}</div>
        </div>
        <div className="card">
          <div className="kpi-label">Employees Paid</div>
          <div className="kpi-num tabular">{headcount}</div>
        </div>
        <div className="card">
          <div className="kpi-label">Gross Payroll (all runs)</div>
          <div className="kpi-num tabular">{formatRs(totalGross)}</div>
        </div>
        <div className="card">
          <div className="kpi-label">Net Payroll (all runs)</div>
          <div className="kpi-num tabular" style={{ color: 'var(--gold-bright-text)' }}>
            {formatRs(totalNet)}
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <div>
            <div className="card-title">Run Payroll</div>
            <div className="page-sub">
              Leave the employee list empty to run every active employee for the period. Select staff instead for a scoped run — a late/supplementary payment or a resignation settlement, incl. resigned employees. Statutory rates (OT, PF, SSF, TDS, festival bonus) are set up once under Employee Management → Salary Structure.
            </div>
          </div>
        </div>
        <div className="header-grid" style={{ marginBottom: 14 }}>
          <div className="field">
            <label>Month</label>
            <select className="input" value={periodMonth} onChange={(e) => setPeriodMonth(Number(e.target.value))}>
              {Array.from({ length: 12 }, (_, i) => i + 1).map((m) => (
                <option key={m} value={m}>
                  {salaryMonthLabel(m, calendar)}
                </option>
              ))}
            </select>
          </div>
          <div className="field">
            <label>Year</label>
            <input className="input" type="number" value={periodYear} onChange={(e) => setPeriodYear(Number(e.target.value))} />
          </div>
          <div className="field">
            <label>Run Type</label>
            <select className="input" value={runType} onChange={(e) => setRunType(e.target.value as 'Monthly' | 'FestivalBonus')}>
              <option value="Monthly">Monthly</option>
              <option value="FestivalBonus">Festival Bonus</option>
            </select>
          </div>
          <div className="field" ref={employeeWrapRef} style={{ position: 'relative' }}>
            <label>
              Employees{' '}
              <span className="muted" style={{ fontSize: 11 }}>
                {selectedEmployeeIds.length > 0 ? `${selectedEmployeeIds.length} selected` : 'all active'}
              </span>
            </label>
            <button
              type="button"
              className="input bs-btn"
              onClick={() => setEmployeesOpen((o) => !o)}
            >
              <span>
                {selectedEmployeeIds.length === 0
                  ? `All employees (${branchEmployees.length})`
                  : `Run for ${selectedEmployeeIds.length} employee${selectedEmployeeIds.length === 1 ? '' : 's'}`}
              </span>
              <svg width="10" height="6" viewBox="0 0 10 6" fill="none" style={{ opacity: 0.5 }}>
                <path d="M1 1l4 4 4-4" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
              </svg>
            </button>
            {employeesOpen && (
              <div className="emp-picker">
                <div className="emp-picker-head">
                  <span className="muted">
                    {selectedEmployeeIds.length === 0
                      ? 'Empty = full-month run for every active employee — tick staff for a scoped run instead.'
                      : `${selectedEmployeeIds.length} of ${branchEmployees.length} selected`}
                  </span>
                  <button className="btn btn-ghost" style={{ padding: '3px 10px', fontSize: 11 }} onClick={() => setSelectedEmployeeIds([])} title="Clear selection">
                    Clear
                  </button>
                </div>
                <div className="emp-picker-list">
                  {branchEmployees.map((e) => {
                    const on = selectedEmployeeIds.includes(e.id);
                    return (
                      <button type="button" key={e.id} className={`emp-picker-item${on ? ' on' : ''}`} onClick={() => toggleEmployee(e.id)}>
                        <span className={`tick${on ? ' on' : ''}`}>{on ? '✓' : ''}</span>
                        <span className="emp-picker-name">{e.fullName}</span>
                        <span className="emp-picker-role">{e.roleTitle ?? 'No role'}</span>
                        {!e.isActive && <span className="badge badge-danger">Resigned</span>}
                      </button>
                    );
                  })}
                  {branchEmployees.length === 0 && (
                    <div className="muted" style={{ padding: 12 }}>
                      No employees in this branch.
                    </div>
                  )}
                </div>
              </div>
            )}
          </div>
          <div className="field" style={{ display: 'flex', flexDirection: 'column', justifyContent: 'flex-end' }}>
            <button className="btn btn-primary btn-block" disabled={createRunMutation.isPending} onClick={() => { setEmployeesOpen(false); createRunMutation.mutate(); }}>
              {createRunMutation.isPending ? <span className="spinner" /> : selectedEmployeeIds.length > 0 ? `Run Selected (${selectedEmployeeIds.length})` : 'Run Payroll'}
            </button>
          </div>
        </div>

        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Period</th>
                <th>Type</th>
                <th style={{ textAlign: 'right' }}>Gross</th>
                <th style={{ textAlign: 'right' }}>Net</th>
                <th>Status</th>
                <th>Run At</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {runs.map((r) => (
                <Fragment key={r.id}>
                  <tr className="row-clickable" onClick={() => setExpandedRunId(expandedRunId === r.id ? null : r.id)}>
                    <td style={{ color: 'var(--text)' }}>
                        {salaryPeriodLabel(r.periodMonth, r.periodYear, calendar)}
                      </td>
                    <td>{r.runType}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(r.grossPayroll)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(r.netPayroll)}
                    </td>
                    <td>
                      <span
                        className={`badge ${STATUS_BADGE[r.status]}`}
                        title={
                          [
                            r.status !== 'Draft' && r.status !== 'Cancelled' && r.status !== 'Paid' ? `Calculated${r.status === 'Calculated' ? '' : ' ' + r.status}.` : '',
                            r.reviewedAtUtc && `Reviewed ${formatDateTime(r.reviewedAtUtc)}.`,
                            r.approvedAtUtc && `Approved ${formatDateTime(r.approvedAtUtc)}.`,
                            r.paidAtUtc && `Paid ${formatDateTime(r.paidAtUtc)}${r.paymentMode ? ` via ${r.paymentMode}` : ''}.`,
                          ]
                            .filter(Boolean)
                            .join(' ')
                        }
                      >
                        {r.status}
                        {r.status === 'Paid' && r.paymentMode ? (
                          <span className="muted" style={{ fontWeight: 400, marginLeft: 4 }}>
                            · {r.paymentMode}
                          </span>
                        ) : null}
                      </span>
                    </td>
                    <td>{formatDateTime(r.runAtUtc)}</td>
                    <td onClick={(e) => e.stopPropagation()}>
                      <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}>
                        {r.status === 'Draft' && (
                          <>
                            <button className="btn btn-primary" style={{ padding: '5px 10px', fontSize: 11 }} disabled={calculateMutation.isPending} onClick={() => calculateMutation.mutate(r.id)}>
                              Calculate
                            </button>
                            <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} disabled={recomputeMutation.isPending} onClick={() => recomputeMutation.mutate(r.id)}>
                              Recompute
                            </button>
                            <button className="btn btn-danger" style={{ padding: '5px 10px', fontSize: 11 }} disabled={cancelMutation.isPending} onClick={() => { if (window.confirm('Cancel this payroll run?')) cancelMutation.mutate(r.id); }}>
                              Cancel
                            </button>
                          </>
                        )}
                        {r.status === 'Calculated' && (
                          <>
                            <button className="btn btn-primary" style={{ padding: '5px 10px', fontSize: 11 }} disabled={reviewMutation.isPending} onClick={() => reviewMutation.mutate(r.id)}>
                              Review
                            </button>
                            <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} disabled={recomputeMutation.isPending} onClick={() => recomputeMutation.mutate(r.id)}>
                              Recompute
                            </button>
                            <button className="btn btn-danger" style={{ padding: '5px 10px', fontSize: 11 }} disabled={cancelMutation.isPending} onClick={() => { if (window.confirm('Cancel this payroll run?')) cancelMutation.mutate(r.id); }}>
                              Cancel
                            </button>
                          </>
                        )}
                        {r.status === 'Reviewed' && (
                          <>
                            <button className="btn btn-primary" style={{ padding: '5px 10px', fontSize: 11 }} disabled={approveMutation.isPending} onClick={() => approveMutation.mutate(r.id)}>
                              Approve
                            </button>
                            <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} disabled={recomputeMutation.isPending} onClick={() => recomputeMutation.mutate(r.id)}>
                              Recompute
                            </button>
                            <button className="btn btn-danger" style={{ padding: '5px 10px', fontSize: 11 }} disabled={cancelMutation.isPending} onClick={() => { if (window.confirm('Cancel this payroll run?')) cancelMutation.mutate(r.id); }}>
                              Cancel
                            </button>
                          </>
                        )}
                        {r.status === 'Approved' && (
                          <button
                            className="btn btn-primary"
                            style={{ padding: '5px 10px', fontSize: 11 }}
                            disabled={payMutation.isPending}
                            onClick={() => {
                              setPayTarget({ id: r.id, periodLabel: salaryPeriodLabel(r.periodMonth, r.periodYear, calendar) });
                              setPayMode('Cash');
                              setPayBankAccountId('');
                            }}
                          >
                            Pay
                          </button>
                        )}
                        <button
                          className="btn btn-ghost"
                          style={{ padding: '5px 10px', fontSize: 11 }}
                          onClick={() => {
                            setPayslipRunId(r.id);
                            setPayslipScope('all');
                          }}
                        >
                          Payslips
                        </button>
                      </div>
                    </td>
                  </tr>
                  {expandedRunId === r.id && (
                    <tr>
                      <td colSpan={7} style={{ padding: 0, borderTop: 'none' }}>
                        <div className="scroll-x" style={{ padding: '4px 0 14px' }}>
                          <RunLinesTable
                            run={r}
                            settings={settingsQuery.data ?? null}
                            onPayslip={(employeeId) => {
                              setPayslipRunId(r.id);
                              setPayslipScope(employeeId);
                            }}
                          />
                        </div>
                      </td>
                    </tr>
                  )}
                </Fragment>
              ))}
              {runs.length === 0 && (
                <tr>
                  <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No payroll runs yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>

      {payTarget && (
        <Modal
          title={`Pay Run — ${payTarget.periodLabel}`}
          onClose={() => setPayTarget(null)}
          width={460}
        >
          <div className="page-sub" style={{ marginTop: 0 }}>
            Advances & staff credit will be recovered and a journal posted against the account chosen below.
          </div>
          <div className="seg" style={{ margin: '12px 0' }}>
            <button className={`seg-btn${payMode === 'Cash' ? ' on' : ''}`} onClick={() => setPayMode('Cash')}>
              Cash
            </button>
            <button className={`seg-btn${payMode === 'Bank' ? ' on' : ''}`} onClick={() => setPayMode('Bank')}>
              Bank
            </button>
          </div>
          {payMode === 'Bank' && (
            <div className="field">
              <label>Bank Account</label>
              <select
                className="input"
                value={payBankAccountId}
                onChange={(e) => setPayBankAccountId(e.target.value)}
                disabled={bankAccountsQuery.isLoading}
              >
                {bankAccountsQuery.isLoading ? (
                  <option>Loading banks…</option>
                ) : (bankAccountsQuery.data ?? []).length === 0 ? (
                  <option value="">No bank accounts set up</option>
                ) : (
                  <>
                    <option value="">Select…</option>
                    {(bankAccountsQuery.data ?? []).map((b: PayrollBankAccountDto) => (
                      <option key={b.id} value={b.id}>
                        {b.name}
                      </option>
                    ))}
                  </>
                )}
              </select>
              {(bankAccountsQuery.data ?? []).length === 0 && !bankAccountsQuery.isLoading && (
                <div className="muted" style={{ fontSize: 11, marginTop: 4 }}>
                  Add a Bank ledger under Accounting → Chart of Accounts first.
                </div>
              )}
            </div>
          )}
          <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', marginTop: 16 }}>
            <button className="btn btn-ghost" onClick={() => setPayTarget(null)}>
              Cancel
            </button>
            <button
              className="btn btn-primary"
              disabled={payMutation.isPending || (payMode === 'Bank' && payBankAccountId === '')}
              onClick={() =>
                payMutation.mutate({
                  id: payTarget.id,
                  paymentMode: payMode,
                  bankAccountId: payMode === 'Bank' ? payBankAccountId : null,
                })
              }
            >
              {payMutation.isPending ? <span className="spinner" /> : `Confirm ${payMode} Payment`}
            </button>
          </div>
        </Modal>
      )}

      {payslipRunId && payslipsQuery.data && payslipsQuery.data.runId === payslipRunId && (
        <Modal
          title={`Payslips — ${salaryPeriodLabel(payslipsQuery.data.periodMonth, payslipsQuery.data.periodYear, calendar)}`}
          onClose={() => setPayslipRunId(null)}
          width={900}
        >
          <div className="no-print" style={{ display: 'flex', gap: 10, alignItems: 'center', marginBottom: 14 }}>
            <select className="input" style={{ width: 300 }} value={payslipScope} onChange={(e) => setPayslipScope(e.target.value)}>
              <option value="all">All employees ({payslipsQuery.data.payslips.length})</option>
              {payslipsQuery.data.payslips.map((p) => (
                <option key={p.employeeId} value={p.employeeId}>
                  {p.employeeName}
                </option>
              ))}
            </select>
            <button className="btn btn-primary" onClick={() => window.print()}>
              Print
            </button>
            {payslipsQuery.data.runStatus === 'Draft' && (
              <span className="muted" style={{ fontSize: 12 }}>
                Draft preview — computed figures, pay not yet disbursed.
              </span>
            )}
          </div>
          {payslipsQuery.data.payslips.length === 0 ? (
            <div className="empty-state" style={{ padding: 30 }}>
              No payslips to show — this run has no employee lines.
            </div>
          ) : (
            <div className="print-payslip">
              {payslipsQuery.data.payslips
                .filter((p) => payslipScope === 'all' || p.employeeId === payslipScope)
                .map((p) => (
                  <PayslipCard
                    key={p.employeeId}
                    ps={p}
                    settings={settingsQuery.data ?? null}
                    header={{
                      companyName: payslipsQuery.data.companyName,
                      taxLabel: payslipsQuery.data.taxLabel,
                      taxRegistrationNumber: payslipsQuery.data.taxRegistrationNumber,
                      branchName: payslipsQuery.data.branchName,
                      branchCity: payslipsQuery.data.branchCity,
                      branchAddress: payslipsQuery.data.branchAddress,
                      branchPhone: payslipsQuery.data.branchPhone,
                      periodLabel: salaryPeriodLabel(payslipsQuery.data.periodMonth, payslipsQuery.data.periodYear, calendar),
                      runType: payslipsQuery.data.runType,
                    }}
                  />
                ))}
            </div>
          )}
        </Modal>
      )}
    </>
  );
}

/** The payroll-run lines grid. Columns are shown only when they mean
 *  something: OT/PF/SSF/TDS only when the matching payroll setting is on,
 *  allowances/other-deductions/advance/staff-credit only when the run has
 *  non-zero values, and an attendance column with worked/total days. */
function RunLinesTable({ run, settings, onPayslip }: { run: PayrollRunDto; settings: PayrollSettingsDto | null; onPayslip?: (employeeId: string) => void }) {
  const lines = run.lines;
  const isFestival = run.runType === 'FestivalBonus';
  // Settings columns default to visible while settings are still loading so
  // the table never momentarily drops a column.
  const showOt = settings ? settings.overtimeEnabled : true;
  const showPf = settings ? settings.pfEnabled : true;
  const showSsf = settings ? settings.ssfEnabled : true;
  const showTds = settings ? settings.tdsEnabled : true;
  const showAllowances = isFestival || lines.some((l) => l.allowancesAmount > 0);
  const showDeductions = lines.some((l) => l.deductionsAmount > 0);
  const showAdvance = lines.some((l) => l.advanceDeductionAmount > 0);
  const showStaffCredit = settings
    ? settings.staffCreditDeductionEnabled || lines.some((l) => l.staffCreditDeductionAmount > 0)
    : true;
  const allZeroPaid = !isFestival && lines.length > 0 && lines.every((l) => l.paidDays === 0 && l.totalDays > 0);

  return (
    <>
      {allZeroPaid && (
        <div className="pl-row net" style={{ marginBottom: 8 }}>
          <span style={{ color: 'var(--danger)' }}>No paid days were counted for {run.periodYear}-{String(run.periodMonth).padStart(2, '0')} — attendance for this month was never marked.</span>
          <span className="muted" style={{ fontSize: 11 }}>Enter & finalize it under Attendance → Monthly Review, then Recompute.</span>
        </div>
      )}
      <table>
        <thead>
          <tr>
            <th>Employee</th>
            <th style={{ textAlign: 'right' }}>Basic</th>
            <th style={{ textAlign: 'right' }}>Attend.</th>
            {showAllowances && <th style={{ textAlign: 'right' }}>Allowances</th>}
            {showOt && <th style={{ textAlign: 'right' }}>OT</th>}
            <th style={{ textAlign: 'right' }}>Absent Ded.</th>
            <th style={{ textAlign: 'right' }}>Late</th>
            {showPf && <th style={{ textAlign: 'right' }}>PF (Ee/Er)</th>}
            {showSsf && <th style={{ textAlign: 'right' }}>SSF (Ee/Er)</th>}
            {showTds && <th style={{ textAlign: 'right' }}>TDS</th>}
            {showDeductions && <th style={{ textAlign: 'right' }}>Other Ded.</th>}
            {showAdvance && <th style={{ textAlign: 'right' }}>Advance</th>}
            {showStaffCredit && <th style={{ textAlign: 'right' }}>Staff Cr.</th>}
            <th style={{ textAlign: 'right' }}>Net Pay</th>
            <th>Status</th>
            {onPayslip && <th></th>}
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.id}>
              <td>
                <div className="emp">
                  <div className="avatar-sm">{l.employeeName.slice(0, 2).toUpperCase()}</div>
                  {l.employeeName}
                </div>
              </td>
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.basicAmount)}
              </td>
              <td style={{ textAlign: 'right' }} className="tabular">
                {l.totalDays > 0 ? (
                  <span>
                    {l.paidDays}/{l.totalDays}
                    {l.absentDays > 0 && <span className="muted"> · A{l.absentDays}</span>}
                  </span>
                ) : (
                  <span className="muted">—</span>
                )}
              </td>
              {showAllowances && (
                <td style={{ textAlign: 'right' }} className="tabular">
                  {formatRs(l.allowancesAmount)}
                </td>
              )}
              {showOt && (
                <td style={{ textAlign: 'right' }} className="tabular">
                  {formatRs(l.overtimeAmount)}
                </td>
              )}
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.lossOfPayAmount)}
              </td>
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.lateDeductionAmount)}
              </td>
              {showPf && (
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.pfEmployeeAmount)} / {formatRs(l.pfEmployerAmount)}
              </td>
            )}
            {showSsf && (
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.ssfEmployeeAmount)} / {formatRs(l.ssfEmployerAmount)}
              </td>
            )}
            {showTds && (
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.tdsAmount)}
              </td>
            )}
            {showDeductions && (
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.deductionsAmount)}
              </td>
            )}
            {showAdvance && (
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.advanceDeductionAmount)}
              </td>
            )}
            {showStaffCredit && (
              <td style={{ textAlign: 'right' }} className="tabular">
                {formatRs(l.staffCreditDeductionAmount)}
              </td>
            )}
            <td style={{ textAlign: 'right', color: 'var(--text)' }} className="tabular">
              {formatRs(l.netPayAmount)}
            </td>
            <td>
              <span
                className={`badge ${l.lineStatus === 'Ready' ? 'badge-success' : 'badge-gold'}`}
                title={
                  l.lineStatus === 'AttendancePending'
                    ? 'This month\u2019s attendance is not verified yet — finalize it under Attendance > Monthly Review & Finalize, then recompute.'
                    : l.lineStatus === 'LeaveDeduction'
                      ? 'Attendance finalized — basic pay reflects unpaid absence days.'
                      : 'Attendance finalized — no absences.'
                }
              >
                {l.lineStatus}
              </span>
            </td>
            {onPayslip && (
              <td>
                <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} onClick={() => onPayslip(l.employeeId)}>
                  Payslip
                </button>
              </td>
            )}
          </tr>
        ))}
      </tbody>
    </table>
    </>
  );
}
