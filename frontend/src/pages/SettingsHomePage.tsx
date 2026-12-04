import { Tabs } from '../components/Shared';
import { SettingsEditGuard } from '../components/SettingsEditGuard';
import { CompanyTab, ModulesTab } from './settings/BusinessProfileTab';
import { FiscalYearTab } from './settings/FiscalYearTab';
import { PrinterSetupTab } from './settings/PrinterSetupTab';
import { PaymentModesTab } from './settings/PaymentModesTab';
import { TerminalsTab } from './settings/TerminalsTab';
import { AppearanceTab } from './settings/AppearanceTab';
import { LicenseTab } from './settings/LicenseTab';

export const SETTINGS_TABS = [
  { key: 'company', label: 'Company', render: <CompanyTab /> },
  { key: 'modules', label: 'Modules', render: <ModulesTab /> },
  { key: 'fiscal', label: 'Fiscal Year', render: <FiscalYearTab /> },
  { key: 'printers', label: 'Printer Setup', render: <PrinterSetupTab /> },
  { key: 'payment-modes', label: 'Payment Modes', render: <PaymentModesTab /> },
  { key: 'terminals', label: 'Terminals', render: <TerminalsTab /> },
  { key: 'license', label: 'License', render: <LicenseTab /> },
  { key: 'notifications', label: 'Notifications', render: <div className="card"><div className="page-sub">Notifications are part of the planned build.</div></div> },
  { key: 'appearance', label: 'Appearance', render: <AppearanceTab /> },
] as const;

export type SettingsTabKey = (typeof SETTINGS_TABS)[number]['key'];

/** The gold tab strip, rendered in the page header so it sits on the SAME line
 *  as the "Settings" title (AppShell `topbarMiddle`) instead of on its own row
 *  above the cards. Hidden while the PIN gate is locked. */
export function SettingsTabs({ active, onChange }: { active: SettingsTabKey; onChange: (key: SettingsTabKey) => void }) {
  const activeLabel = (SETTINGS_TABS.find((t) => t.key === active) ?? SETTINGS_TABS[0]).label;
  return (
    <Tabs
      tabs={SETTINGS_TABS.map((t) => t.label)}
      active={activeLabel}
      onChange={(label) => {
        const target = SETTINGS_TABS.find((t) => t.label === label);
        if (target) onChange(target.key);
      }}
    />
  );
}

/** Body of the Settings page — the selected tab's card(s), still wrapped in
 *  the view-only/Edit guard. The tab strip and the Edit/Lock button live in
 *  the header, so the cards start at the very top of the content area. */
export function SettingsHomePage({
  tab,
  editing,
  onEditingChange,
}: {
  tab: SettingsTabKey;
  editing: boolean;
  onEditingChange: (editing: boolean) => void;
}) {
  const activeItem = SETTINGS_TABS.find((t) => t.key === tab) ?? SETTINGS_TABS[0];
  return (
    <SettingsEditGuard key={activeItem.key} editing={editing} onEditingChange={onEditingChange}>
      {activeItem.render}
    </SettingsEditGuard>
  );
}
