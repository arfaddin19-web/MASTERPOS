import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, Modal, useBanner } from '../../components/Shared';
import { useAuth } from '../../auth/AuthContext';
import {
  createAppointment,
  deleteAppointment,
  getAppointmentOptions,
  listAppointments,
  updateAppointment,
  updateAppointmentStatus,
} from '../../api/appointments';
import type { AppointmentDto, AppointmentRequest, AppointmentStatus } from '../../api/types';
import { formatRs, todayIso } from '../../lib/format';

// Booking screen — the barber shop's daily schedule. One react-query fetch for
// the visible week powers the day chips, the filters and the table (a week of
// a shop's bookings is tiny, so filtering happens client-side); status changes
// and edits go through their own endpoints.

const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const STATUSES: AppointmentStatus[] = ['Booked', 'Completed', 'Cancelled', 'NoShow'];
const UNASSIGNED = 'Unassigned';

const STATUS_BADGE: Record<AppointmentStatus, string> = {
  Booked: 'badge badge-gold',
  Completed: 'badge badge-success',
  Cancelled: 'badge badge-neutral',
  NoShow: 'badge badge-danger',
};

function pad(n: number) { return String(n).padStart(2, '0'); }

function toIso(d: Date) { return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; }

function parseIso(s: string) {
  const [y, m, d] = s.split('-').map(Number);
  return new Date(y, (m || 1) - 1, d || 1);
}

function addDays(iso: string, days: number) {
  const d = parseIso(iso);
  d.setDate(d.getDate() + days);
  return toIso(d);
}

function weekStartOf(iso: string) {
  return addDays(iso, -parseIso(iso).getDay());
}

function firstOfMonth(iso: string) {
  const d = parseIso(iso);
  return toIso(new Date(d.getFullYear(), d.getMonth(), 1));
}

function lastOfMonth(iso: string) {
  const d = parseIso(iso);
  return toIso(new Date(d.getFullYear(), d.getMonth() + 1, 0));
}

/** Every day of the selected month laid out from Sunday, nulls for the
 *  leading blanks — the month-grid cells. */
function monthCells(iso: string): (string | null)[] {
  const d = parseIso(iso);
  const first = new Date(d.getFullYear(), d.getMonth(), 1);
  const days = new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate();
  const cells: (string | null)[] = Array.from({ length: first.getDay() }, () => null);
  for (let day = 1; day <= days; day++) cells.push(toIso(new Date(d.getFullYear(), d.getMonth(), day)));
  return cells;
}

/** "HH:mm:ss" (TimeOnly on the wire) -> "HH:mm" for <input type="time">. */
function hhmm(t: string) { return t.slice(0, 5); }

function withSec(t: string) { return t.length === 5 ? `${t}:00` : t; }

function staffKey(a: AppointmentDto) {
  const s = (a.staffName ?? '').trim();
  return s.length === 0 ? UNASSIGNED : s;
}

/** Sensible start/end defaults: next half-hour when booking today, 10:00 otherwise. */
function defaultTimes(dateIso: string) {
  const now = new Date();
  if (dateIso !== toIso(now) || now.getHours() * 60 + now.getMinutes() > 1409) {
    return { start: '10:00', end: '10:30' };
  }
  const start = Math.min(Math.ceil((now.getHours() * 60 + now.getMinutes()) / 30) * 30, 1409);
  const end = Math.min(start + 30, 1439);
  return {
    start: `${pad(Math.floor(start / 60))}:${pad(start % 60)}`,
    end: `${pad(Math.floor(end / 60))}:${pad(end % 60)}`,
  };
}

interface FormState {
  date: string;
  start: string;
  end: string;
  clientName: string;
  phone: string;
  serviceName: string;
  staffName: string;
  charge: string;
  notes: string;
}

function emptyForm(dateIso: string): FormState {
  const t = defaultTimes(dateIso);
  return {
    date: dateIso,
    start: t.start,
    end: t.end,
    clientName: '',
    phone: '',
    serviceName: '',
    staffName: '',
    charge: '',
    notes: '',
  };
}

function formFrom(a: AppointmentDto): FormState {
  return {
    date: a.appointmentDate,
    start: hhmm(a.startTime),
    end: hhmm(a.endTime),
    clientName: a.clientName,
    phone: a.phone ?? '',
    serviceName: a.serviceName,
    staffName: a.staffName ?? '',
    charge: a.chargeAmount == null ? '' : String(a.chargeAmount),
    notes: a.notes ?? '',
  };
}

function toPayload(form: FormState): AppointmentRequest {
  if (!form.clientName.trim()) throw new Error('Client name is required.');
  if (!form.serviceName.trim()) throw new Error('Service is required.');
  if (form.end <= form.start) throw new Error('End time must be after start time.');
  let charge: number | null = null;
  if (form.charge.trim() !== '') {
    charge = Number(form.charge);
    if (!Number.isFinite(charge)) throw new Error('Charge must be a number.');
    if (charge < 0) throw new Error("Charge can't be negative.");
  }
  return {
    appointmentDate: form.date,
    startTime: withSec(form.start),
    endTime: withSec(form.end),
    clientName: form.clientName.trim(),
    phone: form.phone.trim() || null,
    serviceName: form.serviceName.trim(),
    staffName: form.staffName.trim() || null,
    chargeAmount: charge,
    notes: form.notes.trim() || null,
  };
}

function MiniBtn({ label, title, onClick }: { label: string; title: string; onClick: () => void }) {
  return (
    <button className="btn btn-ghost apt-mini" title={title} onClick={onClick}>
      {label}
    </button>
  );
}

export function BookingsTab() {
  const { hasPermission } = useAuth();
  const canCreate = hasPermission('Appointment', 'canCreate');
  const canEdit = hasPermission('Appointment', 'canEdit');
  const canDelete = hasPermission('Appointment', 'canDelete');

  const queryClient = useQueryClient();
  const page = useBanner();
  const formBanner = useBanner();

  const today = todayIso();
  const [selected, setSelected] = useState(today);
  const [view, setView] = useState<'day' | 'week' | 'month'>('day');
  const [statusFilter, setStatusFilter] = useState('');
  const [staffFilter, setStaffFilter] = useState('');
  const [search, setSearch] = useState('');
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<AppointmentDto | null>(null);
  const [form, setForm] = useState<FormState>(() => emptyForm(today));

  const weekStart = weekStartOf(selected);
  const weekEnd = addDays(weekStart, 6);
  const monthStart = firstOfMonth(selected);
  const monthEnd = lastOfMonth(selected);

  // One fetch per visible month powers the day/week/month views, the chips
  // and every filter (a month of a shop's bookings is tiny).
  const listQuery = useQuery({
    queryKey: ['appointments', monthStart, monthEnd],
    queryFn: () => listAppointments({ fromDate: monthStart, toDate: monthEnd }),
  });

  // Previously used services/barbers (all time, most-used first) for the
  // pick-or-type dropdowns — no retyping the same names.
  const optionsQuery = useQuery({
    queryKey: ['appointment-options'],
    queryFn: getAppointmentOptions,
    staleTime: 60_000,
  });

  const invalidate = () => { queryClient.invalidateQueries({ queryKey: ['appointments'] }); };

  const saveMutation = useMutation({
    mutationFn: async () => {
      const payload = toPayload(form);
      return editing ? await updateAppointment(editing.id, payload) : await createAppointment(payload);
    },
    onSuccess: (saved) => {
      invalidate();
      // A freshly typed service/barber becomes a dropdown option next time.
      queryClient.invalidateQueries({ queryKey: ['appointment-options'] });
      setModalOpen(false);
      setSelected(saved.appointmentDate);
      page.succeed(editing ? 'Appointment updated.' : `Appointment booked for ${saved.clientName}.`);
    },
    onError: formBanner.fail,
  });

  const statusMutation = useMutation({
    mutationFn: ({ id, status }: { id: string; status: AppointmentStatus }) => updateAppointmentStatus(id, status),
    onSuccess: () => { invalidate(); page.succeed('Appointment updated.'); },
    onError: page.fail,
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => deleteAppointment(id),
    onSuccess: () => { invalidate(); page.succeed('Appointment deleted.'); },
    onError: page.fail,
  });

  // Raw week rows (unfiltered) — the source for staff dropdown options.
  const allRows = listQuery.data ?? [];

  // Filtered rows power the chips, the table and the totals.
  const rows = useMemo(() => {
    const q = search.trim().toLowerCase();
    return allRows.filter((a) => {
      if (statusFilter && a.status !== statusFilter) return false;
      if (staffFilter && staffKey(a).toLowerCase() !== staffFilter.toLowerCase()) return false;
      if (q && !(`${a.clientName} ${a.phone ?? ''} ${a.serviceName}`.toLowerCase().includes(q))) return false;
      return true;
    });
  }, [allRows, statusFilter, staffFilter, search]);

  // Barbers offered in the filter + form: every name ever used (from the
  // options endpoint) plus any blank-staff bucket present this month.
  const staffOptions = useMemo(() => {
    const set = new Set(optionsQuery.data?.staff ?? []);
    for (const a of allRows) set.add(staffKey(a));
    return [...set].sort((a, b) => a.localeCompare(b));
  }, [optionsQuery.data, allRows]);

  const serviceOptions = optionsQuery.data?.services ?? [];

  const weekDates = useMemo(() => Array.from({ length: 7 }, (_, i) => addDays(weekStart, i)), [weekStart]);
  const countsByDate = useMemo(() => {
    const map = new Map<string, number>();
    for (const a of rows) map.set(a.appointmentDate, (map.get(a.appointmentDate) ?? 0) + 1);
    return map;
  }, [rows]);
  const dayRows = view === 'day'
    ? rows.filter((a) => a.appointmentDate === selected)
    : view === 'week'
      ? rows.filter((a) => a.appointmentDate >= weekStart && a.appointmentDate <= weekEnd)
      : rows;

  const totals = {
    count: dayRows.length,
    completed: dayRows.filter((a) => a.status === 'Completed').length,
    revenue: dayRows.filter((a) => a.status === 'Completed').reduce((s, a) => s + (a.chargeAmount ?? 0), 0),
  };

  function openNew() {
    setEditing(null);
    setForm(emptyForm(selected));
    formBanner.clear();
    setModalOpen(true);
  }

  function openEdit(a: AppointmentDto) {
    setEditing(a);
    setForm(formFrom(a));
    formBanner.clear();
    setModalOpen(true);
  }

  return (
    <>
      <Banner banner={page.banner} onClear={page.clear} />

      <div className="toolbar apt-toolbar">
        <div className="apt-datenav">
          <button className="btn btn-ghost" title="Previous day" onClick={() => setSelected(addDays(selected, -1))}>◀</button>
          <input
            className="input apt-date"
            type="date"
            value={selected}
            onChange={(e) => e.target.value && setSelected(e.target.value)}
          />
          <button className="btn btn-ghost" title="Next day" onClick={() => setSelected(addDays(selected, 1))}>▶</button>
          <button className="btn btn-ghost" onClick={() => setSelected(today)}>Today</button>
        </div>

        <div className="tabstrip apt-viewseg">
          <button className={`tabstrip-btn${view === 'day' ? ' on' : ''}`} onClick={() => setView('day')}>Day</button>
          <button className={`tabstrip-btn${view === 'week' ? ' on' : ''}`} onClick={() => setView('week')}>Week</button>
          <button className={`tabstrip-btn${view === 'month' ? ' on' : ''}`} onClick={() => setView('month')}>Month</button>
        </div>

        <select className="input apt-filter" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)}>
          <option value="">All statuses</option>
          {STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}
        </select>

        <select className="input apt-filter" value={staffFilter} onChange={(e) => setStaffFilter(e.target.value)}>
          <option value="">All barbers</option>
          {staffOptions.map((s) => <option key={s} value={s}>{s}</option>)}
        </select>

        <input
          className="input apt-search"
          placeholder="Search client / phone / service"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />

        <div className="chip">{totals.count} shown</div>
        {canCreate && (
          <button className="btn btn-primary" onClick={openNew}>+ New Appointment</button>
        )}
      </div>

      {view === 'month' ? (
        <div className="apt-monthwrap">
          <div className="apt-month-head">
            {WEEKDAYS.map((w) => <span key={w}>{w}</span>)}
          </div>
          <div className="apt-month">
            {monthCells(selected).map((d, i) => (d ? (
              <button
                key={d}
                className={`apt-mcell${d === selected ? ' on' : ''}${d === today ? ' today' : ''}`}
                onClick={() => { setSelected(d); setView('day'); }}
                title={`${d} — ${countsByDate.get(d) ?? 0} booking(s)`}
              >
                <span className="n">{parseIso(d).getDate()}</span>
                <span className="c">{countsByDate.get(d) || '·'}</span>
              </button>
            ) : (
              <span key={`blank-${i}`} className="apt-mcell blank" />
            )))}
          </div>
        </div>
      ) : (
        <div className="apt-week">
          {weekDates.map((d) => {
            const dt = parseIso(d);
            const count = countsByDate.get(d) ?? 0;
            return (
              <button
                key={d}
                className={`apt-day${d === selected ? ' on' : ''}${d === today ? ' today' : ''}`}
                onClick={() => { setSelected(d); setView('day'); }}
              >
                <div className="d">{WEEKDAYS[dt.getDay()]}</div>
                <div className="n">{dt.getDate()}</div>
                <div className="c">{count === 0 ? '—' : `${count} bk`}</div>
              </button>
            );
          })}
        </div>
      )}

      <div className="list-card apt-list">
        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                {view === 'week' && <th style={{ width: 96 }}>Date</th>}
                <th style={{ width: 120 }}>Time</th>
                <th>Client</th>
                <th>Service</th>
                <th style={{ width: 120 }}>Barber</th>
                <th style={{ width: 100 }}>Charge</th>
                <th style={{ width: 100 }}>Status</th>
                <th className="apt-actions" style={{ width: 250 }}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {dayRows.map((a) => (
                <tr key={a.id}>
                  {view === 'week' && <td className="mono">{a.appointmentDate}</td>}
                  <td className="mono">{hhmm(a.startTime)} – {hhmm(a.endTime)}</td>
                  <td>
                    {a.clientName}
                    {a.phone ? <small className="apt-sub">{a.phone}</small> : null}
                    {a.notes ? <small className="apt-sub">{a.notes}</small> : null}
                  </td>
                  <td>{a.serviceName}</td>
                  <td>{a.staffName ?? <span className="muted">{UNASSIGNED}</span>}</td>
                  <td className="tabular">{a.chargeAmount == null ? '—' : formatRs(a.chargeAmount)}</td>
                  <td><span className={STATUS_BADGE[a.status]}>{a.status}</span></td>
                  <td className="apt-actions">
                    {a.status === 'Booked' ? (
                      canEdit && (
                        <>
                          <MiniBtn label="Done" title="Mark completed" onClick={() => statusMutation.mutate({ id: a.id, status: 'Completed' })} />
                          <MiniBtn label="Cancel" title="Cancel this booking" onClick={() => statusMutation.mutate({ id: a.id, status: 'Cancelled' })} />
                          <MiniBtn label="No-show" title="Client didn't arrive" onClick={() => statusMutation.mutate({ id: a.id, status: 'NoShow' })} />
                        </>
                      )
                    ) : canEdit ? (
                      <MiniBtn label="Reopen" title="Back to Booked" onClick={() => statusMutation.mutate({ id: a.id, status: 'Booked' })} />
                    ) : null}
                    {canEdit && <MiniBtn label="Edit" title="Edit appointment" onClick={() => openEdit(a)} />}
                    {canDelete && (
                      <MiniBtn
                        label="Del"
                        title="Delete appointment"
                        onClick={() => {
                          if (window.confirm(`Delete ${a.clientName}'s ${a.serviceName} booking on ${a.appointmentDate}?`)) {
                            deleteMutation.mutate(a.id);
                          }
                        }}
                      />
                    )}
                  </td>
                </tr>
              ))}
              {dayRows.length === 0 && (
                <tr>
                  <td colSpan={view === 'day' ? 7 : 8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    {listQuery.isLoading
                      ? 'Loading…'
                      : view === 'day'
                        ? `No appointments on ${selected}.`
                        : view === 'week'
                          ? 'No appointments this week.'
                          : 'No appointments this month.'}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
        <div className="apt-foot">
          <span className="muted">
            {view === 'day'
              ? selected
              : view === 'week'
                ? `${weekStart} to ${weekEnd}`
                : parseIso(selected).toLocaleDateString(undefined, { month: 'long', year: 'numeric' })}
            {' · '}{totals.count} appointments
            {totals.completed > 0 ? ` · ${totals.completed} completed · ${formatRs(totals.revenue)} collected` : ''}
          </span>
          {listQuery.isFetching && <span className="muted">Refreshing…</span>}
        </div>
      </div>

      {modalOpen && (
        <Modal title={editing ? 'Edit appointment' : 'New appointment'} onClose={() => setModalOpen(false)} width={560}>
          <Banner banner={formBanner.banner} onClear={formBanner.clear} />
          <div className="apt-form">
            <div className="frow">
              <div className="field">
                <label htmlFor="apt-date">Date</label>
                <input
                  id="apt-date"
                  className="input"
                  type="date"
                  value={form.date}
                  onChange={(e) => setForm({ ...form, date: e.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor="apt-charge">Charge (Rs, optional)</label>
                <input
                  id="apt-charge"
                  className="input"
                  type="number"
                  min="0"
                  step="0.01"
                  placeholder="e.g. 250"
                  value={form.charge}
                  onChange={(e) => setForm({ ...form, charge: e.target.value })}
                />
              </div>
            </div>
            <div className="frow">
              <div className="field">
                <label htmlFor="apt-start">From</label>
                <input
                  id="apt-start"
                  className="input"
                  type="time"
                  value={form.start}
                  onChange={(e) => setForm({ ...form, start: e.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor="apt-end">To</label>
                <input
                  id="apt-end"
                  className="input"
                  type="time"
                  value={form.end}
                  onChange={(e) => setForm({ ...form, end: e.target.value })}
                />
              </div>
            </div>
            <div className="frow">
              <div className="field">
                <label htmlFor="apt-client">Client name</label>
                <input
                  id="apt-client"
                  className="input"
                  placeholder="Who is booking"
                  value={form.clientName}
                  onChange={(e) => setForm({ ...form, clientName: e.target.value })}
                />
              </div>
              <div className="field">
                <label htmlFor="apt-phone">Phone</label>
                <input
                  id="apt-phone"
                  className="input"
                  placeholder="Optional"
                  value={form.phone}
                  onChange={(e) => setForm({ ...form, phone: e.target.value })}
                />
              </div>
            </div>
            <div className="frow">
              <div className="field">
                <label htmlFor="apt-service">Service</label>
                <input
                  id="apt-service"
                  className="input"
                  placeholder="Pick one or type a new service"
                  value={form.serviceName}
                  onChange={(e) => setForm({ ...form, serviceName: e.target.value })}
                  list="apt-service-list"
                  autoComplete="off"
                />
                <datalist id="apt-service-list">
                  {serviceOptions.map((s) => <option key={s} value={s} />)}
                </datalist>
              </div>
              <div className="field">
                <label htmlFor="apt-staff">Barber</label>
                <input
                  id="apt-staff"
                  className="input"
                  placeholder="Pick one, or leave blank for shop default"
                  value={form.staffName}
                  onChange={(e) => setForm({ ...form, staffName: e.target.value })}
                  list="apt-staff-list"
                  autoComplete="off"
                />
                <datalist id="apt-staff-list">
                  {staffOptions.filter((s) => s !== UNASSIGNED).map((s) => <option key={s} value={s} />)}
                </datalist>
              </div>
            </div>
            <div className="field">
              <label htmlFor="apt-notes">Notes</label>
              <input
                id="apt-notes"
                className="input"
                placeholder="Anything to remember"
                value={form.notes}
                onChange={(e) => setForm({ ...form, notes: e.target.value })}
              />
            </div>
            <div className="form-foot">
              <button className="btn btn-ghost" onClick={() => setModalOpen(false)}>Cancel</button>
              <button
                className="btn btn-primary"
                disabled={saveMutation.isPending}
                onClick={() => saveMutation.mutate()}
              >
                {saveMutation.isPending ? <span className="spinner" /> : editing ? 'Save Changes' : 'Book Appointment'}
              </button>
            </div>
          </div>
        </Modal>
      )}
    </>
  );
}

export default BookingsTab;
