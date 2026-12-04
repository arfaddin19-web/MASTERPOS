import type { JournalEntryDto } from '../api/types';
import { formatBsDate } from './nepaliDate';
import { a4CompanyBlock, type PrintDocOptions } from './printFormat';

function esc(s: string | null | undefined): string {
  return String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function rs(n: number): string {
  return n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** Prints a posted journal voucher on A4 (portrait) — the office copy with
 *  both AD and Nepali dates, each ledger line and the balanced totals. */
export function printJournalVoucher(entry: JournalEntryDto, opts?: PrintDocOptions): void {
  const rows = entry.lines
    .map(
      (l, i) => `<tr>
        <td class="c">${i + 1}</td>
        <td>${esc(l.accountName)}</td>
        <td>${esc(l.lineNarration)}</td>
        <td class="r">${l.debitAmount > 0 ? rs(l.debitAmount) : ''}</td>
        <td class="r">${l.creditAmount > 0 ? rs(l.creditAmount) : ''}</td>
      </tr>`,
    )
    .join('\n');

  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>Journal Voucher ${esc(entry.journalNumber)}</title>
<style>
  @page { size: A4; margin: 14mm; }
  * { margin: 0; padding: 0; box-sizing: border-box; }
  body { font-family: 'Segoe UI', Tahoma, Arial, sans-serif; color: #111; font-size: 13px; }
  .head { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #333; padding-bottom: 8px; }
  .head h1 { font-size: 20px; letter-spacing: .5px; }
  .head .doc { text-align: right; }
  .head .doc .no { font-size: 15px; font-weight: 600; }
  .meta { display: flex; justify-content: space-between; margin: 10px 0; }
  .meta table { border-collapse: collapse; }
  .meta td { padding: 1px 6px 1px 0; }
  .meta .k { color: #555; }
  table.lines { width: 100%; border-collapse: collapse; margin-top: 6px; }
  table.lines th { background: #eee; border: 1px solid #999; padding: 5px 6px; text-align: left; font-size: 12px; }
  table.lines td { border: 1px solid #bbb; padding: 5px 6px; }
  .r { text-align: right; font-variant-numeric: tabular-nums; }
  .c { text-align: center; }
  table.lines tfoot td { font-weight: 700; background: #f7f7f7; }
  .sum { margin-left: auto; width: 270px; border-collapse: collapse; margin-top: 10px; }
  .sum td { padding: 3px 8px; }
  .sum .k { color: #555; }
  .sum .total { font-weight: 700; border-top: 1px solid #333; font-size: 15px; }
  .foot { margin-top: 26px; display: flex; justify-content: space-between; }
  .foot .sig { width: 200px; border-top: 1px dotted #333; padding-top: 4px; text-align: center; font-size: 12px; color: #555; }
  .note { margin-top: 12px; font-size: 12px; color: #444; }
</style>
</head>
<body>
  <div class="head">
    <div>
      <h1>${esc(opts?.company?.name || 'Journal Entry')}</h1>
      ${a4CompanyBlock(opts?.company, opts?.config)}
    </div>
    <div class="doc">
      <div class="no">Journal Voucher</div>
      <div>${esc(entry.journalNumber)}</div>
    </div>
  </div>

  <div class="meta">
    <table>
      <tr><td class="k">Voucher No.</td><td><b>${esc(entry.journalNumber)}</b></td></tr>
      <tr><td class="k">Status</td><td>${esc(entry.status)}</td></tr>
    </table>
    <table>
      <tr><td class="k">Entry Date (A.D.)</td><td>${esc(entry.entryDate)}</td></tr>
      <tr><td class="k">Entry Date (B.S.)</td><td>${esc(formatBsDate(entry.entryDate))}</td></tr>
    </table>
  </div>

  <table class="lines">
    <thead>
      <tr><th>S.N.</th><th>Particulars / Account</th><th>Narration</th><th class="r">Debit</th><th class="r">Credit</th></tr>
    </thead>
    <tbody>${rows}</tbody>
    <tfoot>
      <tr><td colspan="3" class="c">Total</td><td class="r">${rs(entry.totalDebit)}</td><td class="r">${rs(entry.totalCredit)}</td></tr>
    </tfoot>
  </table>

  ${entry.narration ? `<div class="note">Narration: ${esc(entry.narration)}</div>` : ''}

  <div class="foot">
    <div class="sig">Prepared By</div>
    <div class="sig">Authorised Signature</div>
  </div>
</body>
</html>`;

  const w = window.open('', '_blank', 'width=820,height=1050');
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