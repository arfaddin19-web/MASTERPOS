import { useState, type CSSProperties } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { getHotelNotifications, markHotelNotificationsRead } from '../api/hotel';

const badgeStyle: CSSProperties = {
  background: 'var(--danger)',
  color: '#fff',
  borderRadius: 8,
  fontSize: 10,
  fontWeight: 700,
  padding: '0 5px',
  marginLeft: 4,
  verticalAlign: 'top',
};

/** Where each stored event takes you. Was hard-coded to the reservations
 *  screen, which sent a "room needs cleaning" tap to the wrong place. */
const EVENT_LINKS: Record<string, string> = {
  OnlineBooking: '/front-desk/reservations',
  RoomNeedsCleaning: '/front-desk/housekeeping',
};

/** The hotel header's notification bell (slice 6). Shows the computed daily
 *  alerts (arrivals due, overdue departures, audit behind) plus one-off
 *  events (an online booking arriving), refreshed every minute; "Mark all
 *  read" clears the events — alerts clear themselves when the state does.
 *  Hotel builds only, rendered by AppShell. */
export function HotelNotificationBell() {
  const [open, setOpen] = useState(false);
  const navigate = useNavigate();
  const queryClient = useQueryClient();

  const feed = useQuery({
    queryKey: ['hotel-notifications'],
    queryFn: getHotelNotifications,
    refetchInterval: 60_000,
  });

  const readAll = useMutation({
    mutationFn: markHotelNotificationsRead,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['hotel-notifications'] }),
  });

  const alerts = feed.data?.alerts ?? [];
  const events = feed.data?.events ?? [];
  const unread = events.filter((e) => !e.isRead).length;
  const badge = alerts.length + unread;

  const go = (link: string | null) => {
    setOpen(false);
    if (link) navigate(link);
  };

  return (
    <div style={{ position: 'relative' }}>
      <button
        className="logout-btn"
        title="Notifications"
        onClick={() => setOpen((o) => !o)}
        style={{ position: 'relative' }}
      >
        <span aria-hidden>🔔</span>
        {badge > 0 ? <span style={badgeStyle}>{badge > 9 ? '9+' : badge}</span> : null}
      </button>

      {open && (
        <>
          <div style={{ position: 'fixed', inset: 0, zIndex: 40 }} onClick={() => setOpen(false)} />
          <div
            className="nav-dropdown-panel"
            style={{ position: 'absolute', right: 0, top: '100%', zIndex: 41, width: 340, maxHeight: 420, overflowY: 'auto' }}
          >
            <div className="nav-dropdown-heading">Notifications</div>

            {alerts.map((a) => (
              <button key={a.kind} className="nav-dropdown-item" style={{ textAlign: 'left', width: '100%' }} onClick={() => go(a.link)}>
                <b>{a.title}</b>
                <small style={{ display: 'block', opacity: 0.75 }}>{a.body}</small>
              </button>
            ))}

            {events.map((e) => (
              <button
                key={e.id}
                className="nav-dropdown-item"
                style={{ textAlign: 'left', width: '100%', opacity: e.isRead ? 0.55 : 1 }}
                onClick={() => go(EVENT_LINKS[e.kind] ?? '/front-desk/reservations')}
              >
                <b>{e.title}</b>
                {e.body ? <small style={{ display: 'block', opacity: 0.75 }}>{e.body}</small> : null}
              </button>
            ))}

            {alerts.length === 0 && events.length === 0 && (
              <div className="nav-dropdown-item">Nothing needs attention.</div>
            )}

            {unread > 0 && (
              <button
                className="nav-dropdown-item"
                style={{ textAlign: 'left', width: '100%', fontWeight: 600 }}
                onClick={() => readAll.mutate()}
              >
                Mark all read ({unread})
              </button>
            )}
          </div>
        </>
      )}
    </div>
  );
}

export default HotelNotificationBell;
