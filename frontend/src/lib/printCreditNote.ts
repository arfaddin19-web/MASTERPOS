import type { SalesReturnDto } from '../api/types';
import type { PrinterDto } from '../api/types';
import type { PrintCompanyInfo, PrintReceiptConfig } from './printFormat';
import { sendPrintJob } from '../api/print';
import { resolveWindowsPrinter } from './printKot';
import { formatBsDateShort } from './nepaliDate';
import { rupeesToWords } from './format';

// Same 80mm thermal geometry as the KOT/bill slips — 44 monospace cells per
// line, expressed in `ch` so the browser renders one line per 80mm width.
const WIDTH = 44;

function esc(s: string | null | undefined): string {
  return String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function padBoth(s: string, n: number): string {
  if (s.length >= n) return s;
  const left = Math.floor((n - s.length) / 2);
  return ' '.repeat(left) + s + ' '.repeat(n - s.length - left);
}

function center(s: string, n: number = WIDTH): string {
  return padBoth(s, n);
}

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

/** Plain figures — no thousands grouping, decimals dropped when whole, so the
 *  credit-note totals read like the bill's (250 not 250.00). */
function money(n: number): string {
  const v = Math.round((n || 0) * 100) / 100;
  return Number.isInteger(v) ? String(v) : v.toFixed(2);
}

/** Label (left, padded) + value (right) on one 44-char line. */
function kv(label: string, value: string): string {
  const gap = Math.max(WIDTH - label.length - value.length, 1);
  return `${label}${' '.repeat(gap)}${value}`.slice(0, WIDTH);
}

/** CREDIT NOTE slip — printed the moment a sales return is posted. One 80mm
 *  thermal slip per return: the number (CN-…-fiscal-year), the bill it
 *  reverses, the returned lines, the mandatory reason and the amount credited.
 *  The document series is a shared CN serial across both SI and TI bills.
 *  Reprints carry a "Copy of Invoice (n)" copyLabel derived from the credit
 *  note's server-side print count. */
export async function printCreditNoteSlip(
  ret: SalesReturnDto,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null; printers?: PrinterDto[]; cashier?: string | null; copyLabel?: string },
): Promise<void> {
  const now = new Date();
  const dateStr = now.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
  const timeStr = now.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
  const bsDate = formatBsDateShort(now.toISOString()).replace(/\s*BS$/, '');

  const out: string[] = [];
  const c = opts?.company;
  if (c?.name) {
    out.push(center(esc(c.name)));
    if (c.address) for (const l of wrap(esc(c.address), WIDTH)) out.push(center(l));
    if (c.phone) out.push(center(esc(`Phn No. : ${c.phone}`)));
    if (c.vatRegistrationNumber) out.push(center(esc(`VAT No: ${c.vatRegistrationNumber}`)));
    if (ret.billType === 'Pan' && c.panNumber) out.push(center(esc(`PAN No: ${c.panNumber}`)));
    out.push('-'.repeat(WIDTH));
  }

  out.push(center('CREDIT NOTE'));
  if (opts?.copyLabel) out.push(center(esc(opts.copyLabel)));
  out.push('-'.repeat(WIDTH));
  out.push(...wrap(`CN No   : ${esc(ret.creditNoteNumber)}`, WIDTH));
  out.push(...wrap(`Date    : ${dateStr} | BS: ${bsDate}`, WIDTH));
  out.push(...wrap(`Against : ${esc(ret.originalBillNo)}`, WIDTH));
  if (ret.customerName || ret.customerAddress || ret.customerPhone || ret.customerVatOrPanNumber) {
    out.push('-'.repeat(WIDTH));
    if (ret.customerName) out.push(...wrap(`Customer: ${esc(ret.customerName)}`, WIDTH));
    if (ret.customerPhone) out.push(...wrap(`Phone   : ${esc(ret.customerPhone)}`, WIDTH));
    if (ret.customerAddress) out.push(...wrap(`Address : ${esc(ret.customerAddress)}`, WIDTH));
    if (ret.customerVatOrPanNumber) {
      out.push(...wrap(`${ret.billType === 'Pan' ? 'PAN No' : 'VAT No'}  : ${esc(ret.customerVatOrPanNumber)}`, WIDTH));
    }
  }
  out.push('-'.repeat(WIDTH));

  const COL_SN = 3;
  const COL_QTY = 3;
  const COL_RATE = 9;
  const COL_AMT = 10;
  const COL_NAME = WIDTH - COL_SN - COL_QTY - COL_RATE - COL_AMT - 4;
  out.push(
    'SN'.padEnd(COL_SN, ' ') + ' ' +
    'ITEM'.padEnd(COL_NAME, ' ') + ' ' +
    'QTY'.padStart(COL_QTY, ' ') + ' ' +
    'RATE'.padStart(COL_RATE, ' ') + ' ' +
    'AMOUNT'.padStart(COL_AMT, ' '),
  );
  out.push(
    '-'.repeat(COL_SN) + ' ' + '-'.repeat(COL_NAME) + ' ' + '-'.repeat(COL_QTY) + ' ' +
    '-'.repeat(COL_RATE) + ' ' + '-'.repeat(COL_AMT),
  );

  ret.lines.forEach((l, i) => {
    const sn = String(i + 1);
    const name = esc(l.productName);
    const wrapped = wrap(name, COL_NAME);
    for (let xi = 0; xi < wrapped.length; xi++) {
      const row = wrapped[xi];
      if (xi === 0) {
        out.push(sn.padEnd(COL_SN) + ' ' + row.padEnd(COL_NAME) + ' ' +
          `${Number(l.quantity)}`.padStart(COL_QTY) + ' ' +
          money(l.unitPrice).padStart(COL_RATE) + ' ' +
          money(l.lineTotalAmount).padStart(COL_AMT));
      } else {
        out.push('   '.padEnd(COL_SN) + ' ' + row.padEnd(COL_NAME));
      }
    }
  });
  out.push('-'.repeat(WIDTH));
  out.push(kv('Gross Amount:', money(ret.subTotalAmount)));
  out.push(kv('Discount:', money(ret.discountAmount)));
  if (ret.billType !== 'Pan' && ret.vatAmount !== 0) out.push(kv('Vat:', money(ret.vatAmount)));
  if (ret.roundOffAmount !== 0) out.push(kv('Round Off:', money(ret.roundOffAmount)));
  out.push(kv('Net Amount:', money(ret.grandTotalAmount)));
  out.push('-'.repeat(WIDTH));
  out.push(...wrap(`Rupees ${rupeesToWords(ret.grandTotalAmount)} Only`, WIDTH));
  out.push(...wrap(`Reason  : ${esc(ret.reason)}`, WIDTH));
  out.push('-'.repeat(WIDTH));
  const thanks = opts?.config?.footer?.trim() || 'Thank You — Please Visit Again';
  for (const l of wrap(thanks, WIDTH)) out.push(center(l));
  out.push('-'.repeat(WIDTH));
  if (ret.terminalName) out.push(...wrap(`Terminal: ${esc(ret.terminalName)}${timeStr ? ` (${timeStr})` : ''}`, WIDTH));
  if (opts?.cashier) out.push(...wrap(`Cashier : ${esc(opts.cashier)}`, WIDTH));
  out.push(' ');
  out.push(' ');
  const brand = 'POWERED BY MPOS';
  const brandLeft = Math.max(Math.floor((WIDTH - brand.length) / 2), 0);
  out.push('-'.repeat(brandLeft) + brand + '-'.repeat(Math.max(WIDTH - brandLeft - brand.length, 0)));

  const ric = deEsc(out.filter((r) => r.length > 0).join('\n'));

  await sendPrintJob({
    printer: resolveWindowsPrinter(opts?.printers, 'Receipt') ?? undefined,
    text: ric,
    cut: true,
  });
}

function deEsc(s: string): string {
  return s
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'")
    .replace(/&gt;/g, '>')
    .replace(/&lt;/g, '<')
    .replace(/&amp;/g, '&');
}