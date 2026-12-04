import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { getAppointmentRegister, getAppointmentSummary } from '../../api/appointments';
import type {
  AppointmentDto,
  AppointmentRegisterRowDto,
  AppointmentStatus,
  AppointmentSummaryDto,
} from '../../api/types';
import { formatRs, todayIso } from '../../lib/format';

// Appointment reports — a standalone report screen (hotel-report pattern):
// pick a report on the left, a period on the right; three reports on one
// endpoint pair (register = detail rows, summary = status/day/staff rollups —
// the revenue report is the money view of the same summary).

const REPORTS = [
  { id: 'register', title: 'Appointment register', hint: 'Every booking in the period' },
  { id: 'status', title: 'Status summary', hint: 'Booked / completed / cancelled / no-show + revenue' },
] as const;

type ReportId = (typeof REPORTS)[number]['id'];

/** Which Status-summary breakdowns to render/export: one, or all together. */
type Breakdown = 'all' | 'status' | 'day' | 'staff';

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

function hhmm(t: string) { return t.slice(0, 5); }

function pct(part: number, total: number) { return total === 0 ? '0.00%' : `${((part / total) * 100).toFixed(2)}%`; }

function staffKey(a: Pick<AppointmentDto, 'staffName'>) {
  const s = (a.staffName ?? '').trim();
  return s.length === 0 ? UNASSIGNED : s;
}

type Cell = string | number | null | undefined;
function toCsv(rows: Cell[][]): string {
  return rows.map((row) => row.map((cell) => {
    const s = cell == null ? '' : String(cell);
    return /[",\r\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  }).join(',')).join('\r\n');
}

function downloadCsv(filename: string, rows: Cell[][]) {
  const blob = new Blob(['\ufeff' + toCsv(rows)], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}

function EmptyRow({ colSpan, loading }: { colSpan: number; loading: boolean }) {
  return (
    <tr><td colSpan={colSpan} className="muted" style={{ textAlign: 'center', padding: 30 }}>
      {loading ? 'Loading…' : 'Nothing to show for this range.'}
    </td></tr>
  );
}

function Kpi({ label, value }: { label: string; value: string }) {
  return <div className="cd"><div className="lb">{label}</div><div className="vl">{value}</div></div>;
}

export function AppointmentsReportsTab() {
  const [reportId, setReportId] = useState<ReportId>('register');
  const [from, setFrom] = useState(() => { const d = new Date(); return toIso(new Date(d.getFullYear(), d.getMonth(), 1)); });
  const [to, setTo] = useState(() => todayIso());
  const [rStatus, setRStatus] = useState('');
  const [rStaff, setRStaff] = useState('');
  const [breakdown, setBreakdown] = useState<Breakdown>('all');

  const registerQuery = useQuery({
    queryKey: ['apt-register', from, to],
    queryFn: () => getAppointmentRegister(from, to),
    enabled: reportId === 'register',
  });

  const summaryQuery = useQuery({
    queryKey: ['apt-summary', from, to],
    queryFn: () => getAppointmentSummary(from, to),
    enabled: reportId !== 'register',
  });

  // Register filtering stays client-side so the barber dropdown keeps its full
  // option list for the period (a shop's period rows are small).
  const regRows = useMemo(() => {
    const rows = registerQuery.data?.rows ?? [];
    return rows.filter((r) =>
      (!rStatus || r.status === rStatus) &&
      (!rStaff || staffKey(r).toLowerCase() === rStaff.toLowerCase()));
  }, [registerQuery.data, rStatus, rStaff]);

  const regStaffOptions = useMemo(
    () => [...new Set((registerQuery.data?.rows ?? []).map(staffKey))].sort((a, b) => a.localeCompare(b)),
    [registerQuery.data],
  );

  const loading = registerQuery.isFetching || summaryQuery.isFetching;
  const error = registerQuery.isError || summaryQuery.isError;

  function exportCurrent() {
    if (reportId === 'register') {
      const rows: Cell[][] = [['Date', 'From', 'To', 'Client', 'Phone', 'Service', 'Barber', 'Charge', 'Status']];
      regRows.forEach((r) => rows.push([
        r.appointmentDate, hhmm(r.startTime), hhmm(r.endTime), r.clientName, r.phone, r.serviceName,
        r.staffName ?? UNASSIGNED, r.chargeAmount, r.status,
      ]));
      rows.push([]);
      rows.push(['Total', regRows.length, '', '', '', '', 'Revenue',
        regRows.filter((r) => r.status === 'Completed').reduce((s, r) => s + (r.chargeAmount ?? 0), 0)]);
      downloadCsv(`appointment-register-${from}-to-${to}.csv`, rows);
      return;
    }
    const data = summaryQuery.data;
    if (!data) return;
    if (reportId === 'status') {
      // Export mirrors the screen: only the chosen breakdown(s).
      const rows: Cell[][] = [['Appointments', data.total], ['Revenue', data.revenue], []];
      if (breakdown === 'all' || breakdown === 'status') {
        rows.push(['Status', 'Count', 'Share', 'Revenue']);
        data.byStatus.forEach((s) => rows.push([s.status, s.count, pct(s.count, data.total), s.revenue]));
        rows.push([]);
      }
      if (breakdown === 'all' || breakdown === 'day') {
        rows.push(['Date', 'Total', 'Booked', 'Completed', 'Cancelled', 'No-show', 'Revenue']);
        data.byDay.forEach((d) => rows.push([d.date, d.total, d.booked, d.completed, d.cancelled, d.noShow, d.revenue]));
        rows.push([]);
      }
      if (breakdown === 'all' || breakdown === 'staff') {
        rows.push(['Barber', 'Total', 'Booked', 'Completed', 'Cancelled', 'No-show', 'Revenue']);
        data.byStaff.forEach((s) => rows.push([s.staffName, s.total, s.booked, s.completed, s.cancelled, s.noShow, s.revenue]));
      }
      downloadCsv(`appointment-status-summary-${from}-to-${to}.csv`, rows);
    }
  }

  return (
    <>
      <div className="cols apt-report">
        <div className="sd apt-rside" style={{ maxWidth: 250 }}>
          <div className="cd">
            <h2>Appointment reports</h2>
            {REPORTS.map((r) => (
              <button
                key={r.id}
                className={`apt-rbtn${reportId === r.id ? ' on' : ''}`}
                onClick={() => setReportId(r.id)}
              >
                <b>{r.title}</b>
                <small>{r.hint}</small>
              </button>
            ))}
          </div>
        </div>

        <div className="mainc">
          <div className="tp apt-tools">
            <h1>{REPORTS.find((r) => r.id === reportId)?.title}</h1>
            <div className="tbs">
              <button className="bt bo" onClick={exportCurrent} disabled={loading}>Export CSV</button>
              <button className="bt bo" onClick={() => window.print()}>Print</button>
              <button
                className="bt"
                disabled={loading}
                onClick={() => {
                  if (reportId === 'register') void registerQuery.refetch();
                  else void summaryQuery.refetch();
                }}
              >
                {loading ? 'Running…' : 'Run report'}
              </button>
            </div>
          </div>

          <div className="cd apt-range">
            <div className="fm">
              <div className="fd">
                <label htmlFor="apt-r-from">From</label>
                <input id="apt-r-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
              </div>
              <div className="fd">
                <label htmlFor="apt-r-to">To</label>
                <input id="apt-r-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} />
              </div>
              {reportId === 'register' && (
                <div className="fd">
                  <label htmlFor="apt-r-status">Status</label>
                  <select id="apt-r-status" className="input" value={rStatus} onChange={(e) => setRStatus(e.target.value)}>
                    <option value="">All statuses</option>
                    {STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}
                  </select>
                </div>
              )}
              {reportId === 'register' && (
                <div className="fd">
                  <label htmlFor="apt-r-staff">Barber</label>
                  <select id="apt-r-staff" className="input" value={rStaff} onChange={(e) => setRStaff(e.target.value)}>
                    <option value="">All barbers</option>
                    {regStaffOptions.map((s) => <option key={s} value={s}>{s}</option>)}
                  </select>
                </div>
              )}
              {reportId === 'status' && (
                <div className="fd">
                  <label htmlFor="apt-r-breakdown">Breakdown</label>
                  <select
                    id="apt-r-breakdown"
                    className="input"
                    value={breakdown}
                    onChange={(e) => setBreakdown(e.target.value as Breakdown)}
                  >
                    <option value="all">All</option>
                    <option value="status">By status</option>
                    <option value="day">By day</option>
                    <option value="staff">By barber</option>
                  </select>
                </div>
              )}
            </div>
          </div>

          {error && (
            <div className="cd" style={{ borderStyle: 'dashed', color: 'var(--danger)' }}>
              Could not load this report. Try again.
            </div>
          )}

          {reportId === 'register' && registerQuery.data && (
            <RegisterView
              rows={regRows}
              allCount={registerQuery.data.rows.length}
              loading={registerQuery.isFetching}
            />
          )}

          {reportId === 'status' && summaryQuery.data && (
            <StatusView data={summaryQuery.data} loading={summaryQuery.isFetching} breakdown={breakdown} />
          )}
        </div>
      </div>
    </>
  );
}

function RegisterView({ rows, allCount, loading }: { rows: AppointmentRegisterRowDto[]; allCount: number; loading: boolean }) {
  const booked = rows.filter((r) => r.status === 'Booked').length;
  const completed = rows.filter((r) => r.status === 'Completed').length;
  const cancelled = rows.filter((r) => r.status === 'Cancelled').length;
  const noShow = rows.filter((r) => r.status === 'NoShow').length;
  const revenue = rows.filter((r) => r.status === 'Completed').reduce((s, r) => s + (r.chargeAmount ?? 0), 0);

  return (
    <>
      <div className="kp">
        <Kpi label="Appointments" value={String(rows.length)} />
        <Kpi label="Booked" value={String(booked)} />
        <Kpi label="Completed" value={String(completed)} />
        <Kpi label="Cancelled" value={String(cancelled)} />
        <Kpi label="No-show" value={String(noShow)} />
        <Kpi label="Revenue" value={formatRs(revenue)} />
      </div>
      <div className="cd">
        <table>
          <thead>
            <tr>
              <th style={{ width: 96 }}>Date</th>
              <th style={{ width: 110 }}>Time</th>
              <th>Client</th>
              <th>Service</th>
              <th style={{ width: 120 }}>Barber</th>
              <th style={{ width: 100 }}>Charge</th>
              <th style={{ width: 100 }}>Status</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.id}>
                <td className="mono">{r.appointmentDate}</td>
                <td className="mono">{hhmm(r.startTime)} – {hhmm(r.endTime)}</td>
                <td>
                  {r.clientName}
                  {r.phone ? <small className="apt-sub">{r.phone}</small> : null}
                </td>
                <td>{r.serviceName}</td>
                <td>{r.staffName ?? <span className="muted">{UNASSIGNED}</span>}</td>
                <td className="tabular">{r.chargeAmount == null ? '—' : formatRs(r.chargeAmount)}</td>
                <td><span className={STATUS_BADGE[r.status]}>{r.status}</span></td>
              </tr>
            ))}
            {rows.length === 0 && <EmptyRow colSpan={7} loading={loading} />}
          </tbody>
        </table>
        {rows.length > 0 && rows.length !== allCount && (
          <div className="muted" style={{ padding: '8px 2px' }}>Filtered {rows.length} of {allCount} bookings.</div>
        )}
      </div>
    </>
  );
}

function StatusView({ data, loading, breakdown }: { data: AppointmentSummaryDto; loading: boolean; breakdown: Breakdown }) {
  const completed = data.byStatus.find((s) => s.status === 'Completed')?.count ?? 0;
  const lost = (data.byStatus.find((s) => s.status === 'Cancelled')?.count ?? 0)
    + (data.byStatus.find((s) => s.status === 'NoShow')?.count ?? 0);
  return (
    <>
      <div className="kp">
        <Kpi label="Appointments" value={String(data.total)} />
        <Kpi label="Completed" value={String(completed)} />
        <Kpi label="Cancelled + no-show" value={String(lost)} />
        <Kpi label="Revenue" value={formatRs(data.revenue)} />
      </div>

      {(breakdown === 'all' || breakdown === 'status') && (
      <div className="cd">
        <h2>By status</h2>
        <table>
          <thead>
            <tr>
              <th>Status</th>
              <th style={{ width: 100 }}>Count</th>
              <th style={{ width: 110 }}>Share</th>
              <th style={{ width: 130 }}>Revenue</th>
            </tr>
          </thead>
          <tbody>
            {data.byStatus.map((s) => (
              <tr key={s.status}>
                <td><span className={STATUS_BADGE[s.status]}>{s.status}</span></td>
                <td className="mono">{s.count}</td>
                <td className="mono">{pct(s.count, data.total)}</td>
                <td className="tabular">{formatRs(s.revenue)}</td>
              </tr>
            ))}
            {data.byStatus.length === 0 && <EmptyRow colSpan={4} loading={loading} />}
          </tbody>
        </table>
      </div>
      )}

      {(breakdown === 'all' || breakdown === 'day') && (
      <div className="cd">
        <h2>By day</h2>
        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Date</th>
                <th style={{ width: 80 }}>Total</th>
                <th style={{ width: 90 }}>Booked</th>
                <th style={{ width: 100 }}>Completed</th>
                <th style={{ width: 100 }}>Cancelled</th>
                <th style={{ width: 90 }}>No-show</th>
                <th style={{ width: 130 }}>Revenue</th>
              </tr>
            </thead>
            <tbody>
              {data.byDay.map((d) => (
                <tr key={d.date}>
                  <td className="mono">{d.date}</td>
                  <td className="mono">{d.total}</td>
                  <td className="mono">{d.booked}</td>
                  <td className="mono">{d.completed}</td>
                  <td className="mono">{d.cancelled}</td>
                  <td className="mono">{d.noShow}</td>
                  <td className="tabular">{d.revenue > 0 ? formatRs(d.revenue) : '—'}</td>
                </tr>
              ))}
              {data.byDay.length === 0 && <EmptyRow colSpan={7} loading={loading} />}
            </tbody>
          </table>
        </div>
      </div>
      )}

      {(breakdown === 'all' || breakdown === 'staff') && (
      <div className="cd">
        <h2>By barber</h2>
        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Barber</th>
                <th style={{ width: 80 }}>Total</th>
                <th style={{ width: 90 }}>Booked</th>
                <th style={{ width: 100 }}>Completed</th>
                <th style={{ width: 100 }}>Cancelled</th>
                <th style={{ width: 90 }}>No-show</th>
                <th style={{ width: 130 }}>Revenue</th>
              </tr>
            </thead>
            <tbody>
              {data.byStaff.map((s) => (
                <tr key={s.staffName}>
                  <td>{s.staffName}</td>
                  <td className="mono">{s.total}</td>
                  <td className="mono">{s.booked}</td>
                  <td className="mono">{s.completed}</td>
                  <td className="mono">{s.cancelled}</td>
                  <td className="mono">{s.noShow}</td>
                  <td className="tabular">{s.revenue > 0 ? formatRs(s.revenue) : '—'}</td>
                </tr>
              ))}
              {data.byStaff.length === 0 && <EmptyRow colSpan={7} loading={loading} />}
            </tbody>
          </table>
        </div>
      </div>
      )}
    </>
  );
}

export default AppointmentsReportsTab;
