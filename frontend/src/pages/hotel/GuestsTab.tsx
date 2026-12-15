import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';
import { GUEST_ID_TYPES } from '../../api/hotel';

interface Form {
  guestName: string;
  phone: string;
  email: string;
  nationality: string;
  city: string;
  dateOfBirth: string;
  idType: string;
  idNumber: string;
  visaType: string;
  visaNumber: string;
  visaExpiry: string;
  company: string;
  isVip: boolean;
  isDoNotRent: boolean;
  doNotRentReason: string;
  preferences: string;
  loyaltyPoints: string;
  isActive: boolean;
}
const blank = (): Form => ({
  guestName: '', phone: '', email: '', nationality: '', city: '', dateOfBirth: '',
  idType: '', idNumber: '', visaType: '', visaNumber: '', visaExpiry: '', company: '',
  isVip: false, isDoNotRent: false, doNotRentReason: '', preferences: '', loyaltyPoints: '0', isActive: true,
});

function fmtDate(d: string | null | undefined): string | null {
  if (!d) return null;
  const dt = new Date(`${d}T00:00:00`);
  return Number.isNaN(dt.getTime()) ? null : dt.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

export function GuestsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [search, setSearch] = useState('');
  const [activeOnly, setActiveOnly] = useState(true);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<Form>(blank());

  const guestsQuery = useQuery({
    queryKey: ['hotel-guests', search, activeOnly],
    queryFn: () => hotel.listGuests({ search: search.trim() || undefined, activeOnly }),
  });
  const guests = guestsQuery.data ?? [];

  const historyQuery = useQuery({
    queryKey: ['hotel-guest-history', editingId],
    queryFn: () => hotel.getGuestHistory(editingId!),
    enabled: !!editingId,
  });
  const history = historyQuery.data;

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['hotel-guests'] });

  const save = useMutation({
    mutationFn: () => {
      const body: hotel.UpsertGuestRequest = {
        guestName: form.guestName.trim(),
        phone: form.phone.trim(),
        email: form.email.trim() || null,
        nationality: form.nationality.trim() || null,
        city: form.city.trim() || null,
        dateOfBirth: form.dateOfBirth || null,
        idType: form.idType || null,
        idNumber: form.idNumber.trim() || null,
        visaType: form.visaType.trim() || null,
        visaNumber: form.visaNumber.trim() || null,
        visaExpiry: form.visaExpiry || null,
        company: form.company.trim() || null,
        isVip: form.isVip,
        isDoNotRent: form.isDoNotRent,
        doNotRentReason: form.isDoNotRent ? form.doNotRentReason.trim() || null : null,
        preferences: form.preferences.trim() || null,
        loyaltyPoints: Number(form.loyaltyPoints) || 0,
        isActive: form.isActive,
      };
      if (!body.guestName) throw new Error('Guest name is required.');
      if (!body.phone) throw new Error('Phone is required.');
      if (body.isDoNotRent && !body.doNotRentReason) throw new Error('A reason is required for do-not-rent.');
      return editingId ? hotel.updateGuest(editingId, body) : hotel.createGuest(body);
    },
    onSuccess: (saved) => {
      invalidate();
      queryClient.invalidateQueries({ queryKey: ['hotel-guest-history'] });
      succeed(editingId ? 'Guest updated.' : 'Guest created.');
      load(saved);
    },
    onError: fail,
  });

  function load(g: hotel.GuestDto) {
    setEditingId(g.id);
    setForm({
      guestName: g.guestName, phone: g.phone, email: g.email ?? '', nationality: g.nationality ?? '',
      city: g.city ?? '', dateOfBirth: g.dateOfBirth ?? '', idType: g.idType ?? '', idNumber: g.idNumber ?? '',
      visaType: g.visaType ?? '', visaNumber: g.visaNumber ?? '', visaExpiry: g.visaExpiry ?? '',
      company: g.company ?? '', isVip: g.isVip, isDoNotRent: g.isDoNotRent, doNotRentReason: g.doNotRentReason ?? '',
      preferences: g.preferences ?? '', loyaltyPoints: String(g.loyaltyPoints), isActive: g.isActive,
    });
  }

  function newGuest() { setEditingId(null); setForm(blank()); }

  const editorTitle = editingId ? form.guestName || 'Guest' : 'New guest';

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="cols">
        <div className="sd" style={{ maxWidth: 300 }}>
          <div className="tp">
            <h2 style={{ margin: 0 }}>Guests</h2>
            <button className="bt bo" onClick={newGuest}>+ New guest</button>
          </div>
          <div className="fd">
            <label>Search by name, phone or ID</label>
            <input className="input" value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
          <div className="tbs">
            <button type="button" className={`pl${activeOnly ? ' ink' : ''}`} style={{ marginTop: 0 }} onClick={() => setActiveOnly((v) => !v)}>
              {activeOnly ? 'Active only' : 'All guests'}
            </button>
          </div>
          {guests.length === 0 && <div className="empty-state">{guestsQuery.isLoading ? 'Loading…' : 'No guests found.'}</div>}
          {guests.map((g) => (
            <button
              key={g.id}
              type="button"
              className={`ar${g.id === editingId ? ' on' : ''}`}
              style={{ width: '100%', textAlign: 'left', cursor: 'pointer', border: 'none' }}
              onClick={() => load(g)}
            >
              <b>{g.guestName}</b>
              <small>{g.nationality || '—'} · {g.phone}{!g.isActive ? ' · Inactive' : ''}</small>
            </button>
          ))}
        </div>

        <div className="mainc">
          <div className="tp">
            <span className="doc-sub">{editorTitle}</span>
            <div className="tbs">
              {form.isVip && <span className="pl am" style={{ marginTop: 0 }}>VIP</span>}
              {form.isDoNotRent && <span className="pl rd" style={{ marginTop: 0 }}>Do not rent</span>}
              <button className="bt" disabled={save.isPending} onClick={() => save.mutate()}>
                {save.isPending ? <span className="spinner" /> : 'Save'}
              </button>
            </div>
          </div>

          <div className="cd">
            <h2>Contact</h2>
            <div className="fm">
              <div className="fd"><label>Guest name</label><input className="input" value={form.guestName} onChange={(e) => setForm((f) => ({ ...f, guestName: e.target.value }))} /></div>
              <div className="fd"><label>Phone</label><input className="input mono" value={form.phone} onChange={(e) => setForm((f) => ({ ...f, phone: e.target.value }))} /></div>
              <div className="fd"><label>Email (optional)</label><input className="input" value={form.email} onChange={(e) => setForm((f) => ({ ...f, email: e.target.value }))} /></div>
              <div className="fd"><label>Nationality</label><input className="input" value={form.nationality} onChange={(e) => setForm((f) => ({ ...f, nationality: e.target.value }))} /></div>
              <div className="fd"><label>City</label><input className="input" value={form.city} onChange={(e) => setForm((f) => ({ ...f, city: e.target.value }))} /></div>
              <div className="fd"><label>Date of birth</label><input className="input" type="date" value={form.dateOfBirth} onChange={(e) => setForm((f) => ({ ...f, dateOfBirth: e.target.value }))} /></div>
            </div>
          </div>

          <div className="cd">
            <h2>ID and visa</h2>
            <div className="fm">
              <div className="fd">
                <label>ID type</label>
                <select className="input" value={form.idType} onChange={(e) => setForm((f) => ({ ...f, idType: e.target.value }))}>
                  <option value="">—</option>
                  {GUEST_ID_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
                </select>
              </div>
              <div className="fd"><label>ID number</label><input className="input mono" value={form.idNumber} onChange={(e) => setForm((f) => ({ ...f, idNumber: e.target.value }))} /></div>
              <div className="fd"><label>Visa type</label><input className="input" value={form.visaType} onChange={(e) => setForm((f) => ({ ...f, visaType: e.target.value }))} /></div>
              <div className="fd"><label>Visa number</label><input className="input mono" value={form.visaNumber} onChange={(e) => setForm((f) => ({ ...f, visaNumber: e.target.value }))} /></div>
              <div className="fd"><label>Visa expiry</label><input className="input" type="date" value={form.visaExpiry} onChange={(e) => setForm((f) => ({ ...f, visaExpiry: e.target.value }))} /></div>
              <div className="fd"><label>Company (optional)</label><input className="input" value={form.company} onChange={(e) => setForm((f) => ({ ...f, company: e.target.value }))} /></div>
            </div>
          </div>

          <div className="cd">
            <h2>Notes and flags</h2>
            <div className="fm">
              <div className="fd"><label>Preferences</label><input className="input" value={form.preferences} onChange={(e) => setForm((f) => ({ ...f, preferences: e.target.value }))} /></div>
              <div className="fd"><label>Loyalty points (balance)</label><input className="input" type="number" min={0} value={form.loyaltyPoints} onChange={(e) => setForm((f) => ({ ...f, loyaltyPoints: e.target.value }))} /></div>
            </div>
            <div className="tbs" style={{ marginTop: 12 }}>
              <button type="button" className={`rm${form.isVip ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, isVip: !f.isVip }))}>VIP</button>
              <button type="button" className={`rm${form.isDoNotRent ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, isDoNotRent: !f.isDoNotRent }))}>Do not rent</button>
              <button type="button" className={`rm${form.isActive ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))}>Active</button>
            </div>
            {form.isDoNotRent && (
              <div className="fd" style={{ marginTop: 12 }}>
                <label>Do-not-rent reason</label>
                <input className="input" value={form.doNotRentReason} onChange={(e) => setForm((f) => ({ ...f, doNotRentReason: e.target.value }))} />
              </div>
            )}
          </div>
        </div>

        {editingId && (
          <div className="sd">
            <div className="cd">
              <h2>Visit history</h2>
              <div className="tot"><span>Stays</span><span>{historyQuery.isLoading ? '—' : history?.stays ?? 0}</span></div>
              <div className="tot">
                <span>Last stay</span>
                <span>{history?.lastStayDate ? `${fmtDate(history.lastStayDate)}${history.lastStayRoomType ? ` · ${history.lastStayRoomType}` : ''}` : '—'}</span>
              </div>
              <div className="tot">
                <span>Total spent</span>
                <span className="tabular">{history ? `${history.currencyCode} ${history.totalSpent.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })}` : '—'}</span>
              </div>
              <small>Calculated from bills, not typed in.</small>
            </div>
          </div>
        )}
      </div>
    </>
  );
}
