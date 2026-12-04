import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  applySalaryComponentToAll,
  createSalaryComponent,
  deleteSalaryComponent,
  getEmployeeSalaryStructure,
  getPayrollSettings,
  listEmployeeSalaryStructures,
  listSalaryComponents,
  saveEmployeeSalaryStructure,
  updatePayrollSettings,
  updateSalaryComponent,
} from '../../api/workforce';
import type { PayrollSettingsDto, SalaryComponentDto } from '../../api/types';
import { Banner, Switch, useBanner } from '../../components/Shared';
import { formatRs } from '../../lib/format';

interface ComponentForm {
  name: string;
  componentType: 'Earning' | 'Deduction';
  isPercent: boolean;
  value: string;
  isActive: boolean;
}
function blankComponent(): ComponentForm {
  return { name: '', componentType: 'Earning', isPercent: false, value: '0', isActive: true };
}
function componentToForm(c: SalaryComponentDto): ComponentForm {
  return { name: c.name, componentType: c.componentType, isPercent: c.isPercent, value: String(c.value), isActive: c.isActive };
}

interface Row {
  componentId: string;
  componentName: string;
  componentType: 'Earning' | 'Deduction';
  isPercent: boolean;
  value: string;
}

export function SalaryStructureTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [componentFormOpen, setComponentFormOpen] = useState(false);
  const [componentId, setComponentId] = useState<string | null>(null);
  const [componentForm, setComponentForm] = useState<ComponentForm>(blankComponent());

  const [expandedId, setExpandedId] = useState<string | null>(null);
  const [rows, setRows] = useState<Row[]>([]);
  const [addComponentId, setAddComponentId] = useState('');
  const [applyComponentId, setApplyComponentId] = useState('');
  const [applyValue, setApplyValue] = useState('10');
  const [settingsForm, setSettingsForm] = useState<PayrollSettingsDto | null>(null);

  const componentsQuery = useQuery({ queryKey: ['salary-components'], queryFn: listSalaryComponents });
  const allStructuresQuery = useQuery({ queryKey: ['salary-structure-all'], queryFn: listEmployeeSalaryStructures });
  const settingsQuery = useQuery({ queryKey: ['payroll-settings'], queryFn: getPayrollSettings });
  const expandedStructureQuery = useQuery({
    queryKey: ['salary-structure-detail', expandedId],
    queryFn: () => getEmployeeSalaryStructure(expandedId!),
    enabled: !!expandedId,
  });

  useEffect(() => {
    if (settingsQuery.data && !settingsForm) setSettingsForm(settingsQuery.data);
  }, [settingsQuery.data]); // eslint-disable-line react-hooks/exhaustive-deps

  const selectedComponent = (componentsQuery.data ?? []).find((c) => c.id === componentId) ?? null;
  useEffect(() => {
    if (componentFormOpen && selectedComponent) setComponentForm(componentToForm(selectedComponent));
  }, [componentId, componentFormOpen]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (expandedStructureQuery.data) {
      setRows(
        expandedStructureQuery.data.components.map((c) => ({
          componentId: c.componentId,
          componentName: c.componentName,
          componentType: c.componentType,
          isPercent: c.isPercent,
          value: String(c.value),
        })),
      );
    } else {
      setRows([]);
    }
  }, [expandedStructureQuery.data]); // eslint-disable-line react-hooks/exhaustive-deps

  const expandedEmployee = (allStructuresQuery.data ?? []).find((s) => s.employeeId === expandedId) ?? null;

  function openNewComponent() {
    setComponentId(null);
    setComponentForm(blankComponent());
    setComponentFormOpen(true);
    clear();
  }
  function openEditComponent(id: string) {
    setComponentId(id);
    setComponentFormOpen(true);
    clear();
  }
  function closeComponentForm() {
    setComponentFormOpen(false);
    setComponentId(null);
  }

  const saveComponentMutation = useMutation({
    mutationFn: async () => {
      if (!componentForm.name.trim()) throw new Error('Component name is required.');
      const value = Number(componentForm.value);
      if (!Number.isFinite(value) || value < 0) throw new Error('Enter a valid value.');
      if (componentForm.isPercent && value > 100) throw new Error("A percentage can't exceed 100.");
      const payload = {
        name: componentForm.name.trim(),
        componentType: componentForm.componentType,
        isPercent: componentForm.isPercent,
        value,
        isActive: componentForm.isActive,
      };
      return componentId ? updateSalaryComponent(componentId, payload) : createSalaryComponent(payload);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['salary-components'] });
      succeed(componentId ? 'Component updated.' : 'Component added.');
      closeComponentForm();
    },
    onError: fail,
  });

  const deleteComponentMutation = useMutation({
    mutationFn: () => deleteSalaryComponent(componentId!),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['salary-components'] });
      succeed('Component deleted.');
      closeComponentForm();
    },
    onError: fail,
  });

  const saveStructureMutation = useMutation({
    mutationFn: () => {
      if (!expandedId) throw new Error('No employee selected.');
      const items = rows.map((r) => ({ componentId: r.componentId, value: Number(r.value) || 0 }));
      return saveEmployeeSalaryStructure(expandedId, items);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['salary-structure-all'] });
      queryClient.invalidateQueries({ queryKey: ['salary-structure-detail'] });
      succeed('Salary structure saved.');
    },
    onError: fail,
  });

  const applyAllMutation = useMutation({
    mutationFn: () => {
      if (!applyComponentId) throw new Error('Pick a component first.');
      const value = Number(applyValue);
      if (!Number.isFinite(value) || value < 0) throw new Error('Enter a valid value.');
      return applySalaryComponentToAll({ salaryComponentId: applyComponentId, value });
    },
    onSuccess: (count) => {
      queryClient.invalidateQueries({ queryKey: ['salary-structure-all'] });
      queryClient.invalidateQueries({ queryKey: ['salary-structure-detail'] });
      succeed(`Component applied to ${count} employee(s).`);
    },
    onError: fail,
  });

  const saveSettingsMutation = useMutation({
    mutationFn: () => {
      if (!settingsForm) throw new Error('Settings not loaded yet.');
      if (settingsForm.overtimeMultiplier <= 0) throw new Error('Overtime multiplier must be > 0.');
      if (settingsForm.pfEmployeePercent < 0 || settingsForm.pfEmployerPercent < 0) throw new Error('PF percentages can\'t be negative.');
      if (settingsForm.ssfEmployeePercent < 0 || settingsForm.ssfEmployerPercent < 0) throw new Error('SSF percentages can\'t be negative.');
      if (settingsForm.festivalBonusPercent < 0) throw new Error('Festival bonus percentage can\'t be negative.');
      return updatePayrollSettings(settingsForm);
    },
    onSuccess: (saved) => {
      queryClient.invalidateQueries({ queryKey: ['payroll-settings'] });
      setSettingsForm(saved);
      succeed('Payroll settings saved.');
    },
    onError: fail,
  });

  const basicSalary = expandedEmployee?.basicSalary ?? 0;
  const earningsTotal = rows
    .filter((r) => r.componentType === 'Earning')
    .reduce((sum, r) => sum + (r.isPercent ? (basicSalary * (Number(r.value) || 0)) / 100 : Number(r.value) || 0), 0);
  const deductionsTotal = rows
    .filter((r) => r.componentType === 'Deduction')
    .reduce((sum, r) => sum + (r.isPercent ? (basicSalary * (Number(r.value) || 0)) / 100 : Number(r.value) || 0), 0);
  const netPreview = basicSalary + earningsTotal - deductionsTotal;

  const availableForAdd = (componentsQuery.data ?? []).filter((c) => c.isActive && !rows.some((r) => r.componentId === c.id));

  return (
    <div className="sal-compact">
      <Banner banner={banner} onClear={clear} />

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 16, alignItems: 'start' }}>
        <div className="card">
        <div className="card-head">
          <div className="card-title">Salary Components</div>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
            <span className="chip">{(componentsQuery.data ?? []).length} components</span>
            {!componentFormOpen ? (
              <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 12 }} onClick={openNewComponent}>
                + Add Component
              </button>
            ) : (
              <button className="btn btn-ghost" style={{ padding: '6px 10px', fontSize: 12 }} onClick={closeComponentForm}>
                Close
              </button>
            )}
          </div>
        </div>

        {componentFormOpen && (
          <div className="form-card compact" style={{ border: 'none', padding: '14px 0', boxShadow: 'none' }}>
            <div className="frow">
              <div className="field">
                <label>Name</label>
                <input className="input" value={componentForm.name} onChange={(e) => setComponentForm((f) => ({ ...f, name: e.target.value }))} placeholder="e.g. House Rent Allowance" />
              </div>
              <div className="frow" style={{ margin: 0 }}>
                <div className="field">
                  <label>Type</label>
                  <select
                    className="input"
                    value={componentForm.componentType}
                    onChange={(e) => setComponentForm((f) => ({ ...f, componentType: e.target.value as ComponentForm['componentType'] }))}
                  >
                    <option value="Earning">Earning</option>
                    <option value="Deduction">Deduction</option>
                  </select>
                </div>
                <div className="field">
                  <label>Mode</label>
                  <select className="input" value={componentForm.isPercent ? 'percent' : 'fixed'} onChange={(e) => setComponentForm((f) => ({ ...f, isPercent: e.target.value === 'percent' }))}>
                    <option value="fixed">Fixed amount</option>
                    <option value="percent">% of basic salary</option>
                  </select>
                </div>
              </div>
            </div>
            <div className="frow">
              <div className="field">
                <label>{componentForm.isPercent ? 'Percent' : 'Amount'}</label>
                <input className="input" type="number" step="0.01" value={componentForm.value} onChange={(e) => setComponentForm((f) => ({ ...f, value: e.target.value }))} />
              </div>
              <div className="field" style={{ display: 'flex', flexDirection: 'column', justifyContent: 'flex-end', paddingBottom: 4 }}>
                <label>Active</label>
                <Switch on={componentForm.isActive} onToggle={() => setComponentForm((f) => ({ ...f, isActive: !f.isActive }))} />
              </div>
            </div>
            <div className="form-foot" style={{ padding: 0 }}>
              <button className="btn btn-primary" style={{ flex: 1, justifyContent: 'center' }} disabled={saveComponentMutation.isPending} onClick={() => saveComponentMutation.mutate()}>
                {saveComponentMutation.isPending ? <span className="spinner" /> : componentId ? 'Save Component' : 'Add Component'}
              </button>
              {componentId && (
                <button
                  className="btn btn-danger"
                  onClick={() => {
                    if (window.confirm('Delete this component?')) deleteComponentMutation.mutate();
                  }}
                >
                  Delete
                </button>
              )}
            </div>
          </div>
        )}

        <div className="list-card compact" style={{ padding: '0 0 6px', border: 'none', background: 'none', maxHeight: 150, overflow: 'auto' }}>
          <table>
            <thead>
              <tr>
                <th>Name</th>
                <th>Type</th>
                <th>Mode</th>
                <th style={{ textAlign: 'right' }}>Value</th>
                <th>Active</th>
              </tr>
            </thead>
            <tbody>
              {(componentsQuery.data ?? []).map((c) => (
                <tr key={c.id} className={`row-clickable${c.id === componentId ? ' row-selected' : ''}`} onClick={() => openEditComponent(c.id)}>
                  <td style={{ color: 'var(--text)' }}>{c.name}</td>
                  <td>
                    <span className={`badge ${c.componentType === 'Earning' ? 'badge-success' : 'badge-danger'}`}>{c.componentType}</span>
                  </td>
                  <td className="muted">{c.isPercent ? '% of basic' : 'Fixed amount'}</td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    {c.isPercent ? `${String(c.value)}%` : formatRs(c.value)}
                  </td>
                  <td>
                    <span className={`badge ${c.isActive ? 'badge-success' : 'badge-neutral'}`}>{c.isActive ? 'Active' : 'Inactive'}</span>
                  </td>
                </tr>
              ))}
              {(componentsQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 18 }}>
                    No components yet — click “+ Add Component”.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <div className="card-title">Payroll Settings</div>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
            <span className="chip">one-time setup</span>
          </div>
        </div>
        <div className="page-sub" style={{ marginBottom: 8 }}>
          Statutory rates applied to every payroll run — define the value once and save.
        </div>
        {settingsForm && (
          <div className="stack sal-settings">
            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Salary Calendar</div>
                <div className="util-sub">Which calendar salary periods are run in — this switches every payroll month & payslip to that calendar's month names</div>
              </div>
              <select
                className="input"
                style={{ width: 150 }}
                value={settingsForm.calendarType}
                onChange={(e) => setSettingsForm((f) => f && ({ ...f, calendarType: e.target.value as 'AD' | 'BS' }))}
              >
                <option value="AD">AD (English)</option>
                <option value="BS">BS (Bikram Sambat)</option>
              </select>
            </div>

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Overtime (OT)</div>
                <div className="util-sub">Paid over monthly basic per configured multiplier</div>
              </div>
              <Switch on={settingsForm.overtimeEnabled} onToggle={() => setSettingsForm((f) => f && { ...f, overtimeEnabled: !f.overtimeEnabled })} />
            </div>
            {settingsForm.overtimeEnabled && (
              <div className="field-row">
                <label className="muted" style={{ fontSize: 11, minWidth: 90 }}>
                  Multiplier
                </label>
                <input
                  className="input mini-input"
                  style={{ width: 80 }}
                  type="number"
                  step="0.05"
                  value={settingsForm.overtimeMultiplier}
                  onChange={(e) => setSettingsForm((f) => f && { ...f, overtimeMultiplier: Number(e.target.value) })}
                />
                <span className="muted" style={{ fontSize: 11 }}>
                  × basic
                </span>
              </div>
            )}

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Provident Fund (PF)</div>
                <div className="util-sub">% of basic — employee share & employer share</div>
              </div>
              <Switch on={settingsForm.pfEnabled} onToggle={() => setSettingsForm((f) => f && { ...f, pfEnabled: !f.pfEnabled })} />
            </div>
            {settingsForm.pfEnabled && (
              <div className="frow" style={{ margin: 0 }}>
                <div className="field">
                  <label>Employee %</label>
                  <input
                    className="input"
                    type="number"
                    step="0.5"
                    min="0"
                    value={settingsForm.pfEmployeePercent}
                    onChange={(e) => setSettingsForm((f) => f && { ...f, pfEmployeePercent: Number(e.target.value) })}
                  />
                </div>
                <div className="field">
                  <label>Employer %</label>
                  <input
                    className="input"
                    type="number"
                    step="0.5"
                    min="0"
                    value={settingsForm.pfEmployerPercent}
                    onChange={(e) => setSettingsForm((f) => f && { ...f, pfEmployerPercent: Number(e.target.value) })}
                  />
                </div>
              </div>
            )}

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Social Security Fund (SSF)</div>
                <div className="util-sub">% of basic — employee share & employer share</div>
              </div>
              <Switch on={settingsForm.ssfEnabled} onToggle={() => setSettingsForm((f) => f && { ...f, ssfEnabled: !f.ssfEnabled })} />
            </div>
            {settingsForm.ssfEnabled && (
              <div className="frow" style={{ margin: 0 }}>
                <div className="field">
                  <label>Employee %</label>
                  <input
                    className="input"
                    type="number"
                    step="0.5"
                    min="0"
                    value={settingsForm.ssfEmployeePercent}
                    onChange={(e) => setSettingsForm((f) => f && { ...f, ssfEmployeePercent: Number(e.target.value) })}
                  />
                </div>
                <div className="field">
                  <label>Employer %</label>
                  <input
                    className="input"
                    type="number"
                    step="0.5"
                    min="0"
                    value={settingsForm.ssfEmployerPercent}
                    onChange={(e) => setSettingsForm((f) => f && { ...f, ssfEmployerPercent: Number(e.target.value) })}
                  />
                </div>
              </div>
            )}

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">TDS (Income Tax)</div>
                <div className="util-sub">Deducted per your income-tax slabs (set separately)</div>
              </div>
              <Switch on={settingsForm.tdsEnabled} onToggle={() => setSettingsForm((f) => f && { ...f, tdsEnabled: !f.tdsEnabled })} />
            </div>

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Festival Bonus</div>
                <div className="util-sub">One-time bonus run — % of basic salary</div>
              </div>
              <Switch on={settingsForm.festivalBonusEnabled} onToggle={() => setSettingsForm((f) => f && { ...f, festivalBonusEnabled: !f.festivalBonusEnabled })} />
            </div>
            {settingsForm.festivalBonusEnabled && (
              <div className="field-row">
                <label className="muted" style={{ fontSize: 11, minWidth: 90 }}>
                  Rate
                </label>
                <input
                  className="input mini-input"
                  style={{ width: 80 }}
                  type="number"
                  step="5"
                  min="0"
                  value={settingsForm.festivalBonusPercent}
                  onChange={(e) => setSettingsForm((f) => f && { ...f, festivalBonusPercent: Number(e.target.value) })}
                />
                <span className="muted" style={{ fontSize: 11 }}>
                  % of basic (100% = one month's basic)
                </span>
              </div>
            )}

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Staff Credit Deduction</div>
                <div className="util-sub">Recovers outstanding staff-credit sales from the employee's pay</div>
              </div>
              <Switch on={settingsForm.staffCreditDeductionEnabled} onToggle={() => setSettingsForm((f) => f && { ...f, staffCreditDeductionEnabled: !f.staffCreditDeductionEnabled })} />
            </div>

            <div className="util-row" style={{ alignItems: 'flex-start' }}>
              <div>
                <div className="util-name">Late Grace Period</div>
                <div className="util-sub">Minutes of lateness allowed per day without a deduction — beyond this, pay is deducted minute-wise.</div>
              </div>
              <input
                className="input mini-input"
                style={{ width: 76, textAlign: 'right' }}
                type="number"
                min="0"
                step="1"
                value={settingsForm.lateGraceMinutes}
                onChange={(e) => setSettingsForm((f) => f && { ...f, lateGraceMinutes: Math.max(0, Number(e.target.value)) })}
              />
            </div>

            <button className="btn btn-primary btn-block" disabled={saveSettingsMutation.isPending} onClick={() => saveSettingsMutation.mutate()}>
              {saveSettingsMutation.isPending ? <span className="spinner" /> : 'Save Settings'}
            </button>
          </div>
        )}
      </div>
      </div>

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head" style={{ gap: 8, flexWrap: 'wrap' }}>
          <div className="card-title">Employee Structures</div>
          <div className="field-row" style={{ flex: 1, justifyContent: 'flex-end', flexWrap: 'wrap' }}>
            <select className="input mini-input" style={{ width: 190 }} value={applyComponentId} onChange={(e) => setApplyComponentId(e.target.value)} disabled={applyAllMutation.isPending}>
              <option value="">Apply to all…</option>
              {(componentsQuery.data ?? []).filter((c) => c.isActive).map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
            <input className="input mini-input" style={{ width: 70 }} type="number" step="0.01" value={applyValue} onChange={(e) => setApplyValue(e.target.value)} />
            <button className="btn btn-ghost" style={{ padding: '6px 10px', fontSize: 12 }} disabled={applyAllMutation.isPending || !applyComponentId} onClick={() => applyAllMutation.mutate()}>
              {applyAllMutation.isPending ? <span className="spinner" /> : 'Apply to All'}
            </button>
          </div>
        </div>

        <div className="list-card compact" style={{ padding: '0 0 6px', border: 'none', background: 'none', maxHeight: 340, overflow: 'auto' }}>
          <table>
            <thead>
              <tr>
                <th>Employee</th>
                <th>Components</th>
                <th style={{ textAlign: 'right' }}>Net</th>
              </tr>
            </thead>
            <tbody>
              {(allStructuresQuery.data ?? []).map((s) => {
                const isExpanded = s.employeeId === expandedId;
                return (
                  <FragmentRow key={s.employeeId}>
                    <tr className={`row-clickable${isExpanded ? ' row-selected' : ''}`} onClick={() => setExpandedId(isExpanded ? null : s.employeeId)}>
                      <td>
                        <div className="emp">
                          <div className="avatar-sm">{s.employeeName.slice(0, 2).toUpperCase()}</div>
                          <div>
                            <div style={{ color: 'var(--text)' }}>{s.employeeName}</div>
                            <div className="muted" style={{ fontSize: 11 }}>
                              basic {formatRs(s.basicSalary)}
                            </div>
                          </div>
                        </div>
                      </td>
                      <td>
                        {s.components.length ? (
                          <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
                            {s.components.map((c) => (
                              <span key={c.componentId} className={`badge ${c.componentType === 'Earning' ? 'badge-success' : 'badge-danger'}`}>
                                {c.componentName} {c.isPercent ? `${String(c.value)}%` : formatRs(c.value)}
                              </span>
                            ))}
                          </div>
                        ) : (
                          <span className="muted">Not set</span>
                        )}
                      </td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {formatRs(s.basicSalary + s.totalEarnings - s.totalDeductions)}
                      </td>
                    </tr>
                    {isExpanded && (
                      <tr>
                        <td colSpan={3} style={{ background: 'var(--surface2)' }}>
                          <div style={{ padding: '6px 12px 10px', display: 'flex', flexDirection: 'column', gap: 8 }}>
                            <div className="muted" style={{ fontSize: 11 }}>
                              {s.employeeName} — basic {formatRs(basicSalary)}. Percent components apply to this basic.
                            </div>
                            <div className="scroll-x">
                              <table>
                                <thead>
                                  <tr>
                                    <th>Component</th>
                                    <th>Type</th>
                                    <th>Value</th>
                                    <th style={{ textAlign: 'right' }}>Runs as</th>
                                    <th></th>
                                  </tr>
                                </thead>
                                <tbody>
                                  {rows.map((r) => (
                                    <tr key={r.componentId}>
                                      <td style={{ color: 'var(--text)' }}>{r.componentName}</td>
                                      <td>
                                        <span className={`badge ${r.componentType === 'Earning' ? 'badge-success' : 'badge-danger'}`}>{r.componentType}</span>
                                      </td>
                                      <td style={{ width: 150 }}>
                                        <div className="field-row">
                                          <input
                                            className="input mini-input"
                                            type="number"
                                            step="0.01"
                                            value={r.value}
                                            onChange={(e) => setRows((rs) => rs.map((x) => (x.componentId === r.componentId ? { ...x, value: e.target.value } : x)))}
                                          />
                                          {r.isPercent && <span className="muted">%</span>}
                                        </div>
                                      </td>
                                      <td style={{ textAlign: 'right' }} className="tabular">
                                        {formatRs(r.isPercent ? (basicSalary * (Number(r.value) || 0)) / 100 : Number(r.value) || 0)}
                                      </td>
                                      <td>
                                        <button className="btn btn-ghost" style={{ padding: '4px 10px', fontSize: 11 }} onClick={() => setRows((rs) => rs.filter((x) => x.componentId !== r.componentId))}>
                                          Remove
                                        </button>
                                      </td>
                                    </tr>
                                  ))}
                                  {rows.length === 0 && (
                                    <tr>
                                      <td colSpan={5} className="muted" style={{ textAlign: 'center', padding: 16 }}>
                                        No components assigned yet.
                                      </td>
                                    </tr>
                                  )}
                                </tbody>
                              </table>
                            </div>
                            <div className="field-row" style={{ flexWrap: 'wrap' }}>
                              <select className="input mini-input" style={{ width: 200 }} value={addComponentId} onChange={(e) => setAddComponentId(e.target.value)}>
                                <option value="">Add component…</option>
                                {availableForAdd.map((c) => (
                                  <option key={c.id} value={c.id}>
                                    {c.name} ({c.componentType})
                                  </option>
                                ))}
                              </select>
                              <button
                                className="btn btn-ghost"
                                disabled={!addComponentId}
                                onClick={() => {
                                  const c = (componentsQuery.data ?? []).find((x) => x.id === addComponentId);
                                  if (!c) return;
                                  setRows((rs) => [...rs, { componentId: c.id, componentName: c.name, componentType: c.componentType, isPercent: c.isPercent, value: c.isPercent ? '10' : '0' }]);
                                  setAddComponentId('');
                                }}
                              >
                                + Add
                              </button>
                              <div className="field-row" style={{ gap: 14, flexWrap: 'wrap', marginLeft: 'auto' }}>
                                <span className="tabular">
                                  Earnings: <b>{formatRs(earningsTotal)}</b>
                                </span>
                                <span className="tabular">
                                  Deductions: <b>{formatRs(deductionsTotal)}</b>
                                </span>
                                <span className="tabular">
                                  Net: <b>{formatRs(netPreview)}</b>
                                </span>
                                <button className="btn btn-primary" style={{ padding: '6px 12px', fontSize: 12 }} disabled={saveStructureMutation.isPending} onClick={() => saveStructureMutation.mutate()}>
                                  {saveStructureMutation.isPending ? <span className="spinner" /> : 'Save Structure'}
                                </button>
                              </div>
                            </div>
                          </div>
                        </td>
                      </tr>
                    )}
                  </FragmentRow>
                );
              })}
              {(allStructuresQuery.data ?? []).length === 0 && (
                <tr>
                  <td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 24 }}>
                    No active employees. Set a structure per employee, or use “Apply to All”.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}

function FragmentRow({ children }: { children: ReactNode }) {
  return <>{children}</>;
}