import { useEffect, useRef, useState, type CSSProperties } from 'react';
import { bsDaysInMonth, bsYears, fromBsDate, toBsDate } from '../lib/nepaliDate';

const BS_MONTH_NAMES = ['Baisakh', 'Jestha', 'Asar', 'Shrawan', 'Bhadra', 'Ashwin', 'Kartik', 'Mangsir', 'Poush', 'Magh', 'Falgun', 'Chaitra'];

/** BS (Bikram Sambat) date picker — keeps the bounded value as an AD ISO
 *  string ("yyyy-MM-dd") while the user picks a Nepali calendar date. Renders
 *  the same bs-field/bs-popper the purchase screens use for BS documents. */
export function BsDatePicker({
  value,
  onChange,
  className = '',
  style,
  placeholder = 'Pick a date…',
}: {
  value: string;
  onChange: (iso: string) => void;
  className?: string;
  style?: CSSProperties;
  placeholder?: string;
}) {
  const [open, setOpen] = useState(false);
  const wrap = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => {
      if (wrap.current && !wrap.current.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [open]);

  const parts = value ? toBsDate(value) : toBsDate(new Date());
  const daysThisMonth = bsDaysInMonth(parts.year, parts.month);

  function patch(next: { year?: number; month?: number; day?: number }) {
    const y = next.year ?? parts.year;
    const m = next.month ?? parts.month;
    const d = Math.max(1, Math.min(next.day ?? parts.day, bsDaysInMonth(y, m)));
    const iso = fromBsDate(y, m, d);
    if (iso) onChange(iso);
  }

  const years = bsYears().filter((y) => Math.abs(y - parts.year) <= 8);

  return (
    <div className="bs-field" ref={wrap}>
      <button type="button" className={`input bs-btn${className ? ` ${className}` : ''}`} style={style} onClick={() => setOpen((o) => !o)}>
        <span className="tabular">{value ? `${parts.monthName} ${parts.day}, ${parts.year}` : placeholder}</span>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden>
          <rect x="3" y="4" width="18" height="17" rx="2" />
          <path d="M16 2v4M8 2v4M3 10h18" />
        </svg>
      </button>
      {open && (
        <div className="bs-popper">
          <select className="input" value={parts.year} onChange={(e) => patch({ year: Number(e.target.value) })}>
            {years.map((y) => (
              <option key={y} value={y}>
                {y} BS
              </option>
            ))}
          </select>
          <select className="input" value={parts.month} onChange={(e) => patch({ month: Number(e.target.value) })}>
            {BS_MONTH_NAMES.map((name, i) => (
              <option key={name} value={i + 1}>
                {name}
              </option>
            ))}
          </select>
          <select className="input" value={parts.day} onChange={(e) => patch({ day: Number(e.target.value) })}>
            {Array.from({ length: daysThisMonth }, (_, i) => i + 1).map((d) => (
              <option key={d} value={d}>
                {d}
              </option>
            ))}
          </select>
        </div>
      )}
    </div>
  );
}