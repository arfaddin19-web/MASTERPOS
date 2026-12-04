import type { ReactNode } from 'react';

// ESC/POS emphasis markers the slip builders embed for printer-visible bold
// (e.g. the table number on a KOT). The API composes these straight into the
// raw byte stream; here they are decoded back into real <b> text so the
// preview shows exactly what the printer emphasises.
const BOLD_ON = '\x1bE\x01';
const BOLD_OFF = '\x1bE\x00';

// Everything except printable ASCII, LF, CR, TAB. The raw ESC/POS control
// bytes a slip may carry (bold markers aside) must not wreck the preview.
const GARBAGE = /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/g;

/** Splits a slip's text into rendered segments, decoding ESC/POS bold. */
function decodeSlip(text: string): ReactNode {
  const tokens = text.split(/(\x1bE\x01|\x1bE\x00)/);
  const nodes: ReactNode[] = [];
  let bold = false;
  for (const t of tokens) {
    if (t === BOLD_ON) { bold = true; continue; }
    if (t === BOLD_OFF) { bold = false; continue; }
    if (!t) continue;
    const clean = t.replace(GARBAGE, '');
    if (clean) nodes.push(bold ? <b key={nodes.length}>{clean}</b> : clean);
  }
  return nodes.length ? nodes : '\u00a0';
}

export interface ThermalPaperPreviewProps {
  /** The exact plain-text slip the printer receives (de-escaped real chars). */
  text: string;
  /** Column width of the paper's printable area — 44 for the regular 80mm
   *  thermal slips the XP-T80Q prints. */
  width?: number;
  /** Optional extra label rendered above the paper (e.g. "KITCHEN KOT"). */
  caption?: string;
  /** Max height of the paper window before it scrolls, in px. */
  maxHeight?: number;
  /** True for the modal blow-up (bigger type, no scrollbar chrome). */
  large?: boolean;
}

/** Renders a slip the way it will come out of an 80mm thermal printer: a
 *  warm-white paper roll strip at exactly `width` monospace columns, torn
 *  perforation edges, and a dashed auto-cut line below. Font family and
 *  `ch` sizing make each column exactly one monospace cell regardless of
 *  device DPI, so alignment can be checked byte for byte. */
export function ThermalPaperPreview({ text, width = 44, caption, maxHeight = 420, large }: ThermalPaperPreviewProps) {
  const fontSize = large ? 15 : 12.5;
  return (
    <div className={`tp-stage${large ? ' tp-large' : ''}`}>
      {caption && <div className="tp-caption">{caption}</div>}
      <div className="tp-roll">
        <span className="tp-edge tp-edge-l" aria-hidden />
        <span className="tp-edge tp-edge-r" aria-hidden />
        <div className={`tp-paper${large ? ' tp-paper-large' : ''}`}>
          <pre
            className="tp-slip"
            style={{ width: `${width}ch`, fontSize, maxHeight: large ? undefined : maxHeight }}
          >
            {decodeSlip(text)}
          </pre>
        </div>
      </div>
      <div className="tp-cut" aria-hidden>
        <span>✂</span>
        <span>auto cut</span>
      </div>
    </div>
  );
}