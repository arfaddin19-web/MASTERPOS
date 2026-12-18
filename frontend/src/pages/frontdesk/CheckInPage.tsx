import { useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import { useAuth } from '../../auth/AuthContext';
import {
  checkIn, getGuest, getRoomBoard, listArrivals, listCurrencies, listExchangeRates, listGuestCategories,
  type ReservationDto, type RoomBoardRowDto,
} from '../../api/hotel';

/** Front Desk — Check-in. Picks an arrival, assigns a vacant room of the
 *  reserved type and checks the guest in. */
export function CheckInPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const { session } = useAuth();
  const companyName = session?.companyName ?? 'MasterPOS';
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [roomId, setRoomId] = useState('');

  const arrivalsQuery = useQuery({ queryKey: ['frontdesk-arrivals'], queryFn: () => listArrivals() });
  const boardQuery = useQuery({ queryKey: ['frontdesk-room-board'], queryFn: getRoomBoard });
  const arrivals = arrivalsQuery.data ?? [];
  const board = boardQuery.data ?? [];

  const selected: ReservationDto | null = arrivals.find((a) => a.id === selectedId) ?? null;

  // F17 — arriving from a just-created same-day booking (?reservation=id):
  // preselect it so the walk-in flow is New Booking → Check-in, no list hop.
  // Ignored silently when the id isn't in today's arrivals (e.g. the business
  // date differs) — the page then behaves exactly as before.
  const [searchParams] = useSearchParams();
  const preselectId = searchParams.get('reservation');
  useEffect(() => {
    if (preselectId && arrivals.some((a) => a.id === preselectId)) setSelectedId(preselectId);
  }, [preselectId, arrivals]);

  const guestQuery = useQuery({
    queryKey: ['frontdesk-guest', selected?.guestId],
    queryFn: () => getGuest(selected!.guestId),
    enabled: !!selected,
  });
  const guest = guestQuery.data;
  const foreignPending = !!guest && !!guest.nationality && !guest.idNumber && !guest.visaNumber;
  // F15 — a guest with NO id on file at all (the foreign chip already covers
  // nationality-filled guests; this catches everyone else, e.g. quick-created
  // domestic guests). Warning only, never blocking.
  const idMissing = !!guest && !guest.idNumber && !foreignPending;

  // F9 — FX staleness: check-in silently applies the latest rate on or before
  // the arrival date, so a months-old rate converts the whole stay without a
  // word. Warn (never block) for foreign-priced stays; the server still
  // refuses only when the currency has no rate at all.
  const currenciesQuery = useQuery({ queryKey: ['hotel-currencies'], queryFn: () => listCurrencies() });
  const categoriesQuery = useQuery({ queryKey: ['hotel-guest-categories'], queryFn: () => listGuestCategories() });
  const ratesQuery = useQuery({ queryKey: ['hotel-exchange-rates'], queryFn: () => listExchangeRates(), enabled: !!selected });

  // Which currency this stay prices in: the reservation's own, else its guest
  // category's — the same resolution order as the server's ToBaseCurrencyAsync.
  const stayCurrencyId = selected?.currencyId
    ?? (selected?.guestCategoryId
      ? (categoriesQuery.data ?? []).find((c) => c.id === selected.guestCategoryId)?.currencyId
      : undefined);
  const stayCurrency = (currenciesQuery.data ?? []).find((c) => c.id === stayCurrencyId);
  const isForeignStay = !!stayCurrency && !stayCurrency.isBaseCurrency;
  const currencyRates = (ratesQuery.data ?? []).filter((r) => r.currencyCode === stayCurrency?.code);
  const fxApplicable = currencyRates
    .filter((r) => !!selected && r.rateDate <= selected.arrivalDate)
    .sort((a, b) => b.rateDate.localeCompare(a.rateDate))[0];
  const fxForecastDays = fxApplicable && selected
    ? Math.round((Date.parse(`${selected.arrivalDate}T00:00:00Z`) - Date.parse(`${fxApplicable.rateDate}T00:00:00Z`)) / 86400000)
    : null;

  const roomLine = selected?.rooms[0];
  const availableRooms = useMemo<RoomBoardRowDto[]>(
    () => board.filter((r) => r.occupancy === 'Vacant' && (!roomLine || r.roomTypeId === roomLine.roomTypeId)),
    [board, roomLine],
  );

  const totalRoom = selected
    ? selected.rooms.reduce((sum, r) => sum + r.nightlyRate, 0) * selected.nights
    : 0;
  const balance = selected ? totalRoom - selected.advanceAmount : 0;

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['frontdesk-arrivals'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-room-board'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
  };

  const doCheckIn = useMutation({
    mutationFn: () => {
      if (!selected) throw new Error('Select an arrival first.');
      if (!roomId) throw new Error('Assign a room.');
      return checkIn({
        reservationId: selected.id,
        reservationRoomId: roomLine?.id ?? null,
        roomId,
        guestId: selected.guestId,
        expectedCheckOut: selected.departureDate,
      });
    },
    onSuccess: () => {
      invalidate();
      succeed('Guest checked in.');
      setSelectedId(null);
      setRoomId('');
    },
    onError: fail,
  });

  /** Guest registration card — the paperless card a hotel keeps on file for
   *  the stay. Self-contained HTML in its own window so the print dialog gets
   *  the card alone (not the check-in screen), with no dependency on the app's
   *  own print CSS. */
  const printRegistrationCard = () => {
    if (!selected) return;
    const room = availableRooms.find((r) => r.roomId === roomId);
    const rows: Array<[string, string]> = [
      ['Reservation no.', selected.reservationNumber],
      ['Guest', selected.guestName],
      ['Phone', guest?.phone ?? '—'],
      ['Nationality', guest?.nationality ?? '—'],
      ['ID / passport', guest?.idNumber ?? '—'],
      ['Visa expiry', guest?.visaExpiry ?? '—'],
      ['Room', room ? `${room.roomNumber} · ${room.roomTypeName}` : roomLine?.roomTypeName ?? '—'],
      ['Arrival', selected.arrivalDate],
      ['Departure', selected.departureDate],
      ['Nights', String(selected.nights)],
      ['Adults / children', `${selected.adults} / ${selected.children}`],
      ['Rate plan', selected.ratePlanName ?? '—'],
      ['Room total', totalRoom.toFixed(2)],
      ['Advance paid', selected.advanceAmount.toFixed(2)],
      ['Balance on arrival', balance.toFixed(2)],
    ];
    const esc = (v: string) => v.replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[c] as string);
    const w = window.open('', '_blank', 'width=640,height=860');
    if (!w) return;
    w.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>Registration card</title>
<style>
  body { font-family: Georgia, 'Times New Roman', serif; margin: 34px; color: #111; }
  h1 { font-size: 17px; letter-spacing: 2px; text-transform: uppercase; margin: 0 0 2px; }
  .sub { font-size: 11px; color: #666; letter-spacing: 1px; text-transform: uppercase; margin-bottom: 18px; }
  table { width: 100%; border-collapse: collapse; font-size: 13px; }
  td { padding: 7px 6px; border-bottom: 1px solid #ddd; vertical-align: top; }
  td.k { width: 38%; color: #555; text-transform: uppercase; font-size: 10.5px; letter-spacing: .8px; padding-top: 10px; }
  .sign { display: flex; gap: 40px; margin-top: 46px; }
  .sign div { flex: 1; border-top: 1px solid #333; padding-top: 6px; font-size: 11px; color: #555; }
  .foot { margin-top: 26px; font-size: 10.5px; color: #888; }
</style></head><body>
<h1>${esc(companyName)}</h1>
<div class="sub">Guest registration card</div>
<table>${rows.map(([k, v]) => `<tr><td class="k">${k}</td><td>${esc(v || '—')}</td></tr>`).join('')}</table>
<div class="sign"><div>Guest signature</div><div>Received by</div></div>
<div class="foot">Printed ${new Date().toLocaleString()} · ${esc(selected.guestName)} · ${esc(selected.reservationNumber)}</div>
</body></html>`);
    w.document.close();
    w.focus();
    w.print();
  };

  return (
    <AppShell title="Check-in">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="cols">
          <div className="sd" style={{ maxWidth: 300 }}>
            <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
              <h2>Arriving today · {arrivals.length}</h2>
              {arrivalsQuery.isLoading ? (
                <span className="spinner" />
              ) : arrivals.length === 0 ? (
                <div className="empty-state">No arrivals scheduled.</div>
              ) : (
                arrivals.map((a) => (
                  <button
                    key={a.id}
                    type="button"
                    className={`ar${a.id === selectedId ? ' on' : ''}`}
                    onClick={() => { setSelectedId(a.id); setRoomId(''); }}
                  >
                    <b>{a.guestName}</b>
                    <small>
                      {a.rooms[0]?.roomTypeName ?? 'Room'} · {a.nights} night{a.nights === 1 ? '' : 's'}
                      {a.guestCategoryName ? ` · ${a.guestCategoryName}` : a.companyOrAgent ? ` · ${a.companyOrAgent}` : ''}
                    </small>
                  </button>
                ))
              )}
              <Link className="bt bo" to="/front-desk/new-booking">Walk-in check-in</Link>
            </div>
          </div>

          <div className="mainc">
            <div className="cd">
              <div className="tp">
                <span className="doc-sub">{selected ? `Check-in · ${selected.guestName}` : 'Check-in'}</span>
                <div className="tbs">
                  <span className="pl" style={{ marginTop: 0 }}>{selected ? selected.reservationNumber : 'No guest selected'}</span>
                  {foreignPending ? <span className="pl am" style={{ marginTop: 0 }}>Foreign registration pending</span> : null}
                  {idMissing ? <span className="pl am" style={{ marginTop: 0 }}>ID not on file</span> : null}
                  {isForeignStay && selected ? (
                    currencyRates.length === 0 ? (
                      <span className="pl rd" style={{ marginTop: 0 }}>No exchange rate — check-in will be refused</span>
                    ) : !fxApplicable ? (
                      <span className="pl am" style={{ marginTop: 0 }}>No rate on or before arrival — the latest rate will be applied</span>
                    ) : (fxForecastDays ?? 0) > 7 ? (
                      <span className="pl am" style={{ marginTop: 0 }}>FX rate from {fxApplicable.rateDate} — enter a fresh rate</span>
                    ) : null
                  ) : null}
                </div>
              </div>
              <div className="fm" style={{ marginTop: 14 }}>
                <div className="fd"><label>Guest name</label><input className="input" value={selected?.guestName ?? ''} readOnly disabled /></div>
                <div className="fd"><label>Phone</label><input className="input" value={guest?.phone ?? ''} readOnly disabled /></div>
                <div className="fd"><label>Nationality</label><input className="input" value={guest?.nationality ?? ''} readOnly disabled /></div>
                <div className="fd"><label>Passport number</label><input className="input" value={guest?.idNumber ?? ''} readOnly disabled /></div>
                <div className="fd"><label>Visa expiry</label><input className="input" value={guest?.visaExpiry ?? ''} readOnly disabled /></div>
                <div className="fd"><label>Departure</label><input className="input" value={selected?.departureDate ?? ''} readOnly disabled /></div>
              </div>
            </div>

            <div className="cd">
              <h2>Assign room</h2>
              {!selected ? (
                <div className="empty-state">Pick an arrival to assign a room.</div>
              ) : availableRooms.length === 0 ? (
                <div className="empty-state">No vacant room of type {roomLine?.roomTypeName}.</div>
              ) : (
                <div className="tbs" style={{ marginTop: 12 }}>
                  {availableRooms.map((r) => (
                    <button
                      key={r.roomId}
                      type="button"
                      className={`rm${roomId === r.roomId ? ' on' : ''}`}
                      onClick={() => setRoomId(r.roomId)}
                    >
                      {r.roomNumber}{!roomLine ? ` · ${r.roomTypeName}` : ''}
                    </button>
                  ))}
                </div>
              )}
            </div>
          </div>

          <div className="sd">
            <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
              <h2>Stay</h2>
              <div className="tot"><span>Rate plan</span><span>{selected?.ratePlanName ?? '—'}</span></div>
              <div className="tot"><span>{selected ? `${selected.nights} night${selected.nights === 1 ? '' : 's'}` : 'Nights'}</span><span>{selected ? totalRoom.toFixed(2) : '—'}</span></div>
              <div className="tot"><span>Advance paid</span><span>{selected ? selected.advanceAmount.toFixed(2) : '—'}</span></div>
              <div className="tot bal"><span>Balance</span><span>{selected ? balance.toFixed(2) : '—'}</span></div>
              <button className="bt bo" disabled={!selected} onClick={printRegistrationCard}>Print registration card</button>
              <button
                className={`bt${selected && roomId ? '' : ' dis'}`}
                disabled={!selected || !roomId || doCheckIn.isPending}
                title={!selected ? 'Select an arrival from the list first' : !roomId ? 'Click a room in "Assign room" below to select it' : undefined}
                onClick={() => doCheckIn.mutate()}
              >
                {doCheckIn.isPending ? 'Checking in…' : 'Check in'}
              </button>
            </div>
          </div>
        </div>
      </div>
    </AppShell>
  );
}

export default CheckInPage;
