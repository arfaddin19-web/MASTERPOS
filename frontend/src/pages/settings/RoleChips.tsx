import type { RolesAdmin } from './useRolesAdmin';

/** Chips for picking the active role — shown on both the Roles & Permissions
 *  and POS Permissions tabs so either tab can switch context. */
export function RoleChips({ admin }: { admin: RolesAdmin }) {
  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap', marginBottom: 10 }}>
      {(admin.rolesQuery.data ?? []).map((r) => (
        <button
          key={r.id}
          className={`chip${r.id === admin.selectedRoleId ? ' badge-gold' : ''}`}
          style={{ cursor: 'pointer', border: r.id === admin.selectedRoleId ? '1px solid var(--gold-dim)' : undefined }}
          onClick={() => admin.setSelectedRoleId(r.id)}
          title={r.isSystemRole ? 'System role — editable, but cannot be deleted' : undefined}
        >
          {r.name}
          {r.isSystemRole && <span style={{ opacity: 0.6, fontWeight: 400, marginLeft: 4 }}>· System</span>}
        </button>
      ))}
      <button className="btn btn-primary btn-sm" style={{ marginLeft: 'auto' }} onClick={admin.startNewRole}>
        + New Role
      </button>
    </div>
  );
}
