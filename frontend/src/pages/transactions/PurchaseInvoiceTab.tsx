import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createParty, createProduct, listParties, listProducts, listUnits } from '../../api/masters';
import {
  addInvoiceLine,
  cancelInvoice,
  createInvoice,
  getInvoice,
  getNextInvoiceNumber,
  listInvoices,
  postInvoice,
  recordInvoicePayment,
  removeInvoiceLine,
  updateInvoiceHeader,
  updateInvoiceLine,
} from '../../api/purchase';
import type { ChartOfAccountDto, PurchaseInvoiceDto } from '../../api/types';
import { listAccounts } from '../../api/accounting';
import { Banner, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { bsDaysInMonth, bsYears, fromBsDate, isoToBsStr, toBsDate } from '../../lib/nepaliDate';
import { printPurchaseInvoice } from '../../lib/printPurchase';
import { usePrintContext } from '../../lib/printFormat';
import { bankAccountOptions, effectivePaymentMode, PURCHASE_ENTRY_PAYMENT_MODES, PURCHASE_RECORD_PAYMENT_MODES } from '../../lib/paymentModes';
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
  /** Expense lines only: the ledger and optional sub-ledger picked ON THIS LINE   *  (not on the invoice header). `accountId`/`accountName` stay the resolved   *  leaf that actually gets posted. */ ledgerId: string;
  subLedgerId: string;
}
function lineDisplayName(l: Pick<DraftLine, 'kind' | 'description' | 'accountName' | 'productName'>): string {
  // An expense line IS its account: the sub-ledger when one was picked, the
  // ledger itself otherwise. The free-text description is optional and rides
  // along — it never identifies the line on its own.
  return l.kind === 'Expense' ? l.accountName || l.description.trim() || '(expense line)' : l.productName;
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
    ledgerId: '',
    subLedgerId: '',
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
function withoutVat(l: DraftLine): DraftLine {
  return l.vat === '0' ? l : { ...l, vat: '0' };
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
function calcTotals(lines: Pick<DraftLine, 'qty' | 'rate' | 'discType' | 'discValue' | 'vat'>[], billDiscType: DiscKind, billDiscValue: number): Totals {
  const gross = lines.reduce((s, l) => s + lineGross(l), 0);
  const lineDiscTotal = lines.reduce((s, l) => s + lineDisc(l), 0);
  const base = gross - lineDiscTotal;
  let bill = billDiscType === 'Rate' ? (base * billDiscValue) / 100 : billDiscValue;
  bill = Math.min(Math.max(bill, 0), Math.max(base, 0));
  bill = round2(bill);
  const vat = lines.reduce((s, l) => {
    const net = lineGross(l) - lineDisc(l);
    const taxable = net - (base > 0 ? (bill * net) / base : 0);
    return s + taxable * ((Number(l.vat) || 0) / 100);
  }, 0);
  const vatR = round2(vat);
  const raw = gross - lineDiscTotal - bill + vatR;
  const net = Math.round(raw);
  return { gross: round2(gross), lineDisc: round2(lineDiscTotal), billDisc: bill, vat: vatR, roundOff: net - raw, net, raw };
}
interface EditState {
  mode: InvMode;
  supplierId: string;
  refNo: string;
  adIso: string;
  bs: BsParts;
  billType: 'Vat' | 'Pan';
  payMode: string;
  paid: string;
  chequeBank: string;
  chequeNo: string;
  chequeDate: string;
  pdc: boolean;
  bankAccountId: string;
  narration: string;
  billDiscType: DiscKind;
  billDiscValue: string;
  removedIds: string[];
  lines: DraftLine[];
  draft: DraftLine;
}
function emptyEdit(): EditState {
  const iso = todayIso();
  return {
    mode: 'Trading',
    supplierId: '',
    refNo: '',
    adIso: iso,
    bs: bsFromIso(iso),
    billType: 'Vat',
    payMode: 'Cash',
    paid: '',
    chequeBank: '',
    chequeNo: '',
    chequeDate: '',
    pdc: false,
    bankAccountId: '',
    narration: '',
    billDiscType: 'Amount',
    billDiscValue: '0',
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
          <rect x="3" y="4" width="18" height="17" rx="2" /> <path d="M16 2v4M8 2v4M3 10h18" />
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
  return [{ unitId: product.unitId, unitName: product.unitName }, ...(product.unitConversions ?? []).map((c) => ({ unitId: c.unitId, unitName: c.unitName }))];
}
function SummaryCard({ totals, vatVisible }: { totals: Totals; vatVisible: boolean }) {
  return (
    <div className="bill-summary">
      <div className="srow">
        <span>Gross Amount</span> <span className="tabular">{formatRs(totals.gross)}</span>
      </div>
      <div className="srow">
        <span>Discounts</span>
        <span className="tabular" style={{ color: 'var(--success)' }}>
          – {formatRs(totals.lineDisc + totals.billDisc)}
        </span>
      </div>
      {vatVisible && (
        <div className="srow">
          <span>VAT</span> <span className="tabular">{formatRs(totals.vat)}</span>
        </div>
      )}
      {totals.roundOff !== 0 && (
        <div className="srow">
          <span>Round Off</span> <span className="tabular">{formatRs(totals.roundOff)}</span>
        </div>
      )}
      <div className="srow total">
        <span>Net Amount</span> <span className="val tabular">{formatRs(totals.net)}</span>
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
  accounts,
  grid,
  columns,
  unitEditable,
  vatLocked,
}: {
  l: DraftLine;
  onPatch: (p: Partial<DraftLine>) => void;
  onRemove: () => void;
  getUnits: (productId: string) => UnitOption[];
  allUnits?: UnitOption[];
  accounts: ChartOfAccountDto[];
  grid?: CSSProperties;
  /** The shared ledger columns of the whole list — a product row in a Mixed   *  list fills them with spacers so it still lines up with expense rows. */ columns?: LineColumns;
  unitEditable?: boolean;
  vatLocked?: boolean;
}) {
  const units = l.kind === 'Expense' ? (allUnits ?? []) : getUnits(l.productId);
  const cols = columns ?? { expense: l.kind === 'Expense', sub: false, product: l.kind === 'Product' };
  const isExpense = l.kind === 'Expense';
  const patchLedger = (patch: { ledgerId?: string; subLedgerId?: string }) => {
    const next = { ledgerId: patch.ledgerId ?? l.ledgerId, subLedgerId: patch.subLedgerId ?? l.subLedgerId };
    const acc = resolveLineAccount(accounts, next.ledgerId, next.subLedgerId);
    onPatch({ ledgerId: next.ledgerId, subLedgerId: next.subLedgerId, accountId: acc?.accountId ?? '', accountName: acc?.accountName ?? '' });
  };
  return (
    <div className="pur-row" style={grid}>
      {!isExpense ? (
        <div className="pur-name" title={l.productName}>
          {lineDisplayName(l)}
        </div>
      ) : (
        cols.product && (
          <div className="pur-name" title={l.accountName}>
            {lineDisplayName(l)}
          </div>
        )
      )}
      {cols.expense &&
        (isExpense ? (
          <LineLedgerPickers ledgerId={l.ledgerId} subLedgerId={l.subLedgerId} onChange={patchLedger} accounts={accounts} compact forceSub={cols.sub} />
        ) : (
          <>
            <span /> {cols.sub && <span />}
          </>
        ))}
      {unitEditable ? (
        <select className="input" value={l.unitId} disabled={!units.length} onChange={(e) => onPatch({ unitId: e.target.value })}>
          {units.map((u) => (
            <option key={u.unitId} value={u.unitId}>
              {u.unitName}
            </option>
          ))}
        </select>
      ) : (
        <div style={{ fontSize: 11.5, color: 'var(--text-dim)' }}> {units.find((u) => u.unitId === l.unitId)?.unitName ?? '—'} </div>
      )}
      <input className="input" type="number" step="0.001" value={l.qty} onChange={(e) => onPatch({ qty: e.target.value })} />
      <input className="input" type="number" step="0.01" value={l.rate} onChange={(e) => onPatch({ rate: e.target.value })} />
      <DiscCell discType={l.discType} discValue={l.discValue} onType={(t) => onPatch({ discType: t })} onValue={(v) => onPatch({ discValue: v })} />
      <input className="input" type="number" step="0.01" value={l.vat} disabled={vatLocked} onChange={(e) => onPatch({ vat: e.target.value })} />
      <div style={{ textAlign: 'right', fontWeight: 600, color: 'var(--text)', fontVariantNumeric: 'tabular-nums' }}> {formatRs(lineAmount(l))} </div>
      {isExpense ? (
        <div className="pur-name" title={l.description.trim() ? `${l.accountName} · ${l.description.trim()}` : l.accountName}>
          {/* Mixed has an Item column, so the account name lives there and this
              cell is purely the (now optional) description. Non-trading has no
              Item column at all, so the account name stays here instead. */}
          {cols.product ? (
            l.description.trim()
          ) : (
            <>
              {lineDisplayName(l)}
              {l.description.trim() && (
                <span className="muted" style={{ fontSize: 10.5, marginLeft: 6 }}>
                  {l.description.trim()}
                </span>
              )}
            </>
          )}
        </div>
      ) : (
        cols.expense && <span />
      )}
      <button className="line-btn" title="Remove line" onClick={onRemove}>
        ✕
      </button>
    </div>
  );
}
function ChooseKind({ mode, value, onChange }: { mode: InvMode; value: LineKind; onChange: (k: LineKind) => void }) {
  const kinds = allowedKinds(mode);
  if (kinds.length === 1) return null;
  return (
    <div className="pur-kind-bar">
      <div className="type-seg" style={{ width: 'auto' }}>
        <button type="button" className={`type-seg-btn${value === 'Product' ? ' on' : ''}`} onClick={() => onChange('Product')}>
          Item
        </button>
        <button type="button" className={`type-seg-btn${value === 'Expense' ? ' on' : ''}`} onClick={() => onChange('Expense')}>
          Expense
        </button>
      </div>
    </div>
  );
}
/** Expense ledgers, i.e. the accounts a non-trading line can post to. A group is *  kept in the list (a group with children is pickable, then narrowed by sub-ledger) *  but a group with nothing POSTABLE under it is useless — the backend rejects a *  line pointing at a group, and offering it would strand the operator on a *  sub-ledger list with no valid choices. */ function expenseLedgersOf(
  accounts: ChartOfAccountDto[],
): ChartOfAccountDto[] {
  return accounts
    .filter((a) => a.accountType === 'Expense' && (!a.isGroup || subLedgersOf(accounts, a.id).length > 0))
    .sort((a, b) => a.name.localeCompare(b.name));
}
/** The sub-ledgers of a chosen ledger: its direct children that can actually be *  posted to. A nested child GROUP is left out — the chart allows one more level *  of grouping, but the backend's expense-account check refuses a group, so *  offering one here would only produce a save-time error. Empty means the ledger *  is a leaf, so the line posts to it directly and no sub-ledger is asked for. */ function subLedgersOf(
  accounts: ChartOfAccountDto[],
  ledgerId: string,
): ChartOfAccountDto[] {
  return accounts.filter((a) => a.parentAccountId === ledgerId && !a.isGroup).sort((a, b) => a.name.localeCompare(b.name));
}
/** True when the chosen ledger has sub-ledgers worth asking for — drives both *  whether the Sub Ledger column appears and whether the grid gains a track. */ function showsSubLedger(
  accounts: ChartOfAccountDto[],
  ledgerId: string,
): boolean {
  return !!ledgerId && subLedgersOf(accounts, ledgerId).length > 0;
}
/** Grid tracks for a purchase line row, in the order the cells render: *  Item (only when a product row needs one), Ledger, Sub Ledger, Unit, Qty, *  Rate, Discount, VAT, Amount, Description, then the add/remove button. *  Description deliberately sits LAST, after Amount, while the Item column *  stays FIRST -- a Mixed list therefore needs both tracks at once and each row *  leaves the one it does not use as an empty spacer. The template only ever *  grows: an expense line adds Ledger (plus Sub Ledger when the chosen ledger *  actually has sub-ledgers), and without a fixed track count those extra *  selects would spill into an implicit second grid row and every column after *  Ledger would land under the wrong heading. * *  `LineColumns` is the ONE description of a rows' columns: the heading, the *  cell count and the tracks are all derived from it, and a Mixed list computes *  it once so a product row and an expense row stay in the same columns (each *  fills the tracks it does not use with spacers). */ type LineColumns =
  { expense: boolean; sub: boolean; product: boolean };
const PRODUCT_LINE_TRACKS = '1.5fr 0.85fr 0.55fr 0.7fr 1fr 0.55fr 0.85fr 42px';
function lineGridStyle(c: LineColumns): CSSProperties {
  if (c.product && !c.expense) return { gridTemplateColumns: PRODUCT_LINE_TRACKS };
  const tracks: string[] = [];
  if (c.product) tracks.push('1.5fr'); // Item
  if (c.expense) tracks.push('0.85fr'); // Ledger
  if (c.expense && c.sub) tracks.push('0.85fr'); // Sub Ledger
  tracks.push('0.85fr', '0.55fr', '0.7fr', '1fr', '0.55fr', '0.85fr'); // Unit, Qty, Rate, Discount, VAT, Amount
  if (c.expense) tracks.push('1.5fr'); // Description, deliberately LAST so it sits after Amount
  tracks.push('42px'); // add / remove
  return { gridTemplateColumns: tracks.join(' ') };
}
/** Rebuild a saved expense line's ledger + sub-ledger pair from the single leaf *  account that was stored on it. The leaf IS the sub-ledger when its parent is *  the ledger; otherwise the leaf is itself the ledger and there is no sub-ledger. *  Returns empty ids for a line with no account so the picker shows the blank *  option instead of silently keeping a stale value. */ export function ledgerPairFromAccount(
  accounts: ChartOfAccountDto[],
  accountId: string | null | undefined,
): { ledgerId: string; subLedgerId: string } {
  if (!accountId) return { ledgerId: '', subLedgerId: '' };
  const acc = accounts.find((a) => a.id === accountId);
  if (!acc) return { ledgerId: '', subLedgerId: '' };
  const parent = acc.parentAccountId ? accounts.find((a) => a.id === acc.parentAccountId) : undefined;
  if (parent && !parent.isGroup) return { ledgerId: parent.id, subLedgerId: acc.id };
  return { ledgerId: acc.id, subLedgerId: '' };
}
/** A group can only be posted THROUGH one of its children, so a chosen group *  always needs a sub-ledger. A leaf ledger never does — the sub-ledger stays *  optional and simply isn't offered. */ export function resolveLineAccount(
  accounts: ChartOfAccountDto[],
  ledgerId: string,
  subLedgerId: string,
): { accountId: string; accountName: string } | null {
  const ledger = accounts.find((a) => a.id === ledgerId);
  if (!ledger) return null; // A stale/hand-set sub-ledger pointing at a group is ignored rather than
  // resolved — the backend refuses a group, so resolving one would only turn a
  // visible problem into a save-time error.
  const sub = subLedgerId ? accounts.find((a) => a.id === subLedgerId) : null;
  if (sub && !sub.isGroup) return { accountId: sub.id, accountName: sub.name };
  if (ledger.isGroup) return null;
  return { accountId: ledger.id, accountName: ledger.name };
}

/** UI-006 (re-test): true when the staged draft row is complete enough that
 *  "+ Add" would commit it — mirrors AddRow's own disabled logic exactly, so
 *  the "staged" hint beside the Items counter can never disagree with the
 *  button. The counter sitting at Items (0) while a filled row looks ready
 *  was the tester's remaining complaint. */
function draftReady(d: DraftLine, mode: InvMode, accounts: ChartOfAccountDto[]): boolean {
  return effectiveKind(mode, d.kind) === 'Expense'
    ? !!resolveLineAccount(accounts, d.ledgerId, d.subLedgerId) && !!d.unitId
    : !!d.productId;
}
function LineLedgerPickers({
  ledgerId,
  subLedgerId,
  onChange,
  accounts,
  compact,
  forceSub,
}: {
  ledgerId: string;
  subLedgerId: string;
  onChange: (patch: { ledgerId?: string; subLedgerId?: string }) => void;
  accounts: ChartOfAccountDto[];
  compact?: boolean;
  /** Render the Sub Ledger cell even when this particular ledger has no   *  sub-ledgers — a row in a list whose grid reserves that track still has to   *  fill it, or every column after it shifts one place left. */ forceSub?: boolean;
}) {
  const ledgers = expenseLedgersOf(accounts);
  const chosen = ledgers.find((a) => a.id === ledgerId) ?? null;
  const children = chosen ? subLedgersOf(accounts, chosen.id) : []; // A group has to be narrowed to one of its children before it can be posted,
  // so a group always asks for a sub-ledger. A leaf ledger posts on its own and
  // is never asked for one. The select is rendered iff the chosen ledger HAS
  // postable children — the same test the grid uses, so a rendered select never
  // leaves its heading and track missing.
  const needsSub = !!chosen?.isGroup;
  const renderSub = children.length > 0 || !!forceSub;
  return (
    <>
      <select className="input" value={ledgerId} onChange={(e) => onChange({ ledgerId: e.target.value, subLedgerId: '' })} title="Ledger account for this line">
        <option value="">{compact ? 'Ledger…' : 'Select ledger…'}</option>
        {ledgers.map((a) => (
          <option key={a.id} value={a.id}>
            {a.name} {a.isGroup ? ' (group)' : ''}
          </option>
        ))}
      </select>
      {renderSub && (
        <select
          className="input"
          value={children.length > 0 ? subLedgerId : ''}
          disabled={children.length === 0}
          onChange={(e) => onChange({ subLedgerId: e.target.value })}
          title={children.length === 0 ? 'No sub-ledgers under this ledger' : needsSub ? 'Sub-ledger (required for a group)' : 'Sub-ledger (optional)'}
        >
          <option value="">{children.length === 0 ? '—' : needsSub ? 'Select sub ledger…' : 'No sub-ledger'}</option>
          {children.map((a) => (
            <option key={a.id} value={a.id}>
              {a.name}
            </option>
          ))}
        </select>
      )}
    </>
  );
}
function AddRow({
  d,
  onPatch,
  onProduct,
  onAdd,
  onRequestProductAdd,
  mode,
  purchasable,
  accounts,
  columns,
  getUnits,
  allUnits,
  vatLocked = false,
}: {
  d: DraftLine;
  onPatch: (p: Partial<DraftLine>) => void;
  onProduct: (productId: string) => void;
  onAdd: () => void;
  onRequestProductAdd?: () => void;
  mode: InvMode;
  purchasable: Array<{ id: string; name: string }>;
  accounts: ChartOfAccountDto[];
  /** Shared ledger columns for the whole form - the entry head, this draft row   *  and 
every saved row agree on them, so the draft and the list below it can   *  never fall out of column. */ columns: 
LineColumns;
  getUnits: (productId: string) => UnitOption[];
  allUnits: UnitOption[];
  vatLocked?: boolean;
}) {
  const isExpense = effectiveKind(mode, d.kind) === 'Expense';
  const units = isExpense ? allUnits : getUnits(d.productId); // The account this line will actually post to: the sub-ledger when one is
  // picked, else the ledger itself. Null until a postable account is chosen.
  const resolved = isExpense ? resolveLineAccount(accounts, d.ledgerId, d.subLedgerId) : null; // One shared description of the ledger columns for the whole form: the head,
  // this draft row and every saved row derive from it, so a Mixed list (and a
  // draft that doesn't match the list yet) can't drift into different columns.
  const cols = columns;
  const grid = lineGridStyle(cols);
  const patchLedger = (patch: { ledgerId?: string; subLedgerId?: string }) => {
    const next = { ledgerId: patch.ledgerId ?? d.ledgerId, subLedgerId: patch.subLedgerId ?? d.subLedgerId };
    const acc = resolveLineAccount(accounts, next.ledgerId, next.subLedgerId);
    onPatch({
      kind: 'Expense',
      ledgerId: next.ledgerId,
      subLedgerId: next.subLedgerId,
      accountId: acc?.accountId ?? '',
      accountName: acc?.accountName ?? '',
      productId: '',
      productName: '',
    });
  };
  return (
    <div className="pur-entry">
      <ChooseKind mode={mode} value={d.kind} onChange={(k) => onPatch(switchKind(d, k))} />
      <div className="pur-entry-head" style={grid}>
        {cols.product && <span>Item</span>} {cols.expense && <span>Ledger</span>} {cols.sub && <span>Sub Ledger</span>} <span>Unit</span>
        <span>Qty</span> <span>Rate</span> <span>Discount</span> <span>VAT %</span> <span style={{ textAlign: 'right' }}>Amount</span>{' '}
        {cols.expense && <span>Description</span>} <span />
      </div>
      <div className="pur-foot-row" style={grid}>
        {!isExpense ? (
          <div className="field-row">
            <select className="input" value={d.productId} onChange={(e) => onProduct(e.target.value)}>
              <option value="">Select item.</option>
              {purchasable.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
            {onRequestProductAdd && (
              <button
                type="button"
                className="line-btn add"
                title="Add a new item"
                style={{ alignSelf: 'center' }}
                onClick={onRequestProductAdd}
              >
                +
              </button>
            )}
          </div>
        ) : (
          cols.product &&
          (resolved ? (
            <div className="pur-name" title={resolved.accountName}>
              {resolved.accountName}
            </div>
          ) : (
            <span />
          ))
        )}
        {isExpense && (
          <LineLedgerPickers ledgerId={d.ledgerId} subLedgerId={d.subLedgerId} onChange={patchLedger} accounts={accounts} compact forceSub={cols.sub} />
        )}
        {!isExpense && cols.expense && (
          <>
            <span /> {cols.sub && <span />}
          </>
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
        <input className="input" type="number" step="0.01" value={d.vat} disabled={vatLocked} onChange={(e) => onPatch({ vat: e.target.value })} />
        <div style={{ textAlign: 'right', fontWeight: 600, color: 'var(--text-dim)', fontVariantNumeric: 'tabular-nums' }}>
          {isExpense ? (resolved ? formatRs(lineAmount(d)) : '') : d.productId ? formatRs(lineAmount(d)) : ''}
        </div>
        {isExpense ? (
          <input
            className="input"
            value={d.description}
            maxLength={500}
            placeholder="What was bought, e.g. Thermal roll 80x50"
            onChange={(e) => onPatch({ kind: 'Expense', description: e.target.value, productId: '', productName: '' })}
          />
        ) : (
          cols.expense && <span />
        )}
        {/* QA UI-006: the bare "+" read as decoration — an explicit label on
            the last (auto-sized, empty-header) column makes the affordance
            obvious without touching the grid's column widths. */}
        <button className="line-btn add" title="Add this line to the invoice" disabled={isExpense ? !resolved || !d.unitId : !d.productId} onClick={onAdd}>
          + Add
        </button>
      </div>
    </div>
  );
}
function switchKind(d: DraftLine, kind: LineKind): Partial<DraftLine> {
  if (d.kind === kind) return {};
  if (kind === 'Expense') return { kind, productId: '', productName: '', unitId: '' };
  return { kind, accountId: '', accountName: '', description: '', unitId: '', ledgerId: '', subLedgerId: '' };
}
export function PurchaseInvoiceTab() {
  const queryClient = useQueryClient();
  const printCtx = usePrintContext();
  const { banner, fail, succeed, clear } = useBanner();
  const [mode, setMode] = useState<Mode>('new');
  const [formLocked, setFormLocked] = useState(true);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [listSearch, setListSearch] = useState('');
  const [supplierId, setSupplierId] = useState('');
  const [refNo, setRefNo] = useState('');
  const [adIso, setAdIso] = useState(todayIso());
  const [bs, setBs] = useState<BsParts>(() => bsFromIso(todayIso()));
  const [billType, setBillType] = useState<'Vat' | 'Pan'>('Vat');
  const [invMode, setInvMode] = useState<InvMode>('Trading');
  const [narration, setNarration] = useState('');
  const [payMode, setPayMode] = useState('Cash');
  const [paid, setPaid] = useState('');
  const [chequeBank, setChequeBank] = useState('');
  const [chequeNo, setChequeNo] = useState('');
  const [chequeDate, setChequeDate] = useState('');
  const [payPdc, setPayPdc] = useState(false);
  const [payBankAccountId, setPayBankAccountId] = useState('');
  const [billDiscType, setBillDiscType] = useState<DiscKind>('Amount');
  const [billDiscValue, setBillDiscValue] = useState('');
  const [lines, setLines] = useState<DraftLine[]>([]);
  const [draft, setDraft] = useState<DraftLine>(() => emptyDraft());
  const [edit, setEdit] = useState<EditState>(() => emptyEdit());
  const [payAmount, setPayAmount] = useState('');
  const [payMode2, setPayMode2] = useState('Cash');
  const [pvChequeBank, setPvChequeBank] = useState('');
  const [pvChequeNo, setPvChequeNo] = useState('');
  const [pvChequeDate, setPvChequeDate] = useState('');
  const [payPdc2, setPayPdc2] = useState(false);
  const [payBankAccountId2, setPayBankAccountId2] = useState('');
  // Inline "instant add" party popup: opened from the + next to the Party select,
  // remembers whether the new entry or the edit form asked for it so the saved
  // party lands in the right one.
  const [partyAddFor, setPartyAddFor] = useState<'new' | 'edit' | null>(null);
  const [newParty, setNewParty] = useState({ name: '', phone: '', address: '', pan: '' });
  // Inline "instant add" product popup for purchase item lines
  const [productAddFor, setProductAddFor] = useState<'newDraft' | 'editDraft' | null>(null);
  const [newProduct, setNewProduct] = useState({
    name: '',
    productType: 'Inventory' as 'Inventory' | 'Consumable' | 'Raw',
    unitId: '',
    purchasePrice: '',
    salePrice: '',
    isVatApplicable: true,
    reorderLevel: '',
    trackInPos: true,
    isActive: true,
  });
  const suppliersQuery = useQuery({ queryKey: ['suppliers'], queryFn: () => listParties({ partyType: undefined, activeOnly: true }) });
  const productsQuery = useQuery({ queryKey: ['products'], queryFn: () => listProducts() });
  const unitsQuery = useQuery({ queryKey: ['units'], queryFn: listUnits });
  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });
  const invoicesQuery = useQuery({ queryKey: ['purchase-invoices'], queryFn: () => listInvoices() });
  const invoiceQuery = useQuery({ queryKey: ['purchase-invoice', selectedId], queryFn: () => getInvoice(selectedId!), enabled: !!selectedId });
  const nextNumberQuery = useQuery({
    queryKey: ['purchase-next-number', adIso],
    queryFn: () => getNextInvoiceNumber(adIso),
    enabled: mode === 'new',
    staleTime: 3000,
  });
  const purchasable = (productsQuery.data ?? []).filter((p) => p.productType === 'Inventory' || p.productType === 'Consumable' || p.productType === 'Raw');
  const allUnits: UnitOption[] = (unitsQuery.data ?? []).map((u) => ({ unitId: u.id, unitName: u.name }));
  const suppliers = (suppliersQuery.data ?? []).filter((p) => p.partyType === 'Supplier' || p.partyType === 'Both');
  const invoice = invoiceQuery.data ?? null;
  const entryPaymentModes = PURCHASE_ENTRY_PAYMENT_MODES;
  const recordPaymentModes = PURCHASE_RECORD_PAYMENT_MODES;
  const bankAccounts = bankAccountOptions(accountsQuery.data);
  const addPartyMutation = useMutation({
    mutationFn: async () => {
      const name = newParty.name.trim();
      if (!name) throw new Error('Party name is required.');
      return createParty({
        partyType: 'Supplier',
        name,
        phone: newParty.phone.trim() || null,
        email: null,
        address: newParty.address.trim() || null,
        vatOrPanNumber: newParty.pan.trim() || null,
        openingBalanceAmount: 0,
        openingBalanceType: 'Dr',
        creditLimit: null,
      });
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['suppliers'] });
      if (partyAddFor === 'edit') setEdit((s) => ({ ...s, supplierId: saved.id }));
      else setSupplierId(saved.id);
      setPartyAddFor(null);
      setNewParty({ name: '', phone: '', address: '', pan: '' });
      succeed(`Party "${saved.name}" added and selected.`);
    },
    onError: fail,
  });
  const addProductMutation = useMutation({
    mutationFn: async () => {
      const name = newProduct.name.trim();
      if (!name) throw new Error('Product name is required.');
      const unitId = newProduct.unitId.trim();
      if (!unitId) throw new Error('Unit is required.');
      const purchasePrice = Number(newProduct.purchasePrice) || 0;
      const salePrice = Number(newProduct.salePrice) || 0;
      const reorderLevel = Number(newProduct.reorderLevel) || 0;
      return createProduct({
        name,
        productType: newProduct.productType,
        unitId,
        purchasePrice,
        salePrice,
        isVatApplicable: newProduct.isVatApplicable,
        reorderLevel,
        trackInPos: newProduct.trackInPos,
        isActive: newProduct.isActive,
        categoryId: null,
        groupId: null,
        itemCode: null,
        barcode: null,
        vatRatePercent: 13,
      });
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['products'] });
      if (productAddFor === 'editDraft') {
        setEditLineDraftProduct(saved.id);
      } else if (productAddFor === 'newDraft') {
        patchDraftProduct(saved.id);
      }
      setProductAddFor(null);
      setNewProduct({
        name: '',
        productType: 'Inventory',
        unitId: '',
        purchasePrice: '',
        salePrice: '',
        isVatApplicable: true,
        reorderLevel: '',
        trackInPos: true,
        isActive: true,
      });
      succeed(`Item "${saved.name}" added and selected.`);
    },
    onError: fail,
  });
  useEffect(() => {
    if (mode === 'edit' && invoice) seedEdit(invoice); // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mode, invoice?.id]);
  function invalidateList() {
    queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
  }
  function refreshDetail(id: string) {
    queryClient.invalidateQueries({ queryKey: ['purchase-invoice', id] });
    invalidateList();
  }
  function resetNew() {
    setSupplierId('');
    setRefNo('');
    setNarration('');
    setInvMode('Trading');
    setPayMode('Cash');
    setPaid('');
    setChequeBank('');
    setChequeNo('');
    setChequeDate('');
    setPayPdc(false);
    setPayBankAccountId('');
    setBillDiscType('Amount');
    setBillDiscValue('');
    const iso = todayIso();
    setAdIso(iso);
    setBs(bsFromIso(iso));
    setBillType('Vat');
    setLines([]);
    setDraft(emptyDraft());
  }
  function startNew() {
    resetNew();
    setFormLocked(false);
    setSelectedId(null);
    setListSearch('');
    setMode('new');
  }
  // Return to a fresh new-entry form WITHOUT enabling data entry. Used by the
  // View/List close button and after a save, so the only way to unlock the
  // entry form is the explicit "New" button.
  function resetLocked() {
    resetNew();
    setFormLocked(true);
    setSelectedId(null);
    setListSearch('');
    setMode('new');
  }
  function openList() {
    setSelectedId(null);
    setListSearch('');
    setMode('list');
  }
  function openInvoice(id: string) {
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
  function seedEdit(inv: PurchaseInvoiceDto) {
    const accounts = accountsQuery.data ?? [];
    setEdit({
      mode: inv.mode === 'NonTrading' || inv.mode === 'Mixed' ? inv.mode : 'Trading',
      supplierId: inv.supplierId,
      refNo: inv.supplierReferenceNo ?? '',
      adIso: inv.invoiceDate,
      bs: bsFromIso(inv.invoiceDate),
      billType: inv.billType === 'Pan' ? 'Pan' : 'Vat',
      payMode: 'Cash',
      paid: '',
      chequeBank: '',
      chequeNo: '',
      chequeDate: '',
      pdc: false,
      bankAccountId: '',
      narration: inv.narration ?? '',
      billDiscType: inv.discountType === 'Rate' ? 'Rate' : 'Amount',
      billDiscValue: String(inv.discountValue),
      removedIds: [],
      lines: inv.lines.map((l) => ({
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
        vat: String(l.vatPercent), // Rebuild the picker pair from the single account the line was saved with.
        ...ledgerPairFromAccount(accounts, l.accountId),
      })),
      draft: emptyDraft(),
    });
  }
  function enterEdit() {
    if (!invoice) return;
    seedEdit(invoice);
    setMode('edit');
  }
  function patchDraft(patch: Partial<DraftLine>) {
    setDraft((d) => ({ ...d, ...patch }));
  }
  function onPayModeChange(v: string) {
    setPayMode(v);
    if (v === 'Credit') setPaid('');
  }
  function onEditPayModeChange(v: string) {
    setEdit((s) => ({ ...s, payMode: v, paid: v === 'Credit' ? '' : s.paid }));
  }
  function patchDraftProduct(productId: string) {
    const product = products.find((p) => p.id === productId);
    setDraft((d) => ({
      ...d,
      kind: 'Product',
      productId,
      productName: product?.name ?? '',
      unitId: product ? product.unitId : '',
      rate: d.rate === '0' && product && product.purchasePrice > 0 ? String(product.purchasePrice) : d.rate,
    }));
  }
  function pushNewLine() {
    const d = draft;
    const isExpense = effectiveKind(invMode, d.kind) === 'Expense';
    let line = d;
    if (isExpense) {
      const acc = resolveLineAccount(accountsQuery.data ?? [], d.ledgerId, d.subLedgerId);
      if (!acc) {
        fail(d.ledgerId ? 'That ledger is a group — pick one of its sub-ledgers for this line.' : 'Pick a ledger account for this line.');
        return;
      }
      if (!d.unitId) {
        fail('Pick a unit for the expense line.');
        return;
      }
      line = { ...d, kind: 'Expense', accountId: acc.accountId, accountName: acc.accountName };
    } else if (!d.productId || !d.unitId) {
      fail('Pick an item and its unit before adding the line.');
      return;
    }
    if (Number(d.qty) <= 0) {
      fail('Quantity must be greater than zero.');
      return;
    }
    setLines((prev) => [...prev, { ...line, key: `new-${Date.now()}-${Math.random().toString(36).slice(2, 7)}` }]);
    setDraft({ ...emptyDraft(), kind: invMode === 'NonTrading' ? 'Expense' : 'Product', vat: d.vat });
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
  function pushEditLine() {
    const d = edit.draft;
    const isExpense = effectiveKind(edit.mode, d.kind) === 'Expense';
    let line = d;
    if (isExpense) {
      const acc = resolveLineAccount(accountsQuery.data ?? [], d.ledgerId, d.subLedgerId);
      if (!acc) {
        fail(d.ledgerId ? 'That ledger is a group — pick one of its sub-ledgers for this line.' : 'Pick a ledger account for this line.');
        return;
      }
      if (!d.unitId) {
        fail('Pick a unit for the expense line.');
        return;
      }
      line = { ...d, kind: 'Expense', accountId: acc.accountId, accountName: acc.accountName };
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
      lines: [...s.lines, { ...line, key: `add-${Date.now()}-${Math.random().toString(36).slice(2, 7)}` }],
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
    mutationFn: async ({ post, paidAmt }: { post: boolean; paidAmt: number }) => {
      if (!supplierId) throw new Error('Select a party (supplier).');
      if (lines.length === 0) throw new Error('Add at least one line item.'); // Each expense line carries its own ledger, so guard every line here rather
      // than once for the whole bill.
      const badLine = lines.find((l) => l.kind === 'Expense' && !l.accountId);
      if (badLine) throw new Error(`Pick a ledger account for "${lineDisplayName(badLine)}" before saving.`);
      const refTrim = refNo.trim();
      if (!refTrim) throw new Error('Reference No. is required.');
      let current = await createInvoice({
        supplierId,
        supplierReferenceNo: refTrim,
        invoiceDate: adIso,
        invoiceDateBs: isoToBsStr(adIso),
        paymentTerms: null,
        narration: narration.trim() || null,
        billType,
        mode: invMode,
        discountType: billDiscType,
        discountValue: Number(billDiscValue) || 0, // The ledger now lives on each expense line, so the header pair is only
        // a convenience default; leaving it null keeps one source of truth.
        ledgerAccountId: null,
        subLedgerId: null,
      });
      for (const l of lines) {
        current = await addInvoiceLine(current.id, {
          productId: l.kind === 'Expense' ? null : l.productId,
          unitId: l.unitId,
          quantity: Number(l.qty) || 0,
          rate: Number(l.rate) || 0,
          discountPercent: 0,
          vatPercent: isPan ? 0 : Number(l.vat) || 0,
          accountId: l.kind === 'Expense' ? l.accountId || null : null,
          description: l.kind === 'Expense' ? l.description.trim() : null,
          discountType: l.discType,
          discountValue: Number(l.discValue) || 0,
        });
      }
      if (post) {
        current = await postInvoice(current.id);
        if (paidAmt > 0) {
          await recordPaid(current.id, paidAmt, { payMode, pdc: payPdc, bankAccountId: payBankAccountId, chequeBank, chequeNo, chequeDate });
          current = await getInvoice(current.id);
        }
        printPurchaseInvoice(current, { company: printCtx.company, config: printCtx.configFor('PurchaseInvoice') });
      }
      return current;
    },
    onSuccess: (posted) => {
      invalidateList();
      queryClient.invalidateQueries({ queryKey: ['purchase-next-number'] });
      resetLocked();
      succeed(
        posted.status === 'Posted' ? `Invoice ${posted.invoiceNumber} saved and posted — stock received.` : `Invoice ${posted.invoiceNumber} saved as a draft.`,
      );
    },
    onError: fail,
  });
  const saveEdits = useMutation({
    mutationFn: async () => {
      if (!selectedId) throw new Error('No invoice open.');
      if (!edit.supplierId) throw new Error('Select a party (supplier).');
      const badLine = edit.lines.find((l) => l.kind === 'Expense' && !l.accountId);
      if (badLine) throw new Error(`Pick a ledger account for "${lineDisplayName(badLine)}" before saving.`);
      const editRefTrim = edit.refNo.trim();
      if (!editRefTrim) throw new Error('Reference No. is required.');
      await updateInvoiceHeader(selectedId, {
        supplierId: edit.supplierId,
        invoiceDate: edit.adIso,
        invoiceDateBs: isoToBsStr(edit.adIso),
        supplierReferenceNo: editRefTrim,
        paymentTerms: null,
        narration: edit.narration.trim() || null,
        billType: edit.billType,
        mode: edit.mode,
        discountType: edit.billDiscType,
        discountValue: Number(edit.billDiscValue) || 0,
        ledgerAccountId: null,
        subLedgerId: null,
      });
      for (const lineId of edit.removedIds) await removeInvoiceLine(selectedId, lineId);
      for (const l of edit.lines) {
        if (l.id) {
          await updateInvoiceLine(selectedId, l.id, {
            unitId: l.unitId,
            quantity: Number(l.qty) || 0,
            rate: Number(l.rate) || 0,
            discountPercent: 0,
            vatPercent: isEditPan ? 0 : Number(l.vat) || 0, // Re-point an expense line only when its ledger actually changed, so
            // the backend leaves untouched lines alone.
            accountId: l.kind === 'Expense' ? l.accountId || null : null,
            description: l.kind === 'Expense' ? l.description.trim() : null,
            discountType: l.discType,
            discountValue: Number(l.discValue) || 0,
          });
        } else if (l.kind === 'Expense' ? l.accountId : l.productId) {
          if (!l.unitId) throw new Error('Every added line needs an item and a unit.');
          await addInvoiceLine(selectedId, {
            productId: l.kind === 'Expense' ? null : l.productId,
            unitId: l.unitId,
            quantity: Number(l.qty) || 0,
            rate: Number(l.rate) || 0,
            discountPercent: 0,
            vatPercent: isEditPan ? 0 : Number(l.vat) || 0,
            accountId: l.kind === 'Expense' ? l.accountId || null : null,
            description: l.kind === 'Expense' ? l.description.trim() : null,
            discountType: l.discType,
            discountValue: Number(l.discValue) || 0,
          });
        }
      }
      await postInvoice(selectedId);
      const paidAmt = edit.payMode === 'Credit' ? 0 : Number(edit.paid) || 0;
      if (paidAmt > 0)
        await recordPaid(selectedId, paidAmt, { payMode: edit.payMode, pdc: edit.pdc, bankAccountId: edit.bankAccountId, chequeBank: edit.chequeBank, chequeNo: edit.chequeNo, chequeDate: edit.chequeDate });
      const updated = await getInvoice(selectedId);
      printPurchaseInvoice(updated, { company: printCtx.company, config: printCtx.configFor('PurchaseInvoice') });
      return updated;
    },
    onSuccess: (updated) => {
      invalidateList();
      setMode('list');
      succeed(`Invoice ${updated.invoiceNumber} saved and posted — stock received.`);
    },
    onError: fail,
  });
  function composePayment(src: { payMode: string; pdc: boolean; bankAccountId: string; chequeBank: string; chequeNo: string; chequeDate: string }) {
    const mode = effectivePaymentMode(src.payMode, src.pdc);
    if (mode === 'Cheque' || mode === 'Pdc') {
      if (!src.chequeBank.trim() || !src.chequeNo.trim() || !src.chequeDate) throw new Error('Complete bank name, cheque number and cheque date.');
      return { paymentMode: mode, chequeBankName: src.chequeBank.trim(), chequeNumber: src.chequeNo.trim(), chequeDate: src.chequeDate };
    }
    if (mode === 'BankTransfer') {
      if (!src.bankAccountId) throw new Error('Select the bank account this payment came from.');
      return { paymentMode: mode, bankAccountId: src.bankAccountId };
    }
    return { paymentMode: mode };
  }
  async function recordPaid(invoiceId: string, amount: number, src: { payMode: string; pdc: boolean; bankAccountId: string; chequeBank: string; chequeNo: string; chequeDate: string }) {
    await recordInvoicePayment(invoiceId, { amount, ...composePayment(src) });
  }
  const paymentMutation = useMutation({
    mutationFn: () => {
      const amount = Number(payAmount);
      if (!amount || amount <= 0) throw new Error('Enter a payment amount.');
      return recordInvoicePayment(selectedId!, {
        amount,
        ...composePayment({ payMode: payMode2, pdc: payPdc2, bankAccountId: payBankAccountId2, chequeBank: pvChequeBank, chequeNo: pvChequeNo, chequeDate: pvChequeDate }),
      });
    },
    onSuccess: () => {
      refreshDetail(selectedId!);
      succeed('Payment recorded.');
      setPayAmount('');
      setPayMode2('Cash');
      setPvChequeBank('');
      setPvChequeNo('');
      setPvChequeDate('');
      setPayPdc2(false);
      setPayBankAccountId2('');
    },
    onError: fail,
  });
  const postMutation = useMutation({
    mutationFn: () => postInvoice(selectedId!),
    onSuccess: () => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed('Invoice posted — stock received.');
    },
    onError: fail,
  });
  const cancelMutation = useMutation({
    mutationFn: () => cancelInvoice(selectedId!),
    onSuccess: () => {
      refreshDetail(selectedId!);
      setMode('view');
      succeed('Draft invoice cancelled.');
    },
    onError: fail,
  });
  const products = productsQuery.data ?? [];
  const storedBs = (inv: PurchaseInvoiceDto) => inv.invoiceDateBs || isoToBsStr(inv.invoiceDate);
  const isPan = billType === 'Pan';
  const isEditPan = edit.billType === 'Pan';
  const newTotals = calcTotals(isPan ? lines.map(withoutVat) : lines, billDiscType, Number(billDiscValue) || 0);
  const editTotals = calcTotals(isEditPan ? edit.lines.map(withoutVat) : edit.lines, edit.billDiscType, Number(edit.billDiscValue) || 0);
  const filtered = (invoicesQuery.data ?? []).filter((inv) => {
    const q = listSearch.trim().toLowerCase();
    if (!q) return true;
    return (
      inv.invoiceNumber.toLowerCase().includes(q) ||
      inv.supplierName.toLowerCase().includes(q) ||
      inv.invoiceDate.includes(q) ||
      (inv.invoiceDateBs ?? '').toLowerCase().includes(q) ||
      String(inv.grandTotalAmount).includes(q) ||
      inv.status.toLowerCase().includes(q)
    );
  });
  const showChequeInputsNew = payMode === 'Cheque';
  const showChequeInputsEdit = edit.payMode === 'Cheque';
  const showBankInputsNew = payMode === 'BankTransfer';
  const showBankInputsEdit = edit.payMode === 'BankTransfer';
  const showChequeInputsPv = payMode2 === 'Cheque';
  const showBankInputsPv = payMode2 === 'BankTransfer'; // Every row in a lines list shares ONE grid template and ONE set of ledger
  // columns, decided by whether ANY line in that list is an expense, whether
  // any of them offers sub-ledgers, and whether any is a product (which owns
  // the leading Item column). A per-row decision would give rows different
  // track counts and skew the columns apart. The DRAFT row counts too: it
  // renders its pickers as soon as it is an expense line, so a form with an
  // empty list still has to head and track those columns or the draft would sit
  // one cell wide of its own heading.
  const accounts = accountsQuery.data ?? [];
  const draftIsExpense = effectiveKind(invMode, draft.kind) === 'Expense';
  const editDraftIsExpense = effectiveKind(edit.mode, edit.draft.kind) === 'Expense';
  // Mixed keeps BOTH ends of the row reserved even when they are not in use
  // yet: toggling the draft between Item and Expense must only fill or blank
  // cells, never re-head the row (it used to jump from 8 tracks to 9 on every
  // toggle, so the whole row visibly rearranged). Non-trading still opens
  // straight at Ledger and Trading straight at Item - those stay content-driven.
  const mixedNew = invMode === 'Mixed';
  const mixedEdit = edit.mode === 'Mixed';
  const newLineColumns: LineColumns = {
    expense: mixedNew || draftIsExpense || lines.some((l) => effectiveKind(invMode, l.kind) === 'Expense'),
    sub: (draftIsExpense && showsSubLedger(accounts, draft.ledgerId)) || lines.some((l) => showsSubLedger(accounts, l.ledgerId)),
    // An Item cell is only reserved when a product row actually needs one (or
    // the mode is Mixed), so a non-trading form starts straight at Ledger
    // instead of opening with a blank column. It is separate from `expense`
    // because Description sits LAST: Item-first and Description-last have to
    // coexist in a Mixed list.
    product: mixedNew || !draftIsExpense || lines.some((l) => effectiveKind(invMode, l.kind) === 'Product'),
  };
  const editLineColumns: LineColumns = {
    expense: mixedEdit || editDraftIsExpense || edit.lines.some((l) => effectiveKind(edit.mode, l.kind) === 'Expense'),
    sub: (editDraftIsExpense && showsSubLedger(accounts, edit.draft.ledgerId)) || edit.lines.some((l) => showsSubLedger(accounts, l.ledgerId)),
    product: mixedEdit || !editDraftIsExpense || edit.lines.some((l) => effectiveKind(edit.mode, l.kind) === 'Product'),
  };
  const newLineGrid = lineGridStyle(newLineColumns);
  const editLineGrid = lineGridStyle(editLineColumns);
  return (
    <div className="txn-page">
      <Banner banner={banner} onClear={clear} />
      {partyAddFor && (
        <div className="modal-backdrop" onClick={() => setPartyAddFor(null)}>
          <div className="card modal-card" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <b>Add Party (Supplier)</b>
              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setPartyAddFor(null)}>
                x
              </button>
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', margin: '2px 0 10px' }}>Saved to Parties as a Supplier and selected on this invoice.</div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: 14 }}>
              <input
                className="input"
                placeholder="Party / company name *"
                value={newParty.name}
                onChange={(e) => setNewParty((p) => ({ ...p, name: e.target.value }))}
              />
              <div className="field-row">
                <input className="input" placeholder="Phone" value={newParty.phone} onChange={(e) => setNewParty((p) => ({ ...p, phone: e.target.value }))} />
                <input
                  className="input"
                  placeholder="PAN / VAT No."
                  value={newParty.pan}
                  onChange={(e) => setNewParty((p) => ({ ...p, pan: e.target.value }))}
                />
              </div>
              <input
                className="input"
                placeholder="Address"
                value={newParty.address}
                onChange={(e) => setNewParty((p) => ({ ...p, address: e.target.value }))}
              />
            </div>
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
              <button className="btn btn-ghost" onClick={() => setPartyAddFor(null)}>
                Cancel
              </button>
              <button className="btn btn-primary" disabled={addPartyMutation.isPending || !newParty.name.trim()} onClick={() => addPartyMutation.mutate()}>
                {addPartyMutation.isPending ? 'Saving.' : 'Add party'}
              </button>
            </div>
          </div>
        </div>
      )}
      {productAddFor && (
        <div className="modal-backdrop" onClick={() => setProductAddFor(null)}>
          <div className="card modal-card" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <b>Add Item (Product)</b>
              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setProductAddFor(null)}>
                x
              </button>
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', margin: '2px 0 10px' }}>Saved to Products and selected on this line.</div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: 14 }}>
              <input
                className="input"
                placeholder="Item name *"
                value={newProduct.name}
                onChange={(e) => setNewProduct((p) => ({ ...p, name: e.target.value }))}
              />
              <div className="field-row">
                <select
                  className="input"
                  value={newProduct.productType}
                  onChange={(e) => setNewProduct((p) => ({ ...p, productType: e.target.value as any }))}
                >
                  <option value="Inventory">Inventory</option>
                  <option value="Consumable">Consumable</option>
                  <option value="Raw">Raw Material</option>
                </select>
                <select
                  className="input"
                  value={newProduct.unitId}
                  onChange={(e) => setNewProduct((p) => ({ ...p, unitId: e.target.value }))}
                >
                  <option value="">Select unit *</option>
                  {allUnits.map((u) => (
                    <option key={u.unitId} value={u.unitId}>
                      {u.unitName}
                    </option>
                  ))}
                </select>
              </div>
              <div className="field-row">
                <input
                  className="input"
                  type="number"
                  step="0.01"
                  placeholder="Purchase price"
                  value={newProduct.purchasePrice}
                  onChange={(e) => setNewProduct((p) => ({ ...p, purchasePrice: e.target.value }))}
                />
                <input
                  className="input"
                  type="number"
                  step="0.01"
                  placeholder="Sale price"
                  value={newProduct.salePrice}
                  onChange={(e) => setNewProduct((p) => ({ ...p, salePrice: e.target.value }))}
                />
              </div>
              <div className="field-row">
                <input
                  className="input"
                  type="number"
                  step="0.001"
                  placeholder="Reorder level"
                  value={newProduct.reorderLevel}
                  onChange={(e) => setNewProduct((p) => ({ ...p, reorderLevel: e.target.value }))}
                />
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12 }}>
                  <input
                    type="checkbox"
                    checked={newProduct.isVatApplicable}
                    onChange={(e) => setNewProduct((p) => ({ ...p, isVatApplicable: e.target.checked }))}
                  />
                  VAT applicable
                </label>
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12 }}>
                  <input
                    type="checkbox"
                    checked={newProduct.trackInPos}
                    onChange={(e) => setNewProduct((p) => ({ ...p, trackInPos: e.target.checked }))}
                  />
                  Track in POS
                </label>
              </div>
            </div>
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
              <button className="btn btn-ghost" onClick={() => setProductAddFor(null)}>
                Cancel
              </button>
              <button className="btn btn-primary" disabled={addProductMutation.isPending || !newProduct.name.trim() || !newProduct.unitId} onClick={() => addProductMutation.mutate()}>
                {addProductMutation.isPending ? 'Saving.' : 'Add item'}
              </button>
            </div>
          </div>
        </div>
      )}
      <PageActionBar title="Purchase Invoice">
        {selectedId && invoice && (mode === 'view' || mode === 'edit') && (
          <button
            className="btn btn-ghost"
            onClick={() => printPurchaseInvoice(invoice, { company: printCtx.company, config: printCtx.configFor('PurchaseInvoice') })}
          >
            Print
          </button>
        )}
        <button
          className={mode === 'new' ? 'btn btn-primary' : 'btn btn-ghost'}
          title={mode === 'new' && formLocked ? 'Click to enable data entry' : 'Start a new Purchase Invoice'}
          onClick={startNew}
        >
          New Purchase
        </button>
        <button className={`btn ${mode === 'list' ? 'btn-primary' : 'btn-ghost'}`} onClick={openList}>
          View
        </button>
      </PageActionBar>
      {mode === 'new' && (
        <>
          {formLocked && (
            <div className="page-sub" style={{ marginBottom: 2 }}>
              Data entry is locked — click <b>New Purchase</b> (top right) to start.
            </div>
          )}
          <div className="pur-form">
          <fieldset disabled={formLocked} style={{ display: 'contents', border: 0, padding: 0, margin: 0, minWidth: 0 }}>
            <div className="pur-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                  Invoice No.
                </span>
                <span className="page-invoice-no">{nextNumberQuery.data?.invoiceNumber ?? '…'}</span>
              </div>
              <div className="type-seg" style={{ width: 170 }}>
                <button className={`type-seg-btn${billType === 'Vat' ? ' on' : ''}`} onClick={() => setBillType('Vat')}>
                  VAT
                </button>
                <button className={`type-seg-btn${billType === 'Pan' ? ' on' : ''}`} onClick={() => setBillType('Pan')}>
                  PAN
                </button>
              </div>
              <div className="type-seg" style={{ width: 280 }}>
                <button className={`type-seg-btn${invMode === 'Trading' ? ' on' : ''}`} onClick={() => setInvMode('Trading')}>
                  Trading
                </button>
                <button className={`type-seg-btn${invMode === 'NonTrading' ? ' on' : ''}`} onClick={() => setInvMode('NonTrading')}>
                  Non-trading
                </button>
                <button className={`type-seg-btn${invMode === 'Mixed' ? ' on' : ''}`} onClick={() => setInvMode('Mixed')}>
                  Mixed
                </button>
              </div>
            </div>
            <div className="pur-kv">
              <div className="field">
                <label>Invoice Date (A.D.)</label> <input className="input" type="date" value={adIso} onChange={(e) => onAdChange(e.target.value)} />
              </div>
              <div className="field">
                <label>Invoice Date (B.S.)</label> <BsDateField parts={bs} onPatch={onBsPatch} />
              </div>
              <div className="field">
                <label>Party Name</label>
                <div className="field-row">
                  <select className="input" value={supplierId} onChange={(e) => setSupplierId(e.target.value)}>
                    <option value="">Select supplier…</option>
                    {suppliers.map((s) => (
                      <option key={s.id} value={s.id}>
                        {s.name}
                      </option>
                    ))}
                  </select>
                  <button type="button" className="line-btn add" title="Add a new party" style={{ alignSelf: 'center' }} onClick={() => setPartyAddFor('new')}>
                    +
                  </button>
                </div>
                {suppliers.length === 0 && (
                  <div className="page-sub" style={{ marginTop: 4, fontSize: 12 }}>
                    No suppliers yet — press <b>+</b> to create the first one (it saves as a Supplier automatically).
                  </div>
                )}
              </div>
            </div>
            <div className="pur-kv2">
              <div className="field">
                <label>Reference No. *</label>
                <input className="input" value={refNo} maxLength={20} onChange={(e) => setRefNo(e.target.value)} required />
              </div>
              <div className="field">
                <label>Payment Mode</label>
                <select className="input" value={payMode} onChange={(e) => onPayModeChange(e.target.value)}>
                  {entryPaymentModes.map((m) => (
                    <option key={m.value} value={m.value}>
                      {m.label}
                    </option>
                  ))}
                </select>
              </div>
              <div className="field">
                <label>Remarks</label>
                <input className="input" value={narration} onChange={(e) => setNarration(e.target.value)} placeholder="Optional note about this purchase" />
              </div>
            </div>
            {showChequeInputsNew && (
              <div className="pur-cheque">
                <input className="input" placeholder="Cheque bank name" value={chequeBank} onChange={(e) => setChequeBank(e.target.value)} />
                <input className="input" placeholder="Cheque no." value={chequeNo} onChange={(e) => setChequeNo(e.target.value)} />
                <input className="input" type="date" value={chequeDate} onChange={(e) => setChequeDate(e.target.value)} />
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 13, alignSelf: 'center' }}>
                  <input type="checkbox" checked={payPdc} onChange={(e) => setPayPdc(e.target.checked)} /> Post-dated (PDC)
                </label>
              </div>
            )}
            {showBankInputsNew && (
              <div className="field" style={{ marginTop: 8 }}>
                <label>Bank Account</label>
                <select className="input" value={payBankAccountId} onChange={(e) => setPayBankAccountId(e.target.value)}>
                  <option value="">Select bank…</option>
                  {bankAccounts.map((b) => (
                    <option key={b.value} value={b.value}>
                      {b.label}
                    </option>
                  ))}
                </select>
              </div>
            )}
            <div className="pur-body">
              <div className="pur-left">
                <AddRow
                  d={isPan ? withoutVat(draft) : draft}
                  onPatch={patchDraft}
                  onProduct={patchDraftProduct}
                  onAdd={pushNewLine}
                  onRequestProductAdd={() => setProductAddFor('newDraft')}
                  mode={invMode}
                  purchasable={purchasable}
                  accounts={accountsQuery.data ?? []}
                  getUnits={(pid) => allowedUnitsFor(products, pid)}
                  allUnits={allUnits}
                  columns={newLineColumns}
                  vatLocked={isPan}
                />
                <div className="pur-items">
                  <div className="pur-items-head">
                    <span>Items ({lines.length})</span>
                    {draftReady(draft, invMode, accountsQuery.data ?? []) && (
                      <span style={{ fontSize: 11.5, fontWeight: 600, color: 'var(--gold-text)' }}>
                        Line staged — press + Add
                      </span>
                    )}
                  </div>
                  <div className="pur-list-wrap">
                    {lines.length === 0 && (
                      <div className="empty-state" style={{ padding: '40px 20px' }}>
                        <span className="muted">No items added yet.</span>
                      </div>
                    )}
                    {lines.map((l, i) => {
                      const shown = isPan ? withoutVat(l) : l;
                      return (
                        <LineRow
                          key={l.key}
                          l={shown}
                          onPatch={(p) => changeLine(i, p)}
                          onRemove={() => removeNewLine(i)}
                          getUnits={(pid) => allowedUnitsFor(products, pid)}
                          allUnits={allUnits}
                          accounts={accountsQuery.data ?? []}
                          grid={newLineGrid}
                          columns={newLineColumns}
                          vatLocked={isPan}
                        />
                      );
                    })}
                  </div>
                </div>
              </div>
              <div className="pur-side">
                <div className="field" style={{ flex: 'none' }}>
                  <label>Bill Discount</label>
                  <div className="bill-disc-input">
                    <div className="pur-disc-seg">
                      <button className={billDiscType === 'Amount' ? 'on' : ''} title="Flat amount" onClick={() => setBillDiscType('Amount')}>
                        ₹
                      </button>
                      <button className={billDiscType === 'Rate' ? 'on' : ''} title="Percent" onClick={() => setBillDiscType('Rate')}>
                        %
                      </button>
                    </div>
                    <input
                      className="input"
                      type="number"
                      step="0.01"
                      placeholder="0 = none"
                      value={billDiscValue}
                      onChange={(e) => setBillDiscValue(e.target.value)}
                    />
                  </div>
                </div>
                <SummaryCard totals={newTotals} vatVisible={billType === 'Vat'} />
                {payMode !== 'Credit' && (
                  <div className="field" style={{ flex: 'none' }}>
                    <label>Paid Now (Rs.)</label>
                    <input className="input" type="number" step="0.01" value={paid} placeholder="0 = no payment" onChange={(e) => setPaid(e.target.value)} />
                  </div>
                )}
                <div className="form-foot" style={{ gap: 10, flex: 'none' }}>
                  <button
                    className="btn btn-ghost"
                    style={{ flex: 1, justifyContent: 'center', padding: '12px' }}
                    disabled={saveNew.isPending || !supplierId || lines.length === 0}
                    title={formLocked ? 'Click New Purchase (top right) to enable data entry' : !supplierId ? 'Select a supplier first' : lines.length === 0 ? 'Add at least one item line with the + button' : undefined}
                    onClick={() => saveNew.mutate({ post: false, paidAmt: 0 })}
                  >
                    {saveNew.isPending ? <span className="spinner" /> : 'Save as Draft'}
                  </button>
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1.3, justifyContent: 'center', padding: '12px' }}
                    disabled={saveNew.isPending || !supplierId || lines.length === 0}
                    title={formLocked ? 'Click New Purchase (top right) to enable data entry' : !supplierId ? 'Select a supplier first' : lines.length === 0 ? 'Add at least one item line with the + button' : undefined}
                    onClick={() => saveNew.mutate({ post: true, paidAmt: payMode === 'Credit' ? 0 : Number(paid) || 0 })}
                  >
                    {saveNew.isPending ? <span className="spinner" /> : 'Save & Print'}
                  </button>
                </div>
              </div>
            </div>
          </fieldset>
          </div>
        </>
      )}
      {mode === 'list' && (
        <div className="doc-form">
          <div className="form-head">
            <div className="form-card-title">Purchase Invoices</div>
            <button className="close-x" title="Close" onClick={resetLocked}>
              ✕
            </button>
          </div>
          <div className="search-pill" style={{ width: '100%', borderRadius: 12 }}>
            <input placeholder="Search by invoice no., party, date or amount…" value={listSearch} onChange={(e) => setListSearch(e.target.value)} />
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table">
              <thead>
                <tr>
                  <th>Invoice #</th> <th>Party</th> <th>Date (A.D.)</th> <th>Date (B.S.)</th> <th>Bill</th> <th style={{ textAlign: 'right' }}>Net Amount</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((inv) => (
                  <tr key={inv.id} className="row-clickable" onClick={() => openInvoice(inv.id)} title="Open in view">
                    <td style={{ color: 'var(--text)' }}>{inv.invoiceNumber}</td> <td>{inv.supplierName}</td> <td>{formatDate(inv.invoiceDate)}</td>
                    <td>{storedBs(inv)}</td>
                    <td>
                      <span className="chip" style={{ padding: '2px 8px', fontSize: 10 }}>
                        {inv.billType === 'Pan' ? 'PAN' : 'VAT'}
                      </span>
                      <span className="chip" style={{ padding: '2px 8px', fontSize: 10 }}>
                        {MODE_LABEL[inv.mode as InvMode] ?? inv.mode}
                      </span>
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {formatRs(inv.grandTotalAmount)}
                    </td>
                    <td>
                      <span className={`badge ${STATUS_BADGE[inv.status]}`}>{inv.status}</span>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {listSearch ? 'No invoices match your search.' : 'No purchase invoices yet.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      )}
      {mode === 'view' && invoice && (
        <div className="doc-form" style={{ gap: 20 }}>
          <div className="form-head">
            <div className="form-card-title">
              <span style={{ fontWeight: 800 }}>{invoice.invoiceNumber}</span>
              <span className={`badge ${STATUS_BADGE[invoice.status]}`} style={{ marginLeft: 8 }}>
                {invoice.status}
              </span>
              <span className="chip" style={{ marginLeft: 8, padding: '2px 8px', fontSize: 10 }}>
                {invoice.billType === 'Pan' ? 'PAN' : 'VAT'} / {MODE_LABEL[invoice.mode as InvMode] ?? invoice.mode}
              </span>
            </div>
            <button
              className="btn btn-ghost"
              style={{ padding: '8px 12px', fontSize: 12.5 }}
              onClick={enterEdit}
              title={invoice.status === 'Cancelled' ? 'Cancelled invoices cannot be edited' : 'Edit this invoice'}
            >
              Edit
            </button>
          </div>
          <div className="page-sub">
            {invoice.supplierName} · {formatDate(invoice.invoiceDate)} (A.D.) · {storedBs(invoice)} (B.S.)
            {invoice.supplierReferenceNo ? ` · Ref: ${invoice.supplierReferenceNo}` : ''}
            {invoice.ledgerAccountName ? ` · Ledger: ${invoice.ledgerAccountName}${invoice.subLedgerName ? ` / ${invoice.subLedgerName}` : ''}` : ''}
          </div>
          <div className="scroll-x">
            <table className="doc-lines-table view-lines">
              <thead>
                <tr>
                  <th>Item</th> <th>Unit</th> <th style={{ textAlign: 'right' }}>Qty</th> <th style={{ textAlign: 'right' }}>Rate</th>
                  <th style={{ textAlign: 'right' }}>Disc</th> <th style={{ textAlign: 'right' }}>VAT%</th> <th style={{ textAlign: 'right' }}>Amount</th>
                </tr>
              </thead>
              <tbody>
                {invoice.lines.map((l) => (
                  <tr key={l.id}>
                    <td style={{ color: 'var(--text)' }}>
                      {l.productName ?? l.description ?? l.accountName}
                      {l.accountName && (
                        <span className="muted" style={{ fontSize: 10.5, marginLeft: 6 }}>
                          (expense · {l.accountName})
                        </span>
                      )}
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
              <span>Gross Amount</span> <span className="tabular">{formatRs(invoice.subTotalAmount)}</span>
            </div>
            <div className="srow">
              <span>Discounts</span>
              <span className="tabular" style={{ color: 'var(--success)' }}>
                – {formatRs(invoice.discountAmount)}
              </span>
            </div>
            {invoice.billType !== 'Pan' && (
              <div className="srow">
                <span>VAT</span> <span className="tabular">{formatRs(invoice.vatAmount)}</span>
              </div>
            )}
            {invoice.roundOffAmount !== 0 && (
              <div className="srow">
                <span>Round Off</span> <span className="tabular">{formatRs(invoice.roundOffAmount)}</span>
              </div>
            )}
            <div className="srow total">
              <span>Net Amount</span> <span className="val tabular">{formatRs(invoice.grandTotalAmount)}</span>
            </div>
            <div className="srow">
              <span>Paid / Remaining</span>
              <span className="tabular">
                {formatRs(invoice.amountPaid)} / {formatRs(invoice.amountRemaining)}
              </span>
            </div>
          </div>
          {invoice.narration ? (
            <div className="doc-note">
              <b>Narration:</b> {invoice.narration}
            </div>
          ) : null}
          {invoice.status !== 'Cancelled' && invoice.amountRemaining > 0 && (
            <div className="paymt">
              <div className="paymt-head">
                <span className="paymt-title">Record Payment</span>
                <span className="paymt-note">
                  Paid {formatRs(invoice.amountPaid)} · Due {formatRs(invoice.amountRemaining)}
                </span>
              </div>
              <div className="paymt-row">
                <input
                  className="input"
                  type="number"
                  step="0.01"
                  placeholder={`Amount to pay (max ${formatRs(invoice.amountRemaining)})`}
                  value={payAmount}
                  onChange={(e) => setPayAmount(e.target.value)}
                />
                <select className="input" style={{ width: 118, flex: 'none' }} value={payMode2} onChange={(e) => setPayMode2(e.target.value)}>
                  {recordPaymentModes.map((m) => (
                    <option key={m.value} value={m.value}>
                      {m.label}
                    </option>
                  ))}
                </select>
                <button className="btn btn-primary" style={{ flex: 'none' }} disabled={paymentMutation.isPending} onClick={() => paymentMutation.mutate()}>
                  {paymentMutation.isPending ? <span className="spinner" /> : 'Record Payment'}
                </button>
              </div>
              {showChequeInputsPv && (
                <div className="paymt-cheque">
                  <input className="input" placeholder="Bank name" value={pvChequeBank} onChange={(e) => setPvChequeBank(e.target.value)} />
                  <input className="input" placeholder="Cheque no." value={pvChequeNo} onChange={(e) => setPvChequeNo(e.target.value)} />
                  <input className="input" type="date" value={pvChequeDate} onChange={(e) => setPvChequeDate(e.target.value)} />
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 13 }}>
                    <input type="checkbox" checked={payPdc2} onChange={(e) => setPayPdc2(e.target.checked)} /> Post-dated (PDC)
                  </label>
                </div>
              )}
              {showBankInputsPv && (
                <select className="input" style={{ marginTop: 8 }} value={payBankAccountId2} onChange={(e) => setPayBankAccountId2(e.target.value)}>
                  <option value="">Select bank account…</option>
                  {bankAccounts.map((b) => (
                    <option key={b.value} value={b.value}>
                      {b.label}
                    </option>
                  ))}
                </select>
              )}
              {invoice.chequeNumber && (
                <div className="paymt-cheque-note">
                  Cheque on record: {invoice.chequeBankName} · #{invoice.chequeNumber} · {invoice.chequeDate ?? ''}
                </div>
              )}
            </div>
          )}
          {invoice.status === 'Draft' && (
            <div className="form-foot" style={{ gap: 10 }}>
              <button
                className="btn btn-primary"
                style={{ flex: 1, justifyContent: 'center' }}
                disabled={postMutation.isPending || invoice.lines.length === 0}
                onClick={() => postMutation.mutate()}
              >
                {postMutation.isPending ? <span className="spinner" /> : 'Post Now — stock received'}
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
      {mode === 'edit' && invoice && (
        <div className="pur-form" style={{ gap: 10 }}>
          <div className="pur-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
              <span className="muted" style={{ fontSize: 11, textTransform: 'uppercase', letterSpacing: '.4px' }}>
                Invoice No.
              </span>
              <span className="page-invoice-no">{invoice.invoiceNumber}</span>
              <span className={`badge ${STATUS_BADGE[invoice.status]}`}>{invoice.status}</span>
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
          {/* NB: no invoice-level ledger picker — each expense line picks its own              ledger + optional sub-ledger in the line grid below. */}
          <div className="pur-kv">
            <div className="field">
              <label>Invoice Date (A.D.)</label>
              <input className="input" type="date" value={edit.adIso} onChange={(e) => onEditAdChange(e.target.value)} />
            </div>
            <div className="field">
              <label>Invoice Date (B.S.)</label> <BsDateField parts={edit.bs} onPatch={onEditBsPatch} />
            </div>
            <div className="field">
              <label>Party Name</label>
              <div className="field-row">
                <select className="input" value={edit.supplierId} onChange={(e) => setEdit((s) => ({ ...s, supplierId: e.target.value }))}>
                  <option value="">Select supplier…</option>
                  {suppliers.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </select>
                <button type="button" className="line-btn add" title="Add a new party" style={{ alignSelf: 'center' }} onClick={() => setPartyAddFor('edit')}>
                  +
                </button>
              </div>
            </div>
          </div>
          <div className="pur-kv2">
            <div className="field">
              <label>Reference No. *</label>
              <input className="input" value={edit.refNo} maxLength={20} onChange={(e) => setEdit((s) => ({ ...s, refNo: e.target.value }))} required />
            </div>
            <div className="field">
              <label>Payment Mode</label>
              <select className="input" value={edit.payMode} onChange={(e) => onEditPayModeChange(e.target.value)}>
                {entryPaymentModes.map((m) => (
                  <option key={m.value} value={m.value}>
                    {m.label}
                  </option>
                ))}
              </select>
            </div>
            <div className="field">
              <label>Remarks</label>
              <input
                className="input"
                value={edit.narration}
                onChange={(e) => setEdit((s) => ({ ...s, narration: e.target.value }))}
                placeholder="Optional note about this purchase"
              />
            </div>
          </div>
          {showChequeInputsEdit && (
            <div className="pur-cheque">
              <input
                className="input"
                placeholder="Cheque bank name"
                value={edit.chequeBank}
                onChange={(e) => setEdit((s) => ({ ...s, chequeBank: e.target.value }))}
              />
              <input className="input" placeholder="Cheque no." value={edit.chequeNo} onChange={(e) => setEdit((s) => ({ ...s, chequeNo: e.target.value }))} />
              <input className="input" type="date" value={edit.chequeDate} onChange={(e) => setEdit((s) => ({ ...s, chequeDate: e.target.value }))} />
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 13, alignSelf: 'center' }}>
                <input type="checkbox" checked={edit.pdc} onChange={(e) => setEdit((s) => ({ ...s, pdc: e.target.checked }))} /> Post-dated (PDC)
              </label>
            </div>
          )}
          {showBankInputsEdit && (
            <div className="field" style={{ marginTop: 8 }}>
              <label>Bank Account</label>
              <select className="input" value={edit.bankAccountId} onChange={(e) => setEdit((s) => ({ ...s, bankAccountId: e.target.value }))}>
                <option value="">Select bank…</option>
                {bankAccounts.map((b) => (
                  <option key={b.value} value={b.value}>
                    {b.label}
                  </option>
                ))}
              </select>
            </div>
          )}
          <div className="pur-body">
            <div className="pur-left">
              <AddRow
                d={isEditPan ? withoutVat(edit.draft) : edit.draft}
                onPatch={setEditLineDraft}
                onProduct={setEditLineDraftProduct}
                onAdd={pushEditLine}
                onRequestProductAdd={() => setProductAddFor('editDraft')}
                mode={edit.mode}
                purchasable={purchasable}
                accounts={accountsQuery.data ?? []}
                getUnits={(pid) => allowedUnitsFor(products, pid)}
                allUnits={allUnits}
                columns={editLineColumns}
                vatLocked={isEditPan}
              />
              <div className="pur-items">
                <div className="pur-items-head">
                  <span>Items ({edit.lines.length})</span>
                  {draftReady(edit.draft, edit.mode, accountsQuery.data ?? []) && (
                    <span style={{ fontSize: 11.5, fontWeight: 600, color: 'var(--gold-text)' }}>
                      Line staged — press + Add
                    </span>
                  )}
                </div>
                <div className="pur-list-wrap">
                  {edit.lines.length === 0 && (
                    <div className="empty-state" style={{ padding: '40px 20px' }}>
                      <span className="muted">No items — add one above.</span>
                    </div>
                  )}
                  {edit.lines.map((l, i) => {
                    const shown = isEditPan ? withoutVat(l) : l;
                    return (
                      <LineRow
                        key={l.key}
                        l={shown}
                        onPatch={(p) => changeEditLine(i, p)}
                        onRemove={() => removeEditLine(i)}
                        unitEditable
                        getUnits={(pid) => allowedUnitsFor(products, pid)}
                        allUnits={allUnits}
                        accounts={accountsQuery.data ?? []}
                        grid={editLineGrid}
                        columns={editLineColumns}
                        vatLocked={isEditPan}
                      />
                    );
                  })}
                </div>
              </div>
            </div>
            <div className="pur-side">
              <div className="field" style={{ flex: 'none' }}>
                <label>Bill Discount</label>
                <div className="bill-disc-input">
                  <div className="pur-disc-seg">
                    <button
                      className={edit.billDiscType === 'Amount' ? 'on' : ''}
                      title="Flat amount"
                      onClick={() => setEdit((s) => ({ ...s, billDiscType: 'Amount' }))}
                    >
                      ₹
                    </button>
                    <button
                      className={edit.billDiscType === 'Rate' ? 'on' : ''}
                      title="Percent"
                      onClick={() => setEdit((s) => ({ ...s, billDiscType: 'Rate' }))}
                    >
                      %
                    </button>
                  </div>
                  <input
                    className="input"
                    type="number"
                    step="0.01"
                    value={edit.billDiscValue}
                    onChange={(e) => setEdit((s) => ({ ...s, billDiscValue: e.target.value }))}
                  />
                </div>
              </div>
              <SummaryCard totals={editTotals} vatVisible={edit.billType === 'Vat'} />
              {edit.payMode !== 'Credit' && (
                <div className="field" style={{ flex: 'none' }}>
                  <label>Paid Now (Rs.)</label>
                  <input
                    className="input"
                    type="number"
                    step="0.01"
                    placeholder="0 = no payment"
                    value={edit.paid}
                    onChange={(e) => setEdit((s) => ({ ...s, paid: e.target.value }))}
                  />
                </div>
              )}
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
      {selectedId && (mode === 'view' || mode === 'edit') && !invoice && (
        <div className="doc-form" style={{ alignItems: 'center', padding: 40 }}>
          <span className="spinner" />
        </div>
      )}
    </div>
  );
}
