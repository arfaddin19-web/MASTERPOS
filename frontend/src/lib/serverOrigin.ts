// Which server this build talks to (step 2 of docs/PARITY-PLAN.md, D8).
//
// Two places read this, and they must agree:
//
//   * the browser PWA is served FROM the server, so it is same-origin and
//     calls the relative `/api` — nothing to resolve. Setting a server there
//     navigates the tab to it (the original behaviour, unchanged).
//   * the Capacitor app ships its own UI inside the APK, so its origin is
//     https://localhost and every API call has to name the server explicitly.
//     CapacitorHttp (see capacitor.config.ts) takes that absolute URL and
//     sends it through the NATIVE stack — which is what lets one build reach
//     the cloud over public HTTPS and a local install over plain
//     http://<lan>:5285 or a self-signed https://<lan>, with no CORS and no
//     certificate profile installed on the phone.
//
// Nothing here is baked in at BUILD time on purpose: the same APK must work
// against a client's LAN box and against the cloud. The cloud address is
// only ever the PRE-FILLED value in the server picker.

/** Where a brand-new install points before the operator has chosen. The
 *  vendor's own cloud; shown pre-filled in the picker rather than used
 *  silently, so a local client is never silently sent to the wrong place. */
export const DEFAULT_SERVER = 'https://163.47.151.148.sslip.io';

const STORE_KEY = 'masterpos.server';

/** True inside the Capacitor WebView. Relies on the injected bridge first,
 *  with an origin fallback: a normal browser is http://localhost (dev and
 *  `vite preview`) or a real hostname, never https://localhost. */
export function isNativeApp(): boolean {
  if (typeof window === 'undefined') return false;
  const cap = (window as unknown as { Capacitor?: { isNativePlatform?: () => boolean } }).Capacitor;
  if (cap && typeof cap.isNativePlatform === 'function' && cap.isNativePlatform()) return true;
  return window.location.protocol === 'https:' && window.location.hostname === 'localhost';
}

/** Turns whatever the operator typed into an origin.
 *
 *  Accepts a full URL as-is; otherwise infers the scheme the way this product
 *  actually serves: anything with a port is the local install's HTTP listener
 *  (5285), anything without is HTTPS (443). A bare `192.168.1.50:5285` must
 *  not become `https://192.168.1.50:5285` — that port speaks HTTP. */
export function normalizeServerOrigin(raw: string | null | undefined): string {
  const value = (raw ?? '').trim().replace(/\/+$/, '');
  if (!value) return '';
  if (/^https?:\/\//i.test(value)) return value;
  return value.includes(':') ? `http://${value}` : `https://${value}`;
}

export function getStoredServer(): string {
  try {
    return normalizeServerOrigin(localStorage.getItem(STORE_KEY));
  } catch {
    return '';
  }
}

export function setStoredServer(raw: string): void {
  try {
    const origin = normalizeServerOrigin(raw);
    if (origin) localStorage.setItem(STORE_KEY, origin);
    else localStorage.removeItem(STORE_KEY);
  } catch {
    // storage-denied (private mode etc.) — the picker just will not stick
  }
}

/** The axios baseURL for this runtime. The browser keeps the byte-for-byte
 *  relative `/api` it has always used (same-origin, no CORS anywhere); the
 *  app gets an absolute URL because its own origin is not the server's. */
export function resolveApiBase(): string {
  const fromEnv = import.meta.env.VITE_API_BASE_URL;
  if (fromEnv) return fromEnv;
  if (!isNativeApp()) return '/api';
  const origin = getStoredServer();
  // No server chosen yet: still return a same-origin base so requests fail
  // as a normal network error rather than throwing at module load — the
  // launcher shows the picker before any API call is made.
  return origin ? `${origin}/api` : '/api';
}
