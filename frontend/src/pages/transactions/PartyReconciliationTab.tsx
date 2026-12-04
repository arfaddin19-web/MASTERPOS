import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { getBalanceConfirmationDetail } from '../../api/reports';
import { deleteReconciliation, listReconciliations, saveReconciliation } from '../../api/reconciliation';
import { listParties } from '../../api/masters';
import type { PartyDto } from '../../api/types';
import type { ReconciliationSavedDto } from '../../api/reconciliation';
import { Banner, Modal, PageActionBar, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { isoToBsStr } from '../../lib/nepaliDate';

function toText(value: number | null | undefined): string {
  return value == null || value === 0 ? '' : String(Math.round(value * 100) / 100);
}

export function PartyReconciliationTab() {
  const { banner, clear, fail } = useBanner();
  const queryClient = useQueryClient();
  const [asOf, setAsOf] = useState(todayIso());
  const [customers, setCustomers] = useState(false);
  const [suppliers, setSuppliers] = useState(false);
  const [partyOpen, setPartyOpen] = useState(false);
  const [partyFocus, setPartyFocus] = useState(false);
  const [partySearch, setPartySearch] = useState('');
  const [selectedPartyId, setSelectedPartyId] = useState<string | null>(null);
  const [selectedParty, setSelectedParty] = useState<PartyDto | null>(null);
  const [theirsText, setTheirsText] = useState('');
  const [gen, setGen] = useState(0);
  const [savedOpen, setSavedOpen] = useState(false);
  const [saving, setSaving] = useState(false);

  const partiesQuery = useQuery({ queryKey: ['parties-all'], queryFn: () => listParties() });
  const parties = partiesQuery.data ?? [];

  const detailQuery = useQuery({
    queryKey: ['party-reconciliation-detail', asOf, gen, selectedPartyId],
    queryFn: () => getBalanceConfirmationDetail(asOf, selectedPartyId!),
    enabled: !!selectedPartyId,
  });

  const savedQuery = useQuery({
    queryKey: ['reconciliation-saved', 'Party'],
    queryFn: () => listReconciliations('Party'),
    enabled: savedOpen,
  });

  const detail = detailQuery.data;

  const isCustomer = (p: PartyDto) => p.partyType === 'Customer' || p.partyType === 'Both';
  const isSupplier = (p: PartyDto) => p.partyType === 'Supplier' || p.partyType === 'Both';

  const optionParties = parties.filter((p) => {
    if (customers && suppliers) return true;
    if (customers) return isCustomer(p);
    if (suppliers) return isSupplier(p);
    return true;
  });

  const searchText = partySearch.trim().toLowerCase();
  const shownParties = searchText ? optionParties.filter((p) => p.name.toLowerCase().includes(searchText)) : optionParties;

  const theirs = theirsText.trim() === '' ? null : Number(theirsText);
  const closing = detail?.closingBalance ?? 0;
  const difference = theirs == null || !detail ? null : closing - theirs;
  const status = difference == null ? null : difference === 0;

  const inputLabel = partyFocus ? partySearch : selectedParty ? `${selectedParty.name} (${selectedParty.partyType})` : '';

  async function handleSave() {
    if (!detail || !selectedPartyId) return;
    setSaving(true);
    try {
      await saveReconciliation({
        kind: 'Party',
        asOfDate: asOf,
        refId: selectedPartyId,
        refName: selectedParty?.name ?? detail.partyName,
        bookBalance: 0,
        depositsInTransit: 0,
        outstandingIssued: 0,
        closingBalance: closing,
        adjustments: 0,
        enteredBalance: theirs ?? 0,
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
    const party = parties.find((p) => p.id === r.refId) ?? null;
    setAsOf(r.asOfDate);
    setSelectedParty(party);
    setSelectedPartyId(party?.id ?? null);
    setTheirsText(toText(r.enteredBalance));
    setSavedOpen(false);
  }

  return (
    <div className="txn-page">
      <PageActionBar title="Party Reconciliation">
        <button
          type="button"
          className="btn btn-primary"
          onClick={() => setGen((g) => g + 1)}
          disabled={!selectedPartyId || detailQuery.isLoading}
        >
          Generate
        </button>
        <button type="button" className="btn" onClick={handleSave} disabled={saving || !detail}>
          {saving ? 'Saving…' : 'Save'}
        </button>
        <button type="button" className="btn" onClick={() => setSavedOpen(true)}>
          Load / View
        </button>
        <button type="button" className="btn" onClick={() => window.print()} disabled={!detail}>
          Print
        </button>
      </PageActionBar>

      <div className="toolbar no-print" style={{ marginBottom: 12 }}>
        <div className="bc-toggle-row">
          <span className="muted" style={{ fontSize: 12 }}>Parties</span>
          <button
            type="button"
            role="checkbox"
            aria-checked={customers}
            className={`bc-toggle${customers ? ' on' : ''}`}
            onClick={() => setCustomers(!customers)}
          >
            {customers ? '☑' : '☐'} Customers
          </button>
          <button
            type="button"
            role="checkbox"
            aria-checked={suppliers}
            className={`bc-toggle${suppliers ? ' on' : ''}`}
            onClick={() => setSuppliers(!suppliers)}
          >
            {suppliers ? '☑' : '☐'} Suppliers
          </button>
        </div>

        <div className="bc-party-pick">
          <div className="rf-customer">
            <div className="rf-customer-input">
              <input
                className="input"
                style={{ padding: '8px 10px' }}
                placeholder="Search party…"
                value={inputLabel}
                onFocus={() => {
                  setPartyFocus(true);
                  setPartyOpen(true);
                }}
                onBlur={() =>
                  window.setTimeout(() => {
                    setPartyFocus(false);
                    setPartyOpen(false);
                    setPartySearch('');
                  }, 150)
                }
                onChange={(e) => {
                  setPartySearch(e.target.value);
                  setPartyOpen(true);
                }}
              />
              {selectedParty && (
                <button
                  type="button"
                  className="rf-customer-clear"
                  aria-label="Clear party"
                  onMouseDown={(e) => {
                    e.preventDefault();
                    setSelectedParty(null);
                    setSelectedPartyId(null);
                    setTheirsText('');
                  }}
                >
                  ✕
                </button>
              )}
            </div>
            {partyOpen && (
              <div className="bc-party-list">
                {shownParties.length === 0 && (
                  <div className="rf-customer-empty">
                    {optionParties.length === 0 ? 'No parties match the selected party ticks.' : `No party named “${partySearch.trim()}”.`}
                  </div>
                )}
                {shownParties.map((p) => (
                  <button
                    key={p.id}
                    type="button"
                    className={`bc-party-opt${selectedPartyId === p.id ? ' on' : ''}`}
                    onMouseDown={(e) => {
                      e.preventDefault();
                      setSelectedParty(p);
                      setSelectedPartyId(p.id);
                      setPartySearch('');
                      setTheirsText('');
                      setPartyOpen(false);
                    }}
                  >
                    <span className="bc-party-tick">{selectedPartyId === p.id ? '☑' : '☐'}</span>
                    <span className="bc-party-name">{p.name}</span>
                    {p.phone && <span className="rf-customer-phone">{p.phone}</span>}
                  </button>
                ))}
              </div>
            )}
          </div>
        </div>

        <label className="muted" style={{ fontSize: 12 }}>
          As on
          <input type="date" className="input" style={{ width: 150, padding: '8px 10px', marginLeft: 6 }} value={asOf} onChange={(e) => setAsOf(e.target.value)} />
          <input className="input" style={{ width: 128, padding: '8px 10px', marginLeft: 6, color: 'var(--text-faint)' }} readOnly value={isoToBsStr(asOf)} title="Bikram Sambat" />
        </label>
      </div>

      <Banner banner={banner} onClear={clear} />

      {!selectedPartyId ? (
        <div className="card">
          <div className="empty-state" style={{ padding: 40 }}>
            Pick a party to reconcile. The statement shows the balance per our books; enter the party's confirmed balance to compare.
          </div>
        </div>
      ) : detailQuery.isLoading ? (
        <div className="card">
          <div className="empty-state">
            <span className="spinner" />
          </div>
        </div>
      ) : detail ? (
        <div className="print-recon">
          <div style={{ marginBottom: 12, textAlign: 'center' }}>
            <div style={{ fontWeight: 700, fontSize: 16 }}>Party Reconciliation</div>
            <div className="muted" style={{ fontSize: 12 }}>
              {detail.partyName} ({detail.partyType}) — {formatDate(detail.asOfDate)} ({isoToBsStr(detail.asOfDate)})
            </div>
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: '1.4fr 1fr', gap: 12 }}>
            <div className="card">
              <div className="card-title" style={{ marginBottom: 10 }}>Party statement</div>
              <div className="scroll-x">
                <table>
                  <thead>
                    <tr>
                      <th>Date</th>
                      <th>Reference</th>
                      <th>Particulars</th>
                      <th style={{ textAlign: 'right' }}>Debit</th>
                      <th style={{ textAlign: 'right' }}>Credit</th>
                      <th style={{ textAlign: 'right' }}>Balance</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr>
                      <td colSpan={5}>Opening Balance</td>
                      <td style={{ textAlign: 'right' }} className="tabular">{formatRs(detail.openingBalance)}</td>
                    </tr>
                    {detail.lines.map((l) => (
                      <tr key={l.sourceId}>
                        <td>{formatDate(l.date)}</td>
                        <td>{l.reference}</td>
                        <td>{l.narration ?? ''}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{l.debit ? formatRs(l.debit) : ''}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{l.credit ? formatRs(l.credit) : ''}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{formatRs(l.balance)}</td>
                      </tr>
                    ))}
                    <tr>
                      <td colSpan={5} style={{ fontWeight: 700 }}>
                        Balance as on {formatDate(detail.asOfDate)}
                      </td>
                      <td style={{ textAlign: 'right', fontWeight: 700 }} className="tabular">{formatRs(detail.closingBalance)}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>

            <div className="card">
              <div className="card-title" style={{ marginBottom: 10 }}>Reconciliation</div>
              <table>
                <tbody>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>
                      Balance as per our books
                      <div className="muted" style={{ fontSize: 11 }}>{detail.closingBalance !== 0 ? (detail.closingBalance > 0 ? 'Debtor (they owe us)' : 'Creditor (we owe them)') : 'Nil balance'}</div>
                    </td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }} className="tabular">{formatRs(closing)}</td>
                  </tr>
                  <tr>
                    <td style={{ padding: '10px 12px' }}>Balance as per party's books</td>
                    <td style={{ textAlign: 'right', padding: '10px 12px' }} className="tabular">{theirs == null ? '—' : formatRs(theirs)}</td>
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
                        <span className="badge badge-neutral">Enter party balance</span>
                      ) : status ? (
                        <span className="badge badge-success">✓ Reconciled</span>
                      ) : (
                        <span className="badge badge-danger">✗ Difference found</span>
                      )}
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>
          </div>
        </div>
      ) : (
        <div className="card">
          <div className="empty-state" style={{ padding: 30 }}>Could not load the party statement.</div>
        </div>
      )}

      {savedOpen && (
        <Modal title="Saved Party Reconciliations" onClose={() => setSavedOpen(false)} width={860}>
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
                    <th>Party</th>
                    <th style={{ textAlign: 'right' }}>Our balance</th>
                    <th style={{ textAlign: 'right' }}>Party balance</th>
                    <th style={{ textAlign: 'right' }}>Diff</th>
                    <th>Status</th>
                    <th>Saved</th>
                    <th style={{ width: 150 }}></th>
                  </tr>
                </thead>
                <tbody>
                  {savedQuery.data.map((r) => {
                    const diff = r.enteredBalance ? r.closingBalance - r.enteredBalance : null;
                    return (
                      <tr key={r.id}>
                        <td>{formatDate(r.asOfDate)}</td>
                        <td>{r.refName ?? '—'}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.closingBalance)}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{r.enteredBalance ? formatRs(r.enteredBalance) : '—'}</td>
                        <td style={{ textAlign: 'right' }} className="tabular">{diff == null ? '—' : formatRs(diff)}</td>
                        <td>
                          <span className={`badge ${r.isReconciled ? 'badge-success' : 'badge-danger'}`}>{r.isReconciled ? '✓ Reconciled' : '✗ Difference'}</span>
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
                    );
                  })}
                </tbody>
              </table>
            </div>
          ) : (
            <div className="empty-state" style={{ padding: 30 }}>No saved party reconciliations yet.</div>
          )}
        </Modal>
      )}
    </div>
  );
}
