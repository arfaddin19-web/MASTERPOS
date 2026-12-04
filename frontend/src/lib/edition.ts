/**
 * Which product this build serves.
 *
 * The repo builds both the MasterPOS point-of-sale / ERP and the MPOS Hotel
 * frontends from one codebase: a plain `npx vite build` produces the POS
 * edition, `npx vite build --mode hotel` the Hotel edition (see .env and
 * .env.hotel — VITE_EDITION). It drives the brand name shown, the PWA manifest
 * name written by vite.config.ts, and whether the Hotel module (its nav
 * sections and routes) is available at all. The backend is shared, so the
 * Hotel data/APIs exist in both editions; this only gates the UI surface.
 */
const raw = (import.meta.env.VITE_EDITION as string | undefined)?.trim().toLowerCase();

export const IS_HOTEL = raw === 'hotel';
/** MPOS CMS — the canteen build (pay-first: settle, punch KOT, print token).
 *  Built with `npx vite build --mode canteen` (.env.canteen). Everything it
 *  changes — token slip instead of an invoice on Save Bill, MPOS CMS branding
 *  — is gated on this flag so a plain POS build keeps printing invoices. */
export const IS_CANTEEN = raw === 'canteen';
export const PRODUCT_NAME = IS_CANTEEN ? 'MPOS CMS' : IS_HOTEL ? 'MPOS Hotel' : 'MasterPOS';

/** Build identity as a slug. main.tsx stamps it on `<html>` as
 *  `edition-<slug>` so CSS can scope edition-only overrides (compact product
 *  cards, …) without leaking them into the other editions. */
export const EDITION: 'pos' | 'hotel' | 'canteen' = IS_CANTEEN ? 'canteen' : IS_HOTEL ? 'hotel' : 'pos';
