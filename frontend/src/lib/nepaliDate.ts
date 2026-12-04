// Bikram Sambat (Nepali) date conversion from the AD/Gregorian calendar.
// Uses the published Nepali month-length reference table (valid for
// roughly BS 2056-2099 / AD 1999-2043 — beyond any document date this app
// generates). Reference: community-verified Bikram Sambat calendar data.
//
// The Nepali month (barah masa) starts mid-April each AD year.

const BS_MONTHS = [
  'Baishakh', 'Jestha', 'Ashadh', 'Shrawan', 'Bhadra', 'Ashwin',
  'Kartik', 'Mangsir', 'Poush', 'Magh', 'Falgun', 'Chaitra',
];

export function bsYears(): number[] {
  return Object.keys(BS_YEARS).map(Number).sort((a, b) => a - b);
}

export function bsDaysInMonth(year: number, month: number): number {
  return BS_YEARS[year]?.[month - 1] ?? 30;
}

// Number of days in each BS month, indexed by BS year (2056..2099).
// Data cross-checked against the verified Bikram Sambat table used by
// community-maintained converters (weekday-chain consistent from the
// anchor BS 1970-01-01 = AD 1913-04-13; validated against the official
// BS new-year dates for 2000, 2050, 2070, 2075 and 2080-2084).
const BS_YEARS: Record<number, number[]> = {
  2056: [31, 31, 32, 31, 32, 30, 30, 29, 30, 29, 30, 30],
  2057: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
  2058: [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 29, 31],
  2059: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2060: [31, 31, 32, 32, 31, 30, 30, 29, 30, 29, 30, 30],
  2061: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
  2062: [30, 32, 31, 32, 31, 31, 29, 30, 29, 30, 29, 31],
  2063: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2064: [31, 31, 32, 32, 31, 30, 30, 29, 30, 29, 30, 30],
  2065: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
  2066: [31, 31, 31, 32, 31, 31, 29, 30, 30, 29, 29, 31],
  2067: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2068: [31, 31, 32, 32, 31, 30, 30, 29, 30, 29, 30, 30],
  2069: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
  2070: [31, 31, 31, 32, 31, 31, 29, 30, 30, 29, 30, 30],
  2071: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2072: [31, 32, 31, 32, 31, 30, 30, 29, 30, 29, 30, 30],
  2073: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
  2074: [31, 31, 31, 32, 31, 31, 30, 29, 30, 29, 30, 30],
  2075: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2076: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 30],
  2077: [31, 32, 31, 32, 31, 30, 30, 30, 29, 30, 29, 31],
  2078: [31, 31, 31, 32, 31, 31, 30, 29, 30, 29, 30, 30],
  2079: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2080: [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 30],
  2081: [31, 32, 31, 32, 31, 30, 30, 30, 29, 30, 29, 31],
  2082: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2083: [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
  2084: [31, 31, 32, 31, 31, 30, 30, 30, 29, 30, 30, 30],
  2085: [31, 32, 31, 32, 30, 31, 30, 30, 29, 30, 30, 30],
  2086: [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
  2087: [31, 31, 32, 31, 31, 31, 30, 30, 29, 30, 30, 30],
  2088: [30, 31, 32, 32, 30, 31, 30, 30, 29, 30, 30, 30],
  2089: [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
  2090: [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
  2091: [31, 31, 32, 31, 31, 31, 30, 30, 29, 30, 30, 30],
  2092: [30, 31, 32, 32, 31, 30, 30, 30, 29, 30, 30, 30],
  2093: [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
  2094: [31, 31, 32, 31, 31, 30, 30, 30, 29, 30, 30, 30],
  2095: [31, 31, 32, 31, 31, 31, 30, 29, 30, 30, 30, 30],
  2096: [30, 31, 32, 32, 31, 30, 30, 30, 30, 29, 30, 30],
  2097: [31, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
  2098: [31, 31, 32, 31, 31, 31, 29, 30, 29, 30, 29, 31],
  2099: [31, 31, 32, 31, 31, 31, 30, 29, 29, 30, 30, 30],
};

// Reference: AD 2000-01-01 == BS 2056-09-17 (17 Poush, 2056), the 9th month.
const BS_REF_YEAR = 2056;
const BS_REF_MONTH = 9; // Poush (1-indexed)
const BS_REF_DAY = 17;
const AD_REF = Date.UTC(2000, 0, 1);
const DAY_MS = 86400000;

export interface BsDate {
  year: number;
  month: number; // 1-12
  day: number;
  monthName: string;
}

function yearDays(y: number): number {
  // 360 (12 × 30) is the SAME nominal year the month walk in toBsDate()
  // falls back to for a year the table has no row for. The two walks have to
  // agree on how long an out-of-table year is: when this answered 365 while
  // the month walk subtracted 30 × 12 = 360, a far-future date could finish
  // the year walk still owing days, land on a year past BS_YEARS, and the
  // month walk then indexed a missing row — a TypeError that white-screened
  // every screen in the app (they all format a BS date).
  return BS_YEARS[y] ? BS_YEARS[y].reduce((s, m) => s + m, 0) : 360;
}

/** Convert an AD date (Date or ISO string) to a Bikram Sambat date. */
export function toBsDate(input: Date | string): BsDate {
  const d = typeof input === 'string' ? new Date(input + (input.length === 10 ? 'T00:00:00' : '')) : input;
  const daysFromRef = Math.floor((Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()) - AD_REF) / DAY_MS);

  // Absolute day index in the BS calendar, where Baishakh 1, 2056 == 1.
  // Reference (Poush 17, 2056) index = days before it in BS 2056 + 17.
  let absIndex = daysFromRef; // current position as day-number from ref
  for (let m = 1; m < BS_REF_MONTH; m++) absIndex += BS_YEARS[BS_REF_YEAR][m - 1];
  absIndex += BS_REF_DAY;

  // The table's earliest day is BS 2056/01/01 == index 1, so an AD date
  // before mid-April 1999 lands at index 0 or below. Left alone the walks
  // below return a negative day ("2056/01/-36261"), and isoToBsStr() writes
  // exactly that into persisted fields such as invoiceDateBs. Clamp to the
  // first day the table can actually express.
  if (absIndex < 1) absIndex = 1;

  // Walk down to a year.
  let year = BS_REF_YEAR;
  while (absIndex > yearDays(year)) {
    absIndex -= yearDays(year);
    year++;
  }

  // Walk down to a month. Both walks are bounded and null-safe so an AD date
  // outside the table (before mid-April 1999, or past BS 2099) still yields a
  // well-formed date instead of throwing: `months?.[...]` is the difference
  // between `undefined[0]` (crash) and the nominal 30-day month. In-table
  // years are untouched — they read their own real row.
  let month = 1;
  const months = BS_YEARS[year];
  while (month <= 12 && absIndex > (months?.[month - 1] ?? 30)) {
    absIndex -= months?.[month - 1] ?? 30;
    month++;
  }
  const day = absIndex;

  return { year, month, day, monthName: BS_MONTHS[month - 1] };
}

/** Format an AD date as Nepali: "Baisakh 12, 2081 BS" */
export function formatBsDate(iso: string | null | undefined): string {
  if (!iso) return '—';
  const b = toBsDate(iso);
  return `${b.monthName} ${b.day}, ${b.year} BS`;
}

/** Short form "2081/01/12 [BS]" */
export function formatBsDateShort(iso: string | null | undefined): string {
  if (!iso) return '—';
  const b = toBsDate(iso);
  return `${b.year}/${String(b.month).padStart(2, '0')}/${String(b.day).padStart(2, '0')} BS`;
}

const NP_DIGITS = ['०', '१', '२', '३', '४', '५', '६', '७', '८', '९'];
const NP_MONTHS = [
  'बैशाख', 'जेठ', 'असार', 'श्रावण', 'भदौ', 'आश्विन',
  'कार्तिक', 'मंसिर', 'पुस', 'माघ', 'फागुन', 'चैत',
];

/** Convert Arabic numerals to Devanagari: 2083 → २०८३ */
export function toNepaliDigits(num: number | string): string {
  return String(num)
    .split('')
    .map((c) => (c >= '0' && c <= '9' ? NP_DIGITS[Number(c)] : c))
    .join('');
}

/** Nepali long form in Devanagari: "२०८३ आश्विन १०" (year, month name, day). */
export function formatBsDateNepali(iso: string | null | undefined): string {
  if (!iso) return '—';
  const b = toBsDate(iso);
  return `${toNepaliDigits(b.year)} ${NP_MONTHS[b.month - 1]} ${toNepaliDigits(b.day)}`;
}

/** Convert a Bikram Sambat date (year, month 1-12, day) back to an AD ISO
 *  "yyyy-MM-dd" string, or null when the date does not exist in the table. */
export function fromBsDate(year: number, month: number, day: number): string | null {
  const daysInYear = BS_YEARS[year];
  if (!daysInYear || month < 1 || month > 12 || day < 1) return null;
  if (day > (daysInYear[month - 1] ?? 30)) return null;

  // Absolute day index measured from Baishakh 1, 2056 (== 1).
  let absIndex = day;
  for (let m = 1; m < month; m++) absIndex += daysInYear[m - 1] ?? 30;
  for (let y = BS_REF_YEAR; y < year; y++) absIndex += yearDays(y);

  // AD 2000-01-01 == Poush 17, 2056 → absIndex 263, i.e. daysFromRef = absIndex - 263.
  const daysFromRef = absIndex - 263;
  const ad = new Date(AD_REF + daysFromRef * DAY_MS);
  return `${ad.getUTCFullYear()}-${String(ad.getUTCMonth() + 1).padStart(2, '0')}-${String(ad.getUTCDate()).padStart(2, '0')}`;
}

/** Stored/stamped form "2083/05/12" → AD ISO "yyyy-MM-dd", or null if invalid. */
export function bsStrToIso(bs: string | null | undefined): string | null {
  if (!bs) return null;
  const m = bs.trim().match(/^(\d{4})\/(\d{2})\/(\d{2})$/);
  if (!m) return null;
  return fromBsDate(Number(m[1]), Number(m[2]), Number(m[3]));
}

/** AD ISO "yyyy-MM-dd" → stored/stamped form "2083/05/12". */
export function isoToBsStr(iso: string | null | undefined): string {
  if (!iso) return '';
  const b = toBsDate(iso);
  return `${b.year}/${String(b.month).padStart(2, '0')}/${String(b.day).padStart(2, '0')}`;
}

/** Nepali fiscal year label for an AD date — "83/84" for a Sept 2026 purchase
 *  (fiscal year opens 1 Shrawan / mid-July), "82/83" for one in Jan 2026. */
export function fiscalLabelForIso(iso: string | null | undefined): string {
  if (!iso) return '--/--';
  const d = new Date(iso + 'T00:00:00');
  const bsStart = (d.getMonth() + 1 >= 7 ? d.getFullYear() : d.getFullYear() - 1) + 57;
  return `${String(bsStart % 100).padStart(2, '0')}/${String((bsStart + 1) % 100).padStart(2, '0')}`;
}
