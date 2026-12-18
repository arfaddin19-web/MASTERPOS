import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import {
  listBanquetHalls, createBanquetHall, updateBanquetHall, setBanquetHallActive,
  listBanquetPackages, createBanquetPackage, updateBanquetPackage, setBanquetPackageActive,
  type BanquetHallDto, type BanquetPackageDto,
} from '../../api/hotel';

const blankHall = { name: '', capacity: '50', location: '', notes: '', isActive: true };
const blankPackage = { name: '', description: '', price: '', isActive: true };

/** Hotel setup — Banquet masters: the halls events are booked into and the
 *  priced packages they're catered with. Bookings themselves live under
 *  Front Desk → Banquet. */
export function BanquetTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const hallsQuery = useQuery({ queryKey: ['banquet-halls'], queryFn: () => listBanquetHalls(false) });
  const packagesQuery = useQuery({ queryKey: ['banquet-packages'], queryFn: () => listBanquetPackages(false) });

  const [hallForm, setHallForm] = useState<typeof blankHall | null>(null); // null = closed
  const [packageForm, setPackageForm] = useState<typeof blankPackage | null>(null);

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['banquet-halls'] });
    queryClient.invalidateQueries({ queryKey: ['banquet-packages'] });
  };

  const saveHall = useMutation({
    mutationFn: (form: typeof blankHall) => {
      const body = {
        name: form.name.trim(),
        capacity: Number(form.capacity) || 0,
        location: form.location.trim() || null,
        notes: form.notes.trim() || null,
        isActive: form.isActive,
      };
      return hallForm?.id
        ? updateBanquetHall(hallForm.id, body)
        : createBanquetHall(body);
    },
    onSuccess: () => { invalidate(); succeed('Hall saved.'); setHallForm(null); },
    onError: fail,
  });

  const toggleHall = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => setBanquetHallActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  const savePackage = useMutation({
    mutationFn: (form: typeof blankPackage) => {
      const body = {
        name: form.name.trim(),
        description: form.description.trim() || null,
        price: Number(form.price) || 0,
        isActive: form.isActive,
      };
      return packageForm?.id
        ? updateBanquetPackage(packageForm.id, body)
        : createBanquetPackage(body);
    },
    onSuccess: () => { invalidate(); succeed('Package saved.'); setPackageForm(null); },
    onError: fail,
  });

  const togglePackage = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => setBanquetPackageActive(id, isActive),
    onSuccess: () => { invalidate(); succeed('Updated.'); },
    onError: fail,
  });

  const editHall = (h: BanquetHallDto) => setHallForm({
    id: h.id, name: h.name, capacity: String(h.capacity), location: h.location ?? '',
    notes: h.notes ?? '', isActive: h.isActive,
  } as typeof blankHall);
  const editPackage = (p: BanquetPackageDto) => setPackageForm({
    id: p.id, name: p.name, description: p.description ?? '', price: String(p.price), isActive: p.isActive,
  } as typeof blankPackage);

  return (
    <div className="hms-page">
      <Banner banner={banner} onClear={clear} />

      <div className="cols">
        <div className="mainc">
          <div className="cd">
            <div className="tp" style={{ marginBottom: 8 }}>
              <b>Halls</b>
              <button className="bt" onClick={() => setHallForm(hallForm ? null : { ...blankHall })}>
                {hallForm ? 'Close' : '+ New hall'}
              </button>
            </div>

            {hallForm && (
              <div className="fm" style={{ marginBottom: 12 }}>
                <div className="fd"><label>Name</label><input className="input" value={hallForm.name} onChange={(e) => setHallForm({ ...hallForm, name: e.target.value })} placeholder="Banquet Hall A" /></div>
                <div className="fd"><label>Capacity</label><input className="input" type="number" min={1} value={hallForm.capacity} onChange={(e) => setHallForm({ ...hallForm, capacity: e.target.value })} /></div>
                <div className="fd"><label>Location (optional)</label><input className="input" value={hallForm.location} onChange={(e) => setHallForm({ ...hallForm, location: e.target.value })} placeholder="Ground floor, east wing" /></div>
                <div className="fd" style={{ flex: 'none' }}>
                  <button className="bt" disabled={saveHall.isPending || !hallForm.name.trim() || (Number(hallForm.capacity) || 0) < 1}
                    onClick={() => saveHall.mutate(hallForm)}>
                    {saveHall.isPending ? 'Saving…' : hallForm.id ? 'Save hall' : 'Add hall'}
                  </button>
                </div>
              </div>
            )}

            <table>
              <thead>
                <tr>
                  <th>Hall</th>
                  <th style={{ width: 90 }}>Capacity</th>
                  <th>Location</th>
                  <th style={{ width: 90 }}>Status</th>
                  <th style={{ width: 150 }} />
                </tr>
              </thead>
              <tbody>
                {(hallsQuery.data ?? []).map((h) => (
                  <tr key={h.id}>
                    <td>{h.name}</td>
                    <td className="mono">{h.capacity}</td>
                    <td>{h.location ?? '—'}</td>
                    <td><span className={`pl${h.isActive ? ' gn' : ''}`} style={{ marginTop: 0 }}>{h.isActive ? 'Active' : 'Inactive'}</span></td>
                    <td className="n">
                      <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                        <button className="bt bo" onClick={() => editHall(h)}>Edit</button>
                        <button className="bt bo" disabled={toggleHall.isPending}
                          onClick={() => toggleHall.mutate({ id: h.id, isActive: !h.isActive })}>
                          {h.isActive ? 'Deactivate' : 'Activate'}
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
                {(hallsQuery.data ?? []).length === 0 && (
                  <tr><td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                    {hallsQuery.isLoading ? 'Loading…' : 'No halls yet — add the first one.'}
                  </td></tr>
                )}
              </tbody>
            </table>
          </div>
        </div>

        <div className="sd">
          <div className="cd">
            <div className="tp" style={{ marginBottom: 8 }}>
              <b>Packages</b>
              <button className="bt" onClick={() => setPackageForm(packageForm ? null : { ...blankPackage })}>
                {packageForm ? 'Close' : '+ New package'}
              </button>
            </div>

            {packageForm && (
              <div className="fm" style={{ marginBottom: 12 }}>
                <div className="fd"><label>Name</label><input className="input" value={packageForm.name} onChange={(e) => setPackageForm({ ...packageForm, name: e.target.value })} placeholder="Wedding Pack A" /></div>
                <div className="fd"><label>Price (list)</label><input className="input" type="number" min={0} value={packageForm.price} onChange={(e) => setPackageForm({ ...packageForm, price: e.target.value })} /></div>
                <div className="fd"><label>Description (optional)</label><input className="input" value={packageForm.description} onChange={(e) => setPackageForm({ ...packageForm, description: e.target.value })} placeholder="Decor, 4-course dinner, sound" /></div>
                <div className="fd" style={{ flex: 'none' }}>
                  <button className="bt" disabled={savePackage.isPending || !packageForm.name.trim()}
                    onClick={() => savePackage.mutate(packageForm)}>
                    {savePackage.isPending ? 'Saving…' : packageForm.id ? 'Save package' : 'Add package'}
                  </button>
                </div>
              </div>
            )}

            <table>
              <thead>
                <tr>
                  <th>Package</th>
                  <th style={{ width: 110 }} className="n">Price</th>
                  <th style={{ width: 90 }}>Status</th>
                  <th style={{ width: 150 }} />
                </tr>
              </thead>
              <tbody>
                {(packagesQuery.data ?? []).map((p) => (
                  <tr key={p.id}>
                    <td>{p.name}{p.description ? <small style={{ display: 'block', color: 'var(--text-faint)' }}>{p.description}</small> : null}</td>
                    <td className="n mono">{p.price.toFixed(2)}</td>
                    <td><span className={`pl${p.isActive ? ' gn' : ''}`} style={{ marginTop: 0 }}>{p.isActive ? 'Active' : 'Inactive'}</span></td>
                    <td className="n">
                      <div className="tbs" style={{ justifyContent: 'flex-end' }}>
                        <button className="bt bo" onClick={() => editPackage(p)}>Edit</button>
                        <button className="bt bo" disabled={togglePackage.isPending}
                          onClick={() => togglePackage.mutate({ id: p.id, isActive: !p.isActive })}>
                          {p.isActive ? 'Deactivate' : 'Activate'}
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
                {(packagesQuery.data ?? []).length === 0 && (
                  <tr><td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                    {packagesQuery.isLoading ? 'Loading…' : 'No packages yet.'}
                  </td></tr>
                )}
              </tbody>
            </table>
            <div className="page-sub" style={{ marginTop: 8 }}>
              A package's price is its list price — every booking carries its own negotiated rate.
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

export default BanquetTab;
