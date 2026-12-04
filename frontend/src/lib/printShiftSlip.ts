import type { BusinessDaySummaryDto, ClosedSessionDto } from '../api/types';
import type { PrintCompanyInfo, PrintReceiptConfig } from './printFormat';

// Same 80mm thermal geometry as the KOT/bill slips.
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

function rs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function kv(label: string, value: string): string {
  const line = `${label.padEnd(28)}${value}`;
  return line.length > WIDTH ? line.slice(0, WIDTH) : line.padEnd(WIDTH);
}

function fmtDT(iso: string): string {
  const d = new Date(iso);
  return d.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' })
    + ' ' + d.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
}

function render(
  title: string,
  data: string,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null },
): void {
  const out: string[] = [];
  if (opts?.company?.name) {
    out.push(center(esc(opts.company.name)), '-'.repeat(WIDTH));
    if (opts.config?.showAddress !== false && opts.company.address) out.push(...wrap(esc(opts.company.address), WIDTH));
    if (opts.config?.showPhone !== false && opts.company.phone) out.push(...wrap(`Ph: ${esc(opts.company.phone)}`, WIDTH));
    if (opts.config?.showPan !== false && opts.company.panNumber) out.push(...wrap(`PAN: ${esc(opts.company.panNumber)}`, WIDTH));
    if (opts.config?.showVat !== false && opts.company.vatRegistrationNumber) out.push(...wrap(`VAT: ${esc(opts.company.vatRegistrationNumber)}`, WIDTH));
    out.push('-'.repeat(WIDTH));
  }
  out.push('='.repeat(WIDTH), center(title), '='.repeat(WIDTH));
  out.push(data);
  if (opts?.config?.footer?.trim()) out.push(...wrap(esc(opts.config.footer.trim()), WIDTH));

  const ric = out.filter((r) => r.length > 0).join('\n');
  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>${esc(title)}</title>
<style>
  @page { size: 80mm auto; margin: 0; }
  * { margin: 0; padding: 0; box-sizing: border-box; }
  html, body { background: #fff; margin: 0; padding: 0; }
  .ric {
    font-family: 'Courier New', 'Lucida Console', monospace;
    font-size: 12px;
    line-height: 1.3;
    color: #000;
    white-space: pre;
    width: 44ch;
    margin: 0 auto;
    padding: 0;
    overflow: hidden;
  }
</style>
</head>
<body><pre class="ric">${esc(ric)}</pre></body>
</html>`;

  const w = window.open('', '_blank', 'width=420,height=640');
  if (!w) return;
  w.document.open();
  w.document.write(html);
  w.document.close();
  const done = () => {
    w.focus();
    w.print();
    setTimeout(() => w.close(), 400);
  };
  if (w.document.readyState === 'complete') done();
  else w.addEventListener('load', done);
}

/** SESSION END slip — the drawer audit for one terminal+cashier shift. */
export function printSessionCloseSlip(
  s: ClosedSessionDto,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null },
): void {
  const lines: string[] = [];
  lines.push(...wrap(`Terminal  : ${esc(s.terminalName)}`, WIDTH));
  if (s.cashierName) lines.push(...wrap(`Cashier   : ${esc(s.cashierName)}`, WIDTH));
  lines.push(...wrap(`Opened    : ${fmtDT(s.openedAtUtc)}`, WIDTH));
  lines.push(...wrap(`Closed    : ${fmtDT(s.closedAtUtc)}`, WIDTH));
  lines.push('-'.repeat(WIDTH));
  lines.push(kv('Float (opening)', rs(s.floatAmount)));
  lines.push(kv('Cash sales', rs(s.cashCollected)));
  lines.push(kv('Card sales', rs(s.cardCollected)));
  lines.push(kv('Other (eSewa etc.)', rs(s.otherCollected)));
  lines.push(kv('Cash refunds', `(${rs(s.refundCash)})`));
  lines.push(kv('Till payouts', `(${rs(s.payoutTotal)})`));
  lines.push('-'.repeat(WIDTH));
  lines.push(kv('Expected cash', rs(s.expectedCash)));
  lines.push(kv('Declared cash', rs(s.declaredCash)));
  lines.push('='.repeat(WIDTH));
  lines.push(center(`VARIANCE: ${s.variance >= 0 ? '+' : ''}${rs(s.variance)}`));
  lines.push('='.repeat(WIDTH));
  render('SESSION END', lines.join('\n'), opts);
}

/** DAY END / Z SUMMARY slip — the branch-wide close of a business day. */
export function printDayEndSlip(
  d: BusinessDaySummaryDto,
  declaredTotal: number,
  varianceTotal: number,
  opts?: { company?: PrintCompanyInfo | null; config?: PrintReceiptConfig | null },
): void {
  const lines: string[] = [];
  lines.push(...wrap(`Business date : ${d.businessDate}`, WIDTH));
  lines.push(...wrap(`Closed at     : ${d.closedAtUtc ? fmtDT(d.closedAtUtc) : '—'}`, WIDTH));
  lines.push('-'.repeat(WIDTH));
  lines.push(kv('Cash sales', rs(d.cashCollected)));
  lines.push(kv('Card sales', rs(d.cardCollected)));
  lines.push(kv('Other (eSewa etc.)', rs(d.otherCollected)));
  lines.push(kv('Cash refunds', `(${rs(d.refundCash)})`));
  lines.push(kv('Till payouts', `(${rs(d.payoutTotal)})`));
  lines.push('-'.repeat(WIDTH));
  if (d.sessions.length > 0) {
    lines.push('Terminal               Expected Declared   Var');
    for (const s of d.sessions) {
      lines.push(
        `${s.terminalName.slice(0, 19).padEnd(19)} ${rs(s.expectedCash).padStart(8)} ${rs(s.declaredCash).padStart(8)} ${(s.variance >= 0 ? '+' : '') + rs(s.variance).padStart(6)}`.padEnd(WIDTH).slice(0, WIDTH),
      );
    }
    lines.push('-'.repeat(WIDTH));
  }
  lines.push(kv('Expected cash (total)', rs(d.expectedCashTotal)));
  lines.push(kv('Declared cash (total)', rs(declaredTotal)));
  lines.push('='.repeat(WIDTH));
  lines.push(center(`VARIANCE: ${varianceTotal >= 0 ? '+' : ''}${rs(varianceTotal)}`));
  lines.push('='.repeat(WIDTH));
  render('DAY END / Z SUMMARY', lines.join('\n'), opts);
}