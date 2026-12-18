import { useMemo, useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import { getBookingAvailability, placeBooking, type PublicBooking } from '../../api/booking';
import { getAppInfo } from '../../api/appInfo';
import { PRODUCT_NAME } from '../../lib/edition';

function iso(d: Date) {
  const d2 = new Date(d);
  d2.setDate(d2.getDate());
  return `${d2.getFullYear()}-${String(d2.getMonth() + 1).padStart(2, '0')}-${String(d2.getDate()).padStart(2, '0')}`;
}

function money(n: number) {
  return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function day(s: string) {
  return new Date(`${s}T00:00:00`).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
}

/** Public booking page (/book) — no sign-in required. Shows only the room
 *  types the hotel's default rate plan prices, against the same worst-night
 *  availability the front desk sees, and lands the booking in the arrivals
 *  list as a normal Confirmed reservation. */
export function BookingPage() {
  const { banner, fail, succeed, clear } = useBanner();

  const today = iso(new Date());
  const tomorrow = useMemo(() => iso(new Date(Date.now() + 86400000)), []);

  const [arrival, setArrival] = useState(today);
  const [departure, setDeparture] = useState(tomorrow);
  const [roomTypeId, setRoomTypeId] = useState('');
  const [rooms, setRooms] = useState('1');
  const [adults, setAdults] = useState('2');
  const [children, setChildren] = useState('0');
  const [guestName, setGuestName] = useState('');
  const [phone, setPhone] = useState('');
  const [confirmed, setConfirmed] = useState<PublicBooking | null>(null);

  const nights = useMemo(() => {
    const a = new Date(`${arrival}T00:00:00`).getTime();
    const d = new Date(`${departure}T00:00:00`).getTime();
    return Math.max(0, Math.round((d - a) / 86400000));
  }, [arrival, departure]);

  // Whether the server even has the booking engine on (app-info, anonymous,
  // cached): when off we must NOT fire the availability request — QA BUG-005
  // saw a guaranteed 404 on every visit to a disabled install.
  const infoQuery = useQuery({ queryKey: ['app-info'], queryFn: getAppInfo, staleTime: 5 * 60_000 });
  const bookingOff = infoQuery.isSuccess && infoQuery.data?.bookingEnabled === false;

  const availability = useQuery({
    queryKey: ['booking-availability', arrival, departure],
    queryFn: () => getBookingAvailability(arrival, departure),
    // Wait for app-info FIRST (isFetched): without it the query fired on
    // the first render — before the flag arrived — which is exactly the
    // guaranteed-404 QA BUG-005 reported. On an app-info ERROR we still
    // fall through to the old behaviour (ask the server, show its answer).
    enabled: nights > 0 && infoQuery.isFetched && !bookingOff,
    retry: false,
  });

  const roomTypes = availability.data?.roomTypes ?? [];
  const selected = roomTypes.find((t) => t.roomTypeId === roomTypeId) ?? null;
  const roomCount = Number(rooms) || 0;
  const tooMany = !!selected && roomCount > selected.available;

  const book = useMutation({
    mutationFn: () => placeBooking({
      guestName: guestName.trim(),
      phone: phone.trim(),
      arrivalDate: arrival,
      departureDate: departure,
      roomTypeId,
      rooms: roomCount,
      adults: Number(adults) || 1,
      children: Number(children) || 0,
    }),
    onSuccess: (b) => {
      setConfirmed(b);
      succeed('Booking confirmed.');
      queryReset();
    },
    onError: fail,
  });

  const queryReset = () => {
    setGuestName('');
    setPhone('');
    setRoomTypeId('');
    setRooms('1');
  };

  const canBook = !!selected && nights > 0 && roomCount >= 1 && roomCount <= selected.available
    && guestName.trim().length > 0 && phone.trim().length > 0;

  const restart = () => { setConfirmed(null); clear(); };

  return (
    <div className="hms-page" style={{ maxWidth: 860, margin: '0 auto', padding: '24px 16px' }}>
      <Banner banner={banner} onClear={clear} />

      <div style={{ textAlign: 'center', marginBottom: 18 }}>
        <h1 style={{ margin: 0 }}>{PRODUCT_NAME} — Book a room</h1>
        <div className="muted">Best available rate · confirmation is instant</div>
      </div>

      {confirmed ? (
        <div className="cd" style={{ textAlign: 'center', padding: '28px 20px' }}>
          <div className="pl gn" style={{ margin: '0 auto 14px', fontSize: 14 }}>Booking confirmed</div>
          <h2 style={{ marginTop: 0 }}>{confirmed.reservationNumber}</h2>
          <div className="tot"><span>Arrival</span><span>{day(confirmed.arrivalDate)}</span></div>
          <div className="tot"><span>Departure</span><span>{day(confirmed.departureDate)}</span></div>
          <div className="tot bal"><span>Rate per night</span><span>{money(confirmed.nightlyRate)}</span></div>
          <p className="muted" style={{ marginTop: 12 }}>
            Present this number at the front desk on arrival. Nothing is charged now —
            any advance is collected at the hotel.
          </p>
          <button className="bt" onClick={restart}>Make another booking</button>
        </div>
      ) : (
        <>
          <div className="cd">
            <h2>Stay dates</h2>
            <div className="fm">
              <div className="fd"><label>Arrival</label><input className="input" type="date" min={today} value={arrival} onChange={(e) => setArrival(e.target.value)} /></div>
              <div className="fd"><label>Departure</label><input className="input" type="date" min={arrival} value={departure} onChange={(e) => setDeparture(e.target.value)} /></div>
            </div>
          </div>

          <div className="cd">
            <h2>Room type{nights > 0 ? ` · ${nights} night${nights === 1 ? '' : 's'}` : ''}</h2>
            {nights <= 0 ? (
              <div className="empty-state">Choose your dates to see available rooms.</div>
            ) : bookingOff || availability.isError ? (
              <div className="empty-state">
                Online booking is not available right now — please contact the hotel directly.
              </div>
            ) : availability.isLoading ? (
              <div className="empty-state">Checking availability…</div>
            ) : roomTypes.length === 0 ? (
              <div className="empty-state">No rooms are priced for these dates — please contact the hotel directly.</div>
            ) : (
              <div className="tbs" style={{ marginTop: 10 }}>
                {roomTypes.map((t) => (
                  <button
                    key={t.roomTypeId}
                    type="button"
                    className={`rm${roomTypeId === t.roomTypeId ? ' on' : ''}`}
                    disabled={t.available <= 0}
                    title={t.available <= 0 ? 'Fully booked for these dates' : `${t.available} of ${t.totalRooms} free`}
                    onClick={() => { setRoomTypeId(t.roomTypeId); if (roomCount > t.available) setRooms(String(Math.max(1, t.available))); }}
                  >
                    {t.name} · {money(t.nightlyRate)}/night
                    <small style={{ display: 'block', opacity: 0.75 }}>
                      {t.available <= 0 ? 'Fully booked' : `${t.available} of ${t.totalRooms} free`}
                    </small>
                  </button>
                ))}
              </div>
            )}
          </div>

          <div className="cd">
            <h2>Your details</h2>
            <div className="fm">
              <div className="fd"><label>Full name</label><input className="input" value={guestName} onChange={(e) => setGuestName(e.target.value)} placeholder="As on your ID" /></div>
              <div className="fd"><label>Phone</label><input className="input mono" value={phone} onChange={(e) => setPhone(e.target.value)} placeholder="We'll use this to find your booking" /></div>
              <div className="fd"><label>Rooms</label><input className="input" type="number" min={1} max={5} value={rooms} onChange={(e) => setRooms(e.target.value)} /></div>
              <div className="fd"><label>Adults</label><input className="input" type="number" min={1} value={adults} onChange={(e) => setAdults(e.target.value)} /></div>
              <div className="fd"><label>Children</label><input className="input" type="number" min={0} value={children} onChange={(e) => setChildren(e.target.value)} /></div>
            </div>
            {tooMany ? (
              <div className="empty-state" style={{ color: '#a33b3b' }}>
                Only {selected!.available} room{selected!.available === 1 ? '' : 's'} of this type are free for these dates.
              </div>
            ) : null}
          </div>

          <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
            <div className="tot"><span>Rate per night</span><span>{selected ? money(selected.nightlyRate) : '—'}</span></div>
            <div className="tot"><span>Nights</span><span>{nights}</span></div>
            <div className="tot bal">
              <span>Estimated total</span>
              <span>{selected ? money(selected.nightlyRate * nights * roomCount) : '—'}</span>
            </div>
            <button
              className={`bt${canBook ? '' : ' dis'}`}
              disabled={!canBook || book.isPending}
              onClick={() => book.mutate()}
            >
              {book.isPending ? 'Booking…' : 'Confirm booking'}
            </button>
            <div className="muted" style={{ fontSize: 12, textAlign: 'center' }}>
              No payment is taken online — rates and any advance are settled at the hotel.
            </div>
          </div>
        </>
      )}
    </div>
  );
}

export default BookingPage;
