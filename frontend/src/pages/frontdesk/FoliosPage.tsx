import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { listFolios } from '../../api/hotel';

function money(n: number) {
  return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

const STATUS_FILTERS = ['Open', 'Settled', 'Void', 'All'] as const;
type StatusFilter = (typeof STATUS_FILTERS)[number];

const STATUS_PILL: Record<string, string> = { Open: 'pl am', Settled: 'pl gn', Void: 'pl rd' };

/** Front Desk — Guest bills: the open ones awaiting settlement, plus the
 *  settled/voided history behind the other filters. */
export function FoliosPage() {
  const [status, setStatus] = useState<StatusFilter>('Open');
  const foliosQuery = useQuery({
    queryKey: ['hotel-folios', status],
    queryFn: () => listFolios(status === 'All' ? 'All' : status),
  });
  const folios = foliosQuery.data ?? [];

  return (
    <AppShell title="Guest Bills" subtitle="Front desk — open folios and billing history">
      <div className="hms-page">
        <div className="tp">
          <div className="tbs">
            {STATUS_FILTERS.map((s) => (
              <button key={s} className={`rm${status === s ? ' on' : ''}`} onClick={() => setStatus(s)}>
                {s}
              </button>
            ))}
            <span className="ch">{folios.length} bill{folios.length === 1 ? '' : 's'}</span>
          </div>
          <div className="tbs">
            <button className="bt bo" onClick={() => foliosQuery.refetch()} disabled={foliosQuery.isFetching}>Refresh</button>
          </div>
        </div>

        <div className="cd">
          <table>
            <thead>
              <tr>
                <th style={{ width: 90 }}>Room</th>
                <th>Guest</th>
                <th style={{ width: 100 }}>Status</th>
                <th style={{ width: 130 }} className="n">Charges</th>
                <th style={{ width: 130 }} className="n">Paid</th>
                <th style={{ width: 130 }} className="n">Balance</th>
                <th style={{ width: 120 }} />
              </tr>
            </thead>
            <tbody>
              {folios.map((f) => (
                <tr key={f.id}>
                  <td className="mono">{f.roomNumber}</td>
                  <td>{f.guestName}</td>
                  <td><span className={STATUS_PILL[f.status] ?? 'pl'} style={{ marginTop: 0 }}>{f.status}</span></td>
                  <td className="n mono">{money(f.totalCharges)}</td>
                  <td className="n mono">{money(f.totalPaid)}</td>
                  <td className="n mono">{money(f.balance)}</td>
                  <td>
                    <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                      <Link className="bt bo" to={`/front-desk/folio/${f.roomStayId}`}>Open bill</Link>
                    </div>
                  </td>
                </tr>
              ))}
              {folios.length === 0 && (
                <tr><td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                  {foliosQuery.isLoading ? 'Loading…' : `No ${status === 'All' ? '' : status.toLowerCase() + ' '}bills.`}
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  );
}

export default FoliosPage;
