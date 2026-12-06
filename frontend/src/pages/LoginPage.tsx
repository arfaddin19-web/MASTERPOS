import { useEffect, useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { sessionCanView, useAuth } from '../auth/AuthContext';
import { apiErrorMessage } from '../api/client';
import { getAppInfo } from '../api/appInfo';
import { getLicense, type LicenseState } from '../api/license';
import { LicenseLock } from '../components/LicenseLock';
import { LicenseWarningBanner } from '../components/LicenseWarningBanner';
import { landingPath } from '../lib/landing';
import { IS_CANTEEN } from '../lib/edition';
import { DEFAULT_SERVER, getStoredServer, isNativeApp, setStoredServer } from '../lib/serverOrigin';

export function LoginPage() {
  const { login, isAuthenticated, session } = useAuth();
  const navigate = useNavigate();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [org, setOrg] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [showServer, setShowServer] = useState(false);
  const [license, setLicense] = useState<LicenseState | null>(null);
  // Deployment mode is NOT what draws the org field any more (PARITY D4):
  // the field is shown on both hosts so the two login screens are the same
  // form. Mode only decides whether it is REQUIRED — Cloud demands an org
  // code server-side, OnPrem ignores whatever is in the box. Starts as
  // OnPrem, the shipped default, so a failed app-info call can never block
  // the form behind a value that was never fetched.
  const [mode, setMode] = useState<'OnPrem' | 'Cloud'>('OnPrem');
  // Branded-host tenant (server resolves the subdomain the browser opened):
  // when set, the org field is hidden — the client's URL already says which
  // business this is — and the form says whose workspace it is instead.
  // This, not the mode, is what hides the field.
  const [hostOrg, setHostOrg] = useState<{ slug: string; name: string } | null>(null);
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

  // Mode is cosmetic here: a failed fetch keeps OnPrem rendering (the server
  // still enforces whichever mode it actually runs — if Cloud demands an org
  // code the submit will say so via the API error below).
  // A returned `org` means THIS host names a tenant → branded login, field
  // hidden. Otherwise, a returned `localOrg` pre-fills the field with this
  // install's own code (D4: local draws the same form and simply knows what
  // to put in it) without ever overwriting something the operator typed.
  useEffect(() => {
    getAppInfo()
      .then((info) => {
        setMode(info.mode);
        if (info.org) setHostOrg({ slug: info.org, name: info.orgName || info.org });
        else if (info.localOrg) setOrg((prev) => prev || info.localOrg!);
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

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    setLoading(true);
    try {
      // Org is sent whenever the box has a value — the SAME submit in both
      // modes (D4), no mode fork in the form. Cloud validates it; OnPrem
      // accepts and ignores it (OnPremTenantResolver returns null), so a
      // local install that pre-filled its own code behaves byte-for-byte
      // like a blank one. On a branded host the server resolves the tenant
      // from the request's own Host header, and we ALSO send the slug so
      // the login survives any proxy that rewrites Host.
      const signedIn = await login(username, password, org.trim() || hostOrg?.slug || undefined);
      navigate(landingPath((f) => sessionCanView(signedIn, f)), { replace: true });
    } catch (err) {
      setError(apiErrorMessage(err));
    } finally {
      setLoading(false);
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
            {hostOrg ? (
              <>
                Signing in to <b>{hostOrg.name}</b>
              </>
            ) : (
              'Enter your credentials to continue.'
            )}
          </div>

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
          {/* D4: identical on both hosts. Only a branded host hides it —
              there the URL is the org code. `required` follows the mode
              because that is where the difference genuinely lives: Cloud
              refuses a login with no org, OnPrem ignores the box (a local
              install with no derived slug simply leaves it empty and still
              signs in). */}
          {!hostOrg && (
            <div className="field">
              <label htmlFor="org">Organisation code</label>
              <input
                id="org"
                className="input"
                value={org}
                onChange={(e) => setOrg(e.target.value)}
                placeholder="e.g. acme-cafe"
                autoComplete="organization"
                autoCapitalize="none"
                spellCheck={false}
                required={mode === 'Cloud'}
              />
            </div>
          )}
          <div className="field">
            <label htmlFor="password">Password</label>
            <input
              id="password"
              type="password"
              className="input"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              autoComplete="current-password"
              required
            />
          </div>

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
