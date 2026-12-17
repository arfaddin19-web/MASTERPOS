import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { completeSetup } from '../api/setup';
import { apiErrorMessage } from '../api/client';
import type { SetupCompanyRequest, SetupPaymentModeRequest, SetupPrinterRequest } from '../api/types';
import { ArrowLeftIcon, ArrowRightIcon } from '../components/icons';
import { IS_HOTEL } from '../lib/edition';

type BusinessType = 'Cafe' | 'Trading' | 'Hotel';
type TaxType = 'Vat' | 'Pan';

/** The business-type cards. The hotel edition offers Hotel (the product's
 *  own type — front desk + restaurant + housekeeping); the POS and canteen
 *  builds keep the original two. */
const BUSINESS_TYPES: BusinessType[] = IS_HOTEL ? ['Cafe', 'Trading', 'Hotel'] : ['Cafe', 'Trading'];
const TYPE_META: Record<BusinessType, { title: string; desc: string }> = {
  Cafe: {
    title: 'Cafe / Restaurant',
    desc: 'Table service, kitchen & bar routing, menu-style billing for dine-in, takeaway and delivery.',
  },
  Trading: {
    title: 'Trading / Retail',
    desc: 'Barcode billing, stock-heavy inventory, supplier & customer ledgers for wholesale or retail trade.',
  },
  Hotel: {
    title: 'Hotel / HMS',
    desc: 'Front desk, rooms, folios and night audit — with restaurant POS, housekeeping and banquet for your property.',
  },
};

interface SetupForm extends SetupCompanyRequest {
  taxRegistrationNumber: string;
  panBillEnabled: boolean;
  /** Whether the user wants an explicitly named branch with its own details
   *  (step 3). When off, the primary branch falls back to the company name. */
  branchDetails: boolean;
}

const PAYMENT_MODES: Array<{ code: string; label: string }> = [
  { code: 'Cash', label: 'Cash' },
  { code: 'Card', label: 'Card' },
  { code: 'ESewa', label: 'eSewa' },
  { code: 'Khalti', label: 'Khalti' },
  { code: 'BankTransfer', label: 'Bank Transfer' },
];

function defaultPaymentModes(): SetupPaymentModeRequest[] {
  return PAYMENT_MODES.map((m) => ({ code: m.code, isEnabled: m.code === 'Cash' || m.code === 'Card' }));
}

function defaultPrinters(): SetupPrinterRequest[] {
  return [
    { name: 'Main Receipt', printerType: 'Receipt', station: null, connectionInfo: '', isEnabled: true },
    { name: 'Kitchen KOT', printerType: 'Kot', station: 'Kitchen', connectionInfo: '', isEnabled: true },
    { name: 'Bar KOT', printerType: 'Kot', station: 'Bar', connectionInfo: '', isEnabled: true },
  ];
}

const initialForm: SetupForm = {
  companyName: '',
  registeredName: '',
  businessType: IS_HOTEL ? 'Hotel' : 'Cafe',
  taxRegistrationType: 'Vat',
  taxRegistrationNumber: '',
  vatRatePercent: 13,
  panBillEnabled: false,
  payrollEnabled: true,
  tdsEnabled: true,
  billingEnabled: true,
  billPrintingEnabled: true,
  branchName: '',
  city: '',
  address: '',
  phone: '',
  branchDetails: true,
  paymentModes: defaultPaymentModes(),
  printers: defaultPrinters(),
  adminFullName: '',
  adminUsername: '',
  adminPassword: '',
  adminEmail: '',
};

const STEP_TITLES = [
  'Business & Modules',
  'Company & Tax',
  'Branch & Contact',
  'Billing',
  'Payment Methods',
  'Printers',
  'Admin Login',
];

export function SetupPage() {
  const navigate = useNavigate();
  const [step, setStep] = useState(1);
  const [form, setForm] = useState<SetupForm>(initialForm);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  function set<K extends keyof SetupForm>(key: K, value: SetupForm[K]) {
    setForm((f) => ({ ...f, [key]: value }));
  }

  /** Module toggles with a dependency: TDS is meaningless without payroll, so
   *  turning Payroll off also forces TDS off, and TDS cannot be turned back on
   *  while Payroll is off. */
  function setModule(key: 'payrollEnabled' | 'tdsEnabled', value: boolean) {
    if (key === 'payrollEnabled' && !value) {
      setForm((f) => ({ ...f, payrollEnabled: false, tdsEnabled: false }));
      return;
    }
    if (key === 'tdsEnabled' && value) {
      setForm((f) => (f.payrollEnabled ? { ...f, tdsEnabled: true } : f));
      return;
    }
    set(key, value);
  }

  function setMode(code: string, isEnabled: boolean) {
    setForm((f) => ({
      ...f,
      paymentModes: (f.paymentModes ?? defaultPaymentModes()).map((m) => (m.code === code ? { ...m, isEnabled } : m)),
    }));
  }

  function updatePrinter(index: number, patch: Partial<SetupPrinterRequest>) {
    setForm((f) => ({
      ...f,
      printers: (f.printers ?? defaultPrinters()).map((p, i) => (i === index ? { ...p, ...patch } : p)),
    }));
  }

  function addPrinter() {
    setForm((f) => ({ ...f, printers: [...(f.printers ?? []), { name: '', printerType: 'Receipt', station: null, connectionInfo: '', isEnabled: true }] }));
  }

  function removePrinter(index: number) {
    setForm((f) => ({ ...f, printers: (f.printers ?? []).filter((_, i) => i !== index) }));
  }

  const next = () => setStep((s) => Math.min(s + 1, STEP_TITLES.length));
  const back = () => setStep((s) => Math.max(s - 1, 1));

  async function handleFinish() {
    setError(null);
    setLoading(true);
    try {
      const isPan = form.taxRegistrationType === 'Pan';
      const number = form.taxRegistrationNumber.trim() || null;
      const { taxRegistrationNumber, branchDetails, ...rest } = form;
      const payload: SetupCompanyRequest = {
        ...rest,
        branchName: branchDetails ? form.branchName.trim() || form.companyName : form.companyName.trim() || form.branchName.trim(),
        city: branchDetails ? (form.city ?? null) : null,
        panNumber: isPan ? number : null,
        vatRegistrationNumber: isPan ? null : number,
        vatRatePercent: isPan ? 0 : form.vatRatePercent,
        panBillEnabled: isPan ? false : form.panBillEnabled,
      };
      await completeSetup(payload);
      navigate('/login', { replace: true });
    } catch (err) {
      setError(apiErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }

  const dots = STEP_TITLES.map((_, i) => {
    const n = i + 1;
    const isDone = n < step;
    const isCurrent = n === step;
    const cls = ['step-dot', isDone ? ' done' : '', isCurrent ? ' on' : '', n > step ? ' off' : ''].filter(Boolean).join(' ');
    return <div key={n} className={cls} />;
  });

  return (
    <div className="setup-wrap">
      <div className="brand">
        <img src="/logo.png" alt="MPOS" className="brand-logo" draggable={false} />
        <div className="brand-word">MasterPOS</div>
      </div>
      <div className="steps">{dots}</div>
      <div className="step-label">
        Step {step} of {STEP_TITLES.length} — {STEP_TITLES[step - 1]}
      </div>

      {step === 1 && (
        <>
          <div className="heading">Set up your modules</div>
          <div className="subhead">
            These choices decide which modules and fields appear across the app. You can change them after setup
            from Settings → Business Profile.
          </div>

          <div className="section">
            <div className="section-label">What kind of business are you running?</div>
            <div className="type-grid">
              {BUSINESS_TYPES.map((type) => (
                <button
                  key={type}
                  type="button"
                  className={`type-card${form.businessType === type ? ' on' : ''}`}
                  onClick={() => set('businessType', type)}
                >
                  <div className={`radio${form.businessType === type ? ' on' : ''}`}>
                    {form.businessType === type && (
                      <svg width="11" height="11" viewBox="0 0 20 20" fill="none">
                        <path d="M4 10.5 8 14.5 16 5.5" stroke="var(--ink)" strokeWidth="2.4" strokeLinecap="round" strokeLinejoin="round" />
                      </svg>
                    )}
                  </div>
                  <div className="type-title">{TYPE_META[type].title}</div>
                  <div className="type-desc">{TYPE_META[type].desc}</div>
                </button>
              ))}
            </div>
          </div>

          <div className="section">
            <div className="section-label">Modules</div>
            {[
              {
                key: 'payrollEnabled' as const,
                title: 'Payroll & Workforce',
                desc: 'Employee attendance, leave, overtime, advances and payslip generation.',
              },
              {
                key: 'tdsEnabled' as const,
                title: 'TDS (Income Tax)',
                desc: 'Deduct Tax at Source from payroll and see the TDS register in Reports.',
              },
              {
                key: 'billPrintingEnabled' as const,
                title: 'Bill Printing',
                desc: 'Print thermal / A4 bills and receipts. Turn off to disable print actions.',
              },
            ].map((m) => (
              <div key={m.key} className="payroll-row" style={{ marginBottom: 12 }}>
                <div>
                  <div className="payroll-title">{m.title}</div>
                  <div className="payroll-desc">{m.desc}</div>
                </div>
                <div className="yn">
                  <button type="button" className={`yn-opt${form[m.key] ? ' on' : ''}`} onClick={() => (m.key === 'payrollEnabled' || m.key === 'tdsEnabled' ? setModule(m.key, true) : set(m.key, true))}>
                    Yes
                  </button>
                  <button type="button" className={`yn-opt${!form[m.key] ? ' on' : ''}`} onClick={() => (m.key === 'payrollEnabled' || m.key === 'tdsEnabled' ? setModule(m.key, false) : set(m.key, false))}>
                    No
                  </button>
                </div>
              </div>
            ))}
          </div>

          <div className="actions">
            <button type="button" className="btn btn-primary" onClick={next}>
              Continue <ArrowRightIcon />
            </button>
          </div>
        </>
      )}

      {step === 2 && (
        <>
          <div className="heading">Company &amp; Tax details</div>
          <div className="subhead">
            The registered name, tax numbers, address and phone appear on your printed bills. The legal name is what the IRD uses.
          </div>

          <div className="section">
            <div className="section-label">Company &amp; Tax</div>
            <div className="grid2">
              <div className="field">
                <label>Company Name</label>
                <input className="input" value={form.companyName} onChange={(e) => set('companyName', e.target.value)} />
              </div>
              <div className="field">
                <label>Registered / Legal Name</label>
                <input className="input" value={form.registeredName ?? ''} onChange={(e) => set('registeredName', e.target.value)} placeholder="e.g. ABC Pvt. Ltd." />
              </div>
              <div className="field">
                <label>Address</label>
                <input className="input" value={form.address ?? ''} onChange={(e) => set('address', e.target.value)} placeholder="e.g. Lakeside-6, Pokhara" />
              </div>
              <div className="field">
                <label>Phone</label>
                <input className="input" value={form.phone ?? ''} onChange={(e) => set('phone', e.target.value)} placeholder="e.g. 9800000000" />
              </div>
              <div className="field">
                <label>Tax Registration</label>
                <select className="input" value={form.taxRegistrationType} onChange={(e) => set('taxRegistrationType', e.target.value as TaxType)}>
                  <option value="Vat">VAT</option>
                  <option value="Pan">PAN</option>
                </select>
              </div>
              <div className="field">
                <label>{form.taxRegistrationType === 'Vat' ? 'VAT Registration Number' : 'PAN Number'}</label>
                <input
                  className="input"
                  value={form.taxRegistrationNumber ?? ''}
                  onChange={(e) => set('taxRegistrationNumber', e.target.value)}
                  placeholder={form.taxRegistrationType === 'Vat' ? 'e.g. 304687560' : 'e.g. 301234567'}
                />
              </div>
              <div className="field">
                <label>VAT Rate %</label>
                <input
                  type="number"
                  className="input"
                  value={form.taxRegistrationType === 'Pan' ? 0 : form.vatRatePercent}
                  disabled={form.taxRegistrationType === 'Pan'}
                  onChange={(e) => set('vatRatePercent', Number(e.target.value))}
                />
              </div>
            </div>
            {form.taxRegistrationType === 'Vat' ? (
              <div className="payroll-row" style={{ marginTop: 4 }}>
                <div>
                  <div className="payroll-title">PAN bills also allowed?</div>
                  <div className="payroll-desc">Operators may also issue PAN (abbreviated) sales invoices in addition to VAT bills at the POS.</div>
                </div>
                <div className="yn">
                  <button type="button" className={`yn-opt${form.panBillEnabled ? ' on' : ''}`} onClick={() => set('panBillEnabled', true)}>
                    Yes
                  </button>
                  <button type="button" className={`yn-opt${!form.panBillEnabled ? ' on' : ''}`} onClick={() => set('panBillEnabled', false)}>
                    No
                  </button>
                </div>
              </div>
            ) : (
              <div className="subhead" style={{ marginTop: 6 }}>
                With PAN registration only PAN bills are issued at the POS and the VAT rate is zero.
              </div>
            )}
          </div>

          <div className="actions">
            <button type="button" className="btn btn-ghost" onClick={back}>
              <ArrowLeftIcon /> Back
            </button>
            <button type="button" className="btn btn-primary" onClick={next}>
              Continue <ArrowRightIcon />
            </button>
          </div>
        </>
      )}

      {step === 3 && (
        <>
          <div className="heading">Primary branch</div>
          <div className="subhead">Branch details print on billed documents. A single-location business can skip them and just use the company name.</div>

          <div className="section">
            <div className="section-label">Branch details</div>
            <div className="payroll-row" style={{ marginBottom: 12 }}>
              <div>
                <div className="payroll-title">Add separate branch details?</div>
                <div className="payroll-desc">If No, the primary branch is named after your company and the contact above is used.</div>
              </div>
              <div className="yn">
                <button type="button" className={`yn-opt${form.branchDetails ? ' on' : ''}`} onClick={() => set('branchDetails', true)}>
                  Yes
                </button>
                <button type="button" className={`yn-opt${!form.branchDetails ? ' on' : ''}`} onClick={() => set('branchDetails', false)}>
                  No
                </button>
              </div>
            </div>
            {form.branchDetails && (
              <div className="grid2">
                <div className="field">
                  <label>Branch Name</label>
                  <input className="input" value={form.branchName} onChange={(e) => set('branchName', e.target.value)} />
                </div>
                <div className="field">
                  <label>City</label>
                  <input className="input" value={form.city ?? ''} onChange={(e) => set('city', e.target.value)} />
                </div>
                <div className="field">
                  <label>Address</label>
                  <input className="input" value={form.address ?? ''} onChange={(e) => set('address', e.target.value)} />
                </div>
                <div className="field">
                  <label>Phone</label>
                  <input className="input" value={form.phone ?? ''} onChange={(e) => set('phone', e.target.value)} />
                </div>
              </div>
            )}
            {!form.branchDetails && (
              <div className="subhead" style={{ marginTop: 6 }}>
                Primary branch: <strong>{form.companyName.trim() || 'your company name'}</strong> — you can add this later in Settings → Primary Branch.
              </div>
            )}
          </div>

          <div className="actions">
            <button type="button" className="btn btn-ghost" onClick={back}>
              <ArrowLeftIcon /> Back
            </button>
            <button type="button" className="btn btn-primary" onClick={next}>
              Continue <ArrowRightIcon />
            </button>
          </div>
        </>
      )}

      {step === 4 && (
        <>
          <div className="heading">Billing</div>
          <div className="subhead">Whether sales go through an official bill / invoice flow.</div>

          <div className="section">
            <div className="section-label">Billing</div>
            <div className="payroll-row" style={{ marginBottom: 12 }}>
              <div>
                <div className="payroll-title">Sales billing</div>
                <div className="payroll-desc">Whether orders go through an official bill / invoice flow.</div>
              </div>
              <div className="yn">
                <button type="button" className={`yn-opt${form.billingEnabled ? ' on' : ''}`} onClick={() => set('billingEnabled', true)}>
                  Yes
                </button>
                <button type="button" className={`yn-opt${!form.billingEnabled ? ' on' : ''}`} onClick={() => set('billingEnabled', false)}>
                  No
                </button>
              </div>
            </div>
            <div className="payroll-row">
              <div>
                <div className="payroll-title">Bill / receipt printing</div>
                <div className="payroll-desc">Printing of tax invoices and receipts from POS.</div>
              </div>
              <div className="yn">
                <button type="button" className={`yn-opt${form.billPrintingEnabled ? ' on' : ''}`} onClick={() => set('billPrintingEnabled', true)}>
                  Yes
                </button>
                <button type="button" className={`yn-opt${!form.billPrintingEnabled ? ' on' : ''}`} onClick={() => set('billPrintingEnabled', false)}>
                  No
                </button>
              </div>
            </div>
          </div>

          <div className="actions">
            <button type="button" className="btn btn-ghost" onClick={back}>
              <ArrowLeftIcon /> Back
            </button>
            <button type="button" className="btn btn-primary" onClick={next}>
              Continue <ArrowRightIcon />
            </button>
          </div>
        </>
      )}

      {step === 5 && (
        <>
          <div className="heading">Payment methods</div>
          <div className="subhead">Which payment modes are available at checkout on day one.</div>

          <div className="section">
            <div className="section-label">Accept these payment modes</div>
            {PAYMENT_MODES.map((m) => {
              const enabled = (form.paymentModes ?? defaultPaymentModes()).find((p) => p.code === m.code)?.isEnabled ?? false;
              return (
                <div key={m.code} className="payroll-row" style={{ marginBottom: 12 }}>
                  <div>
                    <div className="payroll-title">{m.label}</div>
                    <div className="payroll-desc">
                      {m.code === 'Cash' ? 'Physical cash at the counter.' : m.code === 'Card' ? 'Credit / debit card terminals.' : `Nepal's ${m.label} digital wallet.`}
                    </div>
                  </div>
                  <div className="yn">
                    <button type="button" className={`yn-opt${enabled ? ' on' : ''}`} onClick={() => setMode(m.code, true)}>
                      Yes
                    </button>
                    <button type="button" className={`yn-opt${!enabled ? ' on' : ''}`} onClick={() => setMode(m.code, false)}>
                      No
                    </button>
                  </div>
                </div>
              );
            })}
          </div>

          <div className="actions">
            <button type="button" className="btn btn-ghost" onClick={back}>
              <ArrowLeftIcon /> Back
            </button>
            <button type="button" className="btn btn-primary" onClick={next}>
              Continue <ArrowRightIcon />
            </button>
          </div>
        </>
      )}

      {step === 6 && (
        <>
          <div className="heading">Printers</div>
          <div className="subhead">
            Name the printers used for bills (Receipt) and kitchen orders (KOT). KOTs route to the Kitchen or Bar.
          </div>

          <div className="section">
            <div className="section-label">Registered printers</div>
            {(form.printers ?? []).map((p, i) => (
              <div key={i} className="card" style={{ marginBottom: 12 }}>
                <div className="grid2">
                  <div className="field">
                    <label>Printer Name</label>
                    <input className="input" value={p.name} onChange={(e) => updatePrinter(i, { name: e.target.value })} placeholder="e.g. Main Receipt" />
                  </div>
                  <div className="field">
                    <label>Type</label>
                    <select
                      className="input"
                      value={p.printerType}
                      onChange={(e) => updatePrinter(i, { printerType: e.target.value as 'Receipt' | 'Kot' })}
                    >
                      <option value="Receipt">Receipt / Bill</option>
                      <option value="Kot">Kitchen (KOT)</option>
                    </select>
                  </div>
                  {p.printerType === 'Kot' && (
                    <div className="field">
                      <label>Station</label>
                      <select
                        className="input"
                        value={p.station ?? 'Kitchen'}
                        onChange={(e) => updatePrinter(i, { station: e.target.value as 'Kitchen' | 'Bar' })}
                      >
                        <option value="Kitchen">Kitchen</option>
                        <option value="Bar">Bar</option>
                      </select>
                    </div>
                  )}
                  <div className="field">
                    <label>Enabled</label>
                    <select
                      className="input"
                      value={p.isEnabled ? 'on' : 'off'}
                      onChange={(e) => updatePrinter(i, { isEnabled: e.target.value === 'on' })}
                    >
                      <option value="on">Yes</option>
                      <option value="off">No</option>
                    </select>
                  </div>
                </div>
                <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 8 }}>
                  <button type="button" className="btn btn-ghost" style={{ padding: '6px 12px', fontSize: 12 }} onClick={() => removePrinter(i)}>
                    Remove
                  </button>
                </div>
              </div>
            ))}
            <button type="button" className="btn btn-ghost" onClick={addPrinter}>
              + Add printer
            </button>
          </div>

          <div className="actions">
            <button type="button" className="btn btn-ghost" onClick={back}>
              <ArrowLeftIcon /> Back
            </button>
            <button type="button" className="btn btn-primary" onClick={next}>
              Continue <ArrowRightIcon />
            </button>
          </div>
        </>
      )}

      {step === 7 && (
        <>
          <div className="heading">Admin login</div>
          <div className="subhead">
            This creates the first Admin account — the only one with access to Settings here.
          </div>

          <div className="section">
            <div className="section-label">Admin Login</div>
            <div className="grid2">
              <div className="field">
                <label>Full Name</label>
                <input className="input" value={form.adminFullName} onChange={(e) => set('adminFullName', e.target.value)} />
              </div>
              <div className="field">
                <label>Email</label>
                <input className="input" value={form.adminEmail ?? ''} onChange={(e) => set('adminEmail', e.target.value)} />
              </div>
              <div className="field">
                <label>Username</label>
                <input className="input" value={form.adminUsername} onChange={(e) => set('adminUsername', e.target.value)} />
              </div>
              <div className="field">
                <label>Password</label>
                <input
                  type="password"
                  className="input"
                  value={form.adminPassword}
                  onChange={(e) => set('adminPassword', e.target.value)}
                />
              </div>
            </div>
          </div>

          {error && <div className="error-text" style={{ width: '100%', maxWidth: 920 }}>{error}</div>}

          <div className="actions">
            <button type="button" className="btn btn-ghost" onClick={back}>
              <ArrowLeftIcon /> Back
            </button>
            <button type="button" className="btn btn-primary" onClick={handleFinish} disabled={loading}>
              {loading ? <span className="spinner" /> : <>Finish Setup <ArrowRightIcon /></>}
            </button>
          </div>
        </>
      )}
    </div>
  );
}