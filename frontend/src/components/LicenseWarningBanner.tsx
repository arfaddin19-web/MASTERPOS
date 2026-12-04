import type { LicenseState } from '../api/license';
import { licenseWarning } from '../api/license';

/** Amber "license expires soon" banner. Used on the login page (fixed, top of
 * screen) and at the top of the dashboard. Accepts either the live license
 * state or a raw message string; renders nothing when there's nothing to warn. */
export function LicenseWarningBanner({ state, text, fixed }: { state?: LicenseState | null; text?: string; fixed?: boolean }) {
  const message = text ?? licenseWarning(state ?? null);
  if (!message) return null;
  return (
    <div className={`license-warn${fixed ? ' license-warn-fixed' : ''}`} role="status">
      <svg className="license-warn-ico" width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.9" strokeLinecap="round" strokeLinejoin="round">
        <path d="M12 9v4m0 4h.01M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" />
      </svg>
      <span>{message}</span>
    </div>
  );
}