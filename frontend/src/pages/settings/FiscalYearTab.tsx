import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  createFiscalYear,
  deleteFiscalYear,
  getFiscalYears,
  setCurrentFiscalYear,
  updateFiscalYear,
} from '../../api/settings';
import { useBanner, Banner } from '../../components/Shared';
import { BsDatePicker } from '../../components/BsDatePicker';
import { bsDaysInMonth, bsYears, fromBsDate, isoToBsStr, toBsDate } from '../../lib/nepaliDate';
import { todayIso } from '../../lib/format';
import type { FiscalYearDto } from '../../api/types';

type FormState = { label: string; startDate: string; endDate: string; isCurrent: boolean };

const emptyForm: FormState = { label: '', startDate: '', endDate: '', isCurrent: false };

const btnSm: React.CSSProperties = { padding: '4px 10px', fontSize: 11.5 };

const FY_YEARS = bsYears().filter((y) => y < 2099);

/** Nepali rule: the fiscal year opens 1 Shrawan and closes on the last day
 *  of Ashadh (31 or 32) of the next BS year. Returns AD ISO start/end + the
 *  "83/84"-style label, or null when the data table does not cover year y+1. */
function fyDates(y: number): { start: string; end: string; label: string } | null {
  const start = fromBsDate(y, 4, 1);
  const end = fromBsDate(y + 1, 3, bsDaysInMonth(y + 1, 3));
  if (!start || !end) return null;
  const label = `${String(y % 100).padStart(2, '0')}/${String((y + 1) % 100).padStart(2, '0')}`;
  return { start, end, label };
}

/** BS year whose fiscal window holds today (Shrawan..Chaitra → that year,
 *  Baisakh..Ashadh → the year before). */
const FY_YEAR_TODAY = (() => {
  const b = toBsDate(new Date());
  return b.month >= 4 ? b.year : b.year - 1;
})();

export function FiscalYearTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const yearsQuery = useQuery({ queryKey: ['fiscal-years'], queryFn: getFiscalYears });
  const [editing, setEditing] = useState<FiscalYearDto | null>(null);
  const [form, setForm] = useState<FormState>(emptyForm);
  const [nepaliFy, setNepaliFy] = useState<number | null>(null);

  const mutate = (patch: Partial<FormState>) => setForm((f) => ({ ...f, ...patch }));

  /** Fill Start/End from the Nepali rule: Shrawan 1 → last day of Ashadh. */
  const autoFill = (y: number) => {
    const d = fyDates(y);
    if (!d) return;
    setNepaliFy(y);
    const today = todayIso();
    mutate({
      label: d.label,
      startDate: d.start,
      endDate: d.end,
      isCurrent: editing ? form.isCurrent : today >= d.start && today <= d.end,
    });
  };

  const refetch = () => queryClient.invalidateQueries({ queryKey: ['fiscal-years'] });

  const createMutation = useMutation({
    mutationFn: (f: FormState) =>
      createFiscalYear({ label: f.label, startDate: f.startDate, endDate: f.endDate, isCurrent: f.isCurrent }),
    onSuccess: () => {
      refetch();
      setForm(emptyForm);
      setNepaliFy(null);
      succeed('Fiscal year added.');
    },
    onError: fail,
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, f }: { id: string; f: FormState }) =>
      updateFiscalYear(id, { label: f.label, startDate: f.startDate, endDate: f.endDate, isCurrent: f.isCurrent }),
    onSuccess: () => {
      refetch();
      setEditing(null);
      succeed('Fiscal year updated.');
    },
    onError: fail,
  });

  const currentMutation = useMutation({
    mutationFn: (id: string) => setCurrentFiscalYear(id),
    onSuccess: () => {
      refetch();
      succeed('Current fiscal year updated.');
    },
    onError: fail,
  });

  const removeMutation = useMutation({
    mutationFn: (id: string) => deleteFiscalYear(id),
    onSuccess: () => {
      refetch();
      succeed('Fiscal year deleted.');
    },
    onError: fail,
  });

  const startEdit = (y: FiscalYearDto) => {
    setEditing(y);
    setForm({ label: y.label, startDate: y.startDate, endDate: y.endDate, isCurrent: y.isCurrent });
    const b = toBsDate(y.startDate);
    setNepaliFy(b.month >= 4 ? b.year : b.year - 1);
  };

  const saving = editing ? updateMutation.isPending : createMutation.isPending;

  return (
    <div className="stack">
      <Banner banner={banner} onClear={clear} />
      {yearsQuery.isLoading && <div className="page-sub">Loading…</div>}
      {yearsQuery.isError && <div className="error-text">Couldn't load the fiscal years.</div>}

      {yearsQuery.data && (
        <>
          <div className="toolbar">
            <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
              <div className="chip">{yearsQuery.data.length} Fiscal Years</div>
              <div className="chip">
                {yearsQuery.data.find((y) => y.isCurrent)?.label ?? 'No current year'}{' '}
                <span className="chip-dot" style={{ background: 'var(--success)' }} />
              </div>
            </div>
          </div>

          {/* List and the add/edit form sit side by side, half the width each,
              so the whole page fits one screen without scrolling. */}
          <div className="fiscal-split">
            <div className="card">
              <div className="card-head">
                <div className="card-title">Fiscal Years</div>
              </div>
              <div className="page-sub" style={{ marginTop: -4, marginBottom: 8 }}>
                Serial counters for sales, purchase and stock vouchers restart at 1 in each year. The{' '}
                <b>current</b> year is the fallback for dates outside every period.
              </div>
              <table className="fy-table">
              <thead>
                <tr>
                  <th>Label</th>
                  <th>Period</th>
                  <th>Status</th>
                  <th style={{ textAlign: 'right' }}>Actions</th>
                </tr>
              </thead>
              <tbody>
                {yearsQuery.data.map((y) => (
                  <tr key={y.id}>
                    <td style={{ color: 'var(--text)', fontWeight: 600 }}>{y.label}</td>
                    <td>
                      <div className="tabular">{y.startDate} → {y.endDate}</div>
                      <div className="muted" style={{ fontSize: 10.5 }}>{isoToBsStr(y.startDate)} → {isoToBsStr(y.endDate)}</div>
                    </td>
                    <td>
                      {y.isCurrent && <span className="badge badge-gold">Current</span>}
                      {y.isActiveNow && <span className="badge badge-success">Active</span>}
                    </td>
                    <td>
                      <div style={{ display: 'flex', gap: 4, justifyContent: 'flex-end' }}>
                        <button
                          type="button"
                          className="btn"
                          style={btnSm}
                          disabled={currentMutation.isPending || y.isCurrent}
                          onClick={() => currentMutation.mutate(y.id)}
                          title="Make this the fiscal year used when a date falls outside every defined period"
                        >
                          Current
                        </button>
                        <button type="button" className="btn" style={btnSm} onClick={() => startEdit(y)} title="Edit this year">
                          Edit
                        </button>
                        <button
                          type="button"
                          className="btn btn-danger"
                          style={btnSm}
                          disabled={removeMutation.isPending}
                          onClick={() => {
                            if (window.confirm(`Delete fiscal year ${y.label}?`)) removeMutation.mutate(y.id);
                          }}
                          title="Delete this year"
                        >
                          Del
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
                {yearsQuery.data.length === 0 && (
                  <tr>
                    <td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 20 }}>
                      No fiscal years defined yet — add one beside.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>

          <div className="form-card compact">
            <div className="form-head">
              <div className="form-card-title">{editing ? `Edit Fiscal Year ${editing.label}` : 'Add Fiscal Year'}</div>
              {editing && (
                <button
                  type="button"
                  className="close-x"
                  onClick={() => {
                    setEditing(null);
                    setForm(emptyForm);
                    setNepaliFy(null);
                  }}
                >
                  ✕
                </button>
              )}
            </div>
            <div className="field" style={{ marginBottom: 14 }}>
              <label>Nepali Fiscal Year (auto-fill)</label>
              <select
                className="input"
                value={nepaliFy ?? ''}
                onChange={(e) => {
                  const v = Number(e.target.value);
                  if (v) autoFill(v);
                }}
              >
                <option value="">— pick a Nepali year to fill the dates —</option>
                {FY_YEARS.map((y) => {
                  const d = fyDates(y);
                  return (
                    <option key={y} value={y}>
                      {d?.label ?? ''} BS · Shrawan 1, {y} → Ashadh {bsDaysInMonth(y + 1, 3)}, {y + 1}
                    </option>
                  );
                })}
              </select>
              <div className="muted" style={{ fontSize: 11.5, marginTop: 3 }}>
                Shrawan 1 → last day of Ashadh. Picking a year fills Label, Start and End — adjust below if needed.
              </div>
            </div>
            <div className="fy-form-grid">
              <div className="field">
                <label>Label</label>
                <input
                  className="input"
                  value={form.label}
                  onChange={(e) => mutate({ label: e.target.value })}
                  placeholder="e.g. 84/85"
                />
              </div>
              <div className="field">
                <label>Is Current</label>
                <select className="input" value={form.isCurrent ? 'true' : 'false'} onChange={(e) => mutate({ isCurrent: e.target.value === 'true' })}>
                  <option value="false">No</option>
                  <option value="true">Yes</option>
                </select>
              </div>
              <div className="field span2">
                <label>Start Date (AD · BS)</label>
                <div style={{ display: 'flex', gap: 8 }}>
                  <input type="date" className="input" style={{ flex: 1, minWidth: 0 }} value={form.startDate} onChange={(e) => mutate({ startDate: e.target.value })} />
                  <BsDatePicker value={form.startDate} onChange={(iso) => mutate({ startDate: iso })} className="mini-input" style={{ width: 150 }} />
                </div>
              </div>
              <div className="field span2">
                <label>End Date (AD · BS)</label>
                <div style={{ display: 'flex', gap: 8 }}>
                  <input type="date" className="input" style={{ flex: 1, minWidth: 0 }} value={form.endDate} onChange={(e) => mutate({ endDate: e.target.value })} />
                  <BsDatePicker value={form.endDate} onChange={(iso) => mutate({ endDate: iso })} className="mini-input" style={{ width: 150 }} />
                </div>
              </div>
            </div>
            <div className="form-foot">
              <button
                type="button"
                className="btn btn-primary"
                disabled={saving}
                onClick={() => (editing ? updateMutation.mutate({ id: editing.id, f: form }) : createMutation.mutate(form))}
              >
                {saving ? <span className="spinner" /> : editing ? 'Save Changes' : 'Add Fiscal Year'}
              </button>
              {editing && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setEditing(null);
                    setForm(emptyForm);
                    setNepaliFy(null);
                  }}
                >
                  Cancel
                </button>
              )}
            </div>
          </div>
          </div>
        </>
      )}
    </div>
  );
}