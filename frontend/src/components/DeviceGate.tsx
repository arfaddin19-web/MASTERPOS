import { useState, type ReactNode } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { bindDevice, deviceBindingKey, fetchDeviceBinding } from '../api/devices';
import { listTerminals } from '../api/terminals';
import { apiErrorMessage } from '../api/client';
import type { TerminalDto } from '../api/types';

/**
 * POS registration gate — the multi-terminal lock's UI half.
 *
 * Wraps every POS route (/pos, /pos/order, /pos/billing): an unregistered
 * browser gets the "pick your register" screen instead of the POS, a bound
 * one renders normally with its terminal forced from the binding (the
 * backend enforces the same lock server-side on every session, order and
 * payout — hiding the picker is UX, not the boundary).
 *
 * A binding whose terminal was deactivated (or deleted — deletion releases
 * bindings) falls back to the same screen so a counter can never sit locked
 * to a ghost register with no way forward.
 */
export function DeviceGate({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const bindingQuery = useQuery({
    queryKey: deviceBindingKey,
    queryFn: fetchDeviceBinding,
    staleTime: 30_000,
    retry: 1,
  });
  const terminalsQuery = useQuery({
    queryKey: ['terminals', { active: true }],
    queryFn: () => listTerminals({ activeOnly: true }),
    staleTime: 30_000,
  });

  if (bindingQuery.isLoading || terminalsQuery.isLoading) {
    return (
      <div className="empty-state" style={{ height: '100vh' }}>
        <span className="spinner" />
      </div>
    );
  }

  if (bindingQuery.isError) {
    return (
      <div className="empty-state" style={{ height: '100vh' }}>
        <div style={{ maxWidth: 420, textAlign: 'center' }}>
          <div className="page-sub" style={{ marginBottom: 14 }}>
            Couldn&apos;t reach the server to look up this device&apos;s registration.
          </div>
          <button className="btn btn-primary" onClick={() => bindingQuery.refetch()}>
            Retry
          </button>
        </div>
      </div>
    );
  }

  const binding = bindingQuery.data ?? null;
  const activeTerminals = terminalsQuery.data ?? [];
  const activeNames = activeTerminals.map((t) => t.name);
  const boundTerminalIsActive = !!binding && activeNames.includes(binding.terminalName);
  // Never registered, or registered to a terminal that no longer exists/is no
  // longer active: (re-)register before the POS renders. An empty terminal
  // list while bound stays pass-through (server enforces anyway) so a
  // transient masters failure can't lock the counter out of billing.
  const needsRegistration = !binding
    || (terminalsQuery.isSuccess && activeNames.length > 0 && !boundTerminalIsActive);

  if (needsRegistration) {
    return (
      <RegisterScreen
        terminals={activeTerminals}
        terminalsError={terminalsQuery.isError}
        rebindFrom={binding?.terminalName ?? null}
        onRegistered={() => queryClient.invalidateQueries({ queryKey: deviceBindingKey })}
      />
    );
  }

  return <>{children}</>;
}

function RegisterScreen({ terminals, terminalsError, rebindFrom, onRegistered }: {
  terminals: TerminalDto[];
  terminalsError: boolean;
  /** The terminal this device WAS locked to when it's no longer usable. */
  rebindFrom: string | null;
  onRegistered: () => void;
}) {
  const [pick, setPick] = useState('');
  const [pin, setPin] = useState('');
  // Progressive disclosure: the first attempt goes without a PIN; the server
  // asks for one (400 mentioning "PIN") only when the Settings PIN is
  // configured and this action changes an existing lock — then the field
  // appears instead of demanding a PIN nobody was told about.
  const [pinRequired, setPinRequired] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const bindMutation = useMutation({
    mutationFn: () => bindDevice(pick, pinRequired && pin.trim() ? pin.trim() : undefined),
    onSuccess: () => onRegistered(),
    onError: (err) => {
      const message = apiErrorMessage(err);
      setError(message);
      if (/pin/i.test(message)) setPinRequired(true);
    },
  });

  return (
    <div
      style={{
        minHeight: '100vh',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        padding: 16,
      }}
    >
      <div className="card" style={{ width: '100%', maxWidth: 460 }}>
        <div className="card-head">
          <div className="card-title">
            {rebindFrom ? 'Re-register this device' : 'Register this device'}
          </div>
        </div>
        <div className="page-sub" style={{ marginTop: 4 }}>
          {rebindFrom ? (
            <>
              This counter was registered to <b>{rebindFrom}</b>, which is no longer
              available. Pick which register this PC <b>is now</b> — every session,
              bill and payout from this device will carry that name.
            </>
          ) : (
            <>
              Pick which register (PC) this is — every session, bill and payout from
              this device will carry that name, so two counters can never bill as
              the same register and mix drawers at Day End.
            </>
          )}
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 10, marginTop: 12 }}>
          <select
            className="input"
            value={pick}
            onChange={(e) => { setPick(e.target.value); setError(null); }}
          >
            <option value="">Select register…</option>
            {terminals.map((t) => (
              <option key={t.id} value={t.name}>{t.name}</option>
            ))}
          </select>

          {terminals.length === 0 && (
            <div className="muted" style={{ fontSize: 12 }}>
              {terminalsError
                ? 'Couldn\'t load the register list — retry once the server is reachable.'
                : 'No active terminals yet — add one under Settings → Terminals, then reload.'}
            </div>
          )}

          {pinRequired && (
            <input
              className="input"
              type="password"
              inputMode="numeric"
              autoComplete="off"
              placeholder="Settings PIN"
              value={pin}
              onChange={(e) => { setPin(e.target.value); setError(null); }}
            />
          )}

          {error && (
            <div style={{ color: 'var(--danger, #c62828)', fontSize: 12.5 }}>{error}</div>
          )}

          <button
            className="btn btn-primary"
            disabled={!pick || bindMutation.isPending}
            onClick={() => bindMutation.mutate()}
          >
            {bindMutation.isPending ? <span className="spinner" /> : 'Register'}
          </button>

          <div className="muted" style={{ fontSize: 11.5, lineHeight: 1.6 }}>
            This is asked once per browser on this PC. If someone registers the
            wrong register by accident, an admin can release the device under
            Settings → Terminals — the same prompt appears again.
          </div>
        </div>
      </div>
    </div>
  );
}

export default DeviceGate;