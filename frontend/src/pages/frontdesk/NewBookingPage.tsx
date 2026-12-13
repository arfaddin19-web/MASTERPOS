import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { Banner, Modal, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';
import { RESERVATION_SOURCES } from '../../api/hotel';

function iso(d: Date) { return d.toISOString().slice(0, 10); }

const SOURCE_LABELS: Record<string, string> = {
  WalkIn: 'Walk-in', Phone: 'Phone', Online: 'Online', Agent: 'Agent', Other: 'Other',
};

/** Front Desk — New booking. Creates a reservation against live guest, rate
 *  plan and room type masters. Choosing a rate plan pulls its guest category
 *  and the per-room-type nightly rate. */
export function NewBookingPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const today = iso(new Date());
  const tomorrow = useMemo(() => { const d = new Date(); d.setDate(d.getDate() + 1); return iso(d); }, []);

  const [guestSearch, setGuestSearch] = useState('');
  const [guestId, setGuestId] = useState('');
  const [guestName, setGuestName] = useState('');
  const [showGuestModal, setShowGuestModal] = useState(false);
  const [newGuest, setNewGuest] = useState({ guestName: '', phone: '', nationality: '' });

  const [arrivalDate, setArrivalDate] = useState(today);
  const [departureDate, setDepartureDate] = useState(tomorrow);
  const [roomTypeId, setRoomTypeId] = useState('');
  const [roomCount, setRoomCount] = useState('1');
  const [nightlyRate, setNightlyRate] = useState('');
  const [adults, setAdults] = useState('2');
  const [children, setChildren] = useState('0');
  const [source, setSource] = useState('Phone');
  const [ratePlanId, setRatePlanId] = useState('');
  const [guestCategoryId, setGuestCategoryId] = useState('');
  const [companyOrAgent, setCompanyOrAgent] = useState('');
  const [advanceAmount, setAdvanceAmount] = useState('');
  const [specialRequests, setSpecialRequests] = useState('');
  const [notes, setNotes] = useState('');

  const guestsQuery = useQuery({
    queryKey: ['frontdesk-guest-search', guestSearch],
    queryFn: () => hotel.listGuests({ search: guestSearch.trim() || undefined, activeOnly: true }),
    enabled: guestSearch.trim().length >= 2,
  });
  const categoriesQuery = useQuery({ queryKey: ['hotel-guest-categories'], queryFn: () => hotel.listGuestCategories(true) });
  const roomTypesQuery = useQuery({ queryKey: ['hotel-room-types'], queryFn: () => hotel.listRoomTypes(true) });
  const ratePlansQuery = useQuery({ queryKey: ['hotel-rate-plans'], queryFn: () => hotel.listRatePlans(true) });
  const guests = guestsQuery.data ?? [];
  const categories = categoriesQuery.data ?? [];
  const roomTypes = roomTypesQuery.data ?? [];
  const ratePlans = ratePlansQuery.data ?? [];

  const nights = useMemo(() => {
    const a = new Date(arrivalDate); const d = new Date(departureDate);
    return Math.max(0, Math.round((d.getTime() - a.getTime()) / 86400000));
  }, [arrivalDate, departureDate]);
  const rate = Number(nightlyRate) || 0;
  const count = Number(roomCount) || 0;
  const roomTotal = rate * count * nights;
  const balance = roomTotal - (Number(advanceAmount) || 0);

  const selectedRatePlan = ratePlans.find((rp) => rp.id === ratePlanId) ?? null;

  // F11 — availability by type and dates: the booking screen shows how many
  // rooms of the chosen type are actually free (worst night), so a shortage
  // is discovered HERE instead of at check-in. The query covers the whole
  // range; only the selected type's row is surfaced.
  const availabilityQuery = useQuery({
    queryKey: ['frontdesk-availability', arrivalDate, departureDate],
    queryFn: () => hotel.getRoomTypeAvailability(arrivalDate, departureDate),
    enabled: nights > 0 && !!arrivalDate && !!departureDate,
  });
  const availability = (availabilityQuery.data ?? []).find((a) => a.roomTypeId === roomTypeId) ?? null;

  function applyRatePlan(id: string) {
    setRatePlanId(id);
    const rp = ratePlans.find((r) => r.id === id);
    if (!rp) return;
    setGuestCategoryId(rp.guestCategoryId);
    if (roomTypeId) {
      const line = rp.rates.find((x) => x.roomTypeId === roomTypeId);
      if (line) setNightlyRate(String(line.nightlyRate));
    }
  }

  function applyRoomType(id: string) {
    setRoomTypeId(id);
    if (selectedRatePlan) {
      const line = selectedRatePlan.rates.find((x) => x.roomTypeId === id);
      if (line) setNightlyRate(String(line.nightlyRate));
    }
  }

  const createGuest = useMutation({
    mutationFn: () => hotel.createGuest({
      guestName: newGuest.guestName.trim(),
      phone: newGuest.phone.trim(),
      // Nationality at creation (review F15): without it the check-in screen
      // can never raise its foreign-registration warning for a quick-created
      // guest.
      nationality: newGuest.nationality.trim() || null,
      isVip: false, isDoNotRent: false, loyaltyPoints: 0, isActive: true,
    }),
    onSuccess: (g) => {
      setGuestId(g.id); setGuestName(g.guestName); setGuestSearch('');
      setShowGuestModal(false); setNewGuest({ guestName: '', phone: '', nationality: '' });
      succeed('Guest created and selected.');
      queryClient.invalidateQueries({ queryKey: ['hotel-guests'] });
    },
    onError: fail,
  });

  const save = useMutation({
    mutationFn: (status: string) => {
      if (!guestId) throw new Error('Select or create a guest.');
      if (!roomTypeId) throw new Error('Choose a room type.');
      if (nights <= 0) throw new Error('Departure must be after arrival.');
      if (count < 1) throw new Error('At least one room is required.');
      if (availability && availability.available < count) {
        throw new Error(availability.available <= 0
          ? 'No rooms of this type are free for these dates.'
          : `Only ${availability.available} room(s) of this type are free for these dates.`);
      }
      const body: hotel.UpsertReservationRequest = {
        guestId,
        guestCategoryId: guestCategoryId || null,
        ratePlanId: ratePlanId || null,
        arrivalDate, departureDate,
        adults: Number(adults) || 1,
        children: Number(children) || 0,
        source,
        status,
        companyOrAgent: companyOrAgent.trim() || null,
        advanceAmount: Number(advanceAmount) || 0,
        specialRequests: specialRequests.trim() || null,
        notes: notes.trim() || null,
        rooms: Array.from({ length: count }, () => ({ roomTypeId, nightlyRate: rate })),
      };
      return hotel.createReservation(body);
    },
    onSuccess: (r) => {
      succeed(`Reservation ${r.reservationNumber} created.`);
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
      // Same-day booking: go straight to check-in with it preselected — the
      // walk-in flow no longer hops New Booking → list → check-in (F17).
      if (r.arrivalDate === arrivalDate) navigate(`/front-desk/check-in?reservation=${r.id}`);
      else navigate('/front-desk/reservations');
    },
    onError: fail,
  });

  const canSave = !!guestId && !!roomTypeId && nights > 0 && count >= 1
    && (!availability || availability.available >= count);

  return (
    <AppShell title="New Booking" subtitle="Front desk — create a reservation">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="cols">
          <div className="mainc">
            <div className="tp"><h1>New booking</h1><span className="pl">Source: {SOURCE_LABELS[source] ?? source}</span></div>

            <div className="cd">
              <h2>Guest</h2>
              {guestId ? (
                <div className="ck">
                  <div><b>{guestName}</b><small>Selected guest</small></div>
                  <button className="bt bo" onClick={() => { setGuestId(''); setGuestName(''); }}>Change</button>
                </div>
              ) : (
                <>
                  <div className="fm">
                    <div className="fd">
                      <label>Search guest</label>
                      <input className="input" placeholder="Name, phone or ID" value={guestSearch} onChange={(e) => setGuestSearch(e.target.value)} />
                    </div>
                  </div>
                  {guestSearch.trim().length >= 2 && (
                    <div style={{ marginTop: 8 }}>
                      {guests.length === 0 ? (
                        <div className="empty-state">No matching guest.</div>
                      ) : guests.slice(0, 8).map((g) => (
                        <button key={g.id} type="button" className="ck" style={{ width: '100%', textAlign: 'left' }}
                          onClick={() => { setGuestId(g.id); setGuestName(g.guestName); }}>
                          <div><b>{g.guestName}</b><small>{g.phone}</small></div>
                          <span className="pl" style={{ marginTop: 0 }}>Select</span>
                        </button>
                      ))}
                    </div>
                  )}
                  <div style={{ marginTop: 10 }}><button className="bt bo" onClick={() => setShowGuestModal(true)}>+ New guest</button></div>
                </>
              )}
              <div className="fm" style={{ marginTop: 12 }}>
                <div className="fd">
                  <label>Guest category</label>
                  <select className="input" value={guestCategoryId} onChange={(e) => setGuestCategoryId(e.target.value)}>
                    <option value="">—</option>
                    {categories.map((c) => <option key={c.id} value={c.id}>{c.name} · {c.currencyCode}</option>)}
                  </select>
                </div>
                <div className="fd"><label>Company or agent (optional)</label><input className="input" value={companyOrAgent} onChange={(e) => setCompanyOrAgent(e.target.value)} /></div>
                <div className="fd">
                  <label>Source</label>
                  <select className="input" value={source} onChange={(e) => setSource(e.target.value)}>
                    {RESERVATION_SOURCES.map((s) => <option key={s} value={s}>{SOURCE_LABELS[s] ?? s}</option>)}
                  </select>
                </div>
              </div>
            </div>

            <div className="cd">
              <h2>Stay</h2>
              <div className="fm">
                <div className="fd">
                  <label>Rate plan</label>
                  <select className="input" value={ratePlanId} onChange={(e) => applyRatePlan(e.target.value)}>
                    <option value="">—</option>
                    {ratePlans.map((rp) => <option key={rp.id} value={rp.id}>{rp.name}</option>)}
                  </select>
                </div>
                <div className="fd"><label>Arrival</label><input className="input" type="date" value={arrivalDate} onChange={(e) => setArrivalDate(e.target.value)} /></div>
                <div className="fd"><label>Departure</label><input className="input" type="date" value={departureDate} onChange={(e) => setDepartureDate(e.target.value)} /></div>
                <div className="fd">
                  <label>Room type</label>
                  <select className="input" value={roomTypeId} onChange={(e) => applyRoomType(e.target.value)}>
                    <option value="">—</option>
                    {roomTypes.map((rt) => <option key={rt.id} value={rt.id}>{rt.name}</option>)}
                  </select>
                </div>
                <div className="fd"><label>Rooms</label><input className="input" type="number" min={1} value={roomCount} onChange={(e) => setRoomCount(e.target.value)} /></div>
                <div className="fd"><label>Nightly rate</label><input className="input" type="number" min={0} value={nightlyRate} onChange={(e) => setNightlyRate(e.target.value)} /></div>
                <div className="fd"><label>Adults</label><input className="input" type="number" min={1} value={adults} onChange={(e) => setAdults(e.target.value)} /></div>
                <div className="fd"><label>Children</label><input className="input" type="number" min={0} value={children} onChange={(e) => setChildren(e.target.value)} /></div>
                {availability ? (
                  <div className="fd" style={{ flex: '1 1 100%' }}>
                    <label>Availability</label>
                    <span
                      className={`pl${availability.available <= 0 ? ' rd' : availability.available < count ? ' am' : ' gn'}`}
                      style={{ marginTop: 0 }}
                    >
                      {availability.available <= 0
                        ? 'None of this type free for these dates'
                        : `${availability.available} of ${availability.totalRooms} free for these dates`}
                      {availability.outOfOrder > 0 ? ` (${availability.outOfOrder} out of order)` : ''}
                    </span>
                  </div>
                ) : null}
              </div>
            </div>

            <div className="cd">
              <h2>Advance and notes</h2>
              <div className="fm">
                <div className="fd"><label>Advance deposit</label><input className="input" type="number" min={0} value={advanceAmount} onChange={(e) => setAdvanceAmount(e.target.value)} /></div>
                <div className="fd"><label>Special requests</label><input className="input" value={specialRequests} onChange={(e) => setSpecialRequests(e.target.value)} /></div>
                <div className="fd"><label>Notes</label><input className="input" value={notes} onChange={(e) => setNotes(e.target.value)} /></div>
              </div>
            </div>
          </div>

          <div className="sd">
            <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
              <h2>Summary</h2>
              <div className="tot"><span>Rate plan</span><span>{selectedRatePlan?.name ?? '—'}</span></div>
              <div className="tot">
                <span>{rate ? `${rate.toFixed(2)} × ${nights} night${nights === 1 ? '' : 's'}${count > 1 ? ` × ${count} rooms` : ''}` : 'Room total'}</span>
                <span>{roomTotal.toFixed(2)}</span>
              </div>
              <div className="tot"><span>Advance</span><span>{(Number(advanceAmount) || 0).toFixed(2)}</span></div>
              <div className="tot bal"><span>Balance</span><span>{balance.toFixed(2)}</span></div>
              {selectedRatePlan?.cancellationPolicyName ? (
                <span className="pl" style={{ alignSelf: 'flex-start' }}>{selectedRatePlan.cancellationPolicyName}</span>
              ) : null}
              <button className={`bt${canSave ? '' : ' dis'}`} disabled={!canSave || save.isPending} onClick={() => save.mutate('Confirmed')}>
                {save.isPending ? 'Saving…' : 'Confirm booking'}
              </button>
              <button className={`bt bo${canSave ? '' : ' dis'}`} disabled={!canSave || save.isPending} onClick={() => save.mutate('Tentative')}>
                Save as hold
              </button>
            </div>
          </div>
        </div>

        {showGuestModal && (
          <Modal title="New Guest" onClose={() => setShowGuestModal(false)}>
            <div className="field"><label>Guest name</label><input className="input" value={newGuest.guestName} onChange={(e) => setNewGuest((g) => ({ ...g, guestName: e.target.value }))} /></div>
            <div className="field"><label>Phone</label><input className="input mono" value={newGuest.phone} onChange={(e) => setNewGuest((g) => ({ ...g, phone: e.target.value }))} /></div>
            <div className="field"><label>Nationality (optional)</label><input className="input" placeholder="e.g. Nepali" value={newGuest.nationality} onChange={(e) => setNewGuest((g) => ({ ...g, nationality: e.target.value }))} /></div>
            <button className="btn btn-primary btn-block" disabled={createGuest.isPending} onClick={() => createGuest.mutate()}>
              {createGuest.isPending ? <span className="spinner" /> : 'Create Guest'}
            </button>
          </Modal>
        )}
      </div>
    </AppShell>
  );
}

export default NewBookingPage;
