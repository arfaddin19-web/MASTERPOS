import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { Banner, Modal, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';
import { listAccounts } from '../../api/accounting';

interface Form {
  name: string;
  shortCode: string;
  bedType: string;
  maxAdults: string;
  maxChildren: string;
  extraBedAllowed: boolean;
  description: string;
  revenueAccountId: string;
  isActive: boolean;
  amenityIds: string[];
}
const blank = (): Form => ({
  name: '', shortCode: '', bedType: 'Single', maxAdults: '1', maxChildren: '0',
  extraBedAllowed: false, description: '', revenueAccountId: '', isActive: true, amenityIds: [],
});

export function RoomTypesTab() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const { banner, fail, succeed, clear } = useBanner();
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<Form>(blank());
  const [genOpen, setGenOpen] = useState(false);
  const [genFrom, setGenFrom] = useState('');
  const [genTo, setGenTo] = useState('');

  const roomTypesQuery = useQuery({ queryKey: ['hotel-room-types'], queryFn: () => hotel.listRoomTypes(false) });
  const amenitiesQuery = useQuery({ queryKey: ['hotel-amenities'], queryFn: () => hotel.listAmenities(false) });
  const roomsQuery = useQuery({ queryKey: ['hotel-rooms'], queryFn: () => hotel.listRooms() });
  const accountsQuery = useQuery({ queryKey: ['accounts'], queryFn: listAccounts });
  const amenities = amenitiesQuery.data ?? [];
  const roomTypes = roomTypesQuery.data ?? [];
  const rooms = roomsQuery.data ?? [];
  const revenueAccounts = (accountsQuery.data ?? []).filter((a) => a.accountType === 'Income' && !a.isGroup);

  const roomsOfType = useMemo(
    () => rooms.filter((r) => r.roomTypeId === editingId).sort((a, b) => a.roomNumber.localeCompare(b.roomNumber, undefined, { numeric: true })),
    [rooms, editingId],
  );
  const roomCount = (typeId: string) => rooms.filter((r) => r.roomTypeId === typeId).length;

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['hotel-room-types'] });
    queryClient.invalidateQueries({ queryKey: ['hotel-rooms'] });
  };

  const save = useMutation({
    mutationFn: () => {
      const body: hotel.UpsertRoomTypeRequest = {
        name: form.name.trim(),
        shortCode: form.shortCode.trim() || null,
        bedType: form.bedType,
        maxAdults: Number(form.maxAdults) || 1,
        maxChildren: Number(form.maxChildren) || 0,
        extraBedAllowed: form.extraBedAllowed,
        description: form.description.trim() || null,
        revenueAccountId: form.revenueAccountId || null,
        isActive: form.isActive,
        amenityIds: form.amenityIds,
      };
      if (!body.name) throw new Error('Name is required.');
      return editingId ? hotel.updateRoomType(editingId, body) : hotel.createRoomType(body);
    },
    onSuccess: (saved) => {
      invalidate();
      succeed(editingId ? 'Room type updated.' : 'Room type created.');
      load(saved);
    },
    onError: fail,
  });

  const generate = useMutation({
    mutationFn: () => {
      const from = Number(genFrom);
      const to = Number(genTo);
      if (!editingId) throw new Error('Select a room type first.');
      if (!from || !to || to < from) throw new Error('Enter a valid room number range.');
      return hotel.generateRooms({ fromNumber: from, toNumber: to, roomTypeId: editingId });
    },
    onSuccess: (created) => {
      invalidate();
      succeed(`${created} room(s) created.`);
      setGenOpen(false); setGenFrom(''); setGenTo('');
    },
    onError: fail,
  });

  const active = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => hotel.setRoomTypeActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  function load(rt: hotel.RoomTypeDto) {
    setEditingId(rt.id);
    setForm({
      name: rt.name, shortCode: rt.shortCode ?? '', bedType: rt.bedType,
      maxAdults: String(rt.maxAdults), maxChildren: String(rt.maxChildren),
      extraBedAllowed: rt.extraBedAllowed, description: rt.description ?? '',
      revenueAccountId: rt.revenueAccountId ?? '', isActive: rt.isActive, amenityIds: rt.amenityIds,
    });
  }
  function newType() { setEditingId(null); setForm(blank()); }

  const selected = roomTypes.find((r) => r.id === editingId) ?? null;
  const title = editingId ? (form.name || 'Room type') : 'New room type';

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="cols">
        <div className="sd" style={{ maxWidth: 300 }}>
          <div className="tp">
            <h2 style={{ margin: 0 }}>Room types</h2>
            <button className="bt bo" onClick={newType}>+ New type</button>
          </div>
          {roomTypes.length === 0 && <div className="empty-state">No room types yet.</div>}
          {roomTypes.map((rt) => (
            <button
              key={rt.id}
              type="button"
              className={`ar${rt.id === editingId ? ' on' : ''}`}
              style={{ width: '100%', textAlign: 'left', cursor: 'pointer', border: 'none' }}
              onClick={() => load(rt)}
            >
              <b>{rt.name}</b>
              <small>{rt.shortCode || '—'} · {roomCount(rt.id)} rooms · {rt.bedType}</small>
            </button>
          ))}
        </div>

        <div className="mainc">
          <div className="tp">
            <span className="doc-sub">{title}</span>
            <div className="tbs">
              <span className={`pl ${form.isActive ? 'gn' : 'rd'}`} style={{ marginTop: 0 }}>{form.isActive ? 'Active' : 'Inactive'}</span>
              {editingId && <span className="pl" style={{ marginTop: 0 }}>{roomsOfType.length} rooms</span>}
              <button className="bt" disabled={save.isPending} onClick={() => save.mutate()}>
                {save.isPending ? <span className="spinner" /> : 'Save'}
              </button>
            </div>
          </div>

          <div className="cd">
            <h2>Room type</h2>
            <div className="fm">
              <div className="fd"><label>Name</label><input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} placeholder="Deluxe Room" /></div>
              <div className="fd"><label>Short code</label><input className="input" value={form.shortCode} onChange={(e) => setForm((f) => ({ ...f, shortCode: e.target.value }))} placeholder="DLX" /></div>
              <div className="fd">
                <label>Bed type</label>
                <select className="input" value={form.bedType} onChange={(e) => setForm((f) => ({ ...f, bedType: e.target.value }))}>
                  {hotel.BED_TYPES.map((b) => <option key={b} value={b}>{b}</option>)}
                </select>
              </div>
              <div className="fd"><label>Max adults</label><input className="input" type="number" value={form.maxAdults} onChange={(e) => setForm((f) => ({ ...f, maxAdults: e.target.value }))} /></div>
              <div className="fd"><label>Max children</label><input className="input" type="number" value={form.maxChildren} onChange={(e) => setForm((f) => ({ ...f, maxChildren: e.target.value }))} /></div>
              <div className="fd">
                <label>Revenue account</label>
                <select className="input" value={form.revenueAccountId} onChange={(e) => setForm((f) => ({ ...f, revenueAccountId: e.target.value }))}>
                  <option value="">—</option>
                  {revenueAccounts.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
                </select>
              </div>
            </div>
            <h2 style={{ marginTop: 16 }}>Amenities</h2>
            <div className="tbs">
              {amenities.map((a) => {
                const on = form.amenityIds.includes(a.id);
                return (
                  <button key={a.id} type="button" className={`rm${on ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, amenityIds: on ? f.amenityIds.filter((x) => x !== a.id) : [...f.amenityIds, a.id] }))}>
                    {a.name}
                  </button>
                );
              })}
              {amenities.length === 0 && <span className="muted">Add amenities first.</span>}
            </div>
            <div className="tbs" style={{ marginTop: 12 }}>
              <button type="button" className={`rm${form.extraBedAllowed ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, extraBedAllowed: !f.extraBedAllowed }))}>Extra bed allowed</button>
              <button type="button" className={`rm${form.isActive ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))}>Active</button>
            </div>
          </div>

          <div className="cd">
            <div className="tp">
              <h2 style={{ margin: 0 }}>Rooms of this type</h2>
              <div className="tbs">
                <button className="bt bo" onClick={() => navigate('/hotel/rooms')}>Add room</button>
                <button className="bt bo" disabled={!editingId} onClick={() => setGenOpen(true)}>Generate rooms</button>
              </div>
            </div>
            {!editingId && <div className="empty-state">Save the room type to add rooms.</div>}
            {editingId && roomsOfType.length === 0 && <div className="empty-state">No rooms of this type yet.</div>}
            {editingId && roomsOfType.map((r) => (
              <div className="ck" key={r.id}>
                <div>
                  <b>{r.roomNumber}</b>
                  <small>{r.floorBlockName || '—'}</small>
                </div>
                <span className={`pl ${r.isActive ? 'gn' : 'rd'}`} style={{ marginTop: 0 }}>{r.isActive ? 'Active' : 'Inactive'}</span>
                <span />
              </div>
            ))}
            {editingId && (
              <div className="tbs" style={{ marginTop: 12 }}>
                <button className="bt bo" onClick={() => active.mutate({ id: editingId, isActive: !selected?.isActive })}>
                  {selected?.isActive ? 'Deactivate type' : 'Activate type'}
                </button>
              </div>
            )}
          </div>
        </div>
      </div>

      {genOpen && (
        <Modal title="Generate rooms" onClose={() => setGenOpen(false)} width={420}>
          <div className="fm">
            <div className="fd"><label>From number</label><input className="input" type="number" value={genFrom} onChange={(e) => setGenFrom(e.target.value)} /></div>
            <div className="fd"><label>To number</label><input className="input" type="number" value={genTo} onChange={(e) => setGenTo(e.target.value)} /></div>
          </div>
          <p className="muted" style={{ fontSize: 12, marginTop: 8 }}>Creates one room per number for this room type. Existing numbers are skipped.</p>
          <button className="btn btn-primary btn-block" disabled={generate.isPending} onClick={() => generate.mutate()}>
            {generate.isPending ? <span className="spinner" /> : 'Generate'}
          </button>
        </Modal>
      )}
    </>
  );
}
