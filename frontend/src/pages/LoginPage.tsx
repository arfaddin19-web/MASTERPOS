import { useEffect, useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { sessionCanView, useAuth } from '../auth/AuthContext';
import { requestPasswordReset, resetPasswordWithCode } from '../api/auth';
import { apiErrorMessage } from '../api/client';
import { getAppInfo } from '../api/appInfo';
import { getLicense, type LicenseState } from '../api/license';
import { LicenseLock } from '../components/LicenseLock';
import { LicenseWarningBanner } from '../components/LicenseWarningBanner';
import { landingPath } from '../lib/landing';
import { IS_CANTEEN } from '../lib/edition';
import { DEFAULT_SERVER, getStoredServer, isNativeApp, setStoredServer } from '../lib/serverOrigin';

/** Show/hide adornment for the password box. Feather-style strokes so they
 *  match the other inline SVGs on this screen (the server-address gear). */
const EYE_SVG = (
  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
    <circle cx="12" cy="12" r="3" />
  </svg>
);

const EYE_OFF_SVG = (
  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" />
    <path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" />
    <path d="M14.12 14.12a3 3 0 1 1-4.24-4.24" />
    <path d="M1 1l22 22" />
  </svg>
);

export function LoginPage() {
  const { login, isAuthenticated, session } = useAuth();
  const navigate = useNavigate();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [showServer, setShowServer] = useState(false);
  // Reveal the password while typing (a long random password is easy to get
  // wrong on the first try and there is no "confirm" field to catch it).
  const [showPassword, setShowPassword] = useState(false);
  // Self-service recovery: ask for an emailed code, then trade it for a new
  // password. 'admin' is the fallback section -- the reset that needs no email
  // at all -- and 'done' is the confirmation. Only usable once Auth:Smtp is
  // configured; until then the server answers with one uniform "not
  // configured" error, which is exactly why the admin fallback is one tap away.
  const [showForgot, setShowForgot] = useState(false);
  const [forgotStep, setForgotStep] = useState<'request' | 'verify' | 'done'>('request');
  const [forgotAdmin, setForgotAdmin] = useState(false);
  const [resetUsername, setResetUsername] = useState('');
  const [resetCode, setResetCode] = useState('');
  const [resetNew, setResetNew] = useState('');
  const [resetConfirm, setResetConfirm] = useState('');
  const [resetMsg, setResetMsg] = useState<string | null>(null);
  const [resetErr, setResetErr] = useState<string | null>(null);
  const [resetBusy, setResetBusy] = useState(false);
  const [license, setLicense] = useState<LicenseState | null>(null);
  // THERE IS NO ORGANISATION-CODE FIELD ANY MORE (owner decision 2026-12-06,
  // superseding the D4 "show it on both hosts" approach).
  //
  // Every cloud client gets their own address -- clienta.mpossoftware.com.np
  // -- and CloudTenantResolver reads the FIRST DNS label as the tenant, so the
  // URL already IS the org code. A local install is single-company and never
  // needed one. Two fields, identical on both hosts, nothing to type but a
  // username and password.
  //
  // Mode still matters for ONE thing: a Cloud host that names no tenant
  // (apex, bare IP, unknown label) cannot resolve a company at all, so the
  // form must say so instead of letting someone type into a login that can
  // only ever answer "Organisation code is required."
  const [mode, setMode] = useState<'OnPrem' | 'Cloud'>('OnPrem');
  // Branded-host tenant: the address the browser opened names the business.
  const [hostOrg, setHostOrg] = useState<{ slug: string; name: string } | null>(null);
  // This install's own company, used only for the "Signing in to …" line so
  // a local login reads the same as a branded cloud one. The slug is NOT
  // used: local login is username-only and the field it used to fill is gone.
  const [localOrgName, setLocalOrgName] = useState<string | null>(null);
  const [host, setHost] = useState(() => {
    const saved = localStorage.getItem('masterpos.server');
    if (saved) return saved;
    // In the installed app (step 2) the page's own host is Capacitor's
    // https://localhost, which is meaningless as a server address — offer the
    // cloud instead. The browser keeps its original behaviour: this tab IS
    // already on the server, so default to the machine it was loaded from.
    if (isNativeApp()) return DEFAULT_SERVER;
    return window.location.port ? window.location.host : `${window.location.hostname}:5285`;
  });

  // The SPA must render the license screen (not the form) when the site has
  // no valid license. Failure to reach the API (server down) leaves the form
  // up — a flat-out blocked site still wants the login form to at least fail
  // with a real error on submit rather than a spinning lock.
  useEffect(() => {
    getLicense()
      .then(setLicense)
      .catch(() => setLicense(null));
  }, []);

  // First run of the INSTALLED app: nothing has chosen a server yet, so the
  // API base is still the meaningless https://localhost. Open the server
  // picker straight away instead of showing a form whose calls will all fail
  // -- this screen IS the app's launcher. In the browser there is nothing to
  // pick: the page was already served by the server it should talk to.
  useEffect(() => {
    if (isNativeApp() && !getStoredServer()) setShowServer(true);
  }, []);

  // A returned `org` means THIS host names a tenant → branded login, and the
  // form says whose workspace it is. Otherwise `localOrgName` is this
  // install's own company, which gives a local login the same "Signing in
  // to …" line a branded cloud one has. A failed fetch just leaves both
  // unset; the server still enforces whichever mode it actually runs.
  useEffect(() => {
    getAppInfo()
      .then((info) => {
        setMode(info.mode);
        if (info.org) setHostOrg({ slug: info.org, name: info.orgName || info.org });
        if (info.localOrgName) setLocalOrgName(info.localOrgName);
      })
      .catch(() => setMode('OnPrem'));
  }, []);

  // The license screen must win over every other branch: when the site is
  // blocked there is nothing to authenticate into, and letting a stale
  // session redirect first would bounce back into the blocked app forever.
  if (license?.blockRequests) {
    return <LicenseLock state={license} onApplied={setLicense} />;
  }

  if (isAuthenticated) return <Navigate to={landingPath((f) => sessionCanView(session, f))} replace />;

  // Whose workspace this form can actually enter. A branded Cloud host knows
  // (the URL says so); a local install knows (single company). A Cloud host
  // that names NO tenant cannot log in at all, so it must not claim to be
  // signing into anyone — naming the install's only company next to "this
  // address can't sign anyone in" reads as a straight contradiction.
  const workspaceName = hostOrg ? hostOrg.name : mode !== 'Cloud' ? localOrgName : null;

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      // No org value exists to send any more. On a branded host the server
      // resolves the tenant from the request's own Host header; we ALSO send
      // the slug so the login survives any proxy that rewrites Host. On a
      // local install neither is set and the payload is byte-for-byte
      // { username, password } -- the original contract.
      const signedIn = await login(username, password, hostOrg?.slug);
      navigate(landingPath((f) => sessionCanView(signedIn, f)), { replace: true });
    } catch (err) {
      setError(apiErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }

  function openForgot() {
    setShowForgot(true);
    setForgotStep('request');
    setForgotAdmin(false);
    setResetMsg(null);
    setResetErr(null);
    setResetCode('');
    setResetNew('');
    setResetConfirm('');
    // Start from whatever is already typed in the sign-in form.
    if (!resetUsername.trim()) setResetUsername(username.trim());
  }

  // NOTE: these steps use a <div> + onClick rather than a <form onSubmit>.
  // The panel renders INSIDE the sign-in card, which is itself a <form> -- a
  // nested <form> is invalid HTML, and the browser then performs a NATIVE
  // submission (a bare GET back to /login?) instead of running the handler,
  // which reloaded the page and threw the panel away. Enter still submits via
  // the keydown handlers on the inputs below.
  async function handleRequestCode() {
    setResetErr(null);
    setResetMsg(null);
    setResetBusy(true);
    try {
      setResetMsg(await requestPasswordReset(resetUsername, hostOrg?.slug));
      setForgotStep('verify');
    } catch (err) {
      setResetErr(apiErrorMessage(err));
    } finally {
      setResetBusy(false);
    }
  }

  async function handleVerifyReset() {
    setResetErr(null);
    setResetMsg(null);
    if (resetNew !== resetConfirm) {
      setResetErr('The two new passwords do not match.');
      return;
    }
    setResetBusy(true);
    try {
      setResetMsg(await resetPasswordWithCode(resetUsername, resetCode, resetNew, hostOrg?.slug));
      setForgotStep('done');
    } catch (err) {
      setResetErr(apiErrorMessage(err));
    } finally {
      setResetBusy(false);
    }
  }

  function handleServerConnect(e: FormEvent) {
    e.preventDefault();
    let h = host.trim().replace(/^https?:\/\//i, '').replace(/\/+$/, '');
    if (!h) return;
    if (isNativeApp()) {
      // Installed app: its own origin is Capacitor's https://localhost and is
      // NOT the server, so "same host" never matches and navigating to the
      // typed address would leave the bundled UI behind. Store the choice and
      // reload — the app boots again, reads the new base and talks to it.
      // (api/client.ts resolves this at load, which is why a reload and not
      // a state change is the whole mechanism.)
      setStoredServer(h);
      window.location.reload();
      return;
    }
    if (h === window.location.host) {
      setShowServer(false);
      return;
    }
    localStorage.setItem('masterpos.server', h);
    window.location.assign(`${window.location.protocol}//${h}/`);
  }

  return (
    <div className="login-wrap">
      <LicenseWarningBanner state={license} fixed />
      <div className="login-panel-left">
        <div className="brand" style={{ position: 'relative' }}>
          <img src="/login-banner.png" alt={IS_CANTEEN ? 'MPOS CMS — Canteen Management Software.' : 'MPOS — Smarter Management. Better Business.'} className="login-banner" draggable={false} />
        </div>
        <div>
          <div className="login-headline">
            Command your business —<br />
            sales, stock &amp; <em>payroll</em>,<br />
            in one ledger.
          </div>
          <div className="login-lede">
            {IS_CANTEEN
              ? 'Canteen ordering, stock and counter billing built for kitchens that run tight service across every counter, every shift, every rupee.'
              : 'Point of Sale, ERP and Workforce management built for retailers who run tight operations across every branch, every shift, every rupee.'}
          </div>
        </div>
        <div className="login-stats">
          <div>
            <div className="login-stat-num">1</div>
            <div className="login-stat-label">Local Install</div>
          </div>
          <div>
            <div className="login-stat-num">10</div>
            <div className="login-stat-label">Modules Live</div>
          </div>
          <div>
            <div className="login-stat-num">100%</div>
            <div className="login-stat-label">Your Data, Your Server</div>
          </div>
        </div>
      </div>

      <div className="login-panel-right">
        <form className="login-form-card" onSubmit={handleSubmit}>
          <div className="form-eyebrow">Welcome back</div>
          <div className="form-title">Sign in to your workspace</div>
          <div className="form-sub">
            {workspaceName ? (
              <>
                Signing in to <b>{workspaceName}</b>
              </>
            ) : (
              'Enter your credentials to continue.'
            )}
          </div>

          {/* Cloud, and this host names no tenant (apex, bare IP, unknown
              label): the server can only answer "Organisation code is
              required" and there is no field to type one into any more, so
              say where to go instead of letting someone fail on submit.
              Local is never in this state — single company, username-only. */}
          {mode === 'Cloud' && !hostOrg && (
            <div className="error-text">
              This address can&rsquo;t sign anyone in. Open your own MasterPOS address instead — for
              example <b>clienta.mpossoftware.com.np</b>.
            </div>
          )}

          <div className="field">
            <label htmlFor="username">Username</label>
            <input
              id="username"
              className="input"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              autoComplete="username"
              autoFocus
              required
            />
          </div>
          <div className="field">
            <label htmlFor="password">Password</label>
            <div className="input-affix">
              <input
                id="password"
                type={showPassword ? 'text' : 'password'}
                className="input"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                autoComplete="current-password"
                required
              />
              <button
                type="button"
                className="input-affix-btn"
                onClick={() => setShowPassword((v) => !v)}
                aria-label={showPassword ? 'Hide password' : 'Show password'}
                aria-pressed={showPassword}
                title={showPassword ? 'Hide password' : 'Show password'}
              >
                {showPassword ? EYE_OFF_SVG : EYE_SVG}
              </button>
            </div>
            <div className="login-forgot-row">
              <button type="button" className="login-forgot-link" onClick={openForgot}>
                Forgot password?
              </button>
            </div>
          </div>

          {showForgot && (
            <div className="login-forgot" role="note">
              <div className="login-forgot-title">
                {forgotStep === 'done'
                  ? 'Password updated'
                  : forgotAdmin
                    ? 'Reset with an administrator'
                    : forgotStep === 'request'
                      ? 'Reset your password'
                      : 'Enter your code'}
              </div>

              {forgotAdmin ? (
                <>
                  <div className="login-forgot-lede">
                    No email needed: an administrator can set a new password for you.
                  </div>
                  <ol>
                    <li>Ask an administrator to sign in.</li>
                    <li>
                      Open the <b>Users</b> section in the top navigation, then <b>Users</b>.
                    </li>
                    <li>
                      Select your account, type a new password under <b>Reset password</b>, then
                      press <b>Reset</b>.
                    </li>
                  </ol>
                  <button type="button" className="btn btn-ghost" onClick={() => setForgotAdmin(false)}>
                    Back
                  </button>
                </>
              ) : forgotStep === 'request' ? (
                <div>
                  <div className="login-forgot-lede">
                    We&rsquo;ll email a code to the address on your user profile.
                  </div>
                  <div className="field" style={{ marginBottom: 10 }}>
                    <label htmlFor="reset-username">Username</label>
                    <input
                      id="reset-username"
                      className="input"
                      value={resetUsername}
                      onChange={(e) => setResetUsername(e.target.value)}
                      onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); handleRequestCode(); } }}
                      autoComplete="username"
                      required
                    />
                  </div>
                  {resetErr && <div className="error-text">{resetErr}</div>}
                  <button type="button" className="btn btn-primary btn-block" onClick={handleRequestCode} disabled={resetBusy}>
                    {resetBusy ? <span className="spinner" /> : 'Email me a code'}
                  </button>
                  <div className="login-forgot-alt">
                    <button type="button" className="login-forgot-link" onClick={() => { setForgotAdmin(true); setResetErr(null); }}>
                      Use an administrator reset instead
                    </button>
                    <button type="button" className="login-forgot-link" onClick={() => setShowForgot(false)}>
                      Close
                    </button>
                  </div>
                </div>
              ) : forgotStep === 'verify' ? (
                <div>
                  {resetMsg && <div className="login-forgot-ok">{resetMsg}</div>}
                  <div className="field" style={{ marginBottom: 10 }}>
                    <label htmlFor="reset-code">Code from your email</label>
                    <input
                      id="reset-code"
                      className="input"
                      inputMode="numeric"
                      autoComplete="one-time-code"
                      value={resetCode}
                      onChange={(e) => setResetCode(e.target.value)}
                      onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); handleVerifyReset(); } }}
                      required
                    />
                  </div>
                  <div className="field" style={{ marginBottom: 10 }}>
                    <label htmlFor="reset-new">New password</label>
                    <input
                      id="reset-new"
                      type="password"
                      className="input"
                      value={resetNew}
                      onChange={(e) => setResetNew(e.target.value)}
                      onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); handleVerifyReset(); } }}
                      autoComplete="new-password"
                      required
                    />
                  </div>
                  <div className="field" style={{ marginBottom: 10 }}>
                    <label htmlFor="reset-confirm">Repeat new password</label>
                    <input
                      id="reset-confirm"
                      type="password"
                      className="input"
                      value={resetConfirm}
                      onChange={(e) => setResetConfirm(e.target.value)}
                      onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); handleVerifyReset(); } }}
                      autoComplete="new-password"
                      required
                    />
                  </div>
                  {resetErr && <div className="error-text">{resetErr}</div>}
                  <button type="button" className="btn btn-primary btn-block" onClick={handleVerifyReset} disabled={resetBusy}>
                    {resetBusy ? <span className="spinner" /> : 'Set new password'}
                  </button>
                  <div className="login-forgot-alt">
                    <button
                      type="button"
                      className="login-forgot-link"
                      onClick={() => { setForgotStep('request'); setResetErr(null); setResetMsg(null); }}
                    >
                      Back
                    </button>
                    <button type="button" className="login-forgot-link" onClick={() => setShowForgot(false)}>
                      Close
                    </button>
                  </div>
                </div>
              ) : (
                <>
                  <div className="login-forgot-ok">{resetMsg}</div>
                  <button
                    type="button"
                    className="btn btn-primary btn-block"
                    onClick={() => { setShowForgot(false); setPassword(''); setResetCode(''); setResetNew(''); setResetConfirm(''); }}
                  >
                    Back to sign in
                  </button>
                </>
              )}
            </div>
          )}

          {error && <div className="error-text">{error}</div>}

          <button type="submit" className="btn btn-primary btn-block" disabled={loading} style={{ marginTop: 8 }}>
            {loading ? <span className="spinner" /> : 'Sign In'}
          </button>

          <div className="foot-note">Protected by role-based access &amp; audit trail</div>
        </form>
      </div>

      <div className="server-addr-wrap">
        <button type="button" className="server-addr-btn" onClick={() => setShowServer((v) => !v)} title="Change server address">
          <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <circle cx="12" cy="12" r="3" />
            <path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33h.09a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51h.09a1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82v.09a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z" />
          </svg>
          Server address
        </button>
      </div>

      {showServer && (
        <div className="login-server-pop">
          <form onSubmit={handleServerConnect}>
            <input
              id="server-host"
              className="input"
              value={host}
              onChange={(e) => setHost(e.target.value)}
              placeholder="192.168.1.50:5285"
              aria-label="IP address"
              autoComplete="off"
              spellCheck={false}
              autoFocus
            />
            <button type="submit" className="btn btn-primary btn-block" style={{ marginTop: 10 }}>Connect</button>
          </form>
        </div>
      )}
    </div>
  );
}
