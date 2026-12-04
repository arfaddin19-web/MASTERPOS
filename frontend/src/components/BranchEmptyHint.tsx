import { useQuery } from '@tanstack/react-query';
import { listBranches } from '../api/settings';
import { useAuth } from '../auth/AuthContext';
import { getActiveBranchId } from '../lib/branch';

/**
 * Guidance shown when a screen has nothing to show BECAUSE the branch is new
 * rather than because the user typed a filter that matched nothing.
 *
 * Without this, switching to a freshly created branch (especially one created
 * with "copy catalogue" unticked) looks identical to a broken app: "No
 * products match." with no hint that the branch simply has no items yet — or
 * that they can be pulled across in one click.
 *
 * Renders NOTHING when the emptiness has an ordinary explanation (the primary
 * branch, a single-branch install, a search that matched nothing, or a list
 * that is still loading), so it can be dropped into any empty state safely.
 */
export function BranchEmptyHint({ empty, hasRows, what, cta }: {
  /** True when the list currently renders no rows. */
  empty: boolean;
  /** True when the underlying data DOES have rows — i.e. the emptiness is a
   *  search/filter artefact, not a branch with nothing in it. The hint must
   *  stay out of the way then, since the branch isn't the explanation. */
  hasRows: boolean;
  /** Plural noun for the missing records, e.g. "items", "parties". */
  what: string;
  /** Where the user should go to fix it. */
  cta: string;
}) {
  const { session } = useAuth();
  const branchesQuery = useQuery({ queryKey: ['branches'], queryFn: listBranches });

  const activeId = getActiveBranchId() ?? session?.defaultBranchId ?? null;
  const branches = branchesQuery.data ?? [];
  const active = branches.find((b) => b.id === activeId);

  // Ordinary emptiness: rows exist (a filter hid them), no branch context, the
  // primary branch (where "no items yet" is just first-run), or still loading.
  if (!empty || hasRows || !active || active.isPrimary) return null;

  return (
    <div className="empty-state" style={{ textAlign: 'left', padding: '18px 20px' }}>
      <div style={{ fontWeight: 600, marginBottom: 4 }}>
        {active.name} has no {what} yet.
      </div>
      <div className="muted" style={{ fontSize: 12.5, lineHeight: 1.6 }}>
        Each branch keeps its own {what}, so nothing carries over from another location
        automatically. {cta} — or open{' '}
        <b>Settings &rarr; Business Profile &rarr; Branches</b> and press{' '}
        <b>Fill from primary</b> to copy them across from the main branch in one click.
      </div>
    </div>
  );
}
