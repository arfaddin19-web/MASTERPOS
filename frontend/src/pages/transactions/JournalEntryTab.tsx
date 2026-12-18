import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  addJournalLine,
  createJournalEntry,
  getJournalEntry,
  getNextJournalNumber,
  listAccounts,
  listJournalEntries,
  postJournalEntry,
  updateJournalEntry,
  voidJournalEntry,
} from '../../api/accounting';
import { Banner, BalanceHint, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, formatBsDate, fromBsDate, toBsDate } from '../../lib/nepaliDate';
import { printJournalVoucher } from '../../lib/printJournal';
import { usePrintContext } from '../../lib/printFormat';
import { getTrialBalance } from '../../api/reports';
import type { JournalEntryDto } from '../../api/types';

const STATUS_BADGE: Record<string, string> = { Draft: 'badge-gold', Posted: 'badge-success', Cancelled: 'badge-neutral' };
const BS_MONTH_SHORT = ['Bais', 'Jest', 'AshP', 'Shra', 'Bhad', 'AsHo', 'Kart', 'Mang', 'Pous', 'Magh', 'Falg', 'Chai'];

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

interface NewLine {
  accountId: string;
  debit: string;
  credit: string;
  narration: string;
}

function blankLine(): NewLine {
  return { accountId: '', debit: '', credit: '', narration: '' };
}

/** Direct-entry journal: date, narration and every line are captured on one
 *  compact form, then a single "Save" persists and posts it in one go. There
 *  is no draft/posting two-step — a saved entry is a posted one. */
export function JournalEntryTab() {
  const queryClient = useQueryClient();
  const printCtx = usePrintContext();
  const { banner, fail, succeed, clear } = useBanner();
  const [mode, setMode] = useState<'new' | 'list' | 'view'>('new');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [entryDate, setEntryDate] = useState(todayIso());
  const [bsParts, setBsParts] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [listSearch, setListSearch] = useState('');
  const [lines, setLines] = useState<NewLine[]>([blankLine()]);
  const [voiding, setVoiding] = useState(false);
  // The entry form starts LOCKED — the only way to enable data entry is the
  // explicit "+ New Journal Entry" button (same contract as Purchase etc.).
  const [formLocked, setFormLocked] = useState(true);
  const [editingNumber, setEditingNumber] = useState<string | null>(null);
  const locked = mode !== 'new' || formLocked;

  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });
  const entriesQuery = useQuery({ queryKey: ['journal-entries'], queryFn: () => listJournalEntries() });
  const entryQuery = useQuery({ queryKey: ['journal-entry', selectedId], queryFn: () => getJournalEntry(selectedId!), enabled: !!selectedId });
  const nextNumberQuery = useQuery({
    queryKey: ['journal-entries-next-number'],
    queryFn: () => getNextJournalNumber(),
    enabled: mode === 'new' && !editingId,
    staleTime: 3000,
  });
  const trialBalanceQuery = useQuery({
    queryKey: ['trial-balance', todayIso()],
    queryFn: () => getTrialBalance(todayIso()),
    enabled: mode === 'new',
  });

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['journal-entries'] });
  }

  function resetForm() {
    setEditingId(null);
    setEditingNumber(null);
    setEntryDate(todayIso());
    setBsParts(bsFromIso(todayIso()));
    setNarration('');
    setLines([blankLine()]);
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
    setEntryDate(iso);
    setBsParts(bsFromIso(iso));
  }

  function onBsPatch(patch: Partial<BsParts>) {
    const next = patchBs(bsParts, patch);
    setBsParts(next);
    const iso = fromBsDate(next.year, next.month, next.day);
    if (iso) setEntryDate(iso);
  }

  function loadIntoForm(entry: JournalEntryDto) {
    setEntryDate(entry.entryDate);
    setBsParts(bsFromIso(entry.entryDate));
    setNarration(entry.narration ?? '');
    setLines(
      entry.lines.length
        ? entry.lines.map((l) => ({
            accountId: l.accountId,
            debit: l.debitAmount > 0 ? String(l.debitAmount) : '',
            credit: l.creditAmount > 0 ? String(l.creditAmount) : '',
            narration: l.lineNarration ?? '',
          }))
        : [blankLine()],
    );
  }

  /** Edit loads the posted entry into the form and saves over it in place —
   *  the same JV- number is kept, so correcting a voucher never consumes a
   *  new one. Void is the separate action when you want a reversal instead. */
  function onEditEntry(entry: JournalEntryDto) {
    loadIntoForm(entry);
    setEditingId(entry.id);
    setEditingNumber(entry.journalNumber);
    setSelectedId(null);
    setFormLocked(false);
    setMode('new');
    succeed(`Editing ${entry.journalNumber} — change the lines below and press Update.`);
  }

  async function onVoidEntry(entry: JournalEntryDto) {
    const ok = window.confirm(
      `Void ${entry.journalNumber}?\n\nA reversing entry will be posted automatically so the ledgers stay balanced, and both vouchers stay in the register for audit. Use Edit instead to correct the amounts without a reversal.`,
    );
    if (!ok) return;
    setVoiding(true);
    try {
      await voidJournalEntry(entry.id);
      invalidateList();
      setSelectedId(null);
      setMode('list');
      succeed(`Journal ${entry.journalNumber} voided (reversal posted).`);
    } catch (e) {
      fail(e);
    } finally {
      setVoiding(false);
    }
  }

  function addLine() {
    setLines((prev) => [...prev, blankLine()]);
  }
  function changeLine(idx: number, patch: Partial<NewLine>) {
    setLines((prev) => prev.map((l, i) => (i === idx ? { ...l, ...patch } : l)));
  }
  function removeLine(idx: number) {
    setLines((prev) => (prev.length > 1 ? prev.filter((_, i) => i !== idx) : prev));
  }

  const activeLines = lines.filter((l) => l.accountId);
  const totalDebitLocal = activeLines.reduce((s, l) => s + (Number(l.debit) || 0), 0);
  const totalCreditLocal = activeLines.reduce((s, l) => s + (Number(l.credit) || 0), 0);
  const localBalanced = activeLines.length >= 2 && totalDebitLocal === totalCreditLocal && totalDebitLocal > 0;

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (activeLines.length < 2) throw new Error('Add at least two lines (one debit, one credit).');
      if (totalDebitLocal !== totalCreditLocal || totalDebitLocal === 0)
        throw new Error(`Entry doesn't balance — debit Rs. ${totalDebitLocal.toFixed(2)} vs credit Rs. ${totalCreditLocal.toFixed(2)}.`);
      const payloadLines = activeLines.map((l) => ({
        accountId: l.accountId,
        debitAmount: Number(l.debit) || 0,
        creditAmount: Number(l.credit) || 0,
        lineNarration: l.narration.trim() || null,
      }));
      if (editingId) {
        return updateJournalEntry(editingId, {
          entryDate,
          narration: narration.trim() || null,
          lines: payloadLines,
        });
      }
      const created = await createJournalEntry({ entryDate, narration: narration.trim() || null });
      let current = created;
      for (const l of payloadLines) {
        current = await addJournalLine(current.id, l);
      }
      const posted = await postJournalEntry(current.id);
      return posted;
    },
    onSuccess: (posted) => {
      const wasEditing = editingId !== null;
      invalidateList();
      queryClient.invalidateQueries({ queryKey: ['trial-balance', todayIso()] });
      queryClient.invalidateQueries({ queryKey: ['journal-entries-next-number'] });
      resetLocked();
      if (wasEditing) {
        succeed(`Journal entry ${posted.journalNumber} updated — ${formatRs(posted.totalDebit)}.`);
      } else {
        succeed(`Journal entry ${posted.journalNumber} saved and posted — ${formatRs(posted.totalDebit)}.`);
        printJournalVoucher(posted, { company: printCtx.company, config: printCtx.configFor('Journal') });
      }
    },
    onError: fail,
  });

  const entry = entryQuery.data ?? null;
  const filteredEntries = (entriesQuery.data ?? []).filter((j) => {
    const q = listSearch.trim().toLowerCase();
    if (!q) return true;
    return (
      j.journalNumber.toLowerCase().includes(q)
      || formatDate(j.entryDate).toLowerCase().includes(q)
      || formatRs(j.totalDebit).toLowerCase().includes(q)
      || formatRs(j.totalCredit).toLowerCase().includes(q)
      || j.status.toLowerCase().includes(q)
      || (j.narration ?? '').toLowerCase().includes(q)
    );
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />
      <PageActionBar title="Journal Voucher">
        <div className="chip">{(entriesQuery.data ?? []).length} Journal Entries</div>
        <button
          className={`btn ${mode === 'new' ? 'btn-primary' : 'btn-ghost'}`}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Journal Voucher'}
          onClick={startNew}
        >
          + New Journal Entry
        </button>
        <button className={`btn ${mode !== 'new' ? 'btn-primary' : 'btn-ghost'}`} onClick={() => { setMode('list'); setSelectedId(null); }}>
          View
        </button>
      </PageActionBar>

      {mode === 'new' ? (
          <div className="form-card" style={{ gap: 12 }}>
            <div className="form-card-title">
              {editingId ? 'Edit Journal Entry' : 'New Journal Entry'}
              {locked && (
                <span className="muted" style={{ fontSize: 11, marginLeft: 8 }}>
                  {editingId ? 'locked' : 'locked — press “+ New Journal Entry” to start'}
                </span>
              )}
            </div>

            <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
              <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                Voucher No.
              </span>
              <span className="page-invoice-no">
                {editingId ? editingNumber ?? '…' : nextNumberQuery.data?.journalNumber ?? '…'}
              </span>
            </div>

            <div className="jv-dates">
              <div className="field">
                <label>Date (AD)</label>
                <input className="input" type="date" value={entryDate} disabled={locked} onChange={(e) => onAdDateChange(e.target.value)} />
              </div>
              <div className="field">
                <label>Date (BS)</label>
                <BsDateField parts={bsParts} onPatch={onBsPatch} disabled={locked} />
              </div>
            </div>

            <div className="field jv-narration" style={{ marginBottom: 0 }}>
              <label>Narration</label>
              <input className="input" value={narration} disabled={locked} onChange={(e) => setNarration(e.target.value)} placeholder="What this entry is for" />
            </div>

            <div className="jv-lines">
              <div className="jv-lines-head">
                <span>Account</span>
                <span>Debit</span>
                <span>Credit</span>
                <span>Narration</span>
                <span />
              </div>
              {lines.map((l, idx) => {
                const isTrailing = idx === lines.length - 1;
                const tbRow = (trialBalanceQuery.data?.rows ?? []).find((r) => r.accountId === l.accountId);
                const netBal = tbRow ? tbRow.debit - tbRow.credit : 0;
                return (
                  <div className="pur-row" key={`${idx}`}>
                    <div className="jv-acc">
                      <select className="input" value={l.accountId} disabled={locked} onChange={(e) => changeLine(idx, { accountId: e.target.value })}>
                        <option value="">Select…</option>
                        {(accountsQuery.data ?? []).map((a) => (
                          <option key={a.id} value={a.id}>
                            {a.name}
                          </option>
                        ))}
                      </select>
                      {!!l.accountId && trialBalanceQuery.data && (
                        <BalanceHint balance={{ balanceType: netBal > 0 ? 'Dr' : 'Cr', amount: Math.abs(netBal) }} />
                      )}
                    </div>
                    <input
                      className="input"
                      type="number"
                      step="0.01"
                      min="0"
                      value={l.debit}
                      disabled={locked}
                      placeholder="0.00"
                      onChange={(e) => changeLine(idx, { debit: e.target.value })}
                    />
                    <input
                      className="input"
                      type="number"
                      step="0.01"
                      min="0"
                      value={l.credit}
                      disabled={locked}
                      placeholder="0.00"
                      onChange={(e) => changeLine(idx, { credit: e.target.value })}
                    />
                    <input
                      className="input"
                      value={l.narration}
                      disabled={locked}
                      placeholder="Line note…"
                      onChange={(e) => changeLine(idx, { narration: e.target.value })}
                    />
                    {isTrailing ? (
                      <button className="line-btn add" title="Add line" disabled={locked || !l.accountId} onClick={addLine}>
                        +
                      </button>
                    ) : (
                      <button className="line-btn" title="Remove line" disabled={locked} onClick={() => removeLine(idx)}>
                        ✕
                      </button>
                    )}
                  </div>
                );
              })}
            </div>

            {locked ? (
              <div className="muted" style={{ fontSize: 11 }}>
                Locked — click '+ New Journal Entry' to begin entry.
              </div>
            ) : (
              <div className="muted" style={{ fontSize: 11 }}>
                One account per line — fill the Debit or Credit amount, tap + to add another line.
              </div>
            )}

            <div className="jv-totals">
              <span>
                Total Debit : <b className="tabular">{formatRs(totalDebitLocal)}</b>
              </span>
              <span className="jv-totals-bar">|</span>
              <span>
                Total Credit :{' '}
                <b
                  className="tabular"
                  style={{ color: totalDebitLocal === totalCreditLocal && totalDebitLocal > 0 ? 'var(--success)' : activeLines.length > 0 ? 'var(--danger)' : 'var(--text)' }}
                >
                  {formatRs(totalCreditLocal)}
                </b>
              </span>
            </div>
            {activeLines.length > 0 && totalDebitLocal !== totalCreditLocal && (
              <div className="error-text">Debits and credits must match before you can save.</div>
            )}

            <div className="jv-actions">
              <button
                className="btn"
                style={{ justifyContent: 'center', padding: '10px' }}
                disabled={locked || saveMutation.isPending}
                onClick={resetForm}
              >
                Reset
              </button>
              <button
                className="btn btn-primary"
                style={{ justifyContent: 'center', padding: '10px' }}
                disabled={saveMutation.isPending || locked || !localBalanced}
                onClick={() => saveMutation.mutate()}
              >
                {saveMutation.isPending ? <span className="spinner" /> : editingId ? 'Update' : 'Save'}
              </button>
            </div>
          </div>
      ) : mode === 'list' ? (
        <div className="doc-form">
          <div className="form-head">
            <div className="form-card-title">Journal Entries</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input placeholder="Search by journal no., date, narration, amount or status…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table table-head-bordered">
              <thead>
                <tr>
                  <th>Journal #</th>
                  <th>Date</th>
                  <th>Narration</th>
                  <th style={{ textAlign: 'right' }}>Debit</th>
                  <th style={{ textAlign: 'right' }}>Credit</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filteredEntries.map((j) => (
                  <tr
                    key={j.id}
                    className="row-clickable"
                    onClick={() => {
                      setSelectedId(j.id);
                      setMode('view');
                    }}
                  >
                    <td style={{ color: 'var(--text)' }}>{j.journalNumber}</td>
                    <td>{formatDate(j.entryDate)}</td>
                    <td>{j.narration ?? '—'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(j.totalDebit)}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(j.totalCredit)}</td>
                    <td><span className={`badge ${STATUS_BADGE[j.status]}`}>{j.status}</span></td>
                  </tr>
                ))}
                {filteredEntries.length === 0 && (
                  <tr>
                    <td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No journal entries match your search.' : 'No journal entries yet.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      ) : mode === 'view' && entry ? (
          <div className="doc-form" style={{ gap: 20 }}>
            <div className="form-head">
              <div className="form-card-title">
                {entry.journalNumber} <span className={`badge ${STATUS_BADGE[entry.status]}`} style={{ marginLeft: 8 }}>{entry.status}</span>
              </div>
              <div className="form-head-actions">
                <button className="btn" style={{ padding: '6px 12px', fontSize: 12.5 }} onClick={() => printJournalVoucher(entry, { company: printCtx.company, config: printCtx.configFor('Journal') })}>
                  Print
                </button>
                <button className="btn" style={{ padding: '6px 12px', fontSize: 12.5 }} disabled={voiding} onClick={() => onVoidEntry(entry)}>
                  {voiding ? <span className="spinner" /> : 'Void'}
                </button>
                <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 12.5 }} onClick={() => onEditEntry(entry)}>
                  Edit
                </button>
                <button className="close-x" onClick={() => { setSelectedId(null); setMode('list'); }}>
                  ✕
                </button>
              </div>
            </div>
            <div className="page-sub">
              {formatDate(entry.entryDate)} · {formatBsDate(entry.entryDate)} {entry.narration ? `· ${entry.narration}` : ''}
            </div>

            <div className="scroll-x">
              <table className="doc-lines-table table-head-bordered">
                <thead>
                  <tr>
                    <th>Account</th>
                    <th style={{ textAlign: 'right' }}>Debit</th>
                    <th style={{ textAlign: 'right' }}>Credit</th>
                    <th>Narration</th>
                  </tr>
                </thead>
                <tbody>
                  {entry.lines.map((l) => (
                    <tr key={l.id}>
                      <td style={{ color: 'var(--text)' }}>{l.accountName}</td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {l.debitAmount > 0 ? formatRs(l.debitAmount) : '—'}
                      </td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {l.creditAmount > 0 ? formatRs(l.creditAmount) : '—'}
                      </td>
                      <td>{l.lineNarration ?? '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div className="jv-totals" style={{ borderTop: '1px solid var(--border-soft)', paddingTop: 10 }}>
              <span>
                Total Debit : <b className="tabular">{formatRs(entry.totalDebit)}</b>
              </span>
              <span className="jv-totals-bar">|</span>
              <span>
                Total Credit : <b className="tabular">{formatRs(entry.totalCredit)}</b>
              </span>
            </div>
          </div>
      ) : (
        <div className="card">
          <div className="empty-state" style={{ padding: 30 }}>Pick a journal entry from View list.</div>
        </div>
      )}
    </div>
  );
}
