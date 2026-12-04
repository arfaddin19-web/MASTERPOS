import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  checkIn,
  finalizeAttendance,
  getMonthAttendanceReview,
  getTodayAttendance,
  listAttendance,
  listEmployees,
  markAttendance,
  reopenAttendance,
  updateMonthlyAttendance,
} from '../../api/workforce';
import type { AttendanceReviewRowDto } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';
import { BsDatePicker } from '../../components/BsDatePicker';
import { formatDateTime, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, formatBsDate, toBsDate } from '../../lib/nepaliDate';
import { useSalaryCalendar } from '../../lib/useSalaryCalendar';

const STATUS_BADGE: Record<string, string> = { Present: 'badge-success', Late: 'badge-gold', Absent: 'badge-danger', OnLeave: 'badge-gold' };
const REVIEW_STATUS_BADGE: Record<string, string> = { Open: 'badge-neutral', Finalized: 'badge-success', Reopened: 'badge-gold' };

interface ReviewCounts {
  present: number;
  late: number;
  absent: number;
  leave: number;
}

function ReviewRowEditor({
  row,
  reviewMonth,
  reviewYear,
  calendar,
  counts,
  onCountsChange,
  onFinalize,
  onReopen,
}: {
  row: AttendanceReviewRowDto;
  reviewMonth: number;
  reviewYear: number;
  calendar: 'AD' | 'BS';
  counts: ReviewCounts | null;
  onCountsChange: (counts: ReviewCounts | null) => void;
  onFinalize: (row: AttendanceReviewRowDto) => void;
  onReopen: (row: AttendanceReviewRowDto) => void;
}) {
  const queryClient = useQueryClient();
  const { fail, succeed } = useBanner();
  const editable = row.status !== 'Finalized';
  const daysInMonth = calendar === 'BS' ? bsDaysInMonth(reviewYear, reviewMonth) : new Date(reviewYear, reviewMonth, 0).getDate();
  const effective: ReviewCounts = counts
    ?? { present: row.presentDays, late: row.lateDays, absent: row.absentDays, leave: row.leaveDays };
  const total = effective.present + effective.absent + effective.leave;
  const over = total > daysInMonth;
  const dirty =
    effective.present !== row.presentDays ||
    effective.late !== row.lateDays ||
    effective.absent !== row.absentDays ||
    effective.leave !== row.leaveDays;

  const updateMutation = useMutation({
    mutationFn: () =>
      updateMonthlyAttendance({
        employeeId: row.employeeId,
        periodMonth: reviewMonth,
        periodYear: reviewYear,
        presentDays: effective.present,
        lateDays: effective.late,
        absentDays: effective.absent,
        leaveDays: effective.leave,
      }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['attendance-review', reviewMonth, reviewYear] });
      queryClient.invalidateQueries({ queryKey: ['payroll-runs'] });
      onCountsChange(null);
      succeed(`Saved ${row.employeeName}'s attendance.`);
    },
    onError: fail,
  });

  const input = (key: keyof ReviewCounts, value: number) => (
    <input
      type="number"
      min={0}
      max={key === 'late' ? effective.present : daysInMonth}
      value={value}
      title={
        editable
          ? key === 'late'
            ? `How many of the present days were late (max ${effective.present})`
            : `Edit ${key === 'leave' ? 'Leave' : key[0].toUpperCase() + key.slice(1)} days (click to change)`
          : 'Reopen the month to edit'
      }
      onChange={(e) => {
        const raw = Math.trunc(Number(e.target.value) || 0);
        const next = Math.max(0, Math.min(raw, key === 'late' ? effective.present : daysInMonth));
        const patch: ReviewCounts = { ...effective, [key]: next };
        if (key === 'present' && patch.late > patch.present) patch.late = patch.present;
        onCountsChange(patch);
      }}
      className="tabular"
      style={{ width: 56, padding: '4px 6px', textAlign: 'right' }}
    />
  );

  const save = (next: () => void) =>
    updateMutation.mutate(undefined, { onSuccess: () => next() });

  return (
    <tr key={row.employeeId}>
      <td style={{ color: 'var(--text)' }}>{row.employeeName}</td>
      <td style={{ textAlign: 'right' }}>{editable ? input('present', effective.present) : <span className="tabular">{effective.present}</span>}</td>
      <td style={{ textAlign: 'right' }}>{editable ? input('late', effective.late) : <span className="tabular">{effective.late}</span>}</td>
      <td style={{ textAlign: 'right' }}>{editable ? input('absent', effective.absent) : <span className="tabular">{effective.absent}</span>}</td>
      <td style={{ textAlign: 'right' }}>{editable ? input('leave', effective.leave) : <span className="tabular">{effective.leave}</span>}</td>
      <td style={{ textAlign: 'right' }} className="tabular" title={over ? `${total} exceeds the ${daysInMonth} days of this month` : 'Present + Absent + Leave (Late is already included in Present)'}>
        <span style={over ? { color: 'var(--danger)' } : undefined}>{total}</span>
      </td>
      <td style={{ textAlign: 'right' }} className="tabular" title={`This month has ${daysInMonth} working days`}>
        {daysInMonth}
      </td>
      <td style={{ textAlign: 'right' }} className="tabular">
        {row.overtimeHours}
      </td>
      <td>
        <span className={`badge ${REVIEW_STATUS_BADGE[row.status] ?? 'badge-neutral'}`}>{row.status}</span>
        {(row.status === 'Finalized' && row.finalizedAtUtc) || (row.status === 'Reopened' && row.reopenedAtUtc) ? (
          <div className="muted" style={{ fontSize: 11, marginTop: 3 }}>
            {row.status === 'Reopened' ? `Reopened ${formatDateTime(row.reopenedAtUtc!)}` : `Locked ${formatDateTime(row.finalizedAtUtc!)}`}
          </div>
        ) : null}
      </td>
      <td>
        {editable ? (
          <button
            className="btn btn-ghost"
            style={{ padding: '5px 10px', fontSize: 11 }}
            title={over ? 'Counts total more than the days in this month.' : undefined}
            disabled={!dirty || over || updateMutation.isPending}
            onClick={() => save(() => {})}
          >
            {updateMutation.isPending ? <span className="spinner" /> : 'Save'}
          </button>
        ) : null}
        {editable ? (
          <button
            className="btn btn-primary"
            style={{ padding: '5px 10px', fontSize: 11, marginLeft: 4 }}
            disabled={over || updateMutation.isPending}
            onClick={() => {
              const label = dirty ? `Save ${row.employeeName}'s edits and finalize their attendance?` : `Verify & finalize ${row.employeeName}'s attendance for this month?`;
              if (!window.confirm(label)) return;
              if (dirty) save(() => onFinalize(row));
              else onFinalize(row);
            }}
          >
            {updateMutation.isPending ? <span className="spinner" /> : 'Save & Finalize'}
          </button>
        ) : (
          <button
            className="btn btn-ghost"
            style={{ padding: '5px 10px', fontSize: 11, marginLeft: 4 }}
            onClick={() => onReopen(row)}
          >
            Reopen
          </button>
        )}
      </td>
    </tr>
  );
}

export function AttendanceTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [markEmployeeId, setMarkEmployeeId] = useState('');
  const [markStatus, setMarkStatus] = useState('Present');
  const [markDate, setMarkDate] = useState(todayIso());
  const [markCheckIn, setMarkCheckIn] = useState('');
  const [markOt, setMarkOt] = useState('0');
  const [historyDate, setHistoryDate] = useState(todayIso());
  const now = new Date();
  const [reviewMonth, setReviewMonth] = useState(now.getMonth() + 1);
  const [reviewYear, setReviewYear] = useState(now.getFullYear());
  const [reopenReason, setReopenReason] = useState('');
  const [pendingReopen, setPendingReopen] = useState<AttendanceReviewRowDto | null>(null);
  const [draftCounts, setDraftCounts] = useState<Record<string, ReviewCounts>>({});
  const { calendar, monthLabel } = useSalaryCalendar();
  const todayBs = toBsDate(new Date());

  useEffect(() => {
    const nowAd = new Date();
    if (calendar === 'BS' && reviewYear < 2056) {
      setReviewMonth(todayBs.month);
      setReviewYear(todayBs.year);
    } else if (calendar === 'AD' && reviewYear >= 2056) {
      setReviewMonth(nowAd.getMonth() + 1);
      setReviewYear(nowAd.getFullYear());
    }
  }, [calendar]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    setDraftCounts({});
  }, [reviewMonth, reviewYear]); // eslint-disable-line react-hooks/exhaustive-deps

  const employeesQuery = useQuery({ queryKey: ['wf-employees-active'], queryFn: () => listEmployees(true) });
  const todayQuery = useQuery({ queryKey: ['attendance-today'], queryFn: getTodayAttendance });
  const historyQuery = useQuery({
    queryKey: ['attendance-history', historyDate],
    queryFn: () => listAttendance({ fromDate: historyDate, toDate: historyDate }),
  });
  const reviewQuery = useQuery({
    queryKey: ['attendance-review', reviewMonth, reviewYear],
    queryFn: () => getMonthAttendanceReview(reviewMonth, reviewYear),
  });

  const historyRows = historyQuery.data ?? [];
  const reviewRows = reviewQuery.data ?? [];
  const openCount = reviewRows.filter((r) => r.status === 'Open').length;
  const finalizedCount = reviewRows.filter((r) => r.status !== 'Open').length;
  const statusCounts = useMemo(() => {
    const counts: Record<string, number> = {};
    for (const a of historyRows) counts[a.status] = (counts[a.status] ?? 0) + 1;
    return counts;
  }, [historyQuery.data]); // eslint-disable-line react-hooks/exhaustive-deps

  function invalidate() {
    queryClient.invalidateQueries({ queryKey: ['attendance-today'] });
    queryClient.invalidateQueries({ queryKey: ['attendance-history'] });
    queryClient.invalidateQueries({ queryKey: ['attendance-review'] });
  }

  const checkInMutation = useMutation({
    mutationFn: (employeeId: string) => checkIn(employeeId),
    onSuccess: () => {
      invalidate();
      succeed('Checked in.');
    },
    onError: fail,
  });

  const markMutation = useMutation({
    mutationFn: () => {
      if (!markEmployeeId) throw new Error('Select an employee.');
      const checkInAtUtc = markStatus === 'Late' && markCheckIn ? `${markDate}T${markCheckIn}:00` : null;
      return markAttendance({ employeeId: markEmployeeId, attendanceDate: markDate, status: markStatus, checkInAtUtc, overtimeHours: Number(markOt) || 0 });
    },
    onSuccess: () => {
      invalidate();
      succeed('Attendance marked.');
    },
    onError: fail,
  });

  const finalizeMutation = useMutation({
    mutationFn: async (employeeIds: string[]) => {
      for (const id of employeeIds) {
        const c = draftCounts[id];
        const row = reviewRows.find((r) => r.employeeId === id);
        if (!c || !row) continue;
        if (c.present !== row.presentDays || c.late !== row.lateDays || c.absent !== row.absentDays || c.leave !== row.leaveDays) {
          await updateMonthlyAttendance({ employeeId: id, periodMonth: reviewMonth, periodYear: reviewYear, presentDays: c.present, lateDays: c.late, absentDays: c.absent, leaveDays: c.leave });
        }
      }
      return finalizeAttendance({ employeeIds, periodMonth: reviewMonth, periodYear: reviewYear });
    },
    onSuccess: (rows) => {
      invalidate();
      setDraftCounts({});
      setPendingReopen(null);
      succeed(`${rows.length} employee(s) verified & locked — payroll can now use this month.`);
    },
    onError: fail,
  });

  const reopenMutation = useMutation({
    mutationFn: () => {
      if (!pendingReopen) throw new Error('Choose an employee to reopen.');
      if (!reopenReason.trim()) throw new Error('A reason is required to reopen finalized attendance.');
      return reopenAttendance({ employeeId: pendingReopen.employeeId, periodMonth: reviewMonth, periodYear: reviewYear, reason: reopenReason.trim() });
    },
    onSuccess: (row) => {
      invalidate();
      setDraftCounts((prev) => {
        const next = { ...prev };
        delete next[row.employeeId];
        return next;
      });
      setPendingReopen(null);
      setReopenReason('');
      succeed(`${row.employeeName}'s attendance reopened for corrections.`);
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="card">
        <div className="card-head">
          <div className="card-title">Today's Attendance Snapshot</div>
          <span className="chip">{calendar === 'BS' ? formatBsDate(todayIso()) : todayIso()}</span>
        </div>
        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Employee</th>
                <th>Shift</th>
                <th>Check-in</th>
                <th>Check-out</th>
                <th style={{ textAlign: 'right' }}>OT Hrs</th>
                <th>Status</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {(todayQuery.data ?? []).map((row) => (
                <tr key={row.employeeId}>
                  <td>
                    <div className="emp">
                      <div className="avatar-sm">{row.employeeName.slice(0, 2).toUpperCase()}</div>
                      {row.employeeName}
                    </div>
                  </td>
                  <td>
                    {row.shiftName ? (
                      <>
                        <div>{row.shiftName}</div>
                        <div className="muted" style={{ fontSize: 11 }}>
                          {row.shiftStart && row.shiftEnd ? `${row.shiftStart} – ${row.shiftEnd}` : ''}
                          {row.standardHours != null ? ` · ${row.standardHours}h` : ''}
                        </div>
                      </>
                    ) : row.shiftStart && row.shiftEnd ? (
                      `${row.shiftStart} – ${row.shiftEnd}`
                    ) : (
                      '—'
                    )}
                  </td>
                  <td>{row.checkInAtUtc ? formatDateTime(row.checkInAtUtc) : '—'}</td>
                  <td>{row.checkOutAtUtc ? formatDateTime(row.checkOutAtUtc) : '—'}</td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    {row.overtimeHours ?? '—'}
                  </td>
                  <td>{row.status ? <span className={`badge ${STATUS_BADGE[row.status] ?? 'badge-neutral'}`}>{row.status}</span> : <span className="muted">—</span>}</td>
                  <td>
                    {!row.checkInAtUtc && (
                      <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} disabled={checkInMutation.isPending} onClick={() => checkInMutation.mutate(row.employeeId)}>
                        Check In
                      </button>
                    )}
                  </td>
                </tr>
              ))}
              {(todayQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No active employees.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>

      <div className="two-col">
        <div className="card">
          <div className="card-head" style={{ gap: 12, flexWrap: 'wrap' }}>
            <div className="card-title">Attendance History</div>
            {calendar === 'BS' ? (
              <BsDatePicker value={historyDate} onChange={setHistoryDate} className="mini-input" style={{ width: 150 }} />
            ) : (
              <input className="input mini-input" style={{ width: 150 }} type="date" value={historyDate} onChange={(e) => setHistoryDate(e.target.value)} />
            )}
            <span className="chip">{historyRows.length} marked</span>
          </div>
          <div className="frow" style={{ display: 'flex', gap: 8, padding: '0 12px 12px', flexWrap: 'wrap' }}>
            {['Present', 'Late', 'Absent', 'OnLeave'].map((s) => (
              <span key={s} className={`badge ${STATUS_BADGE[s]}`}>
                {s}: {statusCounts[s] ?? 0}
              </span>
            ))}
          </div>
          <div className="list-card compact" style={{ padding: '0 0 8px', border: 'none', background: 'none' }}>
            <div className="scroll-x">
              <table>
                <thead>
                  <tr>
                    <th>Date</th>
                    <th>Employee</th>
                    <th>Status</th>
                    <th style={{ textAlign: 'right' }}>OT Hrs</th>
                  </tr>
                </thead>
                <tbody>
                  {historyRows.map((a) => (
                    <tr key={a.id}>
                      <td>{calendar === 'BS' ? formatBsDate(a.attendanceDate) : a.attendanceDate}</td>
                      <td style={{ color: 'var(--text)' }}>{a.employeeName}</td>
                      <td>
                        <span className={`badge ${STATUS_BADGE[a.status] ?? 'badge-neutral'}`}>{a.status}</span>
                      </td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {a.overtimeHours}
                      </td>
                    </tr>
                  ))}
                  {historyRows.length === 0 && (
                    <tr>
                      <td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 28 }}>
                        No attendance marked for {historyDate}.
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div className="form-card compact">
          <div className="form-card-title">Manual Mark / Correction</div>
          <div className="field">
            <label>Employee</label>
            <select className="input" value={markEmployeeId} onChange={(e) => setMarkEmployeeId(e.target.value)}>
              <option value="">Select…</option>
              {(employeesQuery.data ?? []).map((e) => (
                <option key={e.id} value={e.id}>
                  {e.fullName}
                </option>
              ))}
            </select>
          </div>
          <div className="frow">
            <div className="field">
              <label>Date</label>
              {calendar === 'BS' ? (
                <BsDatePicker value={markDate} onChange={setMarkDate} />
              ) : (
                <input className="input" type="date" value={markDate} onChange={(e) => setMarkDate(e.target.value)} />
              )}
            </div>
            <div className="field">
              <label>Status</label>
              <select className="input" value={markStatus} onChange={(e) => { setMarkStatus(e.target.value); if (e.target.value !== 'Late') setMarkCheckIn(''); }}>
                <option value="Present">Present</option>
                <option value="Late">Late</option>
                <option value="Absent">Absent</option>
                <option value="OnLeave">On Leave</option>
              </select>
            </div>
          </div>
          {markStatus === 'Late' && (
            <div className="field">
              <label>Check-in Time <span className="muted">(late minute deduction is measured from this)</span></label>
              <input className="input" type="time" value={markCheckIn} onChange={(e) => setMarkCheckIn(e.target.value)} />
            </div>
          )}
          <div className="field">
            <label>Overtime Hours</label>
            <input className="input" type="number" step="0.25" value={markOt} onChange={(e) => setMarkOt(e.target.value)} />
          </div>
          <button className="btn btn-primary btn-block" disabled={markMutation.isPending} onClick={() => markMutation.mutate()}>
            {markMutation.isPending ? <span className="spinner" /> : 'Save Attendance'}
          </button>
        </div>
      </div>

      <div className="card">
        <div className="card-head" style={{ gap: 12, flexWrap: 'wrap' }}>
          <div className="card-title">Monthly Review &amp; Finalize</div>
          <select className="input mini-input" style={{ width: 150 }} value={reviewMonth} onChange={(e) => setReviewMonth(Number(e.target.value))}>
            {Array.from({ length: 12 }, (_, i) => i + 1).map((m) => (
              <option key={m} value={m}>
                {monthLabel(m)}
              </option>
            ))}
          </select>
          <select className="input mini-input" style={{ width: calendar === 'BS' ? 100 : 90 }} value={reviewYear} onChange={(e) => setReviewYear(Number(e.target.value))}>
            {(calendar === 'BS' ? bsYears().filter((y) => Math.abs(y - reviewYear) <= 5) : [now.getFullYear() - 1, now.getFullYear(), now.getFullYear() + 1]).map((y) => (
              <option key={y} value={y}>
                {calendar === 'BS' ? `${y} BS` : y}
              </option>
            ))}
          </select>
          <span className="chip">{openCount} open</span>
          <span className="chip">{finalizedCount} finalized</span>
          <span className="chip">{reviewRows.filter((r) => r.status === 'Reopened').length} reopened</span>
          <button
            className="btn btn-primary"
            style={{ marginLeft: 'auto' }}
            disabled={
              reviewRows.filter((r) => r.status === 'Open' || r.status === 'Reopened').length === 0 ||
              finalizeMutation.isPending
            }
            onClick={() => {
              const ids = reviewRows.filter((r) => r.status === 'Open' || r.status === 'Reopened').map((r) => r.employeeId);
              if (window.confirm(`Save & verify all ${ids.length} employee(s), then lock their attendance?`)) finalizeMutation.mutate(ids);
            }}
          >
            {finalizeMutation.isPending ? <span className="spinner" /> : 'Save & Finalize All'}
          </button>
        </div>
        {pendingReopen && (
          <div className="frow" style={{ display: 'flex', gap: 8, padding: '0 12px 12px', alignItems: 'center' }}>
            <span className="muted" style={{ fontSize: 12 }}>
              Reopening <b style={{ color: 'var(--text)' }}>{pendingReopen.employeeName}</b> —
            </span>
            <input
              className="input"
              style={{ flex: 1 }}
              placeholder="Reason required (tracked)…"
              value={reopenReason}
              onChange={(e) => setReopenReason(e.target.value)}
            />
            <button
              className="btn btn-primary"
              disabled={reopenMutation.isPending || !reopenReason.trim()}
              onClick={() => reopenMutation.mutate()}
            >
              {reopenMutation.isPending ? <span className="spinner" /> : 'Confirm Reopen'}
            </button>
            <button className="btn btn-ghost" disabled={reopenMutation.isPending} onClick={() => { setPendingReopen(null); setReopenReason(''); }}>
              Cancel
            </button>
          </div>
        )}
        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Employee</th>
                <th style={{ textAlign: 'right' }} title="Worked days — includes days where the employee arrived late">Present</th>
                <th style={{ textAlign: 'right' }} title="Of the presented days, how many were late (a sub-count, not extra days)">Late</th>
                <th style={{ textAlign: 'right' }}>Absent</th>
                <th style={{ textAlign: 'right' }}>Leave</th>
                <th style={{ textAlign: 'right' }} title="Present + Absent + Leave — Late is already inside Present">Marked</th>
                <th style={{ textAlign: 'right' }}>Total</th>
                <th style={{ textAlign: 'right' }}>OT Hrs</th>
                <th>Status</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {reviewRows.map((r) => (
                <ReviewRowEditor
                  key={r.employeeId}
                  row={r}
                  reviewMonth={reviewMonth}
                  reviewYear={reviewYear}
                  calendar={calendar}
                  counts={draftCounts[r.employeeId] ?? null}
                  onCountsChange={(c) =>
                    setDraftCounts((prev) => {
                      const next = { ...prev };
                      if (c) next[r.employeeId] = c;
                      else delete next[r.employeeId];
                      return next;
                    })
                  }
                  onFinalize={(row) => finalizeMutation.mutate([row.employeeId])}
                  onReopen={(row) => {
                    setPendingReopen(row);
                    setReopenReason('');
                  }}
                />
              ))}
              {reviewRows.length === 0 && (
                <tr>
                  <td colSpan={10} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No active employees to review.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </>
  );
}