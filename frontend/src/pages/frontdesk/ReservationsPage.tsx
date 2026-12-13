import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import { listReservations, setReservationStatus, waiveCancellationFee, type ReservationDto } from '../../api/hotel';

const STATUS_PILL: Record<string, string> = {
  Tentative: 'pl',
  Confirmed: 'pl am',
  CheckedIn: 'pl ink',
  CheckedOut: 'pl gn',
  Cancelled: 'pl rd',
  NoShow: 'pl rd',
};

function iso(d: Date) { return d.toISOString().slice(0, 10); }
function plusDays(days: number) { const d = new Date(); d.setDate(d.getDate() + days); return iso(d); }

/** Front Desk — Reservations. Booking list over a chosen arrival range with
 *  status actions. */
export function ReservationsPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [statusFilter, setStatusFilter] = useState('');
  // The range is the operator's, not a hard-coded "next 30 days": a booking
  // made for next month used to be invisible until today's window rolled onto it.
  const [from, setFrom] = useState(() => iso(new Date()));
  const [to, setTo] = useState(() => plusDays(30));

  const range = useMemo(
    () => ({ from, to, label: `${new Date(`${from}T00:00:00`).toLocaleDateString()} – ${new Date(`${to}T00:00:00`).toLocaleDateString()}` }),
    [from, to],
  );

  const listQuery = useQuery({
    queryKey: ['frontdesk-reservations', range.from, range.to, statusFilter],
    queryFn: () => listReservations({ from: range.from, to: range.to, status: statusFilter || undefined }),
  });
  const reservations = listQuery.data ?? [];

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });

  const setStatus = useMutation({
    mutationFn: ({ id, status }: { id: string; status: string }) => setReservationStatus(id, status),
    onSuccess: () => { invalidate(); succeed('Reservation updated.'); },
    onError: fail,
  });

  const waiveFee = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => waiveCancellationFee(id, reason),
    onSuccess: () => { invalidate(); succeed('Cancellation fee waived.'); },
    onError: fail,
  });

  const canAct = (r: ReservationDto) => r.status === 'Tentative' || r.status === 'Confirmed';

  return (
    <AppShell title="Reservations" subtitle="Front desk — booking calendar">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />
        <div className="tp">
          <div className="tbs">
            <label className="muted" style={{ fontSize: 12, alignSelf: 'center' }}>Arrivals</label>
            <input className="input" type="date" style={{ width: 150 }} value={from} onChange={(e) => setFrom(e.target.value)} />
            <span className="muted">–</span>
            <input className="input" type="date" style={{ width: 150 }} value={to} onChange={(e) => setTo(e.target.value)} />
            <span className="ch">{range.label}</span>
            <button type="button" className={`pl${statusFilter === '' ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setStatusFilter('')}>All</button>
            <button type="button" className={`pl${statusFilter === 'Tentative' ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setStatusFilter('Tentative')}>Tentative</button>
            <button type="button" className={`pl${statusFilter === 'Confirmed' ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setStatusFilter('Confirmed')}>Confirmed</button>
            <button type="button" className={`pl${statusFilter === 'CheckedIn' ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setStatusFilter('CheckedIn')}>Checked in</button>
            <button type="button" className={`pl${statusFilter === 'Cancelled' ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setStatusFilter('Cancelled')}>Cancelled</button>
            <button type="button" className={`pl${statusFilter === 'NoShow' ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setStatusFilter('NoShow')}>No-show</button>
          </div>
          <div className="tbs">
            <button className="bt bo" onClick={() => listQuery.refetch()} disabled={listQuery.isFetching}>Refresh</button>
            <Link className="bt" to="/front-desk/new-booking">New booking</Link>
          </div>
        </div>

        <div className="cd">
          <table>
            <thead>
              <tr>
                <th style={{ width: 90 }}>No.</th>
                <th>Guest</th>
                <th style={{ width: 110 }}>Arrival</th>
                <th style={{ width: 110 }}>Departure</th>
                <th style={{ width: 50 }}>Nts</th>
                <th style={{ width: 60 }}>Rms</th>
                <th style={{ width: 110 }}>Status</th>
                <th style={{ width: 220 }} />
              </tr>
            </thead>
            <tbody>
              {reservations.map((r) => (
                <tr key={r.id}>
                  <td className="mono">{r.reservationNumber}</td>
                  <td>{r.guestName}{r.companyOrAgent ? <small style={{ display: 'block', color: '#8a817a' }}>{r.companyOrAgent}</small> : null}</td>
                  <td className="mono">{r.arrivalDate}</td>
                  <td className="mono">{r.departureDate}</td>
                  <td className="mono">{r.nights}</td>
                  <td className="mono">{r.rooms.length}</td>
                  <td>
                    <span className={STATUS_PILL[r.status] ?? 'pl'} style={{ marginTop: 0 }}>{r.status}</span>
                    {r.cancellationFeeAmount > 0 ? (
                      <small style={{ display: 'block', color: '#a33b3b', marginTop: 2 }}>
                        Fee {r.cancellationFeeAmount.toFixed(2)}
                      </small>
                    ) : null}
                  </td>
                  <td>
                    <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                      {canAct(r) ? (
                        <>
                          <Link className="bt bo" to={`/front-desk/reservations/${r.id}`}>Edit</Link>
                          {r.status === 'Tentative' && (
                            <button className="bt bo" disabled={setStatus.isPending} onClick={() => setStatus.mutate({ id: r.id, status: 'Confirmed' })}>Confirm</button>
                          )}
                          <Link className="bt bo" to="/front-desk/check-in">Check in</Link>
                          <button className="bt bo" disabled={setStatus.isPending} onClick={() => setStatus.mutate({ id: r.id, status: 'NoShow' })}>No-show</button>
                          <button className="bt bo" disabled={setStatus.isPending} onClick={() => setStatus.mutate({ id: r.id, status: 'Cancelled' })}>Cancel</button>
                        </>
                      ) : r.status === 'CheckedIn' && r.stayId ? (
                        <Link className="bt bo" to={`/front-desk/folio/${r.stayId}`}>Open Bill</Link>
                      ) : (
                        <>
                          {r.status === 'NoShow' ? (
                            <button
                              className="bt bo"
                              title="Undo a wrongly marked no-show"
                              disabled={setStatus.isPending}
                              onClick={() => setStatus.mutate({ id: r.id, status: 'Confirmed' })}
                            >
                              Undo no-show
                            </button>
                          ) : null}
                          {r.cancellationFeeAmount > 0 ? (
                            <button
                              className="bt bo"
                              title="Waive this cancellation fee"
                              disabled={waiveFee.isPending}
                              onClick={() => {
                                const reason = window.prompt('Reason for waiving the cancellation fee?');
                                if (reason === null) return;
                                if (!reason.trim()) { fail(new Error('A reason is required.')); return; }
                                waiveFee.mutate({ id: r.id, reason: reason.trim() });
                              }}
                            >
                              Waive fee
                            </button>
                          ) : null}
                        </>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
              {reservations.length === 0 && (
                <tr><td colSpan={8} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                  {listQuery.isLoading ? 'Loading…' : 'No reservations in this range.'}
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  );
}

export default ReservationsPage;
