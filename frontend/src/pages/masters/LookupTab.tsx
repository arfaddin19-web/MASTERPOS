import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '../../auth/AuthContext';
import {
  createCategory,
  createGroup,
  createUnit,
  createWarehouse,
  deleteCategory,
  deleteGroup,
  deleteUnit,
  deleteWarehouse,
  listCategories,
  listGroups,
  listProducts,
  listUnits,
  listWarehouses,
  updateCategory,
  updateGroup,
  updateUnit,
  updateWarehouse,
} from '../../api/masters';
import { Banner, useBanner } from '../../components/Shared';
import { useConfirmDialog } from '../../components/ConfirmDialog';

type Kind = 'Category' | 'Unit' | 'Warehouse' | 'Group';

/** Categories, Units, Groups and Warehouses are lightweight reference lists: a
 * name (plus an auto code on Groups / default-flag on Warehouses). One
 * management screen serves them all — create, inline edit, and delete (with
 * the backend guarding deletes of records still in use). */

const queryKeyFor = (kind: Kind) =>
  kind === 'Category' ? 'categories' : kind === 'Unit' ? 'units' : kind === 'Group' ? 'groups' : 'warehouses';

const buttonStyle: React.CSSProperties = {
  padding: '4px 10px',
  borderRadius: 7,
  fontSize: 11,
  fontWeight: 600,
  border: '1px solid var(--border)',
  cursor: 'pointer',
  background: 'var(--surface)',
  color: 'var(--text-dim)',
};
const dangerButtonStyle: React.CSSProperties = {
  padding: '4px 10px',
  borderRadius: 7,
  fontSize: 11,
  fontWeight: 600,
  border: '1px solid transparent',
  cursor: 'pointer',
  background: 'var(--danger-soft)',
  color: 'var(--danger)',
};

interface RowLike {
  id: string;
  name: string;
  meta: string;
  count?: number;
  isDefault?: boolean;
}

export function LookupTab({ kind }: { kind: Kind }) {
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { banner, fail, succeed, clear } = useBanner();
  const confirmDlg = useConfirmDialog();
  const [name, setName] = useState('');
  const [isDefault, setIsDefault] = useState(false);

  const [editingId, setEditingId] = useState<string | null>(null);
  const [editName, setEditName] = useState('');
  const [editIsDefault, setEditIsDefault] = useState(false);

  const categoriesQuery = useQuery({ queryKey: ['categories'], queryFn: listCategories, enabled: kind === 'Category' });
  const unitsQuery = useQuery({ queryKey: ['units'], queryFn: listUnits, enabled: kind === 'Unit' });
  const warehousesQuery = useQuery({ queryKey: ['warehouses'], queryFn: listWarehouses, enabled: kind === 'Warehouse' });
  const groupsQuery = useQuery({ queryKey: ['groups'], queryFn: listGroups, enabled: kind === 'Group' });
  const productsQuery = useQuery({ queryKey: ['masters-products'], queryFn: () => listProducts(), enabled: kind === 'Group' });

  const groupCounts = useMemo(() => {
    const m = new Map<string, number>();
    for (const p of productsQuery.data ?? []) {
      if (p.groupId) m.set(p.groupId, (m.get(p.groupId) ?? 0) + 1);
    }
    return m;
  }, [productsQuery.data]);

  const rows: RowLike[] =
    kind === 'Category'
      ? (categoriesQuery.data ?? []).map((c) => ({ id: c.id, name: c.name, meta: '' }))
      : kind === 'Unit'
        ? (unitsQuery.data ?? []).map((u) => ({ id: u.id, name: u.name, meta: '' }))
        : kind === 'Group'
          ? (groupsQuery.data ?? []).map((g) => ({ id: g.id, name: g.name, meta: String(g.code), count: groupCounts.get(g.id) ?? 0 }))
          : (warehousesQuery.data ?? []).map((w) => ({ id: w.id, name: w.name, meta: w.isDefault ? 'Default' : '', isDefault: w.isDefault }));

  const invalidate = () => queryClient.invalidateQueries({ queryKey: [queryKeyFor(kind)] });

  const createMutation = useMutation({
    mutationFn: async () => {
      if (!name.trim()) throw new Error('Name is required.');
      if (kind === 'Category') return createCategory(name.trim());
      if (kind === 'Unit') return createUnit(name.trim());
      if (kind === 'Group') return createGroup(name.trim());
      if (!session?.defaultBranchId) throw new Error('No branch on this session.');
      return createWarehouse(name.trim(), session.defaultBranchId, isDefault);
    },
    onSuccess: () => {
      invalidate();
      succeed(`${name.trim()} added.`);
      setName('');
      setIsDefault(false);
    },
    onError: fail,
  });

  const updateMutation = useMutation({
    mutationFn: async () => {
      if (!editingId) throw new Error('Nothing selected.');
      const newName = editName.trim();
      if (!newName) throw new Error('Name is required.');
      if (kind === 'Category') return updateCategory(editingId, newName);
      if (kind === 'Unit') return updateUnit(editingId, newName);
      if (kind === 'Group') return updateGroup(editingId, newName);
      return updateWarehouse(editingId, newName, editIsDefault);
    },
    onSuccess: () => {
      invalidate();
      succeed('Saved.');
      setEditingId(null);
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: async (id: string) => {
      if (kind === 'Category') return deleteCategory(id);
      if (kind === 'Unit') return deleteUnit(id);
      if (kind === 'Group') return deleteGroup(id);
      return deleteWarehouse(id);
    },
    onSuccess: () => {
      invalidate();
      succeed('Deleted.');
      if (editingId) setEditingId(null);
    },
    onError: fail,
  });

  const startEdit = (r: RowLike) => {
    setEditingId(r.id);
    setEditName(r.name);
    setEditIsDefault(r.isDefault ?? false);
  };

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {confirmDlg.dialog}
      <div className="two-col">
        <div className="list-card" style={{ maxHeight: 560 }}>
          <table className={kind === 'Group' ? 'list-compact lookup-groups' : 'list-compact'}>
            <thead>
              <tr>
                {kind === 'Group' && <th style={{ width: 64 }} className="tabular">Code</th>}
                <th>Name</th>
                {kind === 'Group' && (
                  <th className="tabular">Total Items</th>
                )}
                <th style={{ width: 118 }}></th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) =>
                editingId === r.id ? (
                  <tr key={r.id}>
                    <td colSpan={kind === 'Group' ? 4 : 2}>
                      <div style={{ display: 'flex', flexDirection: 'column', gap: 8, padding: '4px 0' }}>
                        <input className="input" value={editName} onChange={(e) => setEditName(e.target.value)} placeholder="Name" autoFocus />
                        {kind === 'Warehouse' && (
                          <div className="toggle-field">
                            <span>Set as default warehouse</span>
                            <button type="button" className={`switch${editIsDefault ? '' : ' off'}`} onClick={() => setEditIsDefault((v) => !v)} />
                          </div>
                        )}
                        <div style={{ display: 'flex', gap: 8 }}>
                          <button className="btn btn-primary" style={Object.assign({ flex: 1 }, buttonStyle, { background: 'var(--gold)', color: 'var(--ink)', border: 'none' })} disabled={updateMutation.isPending} onClick={() => updateMutation.mutate()}>
                            {updateMutation.isPending ? <span className="spinner" /> : 'Save'}
                          </button>
                          <button className="btn" style={buttonStyle} onClick={() => setEditingId(null)}>
                            Cancel
                          </button>
                        </div>
                      </div>
                    </td>
                  </tr>
                ) : (
                  <tr key={r.id}>
                    {kind === 'Group' && <td className="mono">{r.meta}</td>}
                    <td style={{ color: 'var(--text)' }}>
                      {r.name}
                      {r.meta && kind !== 'Group' && (
                        <span className="badge badge-gold" style={{ marginLeft: 8 }}>
                          {r.meta}
                        </span>
                      )}
                    </td>
                    {kind === 'Group' && (
                      <td className="tabular">{r.count ?? 0}</td>
                    )}
                    <td>
                      <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}>
                        <button className="btn" style={buttonStyle} onClick={() => startEdit(r)}>
                          Edit
                        </button>
                        <button
                          className="btn"
                          style={dangerButtonStyle}
                          onClick={() => {
                            confirmDlg.ask(`Delete "${r.name}"?`, () => deleteMutation.mutate(r.id));
                          }}
                        >
                          Delete
                        </button>
                      </div>
                    </td>
                  </tr>
                ),
              )}
              {rows.length === 0 && (
                <tr>
                  <td colSpan={kind === 'Group' ? 4 : 2} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    None yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card">
          <div className="form-card-title">New {kind}</div>
          <div className="field">
            <label>Name</label>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder={kind === 'Warehouse' ? 'e.g. Main Store' : 'e.g. Beverages'} />
          </div>
          {kind === 'Warehouse' && (
            <div className="toggle-field">
              <span>Set as default warehouse</span>
              <button type="button" className={`switch${isDefault ? '' : ' off'}`} onClick={() => setIsDefault((v) => !v)} />
            </div>
          )}
          <button className="btn btn-primary btn-block" disabled={createMutation.isPending} onClick={() => createMutation.mutate()}>
            {createMutation.isPending ? <span className="spinner" /> : `Add ${kind}`}
          </button>
        </div>
      </div>
    </>
  );
}