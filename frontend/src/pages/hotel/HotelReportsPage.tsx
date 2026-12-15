import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { NavLink, useParams } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import {
  getOccupancyReport,
  getArrivalsDeparturesReport,
  getInHouseReport,
  getForeignGuestsReport,
  getRevenueDepartmentReport,
  getCancellationsReport,
  getHotelVatSummary,
  type OccupancyReportDto,
  type ArrivalsDeparturesReportDto,
  type InHouseRowDto,
  type ForeignGuestRowDto,
  type RevenueDepartmentReportDto,
  type CancellationReportDto,
  type HotelVatSummaryDto,
} from '../../api/hotel';

interface HotelReport {
  id: string;
  title: string;
  hint: string;
  ranged: boolean;
}

const REPORTS: HotelReport[] = [
  { id: 'occupancy', title: 'Daily occupancy and revenue', hint: 'Occupancy, ADR, RevPAR, sales', ranged: true },
  { id: 'arrivals', title: 'Arrivals and departures', hint: 'By date', ranged: true },
  { id: 'in-house', title: 'In-house guests', hint: 'Who is in which room', ranged: false },
  { id: 'foreign-guests', title: 'Foreign guest register', hint: 'Passport and visa details of guests who stayed', ranged: true },
  { id: 'revenue-department', title: 'Revenue by department', hint: 'Rooms, restaurant, laundry', ranged: true },
  { id: 'cancellations', title: 'Cancellations and no-shows', hint: 'With charges', ranged: true },
  { id: 'vat', title: 'VAT summary', hint: 'Room, restaurant and folio sales', ranged: true },
];

type ReportData =
  | { kind: 'occupancy'; data: OccupancyReportDto }
  | { kind: 'arrivals'; data: ArrivalsDeparturesReportDto }
  | { kind: 'in-house'; data: InHouseRowDto[] }
  | { kind: 'foreign-guests'; data: ForeignGuestRowDto[] }
  | { kind: 'revenue-department'; data: RevenueDepartmentReportDto }
  | { kind: 'cancellations'; data: CancellationReportDto }
  | { kind: 'vat'; data: HotelVatSummaryDto };

const STATUS_PILL: Record<string, string> = {
  Tentative: 'pl',
  Confirmed: 'pl am',
  CheckedIn: 'pl ink',
  CheckedOut: 'pl gn',
  Cancelled: 'pl rd',
  NoShow: 'pl rd',
};

function iso(d: Date) { return d.toISOString().slice(0, 10); }
function money(n: number) { return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
function pct(n: number) { return `${n.toFixed(2)}%`; }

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
function exportReport(result: ReportData, title: string) {
  const rows: Cell[][] = [];
  switch (result.kind) {
    case 'occupancy':
      rows.push(['Date', 'Available', 'Occupied', 'Occupancy %', 'Room revenue', 'ADR', 'RevPAR']);
      result.data.rows.forEach((r) => rows.push([r.date, r.availableRooms, r.occupiedRooms, r.occupancyPercent, r.roomRevenue, r.adr, r.revPar]));
      break;
    case 'arrivals':
      rows.push(['Direction', 'No.', 'Guest', 'Company', 'Arrival', 'Departure', 'Nights', 'Rooms', 'Status']);
      result.data.arrivals.forEach((r) => rows.push(['Arrival', r.reservationNumber, r.guestName, r.companyOrAgent, r.arrivalDate, r.departureDate, r.nights, r.rooms, r.status]));
      result.data.departures.forEach((r) => rows.push(['Departure', r.reservationNumber, r.guestName, r.companyOrAgent, r.arrivalDate, r.departureDate, r.nights, r.rooms, r.status]));
      break;
    case 'in-house':
      rows.push(['Room', 'Type', 'Guest', 'Checked in', 'Expected out', 'Nights']);
      result.data.forEach((r) => rows.push([r.roomNumber, r.roomTypeName, r.guestName, r.checkInAtUtc, r.expectedCheckOut, r.nights]));
      break;
    case 'foreign-guests':
      rows.push(['Guest', 'Company', 'Nationality', 'ID type', 'ID number', 'Visa type', 'Visa number', 'Visa expiry', 'Phone']);
      result.data.forEach((g) => rows.push([g.guestName, g.company, g.nationality, g.idType, g.idNumber, g.visaType, g.visaNumber, g.visaExpiry, g.phone]));
      break;
    case 'revenue-department':
      rows.push(['Department', 'Net', 'VAT', 'Gross']);
      result.data.rows.forEach((r) => rows.push([r.department, r.netRevenue, r.vat, r.grossRevenue]));
      break;
    case 'cancellations':
      rows.push(['No.', 'Guest', 'Company', 'Arrival', 'Departure', 'Rooms', 'Status']);
      result.data.rows.forEach((r) => rows.push([r.reservationNumber, r.guestName, r.companyOrAgent, r.arrivalDate, r.departureDate, r.rooms, r.status]));
      break;
    case 'vat':
      rows.push(['Department', 'Net sales', `VAT ${result.data.vatRate}%`]);
      rows.push(['Rooms', result.data.roomNet, result.data.roomVat]);
      rows.push(['Restaurant & Bar', result.data.restaurantNet, result.data.restaurantVat]);
      rows.push(['Guest folio charges', result.data.folioNet, result.data.folioVat]);
      rows.push(['Total', result.data.totalNet, result.data.totalVat]);
      break;
  }
  downloadCsv(`${title.replace(/\s+/g, '-').toLowerCase()}.csv`, rows);
}

async function runReport(id: string, from: string, to: string): Promise<ReportData> {
  switch (id) {
    case 'arrivals': return { kind: 'arrivals', data: await getArrivalsDeparturesReport(from, to) };
    case 'in-house': return { kind: 'in-house', data: await getInHouseReport() };
    case 'foreign-guests': return { kind: 'foreign-guests', data: await getForeignGuestsReport(from, to) };
    case 'revenue-department': return { kind: 'revenue-department', data: await getRevenueDepartmentReport(from, to) };
    case 'cancellations': return { kind: 'cancellations', data: await getCancellationsReport(from, to) };
    case 'vat': return { kind: 'vat', data: await getHotelVatSummary(from, to) };
    case 'occupancy':
    default: return { kind: 'occupancy', data: await getOccupancyReport(from, to) };
  }
}

function EmptyRow({ colSpan, loading }: { colSpan: number; loading: boolean }) {
  return (
    <tr><td colSpan={colSpan} className="muted" style={{ textAlign: 'center', padding: 30 }}>
      {loading ? 'Loading…' : 'Nothing to show for this range.'}
    </td></tr>
  );
}

function ReservationTable({ rows, loading }: { rows: ArrivalsDeparturesReportDto['arrivals']; loading: boolean }) {
  return (
    <table>
      <thead>
        <tr>
          <th style={{ width: 90 }}>No.</th>
          <th>Guest</th>
          <th style={{ width: 110 }}>Arrival</th>
          <th style={{ width: 110 }}>Departure</th>
          <th style={{ width: 50 }}>Nts</th>
          <th style={{ width: 60 }}>Rms</th>
          <th style={{ width: 110 }}>Status</th>
        </tr>
      </thead>
      <tbody>
        {rows.map((r) => (
          <tr key={r.reservationNumber}>
            <td className="mono">{r.reservationNumber}</td>
            <td>{r.guestName}{r.companyOrAgent ? <small style={{ display: 'block', color: '#8a817a' }}>{r.companyOrAgent}</small> : null}</td>
            <td className="mono">{r.arrivalDate}</td>
            <td className="mono">{r.departureDate}</td>
            <td className="mono">{r.nights}</td>
            <td className="mono">{r.rooms}</td>
            <td><span className={STATUS_PILL[r.status] ?? 'pl'} style={{ marginTop: 0 }}>{r.status}</span></td>
          </tr>
        ))}
        {rows.length === 0 && <EmptyRow colSpan={7} loading={loading} />}
      </tbody>
    </table>
  );
}

/** Reports — Hotel reports. Live occupancy/revenue, registers and VAT pulled
 *  from reservations and the POS report service. */
export function HotelReportsPage() {
  const { reportId } = useParams<{ reportId?: string }>();
  const current = REPORTS.find((r) => r.id === reportId) ?? REPORTS[0];
  const [from, setFrom] = useState(() => { const d = new Date(); return iso(new Date(d.getFullYear(), d.getMonth(), 1)); });
  const [to, setTo] = useState(() => iso(new Date()));

  const query = useQuery({
    queryKey: ['hotel-report', current.id, from, to],
    queryFn: () => runReport(current.id, from, to),
  });

  const result = query.data;

  return (
    <AppShell title="Hotel Reports" subtitle="Reports — occupancy, revenue and registers">
      <div className="hms-page">
        <div className="cols">
          <div className="sd" style={{ maxWidth: 300 }}>
            <div className="cd">
              <h2>Hotel reports</h2>
              {REPORTS.map((report) => (
                <NavLink
                  key={report.id}
                  to={`/hotel/reports/${report.id}`}
                  className={`ar${report.id === current.id ? ' on' : ''}`}
                  style={{ textDecoration: 'none', color: 'inherit', marginBottom: 8 }}
                >
                  <b>{report.title}</b>
                  <small>{report.hint}</small>
                </NavLink>
              ))}
            </div>
          </div>

          <div className="mainc">
            <div className="tp">
              <span className="doc-sub">{current.title}</span>
              <div className="tbs">
                <button className="bt bo" onClick={() => result && exportReport(result, current.title)} disabled={!result}>Export</button>
                <button className="bt" onClick={() => query.refetch()} disabled={query.isFetching}>Run report</button>
              </div>
            </div>

            {current.ranged && (
              <div className="cd">
                <div className="fm">
                  <div className="fd"><label htmlFor="hr-from">From</label><input id="hr-from" type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></div>
                  <div className="fd"><label htmlFor="hr-to">To</label><input id="hr-to" type="date" value={to} onChange={(e) => setTo(e.target.value)} /></div>
                </div>
              </div>
            )}

            {query.isError && (
              <div className="cd" style={{ borderStyle: 'dashed', color: '#a33b3b' }}>Could not load this report.</div>
            )}

            {result?.kind === 'occupancy' && <OccupancyView data={result.data} loading={query.isFetching} />}
            {result?.kind === 'arrivals' && <ArrivalsView data={result.data} loading={query.isFetching} />}
            {result?.kind === 'in-house' && <InHouseView rows={result.data} loading={query.isFetching} />}
            {result?.kind === 'foreign-guests' && <ForeignGuestsView rows={result.data} loading={query.isFetching} />}
            {result?.kind === 'revenue-department' && <RevenueView data={result.data} loading={query.isFetching} />}
            {result?.kind === 'cancellations' && <CancellationsView data={result.data} loading={query.isFetching} />}
            {result?.kind === 'vat' && <VatView data={result.data} />}
          </div>
        </div>
      </div>
    </AppShell>
  );
}

function OccupancyView({ data, loading }: { data: OccupancyReportDto; loading: boolean }) {
  return (
    <>
      <div className="kp">
        <div className="cd"><div className="lb">Average occupancy</div><div className="vl">{pct(data.averageOccupancyPercent)}</div></div>
        <div className="cd"><div className="lb">ADR</div><div className="vl">{money(data.adr)}</div></div>
        <div className="cd"><div className="lb">RevPAR</div><div className="vl">{money(data.revPar)}</div></div>
        <div className="cd"><div className="lb">Room revenue</div><div className="vl">{money(data.totalRoomRevenue)}</div></div>
      </div>
      <div className="cd">
        <table>
          <thead>
            <tr>
              <th style={{ width: 120 }}>Date</th>
              <th>Available</th>
              <th>Occupied</th>
              <th>Occupancy</th>
              <th>Revenue</th>
              <th>ADR</th>
              <th>RevPAR</th>
            </tr>
          </thead>
          <tbody>
            {data.rows.map((r) => (
              <tr key={r.date}>
                <td className="mono">{r.date}</td>
                <td className="mono">{r.availableRooms}</td>
                <td className="mono">{r.occupiedRooms}</td>
                <td className="mono">{pct(r.occupancyPercent)}</td>
                <td className="mono">{money(r.roomRevenue)}</td>
                <td className="mono">{money(r.adr)}</td>
                <td className="mono">{money(r.revPar)}</td>
              </tr>
            ))}
            {data.rows.length === 0 && <EmptyRow colSpan={7} loading={loading} />}
          </tbody>
        </table>
      </div>
    </>
  );
}

function ArrivalsView({ data, loading }: { data: ArrivalsDeparturesReportDto; loading: boolean }) {
  return (
    <>
      <div className="kp">
        <div className="cd"><div className="lb">Arrivals</div><div className="vl">{data.arrivalCount}</div></div>
        <div className="cd"><div className="lb">Departures</div><div className="vl">{data.departureCount}</div></div>
      </div>
      <div className="cd"><h2>Arrivals</h2><ReservationTable rows={data.arrivals} loading={loading} /></div>
      <div className="cd"><h2>Departures</h2><ReservationTable rows={data.departures} loading={loading} /></div>
    </>
  );
}

function InHouseView({ rows, loading }: { rows: InHouseRowDto[]; loading: boolean }) {
  return (
    <div className="cd">
      <table>
        <thead>
          <tr>
            <th style={{ width: 90 }}>Room</th>
            <th>Type</th>
            <th>Guest</th>
            <th style={{ width: 150 }}>Checked in</th>
            <th style={{ width: 120 }}>Expected out</th>
            <th style={{ width: 60 }}>Nts</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={`${r.roomNumber}-${r.guestName}`}>
              <td className="mono">{r.roomNumber}</td>
              <td>{r.roomTypeName}</td>
              <td>{r.guestName}</td>
              <td className="mono">{new Date(r.checkInAtUtc).toLocaleString()}</td>
              <td className="mono">{r.expectedCheckOut}</td>
              <td className="mono">{r.nights}</td>
            </tr>
          ))}
          {rows.length === 0 && <EmptyRow colSpan={6} loading={loading} />}
        </tbody>
      </table>
    </div>
  );
}

function ForeignGuestsView({ rows, loading }: { rows: ForeignGuestRowDto[]; loading: boolean }) {
  return (
    <div className="cd">
      <table>
        <thead>
          <tr>
            <th>Guest</th>
            <th style={{ width: 110 }}>Nationality</th>
            <th style={{ width: 130 }}>ID</th>
            <th style={{ width: 150 }}>Visa</th>
            <th style={{ width: 120 }}>Visa expiry</th>
            <th style={{ width: 130 }}>Phone</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((g) => (
            <tr key={`${g.guestName}-${g.idNumber ?? ''}`}>
              <td>{g.guestName}{g.company ? <small style={{ display: 'block', color: '#8a817a' }}>{g.company}</small> : null}</td>
              <td>{g.nationality ?? '—'}</td>
              <td>{g.idType ? `${g.idType}${g.idNumber ? ` · ${g.idNumber}` : ''}` : (g.idNumber ?? '—')}</td>
              <td>{g.visaType || g.visaNumber ? `${g.visaType ?? ''}${g.visaNumber ? ` · ${g.visaNumber}` : ''}` : '—'}</td>
              <td className="mono">{g.visaExpiry ?? '—'}</td>
              <td>{g.phone}</td>
            </tr>
          ))}
          {rows.length === 0 && <EmptyRow colSpan={6} loading={loading} />}
        </tbody>
      </table>
    </div>
  );
}

function RevenueView({ data, loading }: { data: RevenueDepartmentReportDto; loading: boolean }) {
  return (
    <>
      <div className="kp">
        <div className="cd"><div className="lb">Net revenue</div><div className="vl">{money(data.totalNetRevenue)}</div></div>
        <div className="cd"><div className="lb">VAT</div><div className="vl">{money(data.totalVat)}</div></div>
        <div className="cd"><div className="lb">Gross revenue</div><div className="vl">{money(data.totalGrossRevenue)}</div></div>
      </div>
      <div className="cd">
        <table>
          <thead>
            <tr>
              <th>Department</th>
              <th>Net</th>
              <th>VAT ({data.vatRate}%)</th>
              <th>Gross</th>
            </tr>
          </thead>
          <tbody>
            {data.rows.map((r) => (
              <tr key={r.department}>
                <td>{r.department}</td>
                <td className="mono">{money(r.netRevenue)}</td>
                <td className="mono">{money(r.vat)}</td>
                <td className="mono">{money(r.grossRevenue)}</td>
              </tr>
            ))}
            {data.rows.length === 0 && <EmptyRow colSpan={4} loading={loading} />}
          </tbody>
        </table>
      </div>
    </>
  );
}

function CancellationsView({ data, loading }: { data: CancellationReportDto; loading: boolean }) {
  return (
    <>
      <div className="kp">
        <div className="cd"><div className="lb">Cancellations / no-shows</div><div className="vl">{data.count}</div></div>
      </div>
      <div className="cd">
        <table>
          <thead>
            <tr>
              <th style={{ width: 90 }}>No.</th>
              <th>Guest</th>
              <th style={{ width: 110 }}>Arrival</th>
              <th style={{ width: 110 }}>Departure</th>
              <th style={{ width: 60 }}>Rms</th>
              <th style={{ width: 110 }}>Status</th>
            </tr>
          </thead>
          <tbody>
            {data.rows.map((r) => (
              <tr key={r.reservationNumber}>
                <td className="mono">{r.reservationNumber}</td>
                <td>{r.guestName}{r.companyOrAgent ? <small style={{ display: 'block', color: '#8a817a' }}>{r.companyOrAgent}</small> : null}</td>
                <td className="mono">{r.arrivalDate}</td>
                <td className="mono">{r.departureDate}</td>
                <td className="mono">{r.rooms}</td>
                <td><span className={STATUS_PILL[r.status] ?? 'pl'} style={{ marginTop: 0 }}>{r.status}</span></td>
              </tr>
            ))}
            {data.rows.length === 0 && <EmptyRow colSpan={6} loading={loading} />}
          </tbody>
        </table>
      </div>
    </>
  );
}

function VatView({ data }: { data: HotelVatSummaryDto }) {
  const rows = [
    { label: 'Rooms', net: data.roomNet, vat: data.roomVat },
    { label: 'Restaurant & Bar', net: data.restaurantNet, vat: data.restaurantVat },
    { label: 'Guest folio charges', net: data.folioNet, vat: data.folioVat },
  ];
  return (
    <div className="cd">
      <table>
        <thead>
          <tr>
            <th>Department</th>
            <th>Net sales</th>
            <th>VAT ({data.vatRate}%)</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.label}>
              <td>{r.label}</td>
              <td className="mono">{money(r.net)}</td>
              <td className="mono">{money(r.vat)}</td>
            </tr>
          ))}
          <tr>
            <td><b>Total</b></td>
            <td className="mono"><b>{money(data.totalNet)}</b></td>
            <td className="mono"><b>{money(data.totalVat)}</b></td>
          </tr>
        </tbody>
      </table>
    </div>
  );
}

export default HotelReportsPage;
