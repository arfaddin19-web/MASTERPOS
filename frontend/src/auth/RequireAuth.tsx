import type { ReactNode } from 'react';
import { Navigate, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { PERMISSION_FEATURES } from '../api/types';
import { landingPath } from '../lib/landing';
import { IS_HOTEL } from '../lib/edition';

/** `feature` is one of the backend's page-level PermissionFeature codes
 * (Dashboard, Order, Product, Employee, …) — a role without canView on it gets
 * bounced to the first page it *can* open rather than the page rendering
 * anyway. AppShell already hides the nav link for the same case; this is what
 * stops someone from just typing the URL instead, since the backend's own
 * [Authorize] only checks "logged in", not per-page permission — this route
 * guard is the only place that's actually enforced today.
 *
 * `module` is a legacy fallback (section name): it passes if ANY page feature
 * in that section is viewable. `anyFeature` is the explicit form of the same
 * idea for a list of specific codes — the merged Chart of Accounts screen
 * passes if the role canView any of the per-tier ledger codes. `payroll`
 * additionally requires the company to have payroll enabled;
 * `kitchenDisplay` requires the Kitchen Display module switch (Settings →
 * Modules) to be on. Omitted for routes every authenticated user can reach
 * regardless of role (Login itself); the Dashboard is now feature-guarded too,
 * so order-only roles (Waiter) are kept off it. */
export function RequireAuth({ children, module, feature, anyFeature, payroll, kitchenDisplay }: { children: ReactNode; module?: string; feature?: string; anyFeature?: string[]; payroll?: boolean; kitchenDisplay?: boolean }) {
  const { isAuthenticated, hasPermission, session } = useAuth();
  const location = useLocation();

  if (!isAuthenticated) return <Navigate to="/login" replace />;

  // Hotel screens exist only in the Hotel edition. The POS build still carries
  // the hotel permissions (seeded to Admin), so this guard — not the role —
  // is what keeps a restaurant install off /front-desk and /hotel routes.
  const hotelRoute =
    module === 'Hotel' ||
    (feature ?? '').startsWith('Hotel') ||
    (anyFeature ?? []).some((f) => f.startsWith('Hotel'));

  const denied =
    (!!feature && !hasPermission(feature, 'canView')) ||
    (!!anyFeature && !anyFeature.some((f) => hasPermission(f, 'canView'))) ||
    (!!module && !PERMISSION_FEATURES.some((f) => f.module === module && hasPermission(f.feature, 'canView'))) ||
    (hotelRoute && !IS_HOTEL) ||
    (payroll === true && session?.payrollEnabled === false) ||
    (kitchenDisplay === true && session?.kitchenDisplayEnabled === false);

  if (!denied) return <>{children}</>;

  const target = landingPath((f) => hasPermission(f, 'canView'));
  if (target === location.pathname) {
    // The role can't open this URL and its landing page is this same URL —
    // show a plain denial instead of looping.
    return (
      <div className="empty-state" style={{ height: '100vh' }}>
        Your role doesn&apos;t have access to this page.
      </div>
    );
  }
  return <Navigate to={target} replace />;
}
