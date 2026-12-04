import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createContra, listAccounts, listContras } from '../../api/accounting';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import type { ChartOfAccountDto } from '../../api/types';

/**
 * Contra vouchers (Tally's F6): money moving between two of the company's
 * OWN ledgers — Cash to Bank, Bank to eSewa, Cheques in Hand to Bank — with
 * no income, expense or party account touched anywhere.
 *
 * The ledger pickers are deliberately restricted to the "money" ledgers: the
 * Cash ledger, everything under Bank, and Cheques in Hand. That restriction
 * IS the definition of a contra — let people point it at Sundry Debtors or
 * Rent and they would file an expense as a transfer. Layout mirrors the
 * Payment/Receipt screen: recent vouchers on the left, the form on the right.
 */
function moneyLedgerOptions(accounts: ChartOfAccountDto[] | undefined): { value: string; label: string }[] {
  const all = accounts ?? [];
  const isAsset = (a: ChartOfAccountDto) => a.accountType === 'Asset';
  const roots = all.filter((a) => isAsset(a) && /^(cash|bank|cheques in hand)$/i.test(a.name.trim()));

  const leaves: ChartOfAccountDto[] = [];
  const walk = (parentId: string) => {
    for (const child of all.filter((x) => x.parentAccountId === parentId)) {
      if (child.isGroup) walk(child.id);
      else if (isAsset(child)) leaves.push(child);
    }
  };
  for (const root of roots) {
    if (root.isGroup) walk(root.id);
    else leaves.push(root);
  }
  return leaves.map((a) => ({ value: a.id, label: a.name }));
}

export function ContraTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [date, setDate] = useState(todayIso());
  const [fromId, setFromId] = useState('');
  const [toId, setToId] = useState('');
  const [amount, setAmount] = useState('');
  const [narration, setNarration] = useState('');

  const accountsQuery = useQuery({ queryKey: ['accounts'], queryFn: listAccounts });
  const contrasQuery = useQuery({ queryKey: ['contras'], queryFn: () => listContras(50) });
  const options = useMemo(() => moneyLedgerOptions(accountsQuery.data), [accountsQuery.data]);

  const amt = Number(amount);
  const amountOk = amt > 0;
  const distinct = !!fromId && !!toId && fromId !== toId;
  const canSave = distinct && amountOk;

  const createMutation = useMutation({
    mutationFn: () =>
      createContra({ date, fromAccountId: fromId, toAccountId: toId, amount: amt, narration: narration.trim() || null }),
    onSuccess: (created) => {
      queryClient.invalidateQueries({ queryKey: ['contras'] });
      queryClient.invalidateQueries({ queryKey: ['journal'] });
      setAmount('');
      setNarration('');
      succeed(`Contra ${created.journalNumber} posted — Rs. ${formatRs(created.amount)} (${created.fromAccountName} → ${created.toAccountName}).`);
    },
    onError: fail,
  });

  function swap() {
    setFromId(toId);
    setToId(fromId);
  }

  function reset() {
    setDate(todayIso());
    setFromId('');
    setToId('');
    setAmount('');
    setNarration('');
  }

  const recent = contrasQuery.data ?? [];

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />
      <PageActionBar title="Contra">
        <div className="chip">{recent.length} Contra Vouchers</div>
      </PageActionBar>

      <div className="pay-split">
        {/* ── left: recent contra vouchers ─────────────────────────── */}
        <div className="doc-form pay-list">
          <div className="form-head">
            <div className="form-card-title">Contra Vouchers</div>
          </div>
          <div className="scroll-x sticky-head">
            <table className="doc-lines-table table-head-bordered">
              <thead>
                <tr>
                  <th>Date</th>
                  <th>Voucher #</th>
                  <th>Transfer</th>
                  <th>Narration</th>
                  <th style={{ textAlign: 'right' }}>Amount</th>
                </tr>
              </thead>
              <tbody>
                {recent.map((c) => (
                  <tr key={c.journalEntryId}>
                    <td>{formatDate(c.date)}</td>
                    <td style={{ color: 'var(--text)' }}>{c.journalNumber}</td>
                    <td style={{ color: 'var(--text)' }}>
                      {c.fromAccountName} <span style={{ color: 'var(--text-faint)' }}>→</span> {c.toAccountName}
                    </td>
                    <td className="muted">{c.narration ?? '—'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(c.amount)}</td>
                  </tr>
                ))}
                {recent.length === 0 && (
                  <tr>
                    <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      No contra vouchers yet — a contra moves money between Cash and Bank without touching income or expense.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>

        {/* ── right: the entry form ─────────────────────────────────── */}
        <div className="pay-side">
          <div className="form-card compact narrow-form" style={{ gap: 8, width: '100%', maxWidth: 540 }}>
            <div className="form-card-title">New Contra</div>

            <div className="field">
              <label>Date</label>
              <input className="input" type="date" value={date} onChange={(e) => setDate(e.target.value || date)} />
            </div>

            <div className="field">
              <label>From (paid out of)</label>
              <select className="input" value={fromId} onChange={(e) => setFromId(e.target.value)}>
                <option value="">Select ledger…</option>
                {options.map((o) => (
                  <option key={o.value} value={o.value} disabled={o.value === toId}>
                    {o.label}
                  </option>
                ))}
              </select>
            </div>

            <div style={{ display: 'flex', justifyContent: 'center' }}>
              <button type="button" className="btn" style={{ padding: '4px 12px', fontSize: 13 }} disabled={!fromId && !toId} onClick={swap} title="Swap the paying and receiving ledgers">
                ⇅ Swap
              </button>
            </div>

            <div className="field">
              <label>To (received into)</label>
              <select className="input" value={toId} onChange={(e) => setToId(e.target.value)}>
                <option value="">Select ledger…</option>
                {options.map((o) => (
                  <option key={o.value} value={o.value} disabled={o.value === fromId}>
                    {o.label}
                  </option>
                ))}
              </select>
            </div>

            <div className="field">
              <label>Amount</label>
              <input className="input" type="number" step="0.01" min="0" value={amount} onChange={(e) => setAmount(e.target.value)} />
            </div>

            <div className="field" style={{ marginBottom: 0 }}>
              <label>Narration</label>
              <input className="input" value={narration} onChange={(e) => setNarration(e.target.value)} placeholder="e.g. deposited to Siddartha" />
            </div>

            <div className="muted" style={{ fontSize: 11 }}>
              A contra posts Dr the receiving ledger / Cr the paying one — cash, bank and cheque ledgers only, never
              income, expense or a party.
            </div>

            <div className="jv-actions">
              <button className="btn" style={{ justifyContent: 'center', padding: 10 }} onClick={reset}>
                Reset
              </button>
              <button
                className="btn btn-primary"
                style={{ justifyContent: 'center', padding: 10 }}
                disabled={!canSave || createMutation.isPending}
                onClick={() => createMutation.mutate()}
              >
                {createMutation.isPending ? <span className="spinner" /> : 'Save'}
              </button>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
