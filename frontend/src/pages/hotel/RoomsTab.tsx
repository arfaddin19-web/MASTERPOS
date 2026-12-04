import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, Modal, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

interface Form {
  roomNumber: string;
  roomTypeId: string;
  floorBlockId: string;
  isSmoking: boolean;
  notes: string;
  isActive: boolean;
}
const blank = (): Form => ({ roomNumber: '', roomTypeId: '', floorBlockId: '', isSmoking: false, notes: '', isActive: true });

export function RoomsTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [filterType, setFilterType] = useState('');
  const [filterFloor, setFilterFloor] = useState('');
  const [editingId, setEditingId] = useState<string | null>(null);
  const [form, setForm] = useState<Form>(blank());

  const [showGen, setShowGen] = useState(false);
  const [gen, setGen] = useState({ fromNumber: '', toNumber: '', roomTypeId: '', floorBlockId: '', prefix: '' });

  const roomTypesQuery = useQuery({ queryKey: ['hotel-room-types'], queryFn: () => hotel.listRoomTypes(true) });
  const floorsQuery = useQuery({ queryKey: ['hotel-floor-blocks'], queryFn: () => hotel.listFloorBlocks(true) });
  const roomsQuery = useQuery({
    queryKey: ['hotel-rooms', filterType, filterFloor],
    queryFn: () => hotel.listRooms({ roomTypeId: filterType || undefined, floorBlockId: filterFloor || undefined, activeOnly: false }),
  });
  const roomTypes = roomTypesQuery.data ?? [];
  const floors = floorsQuery.data ?? [];
  const rooms = roomsQuery.data ?? [];

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['hotel-rooms'] });

  const save = useMutation({
    mutationFn: () => {
      const body: hotel.UpsertRoomRequest = {
        roomNumber: form.roomNumber.trim(),
        roomTypeId: form.roomTypeId,
        floorBlockId: form.floorBlockId || null,
        isSmoking: form.isSmoking,
        notes: form.notes.trim() || null,
        isActive: form.isActive,
      };
      if (!body.roomNumber) throw new Error('Room number is required.');
      if (!body.roomTypeId) throw new Error('Room type is required.');
      return editingId ? hotel.updateRoom(editingId, body) : hotel.createRoom(body);
    },
    onSuccess: () => {
      invalidate();
      succeed(editingId ? 'Room updated.' : 'Room created.');
      setEditingId(null);
      setForm(blank());
    },
    onError: fail,
  });

  const generate = useMutation({
    mutationFn: () => {
      if (!gen.roomTypeId) throw new Error('Room type is required.');
      const from = Number(gen.fromNumber);
      const to = Number(gen.toNumber);
      if (!(from > 0) || !(to >= from)) throw new Error('Enter a valid number range.');
      return hotel.generateRooms({
        fromNumber: from,
        toNumber: to,
        roomTypeId: gen.roomTypeId,
        floorBlockId: gen.floorBlockId || null,
        prefix: gen.prefix.trim() || null,
      });
    },
    onSuccess: (count) => {
      invalidate();
      succeed(`${count} room(s) generated.`);
      setShowGen(false);
      setGen({ fromNumber: '', toNumber: '', roomTypeId: '', floorBlockId: '', prefix: '' });
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="split compact">
        <div className="list-card compact">
          <div className="frow" style={{ marginBottom: 10 }}>
            <div className="field">
              <label>Room Type</label>
              <select className="input" value={filterType} onChange={(e) => setFilterType(e.target.value)}>
                <option value="">All</option>
                {roomTypes.map((rt) => <option key={rt.id} value={rt.id}>{rt.name}</option>)}
              </select>
            </div>
            <div className="field">
              <label>Floor / Block</label>
              <select className="input" value={filterFloor} onChange={(e) => setFilterFloor(e.target.value)}>
                <option value="">All</option>
                {floors.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
              </select>
            </div>
            <div className="field" style={{ maxWidth: 150 }}>
              <button className="btn btn-block" onClick={() => setShowGen(true)}>Generate…</button>
            </div>
          </div>
          <table>
            <thead>
              <tr>
                <th style={{ width: 90 }}>Room</th>
                <th>Type</th>
                <th>Floor / Block</th>
                <th style={{ width: 80 }}>Status</th>
              </tr>
            </thead>
            <tbody>
              {rooms.map((r) => (
                <tr key={r.id} className={`row-clickable${r.id === editingId ? ' row-selected' : ''}`} onClick={() => {
                  setEditingId(r.id);
                  setForm({
                    roomNumber: r.roomNumber, roomTypeId: r.roomTypeId, floorBlockId: r.floorBlockId ?? '',
                    isSmoking: r.isSmoking, notes: r.notes ?? '', isActive: r.isActive,
                  });
                }}>
                  <td className="mono" style={{ color: 'var(--text)' }}>{r.roomNumber}</td>
                  <td>{r.roomTypeName}</td>
                  <td>{r.floorBlockName ?? '—'}{r.isSmoking ? <span className="badge badge-neutral" style={{ marginLeft: 8 }}>Smoking</span> : null}</td>
                  <td><span className={`badge ${r.isActive ? 'badge-success' : 'badge-neutral'}`}>{r.isActive ? 'Active' : 'Inactive'}</span></td>
                </tr>
              ))}
              {rooms.length === 0 && (
                <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 30 }}>No rooms yet.</td></tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          <div className="form-head">
            <div className="form-card-title">{editingId ? 'Edit Room' : 'New Room'}</div>
            {editingId && <button className="close-x" onClick={() => { setEditingId(null); setForm(blank()); }}>✕</button>}
          </div>
          <div className="frow">
            <div className="field" style={{ maxWidth: 130 }}>
              <label>Room Number</label>
              <input className="input mono" value={form.roomNumber} onChange={(e) => setForm((f) => ({ ...f, roomNumber: e.target.value }))} placeholder="101" />
            </div>
            <div className="field">
              <label>Room Type</label>
              <select className="input" value={form.roomTypeId} onChange={(e) => setForm((f) => ({ ...f, roomTypeId: e.target.value }))}>
                <option value="">—</option>
                {roomTypes.map((rt) => <option key={rt.id} value={rt.id}>{rt.name}</option>)}
              </select>
            </div>
          </div>
          <div className="field">
            <label>Floor / Block</label>
            <select className="input" value={form.floorBlockId} onChange={(e) => setForm((f) => ({ ...f, floorBlockId: e.target.value }))}>
              <option value="">—</option>
              {floors.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
            </select>
          </div>
          <div className="field">
            <label>Notes</label>
            <textarea className="input" rows={2} value={form.notes} onChange={(e) => setForm((f) => ({ ...f, notes: e.target.value }))} />
          </div>
          <div className="toggle-field">
            <span>Smoking room</span>
            <button type="button" className={`switch${form.isSmoking ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isSmoking: !f.isSmoking }))} />
          </div>
          <div className="toggle-field">
            <span>Active</span>
            <button type="button" className={`switch${form.isActive ? '' : ' off'}`} onClick={() => setForm((f) => ({ ...f, isActive: !f.isActive }))} />
          </div>
          <button className="btn btn-primary btn-block" disabled={save.isPending} onClick={() => save.mutate()}>
            {save.isPending ? <span className="spinner" /> : editingId ? 'Save Changes' : 'Create Room'}
          </button>
        </div>
      </div>

      {showGen && (
        <Modal title="Generate Rooms" onClose={() => setShowGen(false)}>
          <div className="frow">
            <div className="field">
              <label>From #</label>
              <input className="input" type="number" value={gen.fromNumber} onChange={(e) => setGen((g) => ({ ...g, fromNumber: e.target.value }))} placeholder="101" />
            </div>
            <div className="field">
              <label>To #</label>
              <input className="input" type="number" value={gen.toNumber} onChange={(e) => setGen((g) => ({ ...g, toNumber: e.target.value }))} placeholder="120" />
            </div>
            <div className="field" style={{ maxWidth: 110 }}>
              <label>Prefix</label>
              <input className="input" value={gen.prefix} onChange={(e) => setGen((g) => ({ ...g, prefix: e.target.value }))} placeholder="A-" />
            </div>
          </div>
          <div className="field">
            <label>Room Type</label>
            <select className="input" value={gen.roomTypeId} onChange={(e) => setGen((g) => ({ ...g, roomTypeId: e.target.value }))}>
              <option value="">—</option>
              {roomTypes.map((rt) => <option key={rt.id} value={rt.id}>{rt.name}</option>)}
            </select>
          </div>
          <div className="field">
            <label>Floor / Block</label>
            <select className="input" value={gen.floorBlockId} onChange={(e) => setGen((g) => ({ ...g, floorBlockId: e.target.value }))}>
              <option value="">—</option>
              {floors.map((f) => <option key={f.id} value={f.id}>{f.name}</option>)}
            </select>
          </div>
          <button className="btn btn-primary btn-block" disabled={generate.isPending} onClick={() => generate.mutate()}>
            {generate.isPending ? <span className="spinner" /> : 'Generate'}
          </button>
        </Modal>
      )}
    </>
  );
}
