import { useEffect, useMemo, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listParties } from '../../api/masters';
import {
  createOpeningBalanceVoucher,
  deleteOpeningBalanceVoucher,
  getOpeningBalanceVoucher,
  getNextOpeningBalanceNumber,
  listAccounts,
  listOpeningBalanceVouchers,
} from '../../api/accounting';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, formatBsDate, fromBsDate, toBsDate } from '../../lib/nepaliDate';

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

/** One voucher line: a party OR a chart account, with the opening amount on
 *  exactly one side (Debit = they owe us / Credit = we owe them). `target`
 *  is "P:<id>" or "A:<id>" so one picker can carry both lists. */
interface NewLine {
  target: string;
  debit: string;
  credit: string;
}

function blankLine(): NewLine {
  return { target: '', debit: '', credit: '' };
}

type TargetKind = 'Party' | 'Account' | 'Both';

interface ComboOption {
  value: string;
  label: string;
  kind: string;
}

/** Typable dropdown: focus to open, type to filter, click to pick. Used for
 *  the line targets so a long party/account list is a few keystrokes away
 *  instead of a scroll. */
function ComboSelect({
  options,
  value,
  onChange,
  placeholder,
  disabled,
}: {
  options: ComboOption[];
  value: string;
  onChange: (v: string) => void;
  placeholder?: string;
  disabled?: boolean;
}) {
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [active, setActive] = useState(0);
  const wrap = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => {
      if (wrap.current && !wrap.current.contains(e.target as Node)) {
        setOpen(false);
        setQuery('');
      }
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [open]);

  const selected = options.find((o) => o.value === value);
  const q = query.trim().toLowerCase();
  const filtered = q ? options.filter((o) => o.label.toLowerCase().includes(q)) : options;
  // Keep the current selection listable even when a filter or the
  // Party/Account/Both toggle would otherwise hide it.
  const list = selected && !filtered.some((o) => o.value === selected.value) ? [selected, ...filtered] : filtered;
  const activeIdx = list.length > 0 ? Math.min(active, list.length - 1) : -1;

  // Keep the highlighted row in view while arrowing through a long list.
  useEffect(() => {
    if (!open || activeIdx < 0) return;
    const el = wrap.current?.querySelectorAll('.combo-item')[activeIdx];
    el?.scrollIntoView({ block: 'nearest' });
  }, [open, activeIdx]);

  return (
    <div className="combo" ref={wrap}>
      <input
        className="input"
        disabled={disabled}
        value={open ? query : (selected?.label ?? '')}
        placeholder={placeholder ?? 'Select…'}
        onChange={(e) => {
          setQuery(e.target.value);
          setActive(0);
          if (!open) setOpen(true);
        }}
        // mousedown opens for mouse/touch (fires before focus, and reaches
        // React even where synthetic focus() is unreliable); focus covers
        // keyboard tabbing.
        onMouseDown={() => {
          if (disabled || open) return;
          setOpen(true);
          setQuery('');
          setActive(0);
        }}
        onFocus={() => {
          if (open) return;
          setOpen(true);
          setQuery('');
          setActive(0);
        }}
        onBlur={(e) => {
          // Close when focus leaves the widget — items are tabIndex -1, so
          // Tab moves on to the next field instead of into the list.
          const next = e.relatedTarget as Node | null;
          if (next && wrap.current?.contains(next)) return;
          setOpen(false);
          setQuery('');
        }}
        onKeyDown={(e) => {
          if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault();
            if (!open) {
              setOpen(true);
              setQuery('');
              setActive(0);
              return;
            }
            if (list.length === 0) return;
            const max = list.length - 1;
            // Functional update: repeated/held arrow keys must each advance,
            // even before React re-renders between keydowns.
            setActive((i) => {
              const cur = Math.min(i, max);
              return Math.max(0, Math.min(max, (e.key === 'ArrowDown' ? cur + 1 : cur - 1)));
            });
          } else if (e.key === 'Enter') {
            if (!open || activeIdx < 0) return;
            e.preventDefault();
            onChange(list[activeIdx].value);
            setOpen(false);
            setQuery('');
          } else if (e.key === 'Escape') {
            if (!open) return;
            e.preventDefault();
            setOpen(false);
            setQuery('');
          }
        }}
      />
      {open && (
        <div className="combo-pop">
          {list.length === 0 && <div className="combo-empty muted">No matches.</div>}
          {list.map((o, i) => (
            <button
              type="button"
              key={o.value}
              tabIndex={-1}
              className={`combo-item${i === activeIdx ? ' active' : ''}${o.value === value ? ' on' : ''}`}
              onMouseEnter={() => setActive(i)}
              onMouseDown={(e) => {
                e.preventDefault();
                onChange(o.value);
                setOpen(false);
                setQuery('');
              }}
            >
              <span className="combo-label">{o.label}</span>
              <span className="combo-kind">{o.kind}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

/** Opening Balance voucher — shaped exactly like the Journal Voucher page:
 *  OP- number preview, A.D./B.S. date, narration, many lines on one form,
 *  one Save writes the whole voucher; "View" lists what's on file. */
export function OpeningBalanceTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [mode, setMode] = useState<'new' | 'list' | 'view'>('new');
  const [selectedNumber, setSelectedNumber] = useState<string | null>(null);
  const [asOfDate, setAsOfDate] = useState(todayIso());
  const [bsParts, setBsParts] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [listSearch, setListSearch] = useState('');
  const [lines, setLines] = useState<NewLine[]>([blankLine()]);
  // The form starts LOCKED — data entry only opens via "+ New Opening Balance"
  // (same contract as Journal Voucher / Purchase).
  const [formLocked, setFormLocked] = useState(true);
  const locked = mode !== 'new' || formLocked;
  /** What the line pickers offer: parties only, accounts only, or both. */
  const [targetKind, setTargetKind] = useState<TargetKind>('Both');

  const partiesQuery = useQuery({ queryKey: ['parties-all'], queryFn: () => listParties({ activeOnly: true }) });
  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });
  const vouchersQuery = useQuery({ queryKey: ['opening-balance-vouchers'], queryFn: listOpeningBalanceVouchers });
  const voucherQuery = useQuery({
    queryKey: ['opening-balance-voucher', selectedNumber],
    queryFn: () => getOpeningBalanceVoucher(selectedNumber!),
    enabled: !!selectedNumber,
  });
  const nextNumberQuery = useQuery({
    queryKey: ['opening-balance-next-number', asOfDate],
    queryFn: () => getNextOpeningBalanceNumber(asOfDate),
    enabled: mode === 'new' && !formLocked,
    staleTime: 3000,
  });

  const parties = partiesQuery.data ?? [];
  const accounts = accountsQuery.data ?? [];
  const vouchers = vouchersQuery.data ?? [];
  const voucher = voucherQuery.data ?? null;

  const targetOptions = useMemo<ComboOption[]>(
    () => [
      ...(targetKind === 'Account' ? [] : parties.map<ComboOption>((p) => ({ value: `P:${p.id}`, label: p.name, kind: 'Party' }))),
      ...(targetKind === 'Party' ? [] : accounts.map<ComboOption>((a) => ({ value: `A:${a.id}`, label: a.name, kind: 'Account' }))),
    ],
    [parties, accounts, targetKind],
  );

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['opening-balance-vouchers'] });
    queryClient.invalidateQueries({ queryKey: ['opening-balance-next-number'] });
  }

  function resetForm() {
    setAsOfDate(todayIso());
    setBsParts(bsFromIso(todayIso()));
    setNarration('');
    setLines([blankLine()]);
  }

  /** Opens the form for data entry — the only way past the initial lock. */
  function startNew() {
    resetForm();
    setFormLocked(false);
    setSelectedNumber(null);
    setMode('new');
  }

  /** Returns to a fresh, LOCKED form (after a save and from the list's ✕). */
  function resetLocked() {
    resetForm();
    setFormLocked(true);
    setSelectedNumber(null);
    setMode('new');
  }

  function openList() {
    setSelectedNumber(null);
    setMode('list');
  }

  function openVoucher(number: string) {
    setSelectedNumber(number);
    setMode('view');
  }

  function onAdDateChange(iso: string) {
    if (!iso) return;
    setAsOfDate(iso);
    setBsParts(bsFromIso(iso));
  }

  function onBsPatch(patch: Partial<BsParts>) {
    const next = patchBs(bsParts, patch);
    setBsParts(next);
    const iso = fromBsDate(next.year, next.month, next.day);
    if (iso) setAsOfDate(iso);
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

  function nameOf(target: string): string {
    const [kind, id] = [target.slice(0, 1), target.slice(2)];
    return kind === 'P' ? (parties.find((p) => p.id === id)?.name ?? 'party') : (accounts.find((a) => a.id === id)?.name ?? 'account');
  }

  const activeLines = lines.filter((l) => l.target);
  const totalDebitLocal = activeLines.reduce((s, l) => s + (Number(l.debit) || 0), 0);
  const totalCreditLocal = activeLines.reduce((s, l) => s + (Number(l.credit) || 0), 0);

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (activeLines.length === 0) throw new Error('Add at least one party or account line.');
      const seen = new Set<string>();
      const payloadLines = activeLines.map((l) => {
        const debit = Number(l.debit) || 0;
        const credit = Number(l.credit) || 0;
        if (debit > 0 && credit > 0)
          throw new Error(`'${nameOf(l.target)}' has both a debit and a credit — fill only one side.`);
        if (debit <= 0 && credit <= 0)
          throw new Error(`Enter a debit or credit amount for '${nameOf(l.target)}'.`);
        if (seen.has(l.target)) throw new Error(`'${nameOf(l.target)}' appears more than once on this voucher.`);
        seen.add(l.target);
        const isParty = l.target.startsWith('P:');
        const id = l.target.slice(2);
        return isParty
          ? { partyId: id, accountId: null, amount: debit > 0 ? debit : credit, balanceType: (debit > 0 ? 'Dr' : 'Cr') as 'Dr' | 'Cr' }
          : { partyId: null, accountId: id, amount: debit > 0 ? debit : credit, balanceType: (debit > 0 ? 'Dr' : 'Cr') as 'Dr' | 'Cr' };
      });
      return createOpeningBalanceVoucher({ asOfDate, narration: narration.trim() || null, lines: payloadLines });
    },
    onSuccess: (created) => {
      invalidateList();
      resetForm();
      setFormLocked(true);
      setMode('view');
      setSelectedNumber(created.voucherNumber);
      succeed(`Opening balance ${created.voucherNumber} saved — ${created.lines.length} line${created.lines.length === 1 ? '' : 's'}.`);
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: (number: string) => deleteOpeningBalanceVoucher(number),
    onSuccess: (_, number) => {
      invalidateList();
      setSelectedNumber(null);
      setMode('list');
      succeed(`Voucher ${number} deleted.`);
    },
    onError: fail,
  });

  function onDeleteVoucher() {
    if (!voucher) return;
    const ok = window.confirm(
      `Delete ${voucher.voucherNumber}?\n\nAll ${voucher.lines.length} line${voucher.lines.length === 1 ? '' : 's'} will be removed from the opening balances. This can't be undone.`,
    );
    if (!ok) return;
    deleteMutation.mutate(voucher.voucherNumber);
  }

  const filteredVouchers = vouchers.filter((v) => {
    const q = listSearch.trim().toLowerCase();
    if (!q) return true;
    return (
      v.voucherNumber.toLowerCase().includes(q)
      || formatDate(v.asOfDate).toLowerCase().includes(q)
      || formatBsDate(v.asOfDate).toLowerCase().includes(q)
      || (v.narration ?? '').toLowerCase().includes(q)
      || formatRs(v.totalDebit).toLowerCase().includes(q)
      || formatRs(v.totalCredit).toLowerCase().includes(q)
    );
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />

      <PageActionBar title="Opening Balance">
        <div className="chip">{vouchers.length} Vouchers</div>
        <button
          className={`btn ${mode === 'new' ? 'btn-primary' : 'btn-ghost'}`}
          title={locked ? 'Click to enable data entry' : 'Start a fresh Opening Balance entry'}
          onClick={startNew}
        >
          + New Opening Balance
        </button>
        <button className={`btn ${mode !== 'new' ? 'btn-primary' : 'btn-ghost'}`} onClick={openList}>
          View
        </button>
      </PageActionBar>

      {mode === 'new' ? (
        <div className="form-card ob-form" style={{ gap: 12 }}>
          <div className="form-card-title">New Opening Balance</div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
              Voucher No.
            </span>
            <span className="page-invoice-no">{nextNumberQuery.data?.voucherNumber ?? '…'}</span>
          </div>

          <div className="jv-dates">
            <div className="field">
              <label>Date (AD)</label>
              <input className="input" type="date" value={asOfDate} disabled={locked} onChange={(e) => onAdDateChange(e.target.value)} />
            </div>
            <div className="field">
              <label>Date (BS)</label>
              <BsDateField parts={bsParts} onPatch={onBsPatch} disabled={locked} />
            </div>
          </div>

          <div className="ob-head-row">
            <input
              className="input ob-narration"
              value={narration}
              disabled={locked}
              onChange={(e) => setNarration(e.target.value)}
              placeholder="Narration (optional)…"
              title="Narration"
            />
            <div className="type-seg" title="Which targets the line pickers offer">
              {(['Party', 'Account', 'Both'] as const).map((k) => (
                <button
                  key={k}
                  type="button"
                  className={`type-seg-btn${targetKind === k ? ' on' : ''}`}
                  disabled={locked}
                  onClick={() => setTargetKind(k)}
                >
                  {k}
                </button>
              ))}
            </div>
          </div>

          <div className="ob-lines">
            <div className="ob-lines-head">
              <span>Party / Account</span>
              <span>Debit</span>
              <span>Credit</span>
              <span />
            </div>
            {lines.map((l, idx) => {
              const isTrailing = idx === lines.length - 1;
              return (
                <div className="pur-row" key={`${idx}`}>
                  <ComboSelect
                    options={targetOptions}
                    value={l.target}
                    disabled={locked}
                    placeholder="Type to find a party or account…"
                    onChange={(v) => changeLine(idx, { target: v })}
                  />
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
                  {isTrailing ? (
                    <button className="line-btn add" title="Add line" disabled={locked || !l.target} onClick={addLine}>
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

          <div className="muted" style={{ fontSize: 11 }}>
            {locked
              ? "Locked — click '+ New Opening Balance' to begin entry."
              : 'One party or account per line — fill the Debit (they owe you) or Credit (you owe them) amount, tap + to add another line.'}
          </div>

          <div className="jv-totals">
            <span>
              Total Debit : <b className="tabular">{formatRs(totalDebitLocal)}</b>
            </span>
            <span className="jv-totals-bar">|</span>
            <span>
              Total Credit : <b className="tabular">{formatRs(totalCreditLocal)}</b>
            </span>
          </div>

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
              disabled={locked || saveMutation.isPending || activeLines.length === 0}
              onClick={() => saveMutation.mutate()}
            >
              {saveMutation.isPending ? <span className="spinner" /> : 'Save'}
            </button>
          </div>
        </div>
      ) : mode === 'list' ? (
        <div className="doc-form">
          <div className="form-head">
            <div className="form-card-title">Opening Balance Vouchers</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input placeholder="Search by voucher no., date or narration…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table table-head-bordered">
              <thead>
                <tr>
                  <th>Voucher #</th>
                  <th>Date</th>
                  <th>Narration</th>
                  <th style={{ textAlign: 'right' }}>Lines</th>
                  <th style={{ textAlign: 'right' }}>Debit</th>
                  <th style={{ textAlign: 'right' }}>Credit</th>
                </tr>
              </thead>
              <tbody>
                {filteredVouchers.map((v) => (
                  <tr key={v.voucherNumber} className="row-clickable" onClick={() => openVoucher(v.voucherNumber)}>
                    <td style={{ color: 'var(--text)' }}>{v.voucherNumber}</td>
                    <td>{formatDate(v.asOfDate)}</td>
                    <td>{v.narration ?? '—'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{v.lineCount}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(v.totalDebit)}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(v.totalCredit)}</td>
                  </tr>
                ))}
                {filteredVouchers.length === 0 && (
                  <tr>
                    <td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No vouchers match your search.' : 'No opening balance vouchers yet.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      ) : mode === 'view' && voucher ? (
        <div className="doc-form" style={{ gap: 20 }}>
          <div className="form-head">
            <div className="form-card-title">{voucher.voucherNumber}</div>
            <div className="form-head-actions">
              <button
                className="btn"
                style={{ padding: '6px 12px', fontSize: 12.5 }}
                disabled={deleteMutation.isPending}
                onClick={onDeleteVoucher}
              >
                {deleteMutation.isPending ? <span className="spinner" /> : 'Delete'}
              </button>
              <button
                className="close-x"
                onClick={() => {
                  setSelectedNumber(null);
                  setMode('list');
                }}
              >
                ✕
              </button>
            </div>
          </div>
          <div className="page-sub">
            {formatDate(voucher.asOfDate)} · {formatBsDate(voucher.asOfDate)} {voucher.narration ? `· ${voucher.narration}` : ''}
          </div>

          <div className="scroll-x">
            <table className="doc-lines-table table-head-bordered">
              <thead>
                <tr>
                  <th>Party / Account</th>
                  <th>Kind</th>
                  <th style={{ textAlign: 'right' }}>Debit</th>
                  <th style={{ textAlign: 'right' }}>Credit</th>
                </tr>
              </thead>
              <tbody>
                {voucher.lines.map((l) => (
                  <tr key={l.id}>
                    <td style={{ color: 'var(--text)' }}>{l.partyName ?? l.accountName}</td>
                    <td className="muted">{l.partyId ? 'Party' : 'Account'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {l.balanceType === 'Dr' ? formatRs(l.amount) : '—'}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {l.balanceType === 'Cr' ? formatRs(l.amount) : '—'}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="jv-totals" style={{ borderTop: '1px solid var(--border-soft)', paddingTop: 10 }}>
            <span>
              Total Debit : <b className="tabular">{formatRs(voucher.totalDebit)}</b>
            </span>
            <span className="jv-totals-bar">|</span>
            <span>
              Total Credit : <b className="tabular">{formatRs(voucher.totalCredit)}</b>
            </span>
          </div>
        </div>
      ) : mode === 'view' && selectedNumber ? (
        <div className="card" style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', gap: 10, padding: 30 }}>
          <span className="spinner" />
          <span className="muted">Loading voucher…</span>
        </div>
      ) : (
        <div className="card">
          <div className="empty-state" style={{ padding: 30 }}>
            Pick an opening balance voucher from the View list.
          </div>
        </div>
      )}
    </div>
  );
}
