import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '../../auth/AuthContext';
import { createContract, createDepartment, createEmployee, deleteEmployee, listContracts, listDepartments, listEmployees, setEmployeeActive, updateContract, updateEmployee } from '../../api/workforce';
import type { EmployeeContractDto, EmployeeContractType } from '../../api/workforce';
import { createRole, createUser, listRoles } from '../../api/auth-admin';
import { PERMISSION_MODULES, type EmployeeDto, type MaritalStatus } from '../../api/types';
import { Banner, Modal, Switch, useBanner } from '../../components/Shared';
import { BsDatePicker } from '../../components/BsDatePicker';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { formatBsDate } from '../../lib/nepaliDate';
import { useSalaryCalendar } from '../../lib/useSalaryCalendar';

const CONTRACT_TYPES: EmployeeContractType[] = ['Probation', 'Permanent', 'FixedTerm', 'Temporary', 'Intern'];
const CONTRACT_STATUS_BADGE: Record<string, string> = { Active: 'badge-success', Expired: 'badge-neutral', Resigned: 'badge-danger' };
function blankRolePermissions() {
  return PERMISSION_MODULES.map((m) => ({ module: m, canView: false, canCreate: false, canEdit: false, canDelete: false, canApprove: false }));
}

function latestContract(contracts: EmployeeContractDto[], employeeId: string): EmployeeContractDto | null {
  return contracts.filter((c) => c.employeeId === employeeId).sort((a, b) => b.startDate.localeCompare(a.startDate))[0] ?? null;
}

interface FormState {
  fullName: string;
  roleTitle: string;
  departmentId: string;
  phone: string;
  joinDate: string;
  basicSalary: string;
  shiftStart: string;
  shiftEnd: string;
  maritalStatus: MaritalStatus;
  hasContract: boolean;
  contractType: EmployeeContractType;
  contractStart: string;
  contractEnd: string;
  resignationDate: string;
  contractNotes: string;
}
function blank(): FormState {
  const today = todayIso();
  return { fullName: '', roleTitle: '', departmentId: '', phone: '', joinDate: today, basicSalary: '0', shiftStart: '', shiftEnd: '', maritalStatus: 'Single',
    hasContract: true, contractType: 'Permanent', contractStart: today, contractEnd: '', resignationDate: '', contractNotes: '' };
}
function toForm(e: EmployeeDto, c?: EmployeeContractDto): FormState {
  return {
    fullName: e.fullName,
    roleTitle: e.roleTitle ?? '',
    departmentId: e.departmentId ?? '',
    phone: e.phone ?? '',
    joinDate: e.joinDate,
    basicSalary: String(e.basicSalary),
    shiftStart: e.shiftStart ?? '',
    shiftEnd: e.shiftEnd ?? '',
    maritalStatus: e.maritalStatus,
    hasContract: Boolean(c),
    contractType: c?.contractType ?? 'Permanent',
    contractStart: c?.startDate ?? e.joinDate,
    contractEnd: c?.endDate ?? '',
    resignationDate: c?.resignationDate ?? '',
    contractNotes: c?.notes ?? '',
  };
}

type Mode = 'idle' | 'view' | 'create' | 'edit';

interface NameModalProps {
  title: string;
  hint: string;
  busy: boolean;
  onCancel: () => void;
  onSubmit: (name: string) => void;
}
function NameModal({ title, hint, busy, onCancel, onSubmit }: NameModalProps) {
  const [name, setName] = useState('');
  return (
    <Modal title={title} onClose={onCancel} width={360}>
      <div className="stack">
        <div className="muted" style={{ fontSize: 12 }}>
          {hint}
        </div>
        <div className="field" style={{ marginBottom: 10 }}>
          <input className="input" autoFocus value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Cashier" onKeyDown={(e) => { if (e.key === 'Enter' && name.trim()) onSubmit(name.trim()); }} />
        </div>
        <div className="frow">
          <button className="btn btn-ghost" onClick={onCancel}>
            Cancel
          </button>
          <button className="btn btn-primary" style={{ flex: 1 }} disabled={busy || !name.trim()} onClick={() => onSubmit(name.trim())}>
            {busy ? <span className="spinner" /> : 'Create'}
          </button>
        </div>
      </div>
    </Modal>
  );
}

export function EmployeesTab() {
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { banner, fail, succeed, clear } = useBanner();
  const { calendar } = useSalaryCalendar();
  const [mode, setMode] = useState<Mode>('idle');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [form, setForm] = useState<FormState>(blank());
  const [loginFor, setLoginFor] = useState<EmployeeDto | null>(null);
  const [loginForm, setLoginForm] = useState({ username: '', password: '', roleId: '' });
  const [addRoleOpen, setAddRoleOpen] = useState(false);
  const [addDeptOpen, setAddDeptOpen] = useState(false);

  const employeesQuery = useQuery({ queryKey: ['employees'], queryFn: () => listEmployees(false) });
  const contractsQuery = useQuery({ queryKey: ['contracts-all'], queryFn: () => listContracts() });
  const rolesQuery = useQuery({ queryKey: ['roles'], queryFn: listRoles });
  const departmentsQuery = useQuery({ queryKey: ['departments'], queryFn: () => listDepartments(false) });
  const selected = (employeesQuery.data ?? []).find((e) => e.id === selectedId) ?? null;
  const selectedContract = selected ? latestContract(contractsQuery.data ?? [], selected.id) : null;

  const roleNames = useMemo(
    () => Array.from(new Set((rolesQuery.data ?? []).map((r) => r.name).filter((n): n is string => Boolean(n)))).sort(),
    [rolesQuery.data],
  );
  const roleOptions = form.roleTitle && !roleNames.includes(form.roleTitle) ? [form.roleTitle, ...roleNames] : roleNames;

  function backToIdle() {
    setSelectedId(null);
    setMode('idle');
    clear();
  }
  function openCreate() {
    setSelectedId(null);
    setForm(blank());
    setMode('create');
    clear();
  }
  function openView(e: EmployeeDto) {
    setSelectedId(e.id);
    setMode('view');
    clear();
  }
  function openEdit() {
    if (!selected) return;
    setForm(toForm(selected, selectedContract ?? undefined));
    setMode('edit');
  }

  const saveMutation = useMutation({
    mutationFn: async () => {
      if (!form.fullName.trim()) throw new Error('Full name is required.');
      const basicSalary = Number(form.basicSalary) || 0;
      const departmentId = form.departmentId || null;
      let employeeId = selectedId ?? '';
      if (selectedId) {
        await updateEmployee(selectedId, {
          fullName: form.fullName.trim(),
          roleTitle: form.roleTitle.trim() || null,
          phone: form.phone.trim() || null,
          basicSalary,
          shiftStart: form.shiftStart || null,
          shiftEnd: form.shiftEnd || null,
          maritalStatus: form.maritalStatus,
          departmentId,
        });
      } else {
        if (!session?.defaultBranchId) throw new Error('No branch on this session.');
        const created = await createEmployee({
          branchId: session.defaultBranchId,
          fullName: form.fullName.trim(),
          roleTitle: form.roleTitle.trim() || null,
          phone: form.phone.trim() || null,
          joinDate: form.joinDate,
          basicSalary,
          shiftStart: form.shiftStart || null,
          shiftEnd: form.shiftEnd || null,
          maritalStatus: form.maritalStatus,
          departmentId,
        });
        employeeId = created.id;
      }
      if (form.hasContract) {
        if (!form.contractStart) throw new Error('A contract start date is required.');
        const payload = {
          contractType: form.contractType,
          designation: null,
          startDate: form.contractStart,
          endDate: form.contractEnd || null,
          resignationDate: form.resignationDate || null,
          notes: form.contractNotes.trim() || null,
        };
        if (selectedContract) {
          await updateContract(selectedContract.id, payload);
        } else {
          await createContract({ employeeId, ...payload });
        }
      }
      return { employeeId, fullName: form.fullName.trim(), hadContract: form.hasContract };
    },
    onSuccess: (result) => {
      queryClient.invalidateQueries({ queryKey: ['employees'] });
      // The panel's contract comes from the 'contracts-all' query — the old
      // ['contracts'] invalidation never matched it (react-query matches by
      // prefix), so a fresh contract only appeared after a reload (QA BUG-008).
      queryClient.invalidateQueries({ queryKey: ['contracts'] });
      queryClient.invalidateQueries({ queryKey: ['contracts-all'] });
      setSelectedId(result.employeeId);
      setMode('view');
      succeed(result.hadContract ? `${result.fullName} ${selectedId ? 'updated' : 'added'} — contract ${selectedContract ? 'updated' : 'issued'}.` : `${result.fullName} ${selectedId ? 'updated' : 'added'}.`);
    },
    onError: fail,
  });

  const deleteMutation = useMutation({
    mutationFn: () => deleteEmployee(selectedId!),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['employees'] });
      succeed('Employee deleted.');
      backToIdle();
    },
    onError: fail,
  });

  const toggleActiveMutation = useMutation({
    mutationFn: ({ id, isActive }: { id: string; isActive: boolean }) => setEmployeeActive(id, isActive),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['employees'] });
      if (loginFor) queryClient.invalidateQueries({ queryKey: ['users'] });
    },
    onError: fail,
  });

  const enableLoginMutation = useMutation({
    mutationFn: () => {
      if (!loginForm.username.trim() || !loginForm.password || !loginForm.roleId)
        throw new Error('Username, password and role are required.');
      if (!session?.defaultBranchId || !loginFor) throw new Error('No branch on this session.');
      return createUser({
        fullName: loginFor.fullName,
        username: loginForm.username.trim(),
        password: loginForm.password,
        roleId: loginForm.roleId,
        defaultBranchId: session.defaultBranchId,
        email: null,
        employeeId: loginFor.id,
      });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['employees'] });
      queryClient.invalidateQueries({ queryKey: ['users'] });
      succeed(`${loginFor!.fullName} can now log in.`);
      setLoginFor(null);
      setLoginForm({ username: '', password: '', roleId: '' });
    },
    onError: fail,
  });

  const addRoleMutation = useMutation({
    mutationFn: (name: string) => createRole({ name, permissions: blankRolePermissions() }),
    onSuccess: (r) => {
      queryClient.invalidateQueries({ queryKey: ['roles'] });
      setForm((f) => ({ ...f, roleTitle: r.name }));
      setAddRoleOpen(false);
      succeed(`Role '${r.name}' added.`);
    },
    onError: fail,
  });

  const addDeptMutation = useMutation({
    mutationFn: (name: string) => createDepartment(name),
    onSuccess: (d) => {
      queryClient.invalidateQueries({ queryKey: ['departments'] });
      setForm((f) => ({ ...f, departmentId: d.id }));
      setAddDeptOpen(false);
      succeed(`Department '${d.name}' added.`);
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="toolbar">
        <div className="chip">{(employeesQuery.data ?? []).length} Employees</div>
        <button className="btn btn-primary" onClick={openCreate}>
          + New Employee
        </button>
      </div>

      <div className="split compact">
        <div className="list-card compact">
          <table>
            <thead>
              <tr>
                <th style={{ width: 26 }}></th>
                <th>Employee</th>
                <th>Role</th>
                <th>Department</th>
                <th style={{ textAlign: 'right' }}>Basic Salary</th>
                <th>Contract</th>
                <th>Login</th>
                <th>Status</th>
              </tr>
            </thead>
            <tbody>
              {(employeesQuery.data ?? []).map((e) => (
                <tr key={e.id} className={`row-clickable${e.id === selectedId ? ' row-selected' : ''}`} onClick={() => openView(e)}>
                  <td onClick={(ev) => ev.stopPropagation()}>
                    <Switch on={e.isActive} onToggle={() => toggleActiveMutation.mutate({ id: e.id, isActive: !e.isActive })} />
                  </td>
                  <td>
                    <div className="emp">
                      <div className="avatar-sm">{e.fullName.slice(0, 2).toUpperCase()}</div>
                      <div>
                        <div>{e.fullName}</div>
                        <div className="muted" style={{ fontSize: 11 }}>Joined {calendar === 'BS' ? formatBsDate(e.joinDate) : formatDate(e.joinDate)}</div>
                      </div>
                    </div>
                  </td>
                  <td>{e.roleTitle ?? '—'}</td>
                  <td>{e.departmentName ?? '—'}</td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    {formatRs(e.basicSalary)}
                  </td>
                  <td>
                    {(() => { const c = latestContract(contractsQuery.data ?? [], e.id); return c ? (<><div style={{ fontSize: 12 }}>{c.contractType}</div><span className={`badge ${CONTRACT_STATUS_BADGE[c.status]}`}>{c.status}</span></>) : <span className="muted">—</span>; })()}
                  </td>
                  <td>
                    {e.linkedUsername ? (
                      <span className="muted">@{e.linkedUsername}</span>
                    ) : (
                      <button className="btn btn-ghost" style={{ padding: '3px 10px', fontSize: 11 }} onClick={(ev) => { ev.stopPropagation(); setLoginFor(e); }}>
                        Enable Login
                      </button>
                    )}
                  </td>
                  <td>
                    <span className={`badge ${e.isActive ? 'badge-success' : 'badge-neutral'}`}>{e.isActive ? 'Active' : 'Inactive'}</span>
                  </td>
                </tr>
              ))}
              {(employeesQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={7} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No employees yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          {mode === 'idle' && (
            <div className="empty-state" style={{ minHeight: 220 }}>
              <div style={{ fontSize: 14, fontWeight: 600, color: 'var(--text)' }}>Employee details</div>
              <div className="muted" style={{ maxWidth: 260 }}>Select an employee to view their record, or start a new one.</div>
              <button className="btn btn-ghost" onClick={openCreate}>
                + New Employee
              </button>
            </div>
          )}

          {mode === 'view' && selected && (
            <>
              <div className="form-head">
                <div className="form-card-title">Employee Details</div>
                <button className="close-x" onClick={backToIdle}>✕</button>
              </div>
              <div className="emp" style={{ marginBottom: 10 }}>
                <div className="avatar" style={{ width: 42, height: 42, fontSize: 14 }}>{selected.fullName.slice(0, 2).toUpperCase()}</div>
                <div>
                  <div style={{ fontSize: 15, fontWeight: 600, color: 'var(--text)' }}>{selected.fullName}</div>
                  <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
                    <span className={`badge ${selected.isActive ? 'badge-success' : 'badge-neutral'}`}>{selected.isActive ? 'Active' : 'Inactive'}</span>
                    {selected.roleTitle && <span className="badge badge-neutral">{selected.roleTitle}</span>}
                    {selected.departmentName && <span className="badge badge-gold">{selected.departmentName}</span>}
                  </div>
                </div>
              </div>
              <div className="frow">
                <div className="field">
                  <label>Phone</label>
                  <div className="view-value">{selected.phone || '—'}</div>
                </div>
                <div className="field">
                  <label>Joined</label>
                  <div className="view-value">{calendar === 'BS' ? formatBsDate(selected.joinDate) : formatDate(selected.joinDate)}</div>
                </div>
              </div>
              <div className="frow">
                <div className="field">
                  <label>Basic Salary</label>
                  <div className="view-value">{formatRs(selected.basicSalary)}</div>
                </div>
                <div className="field">
                  <label>Marital Status</label>
                  <div className="view-value">{selected.maritalStatus}</div>
                </div>
              </div>
              {(selected.shiftStart || selected.shiftEnd) && (
                <div className="field">
                  <label>Default Shift Window</label>
                  <div className="view-value">{selected.shiftStart && selected.shiftEnd ? `${selected.shiftStart.slice(0, 5)}–${selected.shiftEnd.slice(0, 5)}` : selected.shiftStart || selected.shiftEnd}</div>
                </div>
              )}
              <div className="field">
                <label>Login</label>
                <div className="view-value">
                  {selected.linkedUsername ? (
                    <span>@{selected.linkedUsername}</span>
                  ) : (
                    <span className="muted">No login yet</span>
                  )}
                </div>
              </div>
              <div className="field" style={{ marginBottom: 0 }}>
                <label>Contract</label>
                {selectedContract ? (
                  <div className="form-card compact" style={{ padding: '8px 10px' }}>
                    <div className="field-row" style={{ justifyContent: 'space-between' }}>
                      <div style={{ fontSize: 13, color: 'var(--text)' }}>{selectedContract.contractType}</div>
                      <span className={`badge ${CONTRACT_STATUS_BADGE[selectedContract.status]}`}>{selectedContract.status}</span>
                    </div>
                    <div className="muted" style={{ fontSize: 11.5, marginTop: 2 }}>
                      {calendar === 'BS' ? formatBsDate(selectedContract.startDate) : formatDate(selectedContract.startDate)}
                      {selectedContract.endDate ? ` → ${calendar === 'BS' ? formatBsDate(selectedContract.endDate) : formatDate(selectedContract.endDate)}` : ' · ongoing'}
                      {selectedContract.resignationDate ? ` · resigned ${calendar === 'BS' ? formatBsDate(selectedContract.resignationDate) : formatDate(selectedContract.resignationDate)}` : ''}
                    </div>
                  </div>
                ) : (
                  <div className="muted" style={{ fontSize: 12.5 }}>No contract on record.</div>
                )}
              </div>
              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} onClick={openEdit}>
                  Edit Employee
                </button>
              </div>
            </>
          )}

          {(mode === 'create' || mode === 'edit') && (
            <>
              <div className="form-head">
                <div className="form-card-title">{mode === 'edit' ? 'Edit Employee' : 'New Employee'}</div>
                <button className="close-x" onClick={mode === 'edit' && selected ? () => openView(selected) : backToIdle}>✕</button>
              </div>
              <div className="field">
                <label>Full Name</label>
                <input className="input" value={form.fullName} onChange={(e) => setForm((f) => ({ ...f, fullName: e.target.value }))} />
              </div>
              <div className="frow">
                <div className="field">
                  <label>Role</label>
                  <div className="field-row" style={{ gap: 6 }}>
                    <select
                      className="input"
                      style={{ flex: 1, minWidth: 0 }}
                      value={form.roleTitle}
                      onChange={(e) => setForm((f) => ({ ...f, roleTitle: e.target.value }))}
                    >
                      <option value="">No role</option>
                      {roleOptions.map((r) => (
                        <option key={r} value={r}>
                          {r}
                        </option>
                      ))}
                    </select>
                    <button className="btn btn-ghost" style={{ padding: '0 10px', height: 38, flex: 'none' }} title="Add a new role" onClick={() => setAddRoleOpen(true)}>
                      +
                    </button>
                  </div>
                </div>
                <div className="field">
                  <label>Department</label>
                  <div className="field-row" style={{ gap: 6 }}>
                    <select
                      className="input"
                      style={{ flex: 1, minWidth: 0 }}
                      value={form.departmentId}
                      onChange={(e) => setForm((f) => ({ ...f, departmentId: e.target.value }))}
                    >
                      <option value="">None</option>
                      {(departmentsQuery.data ?? []).map((d) => (
                        <option key={d.id} value={d.id}>
                          {d.name}
                        </option>
                      ))}
                    </select>
                    <button className="btn btn-ghost" style={{ padding: '0 10px', height: 38, flex: 'none' }} title="Add a new department" onClick={() => setAddDeptOpen(true)}>
                      +
                    </button>
                  </div>
                </div>
              </div>
              {mode === 'create' && (
                <div className="field">
                  <label>Join Date</label>
                  {calendar === 'BS' ? (
                    <BsDatePicker value={form.joinDate} onChange={(v) => setForm((f) => ({ ...f, joinDate: v }))} className="mini-input" style={{ width: 180 }} />
                  ) : (
                    <input className="input" type="date" value={form.joinDate} onChange={(e) => setForm((f) => ({ ...f, joinDate: e.target.value }))} />
                  )}
                </div>
              )}
              <div className="frow">
                <div className="field">
                  <label>Phone</label>
                  <input className="input" value={form.phone} onChange={(e) => setForm((f) => ({ ...f, phone: e.target.value }))} />
                </div>
                <div className="field">
                  <label>Marital Status</label>
                  <select className="input" value={form.maritalStatus} onChange={(e) => setForm((f) => ({ ...f, maritalStatus: e.target.value as MaritalStatus }))}>
                    <option value="Single">Single</option>
                    <option value="Couple">Couple</option>
                  </select>
                </div>
              </div>
              <div className="frow">
                <div className="field">
                  <label>Basic Salary</label>
                  <input className="input" type="number" step="0.01" value={form.basicSalary} onChange={(e) => setForm((f) => ({ ...f, basicSalary: e.target.value }))} />
                </div>
                <div className="field">
                  <label>Shift Window</label>
                  <div className="field-row" style={{ gap: 6 }}>
                    <input className="input" type="time" value={form.shiftStart} onChange={(e) => setForm((f) => ({ ...f, shiftStart: e.target.value }))} style={{ flex: 1, minWidth: 0 }} />
                    <span className="muted">–</span>
                    <input className="input" type="time" value={form.shiftEnd} onChange={(e) => setForm((f) => ({ ...f, shiftEnd: e.target.value }))} style={{ flex: 1, minWidth: 0 }} />
                  </div>
                </div>
              </div>
              <div style={{ borderTop: '1px solid var(--border-soft)', paddingTop: 10, display: 'flex', flexDirection: 'column', gap: 8 }}>
                <label className="mini-label" style={{ display: 'inline-flex', alignItems: 'center', gap: 6, cursor: 'pointer' }}>
                  <input type="checkbox" checked={form.hasContract} onChange={(e) => setForm((f) => ({ ...f, hasContract: e.target.checked }))} />
                  {mode === 'edit' ? 'Maintain an employment contract for this employee' : 'Issue employment contract on joining'}
                </label>
                {form.hasContract && (
                  <>
                    <div className="frow">
                      <div className="field">
                        <label>Contract Type</label>
                        <select className="input" value={form.contractType} onChange={(e) => setForm((f) => ({ ...f, contractType: e.target.value as EmployeeContractType }))}>
                          {CONTRACT_TYPES.map((t) => (
                            <option key={t} value={t}>{t}</option>
                          ))}
                        </select>
                      </div>
                      <div className="field">
                        <label>Contract Start</label>
                        {calendar === 'BS' ? (
                          <BsDatePicker value={form.contractStart} onChange={(v) => setForm((f) => ({ ...f, contractStart: v }))} />
                        ) : (
                          <input className="input" type="date" value={form.contractStart} onChange={(e) => setForm((f) => ({ ...f, contractStart: e.target.value }))} />
                        )}
                      </div>
                    </div>
                    <div className="frow">
                      <div className="field">
                        <label>End Date</label>
                        {calendar === 'BS' ? (
                          <BsDatePicker value={form.contractEnd} onChange={(v) => setForm((f) => ({ ...f, contractEnd: v }))} />
                        ) : (
                          <input className="input" type="date" value={form.contractEnd} onChange={(e) => setForm((f) => ({ ...f, contractEnd: e.target.value }))} />
                        )}
                      </div>
                      <div className="field">
                        <label>Resignation Date</label>
                        {calendar === 'BS' ? (
                          <BsDatePicker value={form.resignationDate} onChange={(v) => setForm((f) => ({ ...f, resignationDate: v }))} />
                        ) : (
                          <input className="input" type="date" value={form.resignationDate} onChange={(e) => setForm((f) => ({ ...f, resignationDate: e.target.value }))} />
                        )}
                      </div>
                    </div>
                    <div className="field">
                      <label>Notes</label>
                      <input className="input" value={form.contractNotes} onChange={(e) => setForm((f) => ({ ...f, contractNotes: e.target.value }))} />
                    </div>
                  </>
                )}
              </div>
              <div className="form-foot">
                <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveMutation.isPending} onClick={() => saveMutation.mutate()}>
                  {saveMutation.isPending ? <span className="spinner" /> : mode === 'edit' ? 'Save Changes' : 'Add Employee'}
                </button>
                {mode === 'edit' && selected && (
                  <button
                    className="btn btn-danger"
                    onClick={() => {
                      if (window.confirm(`Delete "${form.fullName}"? This only works if they have no attendance/leave/advance/payroll history.`)) deleteMutation.mutate();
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

      {loginFor && (
        <Modal title={`Enable login — ${loginFor.fullName}`} onClose={() => setLoginFor(null)} width={420}>
          <div className="stack">
            <div className="muted" style={{ fontSize: 12 }}>
              Creates a user account linked to this employee. Deactivating the employee also locks the login.
            </div>
            <div className="field">
              <label>Username</label>
              <input className="input" value={loginForm.username} onChange={(e) => setLoginForm((f) => ({ ...f, username: e.target.value }))} />
            </div>
            <div className="field">
              <label>Password</label>
              <input className="input" type="password" value={loginForm.password} onChange={(e) => setLoginForm((f) => ({ ...f, password: e.target.value }))} />
            </div>
            <div className="field">
              <label>Role</label>
              <select className="input" value={loginForm.roleId} onChange={(e) => setLoginForm((f) => ({ ...f, roleId: e.target.value }))}>
                <option value="">Select…</option>
                {(rolesQuery.data ?? []).map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.name}
                  </option>
                ))}
              </select>
            </div>
            <div className="frow">
              <button className="btn btn-ghost" onClick={() => setLoginFor(null)}>
                Cancel
              </button>
              <button className="btn btn-primary" style={{ flex: 1 }} disabled={enableLoginMutation.isPending} onClick={() => enableLoginMutation.mutate()}>
                {enableLoginMutation.isPending ? <span className="spinner" /> : 'Create Login'}
              </button>
            </div>
          </div>
        </Modal>
      )}

      {addRoleOpen && (
        <NameModal
          title="New Role"
          hint="Adds a role to Access Control. It becomes available in every role dropdown (employee profile, login creation)."
          busy={addRoleMutation.isPending}
          onCancel={() => setAddRoleOpen(false)}
          onSubmit={(name) => addRoleMutation.mutate(name)}
        />
      )}

      {addDeptOpen && (
        <NameModal
          title="New Department"
          hint="Adds an HR department (Kitchen, Service, Bar, Accounts…). Available in the employee form's department dropdown."
          busy={addDeptMutation.isPending}
          onCancel={() => setAddDeptOpen(false)}
          onSubmit={(name) => addDeptMutation.mutate(name)}
        />
      )}
    </>
  );
}