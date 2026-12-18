import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listProducts, listWarehouses } from '../../api/masters';
import {
  addTransferLine,
  cancelTransfer,
  confirmTransfer,
  createTransfer,
  getBalances,
  getNextTransferNumber,
  getTransfer,
  listTransfers,
  postTransfer,
  removeTransferLine,
  updateTransferHeader,
  updateTransferLine,
} from '../../api/inventory';
import type { StockTransferDto } from '../../api/types';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, fromBsDate, isoToBsStr, toBsDate } from '../../lib/nepaliDate';
import { printStockTransfer } from '../../lib/printPurchase';
import { usePrintContext } from '../../lib/printFormat';

const BS_MONTH_SHORT = ['Bais', 'Jest', 'AshP', 'Shra', 'Bhad', 'AsHo', 'Kart', 'Mang', 'Pous', 'Magh', 'Falg', 'Chai'];

const STATUS_BADGE: Record<StockTransferDto['status'], CSSProperties> = {
  Draft: { background: 'var(--gold-soft)', color: 'var(--gold-bright-text)' },
  InTransit: { background: 'rgba(56,139,253,.14)', color: '#5aa7ff' },
  Completed: { background: 'var(--success-soft)', color: 'var(--success)' },
  Cancelled: { background: 'var(--surface2)', color: 'var(--text-faint)' },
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

const GRID = '1.5fr 0.9fr 0.6fr 42px';

function fmtStock(n: number): string {
  return n.toLocaleString(undefined, { maximumFractionDigits: 4 });
}

function AvailableStockDisplay({ value, name, hint, message }: { value: number | null; name: string; hint: string; message?: string }) {
  return (
    <div
      className="input"
      style={{
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'space-between',
        gap: 8,
        minHeight: 28,
        cursor: 'default',
      }}
      title="Stock available at the source warehouse, in the selected unit"
    >
      {message ? (
        <span style={{ color: 'var(--danger, #e5484d)', fontWeight: 700, fontSize: 12 }}>{message}</span>
      ) : value === null ? (
        <span style={{ color: 'var(--text-faint)' }}>{hint}</span>
      ) : (
        <>  <span className="tabular" style={{ fontWeight: 700 }}>
            {fmtStock(value)}
          </span>
          <span style={{ fontSize: 11.5, color: 'var(--text-dim)', textTransform: 'none' }}>{name}</span>
        </>
      )}
    </div>
  );
}

interface UnitOption {
  unitId: string;
  unitName: string;
}

interface ProductLookup {
  id: string;
  name: string;
  unitId: string;
  unitName: string;
  unitConversions?: UnitOption[];
}

function allowedUnitsFor(products: ProductLookup[], productId: string): UnitOption[] {
  const product = products.find((p) => p.id === productId);
  if (!product) return [];
  return [
    { unitId: product.unitId, unitName: product.unitName },
    ...(product.unitConversions ?? []).map((c) => ({ unitId: c.unitId, unitName: c.unitName })),
  ];
}

interface DraftLine {
  key: string;
  id?: string;
  productId: string;
  productName: string;
  unitId: string;
  qty: string;
}

function emptyDraft(): DraftLine {
  return { key: 'draft', productId: '', productName: '', unitId: '', qty: '' };
}

interface EditState {
  fromWarehouseId: string;
  toWarehouseId: string;
  adIso: string;
  bs: BsParts;
  narration: string;
  removedIds: string[];
  lines: DraftLine[];
  draft: DraftLine;
}

function emptyEdit(): EditState {
  const iso = todayIso();
  return {
    fromWarehouseId: '',
    toWarehouseId: '',
    adIso: iso,
    bs: bsFromIso(iso),
    narration: '',
    removedIds: [],
    lines: [],
    draft: emptyDraft(),
  };
}

type Mode = 'new' | 'list' | 'view' | 'edit';

export function StockTransferTab() {
  const queryClient = useQueryClient();
  const printCtx = usePrintContext();
  const { banner, fail, succeed, clear } = useBanner();

  const [mode, setMode] = useState<Mode>('new');
  const [formLocked, setFormLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [listSearch, setListSearch] = useState('');

  const [fromWarehouseId, setFromWarehouseId] = useState('');
  const [toWarehouseId, setToWarehouseId] = useState('');
  const [adIso, setAdIso] = useState(todayIso());
  const [bs, setBs] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [draft, setDraft] = useState<DraftLine>(() => emptyDraft());

  const [edit, setEdit] = useState<EditState>(() => emptyEdit());

  const warehousesQuery = useQuery({ queryKey: ['warehouses'], queryFn: () => listWarehouses() });
  const productsQuery = useQuery({ queryKey: ['products'], queryFn: () => listProducts() });
  const transfersQuery = useQuery({ queryKey: ['stock-transfers'], queryFn: () => listTransfers() });
  const transferQuery = useQuery({ queryKey: ['stock-transfer', selectedId], queryFn: () => getTransfer(selectedId!), enabled: !!selectedId });
  const nextNumberQuery = useQuery({
    queryKey: ['stock-transfer-next-number', adIso],
    queryFn: () => getNextTransferNumber(adIso),
    enabled: mode === 'new',
    staleTime: 3000,
  });

  const sourceWarehouseId = mode === 'edit' ? edit.fromWarehouseId : fromWarehouseId;
  const balancesQuery = useQuery({
    queryKey: ['stock-balances', sourceWarehouseId],
    queryFn: () => getBalances(sourceWarehouseId),
    enabled: !!sourceWarehouseId && (mode === 'new' || mode === 'edit'),
  });

  const stockByProduct: Record<string, number> = {};
  for (const b of balancesQuery.data ?? []) stockByProduct[b.productId] = b.balance;

  function availableStockFor(productId: string, unitId: string): { value: number; name: string } | null {
    if (!sourceWarehouseId || !productId) return null;
    const product = productsIn.find((p) => p.id === productId);
    if (!product) return null;
    const base = stockByProduct[productId] ?? 0;
    let value = base;
    let name = product.unitName;
    if (unitId && unitId !== product.unitId) {
      const conv = (product.unitConversions ?? []).find((c) => c.unitId === unitId);
      if (conv && conv.factor > 0) {
        value = base / conv.factor;
        name = conv.unitName;
      }
    }
    return { value, name };
  }

  function blockedNoStock(productId: string): boolean {
    return !!sourceWarehouseId && !!productId && balancesQuery.isSuccess && (stockByProduct[productId] ?? 0) <= 0;
  }

  function exceedsStock(d: DraftLine): boolean {
    const available = availableStockFor(d.productId, d.unitId);
    return !!available && Number(d.qty) > 0 && Number(d.qty) > available.value;
  }

  function stockDanger(d: DraftLine): string {
    if (blockedNoStock(d.productId)) return 'No stock available at the source.';
    const a = availableStockFor(d.productId, d.unitId);
    if (a && exceedsStock(d)) return `Only ${fmtStock(a.value)} ${a.name} available — requested ${d.qty}.`;
    return '';
  }

  const warehouses = warehousesQuery.data ?? [];
  const productsIn = (productsQuery.data ?? []).filter(
    (p) => p.productType === 'Inventory' || p.productType === 'Consumable' || p.productType === 'Raw',
  );
  const transfers = transfersQuery.data ?? [];
  const tr = transferQuery.data ?? null;

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['stock-transfers'] });
  }
  function refreshDetail(id: string) {
    queryClient.invalidateQueries({ queryKey: ['stock-transfer', id] });
    invalidateList();
  }

  function resetNew() {
    setFromWarehouseId('');
    setToWarehouseId('');
    setNarration('');
    const iso = todayIso();
    setAdIso(iso);
    setBs(bsFromIso(iso));
    setLines([]);
    setDraft(emptyDraft());
  }

  function startNew() {
    resetNew();
    setSelectedId(null);
    setListSearch('');
    setFormLocked(false);
    setMode('new');
  }

  // Fresh new-entry form that stays LOCKED — used by the list close button so
  // data entry only opens via the explicit "New" button.
  function resetLocked() {
    resetNew();
    setSelectedId(null);
    setListSearch('');
    setFormLocked(true);
    setMode('new');
  }

  function openList() {
    setSelectedId(null);
    setListSearch('');
    setMode('list');
  }

  function openTransfer(id: string) {
    if (!id) return;
    setSelectedId(id);
    setMode('view');
  }

  function onAdChange(iso: string) {
    setAdIso(iso);
    setBs(bsFromIso(iso));
  }

  function onBsPatch(patch: Partial<BsParts>) {
    const next = patchBs(bs, patch);
    setBs(next);
    const iso = fromBsDate(next.year, next.month, next.day);
    if (iso) setAdIso(iso);
  }

  function onEditAdChange(iso: string) {
    setEdit((s) => ({ ...s, adIso: iso, bs: bsFromIso(iso) }));
  }

  function onEditBsPatch(patch: Partial<BsParts>) {
    setEdit((s) => {
      const next = patchBs(s.bs, patch);
      const iso = fromBsDate(next.year, next.month, next.day);
      return { ...s, bs: next, adIso: iso ?? s.adIso };
    });
  }

  function seedEdit(t: StockTransferDto) {
    setEdit({
      fromWarehouseId: t.fromWarehouseId,
      toWarehouseId: t.toWarehouseId,
      adIso: t.transferDate,
      bs: bsFromIso(t.transferDate),
      narration: t.narration ?? '',
      removedIds: [],
      lines: t.lines.map((l) => ({
        key: l.id,
        id: l.id,
        productId: l.productId,
        productName: l.productName,
        unitId: l.unitId,
        qty: String(l.quantity),
      })),
      draft: emptyDraft(),
    });
  }

  function enterEdit() {
    if (!tr) return;
    seedEdit(tr);
    setMode('edit');
  }

  function patchDraftProduct(productId: string) {
    const product = productsIn.find((p) => p.id === productId);
    setDraft((d) => ({ ...d, productId, productName: product?.name ?? '', unitId: product?.unitId ?? '' }));
  }

  function pushNewLine() {
    const d = draft;
    if (!d.productId || !d.unitId) {
      fail('Pick an item and its unit before adding the line.');
      return;
    }
    if (blockedNoStock(d.productId)) {
      const product = productsIn.find((p) => p.id === d.productId);
      fail(`'${product?.name ?? 'The item'}' has no stock at the source warehouse — can't transfer it.`);
      return;
    }
    if (exceedsStock(d)) {
      const available = availableStockFor(d.productId, d.unitId)!;
      const product = productsIn.find((p) => p.id === d.productId);
      fail(`'${product?.name ?? 'The item'}' only has ${fmtStock(available.value)} ${available.name} available at the source — can't transfer ${d.qty}.`);
      return;
    }
    if (Number(d.qty) <= 0) {
      fail('Quantity must be greater than zero.');
      return;
    }
    if (fromWarehouseId && fromWarehouseId === toWarehouseId) {
      fail('The "from" and "to" warehouses must be different.');
      return;
    }
    setLines((prev) => [...prev, { ...d, key: `new-${Date.now()}-${Math.random().toString(36).slice(2, 7)}` }]);
    setDraft(emptyDraft());
  }

  function changeLine(idx: number, patch: Partial<DraftLine>) {
    setLines((prev) => prev.map((l, i) => (i === idx ? { ...l, ...patch } : l)));
  }

  function removeNewLine(idx: number) {
    setLines((prev) => prev.filter((_, i) => i !== idx));
  }

  function pushEditLine() {
    const d = edit.draft;
    if (!d.productId || !d.unitId) {
      fail('Pick an item and its unit before adding the line.');
      return;
    }
    if (blockedNoStock(d.productId)) {
      const product = productsIn.find((p) => p.id === d.productId);
      fail(`'${product?.name ?? 'The item'}' has no stock at the source warehouse — can't transfer it.`);
      return;
    }
    if (exceedsStock(d)) {
      const available = availableStockFor(d.productId, d.unitId)!;
      const product = productsIn.find((p) => p.id === d.productId);
      fail(`'${product?.name ?? 'The item'}' only has ${fmtStock(available.value)} ${available.name} available at the source — can't transfer ${d.qty}.`);
      return;
    }
    if (Number(d.qty) <= 0) {
      fail('Quantity must be greater than zero.');
      return;
    }
    setEdit((s) => ({
      ...s,
      lines: [...s.lines, { ...d, key: `add-${Date.now()}-${Math.random().toString(36).slice(2, 7)}` }],
      draft: emptyDraft(),
    }));
  }

  function changeEditLine(idx: number, patch: Partial<DraftLine>) {
    setEdit((s) => ({ ...s, lines: s.lines.map((l, i) => (i === idx ? { ...l, ...patch } : l)) }));
  }

  function removeEditLine(idx: number) {
    setEdit((s) => {
      const line = s.lines[idx];
      const rest = s.lines.filter((_, i) => i !== idx);
      const removedIds = line.id ? [...s.removedIds, line.id] : s.removedIds;
      return { ...s, lines: rest, removedIds };
    });
  }

  const saveNew = useMutation({
    mutationFn: async () => {
      if (!fromWarehouseId || !toWarehouseId) throw new Error('Select both a source and a destination warehouse.');
      if (fromWarehouseId === toWarehouseId) throw new Error('The source and destination warehouses must be different.');
      if (lines.length === 0) throw new Error('Add at least one line item.');
      let current = await createTransfer({
        fromWarehouseId,
        toWarehouseId,
        transferDate: adIso,
        transferDateBs: isoToBsStr(adIso),
        narration: narration.trim() || null,
      });
      for (const l of lines) {
        current = await addTransferLine(current.id, {
          productId: l.productId,
          unitId: l.unitId,
          quantity: Number(l.qty) || 0,
        });
      }
      return await postTransfer(current.id);
    },
    onSuccess: (sent) => {
      invalidateList();
      setSelectedId(sent.id);
      resetNew();
      setMode('list');
      printStockTransfer(sent, { company: printCtx.company, config: printCtx.configFor('StockTransfer') });
      succeed(`Transfer ${sent.transferNumber} sent — awaiting the receiver's confirmation.`);
    },
    onError: fail,
  });

  const saveEdits = useMutation({
    mutationFn: async () => {
      if (!selectedId) throw new Error('No transfer open.');
      if (!edit.fromWarehouseId || !edit.toWarehouseId) throw new Error('Select both a source and a destination warehouse.');
      if (edit.fromWarehouseId === edit.toWarehouseId) throw new Error('The source and destination warehouses must be different.');
      await updateTransferHeader(selectedId, {
        fromWarehouseId: edit.fromWarehouseId,
        toWarehouseId: edit.toWarehouseId,
        transferDate: edit.adIso,
        transferDateBs: isoToBsStr(edit.adIso),
        narration: edit.narration.trim() || null,
      });
      for (const lineId of edit.removedIds) await removeTransferLine(selectedId, lineId);
      for (const l of edit.lines) {
        const payload = { unitId: l.unitId, quantity: Number(l.qty) || 0 };
        if (l.id) await updateTransferLine(selectedId, l.id, payload);
        else if (l.productId) await addTransferLine(selectedId, { productId: l.productId, ...payload });
      }
      const updated = await getTransfer(selectedId);
      return updated;
    },
    onSuccess: () => {
      invalidateList();
      setMode('list');
      succeed('Transfer updated.');
    },
    onError: fail,
  });

  const postMutation = useMutation({
    mutationFn: () => postTransfer(selectedId!),
    onSuccess: (updated) => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed(`Transfer ${updated.transferNumber} sent — awaiting the receiver's confirmation.`);
    },
    onError: fail,
  });

  const confirmMutation = useMutation({
    mutationFn: () => confirmTransfer(selectedId!),
    onSuccess: (updated) => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed(`Transfer ${updated.transferNumber} received and confirmed — stock moved.`);
    },
    onError: fail,
  });

  const cancelMutation = useMutation({
    mutationFn: () => cancelTransfer(selectedId!),
    onSuccess: (updated) => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed(`Transfer ${updated.transferNumber} cancelled.`);
    },
    onError: fail,
  });

  const storedBs = (t: StockTransferDto) => t.transferDateBs || isoToBsStr(t.transferDate);

  const filtered = transfers.filter((t) => {
    const q = listSearch.trim().toLowerCase();
    if (!q) return true;
    return (
      t.transferNumber.toLowerCase().includes(q) ||
      t.fromWarehouseName.toLowerCase().includes(q) ||
      t.toWarehouseName.toLowerCase().includes(q) ||
      t.transferDate.includes(q) ||
      (t.transferDateBs ?? '').toLowerCase().includes(q) ||
      t.status.toLowerCase().includes(q)
    );
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />

      <PageActionBar title="Stock Transfer">
        <button
          className={mode === 'new' ? 'btn btn-primary' : 'btn btn-ghost'}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Stock Transfer'}
          onClick={startNew}
        >
          New Transfer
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
                  Transfer Note No.
                </span>
                <span className="page-invoice-no">{nextNumberQuery.data?.transferNumber ?? '…'}</span>
              </div>
            </div>

            <div className="pur-kv" style={{ gridTemplateColumns: '150px 150px 0.9fr 0.9fr' }}>
              <div className="field">
                <label>From Warehouse</label>
                <select className="input" value={fromWarehouseId} onChange={(e) => setFromWarehouseId(e.target.value)}>
                  <option value="">Select source…</option>
                  {warehouses.map((w) => (
                    <option key={w.id} value={w.id}>
                      {w.name}
                    </option>
                  ))}
                </select>
              </div>
              <div className="field">
                <label>To Warehouse</label>
                <select className="input" value={toWarehouseId} onChange={(e) => setToWarehouseId(e.target.value)}>
                  <option value="">Select destination…</option>
                  {warehouses.map((w) => (
                    <option key={w.id} value={w.id}>
                      {w.name}
                    </option>
                  ))}
                </select>
              </div>
              <div className="field">
                <label>Transfer Date (B.S.)</label>
                <BsDateField parts={bs} onPatch={onBsPatch} />
              </div>
              <div className="field">
                <label>Transfer Date (A.D.)</label>
                <input className="input" type="date" value={adIso} onChange={(e) => onAdChange(e.target.value)} />
              </div>
            </div>

            <div className="pur-kv2" style={{ gridTemplateColumns: '1fr 1fr' }}>
              <div className="field">
                <label>Narration</label>
                <input
                  className="input"
                  value={narration}
                  onChange={(e) => setNarration(e.target.value)}
                  placeholder="Optional note about this transfer"
                />
              </div>
              <div className="field">
                <label>Available Stock</label>
                <AvailableStockDisplay
                  value={availableStockFor(draft.productId, draft.unitId)?.value ?? null}
                  name={availableStockFor(draft.productId, draft.unitId)?.name ?? ''}
                  message={stockDanger(draft)}
                  hint={!sourceWarehouseId ? 'Select a source warehouse first…' : 'Select an item…'}
                />
              </div>
            </div>

            <div className="pur-body">
              <div className="pur-left">
                <div className="pur-entry">
                  <div className="pur-entry-head" style={{ gridTemplateColumns: GRID }}>
                    <span>Item</span>
                    <span>Unit</span>
                    <span>Qty</span>
                    <span />
                  </div>
                  <div className="pur-foot-row" style={{ gridTemplateColumns: GRID }}>
                    <select
                      className="input"
                      value={draft.productId}
                      onChange={(e) => patchDraftProduct(e.target.value)}
                    >
                      <option value="">Select item…</option>
                      {productsIn.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.name}
                        </option>
                      ))}
                    </select>
                    <select
                      className="input"
                      value={draft.unitId}
                      disabled={!draft.productId}
                      onChange={(e) => setDraft((d) => ({ ...d, unitId: e.target.value }))}
                    >
                      {draft.productId && allowedUnitsFor(productsIn, draft.productId).map((u) => (
                        <option key={u.unitId} value={u.unitId}>
                          {u.unitName}
                        </option>
                      ))}
                      {!draft.productId && <option value="">Item first</option>}
                    </select>
                    <input
                      className="input"
                      type="number"
                      step="0.001"
                      value={draft.qty}
                      onChange={(e) => setDraft((d) => ({ ...d, qty: e.target.value }))}
                    />
                    <button
                      className="line-btn add"
                      title="Add line"
                      disabled={!draft.productId || !draft.unitId}
                      onClick={pushNewLine}
                    >
                      +
                    </button>
                  </div>
                </div>

                <div className="pur-items">
                  <div className="pur-items-head">
                    <span>Items ({lines.length})</span>
                  </div>
                  <div className="pur-list-wrap">
                    {lines.length === 0 && (
                      <div className="empty-state" style={{ padding: '40px 20px' }}>
                        <span className="muted">No items added yet.</span>
                      </div>
                    )}
                    <div style={{ height: '100%', overflowY: 'auto' }}>
                      {lines.map((l, i) => (
                        <div key={l.key} className="pur-row" style={{ gridTemplateColumns: GRID }}>
                          <div className="pur-name" title={l.productName}>
                            {l.productName}
                          </div>
                          <div style={{ fontSize: 11.5, color: 'var(--text-dim)' }}>
                            {allowedUnitsFor(productsIn, l.productId).find((u) => u.unitId === l.unitId)?.unitName ?? '—'}
                          </div>
                          <input
                            className="input"
                            type="number"
                            step="0.001"
                            value={l.qty}
                            onChange={(e) => changeLine(i, { qty: e.target.value })}
                          />
                          <button className="line-btn" title="Remove line" onClick={() => removeNewLine(i)}>
                            ✕
                          </button>
                        </div>
                      ))}
                    </div>
                  </div>
                </div>
              </div>

              <div className="pur-side">
                <div className="bill-summary">
                  <div className="srow">
                    <span>From</span>
                    <span className="tabular" style={{ textAlign: 'right' }}>
                      {warehouses.find((w) => w.id === fromWarehouseId)?.name ?? '—'}
                    </span>
                  </div>
                  <div className="srow">
                    <span>To</span>
                    <span className="tabular" style={{ textAlign: 'right' }}>
                      {warehouses.find((w) => w.id === toWarehouseId)?.name ?? '—'}
                    </span>
                  </div>
                  <div className="srow">
                    <span>Items</span>
                    <span className="tabular">{lines.length}</span>
                  </div>
                  <div className="srow total">
                    <span>Total Count</span>
                    <span className="val tabular">
                      {lines.reduce((s, l) => s + (Number(l.qty) || 0), 0)}
                    </span>
                  </div>
                </div>
                <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                    disabled={saveNew.isPending || !fromWarehouseId || !toWarehouseId || fromWarehouseId === toWarehouseId || lines.length === 0}
                    onClick={() => saveNew.mutate()}
                  >
                    {saveNew.isPending ? <span className="spinner" /> : 'Save'}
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
            <div className="form-card-title">Stock Transfers</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input
              placeholder="Search by transfer no., warehouse, date or status…"
              value={listSearch}
              onChange={(e) => setListSearch(e.target.value)}
            />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table">
              <thead>
                <tr>
                  <th>Transfer #</th>
                  <th>From</th>
                  <th>To</th>
                  <th>Date (A.D.)</th>
                  <th>Date (B.S.)</th>
                  <th style={{ textAlign: 'right' }}>Lines</th>
                  <th style={{ textAlign: 'right' }}>Units</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((t) => (
                  <tr key={t.id} className="row-clickable" onClick={() => openTransfer(t.id)} title="Open in view">
                    <td style={{ color: 'var(--text)' }}>{t.transferNumber}</td>
                    <td>{t.fromWarehouseName}</td>
                    <td>{t.toWarehouseName}</td>
                    <td>{formatDate(t.transferDate)}</td>
                    <td>{storedBs(t)}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {t.lines.length}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {t.lines.reduce((s, l) => s + l.quantity, 0)}
                    </td>
                    <td>
                      <span className="badge" style={STATUS_BADGE[t.status]}>
                        {t.status}
                      </span>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No transfers match your search.' : 'No stock transfers yet.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {mode === 'view' && tr && (
        <div className="doc-form" style={{ gap: 20 }}>
          <div className="form-head">
            <div className="form-card-title">
              <span style={{ fontWeight: 800 }}>{tr.transferNumber}</span>
              <span className="badge" style={{ ...STATUS_BADGE[tr.status], marginLeft: 8 }}>
                {tr.status}
              </span>
            </div>
            {tr.status === 'Draft' && (
              <button
                className="btn btn-ghost"
                style={{ padding: '8px 12px', fontSize: 12.5 }}
                onClick={enterEdit}
                title="Edit this transfer"
              >
                Edit
              </button>
            )}
          </div>
          <div className="page-sub">
            {tr.fromWarehouseName} → {tr.toWarehouseName}
            {' · '}
            {formatDate(tr.transferDate)} (A.D.) · {storedBs(tr)} (B.S.)
          </div>

          <div className="scroll-x">
            <table className="doc-lines-table view-lines">
              <thead>
                <tr>
                  <th>Item</th>
                  <th>Unit</th>
                  <th style={{ textAlign: 'right' }}>Qty</th>
                </tr>
              </thead>
              <tbody>
                {tr.lines.map((l) => (
                  <tr key={l.id}>
                    <td style={{ color: 'var(--text)' }}>{l.productName}</td>
                    <td>{l.unitName}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {l.quantity}
                    </td>
                  </tr>
                ))}
                {tr.lines.length === 0 && (
                  <tr>
                    <td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                      No lines on this transfer.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>

          {tr.narration ? <div className="doc-note"><b>Narration:</b> {tr.narration}</div> : null}

          {tr.status === 'Draft' && (
            <div className="form-foot" style={{ gap: 10 }}>
              <button
                className="btn btn-primary"
                style={{ flex: 1, justifyContent: 'center' }}
                disabled={postMutation.isPending || tr.lines.length === 0}
                onClick={() => postMutation.mutate()}
              >
                {postMutation.isPending ? <span className="spinner" /> : 'Send Transfer'}
              </button>
              <button
                className="btn btn-ghost"
                style={{ justifyContent: 'center' }}
                disabled={cancelMutation.isPending}
                onClick={() => cancelMutation.mutate()}
              >
                {cancelMutation.isPending ? <span className="spinner" /> : 'Cancel Draft'}
              </button>
            </div>
          )}

          {tr.status === 'InTransit' && (
            <div className="form-foot" style={{ gap: 10 }}>
              <button
                className="btn btn-primary"
                style={{ flex: 1, justifyContent: 'center' }}
                disabled={confirmMutation.isPending}
                onClick={() => confirmMutation.mutate()}
                title="Receiver confirms — stock leaves the source warehouse and enters the destination warehouse"
              >
                {confirmMutation.isPending ? <span className="spinner" /> : 'Confirm Received — moves stock'}
              </button>
              <button
                className="btn btn-ghost"
                style={{ justifyContent: 'center' }}
                disabled={cancelMutation.isPending}
                onClick={() => cancelMutation.mutate()}
              >
                {cancelMutation.isPending ? <span className="spinner" /> : 'Cancel Transfer'}
              </button>
            </div>
          )}
        </div>
      )}

      {mode === 'edit' && tr && (
        <div className="pur-form" style={{ gap: 10 }}>
          <div className="pur-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                Transfer Note No.
              </span>
              <span className="page-invoice-no">{tr.transferNumber}</span>
              <span className="badge" style={STATUS_BADGE[tr.status]}>
                {tr.status}
              </span>
            </div>
            <div style={{ display: 'flex', gap: 8 }}>
              <button className="btn btn-ghost" disabled={saveEdits.isPending} onClick={() => setMode('view')}>
                Cancel
              </button>
            </div>
          </div>

          <div className="pur-kv" style={{ gridTemplateColumns: '150px 150px 0.9fr 0.9fr' }}>
            <div className="field">
              <label>From Warehouse</label>
              <select
                className="input"
                value={edit.fromWarehouseId}
                onChange={(e) => setEdit((s) => ({ ...s, fromWarehouseId: e.target.value }))}
              >
                <option value="">Select source…</option>
                {warehouses.map((w) => (
                  <option key={w.id} value={w.id}>
                    {w.name}
                  </option>
                ))}
              </select>
            </div>
            <div className="field">
              <label>To Warehouse</label>
              <select
                className="input"
                value={edit.toWarehouseId}
                onChange={(e) => setEdit((s) => ({ ...s, toWarehouseId: e.target.value }))}
              >
                <option value="">Select destination…</option>
                {warehouses.map((w) => (
                  <option key={w.id} value={w.id}>
                    {w.name}
                  </option>
                ))}
              </select>
            </div>
            <div className="field">
              <label>Transfer Date (B.S.)</label>
              <BsDateField parts={edit.bs} onPatch={onEditBsPatch} />
            </div>
            <div className="field">
              <label>Transfer Date (A.D.)</label>
              <input className="input" type="date" value={edit.adIso} onChange={(e) => onEditAdChange(e.target.value)} />
            </div>
          </div>

          <div className="pur-kv2" style={{ gridTemplateColumns: '1fr 1fr' }}>
            <div className="field">
              <label>Narration</label>
              <input
                className="input"
                value={edit.narration}
                onChange={(e) => setEdit((s) => ({ ...s, narration: e.target.value }))}
                placeholder="Optional note about this transfer"
              />
            </div>
            <div className="field">
              <label>Available Stock</label>
              <AvailableStockDisplay
                value={availableStockFor(edit.draft.productId, edit.draft.unitId)?.value ?? null}
                name={availableStockFor(edit.draft.productId, edit.draft.unitId)?.name ?? ''}
                message={stockDanger(edit.draft)}
                hint={!sourceWarehouseId ? 'Select a source warehouse first…' : 'Select an item…'}
              />
            </div>
          </div>

          <div className="pur-body">
            <div className="pur-left">
              <div className="pur-entry">
                <div className="pur-entry-head" style={{ gridTemplateColumns: GRID }}>
                  <span>Item</span>
                  <span>Unit</span>
                  <span>Qty</span>
                  <span />
                </div>
                <div className="pur-foot-row" style={{ gridTemplateColumns: GRID }}>
                  <select
                    className="input"
                    value={edit.draft.productId}
                    onChange={(e) =>
                      setEdit((s) => {
                        const product = productsIn.find((p) => p.id === e.target.value);
                        return {
                          ...s,
                          draft: { ...s.draft, productId: e.target.value, productName: product?.name ?? '', unitId: product?.unitId ?? '' },
                        };
                      })
                    }
                  >
                    <option value="">Select item…</option>
                    {productsIn.map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.name}
                      </option>
                    ))}
                  </select>
                  <select
                    className="input"
                    value={edit.draft.unitId}
                    disabled={!edit.draft.productId}
                    onChange={(e) => setEdit((s) => ({ ...s, draft: { ...s.draft, unitId: e.target.value } }))}
                  >
                    {edit.draft.productId && allowedUnitsFor(productsIn, edit.draft.productId).map((u) => (
                      <option key={u.unitId} value={u.unitId}>
                        {u.unitName}
                      </option>
                    ))}
                    {!edit.draft.productId && <option value="">Item first</option>}
                  </select>
                  <input
                    className="input"
                    type="number"
                    step="0.001"
                    value={edit.draft.qty}
                    onChange={(e) => setEdit((s) => ({ ...s, draft: { ...s.draft, qty: e.target.value } }))}
                  />
                  <button
                    className="line-btn add"
                    title="Add line"
                    disabled={!edit.draft.productId || !edit.draft.unitId}
                    onClick={pushEditLine}
                  >
                    +
                  </button>
                </div>
              </div>

              <div className="pur-items">
                <div className="pur-items-head">
                  <span>Items ({edit.lines.length})</span>
                </div>
                <div className="pur-list-wrap">
                  {edit.lines.length === 0 && (
                    <div className="empty-state" style={{ padding: '40px 20px' }}>
                      <span className="muted">No items — add one above.</span>
                    </div>
                  )}
                  <div style={{ height: '100%', overflowY: 'auto' }}>
                    {edit.lines.map((l, i) => (
                      <div key={l.key} className="pur-row" style={{ gridTemplateColumns: GRID }}>
                        <div className="pur-name" title={l.productName}>
                          {l.productName}
                        </div>
                        <select
                          className="input"
                          value={l.unitId}
                          onChange={(e) => changeEditLine(i, { unitId: e.target.value })}
                        >
                          {allowedUnitsFor(productsIn, l.productId).map((u) => (
                            <option key={u.unitId} value={u.unitId}>
                              {u.unitName}
                            </option>
                          ))}
                        </select>
                        <input
                          className="input"
                          type="number"
                          step="0.001"
                          value={l.qty}
                          onChange={(e) => changeEditLine(i, { qty: e.target.value })}
                        />
                        <button className="line-btn" title="Remove line" onClick={() => removeEditLine(i)}>
                          ✕
                        </button>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
            </div>

            <div className="pur-side">
              <div className="bill-summary">
                <div className="srow">
                  <span>From</span>
                  <span className="tabular" style={{ textAlign: 'right' }}>
                    {warehouses.find((w) => w.id === edit.fromWarehouseId)?.name ?? '—'}
                  </span>
                </div>
                <div className="srow">
                  <span>To</span>
                  <span className="tabular" style={{ textAlign: 'right' }}>
                    {warehouses.find((w) => w.id === edit.toWarehouseId)?.name ?? '—'}
                  </span>
                </div>
                <div className="srow">
                  <span>Items</span>
                  <span className="tabular">{edit.lines.length}</span>
                </div>
                <div className="srow total">
                  <span>Total Count</span>
                  <span className="val tabular">
                    {edit.lines.reduce((s, l) => s + (Number(l.qty) || 0), 0)}
                  </span>
                </div>
              </div>
              <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                <button
                  className="btn btn-primary"
                  style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                  disabled={saveEdits.isPending || edit.fromWarehouseId === edit.toWarehouseId || edit.lines.length === 0}
                  onClick={() => saveEdits.mutate()}
                >
                  {saveEdits.isPending ? <span className="spinner" /> : 'Save Changes'}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {selectedId && (mode === 'view' || mode === 'edit') && !tr && (
        <div className="doc-form" style={{ alignItems: 'center', padding: 40 }}>
          <span className="spinner" />
        </div>
      )}
    </div>
  );
}