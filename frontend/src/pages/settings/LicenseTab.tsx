import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { getLicense, LICENSE_CONTACT, type LicenseState, uploadLicense } from '../../api/license';
import { apiErrorMessage } from '../../api/client';
import { Banner, useBanner } from '../../components/Shared';

const STATUS_LABEL: Record<string, string> = {
  Valid: 'Active',
  NotConfigured: 'Not configured',
  NoLicense: 'Not activated',
  Malformed: 'Invalid file',
  InvalidSignature: 'Invalid signature',
  WrongMachine: 'Wrong machine',
  NotYetValid: 'Not yet valid',
  Expired: 'Expired',
};

export function LicenseTab() {
  const query = useQuery({ queryKey: ['license'], queryFn: getLicense });
  const { banner, succeed, fail, clear } = useBanner();
  const [busy, setBusy] = useState(false);

  const apply = async (file: File | undefined) => {
    if (!file) return;
    setBusy(true);
    try {
      const next = await uploadLicense(file);
      query.refetch();
      if (next.blockRequests) fail(new Error(next.message));
      else succeed('License file applied successfully.');
    } catch (err) {
      fail(new Error(apiErrorMessage(err)));
    } finally {
      setBusy(false);
    }
  };

  const state = query.data;

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="card" style={{ maxWidth: 560 }}>
        <div className="card-head">
          <div className="card-title">License</div>
          <label className="btn btn-ghost" style={{ padding: '7px 12px', fontSize: 11.5, cursor: 'pointer' }}>
            {busy ? <span className="spinner" /> : 'Apply license file'}
            <input type="file" accept=".dat,.json,application/json" hidden disabled={busy}
              onChange={(e) => apply(e.target.files?.[0])} />
          </label>
        </div>
        {state ? (
          <div className="util-row">
            <div style={{ display: 'flex', alignItems: 'center', gap: 11 }}>
              <div className="util-ico" style={{ color: state.blockRequests ? 'var(--danger)' : '#16a34a' }}>
                <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.9" strokeLinecap="round" strokeLinejoin="round">
                  {state.blockRequests ? (
                    <path d="M12 9v4m0 4h.01M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" />
                  ) : (
                    <path d="M20 6 9 17l-5-5" />
                  )}
                </svg>
              </div>
              <div>
                <div className="util-name">{STATUS_LABEL[state.status] ?? state.status}</div>
                <div className="util-sub">{state.message}</div>
              </div>
            </div>
          </div>
        ) : query.isLoading ? (
          <p className="page-sub" style={{ padding: '8px 0' }}>Loading…</p>
        ) : (
          <p className="page-sub" style={{ padding: '8px 0' }}>License status unavailable.</p>
        )}

        {state?.serial && (
          <div className="license-grid">
            <div><span>Serial</span><strong>{state.serial}</strong></div>
            <div><span>Licensed to</span><strong>{state.licensedTo}</strong></div>
            {state.expiresAt && <div><span>Expires</span><strong>{state.expiresAt.slice(0, 10)}</strong></div>}
            {typeof state.daysLeft === 'number' && <div><span>Days left</span><strong>{state.daysLeft}</strong></div>}
          </div>
        )}
        <p className="page-sub" style={{ marginTop: 12, fontSize: 12 }}>
          For renewals or a new machine, contact MPOS at <strong>{LICENSE_CONTACT}</strong> — keep a copy
          of renewed license files in a safe place.
        </p>
      </div>
    </>
  );
}