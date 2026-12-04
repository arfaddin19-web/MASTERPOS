import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createAdvance, listAdvances, listEmployees, recoverAdvance } from '../../api/workforce';
import type { DuesType } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';
import { BsDatePicker } from '../../components/BsDatePicker';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { formatBsDate } from '../../lib/nepaliDate';
import { useSalaryCalendar } from '../../lib/useSalaryCalendar';

const STATUS_BADGE: Record<string, string> = { Open: 'badge-gold', PartiallyRecovered: 'badge-gold', Recovered: 'badge-success' };
const PAYMENT_MODES = ['Cash', 'Bank Transfer', 'Cheque', 'PDC', 'Fonepay', 'eSewa', 'Khalti', 'Card'];
const DUES_FILTERS: { value: '' | DuesType; label: string }[] = [
  { value: '', label: 'All dues' },
  { value: 'Advance', label: 'Cash advances' },
  { value: 'StaffCredit', label: 'Staff credit sales' },
];

export function AdvancesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [duesFilter, setDuesFilter] = useState<'' | DuesType>('');
  const [showForm, setShowForm] = useState(false);
  const [employeeId, setEmployeeId] = useState('');
  const [amount, setAmount] = useState('');
  const [advanceDate, setAdvanceDate] = useState(todayIso());
  const [paymentMode, setPaymentMode] = useState('Cash');
  const [reason, setReason] = useState('');
  const [recoverAmounts, setRecoverAmounts] = useState<Record<string, string>>({});
  const [recoverModes, setRecoverModes] = useState<Record<string, string>>({});
  const { calendar } = useSalaryCalendar();

  const employeesQuery = useQuery({ queryKey: ['wf-employees-active'], queryFn: () => listEmployees(true) });
  const advancesQuery = useQuery({
    queryKey: ['advances', duesFilter],
    queryFn: () => listAdvances(duesFilter ? { duesType: duesFilter } : {}),
  });

  function invalidate() {
    queryClient.invalidateQueries({ queryKey: ['advances'] });
  }

  const createMutation = useMutation({
    mutationFn: () => {
      if (!employeeId) throw new Error('Select an employee.');
      const amt = Number(amount);
      if (!amt || amt <= 0) throw new Error('Enter a positive amount.');
      return createAdvance({ employeeId, amount: amt, advanceDate, paymentMode, reason: reason.trim() || null });
    },
    onSuccess: () => {
      invalidate();
      succeed('Advance recorded, entry posted.');
      setAmount('');
      setReason('');
      setShowForm(false);
    },
    onError: fail,
  });

  const recoverMutation = useMutation({
    mutationFn: ({ id, amount: amt, mode }: { id: string; amount: number; mode: string }) => recoverAdvance(id, amt, mode),
    onSuccess: () => {
      invalidate();
      succeed('Recovery recorded, entry posted.');
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className={showForm ? 'two-col' : ''}>
        <div className="card">
          <div className="card-head">
            <div className="card-title">Employee Dues</div>
            <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <span className="chip">{(advancesQuery.data ?? []).length} total</span>
              {!showForm && (
                <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 12 }} onClick={() => setShowForm(true)}>
                  + New Advance
                </button>
              )}
            </div>
          </div>
          <div className="frow" style={{ marginBottom: 10 }}>
            {DUES_FILTERS.map((f) => (
              <button key={f.label} className={`btn btn-ghost${duesFilter === f.value ? ' btn-active' : ''}`} style={{ padding: '4px 10px', fontSize: 11 }} onClick={() => setDuesFilter(f.value)}>
                {f.label}
              </button>
            ))}
          </div>
          <div className="scroll-x">
            <table>
              <thead>
                <tr>
                  <th>Employee</th>
                  <th>Type</th>
                  <th>Date</th>
                  <th>Paid via</th>
                  <th style={{ textAlign: 'right' }}>Amount</th>
                  <th style={{ textAlign: 'right' }}>Balance</th>
                  <th>Status</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                {(advancesQuery.data ?? []).map((a) => (
                  <tr key={a.id}>
                    <td>
                      <div className="emp">
                        <div className="avatar-sm">{a.employeeName.slice(0, 2).toUpperCase()}</div>
                        <div>
                          <div style={{ color: 'var(--text)' }}>{a.employeeName}</div>
                          {formatRs(a.amountRecovered) > 0 && a.recoveries?.length ? (
                            <div className="muted" style={{ fontSize: 11 }}>
                              {a.recoveries.map((r) => `Rs ${formatRs(r.amount)} via ${r.paymentMode ?? 'sundry'}`).join(' · ')}
                            </div>
                          ) : null}
                        </div>
                      </div>
                    </td>
                    <td>
                      <span className={`badge ${a.duesType === 'StaffCredit' ? 'badge-gold' : 'badge-neutral'}`}>
                        {a.duesType === 'StaffCredit' ? 'Staff Credit' : 'Advance'}
                      </span>
                    </td>
                    <td>{calendar === 'BS' ? formatBsDate(a.advanceDate) : formatDate(a.advanceDate)}</td>
                    <td>{a.paymentMode ? <span className="badge badge-neutral">{a.paymentMode}</span> : <span className="muted">—</span>}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(a.amount)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(a.balance)}
                    </td>
                    <td>
                      <span className={`badge ${STATUS_BADGE[a.status]}`}>{a.status}</span>
                    </td>
                    <td>
                      {a.status !== 'Recovered' && (
                        <div className="field-row" style={{ minWidth: 190 }}>
                          <select
                            className="input mini-input"
                            style={{ width: 64 }}
                            value={recoverModes[a.id] ?? 'Cash'}
                            onChange={(e) => setRecoverModes((m) => ({ ...m, [a.id]: e.target.value }))}
                          >
                            {PAYMENT_MODES.map((m) => (
                              <option key={m} value={m}>
                                {m}
                              </option>
                            ))}
                          </select>
                          <input
                            className="input mini-input"
                            style={{ width: 64 }}
                            placeholder="0"
                            value={recoverAmounts[a.id] ?? ''}
                            onChange={(e) => setRecoverAmounts((m) => ({ ...m, [a.id]: e.target.value }))}
                          />
                          <button
                            className="btn btn-ghost"
                            style={{ padding: '5px 10px', fontSize: 11 }}
                            onClick={() => {
                              const amt = Number(recoverAmounts[a.id]);
                              if (!amt || amt <= 0) return fail(new Error('Enter a recovery amount.'));
                              recoverMutation.mutate({ id: a.id, amount: amt, mode: recoverModes[a.id] ?? 'Cash' });
                            }}
                          >
                            Recover
                          </button>
                        </div>
                      )}
                    </td>
                  </tr>
                ))}
                {(advancesQuery.data ?? []).length === 0 && (
                  <tr>
                    <td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      No dues yet.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>

        {showForm && (
          <div className="form-card compact">
            <div className="card-head" style={{ padding: 0, marginBottom: 14 }}>
              <div className="card-title">New Advance</div>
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
                <label>Amount</label>
                <input className="input" type="number" step="0.01" value={amount} onChange={(e) => setAmount(e.target.value)} />
              </div>
              <div className="field">
                <label>Date</label>
                {calendar === 'BS' ? (
                  <BsDatePicker value={advanceDate} onChange={setAdvanceDate} />
                ) : (
                  <input className="input" type="date" value={advanceDate} onChange={(e) => setAdvanceDate(e.target.value)} />
                )}
              </div>
            </div>
            <div className="field">
              <label>Paid via (source of funds)</label>
              <select className="input" value={paymentMode} onChange={(e) => setPaymentMode(e.target.value)}>
                {PAYMENT_MODES.map((m) => (
                  <option key={m} value={m}>
                    {m}
                  </option>
                ))}
              </select>
              <div className="muted" style={{ fontSize: 11, marginTop: 6 }}>
                Cash → cash account · Bank Transfer / Fonepay / eSewa / Khalti / Card → bank account · Cheque / PDC → cheques issued liability.
              </div>
            </div>
            <div className="field">
              <label>Reason</label>
              <input className="input" value={reason} onChange={(e) => setReason(e.target.value)} />
            </div>
            <button className="btn btn-primary btn-block" disabled={createMutation.isPending} onClick={() => createMutation.mutate()}>
              {createMutation.isPending ? <span className="spinner" /> : 'Record Advance'}
            </button>
          </div>
        )}
      </div>
    </>
  );
}