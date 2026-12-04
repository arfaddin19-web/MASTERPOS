import { useRef, useState } from 'react';
import { LICENSE_CONTACT, type LicenseState, uploadLicense } from '../api/license';
import { apiErrorMessage } from '../api/client';

/** Full-screen (well, full login-wrap) state shown when the site has no
 * valid license: the lock message + contact, and a way to apply a renewed
 * license.dat the vendor issued — no login required, used on the login page.
 * Also reused inline (compact) by the Settings → License tab. */
export function LicenseLock({ state, onApplied }: { state: LicenseState; onApplied: (next: LicenseState) => void }) {
  const fileRef = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const pick = () => fileRef.current?.click();

  const apply = async (file: File | undefined) => {
    if (!file) return;
    setBusy(true);
    setError(null);
    try {
      const next = await uploadLicense(file);
      onApplied(next);
      if (next.blockRequests) setError(next.message);
    } catch (err) {
      setError(apiErrorMessage(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="login-wrap license-lock-wrap">
      <div className="license-lock">
        <img src="/logo.png" alt="MPOS" className="brand-logo" draggable={false} />
        <div className="license-lock-icon">
          <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
            <rect x="4" y="11" width="16" height="10" rx="2" />
            <path d="M8 11V7a4 4 0 0 1 8 0v4" />
            <path d="M12 15v2.5" />
          </svg>
        </div>
        <h2>License required</h2>
        <p className="license-lock-msg">{state.message}</p>
        {state.licensedTo && <p className="license-lock-line"><strong>{state.licensedTo}</strong></p>}
        {state.expiresAt && <p className="license-lock-line">Expired: {state.expiresAt.slice(0, 10)}</p>}
        <p className="license-lock-contact">
          For renewal or activation please contact MPOS at <strong>{LICENSE_CONTACT}</strong>.
        </p>
        <input ref={fileRef} type="file" accept=".dat,.json,application/json" hidden
          onChange={(e) => apply(e.target.files?.[0])} />
        <button type="button" className="btn btn-ghost" style={{ fontSize: 12 }} disabled={busy} onClick={pick}>
          {busy ? <span className="spinner" /> : 'Apply renewed license file'}
        </button>
        {error && <p className="error-text" style={{ marginTop: 10 }}>{error}</p>}
      </div>
    </div>
  );
}