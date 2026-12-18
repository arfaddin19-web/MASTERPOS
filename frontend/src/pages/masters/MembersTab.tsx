import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import {
  createParty,
  deleteParty,
  getLoyaltySettings,
  listParties,
  redeemPartyPoints,
  setPartyMember,
  updateLoyaltySettings,
  updateParty,
  type LoyaltySettingsDto,
  type UpsertPartyRequest,
} from '../../api/masters';
import type { PartyDto } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';
import { useConfirmDialog } from '../../components/ConfirmDialog';
import { MEMBER_GRADES, gradeRateLabel, gradeRedeemValue, schemeFromServer, type MemberGrade } from '../../lib/loyalty';

type PaneMode = 'new' | 'view' | 'edit';

function blank(): UpsertPartyRequest {
  return { partyType: 'Customer', name: '', phone: '', email: '', address: '', vatOrPanNumber: '', openingBalanceAmount: 0, openingBalanceType: 'Dr', creditLimit: null, isMember: true, grade: 'Silver' };
}
function toForm(p: PartyDto): UpsertPartyRequest {
  return {
    partyType: p.partyType,
    name: p.name,
    phone: p.phone ?? '',
    email: p.email ?? '',
    address: p.address ?? '',
    vatOrPanNumber: p.vatOrPanNumber ?? '',
    openingBalanceAmount: p.openingBalanceAmount,
    openingBalanceType: p.openingBalanceType,
    creditLimit: p.creditLimit ?? null,
    isMember: true,
  };
}

export function MembersTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const confirmDlg = useConfirmDialog();
  const [search, setSearch] = useState('');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [mode, setMode] = useState<PaneMode>('new');
  const [form, setForm] = useState<UpsertPartyRequest>(blank());
  const [redeeming, setRedeeming] = useState(false);
  const [redeemInput, setRedeemInput] = useState('');

  const membersQuery = useQuery({ queryKey: ['members'], queryFn: () => listParties({ memberOnly: true }), staleTime: 0, refetchOnMount: 'always' });
  const schemeQuery = useQuery({ queryKey: ['loyalty-settings'], queryFn: getLoyaltySettings });
  const scheme = schemeQuery.data ? schemeFromServer(schemeQuery.data) : null;
  const selected = (membersQuery.data ?? []).find((p) => p.id === selectedId) ?? null;

  const filtered = (membersQuery.data ?? []).filter((p) => {
    const q = search.trim().toLowerCase();
    if (!q) return true;
    return p.name.toLowerCase().includes(q) || (p.phone ?? '').toLowerCase().includes(q);
  });

  function startNew() {
    setSelectedId(null);
    setMode('new');
    setForm(blank());
    setRedeeming(false);
    clear();
  }
  function openView(id: string) {
    const p = (membersQuery.data ?? []).find((x) => x.id === id);
    if (!p) return;
    setSelectedId(id);
    setMode('view');
    setForm(toForm(p));
    setRedeeming(false);
    setRedeemInput('');
    clear();
  }

  const changeGradeMutation = useMutation({
    mutationFn: ({ id, grade }: { id: string; grade: MemberGrade }) => setPartyMember(id, true, grade),
    onSuccess: (updated) => {
      queryClient.invalidateQueries({ queryKey: ['members'] });
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      succeed(`${updated.name} is now ${updated.grade}.`);
    },
    onError: fail,
  });

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (!form.name.trim()) throw new Error('Name is required.');
      const wasCreate = !selectedId;
      const payload: UpsertPartyRequest = {
        ...form,
        name: form.name.trim(),
        phone: form.phone?.trim() || null,
        email: form.email?.trim() || null,
        address: form.address?.trim() || null,
        vatOrPanNumber: form.vatOrPanNumber?.trim() || null,
        openingBalanceAmount: Number(form.openingBalanceAmount) || 0,
        creditLimit: form.creditLimit != null && !Number.isNaN(form.creditLimit) ? Number(form.creditLimit) || 0 : null,
        isMember: true,
      };
      const saved = selectedId ? await updateParty(selectedId, payload) : await createParty(payload);
      return { saved, wasCreate };
    },
    onSuccess: ({ saved, wasCreate }) => {
      queryClient.invalidateQueries({ queryKey: ['members'] });
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      succeed(wasCreate ? `${saved.name} added as a member.` : `${saved.name} updated.`);
      if (wasCreate) startNew();
      else {
        setSelectedId(saved.id);
        setMode('view');
        setForm(toForm(saved));
      }
    },
    onError: fail,
  });

  const removeMemberMutation = useMutation({
    mutationFn: () => setPartyMember(selectedId!, false),
    onSuccess: (updated) => {
      queryClient.invalidateQueries({ queryKey: ['members'] });
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      succeed(`${updated.name} removed from Members.`);
      startNew();
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => deleteParty(selectedId!),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['members'] });
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      succeed('Member deleted.');
      startNew();
    },
    onError: fail,
  });

  const schemeMutation = useMutation({
    mutationFn: (dto: LoyaltySettingsDto) => updateLoyaltySettings(dto),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['loyalty-settings'] });
      succeed('Points scheme saved — shared by all devices.');
    },
    onError: fail,
  });

  const redeemMutation = useMutation({
    mutationFn: ({ id, points }: { id: string; points: number }) => redeemPartyPoints(id, points),
    onSuccess: (updated) => {
      queryClient.invalidateQueries({ queryKey: ['members'] });
      queryClient.invalidateQueries({ queryKey: ['parties'] });
      setRedeeming(false);
      setRedeemInput('');
      if (selectedId === updated.id) setForm(toForm(updated));
      succeed(`${updated.name} redeemed ${redeemInput} points — remaining ${updated.loyaltyPoints}.`);
    },
    onError: fail,
  });

  function saveScheme() {
    const dto = schemeQuery.data;
    if (!dto) return;
    const earn = { ...dto };
    const redeem = { ...dto };
    for (const g of MEMBER_GRADES) {
      const e = document.getElementById(`earn-${g}`) as HTMLInputElement | null;
      const r = document.getElementById(`redeem-${g}`) as HTMLInputElement | null;
      const ev = Math.floor(Number(e?.value));
      const rv = Number(r?.value);
      if (!Number.isFinite(ev) || ev < 1) {
        fail(`Enter a valid earn amount (min Rs 1) for ${g}.`);
        return;
      }
      if (!Number.isFinite(rv) || rv <= 0) {
        fail(`Enter a valid redeem value (greater than 0) for ${g}.`);
        return;
      }
      switch (g) {
        case 'Silver':
          earn.silverEarnRate = ev;
          redeem.silverRedeemRsPerPoint = rv;
          break;
        case 'Gold':
          earn.goldEarnRate = ev;
          redeem.goldRedeemRsPerPoint = rv;
          break;
        case 'Platinum':
          earn.platinumEarnRate = ev;
          redeem.platinumRedeemRsPerPoint = rv;
          break;
      }
    }
    schemeMutation.mutate({ ...earn, ...redeem });
  }

  const redeemPoints = Number(redeemInput);
  const redeemRsValue = selected && Number.isFinite(redeemPoints) && redeemPoints > 0 ? gradeRedeemValue(scheme, selected.grade) : null;

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {confirmDlg.dialog}

      <div className="toolbar">
        <div style={{ display: 'flex', gap: 10, alignItems: 'center' }}>
          <div className="search-toolbar" style={{ marginBottom: 0 }}>
            <div className="search-pill">
              <input placeholder="Search members…" value={search} onChange={(e) => setSearch(e.target.value)} />
            </div>
          </div>
          <div className="chip">{(membersQuery.data ?? []).length} Members</div>
        </div>
        <button className="btn btn-primary" onClick={startNew}>
          + New Member
        </button>
      </div>

      <div className="members-grid">
        <div className="members-col">
          <div className="card scheme-card">
            <div className="scheme-card-head">
              <span>Points scheme</span>
              <button className="btn btn-primary select-sm-pad" onClick={saveScheme} disabled={!scheme || schemeMutation.isPending}>
                Save
              </button>
            </div>
            <div className="scheme-grid">
              {MEMBER_GRADES.map((g) => (
                <div key={g} className="scheme-grade">
                  <span className={`grade-badge ${g.toLowerCase()}`}>{g}</span>
                  <label>
                    1 pt / Rs
                    <input
                      id={`earn-${g}`}
                      className="input scheme-input"
                      type="number"
                      min={1}
                      step={1}
                      defaultValue={scheme?.earnRates[g] ?? ''}
                      key={scheme ? `${g}-${scheme.earnRates[g]}` : `${g}-loading`}
                    />
                  </label>
                  <label>
                    1 pt = Rs
                    <input
                      id={`redeem-${g}`}
                      className="input scheme-input"
                      type="number"
                      min={0.01}
                      step={0.01}
                      defaultValue={scheme?.redeemValues[g] ?? ''}
                      key={scheme ? `${g}-r-${scheme.redeemValues[g]}` : `${g}-r-loading`}
                    />
                  </label>
                </div>
              ))}
            </div>
          </div>

          <div className="list-card compact members-list">
            <table>
              <thead>
                <tr>
                  <th>Name</th>
                  <th>Grade</th>
                  <th>Phone</th>
                  <th style={{ textAlign: 'right' }}>Points</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((p) => (
                  <tr key={p.id} className={`row-clickable${p.id === selectedId ? ' row-selected' : ''}`} onClick={() => openView(p.id)}>
                    <td style={{ color: 'var(--text)' }}>{p.name}</td>
                    <td>{p.grade ? <span className={`grade-badge ${p.grade.toLowerCase()}`}>{p.grade}</span> : <span className="muted">—</span>}</td>
                    <td>{p.phone ?? '—'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">
                      {p.loyaltyPoints}
                    </td>
                    <td>
                      <span className={`badge ${p.isActive ? 'badge-success' : 'badge-neutral'}`}>{p.isActive ? 'Active' : 'Inactive'}</span>
                    </td>
                  </tr>
                ))}
                {filtered.length === 0 && (
                  <tr>
                    <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                      {search ? 'No members match that search.' : 'No members yet — add one, or switch a customer to Member in Party Master.'}
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
          <div className="form-card compact members-form">
          <div className="form-head">
            <div className="form-card-title">{mode === 'new' ? 'New Member' : mode === 'edit' ? 'Edit Member' : selected?.name ?? 'Member'}</div>
            {selectedId && (
              <button className="close-x" onClick={mode === 'edit' ? () => setMode('view') : startNew}>
                ✕
              </button>
            )}
          </div>

          {mode === 'view' && selected ? (
            <>
              <div className="view-name" style={{ marginBottom: 2 }}>
                {selected.name}
                {selected.grade && <span className={`grade-badge ${selected.grade.toLowerCase()}`} style={{ marginLeft: 8 }}>{selected.grade}</span>}
                <span className={`badge ${selected.isActive ? 'badge-success' : 'badge-neutral'}`} style={{ marginLeft: 8 }}>
                  {selected.isActive ? 'Active' : 'Inactive'}
                </span>
              </div>
              <div className="view-grid">
                <div>
                  <span className="view-label">Phone</span>
                  {selected.phone ?? '—'}
                </div>
                <div>
                  <span className="view-label">Email</span>
                  {selected.email ?? '—'}
                </div>
                <div>
                  <span className="view-label">Address</span>
                  {selected.address ?? '—'}
                </div>
                <div>
                  <span className="view-label">VAT / PAN</span>
                  {selected.vatOrPanNumber ?? '—'}
                </div>
                <div>
                  <span className="view-label">Credit Limit</span>
                  {selected.creditLimit != null ? `Rs. ${selected.creditLimit.toFixed(2)}` : 'No limit'}
                </div>
                <div>
                  <span className="view-label">Loyalty Points</span>
                  {selected.loyaltyPoints}
                </div>
              </div>

              {selected.loyaltyPoints > 0 && (
                <div className="card" style={{ padding: '10px 12px', marginTop: 4, background: 'var(--surface-2)' }}>
                  <div className="field" style={{ marginBottom: 8 }}>
                    <label>Redeem Points</label>
                    <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                      <input
                        className="input"
                        type="number"
                        min={0.01}
                        step={0.01}
                        placeholder={`Max ${selected.loyaltyPoints}`}
                        value={redeemInput}
                        onChange={(e) => setRedeemInput(e.target.value)}
                      />
                      <button
                        className="btn btn-primary select-sm-pad"
                        disabled={!Number.isFinite(redeemPoints) || redeemPoints <= 0 || redeemPoints > selected.loyaltyPoints || redeemMutation.isPending}
                        onClick={() => {
                          if (!selected.grade) return;
                          confirmDlg.ask(
                            `Redeem ${redeemPoints} points from ${selected.name}?${redeemRsValue != null ? ` (worth Rs. ${(redeemPoints * redeemRsValue).toFixed(2)})` : ''} Points will be deducted.`,
                            () => redeemMutation.mutate({ id: selected.id, points: redeemPoints }),
                            'Redeem',
                          );
                        }}
                      >
                        {redeemMutation.isPending ? <span className="spinner" /> : 'Redeem'}
                      </button>
                    </div>
                    <div className="muted" style={{ fontSize: 11, marginTop: 4 }}>
                      {selected.grade && scheme ? `1 point = Rs ${gradeRedeemValue(scheme, selected.grade)?.toFixed(2)} for ${selected.grade}.` : 'Assign a grade to redeem points.'}
                    </div>
                  </div>
                </div>
              )}

              <div className="field" style={{ marginBottom: 0 }}>
                <label>Membership Grade</label>
                <div className="type-seg">
                  {MEMBER_GRADES.map((g) => (
                    <button
                      key={g}
                      type="button"
                      className={`type-seg-btn${selected.grade === g ? ' on' : ''}`}
                      onClick={() => changeGradeMutation.mutate({ id: selected.id, grade: g })}
                      disabled={changeGradeMutation.isPending}
                    >
                      {g}
                    </button>
                  ))}
                </div>
                <div className="muted" style={{ fontSize: 11, marginTop: 4 }}>
                  {scheme ? gradeRateLabel(scheme, selected.grade) ?? 'Assign a grade to define the earning rate.' : 'Loading scheme…'}
                </div>
              </div>
              <div className="form-foot" style={{ marginTop: 16 }}>
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={() => setMode('edit')}>
                  Edit
                </button>
                <button
                  className="btn btn-danger"
                  style={{ flex: 1, justifyContent: 'center' }}
                  onClick={() => {
                    confirmDlg.ask(`Remove "${selected.name}" from Members?`, () => removeMemberMutation.mutate());
                  }}
                >
                  Remove from Members
                </button>
              </div>
            </>
          ) : (
            <>
              <div className="field">
                <label>Name</label>
                <input className="input" value={form.name} onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))} />
              </div>
              <div className="frow">
                <div className="field">
                  <label>Phone</label>
                  <input className="input" value={form.phone ?? ''} onChange={(e) => setForm((f) => ({ ...f, phone: e.target.value }))} />
                </div>
                <div className="field">
                  <label>Email</label>
                  <input className="input" value={form.email ?? ''} onChange={(e) => setForm((f) => ({ ...f, email: e.target.value }))} />
                </div>
              </div>
              <div className="field">
                <label>Address</label>
                <input className="input" value={form.address ?? ''} onChange={(e) => setForm((f) => ({ ...f, address: e.target.value }))} />
              </div>
              <div className="field">
                <label>VAT / PAN Number</label>
                <input className="input" value={form.vatOrPanNumber ?? ''} onChange={(e) => setForm((f) => ({ ...f, vatOrPanNumber: e.target.value }))} />
              </div>
              <div className="field">
                <label>Credit Limit</label>
                <input
                  className="input"
                  type="number"
                  step="0.01"
                  min="0"
                  placeholder="Blank = no limit"
                  value={form.creditLimit ?? ''}
                  onChange={(e) => setForm((f) => ({ ...f, creditLimit: e.target.value === '' ? null : Number(e.target.value) }))}
                />
              </div>
              {mode !== 'edit' && (
                <div className="field" style={{ marginBottom: 0 }}>
                  <label>Membership Grade</label>
                  <div className="type-seg">
                    {MEMBER_GRADES.map((g) => (
                      <button key={g} type="button" className={`type-seg-btn${form.grade === g ? ' on' : ''}`} onClick={() => setForm((f) => ({ ...f, grade: g }))}>
                        {g}
                      </button>
                    ))}
                  </div>
                  <div className="muted" style={{ fontSize: 11, marginTop: 4 }}>
                    {scheme ? gradeRateLabel(scheme, form.grade ?? null) : 'Loading scheme…'}
                  </div>
                </div>
              )}
              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveMutation.isPending} onClick={() => saveMutation.mutate()}>
                  {saveMutation.isPending ? <span className="spinner" /> : selectedId ? 'Save Changes' : 'Create Member'}
                </button>
                {selectedId && (
                  <button
                    className="btn btn-danger"
                    onClick={() => {
                      confirmDlg.ask(`Delete "${form.name}"? This only works if it has no transaction history.`, () => deleteMutation.mutate());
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