import { AppShell } from '../components/AppShell';

export function ComingSoonPage({ title, subtitle }: { title: string; subtitle?: string }) {
  return (
    <AppShell title={title} subtitle={subtitle}>
      <div className="card" style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', padding: 60, gap: 12, textAlign: 'center' }}>
        <div className="form-card-title" style={{ fontStyle: 'italic' }}>{title}</div>
        <div className="page-sub">This module is part of the planned build. The core backend for it comes next.</div>
        <div className="chip" style={{ marginTop: 6 }}>Coming soon</div>
      </div>
    </AppShell>
  );
}
