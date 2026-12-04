import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Tabs } from '../components/Shared';
import { UsersTab } from './settings/UsersTab';
import { RolesTab } from './settings/RolesTab';
import { PosPermissionsTab } from './settings/PosPermissionsTab';
import { useRolesAdmin } from './settings/useRolesAdmin';

const TABS = [
  { key: 'users', label: 'Users', to: '/users/users' },
  { key: 'roles', label: 'Roles & Permissions', to: '/users/roles' },
  { key: 'pos', label: 'POS Permissions', to: '/users/pos-permissions' },
] as const;
type TabKey = (typeof TABS)[number]['key'];

export function UsersPage({ tab }: { tab: TabKey }) {
  const navigate = useNavigate();
  const admin = useRolesAdmin();
  const [newUserSignal, setNewUserSignal] = useState(0);

  const activeLabel = TABS.find((t) => t.key === tab)?.label ?? 'Users';

  return (
    <div className="txn-page">
      <div className="page-action-bar users-page-action-bar">
        <div className="users-title-block">
          <span className="page-action-title">Users & Roles</span>
          <div className="page-sub users-title-sub">User accounts, page permissions & POS billing controls</div>
        </div>
        <div className="users-head-actions">
          <div className="users-head-tabs">
            <Tabs
              tabs={TABS.map((t) => t.label)}
              active={activeLabel}
              onChange={(label) => {
                const target = TABS.find((t) => t.label === label);
                if (target) navigate(target.to);
              }}
            />
          </div>
          {tab === 'users' ? (
            <button className="btn btn-primary" onClick={() => setNewUserSignal((s) => s + 1)}>
              + New User
            </button>
          ) : (
            <span />
          )}
        </div>
      </div>

      {tab === 'users' && <UsersTab newSignal={newUserSignal} />}
      {tab === 'roles' && <RolesTab admin={admin} />}
      {tab === 'pos' && <PosPermissionsTab admin={admin} />}
    </div>
  );
}
