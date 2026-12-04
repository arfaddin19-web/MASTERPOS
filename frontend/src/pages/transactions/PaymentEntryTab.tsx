import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listParties } from '../../api/masters';
import { createPartyPayment, getNextPartyPaymentNumber, listAccounts, listPartyPayments, voidPartyPayment } from '../../api/accounting';
import { Banner, BalanceHint, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, formatBsDate, fromBsDate, toBsDate } from '../../lib/nepaliDate';
import { printPaymentReceiptVoucher } from '../../lib/printPayment';
import { usePrintContext } from '../../lib/printFormat';
import { bankAccountOptions, effectivePaymentMode, PURCHASE_RECORD_PAYMENT_MODES } from '../../lib/paymentModes';
import { getPartyCurrentBalance } from '../../api/reports';
import type { PartyPaymentDto } from '../../api/types';

const BS_MONTH_SHORT = ['Bais', 'Jest', 'AshP', 'Shra', 'Bhad', 'AsHo', 'Kart', 'Mang', 'Pous', 'Magh', 'Falg', 'Chai'];

/** Voucher numbers are 'PV-12' / 'RV-12' — the digits are the per-direction
 *  serial issued by the backend, so a text sort would put PV-10 before PV-9. */
function voucherSerial(voucherNumber: string): number {
  const n = Number(voucherNumber.replace(/^\s*[A-Za-z]+-/, ''));
  return Number.isFinite(n) ? n : 0;
}

function isChequeMode(mode: string) {
  return mode === 'Cheque' || mode === 'Pdc';
}

interface BsParts {
  year: number;
  month: number;
  day: number;
}

function bsFromIso(iso: string): BsParts {
  const b = toBsDate(iso);
  return { year: b.year, month: b.month, day: b.day };
}

function fmtBs(p: BsParts): string {
  return `${p.year}/${String(p.month).padStart(2, '0')}/${String(p.day).padStart(2, '0')}`;
}

function patchBs(prev: BsParts, patch: Partial<BsParts>): BsParts {
  const year = patch.year ?? prev.year;
  const month = patch.month ?? prev.month;
  let day = patch.day ?? prev.day;
  const maxDay = bsDaysInMonth(year, month);
  if (day > maxDay) day = maxDay;
  return { year, month, day };
}

function BsDateField({ parts, onPatch, disabled }: { parts: BsParts; onPatch: (p: Partial<BsParts>) => void; disabled?: boolean }) {
  const [open, setOpen] = useState(false);
  const wrap = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => {
      if (wrap.current && !wrap.current.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [open]);

  const years = bsYears();
  const days = Array.from({ length: bsDaysInMonth(parts.year, parts.month) }, (_, i) => i + 1);

  return (
    <div className="bs-field" ref={wrap}>
      <button type="button" className="input bs-btn" disabled={disabled} onClick={() => setOpen((o) => !o)}>
        <span>{fmtBs(parts)}</span>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden>
          <rect x="3" y="4" width="18" height="17" rx="2" />
          <path d="M16 2v4M8 2v4M3 10h18" />
        </svg>
      </button>
      {open && !disabled && (
        <div className="bs-popper">
          <select className="input" value={parts.year} onChange={(e) => onPatch({ year: Number(e.target.value) })}>
            {years.map((y) => (
              <option key={y} value={y}>
                {y}
              </option>
            ))}
          </select>
          <select className="input" value={parts.month} onChange={(e) => onPatch({ month: Number(e.target.value) })}>
            {BS_MONTH_SHORT.map((name, i) => (
              <option key={i} value={i + 1}>
                {name}
              </option>
            ))}
          </select>
          <select className="input" value={parts.day} onChange={(e) => onPatch({ day: Number(e.target.value) })}>
            {days.map((d) => (
              <option key={d} value={d}>
                {d}
              </option>
            ))}
          </select>
        </div>
      )}
    </div>
  );
}

/** Payment/Receipt entries: money settling a party's balance. Each entry is
 *  saved, posted (party ledger + cash/bank books in one stroke) and printed.
 *  Edits reverse the original voucher and open a corrected copy — there is
 *  no silent amendment once money has moved. */
export function PaymentEntryTab() {
  const queryClient = useQueryClient();
  const printCtx = usePrintContext();
  const { banner, fail, succeed, clear } = useBanner();
  const [mode, setMode] = useState<'new' | 'view'>('new');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [partyId, setPartyId] = useState('');
  const [direction, setDirection] = useState<'Paid' | 'Received'>('Paid');
  const [amount, setAmount] = useState('');
  const [paymentMode, setPaymentMode] = useState('Cash');
  const [payPdc, setPayPdc] = useState(false);
  const [payBankAccountId, setPayBankAccountId] = useState('');
  const [chequeBank, setChequeBank] = useState('');
  const [chequeNumber, setChequeNumber] = useState('');
  const [chequeDate, setChequeDate] = useState('');
  const [paymentDate, setPaymentDate] = useState(todayIso());
  const [bsParts, setBsParts] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [listSearch, setListSearch] = useState('');
  // Small All / Paid Out / Received In toggle above the list, so the user can
  // look at one category or both without leaving the page.
  const [dirFilter, setDirFilter] = useState<'All' | 'Paid' | 'Received'>('All');
  const [voiding, setVoiding] = useState(false);
  // The entry form starts LOCKED — the only way to enable data entry is the
  // explicit "+ New Payment/Receipt Voucher" button (same contract as
  // Purchase, Opening Stock, etc.).
  const [formLocked, setFormLocked] = useState(true);
  const locked = mode !== 'new' || formLocked;

  const partiesQuery = useQuery({ queryKey: ['parties-all'], queryFn: () => listParties({ activeOnly: true }) });
  const paymentsQuery = useQuery({ queryKey: ['party-payments'], queryFn: () => listPartyPayments() });
  const accountsQuery = useQuery({ queryKey: ['accounts'], queryFn: listAccounts });
  // PV- for paid-out, RV- for received-in — refetched when the direction
  // toggles so the shown number always matches what a save would claim.
  const nextNumberQuery = useQuery({
    queryKey: ['party-payments-next-number', direction],
    queryFn: () => getNextPartyPaymentNumber(direction),
    enabled: mode === 'new',
    staleTime: 3000,
  });
  const partyBalanceQuery = useQuery({
    queryKey: ['party-current-balance', partyId],
    queryFn: () => getPartyCurrentBalance(partyId),
    enabled: !!partyId && mode === 'new',
  });

  function resetForm() {
    setPartyId('');
    setDirection('Paid');
    setAmount('');
    setPaymentMode('Cash');
    setPayPdc(false);
    setPayBankAccountId('');
    setChequeBank('');
    setChequeNumber('');
    setChequeDate('');
    setPaymentDate(todayIso());
    setBsParts(bsFromIso(todayIso()));
    setNarration('');
  }

  /** Opens the form for data entry — the only way past the initial lock. */
  function startNew() {
    resetForm();
    setFormLocked(false);
    setSelectedId(null);
    setMode('new');
  }

  /** Returns to a fresh new-entry form that stays LOCKED, so data entry only
   *  opens via the explicit "New" button. Used after a save and when the
   *  list closes. */
  function resetLocked() {
    resetForm();
    setFormLocked(true);
    setSelectedId(null);
    setMode('new');
  }

  function onAdDateChange(iso: string) {
    if (!iso) return;
    setPaymentDate(iso);
    setBsParts(bsFromIso(iso));
  }

  function onBsPatch(patch: Partial<BsParts>) {
    const next = patchBs(bsParts, patch);
    setBsParts(next);
    const iso = fromBsDate(next.year, next.month, next.day);
    if (iso) setPaymentDate(iso);
  }

  const createMutation = useMutation({
    mutationFn: () => {
      if (!partyId) throw new Error('Select a party.');
      const amt = Number(amount);
      if (!amt || amt <= 0) throw new Error('Enter a positive amount.');
      const mode = effectivePaymentMode(paymentMode, payPdc);
      const cheque = mode === 'Cheque' || mode === 'Pdc'
        ? (() => {
            if (!(chequeBank.trim() && chequeNumber.trim() && chequeDate))
              throw new Error('Complete bank name, cheque number and cheque date.');
            return { chequeBankName: chequeBank.trim(), chequeNumber: chequeNumber.trim(), chequeDate };
          })()
        : undefined;
      let bankAccountId: string | null = null;
      if (mode === 'BankTransfer') {
        if (!payBankAccountId) throw new Error('Select the bank account this payment came from.');
        bankAccountId = payBankAccountId;
      }
      return createPartyPayment({
        partyId,
        direction,
        amount: amt,
        paymentMode: mode,
        paymentDate,
        narration: narration.trim() || null,
        ...cheque,
        bankAccountId,
      });
    },
    onSuccess: (created) => {
      queryClient.invalidateQueries({ queryKey: ['party-payments'] });
      queryClient.invalidateQueries({ queryKey: ['party-current-balance', partyId] });
      queryClient.invalidateQueries({ queryKey: ['party-payments-next-number'] });
      resetLocked();
      succeed(`${created.direction === 'Paid' ? 'Payment' : 'Receipt'} ${created.voucherNumber} recorded — Rs. ${formatRs(created.amount)}.`);
      printPaymentReceiptVoucher(created, { company: printCtx.company, config: printCtx.configFor('Payment') });
    },
    onError: fail,
  });

  async function onEditEntry(entry: PartyPaymentDto) {
    const ok = window.confirm(
      `Edit ${entry.voucherNumber}?\n\nThis voucher is already recorded, so editing it means the original will be cancelled and a reversing entry will be posted automatically to keep the ledgers balanced. After that, you can save a corrected voucher.\n\nContinue with Edit?`,
    );
    if (!ok) return;
    setVoiding(true);
    try {
      const voided = await voidPartyPayment(entry.id);
      queryClient.invalidateQueries({ queryKey: ['party-payments'] });
      setPartyId(entry.partyId);
      setDirection(entry.direction);
      setAmount(String(entry.amount));
      setPaymentMode(entry.paymentMode === 'Pdc' ? 'Cheque' : entry.paymentMode);
      setPayPdc(entry.paymentMode === 'Pdc');
      setPayBankAccountId('');
      setChequeBank(entry.chequeBankName ?? '');
      setChequeNumber(entry.chequeNumber ?? '');
      setChequeDate(entry.chequeDate ?? '');
      setPaymentDate(entry.paymentDate);
      setBsParts(bsFromIso(entry.paymentDate));
      setNarration(entry.narration ?? '');
      setSelectedId(null);
      setFormLocked(false);
      setMode('new');
      succeed(
        `Original ${voided.direction === 'Paid' ? 'payment' : 'receipt'} reversed (reversal posted). Correct the details below and Save.`,
      );
    } catch (e) {
      fail(e);
    } finally {
      setVoiding(false);
    }
  }

  const amt = Number(amount);
  const amountOk = amt > 0;
  const effectiveMode = effectivePaymentMode(paymentMode, payPdc);
  const chequeOk = (effectiveMode !== 'Cheque' && effectiveMode !== 'Pdc') || !!(chequeBank.trim() && chequeNumber.trim() && chequeDate);
  const bankOk = effectiveMode !== 'BankTransfer' || !!payBankAccountId;
  const canSave = !!partyId && amountOk && chequeOk && bankOk;

  const selected = selectedId ? (paymentsQuery.data ?? []).find((p) => p.id === selectedId) ?? null : null;
  const filteredPayments = (paymentsQuery.data ?? []).filter((p) => {
    if (dirFilter !== 'All' && p.direction !== dirFilter) return false;
    const q = listSearch.trim().toLowerCase();
    if (!q) return true;
    return (
      p.voucherNumber.toLowerCase().includes(q)
      || p.partyName.toLowerCase().includes(q)
      || p.paymentMode.toLowerCase().includes(q)
      || p.direction.toLowerCase().includes(q)
      || formatDate(p.paymentDate).toLowerCase().includes(q)
      || formatRs(p.amount).toLowerCase().includes(q)
      || (p.narration ?? '').toLowerCase().includes(q)
    );
  });

  // Newest first — the API returns rows in an arbitrary/alphabetical order, so
  // the list sorts by date, then by the voucher's serial (PV-9 < PV-10 must
  // compare as numbers, not as text).
  const sortedPayments = [...filteredPayments].sort((a, b) => {
    if (a.paymentDate !== b.paymentDate) return a.paymentDate < b.paymentDate ? 1 : -1;
    return voucherSerial(b.voucherNumber) - voucherSerial(a.voucherNumber);
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />
      <PageActionBar title="Payment/Receipt Voucher">
        <div className="chip">
          {dirFilter === 'All' && !listSearch.trim()
            ? `${(paymentsQuery.data ?? []).length} Payment/Receipt Vouchers`
            : `${filteredPayments.length} of ${(paymentsQuery.data ?? []).length} Payment/Receipt Vouchers`}
        </div>
        <button
          className={`btn ${mode === 'new' ? 'btn-primary' : 'btn-ghost'}`}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Payment/Receipt Voucher'}
          onClick={startNew}
        >
          + New Payment/Receipt Voucher
        </button>
      </PageActionBar>

      <div className="pay-split">
        <div className="doc-form pay-list">
          <div className="form-head">
            <div className="form-card-title">Payment/Receipt Vouchers</div>
            <div className="type-seg">
              <button className={`type-seg-btn${dirFilter === 'All' ? ' on' : ''}`} onClick={() => setDirFilter('All')}>
                All
              </button>
              <button className={`type-seg-btn${dirFilter === 'Paid' ? ' on' : ''}`} onClick={() => setDirFilter('Paid')}>
                Paid Out
              </button>
              <button className={`type-seg-btn${dirFilter === 'Received' ? ' on' : ''}`} onClick={() => setDirFilter('Received')}>
                Received In
              </button>
            </div>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input placeholder="Search by voucher no., party, date, amount, mode or narration…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
          </div>
          <div className="scroll-x sticky-head">
            <table className="doc-lines-table table-head-bordered">
              <thead>
                <tr>
                  <th>Voucher #</th>
                  <th>Date</th>
                  <th>Party</th>
                  <th>Direction</th>
                  <th>Mode</th>
                  <th style={{ textAlign: 'right' }}>Amount</th>
                </tr>
              </thead>
              <tbody>
                {sortedPayments.map((p) => (
                  <tr
                    key={p.id}
                    className="row-clickable"
                    onClick={() => {
                      setSelectedId(p.id);
                      setMode('view');
                    }}
                  >
                    <td style={{ color: 'var(--text)' }}>{p.voucherNumber}</td>
                    <td>{formatDate(p.paymentDate)}</td>
                    <td style={{ color: 'var(--text)' }}>{p.partyName}</td>
                    <td>
                      <span className={`badge ${p.direction === 'Received' ? 'badge-success' : 'badge-gold'}`}>
                        {p.direction === 'Paid' ? 'Paid Out' : 'Received In'}
                      </span>
                    </td>
                    <td>{p.paymentMode}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(p.amount)}</td>
                  </tr>
                ))}
                {sortedPayments.length === 0 && (
                  <tr>
                    <td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch
                        ? 'No payment/receipt vouchers match your search.'
                        : dirFilter === 'All'
                          ? 'No payment/receipt vouchers yet.'
                          : `No ${dirFilter === 'Paid' ? 'paid-out' : 'received-in'} vouchers yet.`}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>

        <div className="pay-side">
      {mode !== 'view' || !selected ? (
          <div className="form-card compact narrow-form" style={{ gap: 8, width: '100%', maxWidth: 540 }}>
            <div className="form-card-title">
              New Payment/Receipt Voucher
              {locked && (
                <span className="muted" style={{ fontSize: 11, marginLeft: 8 }}>
                  locked
                </span>
              )}
            </div>

            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                Voucher No.
              </span>
              <span className="page-invoice-no">{nextNumberQuery.data?.voucherNumber ?? '…'}</span>
            </div>

            <div className="jv-dates">
              <div className="field">
                <label>Date (AD)</label>
                <input className="input" type="date" value={paymentDate} disabled={locked} onChange={(e) => onAdDateChange(e.target.value)} />
              </div>
              <div className="field">
                <label>Date (BS)</label>
                <BsDateField parts={bsParts} onPatch={onBsPatch} disabled={locked} />
              </div>
            </div>

            <div className="field">
              <label>Direction</label>
              <div className="type-seg">
                <button className={`type-seg-btn${direction === 'Paid' ? ' on' : ''}`} disabled={locked} onClick={() => setDirection('Paid')}>
                  Paid Out
                </button>
                <button className={`type-seg-btn${direction === 'Received' ? ' on' : ''}`} disabled={locked} onClick={() => setDirection('Received')}>
                  Received In
                </button>
              </div>
            </div>

            <div className="field">
              <label>Party</label>
              <select className="input" value={partyId} disabled={locked} onChange={(e) => setPartyId(e.target.value)}>
                <option value="">Select…</option>
                {(partiesQuery.data ?? []).map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name}
                  </option>
                ))}
              </select>
              {partyBalanceQuery.data && <BalanceHint balance={partyBalanceQuery.data} />}
            </div>

            <div className="frow">
              <div className="field">
                <label>Amount</label>
                <input className="input" type="number" step="0.01" value={amount} disabled={locked} onChange={(e) => setAmount(e.target.value)} />
              </div>
              <div className="field">
                <label>Payment Mode</label>
                <select className="input" value={paymentMode} disabled={locked} onChange={(e) => setPaymentMode(e.target.value)}>
                  {PURCHASE_RECORD_PAYMENT_MODES.map((m) => (
                    <option key={m.value} value={m.value}>
                      {m.label}
                    </option>
                  ))}
                </select>
              </div>
            </div>

            {paymentMode === 'Cheque' && (
              <>
                <div className="field">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input type="checkbox" checked={payPdc} disabled={locked} onChange={(e) => setPayPdc(e.target.checked)} />
                    Post-dated (PDC)
                  </label>
                </div>
                <div className="field">
                  <label>{payPdc ? 'Cheque Date (future)' : 'Cheque Date'}</label>
                  <input className="input" type="date" value={chequeDate} disabled={locked} onChange={(e) => setChequeDate(e.target.value)} />
                </div>
                <div className="frow">
                  <div className="field">
                    <label>Bank Name</label>
                    <input className="input" value={chequeBank} disabled={locked} onChange={(e) => setChequeBank(e.target.value)} placeholder="e.g. Nabil Bank" />
                  </div>
                  <div className="field">
                    <label>Cheque Number</label>
                    <input className="input" value={chequeNumber} disabled={locked} onChange={(e) => setChequeNumber(e.target.value)} />
                  </div>
                </div>
              </>
            )}

            {paymentMode === 'BankTransfer' && (
              <div className="field">
                <label>Bank Account</label>
                <select className="input" value={payBankAccountId} disabled={locked} onChange={(e) => setPayBankAccountId(e.target.value)}>
                  <option value="">Select bank.</option>
                  {bankAccountOptions(accountsQuery.data).map((b) => (
                    <option key={b.value} value={b.value}>
                      {b.label}
                    </option>
                  ))}
                </select>
              </div>
            )}

            <div className="field" style={{ marginBottom: 0 }}>
              <label>Narration</label>
              <input className="input" value={narration} disabled={locked} onChange={(e) => setNarration(e.target.value)} />
            </div>

            {locked ? (
              <div className="muted" style={{ fontSize: 11 }}>
                Locked — click '+ New Payment/Receipt Voucher' to begin entry.
              </div>
            ) : (
              <div className="muted" style={{ fontSize: 11 }}>
                Paid-out vouchers start with PV-, received-in with RV-. Saves post to the party ledger and cash/bank books, then prints.
              </div>
            )}

            <div className="jv-actions">
              <button className="btn" style={{ justifyContent: 'center', padding: '10px' }} disabled={locked} onClick={resetForm}>
                Reset
              </button>
              <button
                className="btn btn-primary"
                style={{ justifyContent: 'center', padding: '10px' }}
                disabled={locked || createMutation.isPending || !canSave}
                onClick={() => createMutation.mutate()}
              >
                {createMutation.isPending ? <span className="spinner" /> : 'Save'}
              </button>
            </div>
          </div>
      ) : (
          <div className="doc-form" style={{ gap: 20 }}>
            <div className="form-head">
              <div className="form-card-title">
                {selected.voucherNumber}{' '}
                <span className={`badge ${selected.direction === 'Received' ? 'badge-success' : 'badge-gold'}`}>
                  {selected.direction === 'Paid' ? 'Paid Out' : 'Received In'}
                </span>
              </div>
              <div className="form-head-actions">
                <button className="btn" style={{ padding: '6px 12px', fontSize: 12.5 }} onClick={() => printPaymentReceiptVoucher(selected, { company: printCtx.company, config: printCtx.configFor('Payment') })}>
                  Print
                </button>
                <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 12.5 }} disabled={voiding} onClick={() => onEditEntry(selected)}>
                  {voiding ? <span className="spinner" /> : 'Edit'}
                </button>
                <button className="close-x" title="Back to entry" onClick={() => { setSelectedId(null); setMode('new'); }}>
                  ✕
                </button>
              </div>
            </div>
            <div className="page-sub">
              {formatDate(selected.paymentDate)} · {formatBsDate(selected.paymentDate)} · {selected.paymentMode}
              {selected.narration ? ` · ${selected.narration}` : ''}
            </div>

            <div className="scroll-x">
              <table className="doc-lines-table view-lines table-head-bordered">
                <thead>
                  <tr>
                    <th>Field</th>
                    <th>Value</th>
                  </tr>
                </thead>
                <tbody>
                  <tr>
                    <td>Voucher #</td>
                    <td style={{ color: 'var(--text)' }}>{selected.voucherNumber}</td>
                  </tr>
                  <tr>
                    <td>Date (A.D.)</td>
                    <td>{formatDate(selected.paymentDate)}</td>
                  </tr>
                  <tr>
                    <td>Date (B.S.)</td>
                    <td>{formatBsDate(selected.paymentDate)}</td>
                  </tr>
                  <tr>
                    <td>Party</td>
                    <td>{selected.partyName}</td>
                  </tr>
                  <tr>
                    <td>Direction</td>
                    <td>{selected.direction === 'Paid' ? 'Paid Out' : 'Received In'}</td>
                  </tr>
                  <tr>
                    <td>Payment Mode</td>
                    <td>{selected.paymentMode}</td>
                  </tr>
                  <tr>
                    <td>Amount</td>
                    <td className="tabular" style={{ color: 'var(--text)', fontWeight: 700 }}>
                      Rs. {formatRs(selected.amount)}
                    </td>
                  </tr>
                  {isChequeMode(selected.paymentMode) && (
                    <tr>
                      <td>Cheque</td>
                      <td>{selected.chequeBankName} · #{selected.chequeNumber} · {selected.chequeDate ?? '—'}</td>
                    </tr>
                  )}
                  {selected.referenceType && (
                    <tr>
                      <td>Against</td>
                      <td>{selected.referenceType}</td>
                    </tr>
                  )}
                  <tr>
                    <td>Narration</td>
                    <td>{selected.narration?.trim() ? selected.narration : '—'}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
      )}
        </div>
      </div>
    </div>
  );
}
