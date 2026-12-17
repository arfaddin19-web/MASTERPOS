import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createBranch, deleteBranch, fillBranchCatalogue, getCompanyProfile, listBranches, updateBranch, updateCompanyProfile } from '../../api/settings';
import { Banner, useBanner } from '../../components/Shared';
import { useAuth } from '../../auth/AuthContext';
import { IS_HOTEL } from '../../lib/edition';
import type { BranchDto, CompanyProfileDto, UpdateCompanyProfileRequest } from '../../api/types';

interface Form extends Omit<UpdateCompanyProfileRequest, 'vatRegistrationNumber' | 'panNumber'> {
  taxRegistrationNumber: string;
  registeredName: string;
  city: string;
  address: string;
  phone: string;
  cbmsSellerPan: string;
  cbmsUsername: string;
  cbmsPassword: string;
  cbmsPasswordConfigured: boolean;
}

function toForm(p: CompanyProfileDto): Form {
  return {
    companyName: p.companyName,
    businessType: p.businessType,
    taxRegistrationType: p.taxRegistrationType,
    taxRegistrationNumber: p.taxRegistrationType === 'Vat' ? p.vatRegistrationNumber ?? '' : p.panNumber ?? '',
    vatRatePercent: p.vatRatePercent,
    panBillEnabled: p.panBillEnabled,
    payrollEnabled: p.payrollEnabled,
    autoGenerateItemCode: p.autoGenerateItemCode,
    registeredName: p.registeredName ?? '',
    tdsEnabled: p.tdsEnabled,
    billingEnabled: p.billingEnabled,
    billPrintingEnabled: p.billPrintingEnabled,
    branchName: p.branchName,
    city: p.city ?? '',
    address: p.address ?? '',
    phone: p.phone ?? '',
    hasBranches: p.hasBranches,
    cbmsEnabled: p.cbmsEnabled,
    cbmsSellerPan: p.cbmsSellerPan ?? '',
    cbmsUsername: p.cbmsUsername ?? '',
    cbmsPassword: '',
    cbmsPasswordConfigured: p.cbmsPasswordConfigured,
    allowNegativeStock: p.allowNegativeStock,
    kitchenDisplayEnabled: p.kitchenDisplayEnabled,
    serviceChargePercent: p.serviceChargePercent,
    minibarCheckRequired: p.minibarCheckRequired,
    websiteEnabled: p.websiteEnabled,
  };
}

function toRequest(form: Form): UpdateCompanyProfileRequest {
  const isPan = form.taxRegistrationType === 'Pan';
  const number = form.taxRegistrationNumber.trim() || null;
  return {
    companyName: form.companyName,
    businessType: form.businessType,
    taxRegistrationType: form.taxRegistrationType,
    vatRegistrationNumber: isPan ? null : number,
    vatRatePercent: isPan ? 0 : form.vatRatePercent,
    panBillEnabled: isPan ? false : form.panBillEnabled,
    payrollEnabled: form.payrollEnabled,
    autoGenerateItemCode: form.autoGenerateItemCode,
    registeredName: form.registeredName.trim() || null,
    panNumber: isPan ? number : null,
    tdsEnabled: form.tdsEnabled,
    billingEnabled: form.billingEnabled,
    billPrintingEnabled: form.billPrintingEnabled,
    branchName: form.branchName,
    city: form.city.trim() || null,
    address: form.address.trim() || null,
    phone: form.phone.trim() || null,
    hasBranches: form.hasBranches,
    cbmsEnabled: form.cbmsEnabled,
    cbmsSellerPan: form.cbmsSellerPan.trim() || null,
    cbmsUsername: form.cbmsUsername.trim() || null,
    cbmsPassword: form.cbmsPassword.trim() || null,
    allowNegativeStock: form.allowNegativeStock,
    kitchenDisplayEnabled: form.kitchenDisplayEnabled,
    serviceChargePercent: form.serviceChargePercent ?? null,
    minibarCheckRequired: form.minibarCheckRequired ?? null,
    websiteEnabled: form.websiteEnabled ?? true,
  };
}

function useProfileForm() {
  const { banner, fail, succeed, clear } = useBanner();
  const queryClient = useQueryClient();
  const { setCompanyFlags } = useAuth();
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const [form, setForm] = useState<Form | null>(null);

  const saveMutation = useMutation({
    mutationFn: (f: Form) => updateCompanyProfile(toRequest(f)),
    onSuccess: (data) => {
      queryClient.invalidateQueries({ queryKey: ['company-profile'] });
      setCompanyFlags({
        companyName: data.companyName,
        businessType: data.businessType,
        payrollEnabled: data.payrollEnabled,
        tdsEnabled: data.tdsEnabled,
        billPrintingEnabled: data.billPrintingEnabled,
        kitchenDisplayEnabled: data.kitchenDisplayEnabled,
      });
      succeed('Business configuration saved.');
    },
    onError: fail,
  });

  const current = form ?? (profileQuery.data ? toForm(profileQuery.data) : null);

  const set = <K extends keyof Form>(key: K, value: Form[K]) =>
    setForm((prev) => ({ ...(prev ?? (profileQuery.data ? toForm(profileQuery.data) : ({} as Form))), [key]: value }));

  /** Module toggles with a dependency: TDS is meaningless without payroll, so
   *  turning Payroll off also forces TDS off, and TDS cannot be turned back on
   *  while Payroll is off. */
  const setModule = (key: 'payrollEnabled' | 'tdsEnabled' | 'kitchenDisplayEnabled' | 'billingEnabled' | 'billPrintingEnabled' | 'websiteEnabled', value: boolean) => {
    const base = current;
    if (!base) return;
    if (key === 'payrollEnabled' && !value) {
      setForm({ ...base, payrollEnabled: false, tdsEnabled: false });
      return;
    }
    if (key === 'tdsEnabled' && value) {
      setForm(base.payrollEnabled ? { ...base, tdsEnabled: true } : base);
      return;
    }
    // Kitchen Display is independent -- no cross-flag dependency to enforce.
    set(key, value);
  };

  return {
    banner,
    clear,
    isLoading: profileQuery.isLoading,
    isError: profileQuery.isError,
    current,
    set,
    setModule,
    save: () => current && saveMutation.mutate(current),
    isSaving: saveMutation.isPending,
  };
}

type ProfileFormCtx = ReturnType<typeof useProfileForm>;

function SaveButton({ ctx, label }: { ctx: ProfileFormCtx; label: string }) {
  return (
    <button className="btn btn-primary" disabled={ctx.isSaving} onClick={ctx.save}>
      {ctx.isSaving ? <span className="spinner" /> : label}
    </button>
  );
}

/** Branch management for one business: the list the switcher will offer, with
 *  add / rename / retire. The primary branch (the one setup created) can be
 *  renamed but never retired — every pre-existing row is stamped with it —
 *  and a branch that already has orders, vouchers or warehouses can only be
 *  deactivated, never deleted (the server enforces both; the confirm here is
 *  the human courtesy). */
function BranchesCard() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const branchesQuery = useQuery({ queryKey: ['branches'], queryFn: listBranches });
  const branches = branchesQuery.data ?? [];

  const [adding, setAdding] = useState(false);
  const [draft, setDraft] = useState({ name: '', city: '', address: '', phone: '', copyCatalogue: true });
  const [editingId, setEditingId] = useState<string | null>(null);
  const [editDraft, setEditDraft] = useState({ name: '', city: '', address: '', phone: '', isActive: true });

  const refresh = () => queryClient.invalidateQueries({ queryKey: ['branches'] });

  const addMutation = useMutation({
    mutationFn: () =>
      createBranch({
        name: draft.name.trim(),
        city: draft.city.trim() || null,
        address: draft.address.trim() || null,
        phone: draft.phone.trim() || null,
        copyCatalogue: draft.copyCatalogue,
      }),
    onSuccess: () => {
      refresh();
      setAdding(false);
      setDraft({ name: '', city: '', address: '', phone: '', copyCatalogue: true });
      succeed('Branch added.');
    },
    onError: fail,
  });

  const updateMutation = useMutation({
    mutationFn: (id: string) =>
      updateBranch(id, {
        name: editDraft.name.trim(),
        city: editDraft.city.trim() || null,
        address: editDraft.address.trim() || null,
        phone: editDraft.phone.trim() || null,
        isActive: editDraft.isActive,
      }),
    onSuccess: () => {
      refresh();
      setEditingId(null);
      succeed('Branch saved.');
    },
    onError: fail,
  });

  const removeMutation = useMutation({
    mutationFn: (id: string) => deleteBranch(id),
    onSuccess: () => {
      refresh();
      succeed('Branch deleted.');
    },
    onError: fail,
  });

  /** Retiring a branch is the answer for one that has history — the server
   *  refuses deleting such a branch anyway. Activating again is free. */
  const toggleMutation = useMutation({
    mutationFn: (b: BranchDto) =>
      updateBranch(b.id, {
        name: b.name,
        city: b.city,
        address: b.address,
        phone: b.phone,
        isActive: !b.isActive,
      }),
    onSuccess: () => {
      refresh();
      succeed('Branch status updated.');
    },
    onError: fail,
  });

  /** Copy the primary's items, parties and ledgers into a branch that ended up
   *  empty — created with the tick off, or before the catalogue existed.
   *  Idempotent server-side, so this is safe to press whenever in doubt. */
  const fillMutation = useMutation({
    mutationFn: (id: string) => fillBranchCatalogue(id),
    onSuccess: (message) => {
      refresh();
      succeed(message);
    },
    onError: fail,
  });

  const toggle = (b: BranchDto) => {
    if (!b.isActive) {      toggleMutation.mutate(b);
      return;
    }
    if (
      window.confirm(
        `Deactivate "${b.name}"? New documents stop being recorded against it — its history stays exactly as it is.`,
      )
    ) {
      toggleMutation.mutate(b);
    }
  };

  const remove = (b: BranchDto) => {
    if (window.confirm(`Delete "${b.name}"? This only works for a branch with no orders, vouchers or warehouses — otherwise deactivate it instead.`)) {
      removeMutation.mutate(b.id);
    }
  };

  function startEdit(b: BranchDto) {
    setAdding(false);
    setEditingId(b.id);
    setEditDraft({ name: b.name, city: b.city ?? '', address: b.address ?? '', phone: b.phone ?? '', isActive: b.isActive });
  }

  return (
    <div className="card" style={{ marginTop: 12 }}>
      <div className="form-head" style={{ marginBottom: 6 }}>
        <div className="form-card-title" style={{ fontSize: 15 }}>Branches</div>
        {!adding && (
          <button className="btn btn-ghost" onClick={() => { setEditingId(null); setAdding(true); }}>
            + Add branch
          </button>
        )}
      </div>

      <Banner banner={banner} onClear={clear} />

      {adding && (
        <div className="grid2" style={{ marginBottom: 4 }}>
          <div className="field">
            <label>Branch name *</label>
            <input className="input" value={draft.name} onChange={(e) => setDraft((d) => ({ ...d, name: e.target.value }))} placeholder="e.g. Baneshwor" />
          </div>
          <div className="field">
            <label>City</label>
            <input className="input" value={draft.city} onChange={(e) => setDraft((d) => ({ ...d, city: e.target.value }))} />
          </div>
          <div className="field">
            <label>Address</label>
            <input className="input" value={draft.address} onChange={(e) => setDraft((d) => ({ ...d, address: e.target.value }))} />
          </div>
          <div className="field">
            <label>Phone</label>
            <input className="input" value={draft.phone} onChange={(e) => setDraft((d) => ({ ...d, phone: e.target.value }))} />
          </div>
          <div className="field" style={{ gridColumn: '1 / -1' }}>
            <label style={{ display: 'flex', gap: 8, alignItems: 'flex-start', cursor: 'pointer', fontWeight: 500 }}>
              <input
                type="checkbox"
                checked={draft.copyCatalogue}
                onChange={(e) => setDraft((d) => ({ ...d, copyCatalogue: e.target.checked }))}
                style={{ marginTop: 3 }}
              />
              <span>
                Copy items, parties and chart of accounts from the primary branch
                <span className="muted" style={{ display: 'block', fontWeight: 400, fontSize: 11.5 }}>
                  Recommended — the new branch starts with a warehouse and a working catalogue instead of an empty book.
                  Untick to start from scratch.
                </span>
              </span>
            </label>
          </div>
          <div style={{ gridColumn: '1 / -1', display: 'flex', gap: 8 }}>
            <button
              className="btn btn-primary"
              disabled={!draft.name.trim() || addMutation.isPending}
              onClick={() => addMutation.mutate()}
            >
              {addMutation.isPending ? <span className="spinner" /> : 'Add branch'}
            </button>
            <button className="btn" onClick={() => setAdding(false)}>Cancel</button>
          </div>
        </div>
      )}

      {branches.map((b) => (
        <div key={b.id} className="payroll-row" style={{ borderTop: '1px solid var(--border-soft)', alignItems: 'flex-start' }}>
          {editingId === b.id ? (
            <div className="grid2" style={{ flex: 1, minWidth: 0, gap: 8 }}>
              <div className="field"><label>Branch name *</label><input className="input" value={editDraft.name} onChange={(e) => setEditDraft((d) => ({ ...d, name: e.target.value }))} /></div>
              <div className="field"><label>City</label><input className="input" value={editDraft.city} onChange={(e) => setEditDraft((d) => ({ ...d, city: e.target.value }))} /></div>
              <div className="field"><label>Phone</label><input className="input" value={editDraft.phone} onChange={(e) => setEditDraft((d) => ({ ...d, phone: e.target.value }))} /></div>
              <div className="field"><label>Address</label><input className="input" value={editDraft.address} onChange={(e) => setEditDraft((d) => ({ ...d, address: e.target.value }))} /></div>
            </div>
          ) : (
            <div style={{ display: 'flex', flexDirection: 'column', gap: 2, minWidth: 0 }}>
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <b>{b.name}</b>
                {b.isPrimary && <span className="badge badge-gold">Primary</span>}
                {!b.isActive && <span className="badge badge-neutral">Inactive</span>}
                {b.city && <span className="muted">{b.city}</span>}
              </div>
              <div className="muted" style={{ fontSize: 11.5 }}>
                {[b.address, b.phone].filter(Boolean).join(' · ') || '—'}
              </div>
            </div>
          )}

          <div style={{ display: 'flex', gap: 6, alignItems: 'center', flexShrink: 0 }}>
            {editingId === b.id ? (
              <>
                <button className="btn btn-primary" disabled={!editDraft.name.trim() || updateMutation.isPending} onClick={() => updateMutation.mutate(b.id)}>
                  {updateMutation.isPending ? <span className="spinner" /> : 'Save'}
                </button>
                <button className="btn" onClick={() => setEditingId(null)}>Cancel</button>
              </>
            ) : (
              <>
                <button className="btn" onClick={() => startEdit(b)}>Edit</button>
                {!b.isPrimary && (
                  <button className="btn" onClick={() => toggle(b)} title={b.isActive ? 'Stop recording new documents against this branch' : 'Bring this branch back into use'}>
                    {b.isActive ? 'Deactivate' : 'Activate'}
                  </button>
                )}
                {!b.isPrimary && (
                  <button className="btn" onClick={() => fillMutation.mutate(b.id)} disabled={fillMutation.isPending}
                    title="Copy the primary branch's items, parties and chart of accounts into this branch (safe to repeat — existing records are skipped)">
                    {fillMutation.isPending ? <span className="spinner" /> : 'Fill from primary'}
                  </button>
                )}
                {!b.isPrimary && (
                  <button className="btn" onClick={() => remove(b)}>Delete</button>
                )}
              </>
            )}
          </div>
        </div>
      ))}

      {branches.length === 0 && !adding && <div className="empty-state">No branches yet.</div>}
      <p className="muted" style={{ fontSize: 11.5, margin: '6px 0 0' }}>
        The primary branch can't be deleted, and a branch with orders or vouchers is deactivated rather than deleted.
        Branch history already recorded stays where it is.
      </p>
    </div>
  );
}

export function CompanyTab() {
  const ctx = useProfileForm();
  const { current, set } = ctx;
  return (
    <>
      <Banner banner={ctx.banner} onClear={ctx.clear} />
      {ctx.isLoading && <div className="page-sub">Loading…</div>}
      {ctx.isError && <div className="error-text">Couldn't load the business configuration.</div>}
      {current && (
        <div className="card">
          <div className="card-head">
            <div className="card-title">Company &amp; Tax</div>
          </div>
          <div className="grid2">
            <div className="field">
              <label>Company Name</label>
              <input className="input" value={current.companyName} onChange={(e) => set('companyName', e.target.value)} />
            </div>
            <div className="field">
              <label>Registered / Legal Name</label>
              <input className="input" value={current.registeredName} onChange={(e) => set('registeredName', e.target.value)} placeholder="e.g. ABC Pvt. Ltd." />
            </div>
            <div className="field">
              <label>Address</label>
              <input className="input" value={current.address ?? ''} onChange={(e) => set('address', e.target.value)} placeholder="e.g. Lakeside-6, Pokhara" />
            </div>
            <div className="field">
              <label>Phone</label>
              <input className="input" value={current.phone ?? ''} onChange={(e) => set('phone', e.target.value)} placeholder="e.g. 9800000000" />
            </div>
            <div className="field">
              <label>Business Type</label>
              <select className="input" value={current.businessType} onChange={(e) => set('businessType', e.target.value as 'Cafe' | 'Trading' | 'Hotel')}>
                <option value="Cafe">Cafe / Restaurant</option>
                <option value="Trading">Trading / Retail</option>
                {IS_HOTEL && <option value="Hotel">Hotel / HMS</option>}
              </select>
            </div>
            <div className="field">
              <label>Tax Registration</label>
              <select className="input" value={current.taxRegistrationType} onChange={(e) => set('taxRegistrationType', e.target.value as 'Vat' | 'Pan')}>
                <option value="Vat">VAT</option>
                <option value="Pan">PAN</option>
              </select>
            </div>
            <div className="field">
              <label>{current.taxRegistrationType === 'Vat' ? 'VAT Registration Number' : 'PAN Number'}</label>
              <input
                className="input"
                value={current.taxRegistrationNumber}
                onChange={(e) => set('taxRegistrationNumber', e.target.value)}
                placeholder={current.taxRegistrationType === 'Vat' ? 'e.g. 304687560' : 'e.g. 301234567'}
              />
            </div>
            <div className="field">
              <label>VAT Rate %</label>
              <input
                type="number"
                className="input"
                value={current.taxRegistrationType === 'Pan' ? 0 : current.vatRatePercent}
                disabled={current.taxRegistrationType === 'Pan'}
                onChange={(e) => set('vatRatePercent', Number(e.target.value))}
              />
            </div>
            <div className="field">
              <label>Product Item Codes</label>
              <select className="input" value={current.autoGenerateItemCode ? 'auto' : 'manual'} onChange={(e) => set('autoGenerateItemCode', e.target.value === 'auto')}>
                <option value="auto">Auto-generate (Group.Serial, e.g. 1.1)</option>
                <option value="manual">Enter manually</option>
              </select>
            </div>
          </div>

          {/* Primary branch lives on this page too: it is the same business, and
              the Address/Phone above ARE the branch address and phone, so only
              the branch name and city are extra. */}
          <div className="payroll-row" style={{ marginTop: 8 }}>
            <div>
              <div className="payroll-title">Business has branches?</div>
              <div className="payroll-desc">Off = single location, no branch details. On = this location is named as the primary branch.</div>
            </div>
            <div className="yn">
              <button type="button" className={`yn-opt${current.hasBranches ? ' on' : ''}`} onClick={() => set('hasBranches', true)}>
                Yes
              </button>
              <button type="button" className={`yn-opt${!current.hasBranches ? ' on' : ''}`} onClick={() => set('hasBranches', false)}>
                No
              </button>
            </div>
          </div>

          {current.hasBranches && (
            <>
              <div className="grid2" style={{ marginTop: 4 }}>
                <div className="field">
                  <label>Primary Branch Name</label>
                  <input className="input" value={current.branchName} onChange={(e) => set('branchName', e.target.value)} />
                </div>
                <div className="field">
                  <label>City</label>
                  <input className="input" value={current.city} onChange={(e) => set('city', e.target.value)} />
                </div>
              </div>
              {/* Every location beyond the primary is managed here — this is
                  also the list the branch switcher will offer. */}
              <BranchesCard />
            </>
          )}

          <div className="payroll-row" style={{ marginTop: 4 }}>
            <div>
              <div className="payroll-title">Allow negative stock at billing?</div>
              <div className="payroll-desc">When disabled, a bill cannot be closed if any item (or any recipe ingredient) would run below zero -- the POS shows a stock-not-available warning.</div>
            </div>
            <div className="yn">
              <button type="button" className={`yn-opt${current.allowNegativeStock ? ' on' : ''}`} onClick={() => set('allowNegativeStock', true)}>
                Yes
              </button>
              <button type="button" className={`yn-opt${!current.allowNegativeStock ? ' on' : ''}`} onClick={() => set('allowNegativeStock', false)}>
                No
              </button>
            </div>
          </div>

          {current.taxRegistrationType === 'Vat' ? (
            <>
              <div className="payroll-row" style={{ marginTop: 4 }}>
                <div>
                  <div className="payroll-title">PAN bills also allowed?</div>
                  <div className="payroll-desc">Operators may also issue PAN (abbreviated) sales invoices in addition to VAT bills at the POS.</div>
                </div>
<div className="yn">
                <button type="button" className={`yn-opt${current.panBillEnabled ? ' on' : ''}`} onClick={() => set('panBillEnabled', true)}>
                  Yes
                </button>
                <button type="button" className={`yn-opt${!current.panBillEnabled ? ' on' : ''}`} onClick={() => set('panBillEnabled', false)}>
                  No
                </button>
              </div>
              </div>
            </>
          ) : (
            <div className="page-sub" style={{ marginTop: 8, marginBottom: 4 }}>
              With PAN registration only PAN bills are issued at the POS and the VAT rate is zero.
            </div>
          )}
          <div className="page-sub" style={{ marginTop: 6 }}>
            Slip header fields are chosen in Utilities → Print Format.
          </div>
          <div style={{ marginTop: 10 }}>
            <SaveButton ctx={ctx} label="Save Company" />
          </div>
        </div>
      )}
    </>
  );
}

export function ModulesTab() {
  const ctx = useProfileForm();
  const { current, set, setModule } = ctx;
  const moduleRows = [
    { key: 'payrollEnabled' as const, title: 'Payroll & Workforce', desc: 'Hides the Workforce module everywhere.' },
    { key: 'tdsEnabled' as const, title: 'TDS (Income Tax)', desc: 'Hides the TDS register and TDS handling.' },
    { key: 'kitchenDisplayEnabled' as const, title: 'Kitchen Display', desc: 'Hides the Kitchen Display page (Ready marking).' },
    { key: 'websiteEnabled' as const, title: 'Website', desc: 'Shows the Website heading in the nav (orders, delivery areas, payments).' },
  ];
  const billingRows = [
    { key: 'billingEnabled' as const, title: 'Sales billing', desc: 'Route orders through the official bill / invoice flow.' },
    { key: 'billPrintingEnabled' as const, title: 'Bill printing', desc: 'Print tax invoices and receipts from POS.' },
  ];
  const row = (m: { key: (typeof moduleRows)[number]['key'] | (typeof billingRows)[number]['key']; title: string; desc: string }) => (
    <div key={m.key} className="payroll-row">
      <div>
        <div className="payroll-title">{m.title}</div>
        <div className="payroll-desc">{m.desc}</div>
      </div>
      <div className="yn">
        <button type="button" className={`yn-opt${current![m.key] ? ' on' : ''}`} onClick={() => setModule(m.key, true)}>
          Yes
        </button>
        <button type="button" className={`yn-opt${!current![m.key] ? ' on' : ''}`} onClick={() => setModule(m.key, false)}>
          No
        </button>
      </div>
    </div>
  );
  return (
    <>
      <Banner banner={ctx.banner} onClear={ctx.clear} />
      {ctx.isLoading && <div className="page-sub">Loading…</div>}
      {ctx.isError && <div className="error-text">Couldn't load the business configuration.</div>}
      {current && (
        <div className="card">
          <div className="card-head">
            <div className="card-title">Modules</div>
          </div>

          {/* Modules on the left, billing on the right: same switches, half the
              height, so the tab fits one screen. */}
          <div className="modules-split">
            <div className="modules-col">
              <div className="modules-col-title">Features</div>
              {moduleRows.map(row)}
            </div>
            <div className="modules-col">
              <div className="modules-col-title">Billing</div>
              {billingRows.map(row)}
              <div className="payroll-row">
                <div>
                  <div className="payroll-title">CBMS / IRD e-billing</div>
                  <div className="payroll-desc">Push every closed VAT/PAN bill and credit note to IRD in real time.</div>
                </div>
                <div className="yn">
                  <button type="button" className={`yn-opt${current.cbmsEnabled ? ' on' : ''}`} onClick={() => set('cbmsEnabled', true)}>
                    Yes
                  </button>
                  <button type="button" className={`yn-opt${!current.cbmsEnabled ? ' on' : ''}`} onClick={() => set('cbmsEnabled', false)}>
                    No
                  </button>
                </div>
              </div>
            </div>
          </div>

          {current.cbmsEnabled && (
            <div className="grid2" style={{ marginTop: 6 }}>
              <div className="field">
                <label>CBMS Seller PAN</label>
                <input className="input" value={current.cbmsSellerPan} onChange={(e) => set('cbmsSellerPan', e.target.value)} placeholder="e.g. 301234567" />
              </div>
              <div className="field">
                <label>CBMS Username</label>
                <input className="input" value={current.cbmsUsername} onChange={(e) => set('cbmsUsername', e.target.value)} placeholder="Taxpayer login user ID" />
              </div>
              <div className="field">
                <label>CBMS Password</label>
                <input
                  type="password"
                  className="input"
                  value={current.cbmsPassword}
                  onChange={(e) => set('cbmsPassword', e.target.value)}
                  placeholder={current.cbmsPasswordConfigured ? 'Blank keeps the saved password' : 'Taxpayer login password'}
                />
              </div>
            </div>
          )}

          {IS_HOTEL && (
            <div style={{ marginTop: 10 }}>
              <div className="modules-col-title">Hotel billing</div>
              <div className="payroll-row">
                <div>
                  <div className="payroll-title">Service charge</div>
                  <div className="payroll-desc">
                    Percent posted onto every guest folio when the bill settles (0 = off). It appears as a line on the bill
                    and in the reports.
                  </div>
                </div>
                <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                  <input
                    type="number"
                    className="input"
                    style={{ width: 90 }}
                    min={0}
                    max={100}
                    step={0.5}
                    value={current.serviceChargePercent ?? 0}
                    onChange={(e) => set('serviceChargePercent', Number(e.target.value))}
                  />
                  <span>%</span>
                </div>
              </div>
              <div className="payroll-row">
                <div>
                  <div className="payroll-title">Minibar check at check-out</div>
                  <div className="payroll-desc">
                    Settling a bill then asks staff to confirm the minibar was checked (the server enforces it too).
                  </div>
                </div>
                <div className="yn">
                  <button type="button" className={`yn-opt${current.minibarCheckRequired ? ' on' : ''}`} onClick={() => set('minibarCheckRequired', true)}>
                    Yes
                  </button>
                  <button type="button" className={`yn-opt${!current.minibarCheckRequired ? ' on' : ''}`} onClick={() => set('minibarCheckRequired', false)}>
                    No
                  </button>
                </div>
              </div>
            </div>
          )}

          <div className="page-sub" style={{ marginTop: 6 }}>
            Modules hide pages app-wide. Bill and receipt paper layout lives in Utilities → Print Format.
          </div>
          <div style={{ marginTop: 10 }}>
            <SaveButton ctx={ctx} label="Save Modules" />
          </div>
        </div>
      )}
    </>
  );
}
