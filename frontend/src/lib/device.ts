// Per-device identity for the POS terminal lock (backend: DeviceBindingService,
// the X-Device-Id header). The POS gate uses this UUID to register "this
// browser = Counter 2" once; every session, order and payout that device
// creates is then checked against that binding server-side, so two counters
// can't silently bill as the same register and mix drawers in Day End.
//
// localStorage (NOT sessionStorage) on purpose: the identity must survive
// browser restarts — a counter PC reboot must not re-prompt for
// registration. This is a lock against mis-assignment, not a security
// boundary: the backend treats a missing header as a legacy client.
const DEVICE_ID_KEY = 'masterpos.deviceId';

/** This browser's stable device id, minted on first use. */
export function getDeviceId(): string {
  try {
    let id = localStorage.getItem(DEVICE_ID_KEY);
    if (!id) {
      id = mintId();
      localStorage.setItem(DEVICE_ID_KEY, id);
    }
    return id;
  } catch {
    // Storage denied (private browsing, quota): fall back to an ephemeral
    // id — every load registers afresh, which is annoying but correct.
    return mintId();
  }
}

function mintId(): string {
  // crypto.randomUUID exists only in secure contexts; the counter runs over
  // plain http://<server>:5285 on the LAN, which is NOT one — so fall back
  // to getRandomValues (available in insecure contexts) and build a v4 UUID.
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  const bytes = new Uint8Array(16);
  if (typeof crypto !== 'undefined' && typeof crypto.getRandomValues === 'function') {
    crypto.getRandomValues(bytes);
  } else {
    for (let i = 0; i < 16; i++) bytes[i] = Math.floor(Math.random() * 256);
  }
  bytes[6] = (bytes[6] & 0x0f) | 0x40; // version 4
  bytes[8] = (bytes[8] & 0x3f) | 0x80; // variant 10
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}