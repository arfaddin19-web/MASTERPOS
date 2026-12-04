import { useNavigate, useParams } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { BookingsTab } from './BookingsTab';
import { AppointmentsReportsTab } from './AppointmentsReportsTab';

// One screen for the barber/salon booking module; the tab slug deep-links
// (/appointments/bookings, /appointments/reports) so the nav entries resolve
// exactly like every other section. The Bookings/Reports switcher sits on the
// title line (CSS centers .apt-tabstrip over the topbar).

const TABS = [
  { label: 'Bookings', slug: 'bookings' },
  { label: 'Reports', slug: 'reports' },
] as const;

export function AppointmentsPage() {
  const navigate = useNavigate();
  const { tab } = useParams<{ tab?: string }>();
  const current = TABS.find((t) => t.slug === tab) ?? TABS[0];

  return (
    <AppShell
      title="Appointments"
      topbarCenter={
        <div className="tabstrip apt-tabstrip">
          {TABS.map((t) => (
            <button
              key={t.slug}
              className={`tabstrip-btn${t.slug === current.slug ? ' on' : ''}`}
              onClick={() => navigate(`/appointments/${t.slug}`)}
            >
              {t.label}
            </button>
          ))}
        </div>
      }
    >
      <div className="apt-page">
        {current.slug === 'reports' ? <AppointmentsReportsTab /> : <BookingsTab />}
      </div>
    </AppShell>
  );
}

export default AppointmentsPage;
