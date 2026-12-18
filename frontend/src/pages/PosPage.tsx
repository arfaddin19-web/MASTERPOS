import { useEffect, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../components/AppShell';
import { SearchIcon } from '../components/icons';
import { ProductImage } from '../components/ProductImage';
import { BranchEmptyHint } from '../components/BranchEmptyHint';
import { useAuth } from '../auth/AuthContext';
import { createParty, getLoyaltySettings, listCategories, listParties, listProducts, listTables, setPartyMember, setProductOrder } from '../api/masters';
import { MEMBER_GRADES, pointsForAmount, schemeFromServer, type MemberGrade } from '../lib/loyalty';
import { listTerminals } from '../api/terminals';
import { deviceBindingKey, fetchDeviceBinding } from '../api/devices';
import {
  addLine,
  addPayment,
  applyDiscountOffer,
  applyManualDiscount,
  cancelOrder,
  clearDiscount,
  closeBill,
  createOrder,
  getBillSerialState,
  getOrder,
  getSalesReturn,
  holdOrder,
  listOpenOrders,
  listDiscountOffers,
  mergeOrder,
  printKot,
  removeLine,
  removePayment,
  reprintKot,
  registerCreditNotePrint,
  registerInvoicePrint,
  resumeOrder,
  splitOrder,
  transferOrder,
  updateLine,
  updateOrderNote,
} from '../api/sales';
import { apiErrorMessage } from '../api/client';
import { isKitchenReleased } from '../lib/kotLock';
import { listEmployees } from '../api/workforce';
import { checkFonepayQrStatus, generateFonepayQr, listPaymentModes, listPrinters } from '../api/utility';
import { getCompanyProfile, getPrintFormats } from '../api/settings';
import { printInvoice, printKotReceipts, printCancelledSlip, paymentSummary, type PrintCompanyInfo, type PrintReceiptConfig, type KotCancellation } from '../lib/printKot';
import { printFormatsByType, profileCompanyInfo, formatToConfig } from '../lib/printFormat';
import { printCreditNoteSlip } from '../lib/printCreditNote';
import { printTokenSlip } from '../lib/printToken';
import { IS_CANTEEN, IS_HOTEL } from '../lib/edition';
import { listStays } from '../api/hotel';
import { paymentModeLabel, paymentModeOptions } from '../lib/paymentModes';
import type { OrderDto, OrderType, PartyDto, ProductDto, CompanyProfileDto, PrintDocumentType, PrintFormatSettingDto } from '../api/types';
import QRCode from 'qrcode';
import { posAbandon } from '../lib/posAbandon';
import { Modal } from '../components/Shared';
  import { BillingActionsPanel } from '../components/BillingActionsPanel';
  import { ReturnBillPicker } from '../components/ReturnBillPicker';
  import { BillsPreviewModal } from '../components/BillsPreviewModal';
  import { PayoutEntryModal } from '../components/PayoutEntryModal';
  import { SessionEndModal } from '../components/SessionEndModal';
  import { OpenSessionModal } from '../components/OpenSessionModal';
  import { DayEndModal } from '../components/DayEndModal';  import { SessionGateCard, sessionGateState, useBillingSession } from '../components/SessionGate';
import { FloorGrid } from './floor/FloorGrid';
import { MobileOrderPanel } from './pos/MobileOrderPanel';
import { minsAgo, formatDate, todayIso } from '../lib/format';
import { formatBsDateShort } from '../lib/nepaliDate';

export function isChequeMode(mode: string) {
  return mode === 'Cheque' || mode === 'Pdc';
}

export function isStaffCreditMode(mode: string) {
  return mode === 'StaffCredit';
}

export function isCreditMode(mode: string) {
  return mode === 'Credit';
}

/** "Room" = charge the bill to an in-house guest's folio instead of taking
 *  money at the counter (room service / restaurant billed to the room). The
 *  hotel edition only — a POS/canteen install has no rooms to charge. */
export function isRoomChargeMode(mode: string) {
  return mode === 'RoomCharge';
}

function formatRs(n: number) {
  return `Rs. ${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

/** Money already collected on this bill by the WEBSITE's own payment flow —
 *  Fonepay/eSewa confirmed online before the order ever reached the counter.
 *  The ingest stamps PaidByLabel "Website - <provider>" and the counter never
 *  does, so that prefix is what separates an online payment from a till one:
 *  a till-side Fonepay QR uses the SAME PaymentMode, so matching on the mode
 *  alone would flag counter sales as online. Read-only — ListOpenAsync already
 *  ships Payments on every open order, so no backend change is involved. */
function websitePaid(o: OrderDto): number {
  return (o.payments ?? []).reduce(
    (sum, p) => (p.paidByLabel && p.paidByLabel.startsWith('Website') ? sum + p.amount : sum),
    0,
  );
}

/** The "Paid online" chip. Shown only when the website actually took money on
 *  this bill, and worded for the question a cashier is really asking: is there
 *  anything left to collect? Without it an online-paid bill reads exactly like
 *  one with nothing tendered — "Partial · Rs 0". */
function OnlinePaidBadge({ o, remaining }: { o: OrderDto; remaining?: number }) {
  const paid = websitePaid(o);
  if (paid <= 0) return null;
  const due = remaining ?? o.amountRemaining;
  return (
    <span
      className="badge badge-success"
      title="Collected on the website before this order reached the counter — nothing more is due for it"
    >
      {due <= 0 ? 'Paid online' : `Paid online · ${formatRs(paid)}`}
    </span>
  );
}

// A stable, deterministic "photo" so every product card/cart row gets a
// distinct-looking gradient without needing real product images yet.
function gradientFor(seed: string) {
  let hash = 0;
  for (let i = 0; i < seed.length; i++) hash = (hash * 31 + seed.charCodeAt(i)) >>> 0;
  const hue = hash % 360;
  return `linear-gradient(150deg, oklch(72% 0.11 ${hue}), oklch(46% 0.08 ${hue}))`;
}

// Nepal fiscal year runs Shrawan 1 (approx 16 July) to Ashad end. Label uses
// the B.S. two-digit year pair, e.g. FY 2083/2084 -> "83/84". The FY starting
// mid-July of AD year Y has B.S. start year Y+57; months Jul–Dec fall in that
// FY, Jan–Jun in the previous one. The exact serial allocation lives in the
// backend (per-company, per-FY counters); this is a display helper only.
function fiscalYearLabel(d: Date = new Date()): string {
  const year = d.getFullYear();
  const bsStart = (d.getMonth() >= 6 ? year : year - 1) + 57;
  return `${String(bsStart % 100).padStart(2, '0')}/${String((bsStart + 1) % 100).padStart(2, '0')}`;
}

// TI (VAT) and SI (PAN/small invoice) bills each carry their own IRD serial
// sequence, so the running counter is stored per bill type.
const BILL_SERIAL_KEYS: Record<'Pan' | 'Vat', string> = {
  Pan: 'masterpos.billSerial.si',
  Vat: 'masterpos.billSerial.ti',
};

function readBillSerial(type: 'Pan' | 'Vat'): number {
  // The LAST serial used. Nothing issued yet = 0, so the preview's +1
  // shows TI-1 for the first bill (QA 12/18: the old `: 1` default made
  // an empty counter preview TI-2 while the server issued TI-1).
  const raw = Number(localStorage.getItem(BILL_SERIAL_KEYS[type]));
  return Number.isFinite(raw) && raw > 0 ? raw : 0;
}

function modelBillNo(type: 'Pan' | 'Vat', serial: number): string {
  const prefix = type === 'Vat' ? 'TI' : 'SI';
  return `${prefix}-${serial}-${fiscalYearLabel()}`;
}

function billPrintOptions(
  profile: CompanyProfileDto | undefined,
  formatsByType: Record<PrintDocumentType, PrintFormatSettingDto>,
): { company: PrintCompanyInfo; receipt: PrintReceiptConfig } {
  return {
    company: profileCompanyInfo(profile),
    receipt: formatToConfig(formatsByType.Receipt),
  };
}

export function PosPage() {
  const queryClient = useQueryClient();
  const { session, billing, canView, can } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const deepLink = (location.state ?? {}) as { tableId?: string | null; orderId?: string | null; mode?: 'order' | 'billing'; orderType?: OrderType };
  // Billing mode (payment settlement) requires the separate Billing feature
  // — a waiter navigated here programmatically stays in order mode. The
  // takeaway/table clicks in PosEntryPages already carry the right mode
  // because the Billing tab itself is hidden from non-Billing roles.
  const canBill = canView('Billing');
  // Reordering the counter's cards writes product serials, so it needs the
  // same permission as editing a product — a role that can only sell never
  // sees the Reorder button.
  const canReorder = can('Product', 'canEdit');
  const mode = deepLink.mode === 'billing' && canBill ? 'billing' : 'order';

  // Billing controls come from the signed-in role's RoleBillingPolicy. A null
  // policy (legacy session / pre-policy data) is treated as unrestricted so an
  // existing login never silently loses register privileges.
  const modeAllowed = useMemo(
    () => (paymentValue: string) => {
      if (!billing) return true;
      if (paymentValue === 'Credit') return billing.allowCredit;
      if (paymentValue === 'StaffCredit') return billing.allowStaffCredit;
      return true;
    },
    [billing],
  );
  const paymentModesQuery = useQuery({ queryKey: ['payment-modes'], queryFn: listPaymentModes });
  // "Room" is offered only where rooms exist (the hotel edition) — a POS or
  // canteen install has nothing to charge, so the chip never appears there.
  const allowedModes = paymentModeOptions(paymentModesQuery.data)
    .filter((pm) => modeAllowed(pm.value))
    .filter((pm) => !isRoomChargeMode(pm.value) || IS_HOTEL);
  const canCancelBill = !billing || billing.allowCancelSale;

  // Phone/tablet detection — matches the global.css mobile breakpoint so the
  // order capture UI (and the table-first flow) always agrees with the CSS.
  // Landscape phone: the 760px width breakpoint can't see a rotated phone
  // (its width grows past the break), so also treat short wide touchscreen
  // viewports (phone-landscape) as mobile or the cramped desktop two-pane
  // layout renders instead.
  function isMobileViewport(): boolean {
    if (typeof window === 'undefined') return false;
    if (window.matchMedia('(max-width: 760px)').matches) return true;
    return window.matchMedia('(max-width: 1100px) and (max-height: 700px) and (orientation: landscape)').matches;
  }
  const [isMobile, setIsMobile] = useState(() => isMobileViewport());
  useEffect(() => {
    const mqs = [window.matchMedia('(max-width: 760px)'), window.matchMedia('(max-width: 1100px) and (max-height: 700px) and (orientation: landscape)')];
    const onChange = () => setIsMobile(isMobileViewport());
    mqs.forEach((mq) => mq.addEventListener('change', onChange));
    return () => mqs.forEach((mq) => mq.removeEventListener('change', onChange));
  }, []);

  // Table service (Dine-in, seating, KOT, split/move/merge) is a Cafe-only
  // capability — the same flag Company.BusinessType drives server-side.
  const isTableService = session?.businessType !== 'Trading';

  // Bill printing is a module toggle captured during Initial Setup
  // (Settings → Business Profile). Company contact + receipt layout feed the
  // printed bill.
  const canPrintBills = session?.billPrintingEnabled !== false;
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const formatsQuery = useQuery({ queryKey: ['print-formats'], queryFn: getPrintFormats });
  const formatsByType = printFormatsByType(formatsQuery.data);
  const printersQuery = useQuery({
    queryKey: ['printers', session?.defaultBranchId],
    queryFn: () => listPrinters(session?.defaultBranchId ?? undefined),
    enabled: !!session?.defaultBranchId,
  });

  const profile = profileQuery.data;
  const vatRate = profile?.vatRatePercent ?? 13;
  // Which bill types an operator may issue is decided by the tax registration:
  // PAN-registered businesses issue PAN bills only; VAT businesses issue VAT
  // bills plus PAN bills when the provider turned on "PAN bills also allowed".
  const allowedBillTypes: ('Pan' | 'Vat')[] = useMemo(() => {
    if (!profile) return ['Pan', 'Vat'];
    if (profile.taxRegistrationType === 'Pan') return ['Pan'];
    return profile.panBillEnabled ? ['Vat', 'Pan'] : ['Vat'];
  }, [profile]);

  const [orderType, setOrderType] = useState<OrderType>(() =>
    // The canteen counter opens on Takeaway — a fresh sale never starts by
    // picking a table, so the table picker must not sit at the top of POS.
    deepLink.orderType ?? (IS_CANTEEN || session?.businessType === 'Trading' ? 'Takeaway' : 'DineIn'));
  const [tableId, setTableId] = useState<string | null>(() => deepLink.tableId ?? null);
  const [guestCount, setGuestCount] = useState(2);
  const [currentOrderId, setCurrentOrderId] = useState<string | null>(() => deepLink.orderId ?? null);
  const [search, setSearch] = useState('');
  const [categoryId, setCategoryId] = useState<string | null>(null);
  const [paymentMode, setPaymentMode] = useState('Cash');
  const [payAmount, setPayAmount] = useState('');
  /** Mixed payment: take a part-payment first, then settle the rest. The
   *  canteen build hides the tender controls behind this switch (the original
   *  shipped them only while it was on); the POS edition always shows them. */
  const [mixedPayment, setMixedPayment] = useState(false);
  const [qrCode, setQrCode] = useState<{ prn: string; image: string; payload: string } | null>(null);
  const [qrError, setQrError] = useState<string | null>(null);
  const [qrPaid, setQrPaid] = useState(false);
  const [qrScanned, setQrScanned] = useState(false);
  const [qrBusy, setQrBusy] = useState(false);
  /** Auto-save runs exactly once per QR (guards double-adds from the manual flow). */
  const qrAutoSavedRef = useRef(false);
  const [qrAutoFailed, setQrAutoFailed] = useState(false);
  const [chequeBank, setChequeBank] = useState('');
  const [chequeNumber, setChequeNumber] = useState('');
  const [chequeDate, setChequeDate] = useState('');
  const [staffCreditEmployeeId, setStaffCreditEmployeeId] = useState('');
  /** The in-house stay a "Room" payment is charged to — only fetched while a
   *  room charge is actually being taken, so the counter never pays for a
   *  hotel query it isn't using (and a POS/canteen build never makes one). */
  const [roomStayId, setRoomStayId] = useState('');
  const inHouseStaysQuery = useQuery({
    queryKey: ['front-desk-stays', 'in-house'],
    queryFn: () => listStays(true),
    enabled: IS_HOTEL && paymentMode === 'RoomCharge',
  });
  const [showDisc, setShowDisc] = useState(false);
  const [pendingCancel, setPendingCancel] = useState<'order' | 'kot' | null>(null);
  // Item removals are DEFERRED: decrementing a line to zero flags it here
  // instead of deleting it straight away. The flags only become real when the
  // operator punches Print KOT — which forces a cancel reason first.
  const [pendingCancels, setPendingCancels] = useState<KotCancellation[]>([]);
  const [cancelReason, setCancelReason] = useState('');
  const reasonRef = useRef<HTMLTextAreaElement>(null);
  const [showOpenOrders, setShowOpenOrders] = useState(false);
  const [billType, setBillType] = useState<'Pan' | 'Vat'>('Pan');
  const [cust, setCust] = useState<{ id: string; name: string; address: string; phone: string; pan: string; isMember: boolean; grade: MemberGrade | null; loyaltyPoints: number }>({ id: '', name: '', address: '', phone: '', pan: '', isMember: false, grade: null, loyaltyPoints: 0 });
  const [terminalName, setTerminalName] = useState(() => {
    try { return localStorage.getItem('pos.terminalName')?.trim() ?? ''; } catch { return ''; }
  });
  function saveTerminalName(v: string) {
    setTerminalName(v);
    try { localStorage.setItem('pos.terminalName', v); } catch { /* ignore */ }
  }
  const [showCust, setShowCust] = useState(false);
  const [showSalesReturn, setShowSalesReturn] = useState(false);
  const [showBills, setShowBills] = useState(false);
  const [showPayout, setShowPayout] = useState(false);
  const [showSessionEnd, setShowSessionEnd] = useState(false);
  const [showOpenSession, setShowOpenSession] = useState(false);
  const [showDayEnd, setShowDayEnd] = useState(false);
  const [banner, setBanner] = useState<{ kind: 'error' | 'success'; text: string } | null>(null);
  // Canteen toasts clear themselves: a save confirmation should flash for two
  // seconds and vanish, not sit until the operator finds the ✕. POS edition is
  // untouched — it keeps dismissing manually. ERRORS never auto-dismiss
  // (QA 12/18: a stock-out failure vanished before it could be read).
  useEffect(() => {
    if (!IS_CANTEEN || !banner || banner.kind === 'error') return;
    const timer = setTimeout(() => setBanner(null), 2000);
    return () => clearTimeout(timer);
  }, [banner]);
  const [lastChange, setLastChange] = useState<number | null>(null);
  const [panel, setPanel] = useState<'split' | 'transfer' | 'merge' | null>(null);
  // lineId → quantity to move into the new order. A line with no entry is
  // not part of the split. For whole-line moves the quantity is the line's
  // full amount; Pending (never-printed) lines can carry less.
  const [splitQtyByLineId, setSplitQtyByLineId] = useState<Record<string, number>>({});
  const [splitToTableId, setSplitToTableId] = useState<string>('');
  const [transferToTableId, setTransferToTableId] = useState<string>('');
  const [mergeSourceOrderId, setMergeSourceOrderId] = useState<string>('');
  const [orderNoteDraft, setOrderNoteDraft] = useState('');
  const [lineNoteDrafts, setLineNoteDrafts] = useState<Record<string, string>>({});
  const [openNoteLineId, setOpenNoteLineId] = useState<string | null>(null);
  // When the cashier taps a product on a vacant table, addLineMutation auto-creates a
  // brand-new order (createOrder) and adds the first line in one go. If they then
  // walk away — press "Back to tables" on mobile or switch tables on desktop —
  // without ever punching a KOT, that shell order is abandoned state that just
  // clutters the floor. Track the id so the leave-table handler can silently
  // discard it. null when the active order pre-existed this session (resumed
  // table / open order) and must never be thrown away.
  const sessionCreatedOrderIdRef = useRef<string | null>(null);
  // Snapshot of the active order's lines captured the moment it loads. Used to
  // revert un-punched session changes (additions / qty tweaks) when the cashier
  // leaves without saving — see revertSessionChangesMutation / leaveTableWithoutSaving.
  const baselineLinesRef = useRef<Record<string, { productId: string; quantity: number; kotStatus: string }>>({});
  // True once this session has punched a KOT, taken payment, or closed the
  // bill — a real save that must not be reverted on leave.
  const savedThisSessionRef = useRef(false);

  // Keep the selected bill type valid whenever the tax-registration profile
  // (re)loads — e.g. after switching the company to PAN-only or VAT-only.
  useEffect(() => {
    if (!allowedBillTypes.includes(billType)) {
      setBillType(allowedBillTypes[0]);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [allowedBillTypes]);
  const [discValuePercent, setDiscValuePercent] = useState('');
  const [discValueAmount, setDiscValueAmount] = useState('');

  const productsQuery = useQuery({ queryKey: ['products'], queryFn: () => listProducts() });
  const categoriesQuery = useQuery({ queryKey: ['categories'], queryFn: listCategories });
  const tablesQuery = useQuery({ queryKey: ['tables'], queryFn: () => listTables() });
  const terminalsQuery = useQuery({ queryKey: ['terminals', { active: true }], queryFn: () => listTerminals({ activeOnly: true }) });
  // This device's registration (DeviceGate already fetched it — same query
  // key hits the cache): when bound, the terminal picker locks to the
  // registered register instead of staying open until a session does.
  const deviceBindingQuery = useQuery({ queryKey: deviceBindingKey, queryFn: fetchDeviceBinding, staleTime: 30_000 });
  useEffect(() => {
    const terminals = terminalsQuery.data ?? [];
    const names = terminals.map((t) => t.name);
    if (names.length === 0) return;
    if (terminalName && !names.includes(terminalName)) saveTerminalName('');
    // Single-register store: adopt the only active terminal so the receipt's
    // "Terminal:" line carries the real register name without a manual pick.
    if (!terminalName && terminals.filter((t) => t.isActive).length === 1)
      saveTerminalName(terminals.filter((t) => t.isActive)[0].name);
  }, [terminalsQuery.data, terminalName]);
  // Billing gate: payment and bill close need an open session at THIS terminal
  // started by THIS cashier. The backend enforces the same rule — this is the
  // friendly lock screen that sits on top of billing until the drawer is open.
  const { terminal: gateTerminal, summary: gateSummary } = useBillingSession(terminalName);
  const gate = sessionGateState(gateSummary, session?.userId);
  const billSerialQuery = useQuery({ queryKey: ['bill-serial-state'], queryFn: getBillSerialState, staleTime: 0 });
  const showCustomerPanel = showCust || paymentMode === 'Credit';
  const customersQuery = useQuery({ queryKey: ['customers'], queryFn: () => listParties({ partyType: 'Customer', activeOnly: true }), enabled: showCustomerPanel });
  const loyaltySchemeQuery = useQuery({ queryKey: ['loyalty-settings'], queryFn: getLoyaltySettings });
  const loyaltyScheme = loyaltySchemeQuery.data ? schemeFromServer(loyaltySchemeQuery.data) : null;
  const employeesQuery = useQuery({ queryKey: ['wf-employees-active'], queryFn: () => listEmployees(true) });
  const openOrdersQuery = useQuery({ queryKey: ['open-orders'], queryFn: listOpenOrders, enabled: showOpenOrders || panel === 'merge' || isMobile });

  const orderQuery = useQuery({
    queryKey: ['order', currentOrderId],
    queryFn: async () => {
      const orders = await listOpenOrders();
      return orders.find((o) => o.id === currentOrderId) ?? null;
    },
    enabled: currentOrderId !== null,
  });
  const order = orderQuery.data ?? null;
  // A closed/paid bill must never be cancelled — corrections go through a
  // credit note (sales return). Void stays available only for in-progress,
  // unpaid orders; the server refuses anything else too. Must sit AFTER
  // `order` is declared (TDZ).
  // Voiding the whole bill is blocked while the kitchen still holds released
// items — the server refuses it for the same reason (OrderService.CancelAsync),
// so the button is disabled instead of throwing a 400 at the last moment.
const hasKitchenReleased = !!order && order.lines.some((l) => isKitchenReleased(l));
const canVoidOrder = canCancelBill && !!order && !hasKitchenReleased && (order.status === 'Open' || order.status === 'OnHold');
// Splitting is refused server-side once any payment is recorded against the
// order (OrderService.SplitAsync), so surface it instead of throwing a 400.
const splitBlockedByPayment = !!order && order.payments.length > 0;
// The server refuses a split that takes every live line, so mirror the check
// here to explain it instead of surfacing a 400.
const splitSelectsEverything =
  !!order &&
  order.lines.some((l) => (splitQtyByLineId[l.id] ?? 0) > 0) &&
  order.lines.every((l) => (splitQtyByLineId[l.id] ?? 0) >= l.quantity);

  useEffect(() => {
    // Every time a (new) order becomes active, snapshot it so we can tell
    // which lines/quantities this screen session introduced. A fresh session
    // also clears the ''saved this session'' flag, so a later leave can revert.
    baselineLinesRef.current = (order?.lines ?? []).reduce<Record<string, { productId: string; quantity: number; kotStatus: string }>>((acc, l) => {
      acc[l.id] = { productId: l.productId, quantity: l.quantity, kotStatus: l.kotStatus };
      return acc;
    }, {});
    savedThisSessionRef.current = false;
    setOrderNoteDraft(order?.note ?? '');
    setPendingCancels([]);
    setPendingCancel(null);
    setCancelReason('');
    setLineNoteDrafts((prev) => {
      const next: Record<string, string> = {};
      order?.lines.forEach((l) => {
        next[l.id] = prev[l.id] ?? l.note ?? '';
      });
      return next;
    });
  }, [order?.id]);

  // When we arrive deep-linked to a table (Order or Billing), auto-load the
  // table's existing open order so an occupied table opens straight into its
  // current items. A vacant table has no order — nothing loads, and the first
  // product tap starts a fresh one.
  // Own cache key (not ['open-orders']) so a disabled/shared observer for the
  // open-orders panel can't keep this parked stale or empty. Fresh fetch on
  // every deep-link to a table so an occupied table always resolves its order.
  const tableOpenOrdersQuery = useQuery({ queryKey: ['table-open-orders', tableId, mode], queryFn: listOpenOrders, enabled: currentOrderId === null && !!tableId, staleTime: 0 });
  useEffect(() => {
    if (currentOrderId) return;
    if (!tableId) return;
    const found = (tableOpenOrdersQuery.data ?? []).find((o) => o.tableId === tableId && (o.status === 'Open' || o.status === 'PartiallyPaid' || o.status === 'OnHold'));
    if (found) {
      setCurrentOrderId(found.id);
      setOrderType(found.orderType as OrderType);
    }
  }, [mode, tableId, currentOrderId, tableOpenOrdersQuery.data]);

  useEffect(() => {
    if (banner && banner.kind === 'success') {
      // Errors persist until dismissed (QA 12/18 — a 6s window let the
      // stock-out failure disappear before the cashier could read it).
      const t = setTimeout(() => setBanner(null), 6000);
      return () => clearTimeout(t);
    }
  }, [banner]);

  function fail(err: unknown) {
    setBanner({ kind: 'error', text: apiErrorMessage(err) });
  }

  const saveCustomerMutation = useMutation({
    mutationFn: async () => {
      if (!cust.name.trim()) throw new Error('Customer name is required.');
      const party = await createParty({
        partyType: 'Customer',
        name: cust.name.trim(),
        phone: cust.phone.trim() || null,
        email: null,
        address: cust.address.trim() || null,
        vatOrPanNumber: cust.pan.trim() || null,
        openingBalanceAmount: 0,
        openingBalanceType: 'Dr',
        creditLimit: null,
      });
      if (cust.isMember && cust.grade) {
        return setPartyMember(party.id, true, cust.grade);
      }
      return party;
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['customers'] });
      setCust({ id: saved.id, name: saved.name, phone: saved.phone ?? '', address: saved.address ?? '', pan: saved.vatOrPanNumber ?? '', isMember: saved.isMember, grade: saved.grade as MemberGrade | null, loyaltyPoints: saved.loyaltyPoints });
      setShowCust(false);
      setBanner({ kind: 'success', text: `Customer "${saved.name}" saved to Parties.` });
    },
    onError: fail,
  });
  function refreshOrder(updated: OrderDto) {
    queryClient.setQueryData(['order', updated.id], updated);
    queryClient.invalidateQueries({ queryKey: ['open-orders'] });
    queryClient.invalidateQueries({ queryKey: ['tables'] });
  }

  async function openPrintPreview(pendingOnly = true, orderOverride?: OrderDto) {
    const target = orderOverride ?? order;
    if (!target) return;
    try {
      await printKotReceipts(target, session?.fullName, pendingOnly, {
        company: profileCompanyInfo(profileQuery.data),
        config: formatToConfig(formatsByType.Kot),
        printers: printersQuery.data,
      });
    } catch (err) {
      setBanner({ kind: 'error', text: `Slip could not be printed: ${apiErrorMessage(err)}` });
    }
  }

  const addLineMutation = useMutation({
    mutationFn: async (product: ProductDto) => {
      if (!order) {
        if (orderType === 'DineIn' && !tableId) throw new Error('Select a table first.');
        const created = await createOrder({
          orderType,
          tableId: orderType === 'DineIn' ? tableId : null,
          guestCount: orderType === 'DineIn' ? guestCount : null,
          terminalName: terminalName?.trim() || null,
        });
        setCurrentOrderId(created.id);
        sessionCreatedOrderIdRef.current = created.id;
        return addLine(created.id, { productId: product.id, quantity: 1 });
      }
      const existing = order.lines.find((l) => l.productId === product.id && l.kotStatus === 'Pending');
      // Only a never-printed (Pending) line can absorb the extra quantity. Once
      // a line has been punched to the kitchen/bar — and certainly once the
      // kitchen has released it (Ready) — bumping its quantity would be wrong
      // on two counts: the server refuses quantity changes on released lines,
      // and the extra qty would never print because PrintKot only picks up
      // Pending lines. So create a fresh Pending line instead, which is exactly
      // what happens when the same drink is re-ordered after it left the bar.
      if (existing) {
        return updateLine(order.id, existing.id, { quantity: existing.quantity + 1 });
      }
      return addLine(order.id, { productId: product.id, quantity: 1 });
    },
    onSuccess: refreshOrder,
    onError: fail,
  });

  const stepMutation = useMutation({
    mutationFn: async ({ lineId, delta }: { lineId: string; delta: number }) => {
      if (!order) throw new Error('No active order.');
      const line = order.lines.find((l) => l.id === lineId);
      if (!line) throw new Error('Line not found.');
      // "+" on a line that has already been punched (Sent) or released (Ready)
      // must NOT bump that line: PrintKot only picks up Pending lines, so the
      // extra qty would be silently swallowed and never reach the kitchen —
      // and the server refuses quantity changes on released lines anyway.
      // Add a separate Pending line so the extra item is sent as a new round.
      if (delta > 0 && line.kotStatus !== 'Pending') {
        return addLine(order.id, { productId: line.productId, quantity: delta });
      }
      return updateLine(order.id, lineId, { quantity: line.quantity + delta });
    },
    onSuccess: refreshOrder,
    onError: fail,
  });

  const removeItemMutation = useMutation({
    mutationFn: async (lineId: string) => {
      if (!order) throw new Error('No active order.');
      // Fresh, never-printed line — removed outright, no cancel reason needed.
      return removeLine(order.id, lineId, '');
    },
    onSuccess: refreshOrder,
    onError: fail,
  });

  // Abandoned ''draft'' orders: an order auto-created by the first product tap
  // that never reached the kitchen (no Sent line) and the cashier then left
  // without saving is cancelled silently on leave — it never ''stuck'' to the
  // table. Resumed/pre-existing orders are untouched (ref never points at them).
  const discardDraftMutation = useMutation({
    mutationFn: async () => {
      const o = order;
      if (!o || sessionCreatedOrderIdRef.current !== o.id) return null;
      // Belt and braces: a leave that already consumed the "saved" flag must
      // never reach the cancel below, even if the caller skipped the check.
      if (savedThisSessionRef.current) return null;
      // NEVER decide from the render-time snapshot. This mutation is driven by
      // posAbandon, which deliberately keeps firing AFTER PosPage has unmounted
      // (App.tsx PosExitWatcher), so `order` can still be the pre-KOT snapshot
      // -- every line Pending -- while the server already holds Sent lines.
      // Trusting that snapshot cancelled a KOT-printed order on 12/12/2026
      // (ORD-10777): KOT printed 15:52:13, lines Sent, cancelled 15:52:22 with
      // "Order left without printing a KOT", table freed. Read the truth first,
      // and if it cannot be read, destroy nothing.
      let live: OrderDto;
      try {
        live = await getOrder(o.id);
      } catch {
        return null;
      }
      if (live.status !== 'Open') return null;
      if ((live.lines ?? []).some((l) => l.kotStatus !== 'Pending')) return null;
      if ((live.payments?.length ?? 0) > 0) return null;
      return cancelOrder(live.id, 'Order left without printing a KOT');
    },
    onSuccess: (updated) => {
      if (!updated) return;
      if (sessionCreatedOrderIdRef.current === updated.id) sessionCreatedOrderIdRef.current = null;
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
    },
    // Swallowed intentionally: leaving the screen still happens; at worst a
    // draft order lingers (e.g. role without Cancel-sale permission).
    onError: () => {},
  });

  // Reverts un-punched session changes on a PRE-EXISTING order back to the
  // baseline snapshot captured when it was opened. Lines added this session
  // are dropped; quantities that were bumped are restored to the baseline;
  // lines that were deleted (as fresh Pending) this session are re-added. Only
  // fires when the cashier leaves without saving — never once the session has
  // punched a KOT, taken payment, or closed the bill (savedThisSessionRef).
  const revertSessionChangesMutation = useMutation({
    mutationFn: async () => {
      const o = order;
      if (!o || o.status !== 'Open' || savedThisSessionRef.current) return;
      const baseline = baselineLinesRef.current;
      if (!Object.keys(baseline).length) return;
      const steps: (() => Promise<unknown>)[] = [];
      const seen = new Set<string>();
      let changed = false;
      for (const line of o.lines ?? []) {
        seen.add(line.id);
        const b = baseline[line.id];
        if (!b) {
          // A Pending line this session added (and never punched) — drop it.
          steps.push(() => removeLine(o.id, line.id, ''));
          changed = true;
        } else if (line.quantity !== b.quantity) {
          const reducing = line.quantity < b.quantity;
          // Only a kitchen-punched (Sent) line being shrunk needs a + reason.
          const needsReason = reducing && line.kotStatus !== 'Pending';
          steps.push(() => updateLine(o.id, line.id, { quantity: b.quantity, reason: needsReason ? 'reverted — not saved' : undefined }));
          changed = true;
        }
      }
      for (const [id, b] of Object.entries(baseline)) {
        if (!seen.has(id)) {
          // A baseline line deleted this session (fresh removal) — restore it.
          steps.push(() => addLine(o.id, { productId: b.productId, quantity: b.quantity }));
          changed = true;
        }
      }
      if (!changed) return;
      // Sequentially: each step recalculates totals server-side on the same order.
      for (const step of steps) await step();
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
    },
    onError: () => {},
  });

  // Propagates a quiet cancel/undo of the table's un-saved state whenever the
  // cashier steps away without saving (mobile back / desktop table switch).
  function leaveTableWithoutSaving() {
    const o = order;
    if (!o) return;
    // A saved order (KOT punched / payment taken / bill closed) is left alone.
    if (savedThisSessionRef.current || o.status !== 'Open') {
      savedThisSessionRef.current = false;
      return;
    }
    // Brand-new shell order created by this session's first tap → cancel it.
    if (sessionCreatedOrderIdRef.current === o.id) {
      discardDraftMutation.mutate();
      return;
    }
    // Pre-existing order with un-punched session tweaks → revert to baseline.
    revertSessionChangesMutation.mutate();
  }

  // Leaving the POS screen doesn't always go through the explicit back button
  // (topbar/home nav, browser or system back gesture, clicking a different
  // section). The route-exit watcher (App.tsx) fires this on any navigation
  // that leaves /pos* — this closure is kept fresh every render and survives
  // PosPage's own unmount, so even a bounce Order→Billing-picker→Dashboard
  // still cleans up the abandoned draft. Commit exits (KOT/bill/hold →
  // navigate away) are inert inside leaveTableWithoutSaving thanks to
  // savedThisSessionRef / order status.
  posAbandon.set(leaveTableWithoutSaving);

  function handleStep(lineId: string, delta: number) {
    if (!order) return;
    const line = order.lines.find((l) => l.id === lineId);
    if (!line) return;
    // The kitchen has released this line (it has already been sent out), so it is
    // locked at the POS against shrinking/cancelling. "+" is still allowed and
    // creates a fresh Pending line instead (see stepMutation) — re-ordering the
    // same drink after it left the bar must keep working.
    if (delta < 0 && isKitchenReleased(line)) return;
    const pc = (pendingCancels ?? []).find((p) => p.lineId === lineId);
    if (delta < 0) {
      // A fresh, never-printed (Pending) line can be trimmed or removed on the
      // spot — no reason needed. Only items already punched to the kitchen/bar
      // (KOT printed) are deferred; the reason is captured at Print KOT and
      // printed in the CANCELLED block of the next slip.
      if (line.kotStatus === 'Pending') {
        const next = line.quantity + delta;
        if (next < 0) return;
        if (next === 0) {
          removeItemMutation.mutate(lineId);
        } else {
          stepMutation.mutate({ lineId, delta });
        }
        return;
      }
      // Already-printed lines: ANY decrement is a pending cancellation — one
      // per "+ qty", whether the line keeps a surviving quantity (3 -> 2 =
      // cancel 1) or drops to zero. It doesn't touch the server yet: the
      // reason + the CANCELLED block are committed together at Print KOT, so
      // backs-out never silently shrink a bill that was already punched.
      const next = (pc?.quantity ?? 0) + 1;
      if (next > line.quantity) return;
      setPendingCancels((prev) =>
        pc
          ? prev.map((p) => (p.lineId === lineId ? { ...p, quantity: next } : p))
          : [...prev, { lineId, productName: line.productName, quantity: 1, kotStation: line.kotStation ?? null, reason: '' }],
      );
      return;
    }
    // "+" on a pending-cancelled line restores one unit; when none are left
    // the line is back to a plain live row again.
    if (pc) {
      const next = pc.quantity - 1;
      setPendingCancels((prev) =>
        next <= 0
          ? prev.filter((p) => p.lineId !== lineId)
          : prev.map((p) => (p.lineId === lineId ? { ...p, quantity: next } : p)),
      );
      return;
    }
    stepMutation.mutate({ lineId, delta });
  }

  // Punches the KOT for the current order. Prints from a FRESH server snapshot
  // (never the possibly-stale render state, so a just-added item always makes
  // the slip), then commits any deferred cancellations with the given reason
  // and marks the new items Sent.
  /** Where the POS edition lands after an order action: the floor grid
   *  (/pos/order) or the table list (/pos/billing). The canteen build has
   *  neither — it is one counter screen — so those routes would drop the
   *  cashier onto the floor picker and the Takeaway button that direct
   *  counter billing must never show. */
  const afterAction = (path: string) => (IS_CANTEEN ? '/pos' : path);

  const commitKotMutation = useMutation({
    mutationFn: async (reason: string) => {
      if (!order) throw new Error('No active order.');
      const refreshed = await orderQuery.refetch();
      const fresh = refreshed.data;
      if (!fresh) throw new Error('No active order.');

      const snapshot = pendingCancels.map((p) => ({ ...p, reason }));
      // Total units being cancelled per line (a line may be flagged repeatedly).
      const cancelQtyByLine = new Map<string, number>();
      for (const p of snapshot) cancelQtyByLine.set(p.lineId, (cancelQtyByLine.get(p.lineId) ?? 0) + p.quantity);

      // Items that still need to go out once the cancels are applied: pending
      // lines with a surviving quantity (partial cancels included).
      const newItems = fresh.lines.filter(
        (l) => l.kotStatus === 'Pending' && l.quantity - (cancelQtyByLine.get(l.id) ?? 0) > 0,
      );

      if (newItems.length === 0 && snapshot.length === 0)
        throw new Error('Nothing new to send to the kitchen/bar.');

      // Print FIRST — the lines still exist on the order at this point so both
      // their surviving qty and the CANCELLED block appear on the same slip.
      // A printer failure is surfaced loudly but never blocks the commit: KOTs
      // are reprintable, and the server must still record the cancels / Sent.
      let printError: string | null = null;
      try {
        await printKotReceipts(fresh, session?.fullName, true, {
          company: profileCompanyInfo(profileQuery.data),
          config: formatToConfig(formatsByType.Kot),
          printers: printersQuery.data,
        }, snapshot);
      } catch (err) {
        printError = apiErrorMessage(err);
      }

      if (snapshot.length > 0) {
        // Partial cancels shrink the line (with the reason recorded server-side
        // on OrderLine.CancelReason); full cancels delete the whole line.
        for (const p of snapshot) {
          const l = fresh.lines.find((x) => x.id === p.lineId);
          if (!l) continue;
          const remaining = l.quantity - p.quantity;
          if (remaining <= 0) {
            await removeLine(fresh.id, p.lineId, reason);
          } else {
            await updateLine(fresh.id, p.lineId, { quantity: remaining, note: l.note ?? null, reason });
          }
        }
      }
      if (newItems.length > 0) {
        await kotMutation.mutateAsync();
      }
      return { cancelled: snapshot.length, sent: newItems.length, printError };
    },
    onSuccess: (res) => {
      savedThisSessionRef.current = true;
      setPendingCancels([]);
      setPendingCancel(null);
      setCancelReason('');
      if (res.printError) {
        setBanner({ kind: 'error', text: `KOT NOT PRINTED — ${res.printError}. Reprint before serving.` });
      } else {
        setBanner({ kind: 'success', text: res.sent > 0 ? 'KOT sent to kitchen/bar.' : `Cancelled item${res.cancelled === 1 ? '' : 's'} — nothing new to send.` });
      }
      // The cancel/shrink already happened server-side; put the freshest order
      // into the ticket cache so the just-cancelled line disappears without
      // waiting for a refetch, and make every order-bearing surface refetch.
      queryClient.refetchQueries({ queryKey: ['order', currentOrderId] });
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['table-open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      // Head back to the floor grid — the table (and its remaining items) now
      // reflect the committed cancel; this table's ticket is done.
      navigate(afterAction('/pos/order'));
    },
    onError: fail,
  });

  const manualDiscountMutation = useMutation({
    mutationFn: ({ discountType, value }: { discountType: 'Percent' | 'Amount'; value: number }) => {
      if (billing) {
        if (discountType === 'Percent' && billing.maxDiscountPct !== null && value > billing.maxDiscountPct)
          throw new Error(`Max discount allowed for your role is ${billing.maxDiscountPct}%.`);
        if (discountType === 'Amount' && billing.maxDiscountAmount !== null && value > billing.maxDiscountAmount)
          throw new Error(`Max discount allowed for your role is Rs. ${billing.maxDiscountAmount.toFixed(2)}.`);
      }
      return applyManualDiscount(order!.id, discountType, value);
    },
    onSuccess: (updated) => {
      refreshOrder(updated);
      setShowDisc(false);
      setDiscValuePercent('');
      setDiscValueAmount('');
    },
    onError: fail,
  });
  const activeOffersQuery = useQuery({ queryKey: ['discount-offers'], queryFn: () => listDiscountOffers(true) });
  const applyOfferMutation = useMutation({
    mutationFn: (offerId: string) => applyDiscountOffer(order!.id, offerId),
    onSuccess: (updated) => {
      refreshOrder(updated);
      setShowDisc(false);
    },
    onError: fail,
  });
  const clearDiscountMutation = useMutation({
    mutationFn: () => clearDiscount(order!.id),
    onSuccess: refreshOrder,
    onError: fail,
  });

  const addPaymentMutation = useMutation({
    mutationFn: (req: { amount: number; paymentMode: string }) => {
      if (billing) {
        if (isCreditMode(req.paymentMode) && !billing.allowCredit)
          throw new Error('Credit sales are not allowed for your role.');
        if (isStaffCreditMode(req.paymentMode) && !billing.allowStaffCredit)
          throw new Error('Staff credit is not allowed for your role.');
        if (isCreditMode(req.paymentMode) && billing.allowCredit && billing.creditLimit !== null && req.amount > billing.creditLimit)
          throw new Error(`Amount exceeds your credit limit of Rs. ${billing.creditLimit.toFixed(2)}.`);
      }
      const cheque = isChequeMode(req.paymentMode)
        ? { chequeBankName: chequeBank.trim(), chequeNumber: chequeNumber.trim(), chequeDate }
        : undefined;
      const employeeId = isStaffCreditMode(req.paymentMode) ? (staffCreditEmployeeId || null) : undefined;
      const customerId = isCreditMode(req.paymentMode) ? (cust.id || null) : undefined;
      if (isRoomChargeMode(req.paymentMode) && !roomStayId)
        throw new Error('A room charge must be charged to an in-house room.');
      const stayId = isRoomChargeMode(req.paymentMode) ? (roomStayId || null) : undefined;
      return addPayment(order!.id, { amount: req.amount, paymentMode: req.paymentMode, ...cheque, employeeId, customerId, roomStayId: stayId });
    },
    onSuccess: (updated) => {
      savedThisSessionRef.current = true;
      refreshOrder(updated);
      setPayAmount('');
      setChequeBank('');
      setChequeNumber('');
      setChequeDate('');
      setLastChange(updated.changeAmount > 0 ? updated.changeAmount : null);
    },
    onError: fail,
  });

  // ── "Print bill?" confirmation — CANTEEN ONLY ────────────────────────────
  // In the canteen pay-first loop Save Bill does three things: closes the bill,
  // prints the kitchen KOT, then prints the customer's token — which at this
  // counter IS the customer's copy of the bill. The operator is now asked
  // YES/NO before that token prints: No still closes the bill and still tells
  // the kitchen, it just doesn't print the customer copy.
  // printPromptRef is armed ONLY by the Save Bill buttons, so automatic closes
  // (the Fonepay QR flow) keep printing exactly as they do today.
  const [printPrompt, setPrintPrompt] = useState<((print: boolean) => void) | null>(null);
  const printPromptRef = useRef(false);
  const askPrintBill = () => new Promise<boolean>((resolve) => setPrintPrompt(() => resolve));

  const closeBillMutation = useMutation({
    mutationFn: async () => {
      let customerId = cust.id || null;
      if (!customerId && cust.name.trim()) {
        const saved = await createParty({
          partyType: 'Customer',
          name: cust.name.trim(),
          phone: cust.phone.trim() || null,
          email: null,
          address: cust.address.trim() || null,
          vatOrPanNumber: cust.pan.trim() || null,
          openingBalanceAmount: 0,
          openingBalanceType: 'Dr',
          creditLimit: null,
        });
        customerId = saved.id;
        if (cust.isMember && cust.grade) {
          const member = await setPartyMember(saved.id, true, cust.grade);
          setCust((c) => ({ ...c, id: member.id, isMember: member.isMember, grade: member.grade as MemberGrade | null, loyaltyPoints: member.loyaltyPoints }));
        } else {
          setCust((c) => ({ ...c, id: saved.id }));
        }
        queryClient.invalidateQueries({ queryKey: ['customers'] });
      }
      return closeBill(order!.id, billType, customerId, terminalName?.trim() || null);
    },
    onSuccess: async (updated) => {
      savedThisSessionRef.current = true;
      setBanner({ kind: 'success', text: `Order ${updated.orderNumber} closed — Rs. ${updated.grandTotalAmount.toFixed(2)} received.` });
      setCust({ id: '', name: '', address: '', phone: '', pan: '', isMember: false, grade: null, loyaltyPoints: 0 });
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['table-open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      queryClient.invalidateQueries({ queryKey: ['customers'] });
      queryClient.invalidateQueries({ queryKey: ['members'] });
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      if (IS_CANTEEN) {
        // Canteen pay-first loop: the bill is settled, THEN the kitchen is told
        // and the customer walks away with a token. No invoice slip — at this
        // counter the token IS the customer's copy of the bill.
        try {
          await printKot(updated.id);
        } catch (err) {
          setBanner({ kind: 'error', text: `Bill closed, but the order did not reach the kitchen — ${apiErrorMessage(err)}.` });
        }
        // Ask before the CUSTOMER copy prints (armed only by the Save Bill
        // buttons — an automatic close answers "yes" without asking).
        const shouldPrint = printPromptRef.current ? await askPrintBill() : true;
        printPromptRef.current = false;
        if (shouldPrint) {
          try {
            await printTokenSlip(updated, { config: formatToConfig(formatsByType.Receipt), printers: printersQuery.data });
          } catch (err) {
            setBanner({ kind: 'error', text: `Bill closed, but the token did not print — ${apiErrorMessage(err)}.` });
          }
        } else {
          setBanner({ kind: 'success', text: `Order ${updated.orderNumber} closed — bill not printed.` });
        }
        // Clear the counter for the next customer. The cart derives from
        // currentOrderId, so nulling it empties the panel — this route does
        // not change, so there is no remount to do it for us.
        setCurrentOrderId(null);
        setOrderType('Takeaway');
        setPaymentMode('Cash');
        navigate('/pos');
        return;
      }
      // The receipt uses the server-issued IRD bill number — the authoritative one.
      if ((updated.billNo || updated.orderNumber) && canPrintBills) {
        try {
          let copyLabel: string | undefined;
          try {
            const count = await registerInvoicePrint(updated.id);
            // First print has no stamp; each reprint is "Copy of Invoice (1)", "(2)"…
            copyLabel = count <= 1 ? undefined : `Copy of Invoice (${count - 1})`;
          } catch {
            // register is best-effort: a closed bill that cannot be counted
            // still prints, just without a copy stamp.
          }
          await printInvoice(updated, { billType: updated.billType ?? 'Pan', billNo: updated.billNo || updated.orderNumber, customer: cust, vatRate: vatRate / 100, printers: printersQuery.data, ...billPrintOptions(profileQuery.data, formatsByType), copyLabel, paymentLabel: paymentSummary(updated.payments), terminal: updated.terminalName ?? null, cashier: session?.fullName });
        } catch (err) {
          // a blocked/absent printer must not stop the bill from closing
          setBanner({ kind: 'error', text: `Bill closed, but the receipt did not print — ${apiErrorMessage(err)}.` });
        }
      }
      navigate(afterAction('/pos/billing'));
    },
    onError: fail,
  });

  /** Save Bill's entry point: arms the print confirmation (canteen only —
   *  IS_CANTEEN gates it, so the POS edition never sees the prompt) and then
   *  closes. Every "Save Bill" button routes through here, so no layout can
   *  skip the question. */
  const saveBill = () => {
    printPromptRef.current = IS_CANTEEN;
    closeBillMutation.mutate();
  };

  const removePaymentMutation = useMutation({
    mutationFn: (paymentId: string) => {
      if (billing && !billing.allowCancelSale)
        throw new Error('Removing/voiding a payment is not allowed for your role.');
      return removePayment(order!.id, paymentId);
    },
    onSuccess: (updated) => {
      refreshOrder(updated);
      setBanner({ kind: 'success', text: 'Payment removed.' });
    },
    onError: fail,
  });

  const transferMutation = useMutation({
    mutationFn: (toTableId: string) => transferOrder(order!.id, toTableId),
    onSuccess: (updated) => {
      refreshOrder(updated);
      setPanel(null);
      setBanner({ kind: 'success', text: `Order ${updated.orderNumber} moved to table ${updated.tableNumber}.` });
      // Back to the floor grid — the old table frees up and its card must
      // not keep showing the pre-transfer state.
      navigate(afterAction('/pos/order'));
    },
    onError: fail,
  });

  const mergeMutation = useMutation({
    mutationFn: (sourceOrderId: string) => mergeOrder(order!.id, sourceOrderId),
    onSuccess: (_updated) => {
      setPanel(null);
      setBanner({ kind: 'success', text: 'Orders merged.' });
      // Back to the floor grid — the merged-away source table frees up and
      // its card must not keep showing the old running bill.
      navigate(afterAction('/pos/order'));
    },
    onError: fail,
  });

  const splitMutation = useMutation({
    mutationFn: () =>
      splitOrder(
        order!.id,
        Object.entries(splitQtyByLineId)
          .filter(([, quantity]) => quantity > 0)
          .map(([lineId, quantity]) => ({ lineId, quantity })),
        // 'same-table' is an explicit user choice, not the silent default;
        // map it back to the API's same-table fallback (null ToTableId).
        // A billing split always stays on this table — it is about settling a
        // portion of the bill, not about moving guests.
        mode === 'billing' ? null : splitToTableId === 'same-table' ? null : (splitToTableId || null),
      ),
    onSuccess: (newOrder) => {
      setPanel(null);
      setSplitQtyByLineId({});
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['table-open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      orderQuery.refetch();
      if (mode === 'billing') {
        // Hand the cashier straight into settlement of the split portion.
        // /pos/billing already renders this component, so navigating to it
        // would not remount and re-read the deep link — set the selection
        // directly and orderQuery picks the new order up.
        setCurrentOrderId(newOrder.id);
        setTableId(newOrder.tableId ?? tableId);
        setBanner({ kind: 'success', text: `Split ${newOrder.orderNumber} off ${order?.orderNumber} — settle this part, the rest stays on ${order?.tableNumber ?? 'the table'}.` });
        return;
      }
      // Back to the floor grid — the source table frees up / its card would
      // otherwise keep showing the pre-split item count.
      navigate(afterAction('/pos/order'));
    },
    onError: fail,
  });

  const holdMutation = useMutation({
    mutationFn: () => holdOrder(order!.id),
    onSuccess: () => {
      setBanner({ kind: 'success', text: 'Bill held — the table is now vacant.' });
      setCurrentOrderId(null);
      sessionCreatedOrderIdRef.current = null;
      // Without this, the table dropdown kept showing whichever table this
      // held order was for — tapping a product right after would silently
      // start a *second* order for that same table instead of the fresh
      // table selection a server actually needs to move on to the next one.
      setTableId(null);
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['table-open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      // Take the cashier back to the table list — the freed table and the
      // held bill are both visible there.
      navigate(afterAction('/pos/billing'));
    },
    onError: fail,
  });

  const resumeMutation = useMutation({
    mutationFn: () => resumeOrder(order!.id),
    onSuccess: () => {
      setBanner({ kind: 'success', text: 'Held bill recalled — order reopened.' });
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['table-open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
    },
    onError: fail,
  });

  const cancelMutation = useMutation({
    mutationFn: (vars: { reason: string }) => {
      if (billing && !billing.allowCancelSale)
        throw new Error('Cancelling/voiding bills is not allowed for your role.');
      return cancelOrder(order!.id, vars.reason);
    },
    onSuccess: async (updated, vars) => {
      setBanner({ kind: 'success', text: 'Order cancelled.' });
      setCurrentOrderId(null);
      sessionCreatedOrderIdRef.current = null;
      setTableId(null);
      setPendingCancel(null);
      setCancelReason('');
      setPendingCancels([]);
      // A CANCELLED/VOID slip is the paper trail for the void — the UI is
      // already committed to the cancellation by this point, so a blocked
      // printer must not undo it.
      if (canPrintBills) {
        try {
          await printCancelledSlip(updated, vars.reason, session?.fullName, {
            company: profileCompanyInfo(profileQuery.data),
            config: formatToConfig(formatsByType.Kot),
            printers: printersQuery.data,
          });
        } catch (err) {
          setBanner({ kind: 'error', text: `Order cancelled, but the cancelled slip did not print — ${apiErrorMessage(err)}.` });
        }
      }
      queryClient.invalidateQueries({ queryKey: ['open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['table-open-orders'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      // Back to the floor grid — this table was freed by the cancellation.
      navigate(afterAction('/pos/order'));
    },
    onError: fail,
  });

  const kotMutation = useMutation({
    mutationFn: () => printKot(order!.id),
    onSuccess: () => {
      setBanner({ kind: 'success', text: 'KOT sent to kitchen/bar.' });
      queryClient.invalidateQueries({ queryKey: ['order', order?.id] });
      orderQuery.refetch();
      navigate(afterAction('/pos/order'));
    },
    onError: fail,
  });

  const reprintKotMutation = useMutation({
    mutationFn: () => reprintKot(order!.id),
    onSuccess: () => {
      setBanner({ kind: 'success', text: 'KOT reprinted — full ticket sent back to kitchen/bar.' });
      queryClient.invalidateQueries({ queryKey: ['order', order?.id] });
      orderQuery.refetch();
    },
    onError: fail,
  });

  const noteMutation = useMutation({
    mutationFn: (note: string) => updateOrderNote(order!.id, note.trim() || null),
    onSuccess: refreshOrder,
    onError: fail,
  });

  const lineNoteMutation = useMutation({
    mutationFn: ({ lineId, note }: { lineId: string; note: string }) =>
      updateLine(order!.id, lineId, { quantity: order!.lines.find((l) => l.id === lineId)!.quantity, note: note.trim() || null }),
    onSuccess: refreshOrder,
    onError: fail,
  });

  const filteredProducts = useMemo(() => {
    const list = productsQuery.data ?? [];
    return list.filter((p) => {
      if (!p.trackInPos || !p.isActive || p.productType === 'Consumable' || p.productType === 'Raw') return false;
      if (categoryId && p.categoryId !== categoryId) return false;
      if (search && !p.name.toLowerCase().includes(search.toLowerCase())) return false;
      return true;
    });
  }, [productsQuery.data, categoryId, search]);

  // ── POS card reorder (client requirement) ────────────────────────────────
  // The counter arranges its own tile order instead of taking alphabetical.
  // Reorder mode shows the WHOLE POS list: search and category are cleared on
  // entry, because serials written from a filtered subset would push every item
  // outside it to the end of the grid. Each drop saves immediately
  // (PUT /masters/products/order numbers the ids 1..N), so there is no unsaved
  // state to lose and "Done" is simply an exit.
  const [reorder, setReorder] = useState(false);
  const [reorderList, setReorderList] = useState<ProductDto[] | null>(null);
  const [dragIndex, setDragIndex] = useState<number | null>(null);
  // While dragging, the REF is the source of truth: pointermove/pointerup fire
  // between renders, so reading state there can be one move behind — and the
  // save on pointerup must send exactly what is on screen.
  const reorderListRef = useRef<ProductDto[] | null>(null);
  const savedListRef = useRef<ProductDto[] | null>(null);
  const dragRef = useRef<{ index: number; moved: boolean } | null>(null);
  const dragCleanupRef = useRef<(() => void) | null>(null);
  useEffect(() => () => dragCleanupRef.current?.(), []);

  const posVisibleProducts = (list: ProductDto[]) =>
    list.filter((p) => p.trackInPos && p.isActive && p.productType !== 'Consumable' && p.productType !== 'Raw');

  function startReorder() {
    const list = posVisibleProducts(productsQuery.data ?? []);
    if (list.length === 0) return;
    setSearch('');
    setCategoryId(null);
    reorderListRef.current = list;
    savedListRef.current = list;
    setReorderList(list);
    setReorder(true);
    setBanner({ kind: 'success', text: 'Reorder mode — drag the cards into place, each drop is saved.' });
  }

  function finishReorder() {
    dragCleanupRef.current?.();
    dragCleanupRef.current = null;
    setReorder(false);
    setReorderList(null);
    reorderListRef.current = null;
    savedListRef.current = null;
    setDragIndex(null);
    void queryClient.invalidateQueries({ queryKey: ['products'] });
  }

  async function saveReorder() {
    const list = reorderListRef.current;
    if (!list) return;
    const ids = list.map((p) => p.id);
    try {
      await setProductOrder(ids);
      savedListRef.current = list;
      await queryClient.invalidateQueries({ queryKey: ['products'] });
      setBanner({ kind: 'success', text: `Card order saved — ${ids.length} items renumbered.` });
    } catch (err) {
      // Put the last SAVED arrangement back on screen: a failed write must not
      // leave the operator looking at an order the server never took.
      const revert = savedListRef.current;
      reorderListRef.current = revert;
      setReorderList(revert);
      setBanner({ kind: 'error', text: apiErrorMessage(err) });
    }
  }

  function moveReorderItem(from: number, to: number) {
    const list = reorderListRef.current;
    if (!list || from === to || from < 0 || to < 0 || from >= list.length || to >= list.length) return;
    const next = [...list];
    const [moved] = next.splice(from, 1);
    next.splice(to, 0, moved);
    reorderListRef.current = next;
    setReorderList(next);
  }

  // Window-level listeners rather than setPointerCapture: React re-orders the
  // grid by MOVING the dragged node, which drops pointer capture mid-drag in
  // Chrome — the drag would silently die after the first move.
  function onReorderPointerDown(e: ReactPointerEvent<HTMLButtonElement>, index: number) {
    if (!reorder || e.button !== 0) return;
    e.preventDefault();
    dragRef.current = { index, moved: false };
    setDragIndex(index);

    const onMove = (ev: PointerEvent) => {
      const drag = dragRef.current;
      if (!drag || !reorderListRef.current) return;
      const under = document.elementFromPoint(ev.clientX, ev.clientY) as HTMLElement | null;
      const card = under?.closest('[data-idx]') as HTMLElement | null;
      if (!card || card.dataset.idx === undefined) return;
      const to = Number(card.dataset.idx);
      if (!Number.isFinite(to) || to === drag.index) return;
      moveReorderItem(drag.index, to);
      drag.index = to;
      drag.moved = true;
    };
    const onUp = () => {
      window.removeEventListener('pointermove', onMove);
      window.removeEventListener('pointerup', onUp);
      window.removeEventListener('pointercancel', onUp);
      dragCleanupRef.current = null;
      const drag = dragRef.current;
      dragRef.current = null;
      setDragIndex(null);
      if (drag?.moved) void saveReorder();
    };
    dragCleanupRef.current = onUp;
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    window.addEventListener('pointercancel', onUp);
  }

  // Reorder mode renders the LOCAL arrangement — the query only reflects a
  // save, so reading it during a drag would snap the cards back.
  const shownProducts = reorder ? (reorderList ?? []) : filteredProducts;

  const lineQtyByProduct = useMemo(() => {
    const map = new Map<string, number>();
    order?.lines.forEach((l) => map.set(l.productId, (map.get(l.productId) ?? 0) + l.quantity));
    return map;
  }, [order]);

  // Group identical items (same product + same note) into one tile showing the
  // total qty, unit price and the combined line total — no repeated rows.
  const productsList = productsQuery.data ?? [];

  const groupedLines = useMemo(() => {
    if (!order) return [];
    const byKey = new Map<string, { productId: string; productName: string; qty: number; unitPrice: number; total: number; unit: string }>();
    for (const l of order.lines) {
      const key = l.productId;
      const cur = byKey.get(key) ?? {
        productId: l.productId,
        productName: l.productName,
        qty: 0,
        unitPrice: l.unitPrice,
        total: 0,
        unit: productsList.find((p) => p.id === l.productId)?.unitName ?? '',
      };
      cur.qty += l.quantity;
      cur.total += l.lineTotalAmount;
      byKey.set(key, cur);
    }
    return Array.from(byKey.values());
  }, [order, productsList]);

  // Takeaway/delivery tickets surfaced on the mobile floor view (and the
  // punch screen's Open list) so a phone waiter can resume them without the
  // desktop dropdown.
  const mobTakeaway = useMemo(
    () =>
      (openOrdersQuery.data ?? []).filter(
        (o) => o.orderType !== 'DineIn' && (o.status === 'Open' || o.status === 'OnHold' || o.status === 'PartiallyPaid'),
      ),
    [openOrdersQuery.data],
  );

  const billNo = useMemo(() => {
    // The bill about to be issued is one past the last-used serial for this
    // bill type. The authoritative last serial lives on the server (it is what
    // Close Bill increments), so the preview comes from there; the local copy
    // is only an offline fallback until the counter has loaded.
    const state = billSerialQuery.data;
    const last = billType === 'Vat' ? state?.vatLastSerial : state?.panLastSerial;
    const local = readBillSerial(billType);
    const base = last && last > 0 ? last : local;
    return modelBillNo(billType, base + 1);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [billSerialQuery.data, billType]);

  const vatSummary = useMemo(() => {
    if (!order || billType !== 'Vat') return null;
    const gross = order.subTotalAmount;
    const afterDisc = Math.max(gross - (order.discountAmount || 0), 0);
    const divisor = 1 + vatRate / 100;
    const base = afterDisc / divisor;
    const vat = base * (vatRate / 100);
    return { base, vat, net: base + vat };
  }, [order, billType, order?.discountAmount, vatRate]);

  // PAN (abbreviated) invoices are zero-rated: the bill total is the
  // VAT-exclusive value (serverside the same rounding to whole rupees applies
  // at close). Keeps the Amount Due, tender and Save-Bill states honest while
  // a PAN bill is selected, so no VAT is ever collected on it.
  const panTotal = useMemo(
    () => (order && billType === 'Pan' ? Math.round(Math.max(order.subTotalAmount - (order.discountAmount || 0), 0)) : null),
    [order, billType, order?.discountAmount],
  );
  const effectiveRemaining = useMemo(() => {
    if (!order) return 0;
    if (billType !== 'Pan') return order.amountRemaining;
    return Math.max((panTotal ?? 0) - order.amountPaid, 0);
  }, [order, billType, panTotal]);

  // While item cancellations are still pending (not yet committed by Print
  // KOT), the customer no longer owes their cost — reflect that on the Order
  // tab total so the struck-off items don't look billable.
  const displayedPayable = useMemo(() => {
    if (!order) return 0;
    const removed = (pendingCancels ?? []).reduce((sum, p) => {
      const l = order.lines.find((x) => x.id === p.lineId);
      if (!l || l.quantity <= 0) return sum;
      return sum + (l.lineTotalAmount * p.quantity) / l.quantity;
    }, 0);
    return Math.max(order.grandTotalAmount - removed, 0);
  }, [order, pendingCancels]);

  // ---- Fonepay dynamic QR at the till ----
  const fonepayMode = paymentModesQuery.data?.find((m) => m.code === 'Fonepay') ?? null;
  const fonepayQrOn = paymentMode === 'Fonepay' && !!fonepayMode?.isDynamicQrEnabled;

  /** Top-level EMVCo TLV read (2-digit tag → 2-digit len → value) off the raw QR
   *  payload — pulls the merchant name (59) and city/branch (60) Fonepay bakes in,
   *  so the on-screen standee shows exactly what the printed standee shows. */
  const emvField = (payload: string, tag: string): string | null => {
    let i = 0;
    while (i + 4 <= payload.length) {
      const t = payload.slice(i, i + 2);
      const len = Number.parseInt(payload.slice(i + 2, i + 4), 10);
      if (Number.isNaN(len)) return null;
      const value = payload.slice(i + 4, i + 4 + len);
      if (t === tag) return value;
      i += 4 + len;
    }
    return null;
  };

  const closeFonepayQr = () => {
    setQrCode(null);
    setQrPaid(false);
    setQrScanned(false);
    setQrError(null);
    qrAutoSavedRef.current = false;
    setQrAutoFailed(false);
  };

  const showFonepayQr = async () => {
    const amount = effectiveRemaining;
    if (amount <= 0) {
      setBanner({ kind: 'error', text: 'Nothing to collect — no balance remains.' });
      return;
    }
    setQrBusy(true);
    setQrError(null);
    setQrPaid(false);
    setQrScanned(false);
    setQrCode(null);
    qrAutoSavedRef.current = false;
    setQrAutoFailed(false);
    try {
      const created = await generateFonepayQr({ amount });
      // High error correction: the standee design overlays the Fonepay mark in the
      // QR centre, and H tolerates that much occlusion. Rendered at 720px so the
      // modal shows a crisp, standee-sized code on any till display.
      const image = await QRCode.toDataURL(created.qrPayload, { errorCorrectionLevel: 'H', margin: 1, width: 720 });
      setPayAmount(amount.toFixed(2));
      setQrCode({ prn: created.prn, image, payload: created.qrPayload });
    } catch (err) {
      setQrError(apiErrorMessage(err));
    } finally {
      setQrBusy(false);
    }
  };

  // While a QR is on screen, poll Fonepay for scan + settlement. The websocket
  // push lands on the backend instantly; this loop simply picks the flags up.
  useEffect(() => {
    if (!qrCode || qrPaid) return undefined;
    let stopped = false;
    const check = async () => {
      try {
        const res = await checkFonepayQrStatus(qrCode.prn);
        if (stopped) return;
        if (res.scanned) setQrScanned(true);
        if (res.paid) setQrPaid(true);
      } catch {
        // transient network blip — the interval will retry
      }
    };
    check();
    const timer = setInterval(check, 5000);
    return () => {
      stopped = true;
      clearInterval(timer);
    };
  }, [qrCode, qrPaid]);

  // Fonepay confirmed the money → record the payment and close the bill WITHOUT
  // touching anything: the receipt prints from closeBillMutation's own success
  // handler and the modal closes itself. On any failure we flip to qrAutoFailed
  // so the modal falls back to the manual "+ Add" instruction (the mutations'
  // onError already surfaced the reason in the banner).
  useEffect(() => {
    if (!qrPaid || !qrCode || !order) return;
    if (qrAutoSavedRef.current) return;
    qrAutoSavedRef.current = true;
    (async () => {
      const amount = Number(payAmount || '0');
      const alreadyRecorded = order.payments.some(
        (p) => p.paymentMode === 'Fonepay' && amount > 0 && Math.abs(p.amount - amount) < 0.005,
      );
      try {
        if (!alreadyRecorded && amount > 0) {
          await addPaymentMutation.mutateAsync({ amount, paymentMode: 'Fonepay' });
        }
        await closeBillMutation.mutateAsync();
        closeFonepayQr();
      } catch {
        setQrAutoFailed(true);
      }
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [qrPaid, qrCode, order]);

  /** The Actions panel. The canteen build pins it at the TOP of POS (inside
   *  pos-top on desktop, as the mobile panel's topActions row) so it is the
   *  first thing on screen; the POS edition keeps it in its trailing slot.
   *  Rendered through this helper so exactly one instance exists per layout. */
  const renderActionsPanel = () => (
    <BillingActionsPanel
      variant={IS_CANTEEN ? 'row' : 'panel'}
      hasOrder={!!order}
      orderOnHold={order?.status === 'OnHold'}
      customerName={cust.name}
      terminals={terminalsQuery.data}
      terminalName={terminalName}
      onTerminalChange={saveTerminalName}
      terminalLocked={!!gateSummary || !!deviceBindingQuery.data}
      lockLabel={gateSummary ? undefined : 'Locked — this device'}
      onCustomer={() => { queryClient.invalidateQueries({ queryKey: ['customers'] }); setShowCust(true); }}
      onSessionEnd={() => setShowSessionEnd(true)}
      onDayEnd={() => setShowDayEnd(true)}
      onPayout={() => setShowPayout(true)}
      onSalesReturn={() => setShowSalesReturn(true)}
      onBills={() => setShowBills(true)}
      onHold={() => holdMutation.mutate()}
      onRecall={() => resumeMutation.mutate()}
    />
  );

  return (
    <AppShell bare={mode === 'billing' || (mode === 'order' && !isMobile)} noTopbar={isMobile && mode === 'order'} noFooter={isMobile && mode === 'order'}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 14, flex: 1, minHeight: 0 }}>
        {banner && (
          <div
            className="card"
            style={
              IS_CANTEEN
                ? {
                    // Canteen toast: floats over the page instead of sitting in
                    // the flex column (which shoved the POS down on every save),
                    // and stays compact rather than spanning the full width.
                    position: 'fixed',
                    top: 70,
                    right: 18,
                    zIndex: 70,
                    maxWidth: 420,
                    padding: '9px 14px',
                    fontSize: 13,
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'space-between',
                    gap: 12,
                    boxShadow: '0 8px 22px rgba(0, 0, 0, 0.18)',
                    borderColor: banner.kind === 'error' ? 'var(--danger)' : 'var(--success)',
                    color: banner.kind === 'error' ? 'var(--danger)' : 'var(--success)',
                  }
                : {
                    padding: '10px 16px',
                    borderColor: banner.kind === 'error' ? 'var(--danger)' : 'var(--success)',
                    color: banner.kind === 'error' ? 'var(--danger)' : 'var(--success)',
                    display: 'flex',
                    justifyContent: 'space-between',
                  }
            }
          >
            <span>{banner.text}</span>
            <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setBanner(null)}>
              ✕
            </button>
          </div>
        )}

        {isMobile && mode === 'order' ? (
          orderType === 'DineIn' && !tableId && !order ? (
            <div className="card">
              <div className="service-head" style={{ marginBottom: 4 }}>
                <div>
                  <div className="card-title">Orders</div>
                  <div className="page-sub">Tap a table to open it and add items</div>
                </div>
                <button className="btn" onClick={() => setOrderType('Takeaway')}>+ Takeaway</button>
              </div>
              <FloorGrid onPick={(id) => setTableId(id)} />
              {mobTakeaway.length > 0 && (
                <div style={{ marginTop: 18, borderTop: '1px solid var(--border-soft)', paddingTop: 12 }}>
                  <div className="card-head" style={{ marginBottom: 10 }}>
                    <div className="card-title">Takeaway / Delivery</div>
                    <div className="muted">{mobTakeaway.length} open</div>
                  </div>
                  <div className="ticket-list">
                    {mobTakeaway.map((o) => (
                      <div key={o.id} className="ticket" onClick={() => { sessionCreatedOrderIdRef.current = null; setCurrentOrderId(o.id); setOrderType(o.orderType); }}>
                        <div className="ticket-head">
                          <span className="ticket-table">#{o.orderNumber} · {o.orderType}{o.customerName ? ` · ${o.customerName}` : ''}</span>
                          <span className="ticket-ago">{minsAgo(o.openedAtUtc)}</span>
                        </div>
                        <div className="ticket-foot">
                          <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                            <span className="muted">{o.status === 'PartiallyPaid' ? 'Partial' : o.status}</span>
                            <OnlinePaidBadge o={o} />
                          </span>
                          <span className="total">{formatRs(o.amountRemaining)}</span>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              )}
            </div>
          ) : (
            <MobileOrderPanel
              orderType={orderType}
              order={order}
              tableNumber={order?.tableNumber ?? tablesQuery.data?.find((t) => t.id === tableId)?.tableNumber}
              onBackToTables={orderType === 'DineIn' ? () => { leaveTableWithoutSaving(); setTableId(null); setCurrentOrderId(null); } : undefined}
              search={search}
              onSearch={setSearch}
              categories={categoriesQuery.data ?? []}
              categoryId={categoryId}
              onCategory={setCategoryId}
              products={filteredProducts}
              productsLoading={productsQuery.isLoading}
              lineQtyByProduct={lineQtyByProduct}
              onAdd={(p) => addLineMutation.mutate(p)}
              addPending={addLineMutation.isPending}
              onStep={handleStep}
              pendingCancels={pendingCancels}
              orderNoteDraft={orderNoteDraft}
              onOrderNote={setOrderNoteDraft}
              onOrderNoteBlur={() => noteMutation.mutate(orderNoteDraft)}
              lineNoteDrafts={lineNoteDrafts}
              onLineNoteChange={(id, v) => setLineNoteDrafts((prev) => ({ ...prev, [id]: v }))}
              onLineNoteBlur={(id) => { lineNoteMutation.mutate({ lineId: id, note: lineNoteDrafts[id] ?? '' }); setOpenNoteLineId(null); }}
              openNoteLineId={openNoteLineId}
              onToggleNote={(id) => setOpenNoteLineId(openNoteLineId === id ? null : id)}
              payable={displayedPayable}
              canCancelBill={canVoidOrder}
              onPrintKot={() => {
                if (pendingCancels.length > 0) {
                  setPendingCancel('kot');
                  setCancelReason('');
                } else {
                  commitKotMutation.mutate('');
                }
              }}
              printPending={commitKotMutation.isPending}
              onCancelOrder={() => { setPendingCancel('order'); setCancelReason(''); }}
              openOrders={mobTakeaway}
              onResumeOrder={(o) => { sessionCreatedOrderIdRef.current = null; setCurrentOrderId(o.id); setOrderType(o.orderType); }}
              topActions={IS_CANTEEN ? renderActionsPanel() : undefined}
              reorder={{
                active: reorder,
                list: reorderList,
                dragIndex,
                canStart: canReorder,
                onStart: startReorder,
                onFinish: finishReorder,
                onPointerDown: onReorderPointerDown,
              }}
            />
          )
        ) : (
        <div className={mode === 'billing' ? 'bill-main' : 'pos-main'} style={mode === 'billing' ? undefined : { height: '100%' }}>
          {mode === 'order' && !isMobile && (
          <div className="pos-left">
            <div
              className="pos-top"
              // `.pos-top` is a horizontal flex row by default; the canteen build
              // stacks the Actions row over one grid row, exactly as the original
              // build did. Inline override — the POS edition keeps the CSS default.
              style={IS_CANTEEN ? { flexDirection: 'column', alignItems: 'stretch', gap: 4, paddingBottom: 4 } : undefined}
            >
              {/* Canteen: Actions leads the screen, exactly as the original
                  build did — the table picker no longer occupies the top. */}
              {IS_CANTEEN && (
                <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
                  {renderActionsPanel()}
                </div>
              )}
              {/* Canteen row 2: one3-column grid — table picker + search on the
                  left, the order number centred, Open Orders pinned right — the
                  exact arrangement the original build shipped. */}
              {IS_CANTEEN && (
                <div style={{ display: 'grid', gridTemplateColumns: '1fr auto 1fr', alignItems: 'center', gap: 12 }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 12, minWidth: 0 }}>
                    {isTableService && orderType === 'DineIn' && !order && (
                      <select className="input" style={{ width: 170 }} value={tableId ?? ''} onChange={(e) => { leaveTableWithoutSaving(); setTableId(e.target.value || null); }}>
                        <option value="">Select table…</option>
                        {(tablesQuery.data ?? [])
                          .filter((t) => t.status === 'Vacant')
                          .map((t) => (
                            <option key={t.id} value={t.id}>
                              {t.tableNumber} ({t.seats} seats)
                            </option>
                          ))}
                      </select>
                    )}
                    {isTableService && orderType === 'DineIn' && !order && (
                      <div className="chip" style={{ padding: '6px 10px' }}>
                        <span className="muted" style={{ fontSize: 11 }}>Covers</span>
                        <button className="step-btn" style={{ fontSize: 15 }} onClick={() => setGuestCount((c) => Math.max(1, c - 1))}>–</button>
                        <span className="cqty" style={{ width: 'auto', minWidth: 14 }}>{guestCount}</span>
                        <button className="step-btn" style={{ fontSize: 15 }} onClick={() => setGuestCount((c) => Math.min(99, c + 1))}>+</button>
                      </div>
                    )}
                    <div className="search-pill" style={{ flex: '1 1 auto', minWidth: 0 }}>
                      <SearchIcon />
                      <input placeholder="Search product" value={search} onChange={(e) => setSearch(e.target.value)} />
                    </div>
                  </div>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 8, justifySelf: 'center' }}>
                    {order && <div className="chip">#{order.orderNumber}</div>}
                    {order?.tableNumber && <div className="chip">Table {order.tableNumber}</div>}
                  </div>
                  <div style={{ justifySelf: 'end' }}>
                    <div style={{ position: 'relative' }}>
                      <button className="chip" onClick={() => setShowOpenOrders((v) => !v)}>
                        Open Orders ({(openOrdersQuery.data ?? []).length || '…'})
                      </button>
                      {showOpenOrders && (
                        <div className="card" style={{ position: 'absolute', top: 40, right: 0, width: 260, zIndex: 10, maxHeight: 320, overflow: 'auto' }}>
                          {(openOrdersQuery.data ?? []).length === 0 && <div className="page-sub">No open orders.</div>}
                          {(openOrdersQuery.data ?? []).map((o) => (
                            <button
                              key={o.id}
                              className="alert-row"
                              style={{ width: '100%', background: 'none', border: 'none', cursor: 'pointer' }}
                              onClick={() => {
                                sessionCreatedOrderIdRef.current = null;
                                setCurrentOrderId(o.id);
                                setOrderType(o.orderType);
                                setShowOpenOrders(false);
                              }}
                            >
                              <span>
                                #{o.orderNumber}
                                {o.tableNumber ? ` · Table ${o.tableNumber}` : ` · ${o.orderType}`}{' '}
                                <span className="badge badge-gold">{o.status}</span>
                                <OnlinePaidBadge o={o} />
                              </span>
                              <span className="tabular">{formatRs(o.grandTotalAmount)}</span>
                            </button>
                          ))}
                        </div>
                      )}
                    </div>
                  </div>
                </div>
              )}
              {!IS_CANTEEN && (
                <>
              {/* One line, always: the search owns the left corner, Open
                  Orders the right, order controls between. nowrap (not wrap)
                  is the point — with wrap, a wide search min-width pushed
                  Open Orders onto a second line. The search is the only
                  flexible item, so it shrinks first and everything else keeps
                  its natural size. */}
              <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'nowrap', minWidth: 0 }}>
                <div className="search-pill" style={{ flex: '1 1 auto', minWidth: 0 }}>
                  <SearchIcon />
                  <input placeholder="Search product" value={search} onChange={(e) => setSearch(e.target.value)} />
                </div>
                {isTableService && orderType === 'DineIn' && !order && (
                  <div className="search-pill" style={{ flex: '0 1 auto' }}>
                    <select
                      className="input"
                      style={{ border: 'none', background: 'transparent', padding: 0, fontSize: 12.5, color: 'var(--text)', width: 150, minWidth: 110 }}
                      value={tableId ?? ''}
                      onChange={(e) => { leaveTableWithoutSaving(); setTableId(e.target.value || null); }}
                    >
                      <option value="">Select table…</option>
                      {(tablesQuery.data ?? [])
                        .filter((t) => t.status === 'Vacant')
                        .map((t) => (
                          <option key={t.id} value={t.id}>
                            {t.tableNumber} ({t.seats} seats)
                          </option>
                        ))}
                    </select>
                  </div>
                )}
                {isTableService && orderType === 'DineIn' && !order && (
                  <div className="chip" style={{ padding: '6px 10px' }}>
                    <span className="muted" style={{ fontSize: 11 }}>Covers</span>
                    <button className="step-btn" style={{ fontSize: 15 }} onClick={() => setGuestCount((c) => Math.max(1, c - 1))}>–</button>
                    <span className="cqty" style={{ width: 'auto', minWidth: 14 }}>{guestCount}</span>
                    <button className="step-btn" style={{ fontSize: 15 }} onClick={() => setGuestCount((c) => Math.min(99, c + 1))}>+</button>
                  </div>
                )}
                {order && <div className="chip">#{order.orderNumber}</div>}
                {order?.tableNumber && <div className="chip">Table {order.tableNumber}</div>}
                {/* Pinned to the RIGHT corner of the same line: the search
                    owns the left corner, this owns the right, and the order
                    controls sit between them (margin-left:auto is what makes
                    the flex row split to the edges). */}
                <div style={{ position: 'relative', marginLeft: 'auto' }}>
                  <button className="chip" onClick={() => setShowOpenOrders((v) => !v)}>
                    Open Orders ({(openOrdersQuery.data ?? []).length || '…'})
                  </button>
                  {showOpenOrders && (
                    <div className="card" style={{ position: 'absolute', top: 40, right: 0, width: 260, zIndex: 10, maxHeight: 320, overflow: 'auto' }}>
                      {(openOrdersQuery.data ?? []).length === 0 && <div className="page-sub">No open orders.</div>}
                      {(openOrdersQuery.data ?? []).map((o) => (
                        <button
                          key={o.id}
                          className="alert-row"
                          style={{ width: '100%', background: 'none', border: 'none', cursor: 'pointer' }}
                          onClick={() => {
                            sessionCreatedOrderIdRef.current = null;
                            setCurrentOrderId(o.id);
                            setOrderType(o.orderType);
                            setShowOpenOrders(false);
                          }}
                        >
                          <span>
                            #{o.orderNumber}
                            {o.tableNumber ? ` · Table ${o.tableNumber}` : ` · ${o.orderType}`}{' '}
                            <span className="badge badge-gold">{o.status}</span>
                            <OnlinePaidBadge o={o} />
                          </span>
                          <span className="tabular">{formatRs(o.grandTotalAmount)}</span>
                        </button>
                      ))}
                    </div>
                  )}
                </div>
              </div>
                </>
              )}
            </div>

            <div className="cats">
              {reorder ? (
                <>
                  <span className="muted" style={{ fontSize: 12, alignSelf: 'center' }}>
                    Drag the cards into the order you want — each one is renumbered 1…{reorderList?.length ?? 0} and saved as you go.
                  </span>
                  <button className="cat-pill on" style={{ marginLeft: 'auto' }} onClick={finishReorder}>
                    Done
                  </button>
                </>
              ) : (
                <>
                  <button className={`cat-pill${categoryId === null ? ' on' : ''}`} onClick={() => setCategoryId(null)}>
                    All Items
                  </button>
                  {(categoriesQuery.data ?? []).map((c) => (
                    <button key={c.id} className={`cat-pill${categoryId === c.id ? ' on' : ''}`} onClick={() => setCategoryId(c.id)}>
                      {c.name}
                    </button>
                  ))}
                  {canReorder && (
                    <button
                      className="cat-pill"
                      style={{ marginLeft: 'auto' }}
                      onClick={startReorder}
                      title="Arrange the item cards — drag them into the order you want"
                    >
                      Reorder
                    </button>
                  )}
                </>
              )}
            </div>

            {productsQuery.isLoading ? (
              <div className="empty-state">
                <span className="spinner" /> Loading products…
              </div>
            ) : shownProducts.length === 0 ? (
              <div className="empty-state">
                {/* Any products at all means the emptiness is a search /
                    category / POS-visibility artefact — only a branch with
                    genuinely nothing in it warrants the guidance. */}
                <BranchEmptyHint
                  empty
                  hasRows={(productsQuery.data ?? []).length > 0}
                  what="items"
                  cta="Add them under Menu & Masters → Items"
                />
                {(productsQuery.data ?? []).length > 0 && 'No products match.'}
              </div>
            ) : (
              <div className="pgrid">
                {shownProducts.map((p, idx) => {
                  const qty = lineQtyByProduct.get(p.id);
                  return (
                    <button
                      key={p.id}
                      className={`pcard${dragIndex === idx ? ' pcard-dragging' : ''}`}
                      data-idx={reorder ? idx : undefined}
                      onClick={reorder ? undefined : () => addLineMutation.mutate(p)}
                      disabled={!reorder && addLineMutation.isPending}
                      onPointerDown={reorder ? (e) => onReorderPointerDown(e, idx) : undefined}
                      style={reorder ? { touchAction: 'none', cursor: 'grab' } : undefined}
                    >
                      {p.productType === 'Service' && p.isRecipe && <div className="precipe">Recipe</div>}
                      {reorder ? (
                        // the serial this card will be written as — the number
                        // being arranged, in place of the usual qty badge
                        <div className="qbadge">{idx + 1}</div>
                      ) : qty ? (
                        <div className="qbadge">{qty}</div>
                      ) : null}
                      {p.imagePath ? (
                        <ProductImage productId={p.id} imagePath={p.imagePath} className="pimg-photo" />
                      ) : (
                        <div className="pimg-photo" style={{ background: gradientFor(p.name) }} />
                      )}
                      <div className="pname">{p.name}</div>
                      <div className="pprice">Rs. {p.salePrice}</div>
                    </button>
                  );
                })}
              </div>
            )}
          </div>
          )}

          {mode === 'order' ? (
          !isMobile && (<div className="cart">
            <div className="cart-head">
              <div className="cart-title">Current Order</div>
              {order && (
                <div style={{ display: 'flex', gap: 10 }}>
                  {isTableService && !IS_CANTEEN && (
                    <>
                      <button className="btn-ghost" style={{ border: 'none', background: 'none', fontSize: 12 }} onClick={() => setPanel('split')}>
                        Split
                      </button>
                      <button className="btn-ghost" style={{ border: 'none', background: 'none', fontSize: 12 }} onClick={() => setPanel('transfer')}>
                        Move
                      </button>
                      <button className="btn-ghost" style={{ border: 'none', background: 'none', fontSize: 12 }} onClick={() => setPanel('merge')}>
                        Merge
                      </button>
                    </>
                  )}
                  <button className="btn-ghost" style={{ border: 'none', background: 'none', color: 'var(--danger)', fontSize: 12 }} disabled={!canVoidOrder} onClick={() => { setPendingCancel('order'); setCancelReason(''); }}>
                    Cancel
                  </button>
                </div>
              )}
            </div>
            <div className="cart-cust">
              {order ? `${order.lines.length} item${order.lines.length === 1 ? '' : 's'}` : 'No order started — tap a product to begin'}
            </div>
            <div className="cart-items">
              {order?.lines.map((line) => {
                const locked = isKitchenReleased(line);
                const pc = (pendingCancels ?? []).find((x) => x.lineId === line.id);
                const pendingQty = pc?.quantity ?? 0;
                const workingQty = line.quantity - pendingQty;
                const workingTotal = line.lineTotalAmount * (line.quantity > 0 ? workingQty / line.quantity : 0);
                return (
                <div className="citem" key={line.id} style={{ flexDirection: 'column', alignItems: 'stretch', opacity: pc ? 0.55 : undefined }}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                    {/* One line per ordered item — name, amount, qty — with
                        no colour swatch and no rate/qty line under the name.
                        Long names ellipsize instead of wrapping, so the row
                        stays a single line. */}
                    <div
                      className="cname"
                      style={{ flex: 1, minWidth: 0, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}
                    >
                      {line.productName}
                    </div>
                    <div className="cline tabular" style={{ textDecoration: workingQty <= 0 ? 'line-through' : undefined }}>{formatRs(workingTotal)}</div>
                    <div className="stepper">
                      <button className="step-btn" disabled={locked} onClick={() => handleStep(line.id, -1)}>
                        –
                      </button>
                      <span className="cqty">{workingQty}</span>
                      <button className="step-btn" onClick={() => handleStep(line.id, 1)}>
                        +
                      </button>
                    </div>
                    <button
                      className={`note-icon-btn${(line.note || openNoteLineId === line.id) ? ' has' : ''}`}
                      title="Add remarks"
                      onClick={() => {
                        setOpenNoteLineId(openNoteLineId === line.id ? null : line.id);
                      }}
                    >
                      {line.note ? <span className="note-dot" /> : null}✎
                    </button>
                  </div>
                  {locked && (
                    <div className="cancel-tag kds-locked-tag" style={{ fontSize: 11, marginTop: 4 }}>
                      ✓ Sent from kitchen — can't be cancelled or reduced (tap + to order another)
                    </div>
                  )}
                  {!locked && pc && (
                    <div className="cancel-tag" style={{ fontSize: 11, marginTop: 4, color: 'var(--danger)' }}>
                      {pendingQty} item{pendingQty === 1 ? '' : 's'} pending cancel — commit on Print KOT (tap + to restore)
                    </div>
                  )}
                  {openNoteLineId === line.id && (
                    <div className="line-note-pop">
                      <textarea
                        className="input"
                        rows={2}
                        placeholder="Item remarks (extra spicy, no onion…)"
                        value={lineNoteDrafts[line.id] ?? ''}
                        onChange={(e) => setLineNoteDrafts((prev) => ({ ...prev, [line.id]: e.target.value }))}
                        onBlur={() => {
                          lineNoteMutation.mutate({ lineId: line.id, note: lineNoteDrafts[line.id] ?? '' });
                          setOpenNoteLineId(null);
                        }}
                      />
                    </div>
                  )}
                  </div>
                );
              })}
            </div>

            <div className="order-total-line">
              <div className="order-total-label">Total Payable</div>
              <div className="order-total-val tabular">{formatRs(displayedPayable)}</div>
            </div>

            {/* Remarks on the current bill — optional, saved on blur (blank
                clears it). The canteen build dropped this line once; it is back
                because a credit sale needs a "what is this for" note on the
                bill, and the Sales Book now prints it in its Remarks column. */}
            {order && (
              <div className="note-block compact">
                <input
                  className="input"
                  placeholder={IS_CANTEEN ? 'Remarks (optional) — purpose of this bill / credit…' : 'Table / bill remarks…'}
                  value={orderNoteDraft}
                  onChange={(e) => setOrderNoteDraft(e.target.value)}
                  onBlur={() => noteMutation.mutate(orderNoteDraft)}
                />
              </div>
            )}

            <div className="cart-actions" style={{ paddingTop: 0 }}>
              {order && order.discountAmount > 0 && (
                <div style={{ fontSize: 11, color: 'var(--success)' }}>
                  {order.discountOfferName
                    ? `Offer applied: ${order.discountOfferName} (${formatRs(order.discountAmount)})`
                    : `Discount applied: ${formatRs(order.discountAmount)}`}
                </div>
              )}
              <div style={{ display: 'flex', gap: 10 }}>
                {/* Canteen: the cart-head already carries Cancel, and the pair
                    below is Save Bill + Cancel — no third Cancel Order. */}
                {!IS_CANTEEN && (
                  <button className="btn btn-danger" style={{ flex: 1 }} disabled={!canVoidOrder} onClick={() => { setPendingCancel('order'); setCancelReason(''); }}>
                    Cancel Order
                  </button>
                )}
                {/* Canteen: no manual Print KOT / Reprint here — Save Bill
                    punches the kitchen ticket and prints the token itself,
                    so a second path would only duplicate the slip. */}
                {isTableService && order && order.lines.length > 0 && !IS_CANTEEN && (
                  <>
                    <button
                      className="btn btn-primary"
                      style={{ flex: 1 }}
                      disabled={commitKotMutation.isPending}
                      onClick={() => {
                        // Deferred item cancellations need a reason and are
                        // only committed once the slip is punched.
                        if (pendingCancels.length > 0) {
                          setPendingCancel('kot');
                          setCancelReason('');
                        } else {
                          commitKotMutation.mutate('');
                        }
                      }}
                    >
                      {commitKotMutation.isPending ? <span className="spinner" /> : 'Print KOT'}
                    </button>
                    <button
                      className="btn btn-ghost"
                      style={{ flex: 'none' }}
                      title="Send a fresh full copy of the KOT (lost slip)"
                      disabled={reprintKotMutation.isPending}
                      onClick={async () => {
                        // Reprint from the freshest server state so a stale
                        // render can't burn a blank slip.
                        const fresh = await orderQuery.refetch();
                        if (fresh.data) openPrintPreview(false, fresh.data);
                        reprintKotMutation.mutate();
                      }}
                    >
                      {reprintKotMutation.isPending ? <span className="spinner" /> : 'Reprint'}
                    </button>
                  </>
                )}
              </div>
            </div>

            {/* Canteen: the counter settles in place. Payment methods, the
                mixed-payment switch and the Save Bill / Cancel pair all live
                inside the Current Order cart — the original build shipped them
                here, not on the separate billing screen. */}
            {IS_CANTEEN && order && order.status !== 'Paid' && (
              <>
                <div className="pay-methods">
                  {allowedModes.map((pm) => (
                    <button
                      key={pm.value}
                      className={`pm${paymentMode === pm.value ? ' on' : ''}`}
                      onClick={() => {
                        setPaymentMode(pm.value);
                        if (isCreditMode(pm.value)) setShowCust(true);
                      }}
                    >
                      {pm.label}
                    </button>
                  ))}
                  {paymentMode === 'Credit' && cust.name && (
                    <button className="pm" title="Tagged customer · tap to change" onClick={() => setShowCust(true)}>
                      {cust.name}
                    </button>
                  )}
                </div>

                {isChequeMode(paymentMode) && (
                  <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                    <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 8 }}>
                      {paymentMode === 'Pdc' ? 'Post-dated cheque details (date must be in the future)' : 'Cheque details'}
                    </div>
                    <div className="field-row" style={{ marginBottom: 8 }}>
                      <input className="input" style={{ flex: 1 }} placeholder="Bank name" value={chequeBank} onChange={(e) => setChequeBank(e.target.value)} />
                      <input className="input" style={{ flex: 1 }} placeholder="Cheque no." value={chequeNumber} onChange={(e) => setChequeNumber(e.target.value)} />
                    </div>
                    <div className="field-row">
                      <input className="input" type="date" style={{ flex: 1 }} value={chequeDate} onChange={(e) => setChequeDate(e.target.value)} />
                    </div>
                  </div>
                )}

                {isStaffCreditMode(paymentMode) && (
                  <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                    <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 8 }}>
                      Charge to employee — recovered from the next payroll run.
                    </div>
                    <select className="input" value={staffCreditEmployeeId} onChange={(e) => setStaffCreditEmployeeId(e.target.value)}>
                      <option value="">Select employee…</option>
                      {(employeesQuery.data ?? []).map((e) => (
                        <option key={e.id} value={e.id}>{e.fullName}</option>
                      ))}
                    </select>
                  </div>
                )}

                <label
                  style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--text-dim)', cursor: 'pointer', marginTop: 2 }}
                >
                  <button
                    type="button"
                    role="switch"
                    aria-checked={mixedPayment}
                    className={`switch${mixedPayment ? '' : ' off'}`}
                    onClick={() => setMixedPayment((v) => !v)}
                  />
                  Mixed payment
                </label>

                {mixedPayment && (
                  <>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginTop: 6 }}>
                      <span style={{ fontSize: 12, color: 'var(--text-faint)', minWidth: 92, whiteSpace: 'nowrap' }}>
                        Due Rs. {effectiveRemaining.toFixed(2)}
                      </span>
                      <button
                        className="step-btn"
                        style={{ fontSize: 16, width: 30, height: 30 }}
                        disabled={effectiveRemaining <= 0}
                        onClick={() => { const cur = parseFloat(payAmount) || 0; setPayAmount(String(Math.max(0, cur - 100))); }}
                      >−</button>
                      <input
                        className="input tender-input"
                        type="number"
                        min={0}
                        inputMode="decimal"
                        style={{ flex: 1, minWidth: 0, textAlign: 'center' }}
                        value={payAmount}
                        placeholder="Tender"
                        onChange={(e) => setPayAmount(e.target.value)}
                      />
                      <button
                        className="step-btn"
                        style={{ fontSize: 16, width: 30, height: 30 }}
                        disabled={effectiveRemaining <= 0}
                        onClick={() => { const cur = parseFloat(payAmount) || 0; setPayAmount(String(cur + 100)); }}
                      >+</button>
                    </div>
                    <div style={{ display: 'flex', gap: 6, marginTop: 6 }}>
                      <button
                        className="btn btn-ghost"
                        style={{ flex: 1 }}
                        disabled={effectiveRemaining <= 0}
                        onClick={() => setPayAmount(effectiveRemaining.toFixed(2))}
                      >
                        Balance
                      </button>
                      <button
                        className="btn btn-primary"
                        style={{ flex: 1 }}
                        disabled={addPaymentMutation.isPending}
                        onClick={() => {
                          const remaining = effectiveRemaining;
                          const mode = paymentMode;
                          const amount = parseFloat(payAmount);
                          if (!Number.isFinite(amount) || amount <= 0) {
                            setBanner({ kind: 'error', text: 'Enter a valid tender amount.' });
                            return;
                          }
                          if (mode !== 'Cash' && amount > remaining) {
                            setBanner({ kind: 'error', text: `Amount exceeds remaining balance of Rs. ${remaining.toFixed(2)}.` });
                            return;
                          }
                          if (isChequeMode(mode) && (!chequeBank.trim() || !chequeNumber.trim() || !chequeDate)) {
                            setBanner({ kind: 'error', text: 'Complete bank name, cheque number and cheque date.' });
                            return;
                          }
                          if (isStaffCreditMode(mode) && !staffCreditEmployeeId) {
                            setBanner({ kind: 'error', text: 'A staff credit payment must be charged to an employee.' });
                            return;
                          }
                          if (isCreditMode(mode) && !cust.id) {
                            setBanner({ kind: 'error', text: 'A credit payment must be charged to a customer.' });
                            return;
                          }
                          addPaymentMutation.mutate({ amount, paymentMode: mode });
                        }}
                      >
                        {addPaymentMutation.isPending ? <span className="spinner" /> : '+ Add'}
                      </button>
                    </div>
                  </>
                )}
              </>
            )}

            {IS_CANTEEN && order && (
              <div style={{ display: 'flex', gap: 10, marginTop: 8 }}>
                {order.status !== 'Paid' ? (
                  <>
                    <button
                      className="btn btn-primary"
                      style={{ flex: 2 }}
                      disabled={closeBillMutation.isPending || order.lines.length === 0}
                      onClick={() => {
                        const mode = paymentMode;
                        if (isChequeMode(mode) && (!chequeBank.trim() || !chequeNumber.trim() || !chequeDate)) {
                          setBanner({ kind: 'error', text: 'Complete bank name, cheque number and cheque date.' });
                          return;
                        }
                        if (isStaffCreditMode(mode) && !staffCreditEmployeeId) {
                          setBanner({ kind: 'error', text: 'A staff credit payment must be charged to an employee.' });
                          return;
                        }
                        if (isCreditMode(mode) && !cust.id) {
                          setBanner({ kind: 'error', text: 'A credit payment must be charged to a customer.' });
                          return;
                        }
                        // Tender the balance with the selected method first, then
                        // close — unless Mixed payment is on, which means the
                        // operator is taking this in parts on purpose.
                        const remaining = effectiveRemaining;
                        if (remaining > 0) {
                          if (mixedPayment) {
                            setBanner({
                              kind: 'error',
                              text: `Rs. ${remaining.toFixed(2)} still due — add it as another payment, or turn Mixed payment off to charge the rest with ${paymentModeLabel(mode)}.`,
                            });
                            return;
                          }
                          addPaymentMutation.mutate(
                            { amount: remaining, paymentMode: mode },
                            { onSuccess: () => saveBill() },
                          );
                          return;
                        }
                        saveBill();
                      }}
                    >
                      {closeBillMutation.isPending ? <span className="spinner" /> : 'Save Bill'}
                    </button>
                    <button
                      className="btn btn-danger"
                      style={{ flex: 1 }}
                      disabled={!canVoidOrder}
                      onClick={() => { setPendingCancel('order'); setCancelReason(''); }}
                    >
                      Cancel
                    </button>
                  </>
                ) : (
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1 }}
                    onClick={async () => {
                      try {
                        await printTokenSlip(order, { config: formatToConfig(formatsByType.Receipt), printers: printersQuery.data, reprint: true });
                        setBanner({ kind: 'success', text: `Token ${order.orderNumber} reprinted.` });
                      } catch (err) {
                        setBanner({ kind: 'error', text: `The token did not print — ${apiErrorMessage(err)}.` });
                      }
                    }}
                  >
                    Reprint token
                  </button>
                )}
              </div>
            )}
          </div>
          )
          ) : gate !== 'ok' ? (
          <div style={{ flex: 1, display: 'flex', alignItems: 'flex-start', justifyContent: 'center', padding: 24 }}>
            <SessionGateCard
              state={gate}
              terminal={gateTerminal}
              openedBy={gateSummary?.cashierName}
              onOpenSession={() => setShowOpenSession(true)}
              onDayEnd={() => setShowDayEnd(true)}
            />
          </div>
          ) : (
          <>
          <div className="bill-panel">
            <div className="bill-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <div className="seg">
                  {allowedBillTypes.map((t) => (
                    <button key={t} className={`seg-btn${billType === t ? ' on' : ''}`} onClick={() => setBillType(t)}>
                      {t === 'Vat' ? 'VAT Bill' : 'PAN Bill'}
                    </button>
                  ))}
                </div>
                {order && isTableService && (
                  <button
                    className="btn-ghost"
                    style={{ border: 'none', background: 'none', fontSize: 12, padding: 0, whiteSpace: 'nowrap' }}
                    disabled={splitMutation.isPending}
                    onClick={() => {
                      setSplitQtyByLineId({});
                      setSplitToTableId('same-table');
                      setPanel('split');
                    }}
                    title={
                      splitBlockedByPayment
                        ? 'Remove the recorded payment before splitting this bill'
                        : 'Bill only some of the items on this table'
                    }
                  >
                    Split Bill
                  </button>
                )}
              </div>
              <div className="bill-due">
                <span className="bill-due-label">Amount Due</span>
                {/* Same chip as the open-order list: the bill the cashier is
                    looking at may already have been paid on the website, and
                    "Amount Due Rs 0.00" alone never says where the money came
                    from. remaining is passed because a PAN bill's due figure
                    differs from amountRemaining. */}
                {order && <OnlinePaidBadge o={order} remaining={effectiveRemaining} />}
                <span className="bill-due-num tabular">{formatRs(effectiveRemaining)}</span>
              </div>
            </div>

            <div className="bill-body">
            <div className="bill-items">
              <div className="bill-items-head">
                <span className="bi-count tabular">{order ? billNo : ''}</span>
                <span className="bi-type">{billType === 'Vat' ? 'Tax Invoice' : 'Abbreviated Sales Invoice'}</span>
                <span className="bi-date">{`${formatDate(todayIso())} · ${formatBsDateShort(todayIso())}`}</span>
              </div>

              <div className="bill-list-wrap">
                <table className="bill-table">
                  <thead>
                    <tr>
                      <th className="c-sn">S.N.</th>
                      <th className="c-name">Item Name</th>
                      <th className="c-unit">Unit</th>
                      <th className="c-rate">Sales Rate</th>
                      <th className="c-qty">Qty</th>
                      <th className="c-total">Total</th>
                    </tr>
                  </thead>
                  <tbody>
                    {groupedLines.map((g, i) => (
                      <tr key={g.productId}>
                        <td className="c-sn">{i + 1}</td>
                        <td className="c-name">{g.productName}</td>
                        <td className="c-unit">{g.unit}</td>
                        <td className="c-rate tabular">{formatRs(g.unitPrice)}</td>
                        <td className="c-qty tabular">{g.qty}</td>
                        <td className="c-total tabular">{formatRs(g.total)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                {groupedLines.length === 0 && <div className="empty-state"><span className="muted">No items on this bill.</span></div>}
              </div>

              {order && (
                <div className="bill-summary">
                  <div className="srow">
                    <span>{billType === 'Vat' ? 'Subtotal (excl. VAT)' : 'Subtotal'}</span>
                    <span className="tabular">{formatRs(billType === 'Vat' && vatSummary ? vatSummary.base : order.subTotalAmount)}</span>
                  </div>
                  <div className="srow">
                    <span>
                      Discount{' '}
                      {order.discountAmount > 0 ? (
                        <a onClick={() => clearDiscountMutation.mutate()} style={{ cursor: 'pointer', fontSize: 11 }}>(clear)</a>
                      ) : (
                        <a onClick={() => setShowDisc(true)} style={{ cursor: 'pointer', fontSize: 11 }}>(+ add)</a>
                      )}
                    </span>
                    <span className="tabular" style={{ color: 'var(--success)' }}>{order.discountAmount > 0 ? `– ${formatRs(order.discountAmount)}` : formatRs(0)}</span>
                  </div>
                  {billType === 'Vat' ? (
                    <div className="srow"><span>VAT ({vatRate}%)</span><span className="tabular">{formatRs(vatSummary?.vat ?? 0)}</span></div>
                  ) : (
                    <div className="srow"><span>VAT</span><span className="tabular">{formatRs(billType === 'Pan' ? 0 : order.vatAmount)}</span></div>
                  )}
                  {order.roundOffAmount !== 0 && (
                    <div className="srow"><span>Round Off</span><span className="tabular">{formatRs(billType === 'Pan' ? 0 : order.roundOffAmount)}</span></div>
                  )}
                  <div className="srow total"><span>Total Payable</span><span className="val tabular">{formatRs(billType === 'Pan' ? (panTotal ?? order.grandTotalAmount) : billType === 'Vat' && vatSummary ? vatSummary.net : order.grandTotalAmount)}</span></div>
                  {order.amountPaid > 0 && (
                    <div className="srow"><span>Paid / Remaining</span><span className="tabular">{formatRs(order.amountPaid)} / {formatRs(effectiveRemaining)}</span></div>
                  )}
                </div>
              )}
            </div>

            <div className="bill-side">

            {!order ? (
              <div className="empty-state" style={{ flex: 1 }}>
                <span className="muted">No open order for this table.</span>
              </div>
            ) : (
              <>
                {cust.name.trim() && (
                  <div className="card tagged-cust" style={{ padding: 12, marginBottom: 6, position: 'relative' }}>
                    <div style={{ display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', gap: 8 }}>
                      <div>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap' }}>
                          <span style={{ fontSize: 12.5, fontWeight: 600 }}>{cust.name}</span>
                          {cust.isMember && cust.grade && (
                            <span className={`grade-badge ${cust.grade.toLowerCase()}`}>{cust.grade}</span>
                          )}
                        </div>
                        {(cust.phone || cust.pan) && (
                          <div className="muted" style={{ fontSize: 11, marginTop: 2 }}>
                            {[cust.phone, cust.pan].filter(Boolean).join(' · ')}
                          </div>
                        )}
                        {cust.isMember ? (
                          <div style={{ fontSize: 12, marginTop: 4 }}>
                            <span style={{ color: 'var(--gold-bright-text)', fontWeight: 600 }}>{cust.loyaltyPoints}</span>
                            <span className="muted"> balance{order && loyaltyScheme ? ` · +${pointsForAmount(loyaltyScheme, cust.grade, order.subTotalAmount - order.discountAmount)} on this bill` : ''}</span>
                          </div>
                        ) : (
                          <div className="muted" style={{ fontSize: 10.5, marginTop: 4 }}>Customer — no points earned</div>
                        )}
                      </div>
                      <button className="btn-ghost" style={{ border: 'none', background: 'none', color: 'var(--text-faint)', fontSize: 14, lineHeight: 1, padding: '2px 4px' }} onClick={() => setCust({ id: '', name: '', address: '', phone: '', pan: '', isMember: false, grade: null, loyaltyPoints: 0 })} title="Clear customer">✕</button>
                    </div>
                  </div>
                )}
                {(order.payments.length > 0) && (
                  <div className="split-list">
                    {order.payments.map((p) => (
                      <div className="split-row" key={p.id}>
                        <span className="split-mode">{paymentModeLabel(p.paymentMode)}</span>
                        {p.employeeId ? (
                          <span className="muted" style={{ fontSize: 11 }}>{(employeesQuery.data ?? []).find((e) => e.id === p.employeeId)?.fullName ?? p.employeeId}</span>
                        ) : null}
                        {isChequeMode(p.paymentMode) && p.chequeNumber && (
                          <span className="muted" style={{ fontSize: 11 }}>{p.chequeBankName} · #{p.chequeNumber} · {p.chequeDate ?? ''}</span>
                        )}
                        <span className="tabular">{formatRs(p.amount)}</span>
                        <button
                          className="btn-ghost"
                          style={{ border: 'none', background: 'none', color: 'var(--danger)', fontSize: 14, lineHeight: 1, padding: '2px 6px' }}
                          title="Remove this payment"
                          disabled={removePaymentMutation.isPending}
                          onClick={() => removePaymentMutation.mutate(p.id)}
                        >
                          ✕
                        </button>
                      </div>
                    ))}
                  </div>
                )}

                {effectiveRemaining >= 0 && (
                  <>
                    <div className="pay-methods">
                      {allowedModes.map((pm) => (
                        <button
                          key={pm.value}
                          className={`pm${paymentMode === pm.value ? ' on' : ''}`}
                          onClick={() => {
                            setPaymentMode(pm.value);
                            // Canteen: choosing Credit opens the customer-tagging
                            // dialog immediately — the original build did this so
                            // the bill never reaches Save Bill untagged.
                            if (IS_CANTEEN && isCreditMode(pm.value)) setShowCust(true);
                          }}
                        >
                          {pm.label}
                        </button>
                      ))}
                    </div>

                    <div className="cart-actions">
                      {/* Canteen: the tender controls sit behind a Mixed payment
                          switch, exactly as the original build shipped. */}
                      {IS_CANTEEN && order && order.status !== 'Paid' && order.lines.length > 0 && (
                        <label
                          style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12, color: 'var(--text-dim)', cursor: 'pointer', marginBottom: 8 }}
                        >
                          <button
                            type="button"
                            role="switch"
                            aria-checked={mixedPayment}
                            className={`switch${mixedPayment ? '' : ' off'}`}
                            onClick={() => setMixedPayment((v) => !v)}
                          />
                          Mixed payment
                        </label>
                      )}
                      {(!IS_CANTEEN || mixedPayment) && (
                        <>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 6 }}>
                        <span style={{ fontSize: 12, color: 'var(--text-faint)', minWidth: IS_CANTEEN && mixedPayment ? 92 : 50 }}>
                          {IS_CANTEEN && mixedPayment ? `Due Rs. ${effectiveRemaining.toFixed(2)}` : 'Tender'}
                        </span>
                        <button className="step-btn" style={{ fontSize: 16, width: 30, height: 30 }}
                          disabled={!order || effectiveRemaining <= 0}
                          onClick={() => { const cur = parseFloat(payAmount) || 0; setPayAmount(String(Math.max(0, cur - 100))); }}
                        >−</button>
                        <input
                          className="input tender-input"
                          type="number"
                          min={0}
                          inputMode="decimal"
                          style={{ flex: 1, minWidth: 0, textAlign: 'center' }}
                          value={payAmount}
                          placeholder="0.00"
                          onChange={(e) => setPayAmount(e.target.value)}
                        />
                        <button className="step-btn" style={{ fontSize: 16, width: 30, height: 30 }}
                          disabled={!order || effectiveRemaining <= 0}
                          onClick={() => { const cur = parseFloat(payAmount) || 0; setPayAmount(String(cur + 100)); }}
                        >+</button>
                      </div>
                      <div style={{ display: 'flex', gap: 6 }}>
                        <button
                          className="btn btn-ghost"
                          style={{ flex: 1 }}
                          disabled={!order || effectiveRemaining <= 0}
                          onClick={() => setPayAmount(effectiveRemaining.toFixed(2))}
                        >
                          Balance
                        </button>
                        <button
                          className="btn btn-primary"
                          style={{ flex: 1 }}
                          disabled={addPaymentMutation.isPending}
                          onClick={() => {
                            const remaining = effectiveRemaining;
                            const mode = paymentMode;
                            const isCash = mode === 'Cash';
                            const amount = parseFloat(payAmount);
                            if (!Number.isFinite(amount) || amount <= 0) {
                              setBanner({ kind: 'error', text: 'Enter a valid tender amount.' });
                              return;
                            }
                            // Digital/cheque tenders may never exceed the remaining
                            // balance — only cash can be over-tendered (change back).
                            if (!isCash && amount > remaining) {
                              setBanner({ kind: 'error', text: `Amount exceeds remaining balance of Rs. ${remaining.toFixed(2)}.` });
                              return;
                            }
                            if (isChequeMode(mode)) {
                              if (!chequeBank.trim() || !chequeNumber.trim() || !chequeDate) {
                                setBanner({ kind: 'error', text: 'Complete bank name, cheque number and cheque date.' });
                                return;
                              }
                            }
                            if (isStaffCreditMode(mode) && !staffCreditEmployeeId) {
                              setBanner({ kind: 'error', text: 'A staff credit payment must be charged to an employee.' });
                              return;
                            }
                            if (isCreditMode(mode) && !cust.id) {
                              setBanner({ kind: 'error', text: 'A credit payment must be charged to a customer.' });
                              return;
                            }
                            addPaymentMutation.mutate({ amount, paymentMode: mode });
                          }}
                        >
                          {addPaymentMutation.isPending ? <span className="spinner" /> : '+ Add'}
                        </button>
                      </div>
                        </>
                      )}

                      {isChequeMode(paymentMode) && (
                        <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                          <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 8 }}>
                            {paymentMode === 'Pdc' ? 'Post-dated cheque details (date must be in the future)' : 'Cheque details'}
                          </div>
                          <div className="field-row" style={{ marginBottom: 8 }}>
                            <input className="input" style={{ flex: 1 }} placeholder="Bank name" value={chequeBank} onChange={(e) => setChequeBank(e.target.value)} />
                            <input className="input" style={{ flex: 1 }} placeholder="Cheque no." value={chequeNumber} onChange={(e) => setChequeNumber(e.target.value)} />
                          </div>
                          <div className="field-row">
                            <input className="input" type="date" style={{ flex: 1 }} value={chequeDate} onChange={(e) => setChequeDate(e.target.value)} />
                          </div>
                        </div>
                      )}

                      {isStaffCreditMode(paymentMode) && (
                        <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                          <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 8 }}>
                            Charge to employee — recovered from the next payroll run.
                          </div>
                          <select className="input" value={staffCreditEmployeeId} onChange={(e) => setStaffCreditEmployeeId(e.target.value)}>
                            <option value="">Select employee…</option>
                            {(employeesQuery.data ?? []).map((e) => (
                              <option key={e.id} value={e.id}>
                                {e.fullName}
                              </option>
                            ))}
                          </select>
                        </div>
                      )}

                      {isRoomChargeMode(paymentMode) && (
                        <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                          <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 8 }}>
                            Charge to room — lands on the guest&apos;s folio and is collected at check-out.
                          </div>
                          <select className="input" value={roomStayId} onChange={(e) => setRoomStayId(e.target.value)}>
                            <option value="">Select in-house room…</option>
                            {(inHouseStaysQuery.data ?? []).map((s) => (
                              <option key={s.id} value={s.id}>
                                {s.roomNumber} · {s.guestName}
                              </option>
                            ))}
                          </select>
                          {inHouseStaysQuery.isFetching ? (
                            <div style={{ fontSize: 11, color: 'var(--text-faint)', marginTop: 6 }}>Loading in-house rooms…</div>
                          ) : (inHouseStaysQuery.data ?? []).length === 0 ? (
                            <div style={{ fontSize: 11, color: 'var(--text-faint)', marginTop: 6 }}>
                              No guest is checked in — only an in-house room can take a charge.
                            </div>
                          ) : null}
                        </div>
                      )}

                      {isCreditMode(paymentMode) && (
                        <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                          <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 8 }}>
                            Charge to customer — posts as a receivable in Debtors &amp; Creditors.
                          </div>
                          {cust.id ? (
                            <div className="field-row">
                              <input className="input" readOnly value={cust.name} />
                              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setCust({ id: '', name: '', address: '', phone: '', pan: '', isMember: false, grade: null, loyaltyPoints: 0 })} aria-label="Clear customer">✕</button>
                            </div>
                          ) : (
                            <>
                              <select
                                className="input"
                                value=""
                                onChange={(e) => {
                                  if (!e.target.value) return;
                                  const p = (customersQuery.data ?? []).find((x: PartyDto) => x.id === e.target.value);
                                  if (p) setCust({ id: p.id, name: p.name, phone: p.phone ?? '', address: p.address ?? '', pan: p.vatOrPanNumber ?? '', isMember: p.isMember, grade: p.grade as MemberGrade | null, loyaltyPoints: p.loyaltyPoints });
                                }}
                              >
                                <option value="">Select customer…</option>
                                {(customersQuery.data ?? []).map((p: PartyDto) => (
                                  <option key={p.id} value={p.id}>{p.name}</option>
                                ))}
                              </select>
                              <div className="field-row" style={{ marginTop: 8 }}>
                                <button className="btn-ghost" style={{ flex: 1 }} onClick={() => setShowCust(true)}>… or add new customer</button>
                              </div>
                            </>
                          )}
                        </div>
                      )}

                      {fonepayQrOn && (
                        <div className="card" style={{ padding: 12, marginBottom: 6 }}>
                          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                            <span style={{ fontSize: 11.5, color: 'var(--text-faint)' }}>
                              Fonepay QR — customer scans, you get paid on the spot
                            </span>
                            <button className="btn btn-ghost" style={{ fontSize: 12, padding: '4px 10px' }} disabled={qrBusy} onClick={showFonepayQr}>
                              {qrBusy ? <span className="spinner" /> : qrCode ? 'Refresh' : 'Show QR'}
                            </button>
                          </div>

                          {qrError && (
                            <div style={{ fontSize: 12, color: 'var(--danger)', marginBottom: 8 }}>
                              {qrError}
                            </div>
                          )}

                          {qrCode && (
                            <div style={{ fontSize: 12, color: qrPaid ? 'var(--success)' : qrScanned ? 'var(--accent, #B54708)' : 'var(--text-faint)', fontWeight: qrPaid || qrScanned ? 600 : 400 }}>
                              {qrPaid
                                ? (qrAutoFailed
                                    ? 'Payment received ✓ — press + Add to record it on the bill.'
                                    : 'Payment received ✓ — saving the bill…')
                                : qrScanned
                                  ? 'Customer scanned ✓ — waiting for payment…'
                                  : 'Standee QR is on screen — waiting for the customer to scan…'}
                            </div>
                          )}
                        </div>
                      )}

                      {lastChange !== null && (
                        <div className="change-banner">Change due: <b>Rs. {lastChange.toFixed(2)}</b></div>
                      )}

                      <div className="bill-action-row">
                        {canPrintBills && (
                          <button
                            className="btn btn-ghost"
                            disabled={order.lines.length === 0}
                            onClick={async () => {
                              // Every estimate carries a FRESH scan-to-pay QR minted
                              // for the bill's outstanding amount — the customer
                              // settles later off the paper. If the payment plugin
                              // cannot mint one (no merchant config etc.) the
                              // estimate still prints; the banner says why.
                              let estimateQr: string | null = null;
                              let qrFailed = false;
                              if (effectiveRemaining > 0) {
                                try {
                                  const created = await generateFonepayQr({ amount: effectiveRemaining });
                                  estimateQr = created.qrPayload;
                                } catch {
                                  qrFailed = true;
                                }
                              }
                              try {
                                await printInvoice(order, { billType, billNo, customer: cust, estimate: true, vatRate: billType === 'Pan' ? 0 : vatRate / 100, printers: printersQuery.data, ...billPrintOptions(profileQuery.data, formatsByType), paymentLabel: paymentSummary(order.payments), terminal: order.terminalName ?? null, cashier: session?.fullName, qrPayload: estimateQr });
                                if (qrFailed) setBanner({ kind: 'error', text: 'Estimate printed WITHOUT a QR — a fresh one could not be generated (check Fonepay dynamic-QR settings).' });
                              } catch (err) {
                                setBanner({ kind: 'error', text: `Estimate did not print — ${apiErrorMessage(err)}.` });
                              }
                            }}
                          >
                            Estimate Print
                          </button>
                        )}
                        {effectiveRemaining <= 0 && (
                          <button
                            className="btn btn-ghost"
                            style={{ color: 'var(--success)' }}
                            disabled={closeBillMutation.isPending}
                            onClick={() => saveBill()}
                          >
                            {closeBillMutation.isPending ? <span className="spinner" /> : 'Save Bill'}
                          </button>
                        )}
                        {IS_CANTEEN && order.status === 'Paid' && order.lines.length > 0 && (
                          <button
                            className="btn btn-primary"
                            style={{ flex: 1 }}
                            title="Print another copy of this customer's token"
                            onClick={async () => {
                              try {
                                await printTokenSlip(order, { config: formatToConfig(formatsByType.Receipt), printers: printersQuery.data, reprint: true });
                                setBanner({ kind: 'success', text: `Token ${order.orderNumber} reprinted.` });
                              } catch (err) {
                                setBanner({ kind: 'error', text: `The token did not print — ${apiErrorMessage(err)}.` });
                              }
                            }}
                          >
                            Reprint token
                          </button>
                        )}
                      </div>
                    </div>
                  </>
                )}
            </>
            )}
              </div>
              </div>
          </div>
          {/* The canteen build already rendered it at the top of POS — do not
              render it a second time here. Billing mode has no top slot. */}
          {(!IS_CANTEEN || mode !== 'order') && renderActionsPanel()}
          </>
          )}
        </div>
        )}
      </div>

      {showSalesReturn && (
        <ReturnBillPicker
          onClose={() => setShowSalesReturn(false)}
          onPick={(bill) => navigate(`/pos/returns/${bill.orderId}`)}
        />
      )}

      {/* Fonepay standee QR — full-screen modal replica of the printed counter standee */}
      {qrCode && (
        <div
          style={{ position: 'fixed', left: 0, right: 0, top: 0, bottom: 0, zIndex: 4000, background: 'rgba(12,18,28,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', padding: 16 }}
          onClick={closeFonepayQr}
        >
          <div
            onClick={(e) => e.stopPropagation()}
            style={{ width: 408, maxWidth: '96vw', maxHeight: '94vh', overflowY: 'auto', background: '#fff', borderRadius: 18, padding: '18px 24px 16px', boxShadow: '0 26px 80px rgba(0,0,0,0.45)', textAlign: 'center', position: 'relative' }}
          >
            <button
              onClick={closeFonepayQr}
              title="Close"
              style={{ position: 'absolute', top: 10, right: 12, border: 'none', background: 'transparent', fontSize: 24, lineHeight: 1, color: '#98A2B3', cursor: 'pointer' }}
            >
              ×
            </button>

            <span style={{ display: 'inline-block', background: '#E31B23', color: '#fff', fontWeight: 800, fontSize: 13, letterSpacing: 2, padding: '7px 24px', borderRadius: 9 }}>
              WE ACCEPT
            </span>

            <div style={{ marginTop: 10 }}>
              <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7, fontWeight: 800, fontSize: 27, lineHeight: 1 }}>
                <span style={{ background: '#E31B23', color: '#fff', borderRadius: 9, padding: '6px 13px', display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                  fone
                  <svg width="17" height="17" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                    <path d="M4.5 9.5a11.5 11.5 0 0 1 15 0" stroke="#fff" strokeWidth="2.6" strokeLinecap="round" />
                    <path d="M8 13.4a7 7 0 0 1 8 0" stroke="#fff" strokeWidth="2.6" strokeLinecap="round" />
                    <circle cx="12" cy="17.6" r="1.9" fill="#fff" />
                  </svg>
                </span>
                <span style={{ color: '#101828' }}>pay</span>
              </span>
            </div>
            <div style={{ fontSize: 12.5, color: '#667085', marginTop: 4, whiteSpace: 'nowrap' }}>नेपाल राष्ट्र बैंकबाट अनुमतिप्राप्त</div>

            <div style={{ position: 'relative', display: 'inline-block', marginTop: 10 }}>
              <img src={qrCode.image} alt="Fonepay payment QR" width={310} height={310} style={{ display: 'block', borderRadius: 10, background: '#fff' }} />
              <span style={{ position: 'absolute', left: '50%', top: '50%', transform: 'translate(-50%, -50%)', width: 56, height: 56, background: '#fff', borderRadius: 13, boxShadow: '0 0 0 5px #fff', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                <svg width="34" height="34" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                  <path d="M4.5 9.5a11.5 11.5 0 0 1 15 0" stroke="#E31B23" strokeWidth="2.8" strokeLinecap="round" />
                  <path d="M8 13.4a7 7 0 0 1 8 0" stroke="#E31B23" strokeWidth="2.8" strokeLinecap="round" />
                  <circle cx="12" cy="17.6" r="2" fill="#E31B23" />
                </svg>
              </span>
            </div>

            <div style={{ marginTop: 10, fontWeight: 800, fontSize: 18, letterSpacing: 0.4, color: '#101828' }}>
              {(emvField(qrCode.payload, '59') ?? fonepayMode?.qrMerchantName ?? 'MERCHANT').toUpperCase()}
            </div>
            {fonepayMode?.qrMerchantId && (
              <div style={{ fontSize: 13.5, color: '#344054', marginTop: 2 }}>Terminal: {fonepayMode.qrMerchantId}</div>
            )}
            {emvField(qrCode.payload, '60') && (
              <div style={{ fontSize: 12.5, color: '#475467' }}>Branch: {emvField(qrCode.payload, '60')}</div>
            )}

            {/* Till controls: amount, reference and live settlement state.
                Bank/network branding is intentionally omitted — the acquiring
                bank differs per merchant and the software can't know it. */}
            <div style={{ marginTop: 10, borderTop: '1px dashed #E4E7EC', paddingTop: 10, display: 'flex', flexDirection: 'column', gap: 7, alignItems: 'center' }}>
              <div style={{ fontSize: 15, color: '#101828' }}>
                Amount: <b className="tabular">Rs. {payAmount || effectiveRemaining.toFixed(2)}</b>
              </div>
              <div style={{ fontSize: 11, color: '#98A2B3', wordBreak: 'break-all' }}>Ref: {qrCode.prn}</div>
              {qrPaid ? (
                <>
                  <div style={{ background: '#ECFDF3', border: '1px solid #ABEFC6', color: '#067647', fontWeight: 700, fontSize: 14, padding: '9px 16px', borderRadius: 10, width: '100%', boxSizing: 'border-box' }}>
                    {qrAutoFailed
                      ? <>✓ Payment received — press <b>+ Add</b> on the bill panel to record it.</>
                      : <>✓ Payment received — saving the bill…</>}
                  </div>
                  <button className="btn btn-primary" style={{ width: '100%' }} onClick={closeFonepayQr}>
                    Close
                  </button>
                </>
              ) : (
                <>
                  <div style={{ width: '100%', textAlign: 'center', fontSize: 13.5, fontWeight: qrScanned ? 700 : 400, color: qrScanned ? '#175CD3' : '#98A2B3' }}>
                    {qrScanned ? '✓ Customer has scanned the QR — waiting for payment…' : 'Waiting for the customer to scan…'}
                  </div>
                  <div style={{ display: 'flex', gap: 8, width: '100%' }}>
                    <button className="btn btn-ghost" style={{ flex: 1 }} disabled={qrBusy} onClick={showFonepayQr}>
                      {qrBusy ? <span className="spinner" /> : 'Refresh'}
                    </button>
                    <button className="btn btn-primary" style={{ flex: 1 }} onClick={closeFonepayQr}>
                      Close
                    </button>
                  </div>
                </>
              )}
            </div>
          </div>
        </div>
      )}

      {showBills && (
        <BillsPreviewModal
          onClose={() => setShowBills(false)}
          onReprint={async (orderId) => {
            try {
              const bill = await getOrder(orderId);
              const billNo = bill.billNo || bill.orderNumber;
              if (!billNo) throw new Error('This bill has no invoice number yet.');
              const count = await registerInvoicePrint(orderId);
              const copyLabel = count <= 1 ? undefined : `Copy of Invoice (${count - 1})`;
              await printInvoice(bill, {
                billType: bill.billType ?? 'Pan',
                billNo,
                customer: bill.customerName ? { name: bill.customerName } : undefined,
                vatRate: vatRate / 100,
                printers: printersQuery.data,
                ...billPrintOptions(profileQuery.data, formatsByType),
                copyLabel,
                paymentLabel: paymentSummary(bill.payments),
                terminal: bill.terminalName ?? null,
                cashier: session?.fullName,
              });
              setBanner({ kind: 'success', text: `Reprinted ${billNo}${copyLabel ? ` — ${copyLabel}` : ''} sent to the receipt printer.` });
              // Canteen: a reprinted bill must bring its token with it — the
              // kitchen works off the token, not the invoice. Marked REPRINT so
              // a duplicate slip is never mistaken for a first one.
              if (IS_CANTEEN) {
                try {
                  await printTokenSlip(bill, { config: formatToConfig(formatsByType.Receipt), printers: printersQuery.data, reprint: true });
                } catch (err) {
                  setBanner({ kind: 'error', text: `Token reprint failed — ${apiErrorMessage(err)}.` });
                }
              }
            } catch (err) {
              setBanner({ kind: 'error', text: `Reprint failed — ${apiErrorMessage(err)}.` });
            }
          }}
          onReprintCN={async (retId) => {
            try {
              const ret = await getSalesReturn(retId);
              if (!ret.creditNoteNumber) throw new Error('This credit note has no slip number yet.');
              const count = await registerCreditNotePrint(retId);
              const copyLabel = count <= 1 ? undefined : `Copy of Invoice (${count - 1})`;
              await printCreditNoteSlip(ret, { ...billPrintOptions(profileQuery.data, formatsByType), printers: printersQuery.data, cashier: session?.fullName, copyLabel });
              setBanner({ kind: 'success', text: `CN ${ret.creditNoteNumber} re-sent to the receipt printer.` });
            } catch (err) {
              setBanner({ kind: 'error', text: `CN reprint failed — ${apiErrorMessage(err)}.` });
            }
          }}
        />
      )}

      {showPayout && <PayoutEntryModal onClose={() => setShowPayout(false)} />}

      {showSessionEnd && <SessionEndModal terminalName={terminalName} onTerminalSaved={saveTerminalName} onClose={() => setShowSessionEnd(false)} />}

      {showOpenSession && <OpenSessionModal terminalName={terminalName} onTerminalChosen={(t) => saveTerminalName(t)} onClose={() => setShowOpenSession(false)} />}

      {showDayEnd && <DayEndModal onClose={() => setShowDayEnd(false)} />}

      {showCust && (
        <div className="modal-backdrop" onClick={() => setShowCust(false)}>
          <div className="card modal-card" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <b>Tag Customer / Member</b>
              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setShowCust(false)}>✕</button>
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', margin: '2px 0 10px' }}>Customer details appear on the bill.</div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: 8, marginBottom: 14 }}>
              <input className="input" placeholder="Customer / Company name" value={cust.name} onChange={(e) => setCust((c) => ({ ...c, name: e.target.value }))} />
              <div className="field-row">
                <input className="input" placeholder="Phone" value={cust.phone} onChange={(e) => setCust((c) => ({ ...c, phone: e.target.value }))} />
                <input className="input" placeholder="PAN No." value={cust.pan} onChange={(e) => setCust((c) => ({ ...c, pan: e.target.value }))} />
              </div>
              <input className="input" placeholder="Address" value={cust.address} onChange={(e) => setCust((c) => ({ ...c, address: e.target.value }))} />
              <label style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10, cursor: 'pointer' }}>
                <span>
                  <span style={{ fontSize: 12.5, fontWeight: 600 }}>Loyalty member</span>
                  <div style={{ fontSize: 11, color: 'var(--text-faint)' }}>Only members earn points on this bill.</div>
                </span>
                <button
                  type="button"
                  className={`switch${cust.isMember ? '' : ' off'}`}
                  aria-pressed={cust.isMember}
                  onClick={() => setCust((c) => ({ ...c, isMember: !c.isMember, grade: !c.isMember ? c.grade ?? 'Silver' : c.grade }))}
                />
              </label>
              {cust.isMember && (
                <div className="field-row" style={{ gap: 6, flexWrap: 'wrap' }}>
                  {MEMBER_GRADES.map((g) => (
                    <button
                      key={g}
                      type="button"
                      className={`type-seg-btn${cust.grade === g ? ' on' : ''}`}
                      onClick={() => setCust((c) => ({ ...c, grade: g }))}
                    >
                      {g}
                    </button>
                  ))}
                </div>
              )}
              <button
                className="btn btn-primary"
                disabled={!cust.name.trim() || saveCustomerMutation.isPending}
                onClick={() => saveCustomerMutation.mutate()}
              >
                {saveCustomerMutation.isPending ? <span className="spinner" /> : cust.isMember ? 'Save & Tag Member' : 'Save & Tag Customer'}
              </button>
              <button
                className="btn"
                disabled={!cust.name.trim()}
                onClick={() => setShowCust(false)}
              >
                Tag Customer
              </button>
            </div>

            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 6 }}>Existing customers</div>
            {/* flexShrink:0 — .modal-card is a flex column capped at 80vh, so
                this list was being SQUEEZED (measured 102px of its own 180px
                of content) instead of letting the card scroll to it. The list
                now keeps its full height and the modal scrolls around it —
                that is what made the customer list look "blocked by the page". */}
            <div style={{ display: 'flex', flexDirection: 'column', gap: 6, maxHeight: 220, overflow: 'auto', flexShrink: 0 }}>
              {customersQuery.data?.length ? (
                customersQuery.data.map((p: PartyDto) => (
                  <button
                    key={p.id}
                    className="btn-ghost"
                    style={{ justifyContent: 'space-between' }}
                    onClick={() => {
                      setCust({
                        id: p.id,
                        name: p.name,
                        phone: p.phone ?? '',
                        address: p.address ?? '',
                        pan: p.vatOrPanNumber ?? '',
                        isMember: p.isMember,
                        grade: p.grade as MemberGrade | null,
                        loyaltyPoints: p.loyaltyPoints,
                      });
                      setShowCust(false);
                    }}
                  >
                    <span>{p.name}</span>
                    {p.isMember && p.grade && (
                      <span className={`grade-badge ${p.grade.toLowerCase()}`} style={{ marginLeft: 6 }}>{p.grade}</span>
                    )}
                    <span className="muted" style={{ fontSize: 11 }}>{p.phone ?? ''}</span>
                  </button>
                ))
              ) : (
                <div style={{ fontSize: 12, color: 'var(--text-faint)' }}>{customersQuery.isLoading ? 'Loading…' : 'No saved customers yet.'}</div>
              )}
            </div>
          </div>
        </div>
      )}

      {/* Canteen: "Do you want to print bill?" — armed ONLY by the Save Bill
          buttons (see closeBill), so an automatic close such as the Fonepay QR
          flow still prints without stopping to ask. The close flow awaits this
          answer before printing the customer's token. The backdrop deliberately
          does NOT dismiss it: a stray click must never decide whether the
          customer gets their copy. */}
      {printPrompt && (
        <div className="modal-backdrop">
          <div className="card modal-card" style={{ width: 'min(400px, calc(100vw - 48px))' }}>
            <div className="modal-head">
              <b>Print bill?</b>
            </div>
            <div className="page-sub" style={{ margin: '4px 0 14px' }}>
              Do you want to print bill? The bill is saved either way — choosing <b>No</b> skips only the printed copy.
            </div>
            <div style={{ display: 'flex', gap: 10 }}>
              <button className="btn btn-primary" style={{ flex: 1 }} autoFocus onClick={() => { const answer = printPrompt; setPrintPrompt(null); answer?.(true); }}>
                Yes
              </button>
              <button className="btn" style={{ flex: 1 }} onClick={() => { const answer = printPrompt; setPrintPrompt(null); answer?.(false); }}>
                No
              </button>
            </div>
          </div>
        </div>
      )}

      {showDisc && (
        <div className="modal-backdrop" onClick={() => setShowDisc(false)}>
          <div className="card modal-card" onClick={(e) => e.stopPropagation()}>
            <div className="modal-head">
              <b>Apply Discount</b>
              <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setShowDisc(false)}>✕</button>
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', margin: '2px 0 12px' }}>Enter either a percentage or an amount.</div>
            <div style={{ display: 'flex', gap: 8, marginBottom: 12 }}>
              <input
                className="input"
                style={{ flex: 1 }}
                type="number"
                min={0}
                placeholder="% off"
                value={discValuePercent}
                onChange={(e) => setDiscValuePercent(e.target.value)}
              />
              <input
                className="input"
                style={{ flex: 1 }}
                type="number"
                min={0}
                placeholder="Rs. off"
                value={discValueAmount}
                onChange={(e) => setDiscValueAmount(e.target.value)}
              />
              <button
                className="btn btn-primary"
                disabled={manualDiscountMutation.isPending || (!discValuePercent && !discValueAmount)}
                onClick={() => {
                  const p = parseFloat(discValuePercent);
                  const a = parseFloat(discValueAmount);
                  if (a > 0) {
                    manualDiscountMutation.mutate({ discountType: 'Amount', value: a });
                  } else if (p > 0) {
                    manualDiscountMutation.mutate({ discountType: 'Percent', value: p });
                  }
                }}
              >
                Apply
              </button>
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', marginBottom: 6 }}>Quick % off</div>
            <div style={{ display: 'flex', gap: 6 }}>
              {[5, 10, 15, 20].map((pct) => (
                <button key={pct} className="btn-ghost" style={{ flex: 1 }} onClick={() => manualDiscountMutation.mutate({ discountType: 'Percent', value: pct })}>{pct}%</button>
              ))}
            </div>
            <div style={{ fontSize: 11.5, color: 'var(--text-faint)', margin: '12px 0 6px' }}>Active offers</div>
            {activeOffersQuery.isLoading ? (
              <div className="empty-state"><span className="spinner" /></div>
            ) : (activeOffersQuery.data?.length ?? 0) === 0 ? (
              <div style={{ fontSize: 12, color: 'var(--text-faint)' }}>No active discount offers right now.</div>
            ) : (
              <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                {(activeOffersQuery.data ?? []).filter((o) => o.availability === 'Active').map((o) => (
                  <button
                    key={o.id}
                    className="btn-ghost"
                    style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '9px 12px' }}
                    disabled={applyOfferMutation.isPending}
                    onClick={() => applyOfferMutation.mutate(o.id)}
                  >
                    <span>{o.name}</span>
                    <span className="tabular">{o.discountType === 'Percent' ? `${o.value}% off` : `Rs. ${o.value.toFixed(2)} off`}</span>
                  </button>
                ))}
              </div>
            )}
          </div>
        </div>
      )}

      {panel && (
        <div className="modal-backdrop" onClick={() => setPanel(null)}>
          <div className="card modal-card" onClick={(e) => e.stopPropagation()}>
            {panel === 'transfer' && (
              <>
                <div className="modal-head">
                  <b>Move {order?.orderNumber} to another table</b>
                  <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setPanel(null)}>
                    ×
                  </button>
                </div>
                <select
                  className="input"
                  value={transferToTableId}
                  onChange={(e) => setTransferToTableId(e.target.value)}
                  disabled={transferMutation.isPending}
                >
                  <option value="">Select a vacant table…</option>
                  {(tablesQuery.data ?? [])
                    .filter((t) => t.status === 'Vacant' && t.id !== order?.tableId)
                    .map((t) => (
                      <option key={t.id} value={t.id}>
                        {t.tableNumber} ({t.seats} seats)
                      </option>
                    ))}
                </select>
                <button
                  className="btn btn-primary btn-block"
                  disabled={!transferToTableId || transferMutation.isPending}
                  onClick={() => transferMutation.mutate(transferToTableId)}
                >
                  {transferMutation.isPending ? <span className="spinner" /> : 'Move Order'}
                </button>
              </>
            )}
            {panel === 'merge' && (
              <>
                <div className="modal-head">
                  <b>Merge another open order into {order?.orderNumber}</b>
                  <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setPanel(null)}>
                    ×
                  </button>
                </div>
                <div className="page-sub">The other order's items are added here; that order is then cancelled.</div>
                <select
                  className="input"
                  value={mergeSourceOrderId}
                  onChange={(e) => setMergeSourceOrderId(e.target.value)}
                  disabled={mergeMutation.isPending}
                >
                  <option value="">Select an order to merge in…</option>
                  {(openOrdersQuery.data ?? [])
                    .filter((o) => o.id !== order?.id && o.status === 'Open')
                    .map((o) => (
                      <option key={o.id} value={o.id}>
                        #{o.orderNumber} {o.tableNumber ? `· Table ${o.tableNumber}` : ''} — {formatRs(o.grandTotalAmount)}
                      </option>
                    ))}
                </select>
                <button
                  className="btn btn-primary btn-block"
                  disabled={!mergeSourceOrderId || mergeMutation.isPending}
                  onClick={() => mergeMutation.mutate(mergeSourceOrderId)}
                >
                  {mergeMutation.isPending ? <span className="spinner" /> : 'Merge Orders'}
                </button>
              </>
            )}
            {panel === 'split' && (
              <>
                <div className="modal-head">
                  <b>{mode === 'billing' ? 'Split this bill' : 'Split items into a new order'}</b>
                  <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setPanel(null)}>
                    ×
                  </button>
                </div>
                <div className="page-sub">
                  {mode === 'billing'
                    ? `Pick the items to bill separately from ${order?.orderNumber}. The rest stays on this table and can be billed later.`
                    : `Select the items to move out of ${order?.orderNumber}.`}
                </div>
                {splitBlockedByPayment && (
                  <div className="error-text" style={{ marginBottom: 10 }}>
                    This bill already has a payment recorded. Remove it before splitting.
                  </div>
                )}
                <div className="split-lines">
                  {order?.lines.map((line) => {
                    const splitQty = splitQtyByLineId[line.id] ?? 0;
                    // A kitchen-released line can't be moved off this bill — the
                    // food has already left the pass. Show it, don't offer it.
                    const locked = isKitchenReleased(line);
                    return (
                      <label className="split-line" key={line.id} style={locked ? { opacity: 0.55 } : undefined}>
                        <input
                          type="checkbox"
                          disabled={locked || splitBlockedByPayment}
                          checked={splitQty > 0}
                          onChange={(e) =>
                            setSplitQtyByLineId((prev) =>
                              e.target.checked
                                ? { ...prev, [line.id]: line.quantity }
                                : Object.fromEntries(Object.entries(prev).filter(([id]) => id !== line.id)),
                            )
                          }
                        />
                        <span style={{ flex: 1 }}>
                          {line.productName} × {line.quantity}
                          {locked && <span className="page-sub" style={{ display: 'block' }}>Released by the kitchen — can't be split</span>}
                        </span>
                        <span className="split-qty">
                          <button
                            type="button"
                            className="btn-ghost"
                            disabled={locked || splitQty <= 1}
                            onClick={() => setSplitQtyByLineId((prev) => ({ ...prev, [line.id]: Math.max(1, splitQty - 1) }))}
                          >
                            −
                          </button>
                          <span className="tabular qty-stepper-value">{splitQty > 0 ? splitQty : '—'}</span>
                          <button
                            type="button"
                            className="btn-ghost"
                            disabled={locked || splitQty >= line.quantity}
                            onClick={() => setSplitQtyByLineId((prev) => ({ ...prev, [line.id]: Math.min(line.quantity, splitQty + 1) }))}
                          >
                            +
                          </button>
                        </span>
                        <span className="tabular">{formatRs(line.lineTotalAmount)}</span>
                      </label>
                    );
                  })}
                </div>
                <div className="page-sub" style={{ margin: '8px 0' }}>
                  Splitting to bill:{' '}
                  <b className="tabular">
                    {formatRs(
                      order?.lines.reduce(
                        (sum, line) => sum + (splitQtyByLineId[line.id] ?? 0) * line.unitPrice,
                        0,
                      ) ?? 0,
                    )}
                  </b>
                </div>
                {mode !== 'billing' && (
                <select className="input" value={splitToTableId} onChange={(e) => setSplitToTableId(e.target.value)} disabled={splitMutation.isPending}>
                  <option value="">Select a vacant table…</option>
                  <option value="same-table">Same table</option>
                  {(tablesQuery.data ?? [])
                    .filter((t) => t.status === 'Vacant' && t.id !== order?.tableId)
                    .map((t) => (
                      <option key={t.id} value={t.id}>
                        {t.tableNumber} ({t.seats} seats)
                      </option>
                    ))}
                </select>
                )}
                {splitSelectsEverything && (
                  <div className="error-text" style={{ marginTop: 8 }}>
                    Everything is selected — there would be nothing left on {order?.orderNumber}.
                  </div>
                )}
                <button
                  className="btn btn-primary btn-block"
                  disabled={
                    (mode !== 'billing' && !splitToTableId) ||
                    Object.values(splitQtyByLineId).filter((q) => q > 0).length === 0 ||
                    splitSelectsEverything ||
                    splitBlockedByPayment ||
                    splitMutation.isPending
                  }
                  onClick={() => splitMutation.mutate()}
                >
                  {splitMutation.isPending ? (
                    <span className="spinner" />
                  ) : mode === 'billing' ? (
                    'Split & bill these items'
                  ) : (
                    'Split into new order'
                  )}
                </button>
              </>
            )}
          </div>
        </div>
      )}

      {pendingCancel && (
        <Modal
          title={pendingCancel === 'order' ? 'Cancel this order?' : 'Cancel these items?'}
          onClose={() => { setPendingCancel(null); setCancelReason(''); }}
          width={400}
        >
          <div className="stack">
            {pendingCancel === 'order' ? (
              <p className="muted" style={{ margin: 0 }}>The whole bill will be voided and the table freed. A reason is required.</p>
            ) : (
              <>
                <p className="muted" style={{ margin: 0 }}>
                  {pendingCancels.reduce((s, p) => s + p.quantity, 0)} unit{pendingCancels.reduce((s, p) => s + p.quantity, 0) === 1 ? '' : 's'} will be cancelled, printed on the KOT with this reason, and only then removed:
                </p>
                <ul className="muted" style={{ margin: 0, paddingLeft: 18 }}>
                  {pendingCancels.map((p) => (
                    <li key={p.lineId}>
                      {p.productName}
                      {p.quantity > 1 ? ` × ${p.quantity}` : ''}
                    </li>
                  ))}
                </ul>
              </>
            )}
            <textarea
              ref={reasonRef}
              className="input"
              rows={3}
              autoFocus
              placeholder="Type the reason…"
              value={cancelReason}
              onChange={(e) => setCancelReason(e.target.value)}
            />
            <div className="form-foot">
              <button className="btn btn-ghost" onClick={() => { setPendingCancel(null); setCancelReason(''); }}>
                {pendingCancel === 'kot' ? 'Cancel print' : 'Back'}
              </button>
              <button
                className="btn btn-danger"
                disabled={!cancelReason.trim() || cancelMutation.isPending || commitKotMutation.isPending}
                onClick={() => {
                  if (pendingCancel === 'order' && order) cancelMutation.mutate({ reason: cancelReason.trim() });
                  if (pendingCancel === 'kot') commitKotMutation.mutate(cancelReason.trim());
                }}
              >
                {cancelMutation.isPending || commitKotMutation.isPending ? <span className="spinner" /> : pendingCancel === 'kot' ? 'Confirm & Print' : 'Confirm'}
              </button>
            </div>
          </div>
        </Modal>
      )}
    </AppShell>
  );
}