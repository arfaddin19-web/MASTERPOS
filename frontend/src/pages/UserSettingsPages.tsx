import { useState } from 'react';
import { AppShell } from '../components/AppShell';
import { SettingsPinGate, ChangeSettingsPinModal } from '../components/SettingsPinGate';
import { useAuth } from '../auth/AuthContext';
import { UsersPage } from './UsersPage';
import { SettingsHomePage, SettingsTabs, type SettingsTabKey } from './SettingsHomePage';
import { BackupTab } from './settings/BackupTab';
import { ImportExportTab } from './settings/ImportExportTab';

export function UsersUsersPage() {
  return <AppShell noTopbar contentClass="txn-content"><UsersPage tab="users" /></AppShell>;
}
export function UsersRolesPage() {
  return <AppShell noTopbar contentClass="txn-content"><UsersPage tab="roles" /></AppShell>;
}
export function UsersPosPermissionsPage() {
  return <AppShell noTopbar contentClass="txn-content"><UsersPage tab="pos" /></AppShell>;
}

export function UtilitiesBackupPage() {
  return <AppShell title="Database Backup" subtitle="Backup & restore"><BackupTab /></AppShell>;
}
export function UtilitiesImportExportPage() {
  return <AppShell title="Import / Export" subtitle="Data exchange"><ImportExportTab /></AppShell>;
}

export function SettingsPage() {
  const { can } = useAuth();
  const [showPinModal, setShowPinModal] = useState(false);
  const [tab, setTab] = useState<SettingsTabKey>('company');
  // The tab strip sits in the header row with the title, but only once the PIN
  // gate has let us in — a locked page has nothing to switch between.
  const [unlocked, setUnlocked] = useState(false);
  // Edit mode for the tab body. It lives here (not in the guard) so the Edit
  // button can sit in the header row: a bar above the cards wasted a full row
  // of height on every Settings tab.
  const [editing, setEditing] = useState(false);
  // Switching tabs keeps Edit mode ON: unlocking the page locks the whole
  // Settings area together, so there is no per-tab re-lock to click through.
  const changeTab = (key: SettingsTabKey) => setTab(key);
  return (
    <AppShell
      title="Settings"
      topbarClass="topbar-nav-align topbar-center-tabs"
      contentClass="settings-content"
      topbarMiddle={unlocked ? <SettingsTabs active={tab} onChange={changeTab} /> : undefined}
      topbarExtra={
        <>
          {unlocked && (
            <button
              type="button"
              className={`btn ${editing ? 'btn-ghost' : 'btn-primary'}`}
              style={{ fontSize: 12 }}
              onClick={() => setEditing(!editing)}
            >
              {editing ? 'Lock' : 'Edit'}
            </button>
          )}
          {can('BusinessSetting', 'canEdit') && (
            <button type="button" className="btn btn-ghost" style={{ fontSize: 12 }} onClick={() => setShowPinModal(true)}>
              Change PIN
            </button>
          )}
        </>
      }
    >
      <SettingsPinGate onUnlockedChange={setUnlocked}>
        <SettingsHomePage tab={tab} editing={editing} onEditingChange={setEditing} />
      </SettingsPinGate>
      {showPinModal && <ChangeSettingsPinModal onClose={() => setShowPinModal(false)} />}
    </AppShell>
  );
}
