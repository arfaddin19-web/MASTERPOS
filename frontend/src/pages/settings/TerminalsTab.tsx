import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createTerminal, deleteTerminal, listTerminals, setTerminalActive, renameTerminal } from '../../api/terminals';
import { listDeviceBindings, releaseDevice } from '../../api/devices';
import { fetchPrintAgents, mintEnrollmentCode } from '../../api/printAgent';
import { getCompanyProfile } from '../../api/settings';
import { apiErrorMessage } from '../../api/client';
import type { DeviceBindingDto, PrintAgentStatusDto, TerminalDto } from '../../api/types';
import { Banner, Switch, useBanner } from '../../components/Shared';

function TerminalRow({
  terminal,
  saving,
  onRename,
  onToggle,
  onDelete,
}: {
  terminal: TerminalDto;
  saving: boolean;
  onRename: (name: string) => void;
  onToggle: () => void;
  onDelete: () => void;
}) {
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(terminal.name);

  return (
    <div className="util-row">
      <div style={{ flex: 1, minWidth: 0 }}>
        {editing ? (
          <div className="field-row" style={{ gap: 8 }}>
            <input
              className="input"
              value={draft}
              maxLength={50}
              onChange={(e) => setDraft(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && draft.trim() && draft.trim() !== terminal.name) onRename(draft.trim());
              }}
              autoFocus
            />
            <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 11.5 }} disabled={saving || !draft.trim() || draft.trim() === terminal.name} onClick={() => onRename(draft.trim())}>
              Save
            </button>
          </div>
        ) : (
          <>
            <div className="util-name">{terminal.name}</div>
            <div className="util-sub">{terminal.isActive ? 'Active' : 'Inactive'}</div>
          </>
        )}
      </div>
      <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
        <button
          className="btn"
          style={{ padding: '6px 10px', fontSize: 11.5 }}
          disabled={saving}
          onClick={() => {
            if (editing) setDraft(terminal.name);
            setEditing((e) => !e);
          }}
        >
          {editing ? 'Cancel' : 'Rename'}
        </button>
        <button
          className="btn btn-danger"
          style={{ padding: '6px 10px', fontSize: 11.5 }}
          disabled={saving}
          onClick={() => onDelete()}
        >
          Remove
        </button>
        <Switch on={terminal.isActive} onToggle={onToggle} />
      </div>
    </div>
  );
}

export function TerminalsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [newName, setNewName] = useState('');

  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const branchId = profileQuery.data?.branchId ?? '';

  const terminalsQuery = useQuery({
    queryKey: ['terminals'],
    queryFn: () => listTerminals(),
    enabled: !!branchId,
  });

  // Every registered counter PC (the device↔register lock the POS gate
  // creates). Release is the admin fix for a counter registered to the wrong
  // register: its POS falls back to the registration prompt on next visit.
  const devicesQuery = useQuery({
    queryKey: ['device-bindings'],
    queryFn: listDeviceBindings,
  });

  // Phase 3 print agents (protocol §9): heartbeat status, refreshed every
  // 30 s so the Online flag tracks a polling agent without a manual reload.
  const agentsQuery = useQuery({
    queryKey: ['print-agents'],
    queryFn: fetchPrintAgents,
    refetchInterval: 30_000,
  });

  const mintMutation = useMutation({
    mutationFn: (name: string) => mintEnrollmentCode({ branchId, name }),
    onSuccess: (res) => {
      queryClient.invalidateQueries({ queryKey: ['print-agents'] });
      // The plaintext code exists exactly once (the server keeps a hash) —
      // it has to go into the banner the moment it arrives (protocol §4.2).
      succeed(`Enrollment code for "${res.name}" — valid 24h, works once: ${res.code}`);
    },
    onError: fail,
  });

  const releaseMutation = useMutation({
    mutationFn: ({ id, pin }: { id: string; pin?: string }) => releaseDevice(id, pin),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['device-bindings'] });
      succeed('Device released — its POS will ask to register again.');
    },
    onError: (err, vars) => {
      const message = apiErrorMessage(err);
      // The server demands the Settings PIN for changes once one is
      // configured: prompt once and retry with it, show anything else.
      if (/pin/i.test(message) && !vars.pin) {
        const entered = window.prompt('This change requires the Settings PIN:');
        if (entered) {
          releaseMutation.mutate({ id: vars.id, pin: entered });
          return;
        }
      }
      fail(message);
    },
  });

  const addMutation = useMutation({
    mutationFn: (name: string) => createTerminal({ branchId, name }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['terminals'] });
      setNewName('');
      succeed('Terminal added.');
    },
    onError: fail,
  });

  const renameMutation = useMutation({
    mutationFn: ({ id, name }: { id: string; name: string }) => renameTerminal(id, name),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['terminals'] });
      succeed('Terminal renamed.');
    },
    onError: fail,
  });

  const activeMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => setTerminalActive(id, isActive),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['terminals'] });
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => deleteTerminal(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['terminals'] });
      succeed('Terminal removed.');
    },
    onError: fail,
  });

  const terminals = terminalsQuery.data ?? [];

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="card" style={{ maxWidth: 860 }}>
        <div className="card-head">
          <div className="card-title">Terminals</div>
        </div>
        <div className="page-sub" style={{ marginTop: 4 }}>
          A terminal is a POS register on the floor (e.g. Counter 1, Bar). Cashiers pick theirs from the POS header,
          and every bill, session and payout carries that same exact name — so there are no typo-created phantom
          terminals at Day End. Sessions can only open on an active terminal.
        </div>
        <div style={{ marginTop: 8 }}>
          {terminals.length === 0 && !terminalsQuery.isLoading && <div className="page-sub">No terminals yet. Add the first one below.</div>}
          {(terminalsQuery.isLoading || profileQuery.isLoading) && <div className="page-sub">Loading…</div>}
          {terminals.map((t) => (
            <TerminalRow
              key={t.id}
              terminal={t}
              saving={renameMutation.isPending || activeMutation.isPending || deleteMutation.isPending}
              onRename={(name) => renameMutation.mutate({ id: t.id, name })}
              onToggle={() => activeMutation.mutate({ id: t.id, isActive: !t.isActive })}
              onDelete={() => {
                if (window.confirm(`Remove terminal "${t.name}"? This only works if it has no history yet — otherwise deactivate it.`)) {
                  deleteMutation.mutate(t.id);
                }
              }}
            />
          ))}
        </div>
      </div>

      <div className="card" style={{ maxWidth: 860, marginTop: 14 }}>
        <div className="card-head">
          <div className="card-title">Add a terminal</div>
        </div>
        <div className="field-row">
          <input
            className="input"
            value={newName}
            onChange={(e) => setNewName(e.target.value)}
            placeholder="e.g. Counter 1, Bar, Takeaway"
            maxLength={50}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && newName.trim()) addMutation.mutate(newName.trim());
            }}
          />
          <button className="btn btn-primary" disabled={addMutation.isPending || !newName.trim()} onClick={() => addMutation.mutate(newName.trim())}>
            Add
          </button>
        </div>
        <div className="page-sub" style={{ marginTop: 10 }}>Deactivated terminals disappear from the POS picker and can't open sessions, but their history is kept.</div>
      </div>

      <div className="card" style={{ maxWidth: 860, marginTop: 14 }}>
        <div className="card-head">
          <div className="card-title">Registered devices</div>
        </div>
        <div className="page-sub" style={{ marginTop: 4 }}>
          Each counter PC registers itself to one register on its first POS visit — every
          session, bill and payout from that machine carries that register&apos;s name, so two
          counters can never bill as the same register. Released devices are asked to
          register again on their next POS visit (the Settings PIN applies once configured).
        </div>
        <div style={{ marginTop: 8 }}>
          {devicesQuery.isLoading && <div className="page-sub">Loading…</div>}
          {devicesQuery.isError && (
            <div className="page-sub" style={{ color: 'var(--danger, #c62828)' }}>
              {apiErrorMessage(devicesQuery.error)}
            </div>
          )}
          {devicesQuery.data?.length === 0 && (
            <div className="page-sub">No devices registered yet.</div>
          )}
          {devicesQuery.data?.map((d: DeviceBindingDto) => (
            <div className="util-row" key={d.id}>
              <div style={{ flex: 1, minWidth: 0 }}>
                <div className="util-name">{d.deviceId.slice(0, 8)}… → {d.terminalName}</div>
                <div className="util-sub">
                  Registered {new Date(d.boundAtUtc).toLocaleString()}
                </div>
              </div>
              <button
                className="btn btn-danger"
                style={{ padding: '6px 10px', fontSize: 11.5 }}
                disabled={releaseMutation.isPending}
                onClick={() => {
                  if (window.confirm(
                    `Release device …${d.deviceId.slice(0, 8)} from "${d.terminalName}"? ` +
                    'Its POS will ask to register again on the next visit.')) {
                    releaseMutation.mutate({ id: d.id });
                  }
                }}
              >
                Release
              </button>
            </div>
          ))}
        </div>
      </div>

      <div className="card" style={{ maxWidth: 860, marginTop: 14 }}>
        <div className="card-head">
          <div className="card-title">Print agents</div>
        </div>
        <div className="page-sub" style={{ marginTop: 4 }}>
          A print agent runs on a PC next to the shop&apos;s printers and pulls slips from a
          MasterPOS server <b>somewhere else</b> (a cloud install, or a second print box).
          A normal install — server and printers on this same PC — drains the queue locally
          and needs none. Create a one-time code below and type it into the agent&apos;s tray
          wizard: it works for 24 hours, exactly once. Releasing the device above also kills
          its agent instantly.
        </div>
        <div style={{ marginTop: 8 }}>
          {agentsQuery.isLoading && <div className="page-sub">Loading…</div>}
          {agentsQuery.isError && (
            <div className="page-sub" style={{ color: 'var(--danger, #c62828)' }}>
              {apiErrorMessage(agentsQuery.error)}
            </div>
          )}
          {agentsQuery.data?.length === 0 && !agentsQuery.isLoading && (
            <div className="page-sub">No print agents enrolled yet.</div>
          )}
          {agentsQuery.data?.map((a: PrintAgentStatusDto) => (
            <div className="util-row" key={a.agentId}>
              <div style={{ flex: 1, minWidth: 0 }}>
                <div className="util-name">{a.terminalName}</div>
                <div className="util-sub">
                  {a.online ? (
                    <span style={{ color: '#2e7d32' }}>● Online</span>
                  ) : (
                    <span style={{ color: '#9e9e9e' }}>○ Offline</span>
                  )}
                  {' · last seen '}
                  {a.lastSeenUtc ? new Date(a.lastSeenUtc).toLocaleString() : 'never'}
                  {a.agentVersion ? ` · v${a.agentVersion}` : ''}
                  {' · …' + a.deviceId.slice(0, 8)}
                </div>
              </div>
            </div>
          ))}
        </div>
        <div style={{ marginTop: 10 }}>
          <button
            className="btn btn-primary"
            disabled={mintMutation.isPending || !branchId}
            onClick={() => {
              const name = window.prompt('Name this agent (it appears in the list above):', 'Print Agent');
              if (name !== null) mintMutation.mutate(name.trim() || 'Print Agent');
            }}
          >
            Create enrollment code
          </button>
        </div>
      </div>
    </>
  );
}