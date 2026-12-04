import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  createPaymentMode,
  deletePaymentMode,
  listPaymentModes,
  setPaymentModeAccount,
  setPaymentModeEnabled,
  updatePaymentModeQr,
} from '../../api/utility';
import { listAccounts } from '../../api/accounting';
import type { ChartOfAccountDto, PaymentModeSettingDto } from '../../api/types';
import { Banner, Modal, Switch, useBanner } from '../../components/Shared';

function DisplayName(code: string) {
  return code === 'ESewa' ? 'eSewa' : code;
}

/** Fonepay's dynamic-QR credentials. They are the only per-mode extras on this
 *  page, so they live in a modal instead of cluttering the plain list. */
function QrSettingsForm({ mode, onSaved }: { mode: PaymentModeSettingDto; onSaved: () => void }) {
  const queryClient = useQueryClient();
  const [ticked, setTicked] = useState(mode.isDynamicQrEnabled);
  const [form, setForm] = useState({
    // Portal (Fonepay's corporate API — the fonebiz login flow) is the default;
    // ThirdParty selects the classic merchantapi HMAC integration.
    apiMode: mode.qrEnvironment === 'ThirdParty' ? 'ThirdParty' : 'Portal',
    merchantId: mode.qrMerchantId ?? '',
    merchantName: mode.qrMerchantName ?? '',
    username: mode.qrUsername ?? '',
    password: mode.qrPassword ?? '',
    secretKey: '',
    returnUrl: mode.qrReturnUrl ?? '',
  });

  const saveMutation = useMutation({
    mutationFn: () =>
      updatePaymentModeQr(mode.code, {
        isDynamicQrEnabled: ticked,
        qrMerchantId: ticked ? form.merchantId || null : null,
        qrMerchantName: ticked ? form.merchantName || null : null,
        qrUsername: ticked ? form.username || null : null,
        qrPassword: ticked ? form.password || null : null,
        qrEnvironment: ticked ? form.apiMode : null,
        qrSecretKey: ticked && form.secretKey.trim() ? form.secretKey.trim() : null,
        qrReturnUrl: ticked ? form.returnUrl || null : null,
      }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payment-modes'] });
      onSaved();
    },
    onError: () => {},
  });

  const save = () => {
    if (!ticked) return saveMutation.mutate();
    if (!form.username.trim() || !form.password.trim()) return;
    if (form.apiMode === 'ThirdParty' && !form.merchantId.trim()) return;
    saveMutation.mutate();
  };

  return (
    <>
      <div className="util-row" style={{ borderTop: 'none', paddingTop: 0 }}>
        <div>
          <div className="util-name">Dynamic QR</div>
          <div className="util-sub">Render a live Fonepay QR code at the till for this mode</div>
        </div>
        <Switch on={ticked} onToggle={() => setTicked((t) => !t)} />
      </div>

      {ticked && (
        <>
          <div className="field" style={{ marginTop: 6 }}>
            <label>Integration</label>
            <select
              className="input"
              value={form.apiMode}
              onChange={(e) => setForm((f) => ({ ...f, apiMode: e.target.value }))}
            >
              <option value="Portal">Fonepay Portal API (recommended — live)</option>
              <option value="ThirdParty">Third-party Merchant API (merchantapi)</option>
            </select>
            <div className="muted" style={{ fontSize: 11.5, marginTop: 4 }}>
              {form.apiMode === 'Portal'
                ? 'Signs in to Fonepay with your Fonebizz username & password (the same login as fonebiz.fonepay.com) and renders the QR for your linked terminal.'
                : 'The classic merchantapi.fonepay.com flow (HMAC-signed with the merchant secret). Only works once Fonepay has provisioned a third-party API user for your account.'}
            </div>
          </div>
          <div className="grid2" style={{ marginTop: 6 }}>
            <div className="field">
              <label>Merchant ID / PAN {form.apiMode === 'Portal' && <span className="muted">(optional)</span>}</label>
              <input
                className="input"
                value={form.merchantId}
                onChange={(e) => setForm((f) => ({ ...f, merchantId: e.target.value }))}
                placeholder={form.apiMode === 'Portal' ? 'auto-detected if you have one merchant' : 'e.g. 1000000100000001'}
              />
            </div>
            <div className="field">
              <label>Merchant Name</label>
              <input
                className="input"
                value={form.merchantName}
                onChange={(e) => setForm((f) => ({ ...f, merchantName: e.target.value }))}
                placeholder="Business name as registered"
              />
            </div>
            <div className="field">
              <label>{form.apiMode === 'Portal' ? 'Fonebizz Username' : 'Username'}</label>
              <input
                className="input"
                value={form.username}
                onChange={(e) => setForm((f) => ({ ...f, username: e.target.value }))}
                placeholder={form.apiMode === 'Portal' ? 'e.g. 128186079 or your email' : 'Fonepay API username'}
              />
            </div>
            <div className="field">
              <label>{form.apiMode === 'Portal' ? 'Fonebizz Password' : 'Password'}</label>
              <input
                className="input"
                type="password"
                value={form.password}
                onChange={(e) => setForm((f) => ({ ...f, password: e.target.value }))}
                placeholder={form.apiMode === 'Portal' ? 'your Fonebiz portal password' : 'Fonepay API password'}
              />
            </div>
            {form.apiMode === 'ThirdParty' && (
              <>
                <div className="field">
                  <label>Secret Key</label>
                  <input
                    className="input"
                    type="password"
                    value={form.secretKey}
                    onChange={(e) => setForm((f) => ({ ...f, secretKey: e.target.value }))}
                    placeholder="HMAC secret (blank = keep saved)"
                  />
                </div>
                <div className="field">
                  <label>Return URL</label>
                  <input
                    className="input"
                    value={form.returnUrl}
                    onChange={(e) => setForm((f) => ({ ...f, returnUrl: e.target.value }))}
                    placeholder="https://… (redirect after payment)"
                  />
                </div>
              </>
            )}
          </div>
        </>
      )}

      <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginTop: 14 }}>
        <button className="btn btn-primary" disabled={saveMutation.isPending} onClick={save}>
          Save
        </button>
        {saveMutation.isError && <span className="muted" style={{ fontSize: 11.5 }}>Could not save — try again.</span>}
      </div>
    </>
  );
}

export function PaymentModesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [newName, setNewName] = useState('');
  const [qrMode, setQrMode] = useState<PaymentModeSettingDto | null>(null);

  const paymentModesQuery = useQuery({ queryKey: ['payment-modes'], queryFn: listPaymentModes });
  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });

  const accountMutation = useMutation({
    mutationFn: ({ code, chartOfAccountId }: { code: string; chartOfAccountId: string | null }) =>
      setPaymentModeAccount(code, chartOfAccountId),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payment-modes'] });
      succeed('Ledger account saved.');
    },
    onError: fail,
  });

  const togglePaymentModeMutation = useMutation({
    mutationFn: ({ code, isEnabled }: { code: string; isEnabled: boolean }) => setPaymentModeEnabled(code, isEnabled),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['payment-modes'] }),
    onError: fail,
  });

  const addMutation = useMutation({
    mutationFn: (code: string) => createPaymentMode(code),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payment-modes'] });
      setNewName('');
      succeed('Payment mode added.');
    },
    onError: fail,
  });

  const removeMutation = useMutation({
    mutationFn: (code: string) => deletePaymentMode(code),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['payment-modes'] });
      succeed('Payment mode removed.');
    },
    onError: fail,
  });

  const rows = [...(paymentModesQuery.data ?? [])].sort((a, b) => a.code.localeCompare(b.code));
  const ledgerAccounts: ChartOfAccountDto[] = (accountsQuery.data ?? [])
    .filter((a) => !a.isGroup)
    .sort((a, b) => a.name.localeCompare(b.name));

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {/* Half the page is the live list, the other half is the add form. */}
      <div className="half-split">
        <div className="card">
          <div className="card-head">
            <div className="card-title">Payment Modes</div>
            <div className="page-sub">{rows.length} mode{rows.length === 1 ? '' : 's'}</div>
          </div>

          <table className="pm-table">
          <thead>
            <tr>
              <th>Mode</th>
              <th className="pm-active">Active</th>
              <th>Ledger Account</th>
              <th style={{ textAlign: 'right' }}></th>
            </tr>
          </thead>
          <tbody>
            {rows.map((pm) => (
              <tr key={pm.code} className={pm.isEnabled ? undefined : 'pm-off'}>
                <td className="pm-name">
                  {DisplayName(pm.code)}
                  {pm.isCustom && <span className="badge pm-badge">Custom</span>}
                </td>
                <td className="pm-active">
                  <Switch
                    on={pm.isEnabled}
                    title={pm.isEnabled ? 'Active at the till — click to disable' : 'Disabled — click to enable'}
                    onToggle={() => togglePaymentModeMutation.mutate({ code: pm.code, isEnabled: !pm.isEnabled })}
                  />
                </td>
                <td>
                  {pm.isEnabled ? (
                    <select
                      className="input pm-select"
                      value={pm.chartOfAccountId ?? ''}
                      disabled={accountMutation.isPending}
                      onChange={(e) => accountMutation.mutate({ code: pm.code, chartOfAccountId: e.target.value || null })}
                      title="Ledger account this payment mode posts to"
                    >
                      <option value="">Auto (Cash / Bank)</option>
                      {ledgerAccounts.map((a) => (
                        <option key={a.id} value={a.id}>{a.name}</option>
                      ))}
                    </select>
                  ) : (
                    <span className="muted pm-notset">Not in use</span>
                  )}
                </td>
                <td style={{ textAlign: 'right', whiteSpace: 'nowrap' }}>
                  {pm.code === 'Fonepay' && (
                    <button
                      type="button"
                      className="btn btn-ghost pm-btn"
                      onClick={() => setQrMode(pm)}
                      title="Fonepay dynamic QR credentials"
                    >
                      QR
                    </button>
                  )}
                  {pm.isCustom && (
                    <button
                      type="button"
                      className="btn btn-danger pm-btn"
                      disabled={removeMutation.isPending}
                      onClick={() => removeMutation.mutate(pm.code)}
                    >
                      Del
                    </button>
                  )}
                </td>
              </tr>
            ))}
            {rows.length === 0 && (
              <tr>
                <td colSpan={4} className="muted" style={{ textAlign: 'center' }}>Loading…</td>
              </tr>
            )}
          </tbody>
        </table>
        </div>

        <div className="form-card compact">
          <div className="form-head">
            <div className="form-card-title">Add Payment Mode</div>
          </div>
          <div className="field">
            <label>Mode Name</label>
            <input
              className="input"
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
              placeholder="e.g. InstaQR, Credit Line"
              maxLength={20}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && newName.trim()) addMutation.mutate(newName.trim());
              }}
            />
            <div className="muted" style={{ fontSize: 11.5, marginTop: 4 }}>
              Up to 20 characters. It shows as a payment button at the till once switched active.
            </div>
          </div>
          <div className="form-foot">
            <button
              type="button"
              className="btn btn-primary"
              disabled={addMutation.isPending || !newName.trim()}
              onClick={() => addMutation.mutate(newName.trim())}
            >
              {addMutation.isPending ? <span className="spinner" /> : 'Add Payment Mode'}
            </button>
          </div>
          <div className="page-sub" style={{ marginTop: 2 }}>
            Built-in modes (Cash, Card, eSewa, Khalti, BankTransfer, Fonepay, Cheque, PDC) can be switched off but not
            removed. A new mode starts inactive — turn it on in the list, then pick its ledger account.
          </div>
        </div>
      </div>

      {qrMode && (
        <Modal title={`${DisplayName(qrMode.code)} — dynamic QR`} onClose={() => setQrMode(null)} width={620}>
          <QrSettingsForm
            mode={qrMode}
            onSaved={() => {
              succeed('Dynamic QR settings saved.');
              setQrMode(null);
            }}
          />
        </Modal>
      )}
    </>
  );
}
