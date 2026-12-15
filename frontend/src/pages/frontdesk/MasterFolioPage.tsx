import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import {
  getMasterFolio, settleMasterFolio, linkFolioToMaster, unlinkFolioFromMaster,
  listFolios, FOLIO_PAYMENT_MODES, FOLIO_PAYMENT_MODE_LABELS,
} from '../../api/hotel';

function money(n: number) {
  return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** Front Desk — one group bill's detail: the member rooms, the group total,
 *  ONE tender that pays the members down in room order (each covered member
 *  settles immediately), and add/leave for bills joining or leaving. */
export function MasterFolioPage() {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [payMode, setPayMode] = useState('Cash');
  const [payAmount, setPayAmount] = useState('');
  const [payRef, setPayRef] = useState('');
  const [adding, setAdding] = useState(false);

  const detailQuery = useQuery({ queryKey: ['master-folio', id], queryFn: () => getMasterFolio(id!), enabled: !!id });
  const detail = detailQuery.data;
  const master = detail?.master;
  const members = detail?.members ?? [];

  const openBillsQuery = useQuery({
    queryKey: ['folio-summaries-open'],
    queryFn: () => listFolios('Open'),
    enabled: adding,
  });
  const linkable = (openBillsQuery.data ?? []).filter((f) => !f.masterFolioId);

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['master-folio', id] });
    queryClient.invalidateQueries({ queryKey: ['master-folios'] });
    queryClient.invalidateQueries({ queryKey: ['folio-summaries-open'] });
    queryClient.invalidateQueries({ queryKey: ['hotel-folios'] });
    queryClient.invalidateQueries({ queryKey: ['folio-stay'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-stays'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-room-board'] });
  };

  const settle = useMutation({
    mutationFn: () => settleMasterFolio(id!, {
      paymentMode: payMode,
      amount: Number(payAmount) || master?.totalBalance || 0,
      reference: payRef.trim() || null,
      minibarChecked: members.some((m) => m.minibarCheckRequired),
    }),
    onSuccess: (d) => {
      invalidate();
      if (d.master.allSettled) { succeed('Group settled — every bill is closed.'); navigate('/front-desk/master-folios'); }
      else if (d.master.totalBalance > 0) succeed(`Partially settled — ${money(d.master.totalBalance)} still due.`);
      else succeed('Settled.');
      setPayAmount(''); setPayRef('');
    },
    onError: fail,
  });

  const addBill = useMutation({
    mutationFn: (folioId: string) => linkFolioToMaster(id!, folioId),
    onSuccess: () => { invalidate(); succeed('Bill added to the group.'); setAdding(false); },
    onError: fail,
  });

  const leave = useMutation({
    mutationFn: (folioId: string) => unlinkFolioFromMaster(id!, folioId),
    onSuccess: () => { invalidate(); succeed('Bill removed from the group.'); },
    onError: fail,
  });

  const needsMinibar = members.some((m) => m.minibarCheckRequired);

  return (
    <AppShell title="Group Bill" subtitle="Front desk — one account for many rooms">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        {detailQuery.isLoading ? (
          <div className="cd"><span className="spinner" /></div>
        ) : detailQuery.isError || !detail || !master ? (
          <div className="cd">Group bill not found.</div>
        ) : (
          <div className="cols">
            <div className="mainc">
              <div className="tp">
                <span className="doc-sub">{master.name}</span>
                <div className="tbs">
                  <span className={`pl${master.allSettled ? ' gn' : ' am'}`} style={{ marginTop: 0 }}>
                    {master.allSettled ? 'Settled' : `${master.openCount} open`}
                  </span>
                  {master.customerName ? <span className="pl">{master.customerName}</span> : null}
                  {master.phone ? <span className="pl">{master.phone}</span> : null}
                </div>
              </div>

              <div className="cd">
                <div className="tp" style={{ marginBottom: 8 }}>
                  <b>Bills in this group</b>
                  <button className="bt bo" onClick={() => setAdding((a) => !a)}>{adding ? 'Close' : '+ Add bill'}</button>
                </div>

                {adding && (
                  <div style={{ marginBottom: 10, display: 'flex', flexDirection: 'column', gap: 4 }}>
                    {linkable.map((f) => (
                      <div key={f.id} className="ck" style={{ width: '100%' }}>
                        <div><b>Room {f.roomNumber}</b><small>{f.guestName} · balance {money(f.balance)}</small></div>
                        <button className="bt bo" disabled={addBill.isPending} onClick={() => addBill.mutate(f.id)}>Add</button>
                      </div>
                    ))}
                    {linkable.length === 0 && <div className="muted">No standalone open bills available.</div>}
                  </div>
                )}

                <table>
                  <thead>
                    <tr>
                      <th>Room</th>
                      <th>Guest</th>
                      <th style={{ width: 100 }}>Status</th>
                      <th style={{ width: 120 }} className="n">Charges</th>
                      <th style={{ width: 130 }} className="n">Balance</th>
                      <th style={{ width: 90 }} />
                    </tr>
                  </thead>
                  <tbody>
                    {members.map((m) => (
                      <tr key={m.folioId}>
                        <td>{m.roomNumber}</td>
                        <td>{m.guestName}</td>
                        <td><span className={`pl${m.status === 'Settled' ? ' gn' : m.status === 'Open' ? ' am' : ''}`} style={{ marginTop: 0 }}>{m.status}</span></td>
                        <td className="n mono">{money(m.totalCharges)}</td>
                        <td className="n mono" style={m.balance > 0 ? { color: '#a33b3b' } : undefined}>{money(m.balance)}</td>
                        <td className="n">
                          <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                            <Link className="bt bo" to={`/front-desk/folio/${m.roomStayId}`}>Bill</Link>
                            {m.status === 'Open' && (
                              <button className="bt bo" disabled={leave.isPending}
                                onClick={() => {
                                  if (!window.confirm(`Remove room ${m.roomNumber} from this group?`)) return;
                                  leave.mutate(m.folioId);
                                }}>Leave</button>
                            )}
                          </div>
                        </td>
                      </tr>
                    ))}
                    {members.length === 0 && (
                      <tr><td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                        No bills on this group yet — use + Add bill.
                      </td></tr>
                    )}
                  </tbody>
                </table>
              </div>
            </div>

            <div className="sd">
              <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                <h2>Group total</h2>
                <div className="tot"><span>Bills</span><span>{master.memberCount}</span></div>
                <div className="tot"><span>Total charges</span><span>{money(master.totalCharges)}</span></div>
                <div className="tot"><span>Paid</span><span>{money(master.totalPaid)}</span></div>
                <div className="tot bal"><span>Balance due</span><span>{money(master.totalBalance)}</span></div>

                {master.openCount > 0 && (
                  <>
                    <div className="field">
                      <label>Payment mode</label>
                      <div className="tbs">
                        {FOLIO_PAYMENT_MODES.map((m) => (
                          <button key={m} type="button" className={`rm${payMode === m ? ' on' : ''}`} onClick={() => setPayMode(m)}>
                            {FOLIO_PAYMENT_MODE_LABELS[m]}
                          </button>
                        ))}
                      </div>
                    </div>
                    <div className="field">
                      <label>Amount received (blank = full balance)</label>
                      <input className="input" type="number" min={0} value={payAmount} placeholder={money(master.totalBalance)} onChange={(e) => setPayAmount(e.target.value)} />
                    </div>
                    <div className="field">
                      <label>Reference (optional)</label>
                      <input className="input" value={payRef} onChange={(e) => setPayRef(e.target.value)} />
                    </div>
                    <button
                      className="bt"
                      disabled={settle.isPending}
                      onClick={() => {
                        if (needsMinibar
                          && !window.confirm('Minibar check required — has the minibar been checked for every room in this group?')) return;
                        settle.mutate();
                      }}
                    >
                      {settle.isPending ? 'Settling…' : `Settle all${Number(payAmount) && Number(payAmount) < master.totalBalance ? ' (partial)' : ''}`}
                    </button>
                    <div className="muted" style={{ fontSize: 12 }}>
                      One tender: applied to the rooms in order — each room whose share is covered settles
                      immediately (and checks that guest out); a partial payment reduces the balance and the
                      rest stays due. Change is never recorded here — the surplus goes back to the guest.
                    </div>
                  </>
                )}
                <Link className="bt bo" to="/front-desk/master-folios">Back to group bills</Link>
              </div>
            </div>
          </div>
        )}
      </div>
    </AppShell>
  );
}

export default MasterFolioPage;
