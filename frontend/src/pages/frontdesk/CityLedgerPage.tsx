import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import {
  addCityLedgerReceipt,
  getCityLedger,
  getCityLedgerEntries,
  type CityLedgerEntryDto,
} from '../../api/hotel';

function money(n: number) {
  return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** Front Desk — City Ledger: corporate accounts. Every "Company"-tendered
 *  guest-bill payment charges a party here; receipts pay it down; the screen
 *  answers who owes what. */
export function CityLedgerPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [openParty, setOpenParty] = useState<string | null>(null);
  const [amount, setAmount] = useState('');
  const [mode, setMode] = useState('Cash');
  const [reference, setReference] = useState('');

  const listQuery = useQuery({ queryKey: ['city-ledger'], queryFn: getCityLedger });
  const rows = listQuery.data ?? [];

  const entriesQuery = useQuery({
    queryKey: ['city-ledger-entries', openParty],
    queryFn: () => getCityLedgerEntries(openParty!),
    enabled: !!openParty,
  });
  const entries: CityLedgerEntryDto[] = entriesQuery.data ?? [];
  const openRow = rows.find((r) => r.partyId === openParty) ?? null;

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['city-ledger'] });
    queryClient.invalidateQueries({ queryKey: ['city-ledger-entries'] });
  };

  const recordReceipt = useMutation({
    mutationFn: () => addCityLedgerReceipt(openParty!, {
      amount: Number(amount) || 0,
      paymentMode: mode,
      reference: reference.trim() || null,
    }),
    onSuccess: () => { invalidate(); succeed('Receipt recorded.'); setAmount(''); setReference(''); },
    onError: fail,
  });

  return (
    <AppShell title="City Ledger" subtitle="Front desk — corporate accounts">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="tp">
          <h1>City ledger</h1>
          <div className="tbs">
            <span className="ch">Company-tendered bills · receipts · outstanding</span>
            <button className="bt bo" onClick={() => listQuery.refetch()} disabled={listQuery.isFetching}>Refresh</button>
          </div>
        </div>

        <div className="cd">
          <table>
            <thead>
              <tr>
                <th>Company</th>
                <th style={{ width: 130 }} className="n">Charged</th>
                <th style={{ width: 130 }} className="n">Received</th>
                <th style={{ width: 140 }} className="n">Outstanding</th>
                <th style={{ width: 90 }} />
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.partyId} style={openParty === r.partyId ? { background: '#f6f2ea' } : undefined}>
                  <td>{r.partyName}</td>
                  <td className="n mono">{money(r.charged)}</td>
                  <td className="n mono">{money(r.received)}</td>
                  <td className="n mono" style={r.outstanding > 0 ? { color: '#a33b3b', fontWeight: 600 } : undefined}>
                    {money(r.outstanding)}
                  </td>
                  <td className="n">
                    <button className="bt bo" onClick={() => setOpenParty(openParty === r.partyId ? null : r.partyId)}>
                      {openParty === r.partyId ? 'Close' : 'Open'}
                    </button>
                  </td>
                </tr>
              ))}
              {rows.length === 0 && (
                <tr><td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                  {listQuery.isLoading ? 'Loading…' : 'Nothing charged to any company yet — tender a guest bill with the "Company" chip to start one.'}
                </td></tr>
              )}
            </tbody>
          </table>
        </div>

        {openParty && openRow && (
          <div className="cd" style={{ marginTop: 14 }}>
            <div className="tp" style={{ marginBottom: 8 }}>
              <b>{openRow.partyName}</b>
              <span className="ch">Outstanding {money(openRow.outstanding)}</span>
            </div>

            <table>
              <thead>
                <tr>
                  <th style={{ width: 150 }}>When</th>
                  <th style={{ width: 100 }}>Kind</th>
                  <th>Detail</th>
                  <th style={{ width: 120 }} className="n">Amount</th>
                </tr>
              </thead>
              <tbody>
                {entries.map((e, i) => (
                  <tr key={`${e.atUtc}-${i}`}>
                    <td className="mono">{new Date(e.atUtc).toLocaleString()}</td>
                    <td>
                      <span className={`pl${e.kind === 'Received' ? ' gn' : ' am'}`} style={{ marginTop: 0 }}>
                        {e.kind === 'Received' ? 'Received' : 'Charged'}
                      </span>
                    </td>
                    <td>
                      {e.kind === 'Charged'
                        ? `Guest bill${e.roomNumber ? ` · Room ${e.roomNumber}` : ''}${e.paymentMode ? ` · ${e.paymentMode}` : ''}`
                        : `${e.paymentMode ?? 'Receipt'}${e.reference ? ` · ${e.reference}` : ''}`}
                    </td>
                    <td className="n mono" style={e.kind === 'Received' ? undefined : { color: '#a33b3b' }}>
                      {e.kind === 'Received' ? '' : '−'}{money(e.amount)}
                    </td>
                  </tr>
                ))}
                {entries.length === 0 && (
                  <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 20 }}>No entries.</td></tr>
                )}
              </tbody>
            </table>

            {openRow.outstanding > 0 && (
              <div className="fm" style={{ marginTop: 12, alignItems: 'flex-end' }}>
                <div className="fd">
                  <label>Amount received</label>
                  <input className="input" type="number" min={0} step={0.01} value={amount} onChange={(e) => setAmount(e.target.value)} placeholder={money(openRow.outstanding)} />
                </div>
                <div className="fd">
                  <label>Tender</label>
                  <select className="input" value={mode} onChange={(e) => setMode(e.target.value)}>
                    {['Cash', 'Bank', 'Qr', 'Card', 'Other'].map((m) => <option key={m} value={m}>{m}</option>)}
                  </select>
                </div>
                <div className="fd">
                  <label>Reference (optional)</label>
                  <input className="input" value={reference} onChange={(e) => setReference(e.target.value)} />
                </div>
                <div className="fd" style={{ flex: 'none' }}>
                  <button
                    className="bt"
                    disabled={(Number(amount) || 0) <= 0 || recordReceipt.isPending}
                    onClick={() => recordReceipt.mutate()}
                  >
                    {recordReceipt.isPending ? 'Recording…' : 'Record receipt'}
                  </button>
                </div>
              </div>
            )}
          </div>
        )}
      </div>
    </AppShell>
  );
}

export default CityLedgerPage;
