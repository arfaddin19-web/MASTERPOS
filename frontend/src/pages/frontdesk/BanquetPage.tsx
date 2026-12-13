import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner } from '../../components/Shared';
import {
  listBanquetBookings, createBanquetBooking, updateBanquetBooking, setBanquetBookingStatus,
  listBanquetHalls, listBanquetPackages,
  type BanquetBookingDto, type UpsertBanquetBookingRequest,
} from '../../api/hotel';

const STATUS_PILL: Record<string, string> = {
  Booked: 'pl am',
  Confirmed: 'pl ink',
  Completed: 'pl gn',
  Cancelled: 'pl rd',
};

function iso(d: Date) { return d.toISOString().slice(0, 10); }
function plusDays(days: number) { const d = new Date(); d.setDate(d.getDate() + days); return iso(d); }
function hm(t: string | null) { return t ? t.slice(0, 5) : ''; }        // "HH:mm:ss" → "HH:mm"
function hms(t: string) { return t ? `${t}:00` : null; }                 // "HH:mm" → "HH:mm:ss"

const blank = {
  eventName: '', customerName: '', phone: '', hallId: '', packageId: '',
  eventDate: iso(new Date()), startTime: '', endTime: '', pax: '100',
  rate: '', advance: '', notes: '',
};

/** Front Desk — Banquet: event bookings against the halls/packages set up
 *  under Hotel → Banquet. One live booking per hall per date — the server
 *  refuses the double-book. */
export function BanquetPage() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [from, setFrom] = useState(() => iso(new Date()));
  const [to, setTo] = useState(() => plusDays(30));
  const [statusFilter, setStatusFilter] = useState('');
  const [form, setForm] = useState<(typeof blank & { id?: string }) | null>(null);

  const hallsQuery = useQuery({ queryKey: ['banquet-halls'], queryFn: () => listBanquetHalls(true) });
  const packagesQuery = useQuery({ queryKey: ['banquet-packages'], queryFn: () => listBanquetPackages(true) });
  const bookingsQuery = useQuery({
    queryKey: ['banquet-bookings', from, to, statusFilter],
    queryFn: () => listBanquetBookings({ from, to, status: statusFilter || undefined }),
  });
  const bookings = bookingsQuery.data ?? [];
  const halls = hallsQuery.data ?? [];
  const packages = packagesQuery.data ?? [];

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['banquet-bookings'] });

  const save = useMutation({
    mutationFn: (f: typeof blank & { id?: string }) => {
      if (!f.hallId) throw new Error('Choose a hall.');
      if (!f.eventName.trim()) throw new Error('Event name is required.');
      if (!f.customerName.trim()) throw new Error('Customer name is required.');
      if (!f.phone.trim()) throw new Error('Phone number is required.');
      const body: UpsertBanquetBookingRequest = {
        banquetHallId: f.hallId,
        banquetPackageId: f.packageId || null,
        eventName: f.eventName.trim(),
        customerName: f.customerName.trim(),
        phone: f.phone.trim(),
        eventDate: f.eventDate,
        startTime: hms(f.startTime),
        endTime: hms(f.endTime),
        expectedPax: Number(f.pax) || 1,
        rate: Number(f.rate) || 0,
        advanceAmount: Number(f.advance) || 0,
        notes: f.notes.trim() || null,
      };
      return f.id ? updateBanquetBooking(f.id, body) : createBanquetBooking(body);
    },
    onSuccess: () => { invalidate(); succeed('Booking saved.'); setForm(null); },
    onError: fail,
  });

  const setStatus = useMutation({
    mutationFn: ({ id, status }: { id: string; status: string }) => setBanquetBookingStatus(id, status),
    onSuccess: () => { invalidate(); succeed('Booking updated.'); },
    onError: fail,
  });

  const edit = (b: BanquetBookingDto) => setForm({
    id: b.id,
    eventName: b.eventName,
    customerName: b.customerName,
    phone: b.phone,
    hallId: b.banquetHallId,
    packageId: b.banquetPackageId ?? '',
    eventDate: b.eventDate,
    startTime: hm(b.startTime),
    endTime: hm(b.endTime),
    pax: String(b.expectedPax),
    rate: String(b.rate),
    advance: String(b.advanceAmount),
    notes: b.notes ?? '',
  });

  return (
    <AppShell title="Banquet" subtitle="Front desk — event bookings">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        <div className="tp">
          <div className="tbs">
            <label className="muted" style={{ fontSize: 12, alignSelf: 'center' }}>Events</label>
            <input className="input" type="date" style={{ width: 150 }} value={from} onChange={(e) => setFrom(e.target.value)} />
            <span className="muted">–</span>
            <input className="input" type="date" style={{ width: 150 }} value={to} onChange={(e) => setTo(e.target.value)} />
            {['', 'Booked', 'Confirmed', 'Completed', 'Cancelled'].map((s) => (
              <button key={s || 'all'} type="button" className={`pl${statusFilter === s ? ' ink' : ''}`} style={{ marginTop: 0 }}
                onClick={() => setStatusFilter(s)}>
                {s || 'All'}
              </button>
            ))}
          </div>
          <div className="tbs">
            <button className="bt bo" onClick={() => bookingsQuery.refetch()} disabled={bookingsQuery.isFetching}>Refresh</button>
            <button className="bt" onClick={() => setForm(form ? null : { ...blank })}>{form ? 'Close' : '+ New booking'}</button>
          </div>
        </div>

        {form && (
          <div className="cd" style={{ marginBottom: 14 }}>
            <h2>{form.id ? 'Edit booking' : 'New booking'}</h2>
            <div className="fm">
              <div className="fd">
                <label>Event</label>
                <input className="input" value={form.eventName} onChange={(e) => setForm({ ...form, eventName: e.target.value })} placeholder="Sharma Wedding" />
              </div>
              <div className="fd">
                <label>Hall</label>
                <select className="input" value={form.hallId} onChange={(e) => setForm({ ...form, hallId: e.target.value })}>
                  <option value="">— select hall —</option>
                  {halls.map((h) => <option key={h.id} value={h.id}>{h.name} · {h.capacity} pax</option>)}
                </select>
              </div>
              <div className="fd">
                <label>Package (optional)</label>
                <select className="input" value={form.packageId} onChange={(e) => setForm({ ...form, packageId: e.target.value })}>
                  <option value="">— none —</option>
                  {packages.map((p) => <option key={p.id} value={p.id}>{p.name} · {p.price.toFixed(2)}</option>)}
                </select>
              </div>
              <div className="fd"><label>Date</label><input className="input" type="date" value={form.eventDate} onChange={(e) => setForm({ ...form, eventDate: e.target.value })} /></div>
              <div className="fd"><label>Start (optional)</label><input className="input" type="time" value={form.startTime} onChange={(e) => setForm({ ...form, startTime: e.target.value })} /></div>
              <div className="fd"><label>End (optional)</label><input className="input" type="time" value={form.endTime} onChange={(e) => setForm({ ...form, endTime: e.target.value })} /></div>
              <div className="fd"><label>Expected guests</label><input className="input" type="number" min={1} value={form.pax} onChange={(e) => setForm({ ...form, pax: e.target.value })} /></div>
              <div className="fd"><label>Rate (total)</label><input className="input" type="number" min={0} value={form.rate} onChange={(e) => setForm({ ...form, rate: e.target.value })} /></div>
              <div className="fd"><label>Advance (terms)</label><input className="input" type="number" min={0} value={form.advance} onChange={(e) => setForm({ ...form, advance: e.target.value })} /></div>
              <div className="fd"><label>Customer</label><input className="input" value={form.customerName} onChange={(e) => setForm({ ...form, customerName: e.target.value })} /></div>
              <div className="fd"><label>Phone</label><input className="input mono" value={form.phone} onChange={(e) => setForm({ ...form, phone: e.target.value })} /></div>
              <div className="fd" style={{ flex: '1 1 100%' }}><label>Notes (optional)</label><input className="input" value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} /></div>
            </div>
            <div className="tbs">
              <button className="bt" disabled={save.isPending} onClick={() => save.mutate(form)}>
                {save.isPending ? 'Saving…' : form.id ? 'Save changes' : 'Create booking'}
              </button>
              {halls.length === 0 ? <span className="muted" style={{ fontSize: 12 }}>Add a hall under Hotel → Banquet first.</span> : null}
            </div>
          </div>
        )}

        <div className="cd">
          <table>
            <thead>
              <tr>
                <th style={{ width: 105 }}>Date</th>
                <th style={{ width: 100 }}>Time</th>
                <th>Event</th>
                <th style={{ width: 130 }}>Hall</th>
                <th>Customer</th>
                <th style={{ width: 60 }} className="n">Pax</th>
                <th style={{ width: 100 }} className="n">Rate</th>
                <th style={{ width: 100 }}>Status</th>
                <th style={{ width: 210 }} />
              </tr>
            </thead>
            <tbody>
              {bookings.map((b) => (
                <tr key={b.id}>
                  <td className="mono">{b.eventDate}</td>
                  <td className="mono">{b.startTime ? `${hm(b.startTime)}${b.endTime ? `–${hm(b.endTime)}` : ''}` : '—'}</td>
                  <td>{b.eventName}{b.packageName ? <small style={{ display: 'block', color: '#8a817a' }}>{b.packageName}</small> : null}</td>
                  <td>{b.hallName}</td>
                  <td>{b.customerName}<small style={{ display: 'block', color: '#8a817a' }}>{b.phone}</small></td>
                  <td className="n mono">{b.expectedPax}</td>
                  <td className="n mono">{b.rate.toFixed(2)}</td>
                  <td><span className={STATUS_PILL[b.status] ?? 'pl'} style={{ marginTop: 0 }}>{b.status}</span></td>
                  <td>
                    <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                      {b.status === 'Booked' || b.status === 'Confirmed' ? (
                        <>
                          <button className="bt bo" onClick={() => edit(b)}>Edit</button>
                          {b.status === 'Booked' && (
                            <button className="bt bo" disabled={setStatus.isPending}
                              onClick={() => setStatus.mutate({ id: b.id, status: 'Confirmed' })}>Confirm</button>
                          )}
                          {b.status === 'Confirmed' && (
                            <button className="bt bo" disabled={setStatus.isPending}
                              onClick={() => setStatus.mutate({ id: b.id, status: 'Completed' })}>Complete</button>
                          )}
                          <button className="bt bo" disabled={setStatus.isPending}
                            onClick={() => {
                              if (!window.confirm(`Cancel "${b.eventName}"? The hall becomes free for that date.`)) return;
                              setStatus.mutate({ id: b.id, status: 'Cancelled' });
                            }}>Cancel</button>
                        </>
                      ) : null}
                    </div>
                  </td>
                </tr>
              ))}
              {bookings.length === 0 && (
                <tr><td colSpan={9} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                  {bookingsQuery.isLoading ? 'Loading…' : 'No bookings in this range.'}
                </td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  );
}

export default BanquetPage;
