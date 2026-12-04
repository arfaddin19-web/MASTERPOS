import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  bulkAssignRoster,
  createShift,
  deleteRoster,
  deleteShift,
  listEmployees,
  listRoster,
  listShifts,
  updateShift,
} from '../../api/workforce';
import type { ShiftDefinitionDto } from '../../api/types';
import { Banner, Switch, useBanner } from '../../components/Shared';
import { BsDatePicker } from '../../components/BsDatePicker';
import { formatDate } from '../../lib/format';
import { formatBsDate } from '../../lib/nepaliDate';
import { useSalaryCalendar } from '../../lib/useSalaryCalendar';

function startOfWeek() {
  const d = new Date();
  const day = (d.getDay() + 6) % 7;
  d.setDate(d.getDate() - day);
  return d.toISOString().slice(0, 10);
}
function endOfWeek() {
  const d = new Date(startOfWeek());
  d.setDate(d.getDate() + 6);
  return d.toISOString().slice(0, 10);
}

interface ShiftSegmentForm {
  startTime: string;
  endTime: string;
}
interface ShiftForm {
  name: string;
  segments: ShiftSegmentForm[];
  isActive: boolean;
}
function blankShift(): ShiftForm {
  return { name: '', segments: [{ startTime: '09:00', endTime: '17:00' }], isActive: true };
}
function shiftToForm(s: ShiftDefinitionDto): ShiftForm {
  const segments =
    s.segments.length > 0
      ? s.segments.map((seg) => ({ startTime: seg.startTime.slice(0, 5), endTime: seg.endTime.slice(0, 5) }))
      : [{ startTime: s.startTime.slice(0, 5), endTime: s.endTime.slice(0, 5) }];
  return { name: s.name, segments, isActive: s.isActive };
}

const timeLabel = (t: string) => t.slice(0, 5);

const hoursLabel = (h: number) => `${Number.isInteger(h) ? h : h.toFixed(1)}h`;

type ShiftMode = 'idle' | 'view' | 'create' | 'edit';

export function ShiftsRosterTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const { calendar } = useSalaryCalendar();

  const [shiftId, setShiftId] = useState<string | null>(null);
  const [shiftMode, setShiftMode] = useState<ShiftMode>('idle');
  const [shiftForm, setShiftForm] = useState<ShiftForm>(blankShift());

  const [rEmployeeId, setREmployeeId] = useState('');
  const [rFrom, setRFrom] = useState(startOfWeek());
  const [rTo, setRTo] = useState(endOfWeek());

  const [bulkEmployeeId, setBulkEmployeeId] = useState('');
  const [bulkShiftId, setBulkShiftId] = useState('');
  const [bulkFrom, setBulkFrom] = useState(startOfWeek());
  const [bulkTo, setBulkTo] = useState(endOfWeek());

  const employeesQuery = useQuery({ queryKey: ['wf-employees-active'], queryFn: () => listEmployees(true) });
  const shiftsQuery = useQuery({ queryKey: ['shifts'], queryFn: listShifts });
  const rosterQuery = useQuery({
    queryKey: ['roster', rEmployeeId, rFrom, rTo],
    queryFn: () => listRoster({ fromDate: rFrom, toDate: rTo, employeeId: rEmployeeId || undefined }),
  });

  const selectedShift = (shiftsQuery.data ?? []).find((s) => s.id === shiftId) ?? null;
  useEffect(() => {
    if (shiftMode === 'edit' && selectedShift) setShiftForm(shiftToForm(selectedShift));
  }, [shiftMode, shiftId]); // eslint-disable-line react-hooks/exhaustive-deps

  function backToShifts() {
    setShiftId(null);
    setShiftMode('idle');
    setShiftForm(blankShift());
    clear();
  }
  function openShiftCreate() {
    setShiftId(null);
    setShiftForm(blankShift());
    setShiftMode('create');
    clear();
  }
  function openShiftView(s: ShiftDefinitionDto) {
    setShiftId(s.id);
    setShiftMode('view');
    clear();
  }
  function openShiftEdit() {
    if (!selectedShift) return;
    setShiftForm(shiftToForm(selectedShift));
    setShiftMode('edit');
  }

  const invalidateRoster = () => queryClient.invalidateQueries({ queryKey: ['roster'] });
  const invalidateShifts = () => queryClient.invalidateQueries({ queryKey: ['shifts'] });

  const saveShiftMutation = useMutation({
    mutationFn: async () => {
      if (!shiftForm.name.trim()) throw new Error('Shift name is required.');
      if (shiftForm.segments.length === 0) throw new Error('Add at least one working segment.');
      for (const seg of shiftForm.segments) {
        if (!seg.startTime || !seg.endTime) throw new Error('Every segment needs a start and end time.');
        if (seg.endTime <= seg.startTime) throw new Error('A segment must end after it starts.');
      }
      const payload = {
        name: shiftForm.name.trim(),
        segments: shiftForm.segments.map((seg, i) => ({
          sequence: i + 1,
          startTime: `${seg.startTime}:00`,
          endTime: `${seg.endTime}:00`,
        })),
        isActive: shiftForm.isActive,
      };
      return shiftId ? updateShift(shiftId, payload) : createShift(payload);
    },
    onSuccess: (saved) => {
      invalidateShifts();
      succeed(shiftId ? 'Shift updated.' : 'Shift added.');
      setShiftId(saved.id);
      setShiftMode('view');
    },
    onError: fail,
  });

  const deleteShiftMutation = useMutation({
    mutationFn: () => deleteShift(shiftId!),
    onSuccess: () => {
      invalidateShifts();
      succeed('Shift deleted.');
      backToShifts();
    },
    onError: fail,
  });

  const assignMutation = useMutation({
    mutationFn: () => {
      if (!bulkEmployeeId || !bulkShiftId) throw new Error('Pick an employee and a shift.');
      if (!bulkFrom || !bulkTo || bulkTo < bulkFrom) throw new Error('Check the date range.');
      return bulkAssignRoster({ employeeId: bulkEmployeeId, shiftId: bulkShiftId, fromDate: bulkFrom, toDate: bulkTo });
    },
    onSuccess: (n) => {
      invalidateRoster();
      succeed(`Roster applied for ${n} day${n === 1 ? '' : 's'}.`);
      setBulkShiftId('');
    },
    onError: fail,
  });

  const deleteRosterMutation = useMutation({
    mutationFn: ({ employeeId, date }: { employeeId: string; date: string }) => deleteRoster(employeeId, date),
    onSuccess: () => {
      invalidateRoster();
      succeed('Roster entry removed.');
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="card">
        <div className="card-head">
          <div className="card-title">Shift Definitions</div>
          <div className="form-head-actions">
            <span className="chip">{(shiftsQuery.data ?? []).length} shifts</span>
            <button className="btn btn-primary" onClick={openShiftCreate}>
              + Add Shift
            </button>
          </div>
        </div>
        <div className="list-card compact" style={{ padding: 0, border: 'none', background: 'none' }}>
          <table>
            <thead>
              <tr>
                <th>Name</th>
                <th>Hours</th>
                <th style={{ textAlign: 'center' }}>Active</th>
              </tr>
            </thead>
            <tbody>
              {(shiftsQuery.data ?? []).map((s) => (
                <tr key={s.id} className={`row-clickable${s.id === shiftId ? ' row-selected' : ''}`} onClick={() => openShiftView(s)}>
                  <td style={{ color: 'var(--text)' }}>{s.name}</td>
                  <td className="tabular">
                    <div>{timeLabel(s.startTime)}–{timeLabel(s.endTime)}</div>
                    <div className="muted" style={{ fontSize: 11 }}>
                      {hoursLabel(s.standardHours)}{s.segments.length > 1 ? ` · ${s.segments.length} blocks` : ''}
                    </div>
                  </td>
                  <td style={{ textAlign: 'center' }}>
                    <span className={`badge ${s.isActive ? 'badge-success' : 'badge-neutral'}`}>{s.isActive ? 'Active' : 'Inactive'}</span>
                  </td>
                </tr>
              ))}
              {(shiftsQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No shifts yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>

      {shiftMode !== 'idle' && (
        <div className="card" style={{ marginTop: 14 }}>
          <div className="form-head">
            <div className="card-title">{shiftMode === 'create' ? 'New Shift' : shiftMode === 'edit' ? 'Edit Shift' : 'Shift Details'}</div>
            <button className="close-x" onClick={backToShifts}>✕</button>
          </div>

          {shiftMode === 'view' && selectedShift && (
            <>
              <div className="frow">
                <div className="field">
                  <label>Shift Name</label>
                  <div className="view-value">{selectedShift.name}</div>
                </div>
                <div className="field">
                  <label>Status</label>
                  <div className="view-value">
                    <span className={`badge ${selectedShift.isActive ? 'badge-success' : 'badge-neutral'}`}>{selectedShift.isActive ? 'Active' : 'Inactive'}</span>
                  </div>
                </div>
              </div>
              <div className="frow">
                <div className="field">
                  <label>Working Hours</label>
                  <div className="view-value">
                    {timeLabel(selectedShift.startTime)}–{timeLabel(selectedShift.endTime)} · {hoursLabel(selectedShift.standardHours)}
                  </div>
                </div>
                <div className="field">
                  <label>Structure</label>
                  <div className="view-value">{selectedShift.segments.length === 1 ? 'Single block' : `${selectedShift.segments.length} blocks (split shift)`}</div>
                </div>
              </div>
              <div className="field" style={{ marginBottom: 0 }}>
                <label>Blocks</label>
                <div className="chips-row">
                  {selectedShift.segments.map((seg, i) => (
                    <span className="chip" key={i}>{timeLabel(seg.startTime)}–{timeLabel(seg.endTime)}</span>
                  ))}
                </div>
              </div>
              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={openShiftEdit}>
                  Edit Shift
                </button>
              </div>
            </>
          )}

          {shiftMode !== 'view' && (
            <>
              <div className="field">
                <label>Shift Name</label>
                <input className="input" value={shiftForm.name} onChange={(e) => setShiftForm((f) => ({ ...f, name: e.target.value }))} placeholder="e.g. Morning 9–5" />
              </div>
              <div className="field">
                <label>Working Segments</label>
                <div className="stack" style={{ gap: 8 }}>
                  {shiftForm.segments.map((seg, i) => (
                    <div className="field-row" key={i}>
                      <span className="muted" style={{ minWidth: 16, fontSize: 12 }}>{i + 1}</span>
                      <input
                        className="input"
                        type="time"
                        value={seg.startTime}
                        onChange={(e) => setShiftForm((f) => ({ ...f, segments: f.segments.map((s, j) => (j === i ? { ...s, startTime: e.target.value } : s)) }))}
                      />
                      <span className="muted">to</span>
                      <input
                        className="input"
                        type="time"
                        value={seg.endTime}
                        onChange={(e) => setShiftForm((f) => ({ ...f, segments: f.segments.map((s, j) => (j === i ? { ...s, endTime: e.target.value } : s)) }))}
                      />
                      <button
                        className="close-x"
                        disabled={shiftForm.segments.length === 1}
                        onClick={() => setShiftForm((f) => ({ ...f, segments: f.segments.filter((_, j) => j !== i) }))}
                        title="Remove block"
                      >
                        ✕
                      </button>
                    </div>
                  ))}
                  <div>
                    <button
                      className="btn btn-ghost"
                      style={{ padding: '4px 10px', fontSize: 11 }}
                      onClick={() => setShiftForm((f) => ({ ...f, segments: [...f.segments, { startTime: '', endTime: '' }] }))}
                    >
                      + Add block (split shift)
                    </button>
                  </div>
                  <div className="muted" style={{ fontSize: 11.5 }}>
                    Split shifts are a sequence of working blocks (e.g. 07:00–12:00 then 16:00–22:00 = 11h). Blocks replace each other on save.
                  </div>
                </div>
              </div>
              <div className="field">
                <label>Active</label>
                <Switch on={shiftForm.isActive} onToggle={() => setShiftForm((f) => ({ ...f, isActive: !f.isActive }))} />
              </div>
              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveShiftMutation.isPending} onClick={() => saveShiftMutation.mutate()}>
                  {saveShiftMutation.isPending ? <span className="spinner" /> : shiftMode === 'edit' ? 'Save Shift' : 'Add Shift'}
                </button>
                {shiftMode === 'edit' && (
                  <button
                    className="btn btn-danger"
                    onClick={() => {
                      if (window.confirm('Delete this shift?')) deleteShiftMutation.mutate();
                    }}
                  >
                    Delete
                  </button>
                )}
              </div>
            </>
          )}
        </div>
      )}

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head" style={{ gap: 16, flexWrap: 'wrap' }}>
          <div className="card-title">Weekly Roster</div>
          <div className="field-row" style={{ flexWrap: 'wrap' }}>
            <select className="input mini-input" style={{ minWidth: 160 }} value={rEmployeeId} onChange={(e) => setREmployeeId(e.target.value)}>
              <option value="">All employees</option>
              {(employeesQuery.data ?? []).map((e) => (
                <option key={e.id} value={e.id}>
                  {e.fullName}
                </option>
              ))}
            </select>
            {calendar === 'BS' ? (
              <BsDatePicker value={rFrom} onChange={setRFrom} className="mini-input" style={{ width: 148 }} />
            ) : (
              <input className="input mini-input" type="date" value={rFrom} onChange={(e) => setRFrom(e.target.value)} />
            )}
            {calendar === 'BS' ? (
              <BsDatePicker value={rTo} onChange={setRTo} className="mini-input" style={{ width: 148 }} />
            ) : (
              <input className="input mini-input" type="date" value={rTo} onChange={(e) => setRTo(e.target.value)} />
            )}
          </div>
        </div>
        <div style={{ borderTop: '1px solid var(--border-soft)', padding: '12px 0 4px' }}>
          <div className="mini-label" style={{ marginBottom: 8 }}>Assign a shift — sets the shift this employee works on each day in the range.</div>
          <div className="field-row" style={{ flexWrap: 'wrap' }}>
            <select className="input mini-input" style={{ minWidth: 160 }} value={bulkEmployeeId} onChange={(e) => setBulkEmployeeId(e.target.value)}>
              <option value="">Employee…</option>
              {(employeesQuery.data ?? []).map((e) => (
                <option key={e.id} value={e.id}>
                  {e.fullName}
                </option>
              ))}
            </select>
            <select className="input mini-input" style={{ minWidth: 140 }} value={bulkShiftId} onChange={(e) => setBulkShiftId(e.target.value)}>
              <option value="">Shift…</option>
              {(shiftsQuery.data ?? []).map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name} ({timeLabel(s.startTime)}–{timeLabel(s.endTime)})
                </option>
              ))}
            </select>
            {calendar === 'BS' ? (
              <BsDatePicker value={bulkFrom} onChange={setBulkFrom} className="mini-input" style={{ width: 148 }} />
            ) : (
              <input className="input mini-input" type="date" value={bulkFrom} onChange={(e) => setBulkFrom(e.target.value)} />
            )}
            <span className="muted">to</span>
            {calendar === 'BS' ? (
              <BsDatePicker value={bulkTo} onChange={setBulkTo} className="mini-input" style={{ width: 148 }} />
            ) : (
              <input className="input mini-input" type="date" value={bulkTo} onChange={(e) => setBulkTo(e.target.value)} />
            )}
            <button className="btn btn-primary" disabled={assignMutation.isPending} onClick={() => assignMutation.mutate()}>
              Apply Roster
            </button>
          </div>
          <div className="muted" style={{ fontSize: 11.5, marginTop: 6 }}>
            One shift per employee per day — applying again replaces that day's shift.
          </div>
        </div>

        <div className="list-card compact" style={{ padding: '10px 0 0', border: 'none', background: 'none' }}>
          <table>
            <thead>
              <tr>
                <th>Date</th>
                <th>Employee</th>
                <th>Shift</th>
                <th>Hours</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {(rosterQuery.data ?? [])
                .slice()
                .sort((a, b) => b.rosterDate.localeCompare(a.rosterDate))
                .map((r) => (
                  <tr key={r.id}>
                    <td>{calendar === 'BS' ? formatBsDate(r.rosterDate) : formatDate(r.rosterDate)}</td>
                    <td style={{ color: 'var(--text)' }}>{r.employeeName}</td>
                    <td>{r.shiftName}</td>
                    <td className="tabular">
                      {timeLabel(r.startTime)}–{timeLabel(r.endTime)}
                    </td>
                    <td>
                      <button
                        className="btn btn-ghost"
                        style={{ padding: '4px 10px', fontSize: 11 }}
                        onClick={() => {
                          if (window.confirm('Remove this roster entry?')) deleteRosterMutation.mutate({ employeeId: r.employeeId, date: r.rosterDate });
                        }}
                      >
                        Remove
                      </button>
                    </td>
                  </tr>
                ))}
              {(rosterQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No roster entries in this range.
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