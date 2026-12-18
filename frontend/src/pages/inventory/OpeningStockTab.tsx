import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listProducts, listWarehouses } from '../../api/masters';
import {
  createOpeningStock,
  createOpeningStockDraft,
  getCarryForward,
  getNextOpeningStockNumber,
  getOpeningStock,
  listOpeningStock,
  postOpeningStock,
  updateOpeningStock,
} from '../../api/inventory';
import type { OpeningStockStatus, ProductDto } from '../../api/types';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, toBsDate } from '../../lib/nepaliDate';
import { printOpeningStock } from '../../lib/printPurchase';
import { usePrintContext } from '../../lib/printFormat';

const BS_MONTH_SHORT = ['Bais', 'Jest', 'AshP', 'Shra', 'Bhad', 'AsHo', 'Kart', 'Mang', 'Pous', 'Magh', 'Falg', 'Chai'];

const STATUS_BADGE: Record<OpeningStockStatus, CSSProperties> = {
  Draft: { background: 'var(--gold-soft)', color: 'var(--gold-bright-text)' },
  Posted: { background: 'var(--success-soft)', color: 'var(--success)' },
};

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

function formattedBs(iso: string): string {
  return fmtBs(bsFromIso(iso));
}

// Fiscal calendar: FY runs from 1 July; label 82/83 → B.S. 2082/2083.
function fyLabelFor(iso: string): string {
  const d = new Date(`${iso}T00:00:00`);
  const bsStart = (d.getMonth() + 1 >= 7 ? d.getFullYear() : d.getFullYear() - 1) + 57;
  return `${String(bsStart % 100).padStart(2, '0')}/${String((bsStart + 1) % 100).padStart(2, '0')}`;
}

function previousFyLabel(iso: string): string {
  const d = new Date(`${iso}T00:00:00`);
  const bsStart = (d.getMonth() + 1 >= 7 ? d.getFullYear() : d.getFullYear() - 1) + 57;
  const prev = bsStart - 1;
  return `${String(prev % 100).padStart(2, '0')}/${String((prev + 1) % 100).padStart(2, '0')}`;
}

function fyOfVoucher(voucherNumber: string): string {
  return voucherNumber.slice(voucherNumber.lastIndexOf('-') + 1);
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

interface LineRow {
  productId: string;
  quantity: string;
  unitCost: string;
  /** Unit the quantity and rate were entered in. Absent = the product's own
   *  base unit, which is how rows from the server, Carry Forward and Load
   *  Items all arrive. */
  unitId?: string;
  /** Base units per 1 of that unit (the backend's convention). 1 for base. */
  factor?: number;
}

/** Unit options for one item: its base unit first, then its conversions —
 *  the same list the purchase entry offers, so someone opening stock can say
 *  "2 cartons" instead of converting to the base count in their head. */
function unitOptionsFor(product: ProductDto | undefined): { unitId: string; unitName: string; factor: number }[] {
  if (!product) return [];
  return [
    { unitId: product.unitId, unitName: product.unitName, factor: 1 },
    ...(product.unitConversions ?? []).map((c) => ({ unitId: c.unitId, unitName: c.unitName, factor: c.factor })),
  ];
}

/** What gets SAVED: the stock ledger always counts base units, so a quantity
 *  entered in a converted unit scales UP by the factor and its rate scales
 *  DOWN by the same factor — the pair cancels, so the value posted is
 *  exactly what was typed on screen. */
function toBase(quantity: string, unitCost: string, factor: number | undefined) {
  const f = factor && factor > 0 ? factor : 1;
  const qty = Number(quantity) || 0;
  const rate = Number(unitCost) || 0;
  return {
    quantity: Math.round(qty * f * 1000) / 1000,
    unitCost: f === 1 ? rate : Math.round((rate / f) * 10000) / 10000,
  };
}

export function OpeningStockTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const printCtx = usePrintContext();

  const currentFy = fyLabelFor(todayIso());
  const [mode, setMode] = useState<Mode>('new');
  const [formLocked, setFormLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [listSearch, setListSearch] = useState('');
  const [fyFilter, setFyFilter] = useState(currentFy);

  const [warehouseId, setWarehouseId] = useState('');
  const [groupKey, setGroupKey] = useState('');
  const [pickId, setPickId] = useState('');
  // Purchase-style add: pick an item, type its quantity, hit Add — the draft
  // row holds the not-yet-added line so the unit it is counted in is visible
  // while you type.
  const [draftQty, setDraftQty] = useState('');
  const [draftCost, setDraftCost] = useState('');
  const [draftUnitId, setDraftUnitId] = useState('');
  const [adIso, setAdIso] = useState(todayIso());
  const [bs, setBs] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [rows, setRows] = useState<LineRow[]>([]);
  const [loadedGroupKey, setLoadedGroupKey] = useState<string | null>(null);
  const [carryDraft, setCarryDraft] = useState(false);

  const warehousesQuery = useQuery({ queryKey: ['warehouses'], queryFn: () => listWarehouses() });
  const productsQuery = useQuery({ queryKey: ['products'], queryFn: () => listProducts() });
  const openingsQuery = useQuery({ queryKey: ['opening-stock'], queryFn: () => listOpeningStock() });
  const nextNumberQuery = useQuery({
    queryKey: ['opening-stock-next-number', adIso],
    queryFn: () => getNextOpeningStockNumber(adIso),
    enabled: mode === 'new' && !editingId,
    staleTime: 3000,
  });
  const openingQuery = useQuery({
    queryKey: ['opening-stock', selectedId],
    queryFn: () => getOpeningStock(selectedId!),
    enabled: !!selectedId,
  });

  const warehouses = warehousesQuery.data ?? [];
  const products = productsQuery.data ?? [];
  const openings = openingsQuery.data ?? [];
  const viewed = openingQuery.data ?? null;

  const stockedProducts = products.filter((p) => p.productType === 'Inventory' || p.productType === 'Consumable' || p.productType === 'Raw');
  const groups = Array.from(
    new Map(stockedProducts.filter((p): p is typeof p & { groupId: string } => !!p.groupId).map((p) => [p.groupId, p.groupName ?? 'Group'])).entries(),
  ).map(([id, name]) => ({ id, name }));
  const pickable = stockedProducts.filter((p) => (!groupKey || p.groupId === groupKey) && !rows.some((r) => r.productId === p.id));

  const allFys = Array.from(new Set(openings.map((o) => fyOfVoucher(o.voucherNumber))));
  const fyOptions = Array.from(new Set([currentFy, ...allFys])).sort((a, b) => b.localeCompare(a, undefined, { numeric: true }));
  const activeFy = fyOptions.includes(fyFilter) ? fyFilter : (allFys[0] ?? currentFy);

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['opening-stock'] });
    queryClient.invalidateQueries({ queryKey: ['stock-balances'] });
  }

  function resetEditor() {
    setWarehouseId('');
    setGroupKey('');
    setPickId('');
    setDraftQty('');
    setDraftCost('');
    setDraftUnitId('');
    setNarration('');
    setRows([]);
    setLoadedGroupKey(null);
    setCarryDraft(false);
    setEditingId(null);
    const iso = todayIso();
    setAdIso(iso);
    setBs(bsFromIso(iso));
    setFyFilter(fyLabelFor(iso));
  }

  function startNew() {
    resetEditor();
    setFormLocked(false);
    setSelectedId(null);
    setListSearch('');
    setMode('new');
  }

  function openList() {
    setSelectedId(null);
    setMode('list');
  }

  function openVoucher(id: string) {
    setSelectedId(id);
    setMode('view');
  }

  function removeRow(productId: string) {
    setRows((prev) => prev.filter((r) => r.productId !== productId));
  }

  /** Selecting an item seeds the draft with that product's own purchase
   *  price (per BASE unit) and its base unit — the quantity always starts
   *  fresh, exactly like the purchase entry. */
  function pickItemForDraft(productId: string) {
    setPickId(productId);
    setDraftQty('');
    const p = products.find((x) => x.id === productId);
    setDraftUnitId(p?.unitId ?? '');
    setDraftCost(p?.purchasePrice ? String(p.purchasePrice) : '');
  }

  /** Switching the unit re-expresses the rate that is already typed: the
   *  rate is per selected unit, so Rs.100/piece becomes Rs.1,200/carton
   *  (factor 12) — value stays put while only the unit label changes. */
  function onDraftUnitChange(unitId: string) {
    const opts = unitOptionsFor(products.find((x) => x.id === pickId));
    const oldFactor = opts.find((u) => u.unitId === draftUnitId)?.factor ?? 1;
    const newFactor = opts.find((u) => u.unitId === unitId)?.factor ?? 1;
    setDraftUnitId(unitId);
    if (draftCost && oldFactor !== newFactor) {
      setDraftCost(String(Math.round(((Number(draftCost) * newFactor) / oldFactor) * 100) / 100));
    }
  }

  /** Adds the drafted item as one line, remembering the unit it was entered
   *  in (the save step converts it to base units). */
  function addDraftRow() {
    if (!pickId) return;
    const qty = Number(draftQty);
    if (!qty || qty <= 0) {
      fail('Enter a quantity greater than zero before adding.');
      return;
    }
    if (rows.some((r) => r.productId === pickId)) {
      fail('That item is already in this voucher.');
      return;
    }
    const p = products.find((x) => x.id === pickId);
    const unitId = draftUnitId || p?.unitId || '';
    const factor = unitOptionsFor(p).find((u) => u.unitId === unitId)?.factor ?? 1;
    setRows((prev) => [
      ...prev,
      {
        productId: pickId,
        quantity: draftQty,
        unitCost: draftCost || (p?.purchasePrice ? String(p.purchasePrice) : ''),
        unitId,
        factor,
      },
    ]);
    setPickId('');
    setDraftQty('');
    setDraftCost('');
    setDraftUnitId('');
  }

  function resetRows() {
    setRows([]);
    setLoadedGroupKey(null);
  }

  function onGroupChange(value: string) {
    setGroupKey(value);
    setPickId('');
    if (loadedGroupKey !== null && loadedGroupKey !== value) {
      const items = stockedProducts.filter((p) => (!value || p.groupId === value));
      setRows(
        items.map((p) => ({
          productId: p.id,
          quantity: '',
          unitCost: p.purchasePrice ? String(p.purchasePrice) : '',
        })),
      );
      setLoadedGroupKey(value === '' ? null : value);
    }
  }

  function patchRow(productId: string, patch: Partial<LineRow>) {
    setRows((prev) => prev.map((r) => (r.productId === productId ? { ...r, ...patch } : r)));
  }

  const amountOf = (r: LineRow) => (Number(r.quantity) || 0) * (Number(r.unitCost) || 0);
  const totalValue = rows.reduce((s, r) => s + amountOf(r), 0);

  const loadItems = useMutation({
    mutationFn: async () => pickable,
    onSuccess: (items) => {
      if (items.length === 0) return;
      setRows((prev) => [
        ...prev,
        ...items.map((p) => ({
          productId: p.id,
          quantity: '',
          unitCost: p.purchasePrice ? String(p.purchasePrice) : '',
        })),
      ]);
      setLoadedGroupKey(groupKey === '' ? null : groupKey);
      const where = groupKey ? `from '${groups.find((g) => g.id === groupKey)?.name}'` : 'all groups';
      succeed(`Loaded ${items.length} item${items.length === 1 ? '' : 's'} (${where}). Enter the quantities to open with.`);
      setPickId('');
    },
    onError: fail,
  });

  const carryMutation = useMutation({
    mutationFn: () => getCarryForward(warehouseId, adIso),
    onSuccess: (preview) => {
      setWarehouseId(preview.warehouseId);
      setAdIso(preview.openingDate);
      setBs(bsFromIso(preview.openingDate));
      setRows((prev) => {
        const next = [...prev];
        for (const line of preview.lines) {
          const existing = next.findIndex((r) => r.productId === line.productId);
          if (existing >= 0) next[existing] = { productId: line.productId, quantity: String(line.quantity), unitCost: String(line.unitCost) };
          else next.push({ productId: line.productId, quantity: String(line.quantity), unitCost: String(line.unitCost) });
        }
        return next;
      });
      setLoadedGroupKey(null);
      setCarryDraft(true);
      if (preview.lines.length === 0) {
        succeed(`No closing stock was recorded for FY ${preview.previousFiscalYear} — enter this year's opening balances manually.`);
      } else {
        succeed(`Brought forward ${preview.lines.length} item${preview.lines.length === 1 ? '' : 's'} from FY ${preview.previousFiscalYear} — review, then save as a draft.`);
      }
    },
    onError: fail,
  });

  const save = useMutation({
    mutationFn: async () => {
      if (!warehouseId) throw new Error('Pick the warehouse opening this stock.');
      // Quantities are always posted in BASE units: a line entered in a
      // converted unit scales its quantity up and its rate down by the same
      // factor, so the value saved equals the value shown.
      const lines = rows
        .map((r) => ({ r, ...toBase(r.quantity, r.unitCost, r.factor) }))
        .filter((x) => x.quantity > 0)
        .map((x) => {
          if (x.unitCost < 0) throw new Error(`Rate for '${products.find((p) => p.id === x.r.productId)?.name ?? 'item'}' can't be negative.`);
          return { productId: x.r.productId, quantity: x.quantity, unitCost: x.unitCost };
        });
      if (lines.length === 0) throw new Error('Enter a quantity for at least one item.');
      const request = {
        warehouseId,
        openingDate: adIso,
        openingDateBs: fmtBs(bs),
        narration: narration.trim() || null,
        lines,
      };
      if (editingId) return updateOpeningStock(editingId, request);
      if (carryDraft) return createOpeningStockDraft(request);
      return createOpeningStock(request);
    },
    onSuccess: (created) => {
      invalidateList();
      setSelectedId(null);
      resetEditor();
      setMode('view');
      setSelectedId(created.id);
      if (created.status === 'Draft') succeed(`Voucher ${created.voucherNumber} saved as draft — review, then post.`);
      else succeed(`Opening stock ${created.voucherNumber} posted.`);
    },
    onError: fail,
  });

  const post = useMutation({
    mutationFn: () => postOpeningStock(selectedId!),
    onSuccess: (updated) => {
      invalidateList();
      setSelectedId(null);
      setMode('view');
      setSelectedId(updated.id);
      succeed(`Opening stock ${updated.voucherNumber} posted.`);
    },
    onError: fail,
  });

  function editDraft() {
    if (!viewed) return;
    const iso = viewed.openingDate;
    setSelectedId(null);
    setWarehouseId(viewed.warehouseId);
    setAdIso(iso);
    setBs(viewed.openingDateBs
      ? (() => {
          const [y, m, d] = viewed.openingDateBs.split('/');
          return { year: Number(y), month: Number(m), day: Number(d) };
        })()
      : bsFromIso(iso));
    setNarration(viewed.narration ?? '');
    setRows(viewed.lines.map((l) => ({ productId: l.productId, quantity: String(l.quantity), unitCost: String(l.unitCost) })));
    setEditingId(viewed.id);
    setCarryDraft(true);
    setMode('new');
  }

  const filtered = openings.filter((o) => {
    const matchesFy = fyOfVoucher(o.voucherNumber) === activeFy;
    const matchesSearch = [o.voucherNumber, o.warehouseName, formatDate(o.openingDate), formattedBs(o.openingDate), o.status]
      .join(' ')
      .toLowerCase()
      .includes(listSearch.toLowerCase());
    return matchesFy && matchesSearch;
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />

      <PageActionBar title="Opening Stock">
        {mode === 'view' && viewed && (
          <button
            className="btn btn-ghost"
            onClick={() => printOpeningStock(viewed, { company: printCtx.company, config: printCtx.configFor('OpeningStock') })}
          >
            Print
          </button>
        )}
        <button
          className={mode === 'new' ? 'btn btn-primary' : 'btn btn-ghost'}
          title={mode === 'new' && formLocked && !editingId ? 'Click to enable data entry' : 'Start a fresh Opening Stock entry'}
          onClick={startNew}
        >
          New Opening Stock
        </button>
        <button className={`btn ${mode === 'list' ? 'btn-primary' : 'btn-ghost'}`} onClick={openList}>
          Voucher List
        </button>
      </PageActionBar>

      {mode === 'new' && (
        <div className="pur-form">
          <fieldset disabled={formLocked && !editingId} style={{ display: 'contents', border: 0, padding: 0, margin: 0, minWidth: 0 }}>
            <div className="pur-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                  Voucher No.
                </span>
                <span className="page-invoice-no">
                  {editingId
                    ? openings.find((o) => o.id === editingId)?.voucherNumber ?? '…'
                    : nextNumberQuery.data?.voucherNumber ?? '…'}
                </span>
                <span className="chip">{fyLabelFor(adIso)}</span>
                {editingId && (
                  <span className="badge" style={{ ...STATUS_BADGE.Draft, marginLeft: 4 }}>
                    Draft
                  </span>
                )}
              </div>
              <button className="close-x" title="Close" onClick={openList}>
                ✕
              </button>
            </div>

            <div className="pur-kv" style={{ gridTemplateColumns: '1.2fr 1fr 1fr 2fr' }}>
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

            <div className="muted" style={{ fontSize: 12, padding: '0 2px' }}>
              Pick an item above, choose its unit, type the quantity and press Add — one line at a time, exactly like the purchase entry.
              Load Items and Reset sit top right; Carry Forward brings the previous year across as a draft.
              Quantities saved in a converted unit (e.g. cartons) are posted to stock in the item's base unit — the value you see is the value that saves.
            </div>

            <div className="pur-body">
              <div className="pur-left">
                <div className="pur-items" style={{ flex: 1, minHeight: 0 }}>
                  <div className="pur-items-head">
                    <span>Items ({rows.length})</span>
                    {/* Load Items lives here, top-right: the bulk group load
                        stays available, but the normal way to add is the row
                        below — pick an item, type its quantity, Add. */}
                    <span style={{ display: 'flex', alignItems: 'center', gap: 8, fontWeight: 400 }}>
                      <select
                        className="input"
                        style={{ width: 150, padding: '5px 8px', fontSize: 12 }}
                        value={groupKey}
                        onChange={(e) => onGroupChange(e.target.value)}
                        title="Which items the picker and Load Items offer"
                      >
                        <option value="">All Groups</option>
                        {groups.map((g) => (
                          <option key={g.id} value={g.id}>
                            {g.name}
                          </option>
                        ))}
                      </select>
                      <button
                        type="button"
                        className="btn btn-ghost"
                        style={{ padding: '4px 8px', fontSize: 11.5 }}
                        disabled={pickable.length === 0 || loadItems.isPending}
                        onClick={() => loadItems.mutate()}
                        title="Add every item of this group at once"
                      >
                        {loadItems.isPending ? <span className="spinner" /> : 'Load Items'}
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost"
                        style={{ padding: '4px 8px', fontSize: 11.5 }}
                        disabled={rows.length === 0}
                        onClick={resetRows}
                        title="Clear every added line"
                      >
                        Reset
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost"
                        style={{ padding: '4px 8px', fontSize: 11.5 }}
                        disabled={!warehouseId || carryMutation.isPending}
                        onClick={() => carryMutation.mutate()}
                      >
                        {carryMutation.isPending ? <span className="spinner" /> : `Carry Forward Previous Year (${previousFyLabel(adIso)})`}
                      </button>
                    </span>
                  </div>

                  {/* Purchase-style add row: item → unit → quantity → rate →
                      Add, one line at a time. The unit is chosen BEFORE the
                      quantity (base unit first, then any conversions) so
                      nobody has to guess what the number is counted in; the
                      save step converts to base units, keeping the value. */}
                  <div className="pur-addrow">
                    <select className="input" value={pickId} onChange={(e) => pickItemForDraft(e.target.value)}>
                      <option value="">Select an item…</option>
                      {pickable.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.name}
                        </option>
                      ))}
                    </select>
                    <select
                      className="input"
                      style={{ width: 120 }}
                      value={draftUnitId}
                      disabled={!pickId}
                      onChange={(e) => onDraftUnitChange(e.target.value)}
                    >
                      {unitOptionsFor(products.find((x) => x.id === pickId)).map((u) => (
                        <option key={u.unitId} value={u.unitId}>
                          {u.unitName}
                        </option>
                      ))}
                    </select>
                    <input
                      className="input"
                      style={{ width: 110 }}
                      inputMode="decimal"
                      placeholder="Quantity"
                      value={draftQty}
                      disabled={!pickId}
                      onChange={(e) => setDraftQty(e.target.value)}
                    />
                    <input
                      className="input"
                      style={{ width: 120 }}
                      inputMode="decimal"
                      placeholder="Rate"
                      value={draftCost}
                      disabled={!pickId}
                      onChange={(e) => setDraftCost(e.target.value)}
                    />
                    <span className="tabular muted" style={{ fontSize: 12, minWidth: 90, textAlign: 'right' }}>
                      {Number(draftQty) > 0 ? formatRs((Number(draftQty) || 0) * (Number(draftCost) || 0)) : '—'}
                    </span>
                    <button
                      type="button"
                      className="btn btn-ghost"
                      style={{ padding: '6px 12px' }}
                      disabled={!pickId || rows.some((r) => r.productId === pickId)}
                      onClick={addDraftRow}
                    >
                      Add +
                    </button>
                  </div>
                  <div className="pur-list-wrap">
                    <table className="doc-lines-table">
                      <thead>
                        <tr>
                          <th>Item</th>
                          <th>Unit</th>
                          <th style={{ textAlign: 'right' }}>Quantity</th>
                          <th style={{ textAlign: 'right' }}>Unit Cost (Rs.)</th>
                          <th style={{ textAlign: 'right' }}>Amount</th>
                          <th style={{ width: 46 }} />
                        </tr>
                      </thead>
                      <tbody>
                        {rows.map((r) => {
                          const product = products.find((p) => p.id === r.productId);
                          return (
                            <tr key={r.productId}>
                              <td style={{ color: 'var(--text)' }}>{product?.name ?? '—'}</td>
                              <td className="muted">
                                {r.unitId
                                  ? unitOptionsFor(product).find((u) => u.unitId === r.unitId)?.unitName ?? product?.unitName ?? '—'
                                  : product?.unitName ?? '—'}
                              </td>
                              <td style={{ textAlign: 'right', width: 150 }}>
                                <input className="input" style={{ width: '100%' }} inputMode="decimal" value={r.quantity} placeholder="0" onChange={(e) => patchRow(r.productId, { quantity: e.target.value })} />
                              </td>
                              <td style={{ textAlign: 'right', width: 150 }}>
                                <input className="input" style={{ width: '100%' }} inputMode="decimal" value={r.unitCost} placeholder="0" onChange={(e) => patchRow(r.productId, { unitCost: e.target.value })} />
                              </td>
                              <td style={{ textAlign: 'right' }} className="tabular">{formatRs(amountOf(r))}</td>
                              <td style={{ textAlign: 'center' }}>
                                <button type="button" className="chip-x" title="Remove" onClick={() => removeRow(r.productId)}>
                                  ✕
                                </button>
                              </td>
                            </tr>
                          );
                        })}
                        {rows.length === 0 && (
                          <tr>
                            <td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                              No items added yet — pick an item above, type its quantity and press Add.
                            </td>
                          </tr>
                        )}
                      </tbody>
                    </table>
                  </div>
                </div>
              </div>
              <div className="pur-side">
                <div className="bill-summary">
                  <div className="srow">
                    <span>Items</span>
                    <span className="tabular">{rows.length}</span>
                  </div>
                  <div className="srow total">
                    <span>Total Value</span>
                    <span className="val tabular">Rs. {formatRs(totalValue)}</span>
                  </div>
                </div>
                <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                    disabled={save.isPending || !warehouseId || rows.length === 0}
                    onClick={() => save.mutate()}
                  >
                    {save.isPending ? <span className="spinner" /> : editingId ? 'Save Draft' : carryDraft ? 'Save as Draft' : 'Save & Post Opening Stock'}
                  </button>
                </div>
              </div>
            </div>
          </fieldset>
        </div>
      )}

      {mode === 'list' && (
        <div className="doc-form os-edit">
          <div className="form-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <div className="form-card-title">Vouchers</div>
              <span className="chip os-chip">{activeFy}</span>
              <span className="muted" style={{ fontSize: 12 }}>{filtered.length} voucher{filtered.length === 1 ? '' : 's'}</span>
            </div>
          </div>

          <div className="os-runbar">
            <span className="search-pill" style={{ flex: 1, borderRadius: 12 }}>
              <input placeholder="Search by voucher no., warehouse, date or status…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
            </span>
            <select className="input" style={{ width: 120 }} value={activeFy} onChange={(e) => setFyFilter(e.target.value)}>
              {fyOptions.map((fy) => (
                <option key={fy} value={fy}>
                  FY {fy}
                </option>
              ))}
            </select>
          </div>

          <div className="os-scroll">
            <table className="os-table">
              <thead>
                <tr>
                  <th>Voucher #</th>
                  <th>Warehouse</th>
                  <th>Date (A.D.)</th>
                  <th>Date (B.S.)</th>
                  <th style={{ textAlign: 'right' }}>Items</th>
                  <th style={{ textAlign: 'right' }}>Total Value</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((o) => (
                  <tr key={o.id} className="row-clickable" onClick={() => openVoucher(o.id)} title="Open in view">
                    <td className="os-num">{o.voucherNumber}</td>
                    <td>{o.warehouseName}</td>
                    <td>{formatDate(o.openingDate)}</td>
                    <td>{o.openingDateBs ?? formattedBs(o.openingDate)}</td>
                    <td className="os-amt">{o.lines.length}</td>
                    <td className="os-amt">{formatRs(o.totalValue)}</td>
                    <td>
                      <span className="badge" style={STATUS_BADGE[o.status]}>
                        {o.status}
                      </span>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && (
                  <tr className="os-empty">
                    <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 34 }}>
                      {listSearch
                        ? 'No vouchers match your search.'
                        : `No opening stock vouchers saved in FY ${activeFy} yet. Switch fiscal year above or create a new voucher.`}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {mode === 'view' && viewed && (
        <div className="doc-form os-edit">
          <div className="form-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <span className="page-invoice-no">{viewed.voucherNumber}</span>
              <span className="chip os-chip">{fyOfVoucher(viewed.voucherNumber)}</span>
              <span className="badge" style={STATUS_BADGE[viewed.status]}>
                {viewed.status}
              </span>
            </div>
          </div>

          <div className="os-runbar">
            <span className="os-note">
              {viewed.warehouseName} · {formatDate(viewed.openingDate)} (A.D.) · {viewed.openingDateBs ?? formattedBs(viewed.openingDate)} (B.S.)
            </span>
            {viewed.narration ? <span className="doc-note"><b>Narration:</b> {viewed.narration}</span> : null}
          </div>

          <div className="os-scroll">
            <table className="os-table view-lines">
              <thead>
                <tr>
                  <th>Item</th>
                  <th>Unit</th>
                  <th style={{ textAlign: 'right' }}>Quantity</th>
                  <th style={{ textAlign: 'right' }}>Unit Cost (Rs.)</th>
                  <th style={{ textAlign: 'right' }}>Amount</th>
                </tr>
              </thead>
              <tbody>
                {viewed.lines.map((l) => (
                  <tr key={l.id}>
                    <td className="os-name">{l.productName}</td>
                    <td className="muted">{products.find((p) => p.id === l.productId)?.unitName ?? '—'}</td>
                    <td className="os-amt">{l.quantity}</td>
                    <td className="os-amt">{formatRs(l.unitCost)}</td>
                    <td className="os-amt">{formatRs(l.quantity * l.unitCost)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="os-foot">
            <div className="os-totals">
              <span>
                Total Value: <b className="big">Rs. {formatRs(viewed.totalValue)}</b>
              </span>
            </div>
            {viewed.status === 'Draft' && (
              <div style={{ display: 'flex', gap: 8 }}>
                <button className="btn btn-ghost" onClick={editDraft}>
                  Edit Draft
                </button>
                <button className="btn btn-primary" disabled={post.isPending} onClick={() => post.mutate()}>
                  {post.isPending ? <span className="spinner" /> : 'Post Voucher'}
                </button>
              </div>
            )}
          </div>
        </div>
      )}

      {mode === 'view' && selectedId && !viewed && (
        <div className="doc-form os-edit" style={{ alignItems: 'center', justifyContent: 'center' }}>
          <span className="spinner" />
          <span className="muted">Loading voucher…</span>
        </div>
      )}
    </div>
  );
}