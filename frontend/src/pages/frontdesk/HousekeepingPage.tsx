import { useMemo } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import { getRoomBoard, setRoomHousekeepingStatus, type RoomBoardRowDto } from '../../api/hotel';

/** Front Desk — Housekeeping. Groups rooms the way the desk works them:
 *  rooms to clean after check-out, occupied rooms for daily service, vacant
 *  clean rooms, and out-of-order rooms. */
export function HousekeepingPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const boardQuery = useQuery({ queryKey: ['frontdesk-room-board'], queryFn: getRoomBoard });
  const rows = boardQuery.data ?? [];

  const groups = useMemo(() => {
    const afterCheckout = rows.filter((r) => r.occupancy === 'Vacant' && r.housekeeping === 'Dirty');
    const vacantClean = rows.filter((r) => r.occupancy === 'Vacant' && (r.housekeeping === 'Clean' || r.housekeeping === 'Inspected'));
    const dailyService = rows.filter((r) => r.occupancy === 'Occupied');
    const ooo = rows.filter((r) => r.occupancy === 'OutOfOrder');
    return { afterCheckout, vacantClean, dailyService, ooo };
  }, [rows]);

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['frontdesk-room-board'] });

  const update = useMutation({
    mutationFn: ({ roomId, housekeeping, notes }: { roomId: string; housekeeping: string; notes?: string | null }) =>
      setRoomHousekeepingStatus(roomId, notes === undefined ? { housekeeping } : { housekeeping, notes }),
    onSuccess: () => { invalidate(); succeed('Room updated.'); },
    onError: fail,
  });

  const setOoo = useMutation({
    mutationFn: ({ roomId, occupancy, notes }: { roomId: string; occupancy: string; notes?: string | null }) =>
      setRoomHousekeepingStatus(roomId, notes === undefined ? { occupancy } : { occupancy, notes }),
    onSuccess: () => { invalidate(); succeed('Room updated.'); },
    onError: fail,
  });

  /** Taking a room out of order asks WHY — the note is what the OOO card
   *  shows (it used to be display-only and never saved). Cancelling does
   *  nothing; an empty answer clears any old note. */
  const markOoo = (row: RoomBoardRowDto) => {
    const notes = window.prompt('Why is this room out of order? (maintenance note)', row.notes ?? '');
    if (notes === null) return;
    setOoo.mutate({ roomId: row.roomId, occupancy: 'OutOfOrder', notes: notes.trim() || null });
  };

  const dirtyAction = (row: RoomBoardRowDto) => (
    <button className="bt bo" disabled={update.isPending} onClick={() => update.mutate({ roomId: row.roomId, housekeeping: 'Clean' })}>
      Mark clean
    </button>
  );

  return (
    <AppShell title="Housekeeping" subtitle="Front desk — room cleaning">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="tp">
          <h1>Housekeeping</h1>
          <div className="tbs">
            <span className="pl am" style={{ marginTop: 0 }}>Waiting {groups.afterCheckout.length}</span>
            <span className="pl gn" style={{ marginTop: 0 }}>Clean {groups.vacantClean.length}</span>
            <span className="pl" style={{ marginTop: 0 }}>Occupied {groups.dailyService.length}</span>
            <span className="pl rd" style={{ marginTop: 0 }}>Out of order {groups.ooo.length}</span>
          </div>
        </div>

        <div className="cols">
          <div className="mainc">
            <div className="cd">
              <h2>After check-out</h2>
              {boardQuery.isLoading ? (
                <span className="spinner" />
              ) : groups.afterCheckout.length === 0 ? (
                <div className="empty-state">Nothing waiting to be cleaned.</div>
              ) : groups.afterCheckout.map((row) => (
                <div className="ck" key={row.roomId}>
                  <div>
                    <b>{row.roomNumber} · {row.roomTypeName}</b>
                    <small>{row.floorBlockName || 'Unassigned'}</small>
                  </div>
                  <span className="pl am" style={{ marginTop: 0 }}>Waiting</span>
                  {dirtyAction(row)}
                </div>
              ))}
            </div>

            <div className="cd">
              <h2>Daily service · occupied rooms</h2>
              {groups.dailyService.length === 0 ? (
                <div className="empty-state">No occupied rooms.</div>
              ) : groups.dailyService.map((row) => {
                const done = row.housekeeping !== 'Dirty';
                return (
                  <div className="ck" key={row.roomId}>
                    <div>
                      <b>{row.roomNumber} · {row.roomTypeName}</b>
                      <small>{row.guestName || 'In house'}</small>
                    </div>
                    <span className={`pl ${done ? 'gn' : 'am'}`} style={{ marginTop: 0 }}>{done ? 'Done' : 'Pending'}</span>
                    {done ? <span /> : dirtyAction(row)}
                  </div>
                );
              })}
            </div>

            {groups.vacantClean.length > 0 ? (
              <div className="cd">
                <h2>Vacant · clean</h2>
                {groups.vacantClean.map((row) => (
                  <div className="ck" key={row.roomId}>
                    <div>
                      <b>{row.roomNumber} · {row.roomTypeName}</b>
                      <small>{row.floorBlockName || 'Unassigned'}</small>
                    </div>
                    <span className="pl gn" style={{ marginTop: 0 }}>
                      {row.housekeeping === 'Inspected' ? 'Inspected' : 'Clean'}
                    </span>
                    <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                      <button className="bt bo" disabled={update.isPending} onClick={() => update.mutate({ roomId: row.roomId, housekeeping: 'Dirty' })}>Mark dirty</button>
                      {row.housekeeping === 'Clean' ? (
                        <button className="bt bo" disabled={update.isPending} onClick={() => update.mutate({ roomId: row.roomId, housekeeping: 'Inspected' })}>Mark inspected</button>
                      ) : null}
                      <button className="bt bo" disabled={setOoo.isPending} onClick={() => markOoo(row)}>Out of order</button>
                    </div>
                  </div>
                ))}
              </div>
            ) : null}
          </div>

          <div className="sd">
            <div className="cd">
              <h2>Out of order</h2>
              {groups.ooo.length === 0 ? (
                <div className="empty-state">No out-of-order rooms.</div>
              ) : groups.ooo.map((row) => (
                <div key={row.roomId} style={{ marginBottom: 12 }}>
                  <b>{row.roomNumber} · {row.roomTypeName}</b>
                  <small style={{ display: 'block', color: '#5c554f', marginTop: 2 }}>{row.notes || 'No maintenance note'}</small>
                  <button className="bt bo" style={{ marginTop: 10 }} disabled={setOoo.isPending} onClick={() => setOoo.mutate({ roomId: row.roomId, occupancy: 'Vacant' })}>
                    Clear OOO
                  </button>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>
    </AppShell>
  );
}

export default HousekeepingPage;
