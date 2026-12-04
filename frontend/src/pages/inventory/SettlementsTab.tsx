import { useEffect, useMemo, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listWarehouses } from '../../api/masters';
import { createSettlement, getNextSettlementNumber, getSettlement, getSettlementSheet, listSettlements } from '../../api/inventory';
import type { StockSettlementDto } from '../../api/types';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, toBsDate } from '../../lib/nepaliDate';

const BS_MONTH_SHORT = ['Bais', 'Jest', 'AshP', 'Shra', 'Bhad', 'AsHo', 'Kart', 'Mang', 'Pous', 'Magh', 'Falg', 'Chai'];

const REASONS = ['Damaged', 'Expired', 'Lost', 'Other'];

const STATUS_BADGE: Record<StockSettlementDto['status'], CSSProperties> = {
  Posted: { background: 'var(--success-soft)', color: 'var(--success)' },
};

function fmtStock(n: number): string {
  return n.toLocaleString(undefined, { maximumFractionDigits: 4 });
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

function BsDateField({ parts, onPatch }: { parts: BsParts; onPatch: (p: Partial<BsParts>) => void }) {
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
      <button type="button" className="input bs-btn" onClick={() => setOpen((o) => !o)}>
        <span>{fmtBs(parts)}</span>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden>
          <rect x="3" y="4" width="18" height="17" rx="2" />
          <path d="M16 2v4M8 2v4M3 10h18" />
        </svg>
      </button>
      {open && (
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

function patchBs(prev: BsParts, patch: Partial<BsParts>): BsParts {
  const year = patch.year ?? prev.year;
  const month = patch.month ?? prev.month;
  let day = patch.day ?? prev.day;
  const maxDay = bsDaysInMonth(year, month);
  if (day > maxDay) day = maxDay;
  return { year, month, day };
}

function reasonsOf(s: StockSettlementDto): string {
  const rs = Array.from(new Set(s.lines.map((l) => (l.reason ?? '').trim()).filter(Boolean)));
  return rs.length > 0 ? rs.join(', ') : '—';
}

interface LineState {
  key: number;
  productId: string;
  qty: string;
  reason: string;
}

type Mode = 'new' | 'list' | 'view';

export function SettlementsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [mode, setMode] = useState<Mode>('new');
  const [formLocked, setFormLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [listSearch, setListSearch] = useState('');

  const [warehouseId, setWarehouseId] = useState('');
  const [stIso, setStIso] = useState(todayIso());
  const [bs, setBs] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');

  const [lines, setLines] = useState<LineState[]>([]);
  const [entryProductId, setEntryProductId] = useState('');
  const [entryQty, setEntryQty] = useState('');
  const [entryReason, setEntryReason] = useState('Damaged');
  const nextKey = useRef(1);

  const warehousesQuery = useQuery({ queryKey: ['warehouses'], queryFn: () => listWarehouses() });
  const settlementsQuery = useQuery({ queryKey: ['stock-settlements'], queryFn: () => listSettlements() });
  const nextNumberQuery = useQuery({
    queryKey: ['stock-settlement-next-number', stIso],
    queryFn: () => getNextSettlementNumber(stIso),
    enabled: mode === 'new',
    staleTime: 3000,
  });
  const settlementQuery = useQuery({
    queryKey: ['stock-settlement', selectedId],
    queryFn: () => getSettlement(selectedId!),
    enabled: !!selectedId,
  });
  const sheetQuery = useQuery({
    queryKey: ['stock-settlement-sheet', warehouseId],
    queryFn: () => getSettlementSheet(warehouseId),
    enabled: !!warehouseId && mode === 'new',
  });

  const warehouses = warehousesQuery.data ?? [];
  const settlements = settlementsQuery.data ?? [];
  const viewed = settlementQuery.data ?? null;
  const sheet = sheetQuery.data ?? [];
  const balanceByProduct = useMemo(() => new Map(sheet.map((r) => [r.productId, r])), [sheet]);

  const entryOptions = useMemo(
    () => sheet.filter((r) => r.balance > 0 && !lines.some((l) => l.productId === r.productId)).sort((a, b) => a.productName.localeCompare(b.productName)),
    [sheet, lines],
  );

  const entryBal = entryProductId ? balanceByProduct.get(entryProductId) : undefined;
  const entryQtyNum = entryQty.trim() === '' ? NaN : Number(entryQty);
  const canAddEntry =
    !!warehouseId && !!entryBal && !lines.some((l) => l.productId === entryProductId) && !Number.isNaN(entryQtyNum) && entryQtyNum > 0 && entryQtyNum <= entryBal.balance;

  const totalWriteOff = lines.reduce((sum, l) => {
    const n = Number(l.qty);
    return sum + (Number.isNaN(n) || n < 0 ? 0 : n);
  }, 0);
  const canSave =
    !!warehouseId && lines.length > 0 && lines.every((l) => !Number.isNaN(Number(l.qty)) && Number(l.qty) > 0 && (!balanceByProduct.has(l.productId) || Number(l.qty) <= (balanceByProduct.get(l.productId)?.balance ?? 0)));

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['stock-settlements'] });
    queryClient.invalidateQueries({ queryKey: ['stock-balances'] });
  }

  function resetNew() {
    setWarehouseId('');
    setNarration('');
    setLines([]);
    setEntryProductId('');
    setEntryQty('');
    setEntryReason('Damaged');
    const iso = todayIso();
    setStIso(iso);
    setBs(bsFromIso(iso));
  }

  function startNew() {
    resetNew();
    setFormLocked(false);
    setSelectedId(null);
    setListSearch('');
    setMode('new');
  }

  // Fresh new-entry form that stays LOCKED — used by the list close button so
  // data entry only opens via the explicit "New" button.
  function resetLocked() {
    resetNew();
    setFormLocked(true);
    setSelectedId(null);
    setListSearch('');
    setMode('new');
  }

  function openList() {
    setSelectedId(null);
    setMode('list');
  }

  function openSettlement(id: string) {
    setSelectedId(id);
    setMode('view');
  }

  function onWarehouseChange(id: string) {
    setWarehouseId(id);
    setLines([]);
    setEntryProductId('');
    setEntryQty('');
  }

  function onEntryProductChange(id: string) {
    setEntryProductId(id);
    const bal = id ? balanceByProduct.get(id) : undefined;
    setEntryQty(bal && bal.balance > 0 ? String(bal.balance) : '');
  }

  function addEntry() {
    if (!canAddEntry || !entryBal) return;
    setLines((prev) => [...prev, { key: nextKey.current++, productId: entryProductId, qty: String(entryQtyNum), reason: entryReason }]);
    setEntryProductId('');
    setEntryQty('');
    setEntryReason('Damaged');
  }

  function patchLine(key: number, patch: Partial<LineState>) {
    setLines((prev) => prev.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  }

  function removeLine(key: number) {
    setLines((prev) => prev.filter((l) => l.key !== key));
  }

  const filtered = settlements.filter((s) =>
    [s.settlementNumber, s.warehouseName, reasonsOf(s), s.narration ?? '', formattedBs(s.settlementDate), formatDate(s.settlementDate), s.status]
      .join(' ')
      .toLowerCase()
      .includes(listSearch.toLowerCase()),
  );

  const save = useMutation({
    mutationFn: async () => {
      if (!warehouseId) throw new Error('Pick the warehouse being settled.');
      if (lines.length === 0) throw new Error('Add at least one item to write off.');
      for (const l of lines) {
        const q = Number(l.qty);
        if (Number.isNaN(q) || q <= 0) throw new Error('Write-off quantity must be greater than zero.');
        const bal = balanceByProduct.get(l.productId);
        if (bal && q > bal.balance) {
          throw new Error(`Write-off for '${bal.productName}' can't exceed its current stock (${fmtStock(bal.balance)}).`);
        }
      }
      return createSettlement({
        warehouseId,
        settlementDate: stIso,
        settlementDateBs: fmtBs(bs),
        narration: narration.trim() || null,
        lines: lines
          .filter((l) => Number(l.qty) > 0)
          .map((l) => ({ productId: l.productId, writeOffQuantity: Number(l.qty), reason: l.reason.trim() || null })),
      });
    },
    onSuccess: (created) => {
      invalidateList();
      setSelectedId(created.id);
      resetNew();
      setMode('view');
      succeed(`Settlement ${created.settlementNumber} posted.`);
    },
    onError: fail,
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />

      <PageActionBar title="Stock Settlement">
        <button
          className={mode === 'new' ? 'btn btn-primary' : 'btn btn-ghost'}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Stock Settlement'}
          onClick={startNew}
        >
          New Settlement
        </button>
        <button className={`btn ${mode === 'list' ? 'btn-primary' : 'btn-ghost'}`} onClick={openList}>
          View
        </button>
      </PageActionBar>

      {mode === 'new' && (
        <div className="pur-form">
          <fieldset disabled={formLocked} style={{ display: 'contents', border: 0, padding: 0, margin: 0, minWidth: 0 }}>
            <div className="pur-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                  Voucher No.
                </span>
                <span className="page-invoice-no">{nextNumberQuery.data?.settlementNumber ?? '…'}</span>
              </div>
              <button className="close-x" title="Close" onClick={openList}>
                ✕
              </button>
            </div>

            <div className="pur-kv" style={{ gridTemplateColumns: '1.2fr 1fr 1fr 2fr' }}>
              <div className="field">
                <label>Warehouse</label>
                <select className="input" value={warehouseId} onChange={(e) => onWarehouseChange(e.target.value)}>
                  <option value="">Select warehouse…</option>
                  {warehouses.map((w) => (
                    <option key={w.id} value={w.id}>
                      {w.name}
                    </option>
                  ))}
                </select>
              </div>
              <div className="field">
                <label>Date (A.D.)</label>
                <input type="date" className="input" value={stIso} onChange={(e) => { setStIso(e.target.value); setBs(bsFromIso(e.target.value)); }} />
              </div>
              <div className="field">
                <label>Date (B.S.)</label>
                <BsDateField parts={bs} onPatch={(p) => setBs((prev) => patchBs(prev, p))} />
              </div>
              <div className="field">
                <label>Narration</label>
                <input className="input" value={narration} onChange={(e) => setNarration(e.target.value)} placeholder="Optional note…" />
              </div>
            </div>
            <div className="pur-body">
              <div className="pur-left">
                <div className="pur-entry">
                  <div className="stl-entry-head">
                    <span>Item</span>
                    <span style={{ textAlign: 'right' }}>In Stock</span>
                    <span style={{ textAlign: 'right' }}>Write-off Qty</span>
                    <span>Reason</span>
                    <span />
                  </div>
                  <div className="stl-entry-row">
                    <select className="input" value={entryProductId} disabled={!warehouseId} onChange={(e) => onEntryProductChange(e.target.value)}>
                      <option value="">{warehouseId ? 'Select item…' : 'Pick a warehouse first…'}</option>
                      {entryOptions.map((r) => (
                        <option key={r.productId} value={r.productId}>
                          {r.productName} · {r.unitName} · {fmtStock(r.balance)}
                        </option>
                      ))}
                    </select>
                    <span className="stl-num">{entryBal ? fmtStock(entryBal.balance) : '—'}</span>
                    <input
                      className="input"
                      inputMode="decimal"
                      value={entryQty}
                      placeholder="0"
                      style={!Number.isNaN(entryQtyNum) && entryQtyNum > 0 && entryBal && entryQtyNum > entryBal.balance ? { borderColor: 'var(--danger, #e5484d)' } : undefined}
                      onChange={(e) => setEntryQty(e.target.value)}
                      onKeyDown={(e) => {
                        if (e.key === 'Enter') {
                          e.preventDefault();
                          addEntry();
                        }
                      }}
                    />
                    <select className="input" value={entryReason} onChange={(e) => setEntryReason(e.target.value)}>
                      {REASONS.map((r) => (
                        <option key={r} value={r}>
                          {r}
                        </option>
                      ))}
                    </select>
                    <button type="button" className="line-btn add" title="Add item" disabled={!canAddEntry} onClick={addEntry}>
                      +
                    </button>
                  </div>
                </div>

                <div className="pur-items" style={{ flex: 1, minHeight: 0 }}>
                  <div className="pur-items-head">
                    <span>Items ({lines.length})</span>
                    <span className="muted" style={{ fontWeight: 400 }}>
                      {sheetQuery.isLoading ? 'Loading stock…' : warehouseId ? '' : 'Pick a warehouse to begin.'}
                    </span>
                  </div>
                  <div className="pur-list-wrap stl-list">
                    {lines.length === 0 ? (
                      <div className="empty-state" style={{ padding: '40px 20px' }}>
                        <span className="muted">{warehouseId ? 'No items added yet.' : 'Select a warehouse to begin.'}</span>
                      </div>
                    ) : (
                      lines.map((l) => {
                        const bal = balanceByProduct.get(l.productId);
                        const qty = Number(l.qty);
                        const bad = Number.isNaN(qty) || qty <= 0 || (!!bal && qty > bal.balance);
                        return (
                          <div className="stl-row" key={l.key}>
                            <span className="stl-name" title={bal?.productName}>
                              {bal?.productName ?? '—'}
                              {bal ? (
                                <span className="muted" style={{ fontSize: 11, marginLeft: 6 }}>
                                  {bal.unitName}
                                </span>
                              ) : null}
                            </span>
                            <span className="stl-num">{bal ? fmtStock(bal.balance) : '—'}</span>
                            <input
                              className="input"
                              inputMode="decimal"
                              value={l.qty}
                              placeholder="0"
                              style={bad ? { borderColor: 'var(--danger, #e5484d)' } : undefined}
                              onChange={(e) => patchLine(l.key, { qty: e.target.value })}
                            />
                            <select className="input" value={l.reason} onChange={(e) => patchLine(l.key, { reason: e.target.value })}>
                              {REASONS.map((r) => (
                                <option key={r} value={r}>
                                  {r}
                                </option>
                              ))}
                            </select>
                            <button type="button" className="chip-x" title="Remove" onClick={() => removeLine(l.key)}>
                              ✕
                            </button>
                          </div>
                        );
                      })
                    )}
                  </div>
                </div>
              </div>
              <div className="pur-side">
                <div className="bill-summary">
                  <div className="srow">
                    <span>Items</span>
                    <span className="tabular">{lines.length}</span>
                  </div>
                  <div className="srow total">
                    <span>Write-off</span>
                    <span className="val tabular">{fmtStock(totalWriteOff)}</span>
                  </div>
                </div>
                <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                    disabled={save.isPending || !canSave}
                    onClick={() => save.mutate()}
                  >
                    {save.isPending ? <span className="spinner" /> : 'Save & Post Settlement'}
                  </button>
                </div>
              </div>
            </div>
          </fieldset>
        </div>
      )}

      {mode === 'list' && (
        <div className="doc-form">
          <div className="form-head">
            <div className="form-card-title">Stock Settlements</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input placeholder="Search by settlement no., warehouse, reason, date or status…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table">
              <thead>
                <tr>
                  <th>Settlement #</th>
                  <th>Warehouse</th>
                  <th>Reason</th>
                  <th>Date (A.D.)</th>
                  <th>Date (B.S.)</th>
                  <th style={{ textAlign: 'right' }}>Items</th>
                  <th style={{ textAlign: 'right' }}>Qty Written Off</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((s) => {
                  const total = s.lines.reduce((sum, l) => sum + l.writeOffQuantity, 0);
                  return (
                    <tr key={s.id} className="row-clickable" onClick={() => openSettlement(s.id)} title="Open in view">
                      <td style={{ color: 'var(--text)' }}>{s.settlementNumber}</td>
                      <td>{s.warehouseName}</td>
                      <td>{reasonsOf(s)}</td>
                      <td>{formatDate(s.settlementDate)}</td>
                      <td>{s.settlementDateBs ?? formattedBs(s.settlementDate)}</td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {s.lines.length}
                      </td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {fmtStock(total)}
                      </td>
                      <td>
                        <span className="badge" style={STATUS_BADGE[s.status]}>
                          {s.status}
                        </span>
                      </td>
                    </tr>
                  );
                })}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No settlements match your search.' : 'No stock settlements yet.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {mode === 'view' && viewed && (
        <div className="doc-form" style={{ gap: 20 }}>
          <div className="form-head">
            <div className="form-card-title">
              <span style={{ fontWeight: 800 }}>{viewed.settlementNumber}</span>
              <span className="badge" style={{ ...STATUS_BADGE[viewed.status], marginLeft: 8 }}>
                {viewed.status}
              </span>
            </div>
            <button className="btn btn-ghost" style={{ padding: '8px 12px', fontSize: 12.5 }} onClick={startNew}>
              New Settlement
            </button>
          </div>
          <div className="page-sub">
            {viewed.warehouseName} · {formatDate(viewed.settlementDate)} (A.D.) · {viewed.settlementDateBs ?? formattedBs(viewed.settlementDate)} (B.S.)
          </div>

          <div className="scroll-x">
            <table className="doc-lines-table view-lines">
              <thead>
                <tr>
                  <th>Item</th>
                  <th style={{ textAlign: 'right' }}>System</th>
                  <th style={{ textAlign: 'right' }}>Write-off</th>
                  <th style={{ textAlign: 'right' }}>Remaining</th>
                  <th>Reason</th>
                </tr>
              </thead>
              <tbody>
                {viewed.lines.map((l) => (
                  <tr key={l.id}>
                    <td style={{ color: 'var(--text)' }}>{l.productName}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {fmtStock(l.systemQuantity)}
                    </td>
                    <td style={{ textAlign: 'right', fontWeight: 700, color: 'var(--danger, #e5484d)' }} className="tabular">
                      -{fmtStock(l.writeOffQuantity)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {fmtStock(l.remainingQuantity)}
                    </td>
                    <td>{l.reason ?? '—'}</td>
                  </tr>
                ))}
                {viewed.lines.length === 0 && (
                  <tr>
                    <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                      No items on this settlement.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>

          {viewed.narration ? <div className="doc-note"><b>Narration:</b> {viewed.narration}</div> : null}
        </div>
      )}
    </div>
  );
}

function formattedBs(iso: string): string {
  return fmtBs(bsFromIso(iso));
}
