import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useParams } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';
import { RESERVATION_SOURCES } from '../../api/hotel';

interface RoomLine { roomTypeId: string; nightlyRate: string; }

/** Front Desk — Edit reservation. Loads a booking by id and saves changes
 *  through the reservations API; room lines can be added or removed. */
export function ReservationEditPage() {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const reservationQuery = useQuery({
    queryKey: ['frontdesk-reservation', id],
    queryFn: () => hotel.getReservation(id!),
    enabled: !!id,
  });
  const roomTypesQuery = useQuery({ queryKey: ['hotel-room-types'], queryFn: () => hotel.listRoomTypes(true) });
  const roomTypes = roomTypesQuery.data ?? [];

  const [arrivalDate, setArrivalDate] = useState('');
  const [departureDate, setDepartureDate] = useState('');
  const [adults, setAdults] = useState('1');
  const [children, setChildren] = useState('0');
  const [source, setSource] = useState('Phone');
  const [status, setStatus] = useState('Confirmed');
  const [companyOrAgent, setCompanyOrAgent] = useState('');
  const [advanceAmount, setAdvanceAmount] = useState('');
  const [specialRequests, setSpecialRequests] = useState('');
  const [notes, setNotes] = useState('');
  const [rooms, setRooms] = useState<RoomLine[]>([]);

  const r = reservationQuery.data;
  useEffect(() => {
    if (!r) return;
    setArrivalDate(r.arrivalDate);
    setDepartureDate(r.departureDate);
    setAdults(String(r.adults));
    setChildren(String(r.children));
    setSource(r.source);
    setStatus(r.status);
    setCompanyOrAgent(r.companyOrAgent ?? '');
    setAdvanceAmount(String(r.advanceAmount));
    setSpecialRequests(r.specialRequests ?? '');
    setNotes(r.notes ?? '');
    setRooms(r.rooms.map((room) => ({ roomTypeId: room.roomTypeId, nightlyRate: String(room.nightlyRate) })));
  }, [r]);

  const editableStatus = r?.status === 'Tentative' || r?.status === 'Confirmed';

  const nights = useMemo(() => {
    if (!arrivalDate || !departureDate) return 0;
    const a = new Date(arrivalDate); const d = new Date(departureDate);
    return Math.max(0, Math.round((d.getTime() - a.getTime()) / 86400000));
  }, [arrivalDate, departureDate]);

  const roomTotal = rooms.reduce((sum, line) => sum + (Number(line.nightlyRate) || 0), 0) * nights;

  // Advance/deposit money ACTUALLY collected: the "Advance deposit" field in
  // the form is a proposal until a tender is recorded here, and once it is,
  // the server keeps the total in step (an edit form can't overwrite it).
  const advancesQuery = useQuery({
    queryKey: ['hotel-reservation-advances', id],
    queryFn: () => hotel.listReservationAdvances(id!),
    enabled: !!id,
  });
  const advances = advancesQuery.data ?? [];
  const collected = advances.reduce((sum, p) => sum + p.amount, 0);
  const [advanceMode, setAdvanceMode] = useState('Cash');
  const [advanceEntry, setAdvanceEntry] = useState('');

  const takeAdvance = useMutation({
    mutationFn: () => {
      const amount = Number(advanceEntry) || 0;
      if (amount <= 0) throw new Error('Enter the amount received.');
      return hotel.addReservationAdvance(id!, { paymentMode: advanceMode, amount });
    },
    onSuccess: () => {
      setAdvanceEntry('');
      succeed('Advance recorded.');
      queryClient.invalidateQueries({ queryKey: ['hotel-reservation-advances', id] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservation', id] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
    },
    onError: fail,
  });

  const refundAdvance = useMutation({
    mutationFn: (paymentId: string) => hotel.removeReservationAdvance(id!, paymentId),
    onSuccess: () => {
      succeed('Advance entry removed.');
      queryClient.invalidateQueries({ queryKey: ['hotel-reservation-advances', id] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservation', id] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
    },
    onError: fail,
  });

  const save = useMutation({
    mutationFn: () => {
      if (nights <= 0) throw new Error('Departure must be after arrival.');
      if (rooms.length < 1) throw new Error('At least one room is required.');
      if (rooms.some((line) => !line.roomTypeId)) throw new Error('Every room line needs a room type.');
      const body: hotel.UpsertReservationRequest = {
        guestId: r!.guestId,
        guestCategoryId: r!.guestCategoryId,
        ratePlanId: r!.ratePlanId,
        arrivalDate, departureDate,
        adults: Number(adults) || 1,
        children: Number(children) || 0,
        source,
        status,
        companyOrAgent: companyOrAgent.trim() || null,
        advanceAmount: Number(advanceAmount) || 0,
        currencyId: r!.currencyId,
        specialRequests: specialRequests.trim() || null,
        notes: notes.trim() || null,
        rooms: rooms.map((line) => ({ roomTypeId: line.roomTypeId, nightlyRate: Number(line.nightlyRate) || 0 })),
      };
      return hotel.updateReservation(id!, body);
    },
    onSuccess: (saved) => {
      succeed(`Reservation ${saved.reservationNumber} updated.`);
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservations'] });
      queryClient.invalidateQueries({ queryKey: ['frontdesk-reservation', id] });
      navigate('/front-desk/reservations');
    },
    onError: fail,
  });

  const updateRoom = (index: number, patch: Partial<RoomLine>) =>
    setRooms((list) => list.map((line, i) => (i === index ? { ...line, ...patch } : line)));
  const addRoom = () => setRooms((list) => [...list, { roomTypeId: roomTypes[0]?.id ?? '', nightlyRate: '' }]);
  const removeRoom = (index: number) => setRooms((list) => list.filter((_, i) => i !== index));

  return (
    <AppShell title="Edit Reservation" subtitle="Front desk — modify a booking">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        {reservationQuery.isLoading ? (
          <div className="cd"><span className="spinner" /></div>
        ) : reservationQuery.isError || !r ? (
          <div className="cd">Reservation not found.</div>
        ) : (
          <div className="cols">
            <div className="mainc">
              <div className="tp"><span className="doc-sub">{r.reservationNumber}</span><span className="pl">{r.guestName}</span></div>

              <div className="cd">
                <h2>Stay</h2>
                <div className="fm">
                  <div className="fd"><label>Arrival</label><input className="input" type="date" value={arrivalDate} onChange={(e) => setArrivalDate(e.target.value)} /></div>
                  <div className="fd"><label>Departure</label><input className="input" type="date" value={departureDate} onChange={(e) => setDepartureDate(e.target.value)} /></div>
                  <div className="fd"><label>Adults</label><input className="input" type="number" min={1} value={adults} onChange={(e) => setAdults(e.target.value)} /></div>
                  <div className="fd"><label>Children</label><input className="input" type="number" min={0} value={children} onChange={(e) => setChildren(e.target.value)} /></div>
                  <div className="fd">
                    <label>Source</label>
                    <select className="input" value={source} onChange={(e) => setSource(e.target.value)}>
                      {RESERVATION_SOURCES.map((s) => <option key={s} value={s}>{s}</option>)}
                    </select>
                  </div>
                  <div className="fd">
                    <label>Status</label>
                    {editableStatus ? (
                      <select className="input" value={status} onChange={(e) => setStatus(e.target.value)}>
                        <option value="Confirmed">Confirmed</option>
                        <option value="Tentative">Tentative (hold)</option>
                      </select>
                    ) : (
                      <input className="input" value={status} readOnly disabled />
                    )}
                  </div>
                  <div className="fd"><label>Company or agent</label><input className="input" value={companyOrAgent} onChange={(e) => setCompanyOrAgent(e.target.value)} /></div>
                  <div className="fd"><label>Advance deposit</label><input className="input" type="number" min={0} value={advanceAmount} onChange={(e) => setAdvanceAmount(e.target.value)} /></div>
                </div>
              </div>

              <div className="cd">
                <div className="tp"><h2>Rooms</h2><button className="bt bo" onClick={addRoom}>+ Add room</button></div>
                {rooms.map((line, index) => (
                  <div className="fm" key={index} style={{ alignItems: 'flex-end' }}>
                    <div className="fd">
                      <label>Room type {index + 1}</label>
                      <select className="input" value={line.roomTypeId} onChange={(e) => updateRoom(index, { roomTypeId: e.target.value })}>
                        <option value="">—</option>
                        {roomTypes.map((rt) => <option key={rt.id} value={rt.id}>{rt.name}</option>)}
                      </select>
                    </div>
                    <div className="fd"><label>Nightly rate</label><input className="input" type="number" min={0} value={line.nightlyRate} onChange={(e) => updateRoom(index, { nightlyRate: e.target.value })} /></div>
                    <div className="fd" style={{ flex: 'none' }}>
                      <button className="bt bo" disabled={rooms.length <= 1} onClick={() => removeRoom(index)}>Remove</button>
                    </div>
                  </div>
                ))}
              </div>

              <div className="cd">
                <h2>Notes</h2>
                <div className="fm">
                  <div className="fd"><label>Special requests</label><input className="input" value={specialRequests} onChange={(e) => setSpecialRequests(e.target.value)} /></div>
                  <div className="fd"><label>Notes</label><input className="input" value={notes} onChange={(e) => setNotes(e.target.value)} /></div>
                </div>
              </div>
            </div>

            <div className="sd">
              <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                <h2>Summary</h2>
                <div className="tot"><span>Nights</span><span>{nights}</span></div>
                <div className="tot"><span>Rooms</span><span>{rooms.length}</span></div>
                <div className="tot"><span>Room total</span><span>{roomTotal.toFixed(2)}</span></div>
                <div className="tot"><span>Advance</span><span>{(Number(advanceAmount) || 0).toFixed(2)}</span></div>
                {r.cancellationFeeAmount > 0 ? (
                  <div className="tot" style={{ color: '#a33b3b' }}>
                    <span>Cancellation fee</span>
                    <span>{r.cancellationFeeAmount.toFixed(2)}</span>
                  </div>
                ) : null}
                <div className="tot bal"><span>Balance</span><span>{(roomTotal - (Number(advanceAmount) || 0)).toFixed(2)}</span></div>
                <button className={`bt${nights > 0 && rooms.length > 0 ? '' : ' dis'}`} disabled={nights <= 0 || rooms.length < 1 || save.isPending} onClick={() => save.mutate()}>
                  {save.isPending ? 'Saving…' : 'Save changes'}
                </button>
                <button className="bt bo" onClick={() => navigate('/front-desk/reservations')}>Cancel</button>
              </div>

              <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                <div className="tp">
                  <h2>Advance taken</h2>
                  <span className={`pl ${collected > 0 ? 'gn' : ''}`} style={{ marginTop: 0 }}>{collected.toFixed(2)}</span>
                </div>

                {advancesQuery.isLoading ? (
                  <span className="spinner" />
                ) : advances.length === 0 ? (
                  <div className="empty-state">No deposit collected yet.</div>
                ) : (
                  advances.map((p) => (
                    <div key={p.id} className="tot">
                      <span>
                        {p.paymentMode}{p.reference ? ` · ${p.reference}` : ''}
                        <small style={{ display: 'block', color: '#8a817a' }}>{new Date(p.receivedAtUtc).toLocaleString()}</small>
                      </span>
                      <span style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                        <span className="mono">{p.amount.toFixed(2)}</span>
                        <button
                          className="bt bo"
                          title="Reverse this entry"
                          disabled={refundAdvance.isPending}
                          onClick={() => refundAdvance.mutate(p.id)}
                        >
                          ✕
                        </button>
                      </span>
                    </div>
                  ))
                )}

                <div className="fm">
                  <div className="fd">
                    <label>Amount</label>
                    <input className="input" type="number" min={0} placeholder="0.00" value={advanceEntry} onChange={(e) => setAdvanceEntry(e.target.value)} />
                  </div>
                  <div className="fd">
                    <label>Tendered by</label>
                    <select className="input" value={advanceMode} onChange={(e) => setAdvanceMode(e.target.value)}>
                      {hotel.FOLIO_PAYMENT_MODES.map((m) => <option key={m} value={m}>{m}</option>)}
                    </select>
                  </div>
                </div>
                <button className="bt" disabled={takeAdvance.isPending} onClick={() => takeAdvance.mutate()}>
                  {takeAdvance.isPending ? 'Recording…' : 'Take advance'}
                </button>
              </div>
            </div>
          </div>
        )}
      </div>
    </AppShell>
  );
}

export default ReservationEditPage;
