import type { OrderDto, PrinterDto } from '../api/types';
import { sendPrintJob } from '../api/print';
import type { PrintReceiptConfig } from './printFormat';
import { resolveWindowsPrinter } from './printKot';

// Same 80mm thermal geometry as the KOT/bill slips — 44 monospace cells per
// line, expressed in `ch` so the browser renders exactly 44 cells per row
// regardless of DPI / print scale.
const WIDTH = 44;

/**
 * Banner printed at the head of every canteen token, in place of the company
 * name from Settings → Business Profile. The counter trades under this name
 * regardless of the registered entity on the profile (which still carries the
 * demo company row), so the token must never fall back to it.
 */
export const CANTEEN_TOKEN_HEADER = 'Seto Line Cafeteria';

// ESC/POS emphasis (bold) on/off. These control bytes ride inside the slip
// text and the API's Latin-1 encoding maps them straight to the raw byte
// stream, so a wrapped run prints visibly bold.
const BOLD_ON = '\x1bE\x01';
const BOLD_OFF = '\x1bE\x00';

function center(s: string, n: number = WIDTH): string {
  const text = s.length > n ? s.slice(0, n) : s;
  const left = Math.floor((n - text.length) / 2);
  return ' '.repeat(left) + text + ' '.repeat(n - text.length - left);
}

/** Wraps a logical line to a max width, returning physical lines — long item
 *  names never exceed the printable column width. */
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

/** `TOTAL                      310.00` — label left, amount flush right. */
function rightAlign(label: string, value: string): string {
  const room = WIDTH - value.length;
  return (label.length >= room ? label.slice(0, room) : label + ' '.repeat(room - label.length)) + value;
}

/** `2 x Chicken Chowmein ---- Plate ---- 150.00` — name left, the unit
 *  bracketed between two dash runs, amount flush right; long names wrap with
 *  continuation lines under the name column and the unit + amount stay on the
 *  last row. A line whose product carries no unit falls back to the original
 *  name-dashes-amount shape. */
function itemLine(name: string, unit: string | null | undefined, value: string): string[] {
  const u = (unit ?? '').trim();
  // What the name may occupy: everything else is reserved for the unit, the
  // amount, and the dashes that bracket the unit.
  const reserved = value.length + (u ? u.length + 6 : 3);
  const rows = wrap(name, Math.max(12, WIDTH - reserved));
  const i = rows.length - 1;
  const last = rows[i];
  const dashes = (n: number) => '-'.repeat(Math.max(0, n));

  if (!u) {
    rows[i] = `${last} ${dashes(WIDTH - last.length - value.length - 2)} ${value}`;
    return rows;
  }

  // `last <run> unit <run> value`. Four spaces are accounted for (one either
  // side of each run), so the unit always ends up centred between the fills and
  // the amount stays flush to the right edge — never wider than WIDTH, or the
  // printer wraps the row and the token reads as two lines.
  const gap = WIDTH - last.length - u.length - value.length - 4;
  if (gap < 4) {
    // Too narrow for two runs (long name + long unit): keep the unit beside
    // the amount with a single fill instead of overflowing the paper.
    rows[i] = `${last} ${dashes(Math.max(2, WIDTH - last.length - u.length - value.length - 3))} ${u} ${value}`;
    return rows;
  }
  const a = Math.floor(gap / 2);
  rows[i] = `${last} ${dashes(a)} ${u} ${dashes(gap - a)} ${value}`;
  return rows;
}

/** `ORD-1042` → `Token: 1042`. Falls back to the raw number when it carries
 *  no serial prefix, so a future numbering change still prints something. */
function tokenLabel(orderNumber: string): string {
  const seq = orderNumber.includes('-') ? orderNumber.slice(orderNumber.lastIndexOf('-') + 1) : orderNumber;
  return `Token: ${seq}`;
}

/** Builds the customer-facing canteen token — pure, no I/O. The printer gets
 *  exactly this text; a null return means the order has nothing to tokenise
 *  (no positive-quantity lines), so nothing is sent and no blank slip burns. */
export function buildTokenSlip(order: OrderDto, opts?: { config?: PrintReceiptConfig | null; reprint?: boolean }): string | null {
  const lines = order.lines.filter((l) => Number(l.quantity) > 0);
  if (lines.length === 0) return null;

  const now = new Date();
  const dateStr = now.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
  const timeStr = now.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });

  const out: string[] = [];
  out.push('='.repeat(WIDTH));
  out.push(center(CANTEEN_TOKEN_HEADER));
  // A reprint is marked on the title line itself rather than as an extra row:
  // the label height is already tuned to the line, and a duplicate slip has to
  // be obvious to the kitchen without risking a second page.
  out.push(center(opts?.reprint ? 'CANTEEN TOKEN - REPRINT' : 'CANTEEN TOKEN'));
  out.push('='.repeat(WIDTH));
  // Token number, date and time share a single pipe-separated row — one line
  // instead of the three rows they used to occupy.
  out.push(center(`${tokenLabel(order.orderNumber)} | ${dateStr} | ${timeStr}`));
  out.push('-'.repeat(WIDTH));

  for (const l of lines) {
    out.push(...itemLine(`${Number(l.quantity)} x ${l.productName}`, l.unitName, Number(l.lineTotalAmount).toFixed(2)));
  }

  out.push('-'.repeat(WIDTH));
  // TOTAL and its amount are emphasised; the rows beneath are not.
  out.push(BOLD_ON + rightAlign('TOTAL', Number(order.grandTotalAmount).toFixed(2)) + BOLD_OFF);
  if (Number(order.discountAmount) > 0) out.push(rightAlign('DISCOUNT', `-${Number(order.discountAmount).toFixed(2)}`));
  if (Number(order.vatAmount) > 0) out.push(rightAlign('VAT', Number(order.vatAmount).toFixed(2)));
  // No PAID line: the token is issued AFTER settlement, so restating the
  // tendered amount only duplicates what the counter just took.
  if (Number(order.changeAmount) > 0) out.push(rightAlign('CHANGE', Number(order.changeAmount).toFixed(2)));

  // Closing rule only. The "SHOW THIS TOKEN AT THE KITCHEN" row and its two
  // framing rules are gone — those three rows were what spilled onto a second
  // page on a fixed-height label.
  out.push('='.repeat(WIDTH));

  const footer = opts?.config?.footer?.trim();
  if (footer) out.push(...wrap(footer, WIDTH));

  return out.filter((r) => r.length > 0).join('\n');
}

/** Sends the token to the receipt printer (Settings → Printers, else the OS
 *  default) as one raw cut job — the production print path. Rejects only on a
 *  missing/unreachable printer, which the caller surfaces so a token that
 *  never printed is never silently swallowed. */
export async function printTokenSlip(
  order: OrderDto,
  opts?: { config?: PrintReceiptConfig | null; printers?: PrinterDto[]; copies?: number; reprint?: boolean },
): Promise<void> {
  const text = buildTokenSlip(order, opts);
  if (!text) return;
  await sendPrintJob({
    printer: resolveWindowsPrinter(opts?.printers, 'Receipt') ?? undefined,
    text,
    cut: true,
    copies: opts?.copies ?? 1,
  });
}
