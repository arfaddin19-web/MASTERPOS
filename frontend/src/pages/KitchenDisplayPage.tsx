import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../components/AppShell';
import { apiErrorMessage } from '../api/client';
import { listKitchenTickets, releaseKitchenLine, unreleaseKitchenLine } from '../api/sales';
import { parseUtc } from '../lib/format';
import type { KitchenLineDto, KitchenTicketDto } from '../api/types';

const POLL_MS = 8000;
const STATIONS = ['Kitchen', 'Bar'] as const;
type Station = (typeof STATIONS)[number];

/** Minutes since a UTC timestamp — recomputed on the poll tick so ages stay live. */
function ageMinutes(iso: string, nowMs: number) {
  return Math.max(0, Math.round((nowMs - parseUtc(iso).getTime()) / 60000));
}

function ageLabel(mins: number) {
  if (mins < 1) return 'just now';
  if (mins < 60) return `${mins}m`;
  return `${Math.floor(mins / 60)}h ${mins % 60}m`;
}

/** Colour bands a chef reads across the room: green -> amber -> red. */
function urgency(mins: number) {
  if (mins >= 20) return 'late';
  if (mins >= 10) return 'warn';
  return 'fresh';
}

function prepTarget(minutes: number | null | undefined) {
  if (!minutes || minutes <= 0) return null;
  return `${minutes}m`;
}

/** The kitchen display: every order with items still punched to this station,
 *  each line tappable to mark it released ("sent from kitchen"). Releasing a
 *  line locks it at the POS — it can no longer be cancelled or reduced there. */
export function KitchenDisplayPage() {
  const queryClient = useQueryClient();
  const [station, setStation] = useState<Station>('Kitchen');
  const [nowMs, setNowMs] = useState(() => Date.now());
  const [banner, setBanner] = useState<string | null>(null);

  // Age labels and the wall clock tick locally between polls so the board never
  // looks frozen while the 8s refetch is in flight.
  useEffect(() => {
    const id = window.setInterval(() => setNowMs(Date.now()), 15000);
    return () => window.clearInterval(id);
  }, []);

  const ticketsQuery = useQuery({
    queryKey: ['kitchen-tickets', station],
    queryFn: () => listKitchenTickets(station),
    refetchInterval: POLL_MS,
  });

  const releaseMutation = useMutation({
    mutationFn: ({ orderId, lineId }: { orderId: string; lineId: string }) => releaseKitchenLine(orderId, lineId),
    onSuccess: () => {
      setBanner(null);
      queryClient.invalidateQueries({ queryKey: ['kitchen-tickets'] });
    },
    onError: (err) => setBanner(apiErrorMessage(err)),
  });

  const unreleaseMutation = useMutation({
    mutationFn: ({ orderId, lineId }: { orderId: string; lineId: string }) => unreleaseKitchenLine(orderId, lineId),
    onSuccess: () => {
      setBanner(null);
      queryClient.invalidateQueries({ queryKey: ['kitchen-tickets'] });
    },
    onError: (err) => setBanner(apiErrorMessage(err)),
  });

  const tickets: KitchenTicketDto[] = ticketsQuery.data ?? [];
  // Tickets still to make, plus anything fully released in the last few minutes.
  // Without that grace window a one-line ticket vanishes the instant it's
  // released and the "Re-open" undo becomes unreachable — an accidental release
  // on a solo item would be unrecoverable until a reprint.
  const RELEASE_GRACE_MIN = 5;
  const waiting = tickets.filter(
    (t) =>
      t.lines.some((l) => l.kotStatus !== 'Ready') ||
      t.lines.some((l) => l.releasedAtUtc !== null && ageMinutes(l.releasedAtUtc!, nowMs) <= RELEASE_GRACE_MIN),
  );
  const linesToMake = tickets.reduce((sum, t) => sum + t.lines.filter((l) => l.kotStatus !== 'Ready').length, 0);
  const late = tickets.filter((t) => ageMinutes(t.openedAtUtc, nowMs) >= 20);

  function toggleFullscreen() {
    if (document.fullscreenElement) {
      void document.exitFullscreen();
    } else {
      void document.documentElement.requestFullscreen().catch(() => undefined);
    }
  }

  function renderLine(ticket: KitchenTicketDto, line: KitchenLineDto) {
    const released = line.kotStatus === 'Ready';
    return (
      <div key={line.id} className={`kds-line${released ? ' kds-line--done' : ''}`}>
        <div className="kds-line-main">
          <span className="kds-qty tabular">{line.quantity}&times;</span>
          <div className="kds-line-text">
            <div className="kds-line-name">{line.productName}</div>
            {line.note && <div className="kds-line-note">{line.note}</div>}
          </div>
          {prepTarget(line.prepTimeMinutes) && <span className="kds-prep">{prepTarget(line.prepTimeMinutes)}</span>}
        </div>
        {released ? (
          <button
            className="btn kds-reopen"
            disabled={unreleaseMutation.isPending}
            onClick={() => unreleaseMutation.mutate({ orderId: ticket.orderId, lineId: line.id })}
            title="Accidental release — put the item back into the queue"
          >
            Re-open
          </button>
        ) : (
          <button
            className="btn btn-primary kds-ready"
            disabled={releaseMutation.isPending}
            onClick={() => releaseMutation.mutate({ orderId: ticket.orderId, lineId: line.id })}
            title="Mark as sent from the kitchen — the POS can't cancel it any more"
          >
            ✓ Ready
          </button>
        )}
      </div>
    );
  }

  function renderTicket(ticket: KitchenTicketDto) {
    const toMake = ticket.lines.filter((l) => l.kotStatus !== 'Ready');
    const released = ticket.lines.filter((l) => l.kotStatus === 'Ready');
    const age = ageMinutes(ticket.openedAtUtc, nowMs);
    const target = toMake.reduce((max, l) => Math.max(max, l.prepTimeMinutes ?? 0), 0);
    return (
      <div key={ticket.orderId} className={`kds-ticket kds-ticket--${urgency(age)}`}>
        <div className="kds-ticket-head">
          <div>
            <div className="kds-ticket-no">#{ticket.orderNumber}</div>
            <div className="kds-ticket-where">
              {ticket.tableNumber ? `Table ${ticket.tableNumber}` : ticket.orderType}
              {ticket.guestCount ? ` · ${ticket.guestCount} guest${ticket.guestCount === 1 ? '' : 's'}` : ''}
            </div>
          </div>
          <div className="kds-ticket-age">
            <div className="kds-age">{ageLabel(age)}</div>
            {target > 0 && <div className="kds-target">target {target}m</div>}
          </div>
        </div>
        {ticket.note && <div className="kds-order-note">{ticket.note}</div>}
        <div className="kds-lines">
          {toMake.map((line) => renderLine(ticket, line))}
        </div>
        {released.length > 0 && (
          <div className="kds-released">
            <div className="kds-released-label">Released</div>
            {released.map((line) => renderLine(ticket, line))}
          </div>
        )}
        <div className="kds-ticket-foot">
          {toMake.length === 0 ? (
            <span className="kds-all-done">✓ All items sent from kitchen</span>
          ) : (
            <button
              className="btn btn-primary kds-ready-all"
              disabled={releaseMutation.isPending}
              onClick={() => toMake.forEach((line) => releaseMutation.mutate({ orderId: ticket.orderId, lineId: line.id }))}
            >
              ✓ Send all {toMake.length} from kitchen
            </button>
          )}
        </div>
      </div>
    );
  }

  return (
    <AppShell
      title="Kitchen Display"
      subtitle={`${station} — live tickets`}
      contentClass="content--kds"
      topbarCenter={
        <div className="kds-tabs">
          {STATIONS.map((s) => (
            <button key={s} className={`kds-tab${s === station ? ' active' : ''}`} onClick={() => setStation(s)}>
              {s}
            </button>
          ))}
        </div>
      }
      topbarExtra={
        <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
          <div className="chip">{new Date().toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}</div>
          <button className="btn-ghost" title="Fullscreen (wall display)" onClick={toggleFullscreen}>⛶</button>
        </div>
      }
    >
      {banner && (
        <div className="alert-row" style={{ color: 'var(--danger)' }}>
          <span>{banner}</span>
          <button className="btn-ghost" onClick={() => setBanner(null)}>Dismiss</button>
        </div>
      )}

      <div className="kds-strip">
        <div className="chip">{waiting.length} ticket{waiting.length === 1 ? '' : 's'} waiting</div>
        <div className="chip">{linesToMake} line{linesToMake === 1 ? '' : 's'} to make</div>
        <div className={`chip${late.length ? ' chip--danger' : ''}`}>{late.length} over 20m</div>
        {ticketsQuery.isFetching && <span className="spinner" />}
      </div>

      {ticketsQuery.isError ? (
        <div className="card">
          <div className="empty-state">
            <span style={{ color: 'var(--danger)' }}>{apiErrorMessage(ticketsQuery.error)}</span>
            <div style={{ marginTop: 10 }}>
              <button className="btn" onClick={() => ticketsQuery.refetch()}>Retry</button>
            </div>
          </div>
        </div>
      ) : ticketsQuery.isLoading ? (
        <div className="card"><div className="empty-state"><span className="spinner" /></div></div>
      ) : waiting.length === 0 ? (
        <div className="card"><div className="empty-state">Nothing waiting at the {station.toLowerCase()} — new KOTs appear here automatically.</div></div>
      ) : (
        <div className="kds-grid">{waiting.map(renderTicket)}</div>
      )}
    </AppShell>
  );
}