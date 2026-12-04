import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

type Kind = 'Amenity' | 'Floor';

interface Row {
  id: string;
  name: string;
  isActive: boolean;
}
interface Adapter {
  key: string;
  title: string;
  list: () => Promise<Row[]>;
  create: (name: string, isActive: boolean) => Promise<unknown>;
  update: (id: string, name: string, isActive: boolean) => Promise<unknown>;
  setActive: (id: string, isActive: boolean) => Promise<unknown>;
}

const ADAPTERS: Record<Kind, Adapter> = {
  Amenity: {
    key: 'hotel-amenities',
    title: 'Amenity',
    list: () => hotel.listAmenities(false),
    create: (name, isActive) => hotel.createAmenity({ name, isActive }),
    update: (id, name, isActive) => hotel.updateAmenity(id, { name, isActive }),
    setActive: (id, isActive) => hotel.setAmenityActive(id, isActive),
  },
  Floor: {
    key: 'hotel-floor-blocks',
    title: 'Floor / Block',
    list: () => hotel.listFloorBlocks(false),
    create: (name, isActive) => hotel.createFloorBlock({ name, isActive }),
    update: (id, name, isActive) => hotel.updateFloorBlock(id, { name, isActive }),
    setActive: (id, isActive) => hotel.setFloorBlockActive(id, isActive),
  },
};

/** Amenities and Floors/Blocks are plain name lists — one screen serves both. */
export function NameLookupTab({ kind, placeholder }: { kind: Kind; placeholder: string }) {
  const adapter = ADAPTERS[kind];
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [name, setName] = useState('');
  const [editingId, setEditingId] = useState<string | null>(null);
  const [editName, setEditName] = useState('');
  // The status of the row being edited: an inline rename must NOT silently
  // reactivate a deactivated name (it used to hard-code isActive: true).
  const [editActive, setEditActive] = useState(true);

  const listQuery = useQuery({ queryKey: [adapter.key], queryFn: adapter.list });
  const invalidate = () => queryClient.invalidateQueries({ queryKey: [adapter.key] });

  const createMutation = useMutation({
    mutationFn: () => {
      if (!name.trim()) throw new Error('Name is required.');
      return adapter.create(name.trim(), true);
    },
    onSuccess: () => { invalidate(); succeed(`${adapter.title} added.`); setName(''); },
    onError: fail,
  });

  const updateMutation = useMutation({
    mutationFn: () => {
      if (!editingId) throw new Error('Nothing selected.');
      if (!editName.trim()) throw new Error('Name is required.');
      return adapter.update(editingId, editName.trim(), editActive);
    },
    onSuccess: () => { invalidate(); succeed('Saved.'); setEditingId(null); },
    onError: fail,
  });

  const activeMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => adapter.setActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  const rows = listQuery.data ?? [];

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="two-col">
        <div className="list-card" style={{ maxHeight: 560 }}>
          <table className="list-compact">
            <thead>
              <tr>
                <th>Name</th>
                <th style={{ width: 90 }}>Status</th>
                <th style={{ width: 150 }} />
              </tr>
            </thead>
            <tbody>
              {rows.map((r) =>
                editingId === r.id ? (
                  <tr key={r.id}>
                    <td colSpan={3}>
                      <div style={{ display: 'flex', gap: 8 }}>
                        <input className="input" value={editName} onChange={(e) => setEditName(e.target.value)} autoFocus />
                        <button
                          type="button"
                          className={`btn${editActive ? '' : ' btn-ghost'}`}
                          title="Toggle active status"
                          onClick={() => setEditActive((v) => !v)}
                        >
                          {editActive ? 'Active' : 'Inactive'}
                        </button>
                        <button className="btn btn-primary" disabled={updateMutation.isPending} onClick={() => updateMutation.mutate()}>
                          {updateMutation.isPending ? <span className="spinner" /> : 'Save'}
                        </button>
                        <button className="btn" onClick={() => setEditingId(null)}>Cancel</button>
                      </div>
                    </td>
                  </tr>
                ) : (
                  <tr key={r.id}>
                    <td style={{ color: 'var(--text)' }}>{r.name}</td>
                    <td><span className={`badge ${r.isActive ? 'badge-success' : 'badge-neutral'}`}>{r.isActive ? 'Active' : 'Inactive'}</span></td>
                    <td>
                      <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}>
                        <button className="btn" onClick={() => { setEditingId(r.id); setEditName(r.name); setEditActive(r.isActive); }}>Edit</button>
                        <button className="btn" onClick={() => activeMutation.mutate({ id: r.id, isActive: !r.isActive })}>
                          {r.isActive ? 'Deactivate' : 'Activate'}
                        </button>
                      </div>
                    </td>
                  </tr>
                ),
              )}
              {rows.length === 0 && (
                <tr><td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 30 }}>None yet.</td></tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card">
          <div className="form-card-title">New {adapter.title}</div>
          <div className="field">
            <label>Name</label>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder={placeholder} />
          </div>
          <button className="btn btn-primary btn-block" disabled={createMutation.isPending} onClick={() => createMutation.mutate()}>
            {createMutation.isPending ? <span className="spinner" /> : `Add ${adapter.title}`}
          </button>
        </div>
      </div>
    </>
  );
}
