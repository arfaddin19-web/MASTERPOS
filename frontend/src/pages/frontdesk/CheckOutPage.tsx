import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import { checkOut, listStays } from '../../api/hotel';

/** Front Desk — Check-out. Lists in-house stays and settles them; the room
 *  returns to Vacant/Dirty for housekeeping. */
export function CheckOutPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const staysQuery = useQuery({ queryKey: ['frontdesk-stays', true], queryFn: () => listStays(true) });
  const stays = staysQuery.data ?? [];

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['frontdesk-stays'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-room-board'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
  };

  const doCheckOut = useMutation({
    mutationFn: (stayId: string) => checkOut(stayId),
    onSuccess: () => { invalidate(); succeed('Guest checked out.'); },
    onError: fail,
  });

  return (
    <AppShell title="Check-out" subtitle="Front desk — in-house guests">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="tp">
          <div className="tbs"><span className="ch">In-house · {stays.length}</span></div>
          <div className="tbs">
            <button className="bt bo" onClick={() => staysQuery.refetch()} disabled={staysQuery.isFetching}>Refresh</button>
          </div>
        </div>

        <div className="cd">
          <table>
            <thead>
              <tr>
                <th style={{ width: 90 }}>Room</th>
                <th>Guest</th>
                <th style={{ width: 170 }}>Checked in</th>
                <th style={{ width: 120 }}>Expected out</th>
                <th style={{ width: 220 }} />
              </tr>
            </thead>
            <tbody>
              {stays.map((s) => (
                <tr key={s.id}>
                  <td className="mono">{s.roomNumber}</td>
                  <td>{s.guestName}</td>
                  <td className="mono">{new Date(s.checkInAtUtc).toLocaleString()}</td>
                  <td className="mono">{s.expectedCheckOut}</td>
                  <td>
                    <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                      <Link className="bt bo" to={`/front-desk/folio/${s.id}`}>Open Bill</Link>
                      <button className="bt" disabled={doCheckOut.isPending} onClick={() => doCheckOut.mutate(s.id)}>Check out</button>
                    </div>
                  </td>
                </tr>
              ))}
              {stays.length === 0 && (
                <tr><td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                  {staysQuery.isLoading ? 'Loading…' : 'No in-house guests.'}
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  );
}

export default CheckOutPage;
