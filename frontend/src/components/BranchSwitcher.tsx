import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { listBranches } from '../api/settings';
import { useAuth } from '../auth/AuthContext';
import { getActiveBranchId, setActiveBranchId } from '../lib/branch';

/**
 * The branch switcher — one pick, the whole app follows.
 *
 * It lives in the global header (`.topbar-nav`) rather than the page topbar
 * so it is reachable on the bare POS screen too, where there is no page
 * topbar at all.
 *
 * Changing it stores the choice (localStorage + memory) and DROPS every cached
 * query: the header rides on every request from here on, so all reads and
 * writes land on the new branch — dashboard KPIs, orders, tables, printers,
 * stock via its warehouse, and documents created from now on. The server
 * independently validates the header against the caller's company, so a stale
 * or forged value can never reach another tenant's or another location's data.
 *
 * Rendered only when there is more than one active branch: with a single
 * location there is nothing to switch to, and a dead control is noise.
 */
export function BranchSwitcher() {
  const { session } = useAuth();
  const queryClient = useQueryClient();
  const branchesQuery = useQuery({ queryKey: ['branches'], queryFn: listBranches, enabled: !!session });
  const branches = (branchesQuery.data ?? []).filter((b) => b.isActive);
  const [value, setValue] = useState<string>(() => getActiveBranchId() ?? session?.defaultBranchId ?? '');

  // Two corrections, both cheap: seed a missing choice from the user's
  // default, and abandon a stored choice that no longer exists (branch
  // retired/deleted) so the UI never claims a branch the server will
  // quietly reject.
  useEffect(() => {
    if (!session) return;
    const stored = getActiveBranchId();
    if (!stored) {
      if (session.defaultBranchId) {
        setActiveBranchId(session.defaultBranchId);
        setValue(session.defaultBranchId);
      }
      return;
    }
    if (branchesQuery.data && !branchesQuery.data.some((b) => b.id === stored)) {
      setActiveBranchId(session.defaultBranchId ?? null);
      setValue(session.defaultBranchId ?? '');
    }
  }, [session, branchesQuery.data]);

  if (branches.length <= 1) return null;

  const change = (id: string) => {
    setActiveBranchId(id);
    setValue(id);
    // Clear the cache AND reload: the switch has to reach both the query
    // cache and the AuthContext session object (which every
    // `session.defaultBranchId` reader follows). A half-switched POS screen
    // showing mixed-branch data would be worse than a half-second reload —
    // after it, the new header rides on every request.
    queryClient.clear();
    window.location.reload();
  };

  return (
    <select
      className="input"
      title="Working branch — dashboard, sales, stock and new documents follow this"
      style={{ width: 168, padding: '5px 8px', fontSize: 12, flexShrink: 0 }}
      value={value}
      onChange={(e) => change(e.target.value)}
    >
      {branches.map((b) => (
        <option key={b.id} value={b.id}>
          {b.isPrimary ? `⌂ ${b.name}` : b.name}
        </option>
      ))}
    </select>
  );
}
