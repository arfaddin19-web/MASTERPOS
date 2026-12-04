import type { PartyPaymentDto } from '../api/types';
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

/** Prints a Payment/Receipt voucher on A4 (portrait) — the office copy with
 *  both AD and Nepali dates, voucher number, party, mode and cheque details.
 *  The direction decides the title (Payment Voucher vs Receipt Voucher). */
export function printPaymentReceiptVoucher(payment: PartyPaymentDto, opts?: PrintDocOptions): void {
  const title = payment.direction === 'Paid' ? 'Payment Voucher' : 'Receipt Voucher';
  const cheque = payment.chequeNumber
    ? `<tr><td class="k">Cheque Details</td><td>${esc(payment.chequeBankName)} · No. ${esc(payment.chequeNumber)} · ${esc(payment.chequeDate ?? '')}</td></tr>`
    : '';
  const reference = payment.referenceType
    ? `<tr><td class="k">Against</td><td>${esc(payment.referenceType)}</td></tr>`
    : '';

  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>${title}</title>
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
  .amount { border: 1px solid #999; background: #f7f7f7; padding: 14px 16px; margin: 12px 0; }
  .amount .lbl { color: #555; font-size: 12px; }
  .amount .val { font-size: 26px; font-weight: 700; margin-top: 4px; font-variant-numeric: tabular-nums; }
  table.detail { border-collapse: collapse; width: 100%; }
  table.detail td { padding: 5px 8px; border: 1px solid #bbb; }
  table.detail .k { color: #555; width: 140px; background: #f2f2f2; }
  .note { margin-top: 12px; font-size: 12px; color: #444; }
  .foot { margin-top: 26px; display: flex; justify-content: space-between; }
  .foot .sig { width: 200px; border-top: 1px dotted #333; padding-top: 4px; text-align: center; font-size: 12px; color: #555; }
</style>
</head>
<body>
  <div class="head">
    <div>
      <h1>${esc(opts?.company?.name || 'Payment/Receipt Entry')}</h1>
      ${a4CompanyBlock(opts?.company, opts?.config)}
    </div>
    <div class="doc">
      <div class="no">${esc(title)}</div>
      <div>${esc(payment.voucherNumber)}</div>
    </div>
  </div>

  <div class="meta">
    <table>
      <tr><td class="k">Voucher No.</td><td><b>${esc(payment.voucherNumber)}</b></td></tr>
      <tr><td class="k">Date (A.D.)</td><td>${esc(payment.paymentDate)}</td></tr>
      <tr><td class="k">Date (B.S.)</td><td>${esc(formatBsDate(payment.paymentDate))}</td></tr>
      <tr><td class="k">Mode</td><td>${esc(payment.paymentMode)}</td></tr>
    </table>
    <table>
      <tr><td class="k">Received From / Paid To</td><td><b>${esc(payment.partyName)}</b></td></tr>
    </table>
  </div>

  <div class="amount">
    <div class="lbl">${payment.direction === 'Paid' ? 'Amount Paid' : 'Amount Received'}</div>
    <div class="val">Rs. ${rs(payment.amount)}</div>
  </div>

  <table class="detail">
    <tr><td class="k">Party</td><td>${esc(payment.partyName)}</td></tr>
    <tr><td class="k">Direction</td><td>${payment.direction === 'Paid' ? 'Paid Out' : 'Received In'}</td></tr>
    <tr><td class="k">Payment Mode</td><td>${esc(payment.paymentMode)}</td></tr>
    ${cheque}
    ${reference}
    <tr><td class="k">Narration</td><td>${esc(payment.narration) || '—'}</td></tr>
  </table>

  <div class="foot">
    <div class="sig">${payment.direction === 'Paid' ? 'Received By' : 'Authorised Signature'}</div>
    <div class="sig">Authorised Signature</div>
  </div>
</body>
</html>`;

  const w = window.open('', '_blank', 'width=820,height=900');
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