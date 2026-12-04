import { useState } from 'react';
import { Switch } from '../../components/Shared';
import { applyTheme, getStoredTheme } from '../../theme';

const THEME_ICON = (
  <svg width="16" height="16" viewBox="0 0 20 20" fill="none">
    <circle cx="10" cy="10" r="4" stroke="currentColor" strokeWidth="1.5" />
    <path d="M10 2.5v2M10 15.5v2M17.5 10h-2M4.5 10h-2M15.1 4.9l-1.4 1.4M6.3 13.7l-1.4 1.4M15.1 15.1l-1.4-1.4M6.3 6.3 4.9 4.9" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
  </svg>
);

export function AppearanceTab() {
  const [theme, setTheme] = useState(getStoredTheme);

  return (
    <div className="card" style={{ maxWidth: 560 }}>
      <div className="card-head">
        <div className="card-title">Appearance</div>
      </div>
      <div className="util-row" style={{ borderTop: 'none', paddingTop: 2 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 11 }}>
          <div className="util-ico">{THEME_ICON}</div>
          <div>
            <div className="util-name">Light Mode</div>
            <div className="util-sub">Same design, a white background instead of black</div>
          </div>
        </div>
        <Switch
          on={theme === 'light'}
          onToggle={() => {
            const next = theme === 'light' ? 'dark' : 'light';
            setTheme(next);
            applyTheme(next);
          }}
        />
      </div>
    </div>
  );
}