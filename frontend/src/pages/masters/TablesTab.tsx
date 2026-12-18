import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '../../auth/AuthContext';
import { createTable, deleteTable, listTables, updateTable } from '../../api/masters';
import type { DiningTableDto } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';
import { useConfirmDialog } from '../../components/ConfirmDialog';

interface FormState {
  tableNumber: string;
  floorLabel: string;
  seats: string;
}
function blank(): FormState {
  return { tableNumber: '', floorLabel: '', seats: '4' };
}
function toForm(t: DiningTableDto): FormState {
  return { tableNumber: t.tableNumber, floorLabel: t.floorLabel ?? '', seats: String(t.seats) };
}

const STATUS_BADGE: Record<string, string> = { Vacant: 'badge-success', Occupied: 'badge-danger', PartiallyPaid: 'badge-gold' };

type PaneMode = 'new' | 'view' | 'edit';

export function TablesTab() {
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { banner, fail, succeed, clear } = useBanner();
  const confirmDlg = useConfirmDialog();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [mode, setMode] = useState<PaneMode>('new');
  const [form, setForm] = useState<FormState>(blank());

  const tablesQuery = useQuery({ queryKey: ['masters-tables'], queryFn: () => listTables() });
  const selected = (tablesQuery.data ?? []).find((t) => t.id === selectedId) ?? null;

  // Floor isn't its own master table — it's a free-text label on DiningTable
  // (see DiningTable.cs) — so the "reusable dropdown" is derived here from
  // whatever floors already exist across this branch's tables, rather than
  // needing a new backend entity. Sorted for a stable, predictable list as
  // more floors get added.
  const knownFloors = [...new Set((tablesQuery.data ?? []).map((t) => t.floorLabel).filter((f): f is string => !!f))].sort();

  useEffect(() => {
    if (selected) setForm(toForm(selected));
  }, [selectedId]); // eslint-disable-line react-hooks/exhaustive-deps

  function startNew() {
    setSelectedId(null);
    setMode('new');
    setForm(blank());
    clear();
  }

  function openView(id: string) {
    const t = (tablesQuery.data ?? []).find((x) => x.id === id);
    if (!t) return;
    setSelectedId(id);
    setMode('view');
    setForm(toForm(t));
    clear();
  }

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (!form.tableNumber.trim()) throw new Error('Table number is required.');
      const seats = Number(form.seats) || 1;
      // Captured before startNew()/setSelectedId below can touch it.
      const wasCreate = !selectedId;
      const saved = selectedId
        ? await updateTable(selectedId, { tableNumber: form.tableNumber.trim(), floorLabel: form.floorLabel.trim() || null, seats })
        : await (async () => {
            if (!session?.defaultBranchId) throw new Error('No branch on this session.');
            return createTable({ branchId: session.defaultBranchId, tableNumber: form.tableNumber.trim(), floorLabel: form.floorLabel.trim() || null, seats });
          })();
      return { saved, wasCreate };
    },
    onSuccess: ({ saved, wasCreate }) => {
      queryClient.invalidateQueries({ queryKey: ['masters-tables'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      succeed(wasCreate ? `Table ${saved.tableNumber} created.` : `Table ${saved.tableNumber} updated.`);
      // Reset to blank for the next table instead of switching into Edit
      // mode — setting up a floor plan means entering many tables in a row.
      if (wasCreate) {
        setMode('new');
        setSelectedId(null);
        setForm(blank());
      } else {
        setSelectedId(saved.id);
        setMode('view');
        setForm(toForm(saved));
      }
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => deleteTable(selectedId!),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['masters-tables'] });
      queryClient.invalidateQueries({ queryKey: ['tables'] });
      succeed('Table deleted.');
      startNew();
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {confirmDlg.dialog}
      <div className="toolbar">
        <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
          <div className="chip">{(tablesQuery.data ?? []).length} Tables</div>
          <div className="chip">{new Set((tablesQuery.data ?? []).map((t) => t.floorLabel).filter((f): f is string => !!f)).size} Floors</div>
          <div className="chip">
            {(tablesQuery.data ?? []).reduce((sum, t) => sum + t.seats, 0)} Seats Capacity
          </div>
        </div>
      </div>

      <div className="split compact">
        <div className="list-card compact">
          <table>
            <thead>
              <tr>
                <th>Table</th>
                <th>Floor</th>
                <th style={{ textAlign: 'right' }}>Seats</th>
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {(tablesQuery.data ?? []).map((t) => (
                <tr key={t.id} className={`row-clickable${t.id === selectedId ? ' row-selected' : ''}`} onClick={() => openView(t.id)}>
                  <td style={{ color: 'var(--text)' }}>{t.tableNumber}</td>
                  <td>{t.floorLabel ?? '—'}</td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    {t.seats}
                  </td>
                  <td>
                    <span className={`badge ${STATUS_BADGE[t.status] ?? 'badge-neutral'}`}>{t.status}</span>
                  </td>
                </tr>
              ))}
              {(tablesQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={4} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No tables yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          <div className="form-head">
            <div className="form-card-title">{mode === 'new' ? 'New Table' : mode === 'edit' ? 'Edit Table' : selected?.tableNumber ?? 'Table'}</div>
            {selectedId && (
              <button className="close-x" onClick={mode === 'edit' ? () => setMode('view') : startNew}>
                ✕
              </button>
            )}
          </div>

          {mode === 'view' && selected ? (
            <>
              <div className="view-name" style={{ marginBottom: 2 }}>
                Table {selected.tableNumber}
                <span className={`badge ${STATUS_BADGE[selected.status] ?? 'badge-neutral'}`} style={{ marginLeft: 8 }}>
                  {selected.status}
                </span>
              </div>
              {selected.status !== 'Vacant' && (
                <div className="page-sub" style={{ color: 'var(--danger)' }}>
                  This table is currently {selected.status} — edit/delete is blocked until it's vacant again.
                </div>
              )}
              <div className="view-grid">
                <div>
                  <span className="view-label">Floor</span>
                  {selected.floorLabel ?? '—'}
                </div>
                <div>
                  <span className="view-label">Seats</span>
                  {selected.seats}
                </div>
              </div>
              <div className="form-foot" style={{ marginTop: 16 }}>
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={() => setMode('edit')}>
                  Edit
                </button>
              </div>
            </>
          ) : (
            <>
              {selected && selected.status !== 'Vacant' && (
                <div className="page-sub" style={{ color: 'var(--danger)' }}>
                  This table is currently {selected.status} — edit/delete is blocked until it's vacant again.
                </div>
              )}
              <div className="field">
            <label>Table Number</label>
            <input className="input" value={form.tableNumber} onChange={(e) => setForm((f) => ({ ...f, tableNumber: e.target.value }))} />
          </div>
          <div className="frow">
            <div className="field">
              <label>Floor</label>
              <div className="field-row">
                <select
                  className="input"
                  value={knownFloors.includes(form.floorLabel) ? form.floorLabel : ''}
                  onChange={(e) => setForm((f) => ({ ...f, floorLabel: e.target.value }))}
                >
                  <option value="">{form.floorLabel && !knownFloors.includes(form.floorLabel) ? form.floorLabel : '—'}</option>
                  {knownFloors.map((floor) => (
                    <option key={floor} value={floor}>
                      {floor}
                    </option>
                  ))}
                </select>
                <button
                  className="quick-add"
                  title="Add a new floor name"
                  onClick={() => {
                    const name = window.prompt('New floor name (e.g. Ground Floor, Rooftop)');
                    if (name?.trim()) setForm((f) => ({ ...f, floorLabel: name.trim() }));
                  }}
                >
                  +
                </button>
              </div>
            </div>
            <div className="field">
              <label>Seats</label>
              <input className="input" type="number" value={form.seats} onChange={(e) => setForm((f) => ({ ...f, seats: e.target.value }))} />
            </div>
          </div>
          <div className="form-foot">
            <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveMutation.isPending} onClick={() => saveMutation.mutate()}>
              {saveMutation.isPending ? <span className="spinner" /> : selectedId ? 'Save Changes' : 'Create Table'}
            </button>
            {selectedId && (
              <button
                className="btn btn-danger"
                onClick={() => {
                  confirmDlg.ask(`Delete Table ${form.tableNumber}?`, () => deleteMutation.mutate());
                }}
              >
                Delete
              </button>
            )}
          </div>
            </>
          )}
        </div>
      </div>
    </>
  );
}
