import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react';
import { login as apiLogin } from '../api/auth';
import { setStoredToken } from '../api/client';
import { activeBranchId } from '../lib/branch';
import type { LoginResponse, RoleBillingPolicyDto } from '../api/types';

const SESSION_KEY = 'masterpos.session';

export type Session = Omit<LoginResponse, 'accessToken'>;

type PermissionAction = 'canView' | 'canCreate' | 'canEdit' | 'canDelete' | 'canPrint' | 'canApprove';

// Features that mark a role as back-office (owner/manager). Mirrors the
// backend's DefaultRolesService.EnsureDashboardPermissionsAsync grant rule.
const BACK_OFFICE_FEATURES = ['Report', 'User', 'Utility', 'BusinessSetting', 'AccountLedger'];

/** Whether a permission list grants `feature`/`action` — the same check
 *  useAuth().hasPermission does, usable on a fresh login response before the
 *  context state has re-rendered. */
export function permissionGranted(session: Session | null, feature: string, action: PermissionAction = 'canView'): boolean {
  if (!session) return false;
  const perm = session.permissions.find((p) => p.feature === feature);
  if (perm) return perm[action];

  // Backward compat: old sessions had module-level perms without `feature`.
  // If any permission object exists but none matches this feature, assume
  // the role is Admin-level (old format) and grant access.
  const hasAny = session.permissions.length > 0;
  const hasNewFormat = session.permissions.some((p) => !!p.feature);
  if (hasAny && !hasNewFormat) return true;

  // Transitional: a session cached before the Dashboard page existed has no
  // Dashboard row for any role — grant it to back-office roles (and the
  // Admin/Cashier defaults) so an owner isn't locked out until they re-login.
  if (feature === 'Dashboard' && hasNewFormat) {
    return session.roleName === 'Admin' || session.roleName === 'Cashier'
      || session.permissions.some((p) => p.canView && BACK_OFFICE_FEATURES.includes(p.feature ?? ''));
  }
  return false;
}

export function sessionCanView(session: Session | null, feature: string): boolean {
  return permissionGranted(session, feature, 'canView');
}

interface AuthContextValue {
  session: Session | null;
  isAuthenticated: boolean;
  login: (username: string, password: string, org?: string) => Promise<Session>;
  logout: () => void;
  setCompanyFlags: (flags: Partial<Pick<Session, 'payrollEnabled' | 'tdsEnabled' | 'billPrintingEnabled' | 'kitchenDisplayEnabled' | 'companyName' | 'businessType'>>) => void;
  hasPermission: (feature: string, action?: PermissionAction) => boolean;
  canView: (feature: string) => boolean;
  can: (feature: string, action: PermissionAction) => boolean;
  billing: RoleBillingPolicyDto | null;
}

const AuthContext = createContext<AuthContextValue | undefined>(undefined);

function loadSession(): Session | null {
  const raw = sessionStorage.getItem(SESSION_KEY);
  if (!raw) return null;
  try {
    return JSON.parse(raw) as Session;
  } catch {
    return null;
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<Session | null>(() => loadSession());

  const login = useCallback(async (username: string, password: string, org?: string) => {
    const response = await apiLogin(username, password, org);
    const { accessToken, ...rest } = response;
    setStoredToken(accessToken);
    sessionStorage.setItem(SESSION_KEY, JSON.stringify(rest));
    setSession(rest);
    return rest;
  }, []);

  const logout = useCallback(() => {
    setStoredToken(null);
    sessionStorage.removeItem(SESSION_KEY);
    setSession(null);
  }, []);

  const setCompanyFlags = useCallback(
    (flags: Partial<Pick<Session, 'payrollEnabled' | 'tdsEnabled' | 'billPrintingEnabled' | 'kitchenDisplayEnabled' | 'companyName' | 'businessType'>>) => {
      setSession((prev) => {
        if (!prev) return prev;
        const next = { ...prev, ...flags };
        sessionStorage.setItem(SESSION_KEY, JSON.stringify(next));
        return next;
      });
    },
    [],
  );

  const hasPermission = useCallback(
    (feature: string, action?: PermissionAction) => permissionGranted(session, feature, action ?? 'canView'),
    [session],
  );

  const canView = useCallback((feature: string) => hasPermission(feature, 'canView'), [hasPermission]);
  const can = useCallback(
    (feature: string, action: PermissionAction) => hasPermission(feature, action),
    [hasPermission],
  );

  const billing = session?.billing ?? null;

  // The session's branch means "the branch this terminal is working in", not
  // necessarily the one the user logged in with: the switcher overrides it
  // (lib/branch.ts) and the header derived from it rides on every request.
  // Derived fresh on every render so a switch applies to the very next read —
  // every call site that reads session.defaultBranchId then follows the
  // switch without needing to know the switcher exists.
  const effectiveSession = session
    ? { ...session, defaultBranchId: activeBranchId(session.defaultBranchId) }
    : null;

  const value = useMemo<AuthContextValue>(
    () => ({ session: effectiveSession, isAuthenticated: effectiveSession !== null, login, logout, setCompanyFlags, hasPermission, canView, can, billing }),
    [effectiveSession, login, logout, setCompanyFlags, hasPermission, canView, can, billing],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used within an AuthProvider');
  return ctx;
}
