import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { getBankReconciliation } from '../../api/reports';
import { deleteReconciliation, listReconciliations, saveReconciliation } from '../../api/reconciliation';
import type { BankReconChequeRowDto, BankReconciliationDto } from '../../api/types';
import type { ReconciliationSavedDto } from '../../api/reconciliation';
import { Banner, Modal, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { isoToBsStr } from '../../lib/nepaliDate';

function bankNameMatch(rowBank: string, accountName: string): boolean {
  const norm = (s: string) => s.toLowerCase().replace(/[^a-z0-9]/g, '');
  const a = norm(rowBank);
  const b = norm(accountName);
  return a.includes(b) || b.includes(a);
}

function toText(value: number | null | undefined): string {
  return value == null || value === 0 ? '' : String(Math.round(value * 100) / 100);
}

export function BankReconciliationTab() {
  const { banner, clear, fail } = useBanner();
  const queryClient = useQueryClient();
  const [asOf, setAsOf] = useState(todayIso());
  const [accountId, setAccountId] = useState('');
  const [statementText, setStatementText] = useState('');
  const [adjText, setAdjText] = useState('');
  const [gen, setGen] = useState(0);
  const [savedOpen, setSavedOpen] = useState(false);
  const [saving, setSaving] = useState(false);

  const resultQuery = useQuery({
    queryKey: ['bank-reconciliation', asOf, gen],
    queryFn: () => getBankReconciliation(asOf),
  });

  const savedQuery = useQuery({
    queryKey: ['reconciliation-saved', 'Bank'],
    queryFn: () => listReconciliations('Bank'),
    enabled: savedOpen,
  });

  const data: BankReconciliationDto | undefined = resultQuery.data;
  const accounts = data?.accounts ?? [];
  const selected = accountId ? accounts.find((a) => a.accountId === accountId) : undefined;
  const isRootBank = (name: string) => name.trim().toLowerCase() === 'bank';

  const bookBalance = selected ? selected.balance : (data?.bookBalance ?? 0);

  const depositRows: BankReconChequeRowDto[] = selected
    ? isRootBank(selected.accountName)
      ? (data?.depositRows ?? [])
      : (data?.depositRows ?? []).filter((r) => bankNameMatch(r.bankName, selected.accountName))
    : (data?.depositRows ?? []);
  const issuedRows: BankReconChequeRowDto[] = selected
    ? isRootBank(selected.accountName)
      ? (data?.issuedRows ?? [])
      : (data?.issuedRows ?? []).filter((r) => bankNameMatch(r.bankName, selected.accountName))
    : (data?.issuedRows ?? []);

  const deposits = depositRows.reduce((s, r) => s + r.amount, 0);
  const issued = issuedRows.reduce((s, r) => s + r.amount, 0);

  const adj = adjText.trim() === '' ? 0 : Number(adjText) || 0;
  const adjusted = bookBalance - deposits + adj;
  const entered = statementText.trim() === '' ? null : Number(statementText);
  const difference = entered == null ? null : entered - adjusted;
  const status = entered == null ? null : difference === 0;

  async function handleSave() {
    if (!data) return;
    setSaving(true);
    try {
      await saveReconciliation({
        kind: 'Bank',
        asOfDate: asOf,
        refId: accountId || null,
        refName: selected ? selected.accountName : 'All bank accounts',
        bookBalance,
        depositsInTransit: deposits,
        outstandingIssued: issued,
        closingBalance: 0,
        adjustments: adj,
        enteredBalance: entered ?? 0,
        isReconciled: status === true,
      });
      await queryClient.invalidateQueries({ queryKey: ['reconciliation-saved'] });
      clear();
    } catch (err) {
      fail(err);
    } finally {
      setSaving(false);
    }
  }

  async function handleDelete(id: string) {
    try {
      await deleteReconciliation(id);
      await queryClient.invalidateQueries({ queryKey: ['reconciliation-saved'] });
    } catch (err) {
      fail(err);
    }
  }

  function loadSaved(r: ReconciliationSavedDto) {
    setAsOf(r.asOfDate);
    setAccountId(r.refId ?? '');
    setAdjText(toText(r.adjustments));
    setStatementText(toText(r.enteredBalance));
    setSavedOpen(false);
  }

  return (
    <div className="txn-page">
      <PageActionBar title="Bank Reconciliation">
        <button type="button" className="btn btn-primary" onClick={() => setGen((g) => g + 1)} disabled={resultQuery.isLoading}>
          Generate
        </button>
        <button type="button" className="btn" onClick={handleSave} disabled={saving || !data}>
          {saving ? 'Saving…' : 'Save'}
        </button>
        <button type="button" className="btn" onClick={() => setSavedOpen(true)}>
          Load / View
        </button>
        <button type="button" className="btn" onClick={() => window.print()} disabled={!data}>
          Print
        </button>
      </PageActionBar>

      <div className="toolbar no-print" style={{ marginBottom: 12 }}>
        <label className="muted" style={{ fontSize: 12 }}>
          Bank Account
          <select className="select-sm" style={{ marginLeft: 6, padding: '8px 10px' }} value={accountId} onChange={(e) => { setAccountId(e.target.value); setStatementText(''); }}>
            <option value="">All bank accounts</option>
            {accounts.map((a) => (
              <option key={a.accountId} value={a.accountId}>
                {a.accountName}
              </option>
            ))}
          </select>
        </label>
        <label className="muted" style={{ fontSize: 12 }}>
          As on
          <input type="date" className="input" style={{ width: 150, padding: '8px 10px', marginLeft: 6 }} value={asOf} onChange={(e) => { setAsOf(e.target.value); setStatementText(''); }} />
          <input className="input" style={{ width: 128, padding: '8px 10px', marginLeft: 6, color: 'var(--text-faint)' }} readOnly value={isoToBsStr(asOf)} title="Bikram Sambat" />
        </label>
      </div>

      <Banner banner={banner} onClear={clear} />

      {resultQuery.isLoading ? (
        <div className="card">
          <div className="empty-state">
            <span className="spinner" />
          </div>
        </div>
      ) : data ? (
        <div className="print-recon">
          <div style={{ marginBottom: 12, textAlign: 'center' }}>
            <div style={{ fontWeight: 700, fontSize: 16 }}>Bank Reconciliation</div>
            <div className="muted" style={{ fontSize: 12 }}>
              {selected ? selected.accountName : 'All bank accounts'} — {formatDate(data.asOfDate)} ({isoToBsStr(data.asOfDate)})
            </div>
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginBottom: 12 }}>
            <div className="card">
              <div className="card-title" style={{ marginBottom: 10 }}>Reconciliation statement</div>
              <table>
                <thead>
                  <tr>
                    <th style={{ width: '60%' }}>Particulars</th>
                    <th style={{ textAlign: 'right' }}>Amount</th>
                  </tr>
                </thead>
                <tbody>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>Bank Book Balance (Dr)</td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }} className="tabular">{formatRs(bookBalance)}</td>
                  </tr>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>
                      Less: Deposits in transit
                      <div className="muted" style={{ fontSize: 11 }}>Cheques banked by us but not yet credited by the bank</div>
                    </td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }} className="tabular">{formatRs(-deposits)}</td>
                  </tr>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>
                      Add / Less: Other adjustments
                      <div className="muted" style={{ fontSize: 11 }}>Bank charges, interest, direct deposits, transfers</div>
                    </td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }} className="tabular">{formatRs(adj)}</td>
                  </tr>
                  <tr>
                    <td style={{ padding: '10px 12px', fontWeight: 700 }}>Adjusted Balance</td>
                    <td style={{ textAlign: 'right', padding: '10px 12px', fontWeight: 700 }} className="tabular">{formatRs(adjusted)}</td>
                  </tr>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>Bank Statement Balance</td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }} className="tabular">{entered == null ? '—' : formatRs(entered)}</td>
                  </tr>
                  <tr>
                    <td style={{ padding: '10px 12px', fontWeight: 700 }}>Difference</td>
                    <td style={{ textAlign: 'right', padding: '10px 12px', fontWeight: 700 }} className="tabular">{difference == null ? '—' : formatRs(difference)}</td>
                  </tr>
                </tbody>
                <tfoot>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>Status</td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }}>
                      {status == null ? (
                        <span className="badge badge-neutral">Enter statement balance</span>
                      ) : status ? (
                        <span className="badge badge-success">✓ Reconciled</span>
                      ) : (
                        <span className="badge badge-danger">✗ Unreconciled</span>
                      )}
                    </td>
                  </tr>
                </tfoot>
              </table>
              <p className="muted" style={{ fontSize: 12, marginTop: 8 }}>
                Outstanding issued cheques ({issuedRows.length}, Rs. {formatRs(issued)}) stay in the Cheques Issued liability and are in neither book until the vendor presents them.
              </p>
            </div>

            <div className="card">
              <div className="card-title" style={{ marginBottom: 10 }}>Bank accounts</div>
              {data.accounts.length === 0 ? (
                <div className="empty-state" style={{ padding: 30 }}>No bank accounts found.</div>
              ) : (
                <div className="scroll-x">
                  <table>
                    <thead>
                      <tr>
                        <th>Account</th>
                        <th style={{ textAlign: 'right' }}>Balance</th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.accounts.map((a) => (
                        <tr key={a.accountId}>
                          <td>{a.accountName}</td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(a.balance)}</td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot>
                      <tr>
                        <td>Total</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{formatRs(data.bookBalance)}</td>
                      </tr>
                    </tfoot>
                  </table>
                </div>
              )}
            </div>
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
            <div className="card">
              <div className="card-title" style={{ marginBottom: 10 }}>Deposits in transit ({depositRows.length})</div>
              {depositRows.length === 0 ? (
                <div className="empty-state" style={{ padding: 24 }}>No un-cleared deposits as of {formatDate(data.asOfDate)}.</div>
              ) : (
                <div className="scroll-x">
                  <table>
                    <thead>
                      <tr>
                        <th>Ref</th>
                        <th>Bank / Cheque No.</th>
                        <th style={{ textAlign: 'right' }}>Amount</th>
                      </tr>
                    </thead>
                    <tbody>
                      {depositRows.map((c) => (
                        <tr key={c.chequeId}>
                          <td>
                            {c.reference}
                            {c.chequeDate && <div className="muted" style={{ fontSize: 11 }}>{formatDate(c.chequeDate)}</div>}
                          </td>
                          <td>
                            {c.bankName}
                            <div className="muted" style={{ fontSize: 11 }}>#{c.chequeNumber}</div>
                          </td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(c.amount)}</td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot>
                      <tr>
                        <td colSpan={2}>Total</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{formatRs(deposits)}</td>
                      </tr>
                    </tfoot>
                  </table>
                </div>
              )}
            </div>

            <div className="card">
              <div className="card-title" style={{ marginBottom: 10 }}>Outstanding issued cheques ({issuedRows.length})</div>
              {issuedRows.length === 0 ? (
                <div className="empty-state" style={{ padding: 24 }}>No outstanding issued cheques as of {formatDate(data.asOfDate)}.</div>
              ) : (
                <div className="scroll-x">
                  <table>
                    <thead>
                      <tr>
                        <th>Payee</th>
                        <th>Bank / Cheque No.</th>
                        <th style={{ textAlign: 'right' }}>Amount</th>
                      </tr>
                    </thead>
                    <tbody>
                      {issuedRows.map((c) => (
                        <tr key={c.chequeId}>
                          <td>
                            {c.reference}
                            {c.chequeDate && <div className="muted" style={{ fontSize: 11 }}>{formatDate(c.chequeDate)}</div>}
                          </td>
                          <td>
                            {c.bankName}
                            <div className="muted" style={{ fontSize: 11 }}>#{c.chequeNumber}</div>
                          </td>
                          <td style={{ textAlign: 'right' }} className="tabular">{formatRs(c.amount)}</td>
                        </tr>
                      ))}
                    </tbody>
                    <tfoot>
                      <tr>
                        <td colSpan={2}>Total</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{formatRs(issued)}</td>
                      </tr>
                    </tfoot>
                  </table>
                </div>
              )}
            </div>
          </div>
        </div>
      ) : (
        <div className="card">
          <div className="empty-state" style={{ padding: 30 }}>Could not load the bank reconciliation.</div>
        </div>
      )}

      {savedOpen && (
        <Modal title="Saved Bank Reconciliations" onClose={() => setSavedOpen(false)} width={860}>
          {savedQuery.isLoading ? (
            <div className="pending-state">
              <span className="spinner" />
            </div>
          ) : savedQuery.data && savedQuery.data.length > 0 ? (
            <div className="scroll-x">
              <table>
                <thead>
                  <tr>
                    <th>As on</th>
                    <th>Bank account</th>
                    <th style={{ textAlign: 'right' }}>Book balance</th>
                    <th style={{ textAlign: 'right' }}>Statement</th>
                    <th style={{ textAlign: 'right' }}>Diff</th>
                    <th>Status</th>
                    <th>Saved</th>
                    <th style={{ width: 150 }}></th>
                  </tr>
                </thead>
                <tbody>
                  {savedQuery.data.map((r) => (
                    <tr key={r.id}>
                      <td>{formatDate(r.asOfDate)}</td>
                      <td>{r.refName ?? '—'}</td>
                      <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.bookBalance)}</td>
                      <td style={{ textAlign: 'right' }} className="tabular">{r.enteredBalance ? formatRs(r.enteredBalance) : '—'}</td>
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {r.enteredBalance ? formatRs(r.enteredBalance - (r.bookBalance - r.depositsInTransit + r.adjustments)) : '—'}
                      </td>
                      <td>
                        <span className={`badge ${r.isReconciled ? 'badge-success' : 'badge-danger'}`}>{r.isReconciled ? '✓ Reconciled' : '✗ Unreconciled'}</span>
                      </td>
                      <td style={{ fontSize: 12 }}>
                        {r.savedBy ?? ''}
                        <div className="muted" style={{ fontSize: 11 }}>{new Date(r.savedAtUtc).toLocaleString()}</div>
                      </td>
                      <td>
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button type="button" className="btn" style={{ padding: '5px 10px', fontSize: 11 }} onClick={() => loadSaved(r)}>
                            Load
                          </button>
                          <button type="button" className="btn" style={{ padding: '5px 10px', fontSize: 11, color: 'var(--danger)' }} onClick={() => handleDelete(r.id)}>
                            Delete
                          </button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <div className="empty-state" style={{ padding: 30 }}>No saved bank reconciliations yet.</div>
          )}
        </Modal>
      )}
    </div>
  );
}
