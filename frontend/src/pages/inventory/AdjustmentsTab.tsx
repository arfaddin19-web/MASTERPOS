import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listProducts, listWarehouses } from '../../api/masters';
import { createAdjustment, getAdjustment, getAdjustmentCountSheet, getNextAdjustmentNumber, listAdjustments } from '../../api/inventory';
import type { StockAdjustmentDto } from '../../api/types';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, toBsDate } from '../../lib/nepaliDate';

const BS_MONTH_SHORT = ['Bais', 'Jest', 'AshP', 'Shra', 'Bhad', 'AsHo', 'Kart', 'Mang', 'Pous', 'Magh', 'Falg', 'Chai'];

const STATUS_BADGE: Record<StockAdjustmentDto['status'], CSSProperties> = {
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

type Mode = 'new' | 'list' | 'view';
type Scope = 'all' | 'manual';

interface CountRow {
  counted: string;
}

export function AdjustmentsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [mode, setMode] = useState<Mode>('new');
  const [formLocked, setFormLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [listSearch, setListSearch] = useState('');

  const [warehouseId, setWarehouseId] = useState('');
  const [scope, setScope] = useState<Scope>('all');
  const [pickedIds, setPickedIds] = useState<string[]>([]);
  const [groupKey, setGroupKey] = useState('');
  const [pickId, setPickId] = useState('');
  const [adIso, setAdIso] = useState(todayIso());
  const [bs, setBs] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [counts, setCounts] = useState<Record<string, CountRow>>({});

  const warehousesQuery = useQuery({ queryKey: ['warehouses'], queryFn: () => listWarehouses() });
  const productsQuery = useQuery({ queryKey: ['products'], queryFn: () => listProducts() });
  const adjustmentsQuery = useQuery({ queryKey: ['stock-adjustments'], queryFn: () => listAdjustments() });
  const nextNumberQuery = useQuery({
    queryKey: ['stock-adjustment-next-number', adIso],
    queryFn: () => getNextAdjustmentNumber(adIso),
    enabled: mode === 'new',
    staleTime: 3000,
  });
  const adjustmentQuery = useQuery({
    queryKey: ['stock-adjustment', selectedId],
    queryFn: () => getAdjustment(selectedId!),
    enabled: !!selectedId,
  });
  const manualIds = scope === 'manual' ? pickedIds : [];
  const sheetQuery = useQuery({
    queryKey: ['stock-adjustment-sheet', warehouseId, scope, manualIds.join('|')],
    queryFn: () => getAdjustmentCountSheet(warehouseId, manualIds),
    enabled: !!warehouseId && mode === 'new' && (scope === 'all' || manualIds.length > 0),
  });

  const warehouses = warehousesQuery.data ?? [];
  const products = productsQuery.data ?? [];
  const adjustments = adjustmentsQuery.data ?? [];
  const viewed = adjustmentQuery.data ?? null;
  const sheet = sheetQuery.data ?? [];

  const stockedProducts = products.filter((p) => p.productType === 'Inventory' || p.productType === 'Raw');
  const groups = Array.from(
    new Map(stockedProducts.filter((p): p is typeof p & { groupId: string } => !!p.groupId).map((p) => [p.groupId, p.groupName ?? 'Group'])).entries(),
  ).map(([id, name]) => ({ id, name }));
  const selItems = stockedProducts.filter((p) => (!groupKey || p.groupId === groupKey) && !pickedIds.includes(p.id));

  // Initialise one counted row per sheet item (pre-filled with the book balance).
  useEffect(() => {
    if (!sheetQuery.isSuccess) return;
    setCounts((prev) => {
      let changed = false;
      const next = { ...prev };
      for (const row of sheet) {
        if (row.productId in next) continue;
        next[row.productId] = { counted: String(row.balance) };
        changed = true;
      }
      return changed ? next : prev;
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sheetQuery.isSuccess, sheetQuery.data, warehouseId, scope, manualIds.join('|')]);

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['stock-adjustments'] });
    queryClient.invalidateQueries({ queryKey: ['stock-balances'] });
  }

  function resetNew() {
    setWarehouseId('');
    setScope('all');
    setPickedIds([]);
    setGroupKey('');
    setPickId('');
    setNarration('');
    setCounts({});
    const iso = todayIso();
    setAdIso(iso);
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

  function openAdjustment(id: string) {
    setSelectedId(id);
    setMode('view');
  }

  function addPicked(id: string) {
    if (!id || pickedIds.includes(id)) return;
    setPickedIds((prev) => [...prev, id]);
    setPickId('');
  }

  function removePicked(id: string) {
    setPickedIds((prev) => prev.filter((x) => x !== id));
    setCounts((prev) => {
      const next = { ...prev };
      delete next[id];
      return next;
    });
  }

  function countedFor(row: { productId: string; balance: number }): { value: string; variance: number | null } {
    const raw = counts[row.productId]?.counted;
    if (raw === undefined || raw === '') return { value: '', variance: null };
    const n = Number(raw);
    return { value: raw, variance: Number.isNaN(n) ? null : n - row.balance };
  }

  const filtered = adjustments.filter((a) =>
    [a.adjustmentNumber, a.warehouseName, a.narration ?? '', formattedBs(a.adjustmentDate), formatDate(a.adjustmentDate), a.status]
      .join(' ')
      .toLowerCase()
      .includes(listSearch.toLowerCase()),
  );

  const save = useMutation({
    mutationFn: async () => {
      if (!warehouseId) throw new Error('Pick the warehouse being counted.');
      const divergent = sheet
        .map((row) => ({ row, c: countedFor(row) }))
        .filter(({ c }) => c.variance !== null && c.variance !== 0 && c.value !== '');
      if (divergent.length === 0) throw new Error('Nothing to adjust — every counted quantity matches the books.');
      return createAdjustment({
        warehouseId,
        adjustmentDate: adIso,
        adjustmentDateBs: fmtBs(bs),
        narration: narration.trim() || null,
        lines: divergent.map(({ row, c }) => ({ productId: row.productId, countedQuantity: Number(c.value) })),
      });
    },
    onSuccess: (created) => {
      invalidateList();
      setSelectedId(created.id);
      resetNew();
      setMode('view');
      succeed(`Adjustment ${created.adjustmentNumber} posted.`);
    },
    onError: fail,
  });

  const selectedCount = pickedIds.length;

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />

      <PageActionBar title="Stock Adjustment">
        <button
          className={mode === 'new' ? 'btn btn-primary' : 'btn btn-ghost'}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Stock Adjustment'}
          onClick={startNew}
        >
          New Adjustment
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
                <span className="page-invoice-no">{nextNumberQuery.data?.adjustmentNumber ?? '…'}</span>
              </div>
              <button className="close-x" title="Close" onClick={openList}>
                ✕
              </button>
            </div>

            <div className="pur-kv" style={{ gridTemplateColumns: '1fr 1fr 1fr 2fr' }}>
              <div className="field">
                <label>Warehouse</label>
                <select className="input" value={warehouseId} onChange={(e) => setWarehouseId(e.target.value)}>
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
                <input type="date" className="input" value={adIso} onChange={(e) => { setAdIso(e.target.value); setBs(bsFromIso(e.target.value)); }} />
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

            <div className="type-seg" style={{ width: 320, alignSelf: 'flex-start' }}>
              <button type="button" className={`type-seg-btn${scope === 'all' ? ' on' : ''}`} onClick={() => setScope('all')}>
                Load All Items
              </button>
              <button type="button" className={`type-seg-btn${scope === 'manual' ? ' on' : ''}`} onClick={() => setScope('manual')}>
                Select Certain Products
              </button>
            </div>

            {scope === 'manual' && (
              <div className="pur-kv" style={{ gridTemplateColumns: '1fr 1fr minmax(180px, 3fr) 1fr', gap: 8 }}>
                <div className="field">
                  <label>Group</label>
                  <select
                    className="input"
                    value={groupKey}
                    onChange={(e) => {
                      setGroupKey(e.target.value);
                      setPickId('');
                    }}
                  >
                    <option value="">All Groups</option>
                    {groups.map((g) => (
                      <option key={g.id} value={g.id}>
                        {g.name}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label>Item</label>
                  <select className="input" value={pickId} onChange={(e) => setPickId(e.target.value)}>
                    <option value="">Select an item…</option>
                    {selItems.map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.name} · {p.unitName}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field" style={{ justifyContent: 'flex-end' }}>
                  <label>Selected ({selectedCount})</label>
                  <div className="chips-row">
                    {pickedIds.length === 0 ? (
                      <span className="muted" style={{ fontSize: 12 }}>
                        No products picked yet.
                      </span>
                    ) : (
                      pickedIds.map((id) => {
                        const p = products.find((x) => x.id === id);
                        return (
                          <span key={id} className="chip">
                            {p?.name ?? '—'}
                            <button type="button" className="chip-x" title="Remove" onClick={() => removePicked(id)}>
                              ✕
                            </button>
                          </span>
                        );
                      })
                    )}
                  </div>
                </div>
                <div className="field" style={{ justifyContent: 'flex-end' }}>
                  <label>&nbsp;</label>
                  <button type="button" className="btn btn-ghost" style={{ width: '100%' }} disabled={!pickId} onClick={() => addPicked(pickedIds.includes(pickId) ? '' : pickId)}>
                    Add
                  </button>
                </div>
              </div>
            )}

            <div className="pur-body">
              <div className="pur-left">
                <div className="muted" style={{ fontSize: 12, padding: '2px 4px' }}>
                  Type what the physical count found beside each item. Differences are posted to the books immediately on save.
                  {warehouseId
                    ? scope === 'all'
                      ? ' All Inventory/Raw items with a ledger balance are listed, pre-filled with what the books show.'
                      : ' Only the products you picked are counted — even those with a zero book balance.'
                    : ' Pick a warehouse to load its count sheet.'}
                </div>

                <div className="pur-items" style={{ flex: 1, minHeight: 0 }}>
                  <div className="pur-items-head">
                    <span>Count Sheet ({sheet.length})</span>
                    <span className="muted" style={{ fontWeight: 400 }}>
                      {sheetQuery.isLoading ? 'Loading…' : ''}
                    </span>
                  </div>
                  <div className="pur-list-wrap">
                    <div className="scroll-x" style={{ minHeight: 0 }}>
                      <table className="doc-lines-table">
                        <thead>
                          <tr>
                            <th>Item</th>
                            <th>Unit</th>
                            <th style={{ textAlign: 'right' }}>System</th>
                            <th style={{ textAlign: 'right' }}>Counted</th>
                            <th style={{ textAlign: 'right' }}>Variance</th>
                            {scope === 'manual' && <th style={{ width: 60 }} />}
                          </tr>
                        </thead>
                        <tbody>
                          {sheet.map((row) => {
                            const c = countedFor(row);
                            return (
                              <tr key={row.productId}>
                                <td style={{ color: 'var(--text)' }}>{row.productName}</td>
                                <td>{row.unitName}</td>
                                <td style={{ textAlign: 'right' }} className="tabular">
                                  {fmtStock(row.balance)}
                                </td>
                                <td style={{ textAlign: 'right', width: 130 }}>
                                  <input
                                    className="input"
                                    inputMode="decimal"
                                    value={c.value}
                                    placeholder={fmtStock(row.balance)}
                                    onChange={(e) => setCounts((prev) => ({ ...prev, [row.productId]: { counted: e.target.value } }))}
                                  />
                                </td>
                                <td
                                  style={{
                                    textAlign: 'right',
                                    color: c.variance === null ? 'var(--text-faint)' : c.variance > 0 ? 'var(--success)' : c.variance < 0 ? 'var(--danger, #e5484d)' : 'var(--text-dim)',
                                    fontWeight: c.variance === null || c.variance === 0 ? 400 : 700,
                                  }}
                                  className="tabular"
                                >
                                  {c.variance === null ? '—' : fmtStock(c.variance)}
                                </td>
                                {scope === 'manual' && (
                                  <td style={{ textAlign: 'center' }}>
                                    <button type="button" className="chip-x" title="Remove" onClick={() => removePicked(row.productId)}>
                                      ✕
                                    </button>
                                  </td>
                                )}
                              </tr>
                            );
                          })}
                          {sheet.length === 0 && (
                            <tr>
                              <td colSpan={scope === 'manual' ? 6 : 5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                                {warehouseId
                                  ? scope === 'manual'
                                    ? 'Pick at least one product to start counting.'
                                    : 'Loading the count sheet…'
                                  : 'Select a warehouse to load its items.'}
                              </td>
                            </tr>
                          )}
                        </tbody>
                      </table>
                    </div>
                  </div>
                </div>
              </div>
              <div className="pur-side">
                <div className="bill-summary">
                  <div className="srow">
                    <span>Items</span>
                    <span className="tabular">{sheet.length}</span>
                  </div>
                  <div className="srow">
                    <span>Divergent</span>
                    <span className="tabular">
                      {
                        sheet
                          .map((row) => countedFor(row))
                          .filter((c) => c.variance !== null && c.variance !== 0 && c.value !== '').length
                      }
                    </span>
                  </div>
                </div>
                <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                    disabled={save.isPending || !warehouseId || (scope === 'manual' && sheet.length === 0) || (scope === 'all' && sheet.length === 0)}
                    onClick={() => save.mutate()}
                  >
                    {save.isPending ? <span className="spinner" /> : 'Save & Post Adjustment'}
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
            <div className="form-card-title">Stock Adjustments</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input placeholder="Search by adjustment no., warehouse, date or status…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table">
              <thead>
                <tr>
                  <th>Adjustment #</th>
                  <th>Warehouse</th>
                  <th>Date (A.D.)</th>
                  <th>Date (B.S.)</th>
                  <th style={{ textAlign: 'right' }}>Items</th>
                  <th style={{ textAlign: 'right' }}>Net Variance</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((a) => {
                  const net = a.lines.reduce((sum, l) => sum + l.variance, 0);
                  return (
                    <tr key={a.id} className="row-clickable" onClick={() => openAdjustment(a.id)} title="Open in view">
                      <td style={{ color: 'var(--text)' }}>{a.adjustmentNumber}</td>
                      <td>{a.warehouseName}</td>
                      <td>{formatDate(a.adjustmentDate)}</td>
                      <td>{a.adjustmentDateBs ?? formattedBs(a.adjustmentDate)}</td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {a.lines.length}
                      </td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        <span style={{ color: net >= 0 ? 'var(--success)' : 'var(--danger, #e5484d)' }}>
                          {fmtStock(net)}
                        </span>
                      </td>
                      <td>
                        <span className="badge" style={STATUS_BADGE[a.status]}>
                          {a.status}
                        </span>
                      </td>
                    </tr>
                  );
                })}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No adjustments match your search.' : 'No stock adjustments yet.'}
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
              <span style={{ fontWeight: 800 }}>{viewed.adjustmentNumber}</span>
              <span className="badge" style={{ ...STATUS_BADGE[viewed.status], marginLeft: 8 }}>
                {viewed.status}
              </span>
            </div>
            <button className="btn btn-ghost" style={{ padding: '8px 12px', fontSize: 12.5 }} onClick={startNew}>
              New Adjustment
            </button>
          </div>
          <div className="page-sub">
            {viewed.warehouseName} · {formatDate(viewed.adjustmentDate)} (A.D.) · {viewed.adjustmentDateBs ?? formattedBs(viewed.adjustmentDate)} (B.S.)
          </div>

          <div className="scroll-x">
            <table className="doc-lines-table view-lines">
              <thead>
                <tr>
                  <th>Item</th>
                  <th style={{ textAlign: 'right' }}>System</th>
                  <th style={{ textAlign: 'right' }}>Counted</th>
                  <th style={{ textAlign: 'right' }}>Variance</th>
                </tr>
              </thead>
              <tbody>
                {viewed.lines.map((l) => (
                  <tr key={l.id}>
                    <td style={{ color: 'var(--text)' }}>{l.productName}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {fmtStock(l.systemQuantity)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {fmtStock(l.countedQuantity)}
                    </td>
                    <td
                      style={{
                        textAlign: 'right',
                        fontWeight: 700,
                        color: l.variance > 0 ? 'var(--success)' : l.variance < 0 ? 'var(--danger, #e5484d)' : 'var(--text-dim)',
                      }}
                      className="tabular"
                    >
                      {l.variance > 0 ? `+${fmtStock(l.variance)}` : fmtStock(l.variance)}
                    </td>
                  </tr>
                ))}
                {viewed.lines.length === 0 && (
                  <tr>
                    <td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                      No variances on this adjustment.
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