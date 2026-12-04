/**
 * Which branch the signed-in user is working in — the multi-branch switcher's
 * state (multi-branch, one business).
 *
 * Persisted in localStorage alongside `masterpos.server` / `masterpos.deviceId`
 * so a terminal keeps its branch across reloads and new tabs; sent on every
 * request as `X-Branch-Id`, where the server validates it against the caller's
 * company and falls back to the user's default branch when it is unknown,
 * foreign, inactive or simply absent.
 *
 * An in-memory copy backs the localStorage one so the switcher still works in
 * a storage-denied context (private browsing) — it just won't survive a
 * reload there.
 */
const KEY = 'masterpos.branchId';

let memory: string | null = null;

export function getActiveBranchId(): string | null {
  try {
    const stored = localStorage.getItem(KEY);
    if (stored !== null) memory = stored;
    return memory;
  } catch {
    return memory;
  }
}

export function setActiveBranchId(id: string | null) {
  memory = id;
  try {
    if (id) localStorage.setItem(KEY, id);
    else localStorage.removeItem(KEY);
  } catch {
    // storage denied — in-memory value still applies for this tab
  }
}

/**
 * The branch an operation should stamp or read: the switcher's active branch
 * when there is one, otherwise the user's default. Every call site that used
 * to read `session.defaultBranchId` now goes through here, so creating a
 * table, printer, warehouse or employee while switched to another branch
 * records it against THAT branch instead of the login default.
 */
export function activeBranchId(sessionBranchId?: string | null): string | null {
  return getActiveBranchId() ?? sessionBranchId ?? null;
}
