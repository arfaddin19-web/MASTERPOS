import type { OrderDto, OrderPaymentDto, PrinterDto } from '../api/types';
import { sendPrintJob } from '../api/print';
import { type PrintCompanyInfo, type PrintReceiptConfig } from './printFormat';
import { formatBsDateShort } from './nepaliDate';
import { paymentModeLabel } from './paymentModes';
import { rupeesToWords } from './format';

export type { PrintCompanyInfo, PrintReceiptConfig };

// 80mm thermal paper: ~72mm printable = 576 dots @ 203 DPI. At the standard
// 12x24 dot font with the inter-char gap that gives a 42-44 char line. We
// target 44 characters (the safe common width) and express it in `ch` units
// so the browser renders exactly 44 monospace cells per line regardless of
// DPI / print scale.
export const WIDTH = 44;

/** Picks the Windows printer a document should go to from the Settings → Printers
 *  config. A BAR KOT slide always asks for the printer bound to the Bar station,
 *  a KITCHEN KOT the Kitchen one; receipts use the Receipt binding. Falls back
 *  to another enabled printer of the same type, then to null (the OS default
 *  printer) when nothing is configured — never silently drops a slip.
 *  Exported so the Settings → Printers preview routes its Test Print exactly
 *  like production. */
export function resolveWindowsPrinter(printers: PrinterDto[] | undefined, kind: 'Receipt' | 'Kot', station?: string): string | null {
  if (!printers || printers.length === 0) return null;
  const bound = printers.filter((p) => p.isEnabled && p.printerType === kind && !!p.connectionInfo?.trim());
  if (kind === 'Kot' && station) {
    const exact = bound.find((p) => p.station === station);
    if (exact) return exact.connectionInfo!.trim();
  }
  return bound[0]?.connectionInfo?.trim() ?? null;
}

function esc(s: string): string {
  return s
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

// ESC/POS emphasis (bold) on/off. These control bytes ride inside the slip
// text and EsccPos.Compose's Latin-1 encoding maps them straight through to
// the raw byte stream, so a printer-visible run can be highlighted anywhere
// in a slip — used for the table number on KOTs.
const BOLD_ON = '\x1bE\x01';
const BOLD_OFF = '\x1bE\x00';
function bold(s: string): string {
  return BOLD_ON + s + BOLD_OFF;
}

// The slip builders escape text for HTML display (the popup preview path). The
// direct-to-printer path wants the REAL characters — strip the entities back so
// "&amp;" never prints literally on the slip.
function deEsc(s: string): string {
  return s
    .replace(/&quot;/g, '"')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&amp;/g, '&');
}

function padBoth(s: string, n: number): string {
  if (s.length >= n) return s;
  const left = Math.floor((n - s.length) / 2);
  return ' '.repeat(left) + s + ' '.repeat(n - s.length - left);
}

function center(s: string, n: number = WIDTH): string {
  return padBoth(s, n);
}

// Right-pads a segment so two-column header fields (Order|Table, Date|BS,
// Time|Guests) line up on the same pipe / right column for every row.
function padTo(s: string, n: number): string {
  return s.length < n ? s + ' '.repeat(n - s.length) : s;
}

// Wraps a logical line to a max width, returning physical lines. Handles long
// item names / notes without ever exceeding the printable column width.
function wrap(text: string, width: number): string[] {
  const words = text.split(' ');
  const out: string[] = [];
  let cur = '';
  for (const w of words) {
    if (w.length > width) {
      if (cur) { out.push(cur); cur = ''; }
      for (let i = 0; i < w.length; i += width) out.push(w.slice(i, i + width));
      continue;
    }
    const cand = cur ? `${cur} ${w}` : w;
    if (cand.length <= width) cur = cand;
    else { out.push(cur); cur = w; }
  }
  if (cur) out.push(cur);
  return out.length ? out : [''];
}

/** Units of an item removed from the order as part of this KOT push — printed
 *  on the slip (and matched against the line's quantity so partially-cancelled
 *  lines show their surviving count) so the kitchen knows to stop making them. */
export interface KotCancellation {
  lineId: string;
  productName: string;
  quantity: number;
  kotStation?: string | null;
  reason: string;
}

/** One ready-to-print slip for a single station. `text` is the exact plain-text
 *  slip (de-escaped real characters) that would be POSTed to /api/print and
 *  composed into ESC/POS by the API — the preview renders this identical text. */
export interface KotReceiptRecord {
  station: string;
  text: string;
}

/** Builds the Kitchen/Bar KOT slips the POS would print — pure, no I/O. The
 *  PrintService sends exactly this text; the Settings → Printers preview
 *  renders exactly this text, so what you see is what the XP-T80Q gets. */
export function buildKotReceipts(
  order: OrderDto,
  punchedBy?: string | null,
  pendingOnly = false,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null },
  cancellations: KotCancellation[] = [],
): KotReceiptRecord[] {
  const stations = Array.from(new Set(order.lines.map((l) => l.kotStation).filter(Boolean))) as string[];
  if (stations.length === 0) return [];

  const now = new Date();
  const dateStr = now.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
  const timeStr = now.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });

  // Kitchen/bar slip header is deliberately minimal: the company name sits
  // inside the same rule frame as the STATION title — the frame opens above
  // the company name and closes below "KITCHEN KOT" / "BAR KOT". No address /
  // phone / VAT / PAN on the kitchen ticket — a KOT is a make-the-order
  // notice, not a tax document (that belongs on the bill).
  const headerLines: string[] = [];
  if (opts?.company?.name) {
    headerLines.push('='.repeat(WIDTH), center(esc(opts.company.name.replace(/\.+$/, ''))));
  }

  const bsDate = formatBsDateShort(now.toISOString());

  const allRecs = stations.map((station) => {
    const out: string[] = [];
    if (headerLines.length) {
      out.push(...headerLines, center(station === 'Bar' ? 'BAR KOT' : 'KITCHEN KOT'), '='.repeat(WIDTH));
    } else {
      out.push('='.repeat(WIDTH), center(station === 'Bar' ? 'BAR KOT' : 'KITCHEN KOT'), '='.repeat(WIDTH));
    }
    out.push(`${padTo(`Order  : ${esc(order.orderNumber)}`, 22)} | ${order.tableNumber ? bold(`Table  : ${esc(order.tableNumber)}`) : `Type   : ${esc(order.orderType)}`}`);
    out.push(`${padTo(`Date   : ${dateStr}`, 22)} | BS Date: ${bsDate}`);
    out.push(`${padTo(`Time   : ${timeStr}`, 22)} | Guests : ${order.guestCount != null ? String(order.guestCount) : '-'}`);
    if (punchedBy) out.push(...wrap(`Punched: ${esc(punchedBy)}`, WIDTH));
    if (order.note) out.push(...wrap(`Note   : ${esc(order.note)}`, WIDTH));
    out.push('-'.repeat(WIDTH));

    let hasItems = false;
    for (const l of order.lines) {
      if (l.kotStation !== station || l.quantity <= 0) continue;
      // When punching new KOT (pendingOnly), only items not yet sent to the
      // kitchen/bar print — matches the backend's PrintKotAsync. A reprint
      // (pendingOnly=false) shows the full ticket.
      if (pendingOnly && l.kotStatus !== 'Pending') continue;
      // A partially-cancelled line no longer needs its cancelled units made —
      // print only what survives, so the kitchen sees "2 x Chowmein" next to
      // the "*** CANCELLED 1 x Chowmein ***" block on the same slip.
      const cancelQty = cancellations.reduce((s, c) => (c.lineId === l.id ? s + Number(c.quantity) : s), 0);
      const qty = Number(l.quantity) - cancelQty;
      if (qty <= 0) continue;
      hasItems = true;
      // item NAME on the left, then dashes, then the qty + unit of measure on
      // the right: "Chicken Burger ------------------- 2 pcs". Long names wrap
      // with continuation lines hanging under the name column.
      const unitTxt = l.unitName ? ` ${l.unitName}` : '';
      const rightCol = `${qty}${unitTxt}`.trim();
      const leftCol = Math.max(10, WIDTH - rightCol.length - 3);
      const nameRows = wrap(esc(l.productName), leftCol);
      nameRows.forEach((r, i) => {
        out.push(i === nameRows.length - 1
          ? `${r} ${'-'.repeat(Math.max(2, WIDTH - r.length - rightCol.length - 2))} ${rightCol}`
          : r);
      });
      if (l.note) {
        out.push(...wrap(`Remarks: (${esc(l.note)})`, WIDTH - 3), '');
      }
    }

    const stationCancels = cancellations.filter((c) => c.kotStation === station);
    if (stationCancels.length > 0) {
      hasItems = true;
      out.push('*'.repeat(WIDTH), center('*** CANCELLED ***'), '*'.repeat(WIDTH));
      for (const c of stationCancels) {
        const nameRows = wrap(`${Number(c.quantity)} x ${esc(c.productName)}`, WIDTH - 3);
        nameRows.forEach((r, i) => {
          out.push(i === 0 ? r : '   ' + r);
        });
        if (c.reason) {
          out.push(...wrap(`Reason : (${esc(c.reason)})`, WIDTH - 3), '');
        }
      }
    }

    // The slip ends at the closing hairline. Nothing trails after it — on a
    // fixed-height label printer the trailing rows would overflow past the
    // label edge and print as a stale gap ABOVE the next ticket, and there is
    // no printer-side guarantee that buzzer bytes stay invisible. The audible
    // KOT alert is raised server-side (system beep on the host PC), so no
    // control bytes ride in the slip text at all.
    out.push('-'.repeat(WIDTH));
    if (opts?.config?.footer?.trim()) out.push(...wrap(esc(opts.config.footer.trim()), WIDTH));
    // A slip with a header but zero item lines burns paper for nothing — drop
    // the station entirely so a stale/empty punch never prints blank.
    return hasItems ? { station, text: deEsc(out.filter((r) => r.length > 0).join('\n')) } : null;
  }).filter((r): r is KotReceiptRecord => !!r);

  // Nothing to send anywhere — the backend PrintKotAsync raises the same "Nothing
  // new to send" error, so we must not touch the printer at all.
  return allRecs;
}

/** Sends each station's KOT slip as its own raw job — the production print
 *  path. One job per station slip is a separate cut of thermal paper on THAT
 *  station's printer (Settings → Printers), falling back to the OS default.
 *  The backend validates the printer and enqueues; only a missing printer /
 *  unreachable API rejects here, which the caller surfaces. */
export async function printKotReceipts(
  order: OrderDto,
  punchedBy?: string | null,
  pendingOnly = false,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null; printers?: PrinterDto[] },
  cancellations: KotCancellation[] = [],
): Promise<{ sent: number } | null> {
  const allRecs = buildKotReceipts(order, punchedBy, pendingOnly, opts, cancellations);
  if (allRecs.length === 0) return null;

  for (const rec of allRecs) {
    await sendPrintJob({ printer: resolveWindowsPrinter(opts?.printers, 'Kot', rec.station) ?? undefined, text: rec.text, cut: true });
  }
  return { sent: allRecs.length };
}

export interface InvoiceCustomer {
  name?: string;
  address?: string;
  phone?: string;
  pan?: string;
}

export interface PrintInvoiceOptions {
  billType: 'Pan' | 'Vat';
  billNo: string;
  customer?: InvoiceCustomer | null;
  estimate?: boolean;
  company?: PrintCompanyInfo;
  receipt?: PrintReceiptConfig;
  vatRate?: number;
  printers?: PrinterDto[];
  /** Copy label stamped on the slip — unset for the first print, then
   *  "Copy of Invoice (1)"/"(2)"/… for each reprint. Never set on
   *  estimates. */
  copyLabel?: string;
  /** Payment method line printed in the bill header — e.g. "Cash",
   *  "Fonepay", "eSewa + Cash". Optional: when omitted the slip has no
   *  payment line. */
  paymentLabel?: string;
  /** POS terminal/register name, printed as "Terminal: <name> (<time>)". */
  terminal?: string | null;
  /** Cashier (logged-in operator) printed as "Cashier : <name>". */
  cashier?: string | null;
  /** Payment-QR payload (Fonepay dynamic pay URL and the like) rasterised at
   *  the foot of an ESTIMATE slip — the customer takes the unpaid estimate
   *  away and scans the QR to settle later. Never set on paid invoices (a
   *  receipt is printed after payment, so a payment QR there is pointless). */
  qrPayload?: string | null;
}

/** Human-readable payment modes for the invoice "Payment :" line, from the
 *  order's recorded payments. A single mode prints as itself (e.g. "eSewa");
 *  two or more modes just print "Mixed" instead of listing them all. */
export function paymentSummary(payments: OrderPaymentDto[] | undefined | null): string | undefined {
  if (!payments || payments.length === 0) return undefined;
  const modes = Array.from(new Set(payments.map((p) => paymentModeLabel(p.paymentMode || '')).filter(Boolean)));
  if (modes.length === 0) return undefined;
  return modes.length === 1 ? modes[0] : 'Mixed';
}

/** Plain figures for the bill grid / totals — no "Rs." prefix, and the decimals
 *  are dropped when the value is a whole number (e.g. 250 not 250.00). */
function money(n: number): string {
  const v = Math.round((n || 0) * 100) / 100;
  return Number.isInteger(v) ? String(v) : v.toFixed(2);
}

export const VAT_RATE = 0.13;

/** VAT bill: rates are inclusive of VAT at the company's rate. Back-calculate
 *  the VAT-exclusive subtotal, then VAT is that base × rate, net = base + vat. */
export function vatSplit(order: OrderDto, vatRate: number = VAT_RATE): { base: number; vat: number } {
  let subtotal = 0;
  for (const l of order.lines) subtotal += l.lineTotalAmount;
  const divisor = 1 + vatRate;
  const base = subtotal / divisor;
  return { base, vat: base * vatRate };
}

// 80mm tax invoice / abbreviated sales invoice (PAN or VAT). Same thermal
// pipeline as the KOT (44-char line). `estimate` prints a non-official
// ESTIMATE which omits the serial bill number and the tax stamp.
export interface BuiltInvoice {
  /** The slip exactly as the thermal printer receives it (real characters,
   *  control bytes stripped-out ESC/POS emphasis markers decoded).
   *  For an A4-configured receipt this is the 96-column layout. */
  text: string;
  /** VAT counter copy — same body, "INVOICE" heading. Undefined for PAN /
   *  estimate slips where there is only one counterpart. */
  altText?: string;
  /** The heading line ("TAX INVOICE" / "ABBREVIATED SALES INVOICE" /
   *  "ESTIMATE BILL") for preview labelling. */
  header: string;
  /** Column width used (44 thermal, 96 A4). */
  width: number;
}

/** Builds the invoice/estimate slip — pure, no I/O and no printing. The
 *  PrintService sends exactly this text; the Settings → Printers preview
 *  renders exactly this text, so what you see is what the XP-T80Q gets. */
export function buildInvoice(order: OrderDto, opts: PrintInvoiceOptions): BuiltInvoice {
  const now = new Date();
  const dateStr = now.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
  const timeStr = now.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });

  const out: string[] = [];
  const fmt = opts.receipt?.format ?? 'Thermal';
  const wide = fmt === 'A4' ? 96 : WIDTH;
  const cfg = opts.receipt ?? {};
  const vatMode = !opts.estimate && opts.billType === 'Vat';
  const vatRate = opts.vatRate ?? VAT_RATE;
  const divisor = vatMode ? 1 + vatRate : 1;
  const bsDate = formatBsDateShort(now.toISOString()).replace(/\s*BS$/, '');

  let header = 'ESTIMATE BILL';
  if (!opts.estimate) {
    // A reprint never re-announces a fresh document: an SI reprint keeps the
    // plain "ABBREVIATED SALES INVOICE" heading, a TI reprint is the counter
    // "INVOICE" copy — the tax-gilt TAX INVOICE heading is issued once, at
    // save. "Copy of Invoice (n)" stamps below the reprint heading.
    if (opts.copyLabel) {
      header = opts.billType === 'Vat' ? 'INVOICE' : 'ABBREVIATED SALES INVOICE';
    } else {
      header = opts.billType === 'Vat' ? 'TAX INVOICE' : 'ABBREVIATED SALES INVOICE';
    }
  }

  // ---- Centered company block: name / address / tax no / phone ----
  const c = opts.company;
  if (c && c.name) {
    out.push(center(esc(c.name), wide));
    if (cfg.showAddress !== false && c.address) for (const l of wrap(esc(c.address), wide)) out.push(center(l, wide));
    if (vatMode) {
      if (cfg.showVat !== false && c.vatRegistrationNumber) out.push(center(esc(`VAT No: ${c.vatRegistrationNumber}`), wide));
    } else {
      // A PAN-typed bill (abbreviated sales invoice) still carries the company's
      // VAT registration when the firm is VAT-registered — the PAN No line alone
      // used to come through with no VAT No, which broke the header. Print both.
      if (cfg.showVat !== false && c.vatRegistrationNumber) out.push(center(esc(`VAT No: ${c.vatRegistrationNumber}`), wide));
      if (cfg.showPan !== false && c.panNumber) out.push(center(esc(`PAN No: ${c.panNumber}`), wide));
    }
    if (cfg.showPhone !== false && c.phone) out.push(center(esc(`Phn No. : ${c.phone}`), wide));
    out.push('-'.repeat(wide));
  }

  // ---- Title (centered) + copy stamp / estimate note ----
  out.push(center(esc(header), wide));
  if (opts.estimate) out.push(center('This is not a valid bill.', wide));
  else if (opts.copyLabel) out.push(center(esc(opts.copyLabel), wide));
  out.push('-'.repeat(wide));

  // ---- Bill header fields: Bill No, Date, Table|Payment, then customer ----
  if (!opts.estimate) out.push(...wrap(`Bill No : ${esc(opts.billNo)}`, wide));
  // The "|" column is pinned so the Date and Table lines line up.
  const HDR_COL = 22;
  out.push(...wrap(`${`Date    : ${dateStr}`.padEnd(HDR_COL)} | BS: ${bsDate}`, wide));

  const payLabel = opts.paymentLabel ? esc(opts.paymentLabel) : '';
  if (order.tableNumber) {
    const tleft = `Table   : ${esc(order.tableNumber)}`.padEnd(HDR_COL);
    out.push(...wrap(payLabel ? `${tleft} | Payment: ${payLabel}` : tleft.trimEnd(), wide));
  } else if (payLabel) {
    out.push(...wrap(`Payment : ${payLabel}`, wide));
  }

  const cust = opts.customer;
  if (cust && (cust.name || cust.address || cust.phone || cust.pan)) {
    out.push('-'.repeat(wide));
    if (cust.name) out.push(...wrap(`Customer: ${esc(cust.name)}`, wide));
    if (cust.phone) out.push(...wrap(`Phone   : ${esc(cust.phone)}`, wide));
    if (cust.address) out.push(...wrap(`Address : ${esc(cust.address)}`, wide));
    if (cust.pan) out.push(...wrap(`PAN No  : ${esc(cust.pan)}`, wide));
  }

  out.push('-'.repeat(wide));
  const hd = (left: string, right: string, lw: number) =>
    `${left.padEnd(lw, ' ')}${right.padStart(wide - lw, ' ')}`;

  // IRD-style line items — S.N | Item | Qty | Rate | Amount. No "Rs." prefix and
  // whole values drop their decimals, so the figures stay compact. On thermal the
  // item name gets 17 character cells and the numeric block (Qty + Rate) sits one
  // space closer to the amount side (an extra separator before QTY); A4 keeps its
  // scaled columns. Column widths plus the separators add up to the line width.
  const COL_SN = 3;
  const COL_QTY = 3;
  const thermalRows = wide === WIDTH;
  const COL_RATE = thermalRows ? 8 : 9;
  const COL_AMT = thermalRows ? 8 : 10;
  const COL_NAME = thermalRows ? 17 : wide - COL_SN - COL_QTY - COL_RATE - COL_AMT - 4;
  const GAP_QTY = thermalRows ? 2 : 1;
  const itemHeader =
    'SN'.padEnd(COL_SN, ' ') + ' ' + 'ITEM'.padEnd(COL_NAME, ' ') + ' '.repeat(GAP_QTY) +
    'QTY'.padStart(COL_QTY, ' ') + ' ' + 'RATE'.padStart(COL_RATE, ' ') + ' ' +
    'AMOUNT'.padStart(COL_AMT, ' ');
  out.push(itemHeader);
  out.push(
    '-'.repeat(COL_SN) + ' ' + '-'.repeat(COL_NAME) + ' '.repeat(GAP_QTY) + '-'.repeat(COL_QTY) + ' ' +
    '-'.repeat(COL_RATE) + ' ' + '-'.repeat(COL_AMT),
  );

  let sn = 1;
  const grouped = new Map<string, { name: string; qty: number; rate: number; total: number; base: number }>();
  for (const l of order.lines) {
    const key = l.productId;
    const g = grouped.get(key) ?? { name: l.productName, qty: 0, rate: l.unitPrice, total: 0, base: 0 };
    g.qty += l.quantity;
    g.total += l.lineTotalAmount;
    g.base += l.lineTotalAmount / divisor;
    grouped.set(key, g);
  }
  for (const [, g] of grouped) {
    const rate = vatMode ? g.rate / divisor : g.rate;
    const total = vatMode ? g.base : g.total;
    // Item name wraps within the name column; continuation lines indent under it.
    const nameRows = wrap(esc(g.name), COL_NAME);
    const nameCell = nameRows[0].slice(0, COL_NAME).padEnd(COL_NAME, ' ');
    const qtyCell = String(g.qty).padStart(COL_QTY, ' ');
    const rateCell = money(rate).padStart(COL_RATE, ' ');
    const amtCell = money(total).padStart(COL_AMT, ' ');
    out.push(
      String(sn).padEnd(COL_SN, ' ') + ' ' + nameCell + ' '.repeat(GAP_QTY) + qtyCell + ' ' + rateCell + ' ' + amtCell,
    );
    for (let i = 1; i < nameRows.length; i++) {
      out.push(' '.repeat(COL_SN) + ' ' + nameRows[i].slice(0, COL_NAME).padEnd(COL_NAME, ' ') + ' '.repeat(GAP_QTY + COL_QTY + 1 + COL_RATE + 1 + COL_AMT));
    }
    sn += 1;
  }

  out.push('-'.repeat(wide));

  // ---- Totals ----
  let subtotal = 0;
  let taxableGross = 0;
  let nonTaxGross = 0;
  for (const l of order.lines) {
    subtotal += l.lineTotalAmount;
    if (l.isVatApplicable !== false) taxableGross += l.lineTotalAmount;
    else nonTaxGross += l.lineTotalAmount;
  }
  const discount = order.discountAmount || 0;
  const vat = order.vatAmount || 0;
  const roundOff = order.roundOffAmount || 0;
  const net = order.grandTotalAmount || 0;

  if (vatMode) {
    const grossAfterDisc = Math.max(subtotal - discount, 0);
    const ratio = subtotal > 0 ? grossAfterDisc / subtotal : 0;
    const nonTaxable = nonTaxGross * ratio;
    const vatShown = vat || ((taxableGross * ratio) / divisor) * vatRate;
    const taxableBase = net - roundOff - nonTaxable - vatShown;
    out.push(hd('Gross Amount:', money(subtotal), 30));
    out.push(hd('Discount:', money(discount), 30));
    out.push(hd('Taxable:', money(taxableBase), 30));
    out.push(hd('Non-taxable:', money(nonTaxable), 30));
    out.push(hd('Vat:', money(vatShown), 30));
    if (roundOff !== 0) out.push(hd('Round Off:', money(roundOff), 30));
    out.push('-'.repeat(wide));
    out.push(hd('Net Amount:', money(net), 30));
  } else {
    out.push(hd('Gross Amount:', money(subtotal), 30));
    out.push(hd('Discount:', money(discount), 30));
    if (roundOff !== 0) out.push(hd('Round Off:', money(roundOff), 30));
    out.push('-'.repeat(wide));
    out.push(hd('Net Amount:', money(net), 30));
  }

  // ---- Amount in words, thank-you, terminal/cashier, brand ----
  out.push('-'.repeat(wide));
  out.push(...wrap(`Rupees ${rupeesToWords(net)} Only`, wide));
  out.push('-'.repeat(wide));
  const thanks = opts.receipt?.footer?.trim() || 'Thank You — Please Visit Again';
  for (const l of wrap(thanks, wide)) out.push(center(l, wide));
  out.push('-'.repeat(wide));
  if (opts.terminal) {
    out.push(...wrap(`Terminal: ${esc(opts.terminal)}${timeStr ? ` (${timeStr})` : ''}`, wide));
  } else if (timeStr) {
    out.push(`Time : ${timeStr}`);
  }
  if (opts.cashier) out.push(...wrap(`Cashier : ${esc(opts.cashier)}`, wide));
  out.push(' ');
  const brand = 'POWERED BY MPOS';
  const brandLeft = Math.max(Math.floor((wide - brand.length) / 2), 0);
  out.push('-'.repeat(brandLeft) + brand + '-'.repeat(Math.max(wide - brandLeft - brand.length, 0)));

  const clean = (rows: string[]) => rows.filter((r) => r.length > 0).join('\n');

  // A VAT bill prints TWO counterparts that differ only in the heading — on
  // first print: the customer's TAX INVOICE + the counter's INVOICE copy.
  // A reprint is the single TAX-INVOICE-heading customer copy only (the
  // counter "INVOICE" copy exists solely on the original print). Build both
  // from the same body so the preview can show each cut as it will print.
  let altText: string | undefined;
  if (vatMode && !opts.copyLabel) {
    const alt = out.slice();
    const headIdx = alt.indexOf(center(esc(header), wide));
    if (headIdx >= 0) alt[headIdx] = center('INVOICE', wide);
    altText = deEsc(clean(alt));
  }

  return { text: deEsc(clean(out)), altText, header, width: wide };
}

/** Thermal invoice goes straight to the receipt printer (Settings → Printers,
 *  else OS default) as a raw ESC/POS job. A VAT close prints TWO counterparts
 *  on that printer: the customer's TAX INVOICE and the counter's INVOICE copy
 *  (identical body, only the heading differs) — each enqueued as its own cut
 *  slip. PAN bills and estimates stay single-copy. A4 is the paper-invoice
 *  format (full-width columns, laser layouts) — that one STILL goes through
 *  the browser dialog, because a raw text dump isn't a real A4 layout; the
 *  company prints that on a normal printer on demand. */
export async function printInvoice(order: OrderDto, opts: PrintInvoiceOptions): Promise<void> {
  const built = buildInvoice(order, opts);
  const fmt = opts.receipt?.format ?? 'Thermal';

  if (fmt !== 'A4') {
    const printer = resolveWindowsPrinter(opts.printers, 'Receipt') ?? undefined;
    const jobTexts = [built.text];
    if (built.altText) jobTexts.push(built.altText);
    for (const t of jobTexts) {
      await sendPrintJob({ printer, text: t, cut: true, qrPayload: opts.qrPayload ?? null });
    }
    return;
  }

  const pre = `<pre class="ric">${esc(built.text)}</pre>`;
  const pageCss = '@page { size: A4; margin: 10mm; }\n  .ric { font-size: 9.3px; width: 96ch; line-height: 1.3; }';
  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>${opts.estimate ? 'Estimate' : built.header} — ${esc(opts.billNo)}</title>
<style>
  ${pageCss}
  * { margin: 0; padding: 0; box-sizing: border-box; }
  html, body { background: #fff; margin: 0; padding: 0; }
  .ric {
    font-family: 'Courier New', 'Lucida Console', monospace;
    line-height: 1.3;
    color: #000;
    white-space: pre;
    margin: 0 auto;
    padding: 0;
    overflow: hidden;
  }
</style>
</head>
<body>${pre}</body>
</html>`;

  const bw = window.open('', '_blank', fmt === 'A4' ? 'width=820,height=900' : 'width=420,height=640');
  if (!bw) return;
  bw.document.open();
  bw.document.write(html);
  bw.document.close();
  const done = () => {
    bw.focus();
    bw.print();
    setTimeout(() => bw.close(), 400);
  };
  if (bw.document.readyState === 'complete') done();
  else bw.addEventListener('load', done);
}

/** CANCELLED slip — printed when a whole order (or table bill) is cancelled
 *  from the POS. It is a kitchen/bar notice, NOT a customer bill: one slip per
 *  station the order touched, so the team knows the food/drinks are no longer
 *  wanted. Same layout family as the regular KOT/BOT — identical rule frame,
 *  header rows and line-item rendering — so a cancel ticket is instantly
 *  recognisable next to the make-order one; the only difference is the
 *  CANCELLED banner, the reason and the items being listed at full quantity.
 *  Returns ready-to-send slips (pure — no I/O). */
export function buildCancelledSlip(
  order: OrderDto,
  reason: string,
  punchedBy?: string | null,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null },
): KotReceiptRecord[] {
  const stations = Array.from(new Set(order.lines.map((l) => l.kotStation).filter(Boolean))) as string[];
  if (stations.length === 0) return [];

  const now = new Date();
  const dateStr = now.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
  const timeStr = now.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
  const bsDate = formatBsDateShort(now.toISOString());

  const headerLines: string[] = [];
  if (opts?.company?.name) {
    headerLines.push('='.repeat(WIDTH), center(esc(opts.company.name.replace(/\.+$/, ''))));
  }

  const allRecs = stations.map((station) => {
    const items = order.lines.filter((l) => l.kotStation === station && l.quantity > 0);
    if (items.length === 0) return null;

    const out: string[] = [];
    if (headerLines.length) {
      out.push(...headerLines, center(station === 'Bar' ? 'BAR KOT' : 'KITCHEN KOT'), '='.repeat(WIDTH));
    } else {
      out.push('='.repeat(WIDTH), center(station === 'Bar' ? 'BAR KOT' : 'KITCHEN KOT'), '='.repeat(WIDTH));
    }
    out.push(`${padTo(`Order  : ${esc(order.orderNumber)}`, 22)} | ${order.tableNumber ? bold(`Table  : ${esc(order.tableNumber)}`) : `Type   : ${esc(order.orderType)}`}`);
    out.push(`${padTo(`Date   : ${dateStr}`, 22)} | BS Date: ${bsDate}`);
    out.push(`${padTo(`Time   : ${timeStr}`, 22)} | Guests : ${order.guestCount != null ? String(order.guestCount) : '-'}`);
    if (punchedBy) out.push(...wrap(`Punched: ${esc(punchedBy)}`, WIDTH));
    if (order.note) out.push(...wrap(`Note   : ${esc(order.note)}`, WIDTH));
    out.push('*'.repeat(WIDTH));
    out.push(center('*** CANCELLED ***'));
    out.push(center('ORDER CANCELLED'));
    out.push('*'.repeat(WIDTH));
    if (reason) out.push(...wrap(`Reason : ${esc(reason)}`, WIDTH));
    out.push('-'.repeat(WIDTH));

    for (const l of items) {
      const unitTxt = l.unitName ? ` ${l.unitName}` : '';
      const rightCol = `${Number(l.quantity)}${unitTxt}`.trim();
      const leftCol = Math.max(10, WIDTH - rightCol.length - 3);
      const nameRows = wrap(esc(l.productName), leftCol);
      nameRows.forEach((r, i) => {
        out.push(i === nameRows.length - 1
          ? `${r} ${'-'.repeat(Math.max(2, WIDTH - r.length - rightCol.length - 2))} ${rightCol}`
          : r);
      });
      if (l.note) {
        out.push(...wrap(`Remarks: (${esc(l.note)})`, WIDTH - 3), '');
      }
    }

    out.push('-'.repeat(WIDTH));
    if (opts?.config?.footer?.trim()) out.push(...wrap(esc(opts.config.footer.trim()), WIDTH));
    return { station, text: deEsc(out.filter((r) => r.length > 0).join('\n')) };
  }).filter((r): r is KotReceiptRecord => !!r);

  return allRecs;
}

/** Sends each station's cancelled slip — the production print path. */
export async function printCancelledSlip(
  order: OrderDto,
  reason: string,
  punchedBy?: string | null,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null; printers?: PrinterDto[] },
): Promise<void> {
  const allRecs = buildCancelledSlip(order, reason, punchedBy, opts);
  if (allRecs.length === 0) return;
  for (const rec of allRecs) {
    await sendPrintJob({ printer: resolveWindowsPrinter(opts?.printers, 'Kot', rec.station) ?? undefined, text: rec.text, cut: true });
  }
}

/** Builds a diagnostic 44-column self-test slip for the XP-T80Q: ruler,
 *  alignment check, bold test and cut. Use it via the Settings → Printers
 *  preview "Test Print" button so the same /api/print pipeline delivers it. */
export function buildPrinterSelfTest(label?: string): string {
  const out: string[] = [];
  out.push('='.repeat(WIDTH));
  out.push(center(label || 'XP-T80Q SELF-TEST'));
  out.push('='.repeat(WIDTH));
  out.push('0123456789'.repeat(4) + '0123');
  out.push('12345678901234567890123456789012345678901234');
  out.push('--------------------------------------------');
  out.push(center('BOLD TEXT TEST'));
  out.push(center(BOLD_ON + 'BOLD TEXT TEST' + BOLD_OFF));
  out.push(center('ALIGNMENT'));
  out.push('LEFT ALIGNED '.padEnd(WIDTH, '.'));
  out.push(center('CENTER ALIGNED'));
  out.push('RIGHT ALIGNED'.padStart(WIDTH, '.'));
  out.push('-'.repeat(WIDTH));
  out.push('BOTTOM LINE');
  return out.filter((r) => r.length > 0).join('\n');
}
