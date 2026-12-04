import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { getRoomBoard, type RoomBoardRowDto } from '../../api/hotel';

function tileClass(row: RoomBoardRowDto): string {
  if (row.occupancy === 'OutOfOrder') return 't oo';
  if (row.occupancy === 'Occupied') return 't oc';
  if (row.housekeeping === 'Dirty') return 't di';
  return 't cl';
}

function subLabel(row: RoomBoardRowDto): string {
  if (row.occupancy === 'OutOfOrder') return 'Out of order';
  if (row.occupancy === 'Occupied') return row.guestName || 'Occupied';
  return row.housekeeping === 'Dirty' ? 'Vacant dirty' : 'Vacant clean';
}

/** Front Desk — Room Board. Live room inventory joined with occupancy and
 *  housekeeping state served by the front-desk back-end. */
export function RoomBoardPage() {
  const boardQuery = useQuery({ queryKey: ['frontdesk-room-board'], queryFn: getRoomBoard });
  const rows = boardQuery.data ?? [];

  const byFloor = useMemo(() => {
    const groups = new Map<string, RoomBoardRowDto[]>();
    for (const row of rows) {
      const key = row.floorBlockName || 'Unassigned floor';
      const list = groups.get(key) ?? [];
      list.push(row);
      groups.set(key, list);
    }
    return [...groups.entries()].sort((a, b) => a[0].localeCompare(b[0], undefined, { numeric: true }));
  }, [rows]);

  const counts = useMemo(() => ({
    vacantClean: rows.filter((r) => r.occupancy === 'Vacant' && r.housekeeping !== 'Dirty').length,
    vacantDirty: rows.filter((r) => r.occupancy === 'Vacant' && r.housekeeping === 'Dirty').length,
    occupied: rows.filter((r) => r.occupancy === 'Occupied').length,
    ooo: rows.filter((r) => r.occupancy === 'OutOfOrder').length,
  }), [rows]);

  return (
    <AppShell title="Room Board" subtitle="Front desk — live room status">
      <div className="hms-page">
        <div className="tp">
          <div className="tbs">
            <span className="pl" style={{ marginTop: 0 }}>All {rows.length}</span>
            <span className="pl gn" style={{ marginTop: 0 }}>Vacant clean {counts.vacantClean}</span>
            <span className="pl am" style={{ marginTop: 0 }}>Vacant dirty {counts.vacantDirty}</span>
            <span className="pl ink" style={{ marginTop: 0 }}>Occupied {counts.occupied}</span>
            <span className="pl rd" style={{ marginTop: 0 }}>Out of order {counts.ooo}</span>
          </div>
          <div className="tbs">
            <button className="bt bo" onClick={() => boardQuery.refetch()} disabled={boardQuery.isFetching}>Refresh</button>
            <Link className="bt" to="/front-desk/new-booking">New booking</Link>
          </div>
        </div>

        {boardQuery.isLoading ? (
          <div className="cd"><span className="spinner" /></div>
        ) : rows.length === 0 ? (
          <div className="cd"><div className="empty-state">No rooms yet. Add them under Hotel &rarr; Rooms.</div></div>
        ) : (
          byFloor.map(([floor, list]) => (
            <div className="cd" key={floor}>
              <div className="fl">{floor}</div>
              <div className="gd" style={{ marginTop: 12 }}>
                {list.map((row) => (
                  <div className={tileClass(row)} key={row.roomId} title={`${row.roomTypeName} — ${subLabel(row)}`}>
                    <b>{row.roomNumber}</b>
                    <span>{row.roomTypeName}</span>
                    <i>{subLabel(row)}</i>
                    {row.dueOut ? <u>Due out</u> : null}
                    {row.occupancy === 'Occupied' && row.currentStayId ? (
                      <Link to={`/front-desk/folio/${row.currentStayId}`} className="bt bo" style={{ padding: '2px 6px', fontSize: 10 }}>Open Bill</Link>
                    ) : null}
                  </div>
                ))}
              </div>
            </div>
          ))
        )}
      </div>
    </AppShell>
  );
}

export default RoomBoardPage;
