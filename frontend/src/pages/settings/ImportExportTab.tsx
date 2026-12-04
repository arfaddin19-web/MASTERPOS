const EXPORT_ICON = (
  <svg width="16" height="16" viewBox="0 0 20 20" fill="none">
    <path d="M10 2.5v10M10 12.5L6 8.5M10 12.5l4-4" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
    <path d="M3.5 15v1a1.5 1.5 0 0 0 1.5 1.5h10a1.5 1.5 0 0 0 1.5-1.5v-1" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
  </svg>
);

const IMPORT_ICON = (
  <svg width="16" height="16" viewBox="0 0 20 20" fill="none">
    <path d="M10 12.5v-10M10 12.5L6 8.5M10 12.5l4-4" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
    <path d="M3.5 15v1a1.5 1.5 0 0 0 1.5 1.5h10a1.5 1.5 0 0 0 1.5-1.5v-1" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
  </svg>
);

export function ImportExportTab() {
  return (
    <div className="card" style={{ maxWidth: 640 }}>
      <div className="card-head">
        <div className="card-title">Import / Export</div>
        <span className="chip">Coming soon</span>
      </div>
      <div className="page-sub" style={{ marginTop: 8, marginBottom: 16 }}>
        Data exchange with external files. This module is part of the planned build; the core backend for it comes next.
      </div>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: 12 }}>
        <div className="util-row" style={{ justifyContent: 'flex-start' }}>
          <div className="util-ico">{EXPORT_ICON}</div>
          <div>
            <div className="util-name">Export data</div>
            <div className="util-sub">Masters and reports to Excel / CSV files.</div>
          </div>
        </div>
        <div className="util-row" style={{ justifyContent: 'flex-start' }}>
          <div className="util-ico">{IMPORT_ICON}</div>
          <div>
            <div className="util-name">Import data</div>
            <div className="util-sub">Products, customers & accounts from Excel / CSV files.</div>
          </div>
        </div>
      </div>
    </div>
  );
}