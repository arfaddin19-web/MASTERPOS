import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import { listMasterFolios, createMasterFolio, listFolios } from '../../api/hotel';

function money(n: number) {
  return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** Front Desk — Group Bills (master folios): one named account a family or
 *  party settles once, covering several room bills. Create one here (pick the
 *  bills it covers) or straight from a Guest Bill. */
export function MasterFoliosPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const navigate = useNavigate();

  const mastersQuery = useQuery({ queryKey: ['master-folios'], queryFn: listMasterFolios });
  const [creating, setCreating] = useState(false);
  const [name, setName] = useState('');
  const [selected, setSelected] = useState<string[]>([]);

  // Open bills not already on a group — the create picker.
  const openBillsQuery = useQuery({
    queryKey: ['folio-summaries-open'],
    queryFn: () => listFolios('Open'),
    enabled: creating,
  });
  const linkable = (openBillsQuery.data ?? []).filter((f) => !f.masterFolioId);

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['master-folios'] });
    queryClient.invalidateQueries({ queryKey: ['folio-summaries-open'] });
    queryClient.invalidateQueries({ queryKey: ['hotel-folios'] });
    queryClient.invalidateQueries({ queryKey: ['folio-stay'] });
  };

  const create = useMutation({
    mutationFn: () => createMasterFolio({ name: name.trim(), folioIds: selected }),
    onSuccess: (d) => { invalidate(); succeed(`Group bill "${d.master.name}" created.`); setCreating(false); setName(''); setSelected([]); navigate(`/front-desk/master-folios/${d.master.id}`); },
    onError: fail,
  });

  return (
    <AppShell title="Group Bills" subtitle="Front desk — one account for many rooms">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="tp">
          <h1>Group bills</h1>
          <div className="tbs">
            <button className="bt bo" onClick={() => mastersQuery.refetch()} disabled={mastersQuery.isFetching}>Refresh</button>
            <button className="bt" onClick={() => setCreating((c) => !c)}>{creating ? 'Close' : '+ New group bill'}</button>
          </div>
        </div>

        {creating && (
          <div className="cd" style={{ marginBottom: 14 }}>
            <h2>New group bill</h2>
            <div className="fm">
              <div className="fd" style={{ flex: '1 1 100%' }}>
                <label>Name</label>
                <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="Sharma Wedding — main bill" />
              </div>
            </div>
            <div style={{ margin: '8px 0', display: 'flex', flexDirection: 'column', gap: 4 }}>
              {linkable.map((f) => (
                <label key={f.id} style={{ display: 'flex', gap: 8, alignItems: 'center', cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={selected.includes(f.id)}
                    onChange={(e) => setSelected((s) => e.target.checked ? [...s, f.id] : s.filter((x) => x !== f.id))}
                  />
                  <span>Room {f.roomNumber} · {f.guestName} · balance {money(f.balance)}</span>
                </label>
              ))}
              {linkable.length === 0 && (
                <div className="muted">No standalone open bills right now — settle or open one first.</div>
              )}
            </div>
            <button
              className={`bt${name.trim() && selected.length > 0 ? '' : ' dis'}`}
              disabled={!name.trim() || selected.length === 0 || create.isPending}
              onClick={() => create.mutate()}
            >
              {create.isPending ? 'Creating…' : `Create with ${selected.length} bill(s)`}
            </button>
          </div>
        )}

        <div className="cd">
          <table>
            <thead>
              <tr>
                <th>Name</th>
                <th>Customer</th>
                <th style={{ width: 90 }}>Bills</th>
                <th style={{ width: 120 }} className="n">Charges</th>
                <th style={{ width: 130 }} className="n">Balance</th>
                <th style={{ width: 120 }}>Status</th>
                <th style={{ width: 90 }} />
              </tr>
            </thead>
            <tbody>
              {(mastersQuery.data ?? []).map((m) => (
                <tr key={m.id}>
                  <td>{m.name}</td>
                  <td>{m.customerName ?? '—'}</td>
                  <td className="mono">{m.openCount > 0 ? `${m.openCount}/${m.memberCount}` : m.memberCount}</td>
                  <td className="n mono">{money(m.totalCharges)}</td>
                  <td className="n mono" style={m.totalBalance > 0 ? { color: '#a33b3b', fontWeight: 600 } : undefined}>{money(m.totalBalance)}</td>
                  <td>
                    <span className={`pl${m.allSettled ? ' gn' : ' am'}`} style={{ marginTop: 0 }}>
                      {m.allSettled ? 'Settled' : `${m.openCount} open`}
                    </span>
                  </td>
                  <td className="n"><Link className="bt bo" to={`/front-desk/master-folios/${m.id}`}>Open</Link></td>
                </tr>
              ))}
              {(mastersQuery.data ?? []).length === 0 && (
                <tr><td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                  {mastersQuery.isLoading ? 'Loading…' : 'No group bills yet — create one to settle several rooms as a single account.'}
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  );
}

export default MasterFoliosPage;
