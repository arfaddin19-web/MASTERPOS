import { useEffect, useState, type ReactNode } from 'react';
import { apiErrorMessage } from '../api/client';
import { getSettingsPinStatus, setSettingsPin, verifySettingsPin } from '../api/settings';
import { useAuth } from '../auth/AuthContext';
import { Modal } from './Shared';

/** Numeric-only, 4–8 digits (mirrors the backend validation). */
function numericOnly(value: string) {
  return value.replace(/\D/g, '').slice(0, 8);
}

/**
 * Wraps the Settings content. Every time the page mounts (each entry into the
 * Settings tab) it re-checks the PIN and holds the content behind a lock card
 * until the company PIN is proved. Lets an authorized user plant the PIN on
 * the very first visit when none exists yet.
 */
export function SettingsPinGate({ children, onUnlockedChange }: { children: ReactNode; onUnlockedChange?: (unlocked: boolean) => void }) {
  const { can } = useAuth();
  const [checking, setChecking] = useState(true);
  const [configured, setConfigured] = useState(false);
  const [unlocked, setUnlocked] = useState(false);
  const [setup, setSetup] = useState(false);
  const [pin, setPin] = useState('');
  const [confirmPin, setConfirmPin] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const canEditSettings = can('BusinessSetting', 'canEdit');

  useEffect(() => {
    let alive = true;
    getSettingsPinStatus()
      .then((s) => { if (alive) { setConfigured(s.configured); setChecking(false); } })
      .catch((e) => { if (alive) { setError(apiErrorMessage(e)); setChecking(false); } });
    return () => { alive = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Tells the page shell whether to show the tab strip: the header tabs are
  // only meaningful once the PIN has been accepted.
  useEffect(() => { onUnlockedChange?.(unlocked); }, [unlocked, onUnlockedChange]);

  const submitUnlock = async () => {
    setBusy(true); setError(null);
    try {
      await verifySettingsPin({ pin });
      setUnlocked(true);
    } catch (e) { setError(apiErrorMessage(e)); }
    finally { setBusy(false); }
  };

  const submitSetup = async () => {
    if (numericOnly(pin).length < 4) { setError('PIN must be 4 to 8 digits.'); return; }
    if (pin !== confirmPin) { setError('PINs do not match.'); return; }
    setBusy(true); setError(null);
    try {
      await setSettingsPin({ currentPin: null, newPin: pin });
      setUnlocked(true);
    } catch (e) { setError(apiErrorMessage(e)); }
    finally { setBusy(false); }
  };

  if (unlocked) return <>{children}</>;

  return (
    <div style={{ display: 'flex', justifyContent: 'center', padding: '28px 0' }}>
      <div
        className="card"
        style={{
          width: '100%',
          maxWidth: 440,
          padding: '20px 22px',
          border: '1px solid var(--gold-soft, #e6c78a)',
          background: 'var(--gold-soft, #fffbed)',
        }}
      >
        {checking ? (
          <div className="muted" style={{ fontSize: 12.5 }}>Checking security pin…</div>
        ) : setup || !configured ? (
          <>
            <div style={{ fontWeight: 600, fontSize: 14.5 }}>Set a security pin for Settings</div>
            <div className="muted" style={{ fontSize: 12.5, margin: '6px 0 14px', lineHeight: 1.6 }}>
              From now on, opening Settings asks for this 4–8 digit pin. Only people who know it can change business
              settings.{canEditSettings ? '' : ' Ask a settings administrator to set it.'}
            </div>
            <input
              className="input" type="password" inputMode="numeric" autoFocus
              placeholder="New pin (4–8 digits)" value={pin} maxLength={8}
              onChange={(e) => setPin(numericOnly(e.target.value))}
              onKeyDown={(e) => { if (e.key === 'Enter') submitSetup(); }}
            />
            <input
              className="input" type="password" inputMode="numeric"
              placeholder="Repeat pin" value={confirmPin} maxLength={8}
              onChange={(e) => setConfirmPin(numericOnly(e.target.value))}
              onKeyDown={(e) => { if (e.key === 'Enter') submitSetup(); }}
              style={{ marginTop: 8 }}
            />
            {error && <div style={{ color: 'var(--danger, #c0392b)', fontSize: 12, marginTop: 8 }}>{error}</div>}
            {canEditSettings ? (
              <button className="btn btn-primary" style={{ marginTop: 12, width: '100%' }} disabled={busy} onClick={submitSetup}>
                {busy ? 'Setting…' : 'Set pin & open Settings'}
              </button>
            ) : (
              <div className="muted" style={{ fontSize: 11.5, marginTop: 10 }}>
                Only a settings administrator can set the pin.
              </div>
            )}
          </>
        ) : (
          <>
            <div style={{ fontWeight: 600, fontSize: 14.5 }}>Settings are locked</div>
            <div className="muted" style={{ fontSize: 12.5, margin: '6px 0 14px', lineHeight: 1.6 }}>
              Enter the Settings security pin to view and change business profile, fiscal year, printers and payments.
            </div>
            <input
              className="input" type="password" inputMode="numeric" autoFocus
              placeholder="Security pin" value={pin} maxLength={8}
              onChange={(e) => setPin(numericOnly(e.target.value))}
              onKeyDown={(e) => { if (e.key === 'Enter') submitUnlock(); }}
            />
            {error && <div style={{ color: 'var(--danger, #c0392b)', fontSize: 12, marginTop: 8 }}>{error}</div>}
            <button className="btn btn-primary" style={{ marginTop: 12, width: '100%' }} disabled={busy} onClick={submitUnlock}>
              {busy ? 'Checking…' : 'Unlock Settings'}
            </button>
          </>
        )}
      </div>
    </div>
  );
}

/** Change the company Settings PIN (owner-facing; from inside Settings). */
export function ChangeSettingsPinModal({ onClose }: { onClose: () => void }) {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState(false);

  const submit = async () => {
    if (numericOnly(next).length < 4) { setError('New PIN must be 4 to 8 digits.'); return; }
    if (next !== confirm) { setError('New PINs do not match.'); return; }
    setBusy(true); setError(null);
    try {
      await setSettingsPin({ currentPin: current, newPin: next });
      setSuccess(true);
    } catch (e) { setError(apiErrorMessage(e)); }
    finally { setBusy(false); }
  };

  return (
    <Modal title={success ? 'PIN changed' : 'Change Settings PIN'} onClose={onClose}>
      {success ? (
        <div style={{ padding: '0 2px 4px' }}>
          <div className="muted" style={{ fontSize: 12.5, margin: '4px 0 12px' }}>
            The Settings PIN has been updated. It's required again from the next time Settings is opened.
          </div>
          <button className="btn btn-primary" onClick={onClose}>Done</button>
        </div>
      ) : (
        <div style={{ padding: '0 2px 4px' }}>
          <div className="muted" style={{ fontSize: 12.5, margin: '4px 0 12px', lineHeight: 1.6 }}>
            Ask for your current pin first. Anyone who knows the current PIN can set a new one.
          </div>
          <input
            className="input" type="password" inputMode="numeric" autoFocus
            placeholder="Current pin" value={current} maxLength={8}
            onChange={(e) => setCurrent(numericOnly(e.target.value))}
          />
          <input
            className="input" type="password" inputMode="numeric"
            placeholder="New pin (4–8 digits)" value={next} maxLength={8}
            onChange={(e) => setNext(numericOnly(e.target.value))}
            style={{ marginTop: 8 }}
          />
          <input
            className="input" type="password" inputMode="numeric"
            placeholder="Repeat new pin" value={confirm} maxLength={8}
            onChange={(e) => setConfirm(numericOnly(e.target.value))}
            onKeyDown={(e) => { if (e.key === 'Enter') submit(); }}
            style={{ marginTop: 8 }}
          />
          {error && <div style={{ color: 'var(--danger, #c0392b)', fontSize: 12, marginTop: 8 }}>{error}</div>}
          <button className="btn btn-primary" style={{ marginTop: 12 }} disabled={busy} onClick={submit}>
            {busy ? 'Saving…' : 'Change PIN'}
          </button>
        </div>
      )}
    </Modal>
  );
}