import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { listParties, listProducts, listUnits } from '../../api/masters';
import {
  addReturnLine,
  cancelReturn,
  createReturn,
  getNextReturnNumber,
  getReturn,
  getReturnableItems,
  listInvoices,
  listReturns,
  postReturn,
  removeReturnLine,
  updateReturnHeader,
  updateReturnLine,
} from '../../api/purchase';
import type { PurchaseInvoiceDto, PurchaseReturnDto, ReturnableItemDto } from '../../api/types';
import { listAccounts } from '../../api/accounting';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, fromBsDate, isoToBsStr, toBsDate } from '../../lib/nepaliDate';
import { printPurchaseReturn } from '../../lib/printPurchase';
import { usePrintContext } from '../../lib/printFormat';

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

type DiscKind = 'Rate' | 'Amount';

function discAmountOf(gross: number, type: DiscKind | string, value: number): number {
  if (value <= 0) return 0;
  if (type === 'Amount') return Math.min(value, gross);
  return (gross * value) / 100;
}

function round2(n: number) {
  return Math.round(n * 100) / 100;
}

type LineKind = 'Product' | 'Expense';

const MODE_LABEL = { Trading: 'Trading', NonTrading: 'Non-trading', Mixed: 'Mixed' } as const;
type InvMode = keyof typeof MODE_LABEL;

function allowedKinds(mode: InvMode): LineKind[] {
  if (mode === 'NonTrading') return ['Expense'];
  if (mode === 'Trading') return ['Product'];
  return ['Product', 'Expense'];
}

function effectiveKind(mode: InvMode, k: LineKind): LineKind {
  if (mode === 'NonTrading') return 'Expense';
  if (mode === 'Trading') return 'Product';
  return k;
}

interface DraftLine {
  key: string;
  id?: string;
  kind: LineKind;
  productId: string;
  productName: string;
  accountId: string;
  accountName: string;
  description: string;
  unitId: string;
  qty: string;
  rate: string;
  discType: DiscKind;
  discValue: string;
  vat: string;
}

function lineDisplayName(l: Pick<DraftLine, 'kind' | 'description' | 'accountName' | 'productName'>): string {
  return l.kind === 'Expense' ? l.description.trim() || l.accountName || '(expense line)' : l.productName;
}

function emptyDraft(): DraftLine {
  return {
    key: 'draft',
    kind: 'Product',
    productId: '',
    productName: '',
    accountId: '',
    accountName: '',
    description: '',
    unitId: '',
    qty: '1',
    rate: '0',
    discType: 'Rate',
    discValue: '0',
    vat: '13',
  };
}

function lineGross(l: Pick<DraftLine, 'qty' | 'rate'>): number {
  return (Number(l.qty) || 0) * (Number(l.rate) || 0);
}

function lineDisc(l: Pick<DraftLine, 'qty' | 'rate' | 'discType' | 'discValue'>): number {
  return discAmountOf(lineGross(l), l.discType, Number(l.discValue) || 0);
}

function lineAmount(l: Pick<DraftLine, 'qty' | 'rate' | 'discType' | 'discValue' | 'vat'>): number {
  const net = lineGross(l) - lineDisc(l);
  return round2(net + (net * (Number(l.vat) || 0)) / 100);
}

interface Totals {
  gross: number;
  lineDisc: number;
  billDisc: number;
  vat: number;
  roundOff: number;
  net: number;
  raw: number;
}

function calcTotals(lines: Pick<DraftLine, 'qty' | 'rate' | 'discType' | 'discValue' | 'vat'>[]): Totals {
  const gross = lines.reduce((s, l) => s + lineGross(l), 0);
  const lineDiscTotal = lines.reduce((s, l) => s + lineDisc(l), 0);
  const vat = round2(
    lines.reduce((s, l) => {
      const net = lineGross(l) - lineDisc(l);
      return s + net * ((Number(l.vat) || 0) / 100);
    }, 0),
  );
  const raw = gross - lineDiscTotal + vat;
  const net = Math.round(raw);
  return { gross: round2(gross), lineDisc: round2(lineDiscTotal), billDisc: 0, vat, roundOff: net - raw, net, raw };
}

interface EditState {
  mode: InvMode;
  supplierId: string;
  originalInvoiceId: string;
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
    mode: 'Trading',
    supplierId: '',
    originalInvoiceId: '',
    adIso: iso,
    bs: bsFromIso(iso),
    narration: '',
    removedIds: [],
    lines: [],
    draft: emptyDraft(),
  };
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

function DiscCell({
  discType,
  discValue,
  onType,
  onValue,
  small = false,
}: {
  discType: DiscKind;
  discValue: string;
  onType: (t: DiscKind) => void;
  onValue: (v: string) => void;
  small?: boolean;
}) {
  return (
    <div className="pur-disc-cell">
      {!small && (
        <div className="pur-disc-seg">
          <button className={discType === 'Amount' ? 'on' : ''} title="Flat amount" onClick={() => onType('Amount')}>
            ₹
          </button>
          <button className={discType === 'Rate' ? 'on' : ''} title="Percent" onClick={() => onType('Rate')}>
            %
          </button>
        </div>
      )}
      <input
        className="input"
        type="number"
        step="0.01"
        value={discValue}
        onChange={(e) => onValue(e.target.value)}
        title={discType === 'Amount' ? 'Discount amount (Rs.)' : 'Discount percent'}
      />
    </div>
  );
}

type Mode = 'new' | 'list' | 'view' | 'edit';
type ReturnKind = 'Full' | 'Partial';

interface UnitOption {
  unitId: string;
  unitName: string;
}

interface ProductLookup {
  id: string;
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

function SummaryCard({ totals }: { totals: Totals }) {
  return (
    <div className="bill-summary">
      <div className="srow">
        <span>Gross Amount</span>
        <span className="tabular">{formatRs(totals.gross)}</span>
      </div>
      <div className="srow">
        <span>Discounts</span>
        <span className="tabular" style={{ color: 'var(--success)' }}>
          – {formatRs(totals.lineDisc + totals.billDisc)}
        </span>
      </div>
      <div className="srow">
        <span>VAT</span>
        <span className="tabular">{formatRs(totals.vat)}</span>
      </div>
      {totals.roundOff !== 0 && (
        <div className="srow">
          <span>Round Off</span>
          <span className="tabular">{formatRs(totals.roundOff)}</span>
        </div>
      )}
      <div className="srow total">
        <span>Net Amount</span>
        <span className="val tabular">{formatRs(totals.net)}</span>
      </div>
    </div>
  );
}

function LineRow({
  l,
  onPatch,
  onRemove,
  getUnits,
  allUnits,
  unitEditable = false,
  lockQty = false,
  allowRemove = true,
}: {
  l: DraftLine;
  onPatch: (p: Partial<DraftLine>) => void;
  onRemove: () => void;
  getUnits: (productId: string) => UnitOption[];
  allUnits?: UnitOption[];
  unitEditable?: boolean;
  lockQty?: boolean;
  allowRemove?: boolean;
}) {
  const units = l.kind === 'Expense' ? (allUnits ?? []) : getUnits(l.productId);
  return (
    <div className="pur-row">
      <div className="pur-name" title={l.description || l.accountName || l.productName}>
        {lineDisplayName(l)}
        {l.kind === 'Expense' && <span className="muted" style={{ fontSize: 10.5, marginLeft: 6 }}>(expense · {l.accountName})</span>}
      </div>
      {unitEditable ? (
        <select
          className="input"
          value={l.unitId}
          disabled={!units.length}
          onChange={(e) => onPatch({ unitId: e.target.value })}
        >
          {units.map((u) => (
            <option key={u.unitId} value={u.unitId}>
              {u.unitName}
            </option>
          ))}
        </select>
      ) : (
        <div style={{ fontSize: 11.5, color: 'var(--text-dim)' }}>
          {units.find((u) => u.unitId === l.unitId)?.unitName ?? '—'}
        </div>
      )}
      <input className="input" type="number" step="0.001" value={l.qty} disabled={lockQty} onChange={(e) => onPatch({ qty: e.target.value })} />
      <input className="input" type="number" step="0.01" value={l.rate} onChange={(e) => onPatch({ rate: e.target.value })} />
      <DiscCell
        discType={l.discType}
        discValue={l.discValue}
        onType={(t) => onPatch({ discType: t })}
        onValue={(v) => onPatch({ discValue: v })}
      />
      <input className="input" type="number" step="0.01" value={l.vat} onChange={(e) => onPatch({ vat: e.target.value })} />
      <div style={{ textAlign: 'right', fontWeight: 600, color: 'var(--text)', fontVariantNumeric: 'tabular-nums' }}>
        {formatRs(lineAmount(l))}
      </div>
      {allowRemove ? (
        <button className="line-btn" title="Remove line" onClick={onRemove}>
          ✕
        </button>
      ) : (
        <span />
      )}
    </div>
  );
}

function AddRow({
  d,
  onPatch,
  onProduct,
  onExpense,
  onAdd,
  mode,
  items,
  expenseItems,
  getUnits,
  allUnits,
  hint,
}: {
  d: DraftLine;
  onPatch: (p: Partial<DraftLine>) => void;
  onProduct: (productId: string) => void;
  onExpense: (accountId: string) => void;
  onAdd: () => void;
  mode: InvMode;
  items: Array<{ id: string; name: string; note?: string }>;
  expenseItems: Array<{ accountId: string; accountName: string; description: string; note?: string }>;
  getUnits: (productId: string) => UnitOption[];
  allUnits: UnitOption[];
  hint?: string;
}) {
  const isExpense = effectiveKind(mode, d.kind) === 'Expense';
  const units = isExpense ? allUnits : getUnits(d.productId);
  const kinds = allowedKinds(mode);
  return (
    <div className="pur-entry">
      {kinds.length === 1 ? null : (
        <div className="pur-kind-bar">
          <div className="type-seg" style={{ width: 'auto' }}>
            <button type="button" className={`type-seg-btn${d.kind === 'Product' ? ' on' : ''}`} onClick={() => onPatch(switchKind(d, 'Product'))}>
              Item
            </button>
            <button type="button" className={`type-seg-btn${d.kind === 'Expense' ? ' on' : ''}`} onClick={() => onPatch(switchKind(d, 'Expense'))}>
              Expense
            </button>
          </div>
        </div>
      )}
      <div className="pur-entry-head">
        <span>{isExpense ? 'Account / Description' : 'Item'}</span>
        <span>Unit</span>
        <span>Qty</span>
        <span>Rate</span>
        <span>Discount</span>
        <span>VAT %</span>
        <span style={{ textAlign: 'right' }}>Amount</span>
        <span />
      </div>
      <div className="pur-foot-row">
        {isExpense ? (
          <div className="pur-kind-name">
            <select
              className="input"
              value={d.accountId}
              onChange={(e) => onExpense(e.target.value)}
            >
              <option value="">Select expense account…</option>
              {expenseItems.map((a) => (
                <option key={a.accountId} value={a.accountId}>
                  {a.description || a.accountName}
                  {a.note ? ` — ${a.note}` : ''}
                </option>
              ))}
            </select>
            <input
              className="input"
              value={d.description}
              maxLength={500}
              placeholder="What was bought, e.g. Thermal roll 80x50"
              onChange={(e) => onPatch({ description: e.target.value })}
            />
          </div>
        ) : (
          <select className="input" value={d.productId} onChange={(e) => onProduct(e.target.value)}>
            <option value="">Select item…</option>
            {items.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
                {p.note ? ` — ${p.note}` : ''}
              </option>
            ))}
          </select>
        )}
        <select className="input" value={d.unitId} disabled={!units.length} onChange={(e) => onPatch({ unitId: e.target.value })}>
          {units.length === 0 ? (
            <option value="">Item first</option>
          ) : (
            units.map((u) => (
              <option key={u.unitId} value={u.unitId}>
                {u.unitName}
              </option>
            ))
          )}
        </select>
        <input className="input" type="number" step="0.001" value={d.qty} onChange={(e) => onPatch({ qty: e.target.value })} />
        <input className="input" type="number" step="0.01" value={d.rate} onChange={(e) => onPatch({ rate: e.target.value })} />
        <DiscCell discType={d.discType} discValue={d.discValue} onType={(t) => onPatch({ discType: t })} onValue={(v) => onPatch({ discValue: v })} />
        <input className="input" type="number" step="0.01" value={d.vat} onChange={(e) => onPatch({ vat: e.target.value })} />
        <div style={{ textAlign: 'right', fontWeight: 600, color: 'var(--text-dim)', fontVariantNumeric: 'tabular-nums' }}>
          {isExpense ? (d.accountId ? formatRs(lineAmount(d)) : '') : d.productId ? formatRs(lineAmount(d)) : ''}
        </div>
        <button className="line-btn add" title="Add line" disabled={isExpense ? !d.accountId || !d.unitId : !d.productId} onClick={onAdd}>
          +
        </button>
      </div>
      {hint ? (
        <div className="muted" style={{ fontSize: 11.5, marginTop: 6 }}>
          {hint}
        </div>
      ) : null}
    </div>
  );
}

function switchKind(d: DraftLine, kind: LineKind): Partial<DraftLine> {
  if (d.kind === kind) return {};
  if (kind === 'Expense') return { kind, productId: '', productName: '', unitId: '' };
  return { kind, accountId: '', accountName: '', description: '', unitId: '' };
}

const REF_GRID = '110px 120px minmax(0, 1fr) 90px';

function RefInvoiceField({
  value,
  supplierId,
  invoices,
  onChange,
}: {
  value: string;
  supplierId: string;
  invoices: PurchaseInvoiceDto[];
  onChange: (invoiceId: string) => void;
}) {
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const [q, setQ] = useState('');
  const filteredShown = (supplierId ? invoices.filter((i) => i.supplierId === supplierId) : invoices).filter((i) => {
    const s = q.trim().toLowerCase();
    if (!s) return true;
    return (
      i.invoiceNumber.toLowerCase().includes(s) ||
      (i.supplierName ?? '').toLowerCase().includes(s) ||
      String(i.grandTotalAmount ?? '').toLowerCase().includes(s)
    );
  });
  const selected = invoices.find((i) => i.id === value) ?? null;

  useEffect(() => {
    if (!open) return;
    function onDoc(ev: MouseEvent) {
      if (rootRef.current && !rootRef.current.contains(ev.target as Node)) setOpen(false);
    }
    function onKey(ev: KeyboardEvent) {
      if (ev.key === 'Escape') setOpen(false);
    }
    document.addEventListener('mousedown', onDoc);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDoc);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const rowStyle = (on: boolean): CSSProperties => ({
    width: '100%',
    display: 'grid',
    gridTemplateColumns: REF_GRID,
    gap: 8,
    textAlign: 'left',
    padding: '8px 10px',
    border: 'none',
    background: on ? 'var(--gold-soft)' : 'transparent',
    color: 'var(--text)',
    cursor: 'pointer',
    fontSize: 12.5,
    fontVariantNumeric: 'tabular-nums',
  });

  return (
    <div ref={rootRef} style={{ position: 'relative' }}>
      <button
        type="button"
        className="input"
        title="Reference purchase invoice"
        style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, textAlign: 'left', cursor: 'pointer', overflow: 'hidden' }}
        onClick={() => setOpen((o) => !o)}
      >
        <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
           {selected ? `${selected.invoiceNumber} · ${selected.supplierName}` : 'Select referenced purchase invoice...'}
        </span>
        <span className="muted" style={{ flex: 'none', fontSize: 10 }}>
          {open ? '▲' : '▼'}
        </span>
      </button>
      {open && (
        <div
          style={{
            position: 'absolute',
            top: 'calc(100% + 4px)',
            left: 0,
            right: 0,
            zIndex: 60,
            background: 'var(--surface)',
            border: '1px solid var(--border)',
            borderRadius: 10,
            boxShadow: '0 8px 24px rgba(0,0,0,.18)',
            overflow: 'hidden',
          }}
        >
          <div
            style={{
              padding: '6px 10px',
              fontSize: 10,
              textTransform: 'uppercase',
              letterSpacing: '.4px',
              color: 'var(--text-faint)',
              display: 'grid',
             gridTemplateColumns: REF_GRID,
             gap: 8,
             borderBottom: '1px solid var(--border)',
           }}
         >
           <span>Date</span>
           <span>Invoice No.</span>
           <span>Party</span>
           <span style={{ textAlign: 'right' }}>Amount</span>
         </div>
         <input
           type="text"
           className="input"
           placeholder="Search PI no., party, amount..."
           value={q}
           onChange={(e) => setQ(e.target.value)}
           style={{ margin: 6, width: 'calc(100% - 12px)', padding: '6px 8px' }}
         />
         <div style={{ maxHeight: 200, overflowY: 'auto' }}>
           {filteredShown.map((i) => (
              <button
                key={i.id}
                type="button"
                onClick={() => {
                  onChange(i.id);
                  setOpen(false);
                }}
                style={rowStyle(i.id === value)}
              >
                <span style={{ whiteSpace: 'nowrap' }}>{formatDate(i.invoiceDate)}</span>
                <span style={{ whiteSpace: 'nowrap' }}>{i.invoiceNumber}</span>
                <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{i.supplierName}</span>
                <span style={{ textAlign: 'right', whiteSpace: 'nowrap' }}>Rs. {formatRs(i.grandTotalAmount)}</span>
              </button>
            ))}
           {filteredShown.length === 0 && (
             <div style={{ padding: 10, fontSize: 12, color: 'var(--text-dim)' }}>{q.trim() ? 'No matching purchase invoices' : 'No posted purchase invoices found'}</div>
           )}
          </div>
        </div>
      )}
    </div>
  );
}

export function PurchaseReturnTab() {
  const queryClient = useQueryClient();
  const printCtx = usePrintContext();
  const { banner, fail, succeed, clear } = useBanner();

  const [mode, setMode] = useState<Mode>('new');
  const [formLocked, setFormLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [listSearch, setListSearch] = useState('');

  const [supplierId, setSupplierId] = useState('');
  const [originalInvoiceId, setOriginalInvoiceId] = useState('');
  const [returnKind, setReturnKind] = useState<ReturnKind>('Partial');
  const [returnMode, setReturnMode] = useState<InvMode>('Mixed');
  const [adIso, setAdIso] = useState(todayIso());
  const [bs, setBs] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [narration, setNarration] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [draft, setDraft] = useState<DraftLine>(() => emptyDraft());

  const [edit, setEdit] = useState<EditState>(() => emptyEdit());

  const suppliersQuery = useQuery({ queryKey: ['suppliers'], queryFn: () => listParties({ activeOnly: true }) });
  const productsQuery = useQuery({ queryKey: ['products'], queryFn: () => listProducts() });
  const unitsQuery = useQuery({ queryKey: ['units'], queryFn: listUnits });
  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });
  const postedInvoicesQuery = useQuery({ queryKey: ['purchase-invoices', 'Posted'], queryFn: () => listInvoices('Posted') });
  const returnsQuery = useQuery({ queryKey: ['purchase-returns'], queryFn: () => listReturns() });
  const returnQuery = useQuery({ queryKey: ['purchase-return', selectedId], queryFn: () => getReturn(selectedId!), enabled: !!selectedId });
  const nextNumberQuery = useQuery({
    queryKey: ['purchase-return-next-number', adIso],
    queryFn: () => getNextReturnNumber(adIso),
    enabled: mode === 'new',
    staleTime: 3000,
  });
  const returnableQuery = useQuery({
    queryKey: ['purchase-returnable', originalInvoiceId],
    queryFn: () => getReturnableItems(originalInvoiceId!),
    enabled: mode === 'new' && !!originalInvoiceId,
  });

  const purchasable = (productsQuery.data ?? []).filter(
    (p) => p.productType === 'Inventory' || p.productType === 'Consumable' || p.productType === 'Raw',
  );
  const allUnits: UnitOption[] = (unitsQuery.data ?? []).map((u) => ({ unitId: u.id, unitName: u.name }));
  const expenseAccounts = (accountsQuery.data ?? [])
    .filter((a) => !a.isGroup && a.accountType === 'Expense')
    .sort((a, b) => a.name.localeCompare(b.name));
  const suppliers = (suppliersQuery.data ?? []).filter((p) => p.partyType === 'Supplier' || p.partyType === 'Both');
  const postedInvoices = postedInvoicesQuery.data ?? [];
  const ret = returnQuery.data ?? null;
  const returnableItems = returnableQuery.data?.items ?? [];

  function itemKey(i: ReturnableItemDto): string {
    return i.productId ?? `acct:${i.accountId}`;
  }
  const returnableMap = new Map<string, ReturnableItemDto>(returnableItems.map((i) => [itemKey(i), i]));
  const withRef = mode === 'new' && !!originalInvoiceId;
  const expenseOptions = withRef
    ? returnableItems
        .filter((i) => i.accountId)
        .map((i) => ({
          accountId: i.accountId!,
          accountName: i.accountName ?? '',
          description: i.description ?? '',
          note: `PI qty ${i.quantityPurchased} · returnable ${i.quantityRemaining}`,
        }))
    : expenseAccounts.map((a) => ({ accountId: a.id, accountName: a.name, description: '' }));

  useEffect(() => {
    if (mode === 'edit' && ret) seedEdit(ret);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mode, ret?.id]);

  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['purchase-returns'] });
    queryClient.invalidateQueries({ queryKey: ['purchase-invoices', 'Posted'] });
  }
  function refreshDetail(id: string) {
    queryClient.invalidateQueries({ queryKey: ['purchase-return', id] });
    invalidateList();
  }

  function resetNew() {
    setSupplierId('');
    setOriginalInvoiceId('');
    setReturnKind('Partial');
    setReturnMode('Mixed');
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

  function openReturn(id: string) {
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

  function seedEdit(r: PurchaseReturnDto) {
    setEdit({
      mode: r.mode === 'NonTrading' || r.mode === 'Mixed' ? r.mode : 'Trading',
      supplierId: r.supplierId,
      originalInvoiceId: r.originalPurchaseInvoiceId ?? '',
      adIso: r.returnDate,
      bs: bsFromIso(r.returnDate),
      narration: r.narration ?? '',
      removedIds: [],
      lines: r.lines.map((l) => ({
        key: l.id,
        id: l.id,
        kind: l.accountId ? 'Expense' : 'Product',
        productId: l.productId ?? '',
        productName: l.productName ?? '',
        accountId: l.accountId ?? '',
        accountName: l.accountName ?? '',
        description: l.description ?? '',
        unitId: l.unitId,
        qty: String(l.quantity),
        rate: String(l.rate),
        discType: l.discountType === 'Amount' ? 'Amount' : 'Rate',
        discValue: String(l.discountValue),
        vat: String(l.vatPercent),
      })),
      draft: emptyDraft(),
    });
  }

  function enterEdit() {
    if (!ret) return;
    seedEdit(ret);
    setMode('edit');
  }

  function onRefInvoice(invId: string) {
    setOriginalInvoiceId(invId);
    const inv = postedInvoices.find((i) => i.id === invId);
    if (inv) {
      setSupplierId(inv.supplierId);
      setReturnMode(inv.mode === 'NonTrading' || inv.mode === 'Mixed' ? inv.mode : 'Trading');
    }
    setLines([]);
    setDraft(emptyDraft());
  }

  function onReturnKind(kind: ReturnKind) {
    setReturnKind(kind);
    if (kind === 'Full') loadFullReturn();
  }

  function loadFullReturn() {
    const loaded = returnableItems
      .filter((i) => i.quantityRemaining > 0)
      .map((i) => {
        const isExpense = !!i.accountId;
        return {
          key: `full-${itemKey(i)}`,
          kind: isExpense ? ('Expense' as LineKind) : ('Product' as LineKind),
          productId: i.productId ?? '',
          productName: i.productName ?? '',
          accountId: i.accountId ?? '',
          accountName: i.accountName ?? '',
          description: i.description ?? '',
          unitId: i.baseUnitId,
          qty: String(i.quantityRemaining),
          rate: String(i.rate),
          discType: 'Rate' as DiscKind,
          discValue: '0',
          vat: String(i.vatPercent),
        } as DraftLine;
      });
    setLines(loaded);
    setDraft({ ...emptyDraft(), kind: returnMode === 'NonTrading' ? 'Expense' : 'Product' });
  }

  function patchDraft(patch: Partial<DraftLine>) {
    setDraft((d) => ({ ...d, ...patch }));
  }

  function patchDraftProduct(productId: string) {
    const product = products.find((p) => p.id === productId);
    const ritem = returnableMap.get(productId);
    setDraft((d) => ({
      ...d,
      kind: 'Product',
      productId,
      productName: product?.name ?? '',
      unitId: ritem ? ritem.baseUnitId : product?.unitId ?? '',
      rate:
        d.rate === '0'
          ? String(ritem ? ritem.rate : product && product.purchasePrice > 0 ? product.purchasePrice : 0)
          : d.rate,
      vat: ritem ? String(ritem.vatPercent) : d.vat,
    }));
  }

  function patchDraftExpense(accountId: string) {
    const ritem = returnableMap.get(`acct:${accountId}`);
    setDraft((d) => ({
      ...d,
      kind: 'Expense',
      accountId,
      accountName: expenseAccounts.find((a) => a.id === accountId)?.name ?? '',
      description: ritem?.description ?? d.description,
      unitId: ritem ? ritem.baseUnitId : d.unitId,
      rate:
        d.rate === '0'
          ? String(ritem ? ritem.rate : 0)
          : d.rate,
      vat: ritem ? String(ritem.vatPercent) : d.vat,
    }));
  }

  function baseUnitsOf(productId: string): { unitId: string; factor: number }[] {
    const product = products.find((p) => p.id === productId);
    if (!product) return [];
    return [
      { unitId: product.unitId, factor: 1 },
      ...(product.unitConversions ?? []).map((c) => ({ unitId: c.unitId, factor: c.factor ?? 1 })),
    ];
  }

  function pushNewLine() {
    const d = draft;
    const isExpense = effectiveKind(returnMode, d.kind) === 'Expense';
    if (isExpense) {
      if (!d.accountId || !d.description.trim()) {
        fail('Pick an expense account and type what was bought before adding the line.');
        return;
      }
      if (!d.unitId) {
        fail('Pick a unit for the expense line.');
        return;
      }
    } else if (!d.productId || !d.unitId) {
      fail('Pick an item and its unit before adding the line.');
      return;
    }
    if (Number(d.qty) <= 0) {
      fail('Quantity must be greater than zero.');
      return;
    }
    const remKey = isExpense ? `acct:${d.accountId}` : d.productId;
    const remaining = returnableMap.get(remKey)?.quantityRemaining;
    if (remaining !== undefined && originalInvoiceId && returnKind === 'Partial') {
      const qty = Number(d.qty) || 0;
      const factor = isExpense ? 1 : baseUnitsOf(d.productId).find((u) => u.unitId === d.unitId)?.factor ?? 1;
      if (qty * factor > remaining) {
        fail(`Only ${remaining} unit(s) of this item are still returnable from the referenced invoice.`);
        return;
      }
    }
    setLines((prev) => [...prev, { ...d, key: `new-${Date.now()}-${Math.random().toString(36).slice(2, 7)}` }]);
    setDraft({ ...emptyDraft(), kind: returnMode === 'NonTrading' ? 'Expense' : 'Product', vat: d.vat });
  }

  function changeLine(idx: number, patch: Partial<DraftLine>) {
    setLines((prev) => prev.map((l, i) => (i === idx ? { ...l, ...patch } : l)));
  }

  function removeNewLine(idx: number) {
    setLines((prev) => prev.filter((_, i) => i !== idx));
  }

  function setEditLineDraft(patch: Partial<DraftLine>) {
    setEdit((s) => ({ ...s, draft: { ...s.draft, ...patch } }));
  }

  function setEditLineDraftProduct(productId: string) {
    const product = products.find((p) => p.id === productId);
    setEdit((s) => ({
      ...s,
      draft: {
        ...s.draft,
        kind: 'Product',
        productId,
        productName: product?.name ?? '',
        unitId: product ? product.unitId : '',
        rate: s.draft.rate === '0' && product && product.purchasePrice > 0 ? String(product.purchasePrice) : s.draft.rate,
      },
    }));
  }

  function setEditLineDraftExpense(accountId: string) {
    setEdit((s) => ({
      ...s,
      draft: {
        ...s.draft,
        kind: 'Expense',
        accountId,
        accountName: expenseAccounts.find((a) => a.id === accountId)?.name ?? '',
      },
    }));
  }

  function pushEditLine() {
    const d = edit.draft;
    const isExpense = effectiveKind(edit.mode, d.kind) === 'Expense';
    if (isExpense) {
      if (!d.accountId || !d.description.trim()) {
        fail('Pick an expense account and type what was bought before adding the line.');
        return;
      }
      if (!d.unitId) {
        fail('Pick a unit for the expense line.');
        return;
      }
    } else if (!d.productId || !d.unitId) {
      fail('Pick an item and its unit before adding the line.');
      return;
    }
    if (Number(d.qty) <= 0) {
      fail('Quantity must be greater than zero.');
      return;
    }
    setEdit((s) => ({
      ...s,
      lines: [...s.lines, { ...d, key: `add-${Date.now()}-${Math.random().toString(36).slice(2, 7)}` }],
      draft: { ...emptyDraft(), kind: s.mode === 'NonTrading' ? 'Expense' : 'Product', vat: d.vat },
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
    mutationFn: async ({ post }: { post: boolean }) => {
      if (!supplierId) throw new Error('Select a party (supplier).');
      if (!originalInvoiceId) throw new Error('Reference Purchase Invoice (Ref. PI) is required.');
      if (lines.length === 0) throw new Error('Add at least one line item.');
      let current = await createReturn({
        supplierId,
        originalPurchaseInvoiceId: originalInvoiceId,
        returnDate: adIso,
        returnDateBs: isoToBsStr(adIso),
        narration: narration.trim() || null,
        mode: returnMode,
      });
      for (const l of lines) {
        current = await addReturnLine(current.id, {
          productId: l.kind === 'Expense' ? null : l.productId,
          unitId: l.unitId,
          quantity: Number(l.qty) || 0,
          rate: Number(l.rate) || 0,
          vatPercent: Number(l.vat) || 0,
          accountId: l.kind === 'Expense' ? l.accountId : null,
          description: l.kind === 'Expense' ? l.description.trim() : null,
          discountType: l.discType,
          discountValue: Number(l.discValue) || 0,
        });
      }
      if (post) {
        current = await postReturn(current.id);
        printPurchaseReturn(current, { company: printCtx.company, config: printCtx.configFor('PurchaseReturn') });
      }
      return current;
    },
    onSuccess: (created) => {
      invalidateList();
      setSelectedId(created.id);
      resetNew();
      setMode('list');
      succeed(
        created.status === 'Posted'
          ? `Return ${created.returnNumber} saved and posted — stock removed.`
          : `Return ${created.returnNumber} saved as a draft.`,
      );
    },
    onError: fail,
  });

  const saveEdits = useMutation({
    mutationFn: async () => {
      if (!selectedId) throw new Error('No return open.');
      if (!edit.supplierId) throw new Error('Select a party (supplier).');
      if (!edit.originalInvoiceId) throw new Error('Reference Purchase Invoice (Ref. PI) is required.');
      await updateReturnHeader(selectedId, {
        supplierId: edit.supplierId,
        originalPurchaseInvoiceId: edit.originalInvoiceId,
        returnDate: edit.adIso,
        returnDateBs: isoToBsStr(edit.adIso),
        narration: edit.narration.trim() || null,
        mode: edit.mode,
      });
      for (const lineId of edit.removedIds) await removeReturnLine(selectedId, lineId);
      for (const l of edit.lines) {
        const payload = {
          unitId: l.unitId,
          quantity: Number(l.qty) || 0,
          rate: Number(l.rate) || 0,
          vatPercent: Number(l.vat) || 0,
          description: l.kind === 'Expense' ? l.description.trim() : null,
          discountType: l.discType,
          discountValue: Number(l.discValue) || 0,
        };
        if (l.id) await updateReturnLine(selectedId, l.id, payload);
        else if (l.kind === 'Expense' ? l.accountId : l.productId) {
          if (!l.unitId) throw new Error('Every added line needs an item and a unit.');
          await addReturnLine(selectedId, {
            productId: l.kind === 'Expense' ? null : l.productId,
            unitId: l.unitId,
            quantity: Number(l.qty) || 0,
            rate: Number(l.rate) || 0,
            vatPercent: Number(l.vat) || 0,
            accountId: l.kind === 'Expense' ? l.accountId : null,
            description: l.kind === 'Expense' ? l.description.trim() : null,
            discountType: l.discType,
            discountValue: Number(l.discValue) || 0,
          });
        }
      }
      const updated = await postReturn(selectedId);
      printPurchaseReturn(updated, { company: printCtx.company, config: printCtx.configFor('PurchaseReturn') });
      return updated;
    },
    onSuccess: (updated) => {
      invalidateList();
      setMode('list');
      succeed(`Return ${updated.returnNumber} saved and posted — stock removed.`);
    },
    onError: fail,
  });

  const postMutation = useMutation({
    mutationFn: () => postReturn(selectedId!),
    onSuccess: () => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed('Return posted — stock removed.');
    },
    onError: fail,
  });

  const cancelMutation = useMutation({
    mutationFn: () => cancelReturn(selectedId!),
    onSuccess: () => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed('Draft return cancelled.');
    },
    onError: fail,
  });

  const products = productsQuery.data ?? [];
  const storedBs = (r: PurchaseReturnDto) => r.returnDateBs || isoToBsStr(r.returnDate);

  const newTotals = calcTotals(lines);
  const editTotals = calcTotals(edit.lines);

  const filtered = (returnsQuery.data ?? []).filter((r) => {
    const q = listSearch.trim().toLowerCase();
    if (!q) return true;
    return (
      r.returnNumber.toLowerCase().includes(q) ||
      (r.refInvoiceNumber ?? '').toLowerCase().includes(q) ||
      r.supplierName.toLowerCase().includes(q) ||
      r.returnDate.includes(q) ||
      (r.returnDateBs ?? '').toLowerCase().includes(q) ||
      String(r.grandTotalAmount).includes(q) ||
      r.status.toLowerCase().includes(q)
    );
  });

  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />

      <PageActionBar title="Purchase Return">
        {selectedId && ret && (mode === 'view' || mode === 'edit') && (
          <button className="btn btn-ghost" onClick={() => printPurchaseReturn(ret, { company: printCtx.company, config: printCtx.configFor('PurchaseReturn') })}>
            Print
          </button>
        )}
        <button
          className={mode === 'new' ? 'btn btn-primary' : 'btn btn-ghost'}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Debit Note'}
          onClick={startNew}
        >
          New Return
        </button>
        <button className={`btn ${mode === 'list' ? 'btn-primary' : 'btn-ghost'}`} onClick={openList}>
          View
        </button>
      </PageActionBar>

      {mode === 'new' && (
        <div className="pur-form">
          <fieldset
            disabled={formLocked}
            style={{ display: 'contents', border: 0, padding: 0, margin: 0, minWidth: 0 }}
          >
          <div className="pur-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                Debit Note No.
              </span>
              <span className="page-invoice-no">{nextNumberQuery.data?.returnNumber ?? '…'}</span>
            </div>
            <div className="type-seg" style={{ width: 280 }}>
              <button className={`type-seg-btn${returnMode === 'Trading' ? ' on' : ''}`} onClick={() => setReturnMode('Trading')}>
                Trading
              </button>
              <button className={`type-seg-btn${returnMode === 'NonTrading' ? ' on' : ''}`} onClick={() => setReturnMode('NonTrading')}>
                Non-trading
              </button>
              <button className={`type-seg-btn${returnMode === 'Mixed' ? ' on' : ''}`} onClick={() => setReturnMode('Mixed')}>
                Mixed
              </button>
            </div>
          </div>

          <div className="pur-kv">
            <div className="field">
              <label>Return Date (A.D.)</label>
              <input className="input" type="date" value={adIso} onChange={(e) => onAdChange(e.target.value)} />
            </div>
            <div className="field">
              <label>Return Date (B.S.)</label>
              <BsDateField parts={bs} onPatch={onBsPatch} />
            </div>
            <div className="field">
              <label>Party Name</label>
              <select className="input" value={supplierId} onChange={(e) => setSupplierId(e.target.value)}>
                <option value="">Select supplier…</option>
                {suppliers.map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
              </select>
            </div>
          </div>

          <div className="pur-kv2" style={{ gridTemplateColumns: '1fr 1fr' }}>
            <div className="field">
               <label>Ref. PI No. (Purchase Invoice) *</label>
               <RefInvoiceField value={originalInvoiceId} supplierId={supplierId} invoices={postedInvoices} onChange={onRefInvoice} />
            </div>
            <div className="field">
              <label>Remarks</label>
              <input className="input" value={narration} onChange={(e) => setNarration(e.target.value)} placeholder="Optional note about this return" />
            </div>
          </div>

          {withRef && (
            <div className="type-seg" style={{ width: 300, alignSelf: 'flex-start' }}>
              <button className={`type-seg-btn${returnKind === 'Full' ? ' on' : ''}`} onClick={() => onReturnKind('Full')}>
                Full Return
              </button>
              <button className={`type-seg-btn${returnKind === 'Partial' ? ' on' : ''}`} onClick={() => onReturnKind('Partial')}>
                Partial Return
              </button>
            </div>
          )}

          <div className="pur-body">
            <div className="pur-left">
              <AddRow
                d={draft}
                onPatch={patchDraft}
                onProduct={patchDraftProduct}
                onExpense={patchDraftExpense}
                onAdd={pushNewLine}
                mode={returnMode}
                items={
                  withRef
                    ? returnableItems
                        .filter((i) => i.productId)
                        .map((i) => ({
                          id: i.productId!,
                          name: i.productName ?? '',
                          note: `PI qty ${i.quantityPurchased} · returnable ${i.quantityRemaining}`,
                        }))
                    : purchasable.map((p) => ({ id: p.id, name: p.name }))
                }
                expenseItems={expenseOptions}
                getUnits={(pid) => allowedUnitsFor(products, pid)}
                allUnits={allUnits}
                hint={
                  withRef
                    ? returnKind === 'Full'
                      ? 'Full return — quantities are locked to what the referenced invoice can still take back.'
                      : 'Partial return — pick the items to send back; quantities are capped at what remains on the referenced invoice.'
                    : 'Open return — no referenced invoice, so no quantity caps apply.'
                }
              />

              <div className="pur-items">
                <div className="pur-items-head">
                  <span>Items ({lines.length})</span>
                  {withRef && returnableMap.size > 0 && (
                    <button className="btn btn-ghost" style={{ padding: '4px 10px', fontSize: 11.5 }} onClick={() => onReturnKind('Full')}>
                      Load Full Return
                    </button>
                  )}
                </div>
                <div className="pur-list-wrap">
                  {lines.length === 0 && (
                    <div className="empty-state" style={{ padding: '40px 20px' }}>
                      <span className="muted">No items added yet.</span>
                    </div>
                  )}
                  {lines.map((l, i) => (
                    <LineRow
                      key={l.key}
                      l={l}
                      onPatch={(p) => changeLine(i, p)}
                      onRemove={() => removeNewLine(i)}
                      getUnits={(pid) => allowedUnitsFor(products, pid)}
                      allUnits={allUnits}
                      lockQty={withRef && returnKind === 'Full'}
                      allowRemove={!(withRef && returnKind === 'Full')}
                    />
                  ))}
                </div>
              </div>
            </div>

            <div className="pur-side">
              <SummaryCard totals={newTotals} />
              <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                <button
                  className="btn btn-ghost"
                  style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                  disabled={saveNew.isPending || !supplierId || lines.length === 0}
                  onClick={() => saveNew.mutate({ post: false })}
                >
                  {saveNew.isPending ? <span className="spinner" /> : 'Save as Draft'}
                </button>
                <button
                  className="btn btn-primary"
                  style={{ flex: 1.3, justifyContent: 'center', padding: '12px' }}
                  disabled={saveNew.isPending || !supplierId || lines.length === 0}
                  onClick={() => saveNew.mutate({ post: true })}
                >
                  {saveNew.isPending ? <span className="spinner" /> : 'Save & Print'}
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
            <div className="form-card-title">Purchase Returns</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input
              placeholder="Search by return no., ref. invoice, party, date or amount…"
              value={listSearch}
              onChange={(e) => setListSearch(e.target.value)}
            />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table">
              <thead>
                <tr>
                  <th>Return #</th>
                  <th>Ref. PI</th>
                  <th>Party</th>
                  <th>Date (A.D.)</th>
                  <th>Date (B.S.)</th>
                  <th>Bill</th>
                  <th style={{ textAlign: 'right' }}>Net Amount</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((r) => (
                  <tr key={r.id} className="row-clickable" onClick={() => openReturn(r.id)} title="Open in view">
                    <td style={{ color: 'var(--text)' }}>{r.returnNumber}</td>
                    <td>{r.refInvoiceNumber ?? '—'}</td>
                    <td>{r.supplierName}</td>
                    <td>{formatDate(r.returnDate)}</td>
                    <td>{storedBs(r)}</td>
                    <td>
                      <span className="chip" style={{ padding: '2px 8px', fontSize: 10 }}>
                        {r.billType === 'Pan' ? 'PAN' : 'VAT'}
                      </span>
                      <span className="chip" style={{ padding: '2px 8px', fontSize: 10 }}>
                        {MODE_LABEL[r.mode as InvMode] ?? r.mode}
                      </span>
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(r.grandTotalAmount)}
                    </td>
                    <td>
                      <span className={`badge ${STATUS_BADGE[r.status]}`}>{r.status}</span>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No returns match your search.' : 'No purchase returns yet.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {mode === 'view' && ret && (
        <div className="doc-form" style={{ gap: 20 }}>
          <div className="form-head">
            <div className="form-card-title">
              <span style={{ fontWeight: 800 }}>{ret.returnNumber}</span>
              <span className={`badge ${STATUS_BADGE[ret.status]}`} style={{ marginLeft: 8 }}>
                {ret.status}
              </span>
              <span className="chip" style={{ marginLeft: 8, padding: '2px 8px', fontSize: 10 }}>
                {ret.billType === 'Pan' ? 'PAN' : 'VAT'} / {MODE_LABEL[ret.mode as InvMode] ?? ret.mode}
              </span>
            </div>
            <button
              className="btn btn-ghost"
              style={{ padding: '8px 12px', fontSize: 12.5 }}
              onClick={enterEdit}
              title={ret.status === 'Cancelled' ? 'Cancelled returns cannot be edited' : 'Edit this return'}
            >
              Edit
            </button>
          </div>
          <div className="page-sub">
            {ret.supplierName}
            {ret.refInvoiceNumber ? ` · Ref. PI: ${ret.refInvoiceNumber}` : ' · Open return'}
            {' · '}
            {formatDate(ret.returnDate)} (A.D.) · {storedBs(ret)} (B.S.)
          </div>

          <div className="scroll-x">
            <table className="doc-lines-table view-lines">
              <thead>
                <tr>
                  <th>Item</th>
                  <th>Unit</th>
                  <th style={{ textAlign: 'right' }}>Qty</th>
                  <th style={{ textAlign: 'right' }}>Rate</th>
                  <th style={{ textAlign: 'right' }}>Disc</th>
                  <th style={{ textAlign: 'right' }}>VAT%</th>
                  <th style={{ textAlign: 'right' }}>Amount</th>
                </tr>
              </thead>
              <tbody>
                {ret.lines.map((l) => (
                  <tr key={l.id}>
                    <td style={{ color: 'var(--text)' }}>
                      {l.productName ?? l.description ?? l.accountName}
                      {l.accountName && <span className="muted" style={{ fontSize: 10.5, marginLeft: 6 }}>(expense · {l.accountName})</span>}
                    </td>
                    <td>{l.unitName}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {l.quantity}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(l.rate)}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {Number(l.discountValue) ? (l.discountType === 'Amount' ? `Rs. ${l.discountValue}` : `${l.discountValue}%`) : '0'}
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {Number(l.vatPercent) ? `${l.vatPercent}%` : '0'}
                    </td>
                    <td style={{ textAlign: 'right', color: 'var(--text)' }} className="tabular">
                      {formatRs(l.lineAmount)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="bill-summary" style={{ width: '100%' }}>
            <div className="srow">
              <span>Gross Amount</span>
              <span className="tabular">{formatRs(ret.subTotalAmount)}</span>
            </div>
            <div className="srow">
              <span>Discounts</span>
              <span className="tabular" style={{ color: 'var(--success)' }}>
                – {formatRs(ret.discountAmount)}
              </span>
            </div>
            {ret.billType !== 'Pan' && (
              <div className="srow">
                <span>VAT</span>
                <span className="tabular">{formatRs(ret.vatAmount)}</span>
              </div>
            )}
            {ret.roundOffAmount !== 0 && (
              <div className="srow">
                <span>Round Off</span>
                <span className="tabular">{formatRs(ret.roundOffAmount)}</span>
              </div>
            )}
            <div className="srow total">
              <span>Net Amount</span>
              <span className="val tabular">{formatRs(ret.grandTotalAmount)}</span>
            </div>
          </div>
          {ret.narration ? <div className="doc-note"><b>Narration:</b> {ret.narration}</div> : null}

          {ret.status === 'Draft' && (
            <div className="form-foot" style={{ gap: 10 }}>
              <button
                className="btn btn-primary"
                style={{ flex: 1, justifyContent: 'center' }}
                disabled={postMutation.isPending || ret.lines.length === 0}
                onClick={() => postMutation.mutate()}
              >
                {postMutation.isPending ? <span className="spinner" /> : 'Post Now — stock removed'}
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
        </div>
      )}

      {mode === 'edit' && ret && (
        <div className="pur-form" style={{ gap: 10 }}>
          <div className="pur-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                Debit Note No.
              </span>
              <span className="page-invoice-no">{ret.returnNumber}</span>
              <span className={`badge ${STATUS_BADGE[ret.status]}`}>{ret.status}</span>
            </div>
            <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <div className="type-seg">
                <button className={`type-seg-btn${edit.mode === 'Trading' ? ' on' : ''}`} onClick={() => setEdit((s) => ({ ...s, mode: 'Trading' }))}>
                  Trading
                </button>
                <button className={`type-seg-btn${edit.mode === 'NonTrading' ? ' on' : ''}`} onClick={() => setEdit((s) => ({ ...s, mode: 'NonTrading' }))}>
                  Non-trading
                </button>
                <button className={`type-seg-btn${edit.mode === 'Mixed' ? ' on' : ''}`} onClick={() => setEdit((s) => ({ ...s, mode: 'Mixed' }))}>
                  Mixed
                </button>
              </div>
              <button className="btn btn-ghost" disabled={saveEdits.isPending} onClick={() => setMode('view')}>
                Cancel
              </button>
            </div>
          </div>

          <div className="pur-kv">
            <div className="field">
              <label>Return Date (A.D.)</label>
              <input className="input" type="date" value={edit.adIso} onChange={(e) => onEditAdChange(e.target.value)} />
            </div>
            <div className="field">
              <label>Return Date (B.S.)</label>
              <BsDateField parts={edit.bs} onPatch={onEditBsPatch} />
            </div>
            <div className="field">
              <label>Party Name</label>
              <select
                className="input"
                value={edit.supplierId}
                onChange={(e) => setEdit((s) => ({ ...s, supplierId: e.target.value }))}
              >
                <option value="">Select supplier…</option>
                {suppliers.map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
              </select>
            </div>
          </div>

          <div className="pur-kv2" style={{ gridTemplateColumns: '1fr 1fr' }}>
            <div className="field">
               <label>Ref. PI No. (Purchase Invoice) *</label>
               <RefInvoiceField
                 value={edit.originalInvoiceId}
                 supplierId={edit.supplierId}
                 invoices={postedInvoices}
                 onChange={(invId) => setEdit((s) => ({ ...s, originalInvoiceId: invId }))}
               />
            </div>
            <div className="field">
              <label>Remarks</label>
              <input
                className="input"
                value={edit.narration}
                onChange={(e) => setEdit((s) => ({ ...s, narration: e.target.value }))}
                placeholder="Optional note about this return"
              />
            </div>
          </div>

          <div className="pur-body">
            <div className="pur-left">
              <AddRow
                d={edit.draft}
                onPatch={setEditLineDraft}
                onProduct={setEditLineDraftProduct}
                onExpense={setEditLineDraftExpense}
                onAdd={pushEditLine}
                mode={edit.mode}
                items={purchasable.map((p) => ({ id: p.id, name: p.name }))}
                expenseItems={expenseAccounts.map((a) => ({ accountId: a.id, accountName: a.name, description: '' }))}
                getUnits={(pid) => allowedUnitsFor(products, pid)}
                allUnits={allUnits}
              />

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
                  {edit.lines.map((l, i) => (
                    <LineRow key={l.key} l={l} onPatch={(p) => changeEditLine(i, p)} onRemove={() => removeEditLine(i)} unitEditable getUnits={(pid) => allowedUnitsFor(products, pid)} allUnits={allUnits} />
                  ))}
                </div>
              </div>
            </div>

            <div className="pur-side">
              <SummaryCard totals={editTotals} />
              <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                <button
                  className="btn btn-primary"
                  style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                  disabled={saveEdits.isPending || edit.lines.length === 0}
                  onClick={() => saveEdits.mutate()}
                >
                  {saveEdits.isPending ? <span className="spinner" /> : 'Save & Print'}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {selectedId && (mode === 'view' || mode === 'edit') && !ret && (
        <div className="doc-form" style={{ alignItems: 'center', padding: 40 }}>
          <span className="spinner" />
        </div>
      )}
    </div>
  );
}