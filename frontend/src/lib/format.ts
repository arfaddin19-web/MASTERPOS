import { toBsDate } from './nepaliDate';

export function formatRs(n: number | null | undefined) {
  return `Rs. ${(n ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

/** Compact rupee label for tight spots (forecast bars, chips): Rs. 12.3k / 1.2L / 2.50Cr. */
export function formatRsCompact(n: number | null | undefined) {
  const v = Math.round(n ?? 0);
  const abs = Math.abs(v);
  if (abs >= 10000000) return `Rs. ${(v / 10000000).toFixed(2)}Cr`;
  if (abs >= 100000) return `Rs. ${(v / 100000).toFixed(2)}L`;
  if (abs >= 1000) return `Rs. ${(v / 1000).toFixed(1)}k`;
  return `Rs. ${v}`;
}

/** Parse an ISO timestamp as the UTC instant it represents. The API now
 *  sends a trailing 'Z'; older payloads (before that fix) or any future
 *  zone-less string must NOT be read as local time, so append 'Z' defensively. */
export function parseUtc(iso: string): Date {
  const s = iso.trim();
  if (/[zZ]$/.test(s) || /[+-]\d{2}:?\d{2}$/.test(s)) return new Date(s);
  return new Date(`${s}Z`);
}

export function formatDate(iso: string | null | undefined) {
  if (!iso) return '—';
  return parseUtc(iso).toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric' });
}

export function formatDateTime(iso: string | null | undefined) {
  if (!iso) return '—';
  return parseUtc(iso).toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

export function formatTime(iso: string | null | undefined) {
  if (!iso) return '—';
  return parseUtc(iso).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' });
}

/** Human "how long ago this UTC timestamp is", e.g. "23m" or "1h 12m". */
export function minsAgo(utc: string) {
  const diff = Math.max(0, Math.round((Date.now() - parseUtc(utc).getTime()) / 60000));
  if (diff < 1) return 'just now';
  if (diff < 60) return `${diff}m`;
  const h = Math.floor(diff / 60);
  return `${h}h\u00A0${diff % 60}m`;
}

export function todayIso() {
  return new Date().toISOString().slice(0, 10);
}

const EN_MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const BS_MONTHS = ['Baisakh', 'Jestha', 'Asar', 'Shrawan', 'Bhadra', 'Ashwin', 'Kartik', 'Mangsir', 'Poush', 'Magh', 'Falgun', 'Chaitra'];

export type SalaryCalendar = 'AD' | 'BS';

export function salaryMonthLabel(month: number, calendar: SalaryCalendar = 'AD') {
  const idx = Math.max(0, Math.min(11, (month ?? 1) - 1));
  return calendar === 'BS' ? BS_MONTHS[idx] : EN_MONTHS[idx];
}

/** "Baisakh 2083" / "April 2026" for a payroll period. Payroll period
 *  month/year is stored AD-side; under the BS calendar we show the Bikram
 *  Sambat month + year instead (periods already stored in BS, i.e. year
 *  2056+, pass through as-is). */
export function salaryPeriodLabel(month: number, year: number, calendar: SalaryCalendar = 'AD'): string {
  const idx = Math.max(0, Math.min(11, (month ?? 1) - 1));
  if (calendar !== 'BS') return `${EN_MONTHS[idx]} ${year}`;
  if (year >= 2056) return `${BS_MONTHS[idx]} ${year}`;
  try {
    const bs = toBsDate(new Date(year, idx, 15));
    return `${bs.monthName} ${bs.year}`;
  } catch {
    return `${BS_MONTHS[idx]} ${year}`;
  }
}

const ONES = ['', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten', 'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen'];
const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety'];

function wordsUnder1000(n: number): string {
  const h = Math.floor(n / 100);
  const rest = n % 100;
  const parts: string[] = [];
  if (h > 0) parts.push(`${ONES[h]} Hundred`);
  if (rest > 0) {
    if (rest < 20) parts.push(ONES[rest]);
    else parts.push(`${TENS[Math.floor(rest / 10)]}${rest % 10 ? ` ${ONES[rest % 10]}` : ''}`);
  }
  return parts.join(' ');
}

/** Whole-rupees to English words (Indian numbering: Crore/Lakh/Thousand).
 *  Paisa fractions are rounded away — Nepali payslips quote the rupee total. */
export function rupeesToWords(amount: number | null | undefined): string {
  const n = Math.round(Math.abs(amount ?? 0));
  if (n === 0) return 'Zero';
  const crore = Math.floor(n / 10000000);
  const lakh = Math.floor((n % 10000000) / 100000);
  const thousand = Math.floor((n % 100000) / 1000);
  const rest = n % 1000;
  const parts: string[] = [];
  if (crore > 0) parts.push(`${wordsUnder1000(crore)} Crore`);
  if (lakh > 0) parts.push(`${wordsUnder1000(lakh)} Lakh`);
  if (thousand > 0) parts.push(`${wordsUnder1000(thousand)} Thousand`);
  if (rest > 0) parts.push(wordsUnder1000(rest));
  return parts.join(' ');
}
