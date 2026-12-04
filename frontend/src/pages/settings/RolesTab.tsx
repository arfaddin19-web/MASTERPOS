import { Fragment } from 'react';
import { PERMISSION_FEATURES } from '../../api/types';
import { Banner } from '../../components/Shared';
import { ACTION_LABELS, ACTIONS, type RolesAdmin } from './useRolesAdmin';
import { RoleChips } from './RoleChips';

/** UI section a feature belongs to, derived from the same table the backend's
 *  PermissionFeatures.ModuleFor mirrors. */
function moduleOf(feature: string): string {
  return PERMISSION_FEATURES.find((f) => f.feature === feature)?.module ?? 'Other';
}

export function RolesTab({ admin }: { admin: RolesAdmin }) {
  const { roleName, setRoleName, permissions, togglePermission, isSystemRole, saveRoleMutation, deleteRoleMutation, selectedRoleId } = admin;
  const nameLocked = Boolean(selectedRoleId);

  return (
    <>
      <Banner banner={admin.banner} onClear={admin.clear} />

      <RoleChips admin={admin} />

      <div className="card role-perm-compact">
        <div className="card-head role-perm-head">
          <div className="role-name-box">
            <label className="muted" style={{ fontSize: 12 }}>Role name</label>
            <input
              className="input"
              placeholder="Role name"
              value={roleName}
              onChange={(e) => setRoleName(e.target.value)}
              readOnly={nameLocked}
              disabled={nameLocked}
              title={nameLocked ? 'Role name is fixed here. Use + New Role to create a new name.' : undefined}
            />
          </div>
          <div className="role-perm-actions">
            <button className="btn btn-primary" disabled={saveRoleMutation.isPending} onClick={() => saveRoleMutation.mutate()}>
              {saveRoleMutation.isPending ? <span className="spinner" /> : selectedRoleId ? 'Save Changes' : 'Create Role'}
            </button>
            {selectedRoleId && !isSystemRole && (
              <button
                className="btn btn-danger"
                onClick={() => {
                  if (window.confirm(`Delete role "${roleName}"?`)) deleteRoleMutation.mutate();
                }}
              >
                Delete
              </button>
            )}
          </div>
        </div>

        {selectedRoleId && isSystemRole && (
          <div className="page-sub" style={{ marginBottom: 12 }}>
            This is the system Admin role. You can edit its permissions and billing, but it can't be deleted.
          </div>
        )}

        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Page</th>
                {ACTIONS.map((a) => (
                  <th key={a} className="rolecol">
                    {ACTION_LABELS[a]}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {permissions.map((row, index) => {
                const module = moduleOf(row.feature);
                const previous = index > 0 ? moduleOf(permissions[index - 1].feature) : null;
                return (
                  <Fragment key={row.feature}>
                    {module !== previous && (
                      <tr>
                        <td
                          colSpan={1 + ACTIONS.length}
                          className="muted"
                          style={{ fontSize: 11, fontWeight: 600, letterSpacing: '0.06em', textTransform: 'uppercase', paddingTop: 14 }}
                        >
                          {module}
                        </td>
                      </tr>
                    )}
                    <tr>
                      <td style={{ color: 'var(--text)' }}>{PERMISSION_FEATURES.find((f) => f.feature === row.feature)?.label ?? row.feature}</td>
                      {ACTIONS.map((a) => (
                        <td key={a} className="rolecol">
                          <button
                            className={row[a] ? 'perm-tick' : 'perm-x'}
                            onClick={() => togglePermission(row.feature, a)}
                            title={`${row.feature} · ${ACTION_LABELS[a]}`}
                          >
                            {row[a] && (
                              <svg width="12" height="12" viewBox="0 0 20 20" fill="none">
                                <path d="M4 10.5 8 14.5 16 5.5" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
                              </svg>
                            )}
                          </button>
                        </td>
                      ))}
                    </tr>
                  </Fragment>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>
    </>
  );
}
