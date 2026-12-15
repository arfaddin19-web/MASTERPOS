import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import { getNightAudit, listExchangeRates, reopenNightAudit, runNightAudit } from '../../api/hotel';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
function fmtDate(iso: string | null | undefined) {
  if (!iso) return '—';
  const [y, m, d] = iso.split('-');
  return `${Number(d)} ${MONTHS[Number(m) - 1]} ${y}`;
}

/** Front Desk — Night Audit. Reads tonight's numbers, shows the closing
 *  checklist and closes the business day (marks overdue arrivals no-show,
 *  posts room-night charges and advances the date). */
export function NightAuditPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const auditQuery = useQuery({ queryKey: ['frontdesk-night-audit'], queryFn: getNightAudit });
  const audit = auditQuery.data;
  const ratesQuery = useQuery({ queryKey: ['hotel-exchange-rates'], queryFn: () => listExchangeRates() });
  const rates = ratesQuery.data ?? [];

  const run = useMutation({
    mutationFn: () => runNightAudit({}),
    onSuccess: (d) => {
      succeed(`Night audit run. Business date is now ${d.businessDate}.`);
      queryClient.invalidateQueries({ queryKey: ['frontdesk-night-audit'] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-arrivals'] });
    },
    onError: fail,
  });

  const reopen = useMutation({
    mutationFn: (reason: string) => reopenNightAudit(reason),
    onSuccess: () => {
      succeed('Night audit reopened — the business date rolled back and its room charges reversed.');
      queryClient.invalidateQueries({ queryKey: ['frontdesk-night-audit'] });
      queryClient.invalidateQueries({ queryKey: ['folio-stay'] });
      queryClient.invalidateQueries({ queryKey: ['hotel-folios'] });
    },
    onError: fail,
  });

  const businessDate = audit?.businessDate ?? null;
  const pendingItems = audit?.pendingItems ?? 0;
  const arrivalsDue = audit?.arrivalsDue ?? 0;
  const departuresDue = audit?.departuresDue ?? 0;
  const dirtyRooms = audit?.dirtyRooms ?? 0;
  const roomChargeCount = audit?.roomChargeCount ?? 0;
  const roomChargeAmount = audit?.roomChargeAmount ?? 0;

  const todayRate = businessDate ? rates.find((r) => r.rateDate === businessDate) : undefined;
  const ranToday = !!audit?.lastRunAtUtc && new Date(audit.lastRunAtUtc).toDateString() === new Date().toDateString();

  return (
    <AppShell title="Night Audit" subtitle="Front desk — close the business day">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="cols">
          <div className="mainc">
            <div className="tp">
              <span className="doc-sub">Night audit · {fmtDate(businessDate)}</span>
              <span className={`pl ${pendingItems ? 'am' : 'gn'}`}>
                {pendingItems ? `${pendingItems} item${pendingItems === 1 ? '' : 's'} to resolve` : 'Ready to close'}
              </span>
            </div>
            <div className="cd">
              <h2>Checklist</h2>

              <div className="ck">
                <div>
                  <b>Arrivals not checked in</b>
                  <small>{arrivalsDue ? `${arrivalsDue} booking${arrivalsDue === 1 ? '' : 's'} arriving today have not checked in` : 'All arrivals are checked in'}</small>
                </div>
                <span className={`pl ${arrivalsDue ? 'rd' : 'gn'}`} style={{ marginTop: 0 }}>{arrivalsDue ? 'Resolve first' : 'Done'}</span>
                {arrivalsDue ? <Link className="bt bo" to="/front-desk/reservations">Mark no-show</Link> : <span />}
              </div>

              <div className="ck">
                <div>
                  <b>Departures not checked out</b>
                  <small>{departuresDue ? `${departuresDue} stay${departuresDue === 1 ? '' : 's'} past the expected check-out` : 'No overdue departures'}</small>
                </div>
                <span className={`pl ${departuresDue ? 'rd' : 'gn'}`} style={{ marginTop: 0 }}>{departuresDue ? 'Resolve first' : 'Done'}</span>
                {departuresDue ? <Link className="bt bo" to="/front-desk/check-out">Check out</Link> : <span />}
              </div>

              <div className="ck">
                <div>
                  <b>Exchange rate</b>
                  <small>{todayRate ? `1 ${todayRate.currencyCode} = ${todayRate.appliedRate}, entered today` : 'No rate entered for the business date'}</small>
                </div>
                <span className={`pl ${todayRate ? 'gn' : 'am'}`} style={{ marginTop: 0 }}>{todayRate ? 'Done' : 'Needs entry'}</span>
                <span />
              </div>

              <div className="ck">
                <div>
                  <b>Dirty rooms</b>
                  <small>{dirtyRooms ? `${dirtyRooms} room${dirtyRooms === 1 ? '' : 's'} awaiting housekeeping` : 'All rooms are clean'}</small>
                </div>
                <span className={`pl ${dirtyRooms ? 'am' : 'gn'}`} style={{ marginTop: 0 }}>{dirtyRooms ? 'Note' : 'OK'}</span>
                <span />
              </div>

              {audit?.lastNotes ? (
                <div className="ck">
                  <div><b>Last night&apos;s note</b><small>{audit.lastNotes}</small></div>
                  <span />
                </div>
              ) : null}
            </div>
          </div>

          <div className="sd">
            <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
              <h2>Tonight&apos;s posting</h2>
              <div className="tot"><span>Room charges · {roomChargeCount} room{roomChargeCount === 1 ? '' : 's'}</span><span className="mono">{roomChargeAmount.toFixed(2)}</span></div>
              <div className="tot bal"><span>Total posted</span><span className="mono">{roomChargeAmount.toFixed(2)}</span></div>
              <small>Moves the business date to {fmtDate(audit?.nextBusinessDate)} and locks {fmtDate(businessDate)}.</small>
              <button className="bt" disabled={run.isPending || auditQuery.isLoading} onClick={() => run.mutate()}>
                {run.isPending ? 'Running…' : 'Run night audit'}
              </button>
              {ranToday ? <span className="pl gn" style={{ alignSelf: 'flex-start' }}>Closed for today</span> : null}
              {audit?.lastRunAtUtc ? (
                <button
                  className="bt bo"
                  disabled={reopen.isPending}
                  onClick={() => {
                    const reason = window.prompt(
                      'Why reopen the last night audit? It reverses the room charges that audit posted (bills already settled are left untouched).',
                    );
                    if (reason === null) return;
                    if (!reason.trim()) { fail(new Error('A reason is required.')); return; }
                    reopen.mutate(reason.trim());
                  }}
                >
                  {reopen.isPending ? 'Reopening…' : 'Reopen last audit'}
                </button>
              ) : null}
              <h2 style={{ marginTop: 6 }}>Reports after posting</h2>
              <div className="tbs">
                <Link className="bt bo" to="/hotel/reports/occupancy">Open hotel reports</Link>
              </div>
            </div>
          </div>
        </div>
      </div>
    </AppShell>
  );
}

export default NightAuditPage;
