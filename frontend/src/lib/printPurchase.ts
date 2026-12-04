import type { OpeningStockDto, PurchaseInvoiceDto, PurchaseReturnDto, StockTransferDto } from '../api/types';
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

function discLabel(type: string, value: number): string {
  if (value <= 0) return '0%';
  return type === 'Amount' ? `Rs. ${rs(value)}` : `${value}%`;
}

function itemName(l: { productName: string | null; accountName?: string | null; description?: string | null }): string {
  return l.productName ?? (l.accountName && l.description ? `${l.description} (${l.accountName})` : l.accountName) ?? (l.description ?? '');
}

/** Prints a purchase invoice on A4 (portrait) — the durable office copy with
 *  both AD and Nepali dates, line detail and the payment summary. */
export function printPurchaseInvoice(invoice: PurchaseInvoiceDto, opts?: PrintDocOptions): void {
  const rows = invoice.lines
    .map(
      (l, i) => `<tr>
        <td class="c">${i + 1}</td>
        <td>${esc(itemName(l))}</td>
        <td class="c">${esc(l.unitName)}</td>
        <td class="r">${l.quantity}</td>
        <td class="r">${rs(l.rate)}</td>
        <td class="r">${discLabel(l.discountType, l.discountValue)}</td>
        <td class="r">${l.vatPercent}%</td>
        <td class="r">${rs(l.lineAmount)}</td>
      </tr>`,
    )
    .join('\n');

  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>Purchase Invoice ${esc(invoice.invoiceNumber)}</title>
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
      <h1>${esc(opts?.company?.name || 'Purchase Entry')}</h1>
      ${a4CompanyBlock(opts?.company, opts?.config)}
    </div>
    <div class="doc">
      <div class="no">${invoice.billType === 'Pan' ? 'Abbreviated Purchase Invoice' : 'Purchase Invoice (VAT)'}</div>
      <div>${esc(invoice.invoiceNumber)}</div>
    </div>
  </div>

  <div class="meta">
    <table>
      <tr><td class="k">Party Name</td><td><b>${esc(invoice.supplierName)}</b></td></tr>
      <tr><td class="k">Reference No.</td><td>${esc(invoice.supplierReferenceNo)}</td></tr>
      <tr><td class="k">Status</td><td>${esc(invoice.status)}</td></tr>
    </table>
    <table>
      <tr><td class="k">Invoice Date (A.D.)</td><td>${esc(invoice.invoiceDate)}</td></tr>
      <tr><td class="k">Invoice Date (B.S.)</td><td>${esc(invoice.invoiceDateBs)}</td></tr>
    </table>
  </div>

  <table class="lines">
    <thead>
      <tr><th>S.N.</th><th>Item</th><th>Unit</th><th class="r">Qty</th><th class="r">Rate</th><th class="r">Disc%</th><th class="r">VAT%</th><th class="r">Amount</th></tr>
    </thead>
    <tbody>${rows}</tbody>
  </table>

  <table class="sum">
    <tr><td class="k">Gross Amount</td><td class="r">${rs(invoice.subTotalAmount)}</td></tr>
    <tr><td class="k">Discount</td><td class="r">(${rs(invoice.discountAmount)})</td></tr>
    ${invoice.discountValue > 0 ? `<tr><td class="k">Bill Discount (${invoice.discountType === 'Amount' ? 'Rs. ' : ''}${invoice.discountValue}${invoice.discountType !== 'Amount' ? '%' : ''})</td><td class="r">(incl.)</td></tr>` : ''}
    ${invoice.billType !== 'Pan' ? `<tr><td class="k">VAT</td><td class="r">${rs(invoice.vatAmount)}</td></tr>` : ''}
    ${invoice.roundOffAmount !== 0 ? `<tr><td class="k">Round Off</td><td class="r">${rs(invoice.roundOffAmount)}</td></tr>` : ''}
    <tr class="total"><td>Net Amount</td><td class="r">${rs(invoice.grandTotalAmount)}</td></tr>
    <tr><td class="k">Paid</td><td class="r">${rs(invoice.amountPaid)}</td></tr>
    <tr><td class="k">Balance Due</td><td class="r">${rs(invoice.amountRemaining)}</td></tr>
  </table>

  ${invoice.narration ? `<div class="note">Narration: ${esc(invoice.narration)}</div>` : ''}

  <div class="foot">
    <div class="sig">Prepared By</div>
    <div class="sig">Received By</div>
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

function openPrint(html: string, title: string): void {
  const w = window.open('', '_blank', 'width=820,height=1050');
  if (!w) return;
  w.document.title = title;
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

/** Prints a purchase return on A4 (portrait) — the durable office copy showing
 *  the referenced purchase invoice, both dates, line detail and totals. */
export function printPurchaseReturn(ret: PurchaseReturnDto, opts?: PrintDocOptions): void {
  const rows = ret.lines
    .map(
      (l, i) => `<tr>
        <td class="c">${i + 1}</td>
        <td>${esc(itemName(l))}</td>
        <td class="c">${esc(l.unitName)}</td>
        <td class="r">${l.quantity}</td>
        <td class="r">${rs(l.rate)}</td>
        <td class="r">${discLabel(l.discountType, l.discountValue)}</td>
        <td class="r">${l.vatPercent}%</td>
        <td class="r">${rs(l.lineAmount)}</td>
      </tr>`,
    )
    .join('\n');

  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>Debit Note ${esc(ret.returnNumber)}</title>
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
      <h1>${esc(opts?.company?.name || 'Purchase Return')}</h1>
      ${a4CompanyBlock(opts?.company, opts?.config)}
    </div>
    <div class="doc">
      <div class="no">Debit Note (Purchase Return)</div>
      <div>${esc(ret.returnNumber)}</div>
    </div>
  </div>

  <div class="meta">
    <table>
      <tr><td class="k">Party Name</td><td><b>${esc(ret.supplierName)}</b></td></tr>
      ${ret.refInvoiceNumber ? `<tr><td class="k">Against Invoice</td><td>${esc(ret.refInvoiceNumber)}</td></tr>` : ''}
      <tr><td class="k">Status</td><td>${esc(ret.status)}</td></tr>
    </table>
    <table>
      <tr><td class="k">Return Date (A.D.)</td><td>${esc(ret.returnDate)}</td></tr>
      <tr><td class="k">Return Date (B.S.)</td><td>${esc(ret.returnDateBs)}</td></tr>
    </table>
  </div>

  <table class="lines">
    <thead>
      <tr><th>S.N.</th><th>Item</th><th>Unit</th><th class="r">Qty</th><th class="r">Rate</th><th class="r">Disc%</th><th class="r">VAT%</th><th class="r">Amount</th></tr>
    </thead>
    <tbody>${rows}</tbody>
  </table>

  <table class="sum">
    <tr><td class="k">Gross Amount</td><td class="r">${rs(ret.subTotalAmount)}</td></tr>
    <tr><td class="k">Discount</td><td class="r">(${rs(ret.discountAmount)})</td></tr>
    ${ret.discountValue > 0 ? `<tr><td class="k">Bill Discount (${ret.discountType === 'Amount' ? 'Rs. ' : ''}${ret.discountValue}${ret.discountType !== 'Amount' ? '%' : ''})</td><td class="r">(incl.)</td></tr>` : ''}
    ${ret.billType !== 'Pan' ? `<tr><td class="k">VAT</td><td class="r">${rs(ret.vatAmount)}</td></tr>` : ''}
    ${ret.roundOffAmount !== 0 ? `<tr><td class="k">Round Off</td><td class="r">${rs(ret.roundOffAmount)}</td></tr>` : ''}
    <tr class="total"><td>Net Amount</td><td class="r">${rs(ret.grandTotalAmount)}</td></tr>
  </table>

  ${ret.narration ? `<div class="note">Narration: ${esc(ret.narration)}</div>` : ''}

  <div class="foot">
    <div class="sig">Prepared By</div>
    <div class="sig">Received By</div>
    <div class="sig">Authorised Signature</div>
  </div>
</body>
</html>`;

  openPrint(html, `Debit Note ${ret.returnNumber}`);
}

/** Prints a stock transfer note on A4 (portrait) — showing the source and
 *  destination warehouses, both dates, line detail and the total units. */
export function printStockTransfer(t: StockTransferDto, opts?: PrintDocOptions): void {
  const rows = t.lines
    .map(
      (l, i) => `<tr>
        <td class="c">${i + 1}</td>
        <td>${esc(l.productName)}</td>
        <td class="c">${esc(l.unitName)}</td>
        <td class="r">${l.quantity}</td>
      </tr>`,
    )
    .join('\n');

  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>Stock Transfer ${esc(t.transferNumber)}</title>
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
      <h1>${esc(opts?.company?.name || 'Stock Transfer')}</h1>
      ${a4CompanyBlock(opts?.company, opts?.config)}
    </div>
    <div class="doc">
      <div class="no">Stock Transfer Note</div>
      <div>${esc(t.transferNumber)}</div>
    </div>
  </div>

  <div class="meta">
    <table>
      <tr><td class="k">From</td><td><b>${esc(t.fromWarehouseName)}</b></td></tr>
      <tr><td class="k">To</td><td><b>${esc(t.toWarehouseName)}</b></td></tr>
      <tr><td class="k">Status</td><td>${esc(t.status)}</td></tr>
    </table>
    <table>
      <tr><td class="k">Transfer Date (A.D.)</td><td>${esc(t.transferDate)}</td></tr>
      <tr><td class="k">Transfer Date (B.S.)</td><td>${esc(t.transferDateBs)}</td></tr>
    </table>
  </div>

  <table class="lines">
    <thead>
      <tr><th>S.N.</th><th>Item</th><th>Unit</th><th class="r">Qty</th></tr>
    </thead>
    <tbody>${rows}</tbody>
  </table>

  <table class="sum">
    <tr><td class="k">Lines</td><td class="r">${t.lines.length}</td></tr>
    <tr class="total"><td>Total Units</td><td class="r">${t.lines.reduce((s, l) => s + l.quantity, 0)}</td></tr>
  </table>

  ${t.narration ? `<div class="note">Narration: ${esc(t.narration)}</div>` : ''}

  <div class="foot">
    <div class="sig">Sent By</div>
    <div class="sig">Received By</div>
    <div class="sig">Authorised Signature</div>
  </div>
</body>
</html>`;

  openPrint(html, `Stock Transfer ${t.transferNumber}`);
}

/** Prints an opening-stock voucher on A4 (portrait) — the durable copy showing
 *  the voucher number, warehouse, both dates, line detail and the total value. */
export function printOpeningStock(o: OpeningStockDto, opts?: PrintDocOptions): void {
  const rows = o.lines
    .map(
      (l, i) => `<tr>
        <td class="c">${i + 1}</td>
        <td>${esc(l.productName)}</td>
        <td class="r">${l.quantity}</td>
        <td class="r">${rs(l.unitCost)}</td>
        <td class="r">${rs(l.quantity * l.unitCost)}</td>
      </tr>`,
    )
    .join('\n');

  const html = `<!doctype html>
<html>
<head>
<meta charset="utf-8" />
<title>Opening Stock ${esc(o.voucherNumber)}</title>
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
      <h1>${esc(opts?.company?.name || 'Opening Stock')}</h1>
      ${a4CompanyBlock(opts?.company, opts?.config)}
    </div>
    <div class="doc">
      <div class="no">Opening Stock Voucher</div>
      <div>${esc(o.voucherNumber)}</div>
    </div>
  </div>

  <div class="meta">
    <table>
      <tr><td class="k">Warehouse</td><td><b>${esc(o.warehouseName)}</b></td></tr>
      <tr><td class="k">Status</td><td>${esc(o.status)}</td></tr>
    </table>
    <table>
      <tr><td class="k">Opening Date (A.D.)</td><td>${esc(o.openingDate)}</td></tr>
      <tr><td class="k">Opening Date (B.S.)</td><td>${esc(o.openingDateBs)}</td></tr>
    </table>
  </div>

  <table class="lines">
    <thead>
      <tr><th>S.N.</th><th>Item</th><th class="r">Qty</th><th class="r">Unit Cost</th><th class="r">Amount</th></tr>
    </thead>
    <tbody>${rows}</tbody>
  </table>

  <table class="sum">
    <tr><td class="k">Lines</td><td class="r">${o.lines.length}</td></tr>
    <tr class="total"><td>Total Value</td><td class="r">${rs(o.totalValue)}</td></tr>
  </table>

  ${o.narration ? `<div class="note">Narration: ${esc(o.narration)}</div>` : ''}

  <div class="foot">
    <div class="sig">Prepared By</div>
    <div class="sig">Checked By</div>
    <div class="sig">Authorised Signature</div>
  </div>
</body>
</html>`;

  openPrint(html, `Opening Stock ${o.voucherNumber}`);
}