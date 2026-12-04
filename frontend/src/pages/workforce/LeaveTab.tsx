import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { approveLeave, cancelLeave, createLeaveRequest, listEmployees, listLeaveRequests, rejectLeave } from '../../api/workforce';
import { Banner, useBanner } from '../../components/Shared';
import { BsDatePicker } from '../../components/BsDatePicker';
import { formatDate, todayIso } from '../../lib/format';
import { formatBsDate } from '../../lib/nepaliDate';
import { useSalaryCalendar } from '../../lib/useSalaryCalendar';

const STATUS_BADGE: Record<string, string> = { Pending: 'badge-gold', Approved: 'badge-success', Rejected: 'badge-danger', Cancelled: 'badge-neutral' };

export function LeaveTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [showForm, setShowForm] = useState(false);
  const [employeeId, setEmployeeId] = useState('');
  const [leaveType, setLeaveType] = useState('Sick');
  const [singleDay, setSingleDay] = useState(true);
  const [leaveDate, setLeaveDate] = useState(todayIso());
  const [fromDate, setFromDate] = useState(todayIso());
  const [toDate, setToDate] = useState(todayIso());
  const [reason, setReason] = useState('');
  const { calendar } = useSalaryCalendar();

  const employeesQuery = useQuery({ queryKey: ['wf-employees-active'], queryFn: () => listEmployees(true) });
  const requestsQuery = useQuery({ queryKey: ['leave-requests'], queryFn: () => listLeaveRequests() });

  function invalidate() {
    queryClient.invalidateQueries({ queryKey: ['leave-requests'] });
  }

  const createMutation = useMutation({
    mutationFn: () => {
      if (!employeeId) throw new Error('Select an employee.');
      const from = singleDay ? leaveDate : fromDate;
      const to = singleDay ? leaveDate : toDate;
      if (!from || !to) throw new Error('Pick the leave date(s).');
      if (to < from) throw new Error('The "to" date can\'t be before "from".');
      return createLeaveRequest({ employeeId, leaveType, fromDate: from, toDate: to, reason: reason.trim() || null });
    },
    onSuccess: () => {
      invalidate();
      succeed('Leave request submitted.');
      setReason('');
      setShowForm(false);
    },
    onError: fail,
  });

  const approveMutation = useMutation({ mutationFn: (id: string) => approveLeave(id), onSuccess: () => { invalidate(); succeed('Leave approved.'); }, onError: fail });
  const rejectMutation = useMutation({ mutationFn: (id: string) => rejectLeave(id), onSuccess: () => { invalidate(); succeed('Leave rejected.'); }, onError: fail });
  const cancelMutation = useMutation({ mutationFn: (id: string) => cancelLeave(id), onSuccess: () => { invalidate(); succeed('Leave cancelled.'); }, onError: fail });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className={showForm ? 'two-col' : ''}>
        <div className="card">
          <div className="card-head">
            <div className="card-title">Leave Requests</div>
            <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <span className="chip">{(requestsQuery.data ?? []).length} total</span>
              {!showForm && (
                <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 12 }} onClick={() => setShowForm(true)}>
                  + New Leave
                </button>
              )}
            </div>
          </div>
          <div className="scroll-x">
            <table>
              <thead>
                <tr>
                  <th>Employee</th>
                  <th>Type</th>
                  <th>Dates</th>
                  <th>Status</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                {(requestsQuery.data ?? []).map((r) => (
                  <tr key={r.id}>
                    <td style={{ color: 'var(--text)' }}>{r.employeeName}</td>
                    <td>{r.leaveType}</td>
                    <td>
                      {calendar === 'BS'
                        ? (formatBsDate(r.fromDate) === formatBsDate(r.toDate) ? formatBsDate(r.fromDate) : `${formatBsDate(r.fromDate)} – ${formatBsDate(r.toDate)}`)
                        : (formatDate(r.fromDate) === formatDate(r.toDate) ? formatDate(r.fromDate) : `${formatDate(r.fromDate)} – ${formatDate(r.toDate)}`)}
                    </td>
                    <td>
                      <span className={`badge ${STATUS_BADGE[r.status]}`}>{r.status}</span>
                    </td>
                    <td>
                      {r.status === 'Pending' && (
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} onClick={() => approveMutation.mutate(r.id)}>
                            Approve
                          </button>
                          <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} onClick={() => rejectMutation.mutate(r.id)}>
                            Reject
                          </button>
                          <button className="btn btn-ghost" style={{ padding: '5px 10px', fontSize: 11 }} onClick={() => cancelMutation.mutate(r.id)}>
                            Cancel
                          </button>
                        </div>
                      )}
                    </td>
                  </tr>
                ))}
                {(requestsQuery.data ?? []).length === 0 && (
                  <tr>
                    <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      No leave requests yet.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>

        {showForm && (
          <div className="form-card compact">
            <div className="card-head" style={{ padding: 0, marginBottom: 12 }}>
              <div className="card-title">New Leave Request</div>
              <button className="btn btn-ghost" style={{ padding: '4px 10px', fontSize: 11 }} onClick={() => setShowForm(false)}>
                Cancel
              </button>
            </div>
            <div className="field">
              <label>Employee</label>
              <select className="input" value={employeeId} onChange={(e) => setEmployeeId(e.target.value)}>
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
                <label>Leave Type</label>
                <select className="input" value={leaveType} onChange={(e) => setLeaveType(e.target.value)}>
                  <option value="Sick">Sick</option>
                  <option value="Casual">Casual</option>
                  <option value="Annual">Annual</option>
                  <option value="Unpaid">Unpaid</option>
                </select>
              </div>
              <div className="field">
                <label>Duration</label>
                <select className="input" value={singleDay ? '1' : 'range'} onChange={(e) => setSingleDay(e.target.value === '1')}>
                  <option value="1">Single day</option>
                  <option value="range">Multiple days</option>
                </select>
              </div>
            </div>
            {singleDay ? (
              <div className="field">
                <label>Leave Date</label>
                {calendar === 'BS' ? (
                  <BsDatePicker value={leaveDate} onChange={setLeaveDate} />
                ) : (
                  <input className="input" type="date" value={leaveDate} onChange={(e) => setLeaveDate(e.target.value)} />
                )}
              </div>
            ) : (
              <div className="frow">
                <div className="field">
                  <label>From</label>
                  {calendar === 'BS' ? (
                    <BsDatePicker value={fromDate} onChange={setFromDate} />
                  ) : (
                    <input className="input" type="date" value={fromDate} onChange={(e) => setFromDate(e.target.value)} />
                  )}
                </div>
                <div className="field">
                  <label>To</label>
                  {calendar === 'BS' ? (
                    <BsDatePicker value={toDate} onChange={setToDate} />
                  ) : (
                    <input className="input" type="date" value={toDate} onChange={(e) => setToDate(e.target.value)} />
                  )}
                </div>
              </div>
            )}
            <div className="field">
              <label>Reason</label>
              <input className="input" value={reason} onChange={(e) => setReason(e.target.value)} />
            </div>
            <button className="btn btn-primary btn-block" disabled={createMutation.isPending} onClick={() => createMutation.mutate()}>
              {createMutation.isPending ? <span className="spinner" /> : 'Submit Request'}
            </button>
          </div>
        )}
      </div>
    </>
  );
}