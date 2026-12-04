import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { getBalanceConfirmation, getBalanceConfirmationDetail } from '../../api/reports';
import { getCompanyProfile } from '../../api/settings';
import { listParties } from '../../api/masters';
import type { PartyDto } from '../../api/types';
import { Banner, Modal, useBanner } from '../../components/Shared';
import { formatDate, formatRs, todayIso } from '../../lib/format';
import { formatBsDateShort, isoToBsStr } from '../../lib/nepaliDate';

const BALANCE_FILTERS = [
  { value: 'nonzero', label: 'Non-zero balance' },
  { value: 'all', label: 'All balances' },
];

interface QueryParams {
  asOf: string;
  customers: boolean;
  suppliers: boolean;
  filter: string;
  partyIds: string[];
}

export function BalanceConfirmationTab() {
  const { banner, clear } = useBanner();
  const [asOf, setAsOf] = useState(todayIso());
  const [customers, setCustomers] = useState(false);
  const [suppliers, setSuppliers] = useState(false);
  const [filter, setFilter] = useState('nonzero');
  const [partyDropOpen, setPartyDropOpen] = useState(false);
  const [partyDropFocus, setPartyDropFocus] = useState(false);
  const [partySearch, setPartySearch] = useState('');
  const [allCheck, setAllCheck] = useState(true);
  const [selectedPartyIds, setSelectedPartyIds] = useState<string[]>([]);
  const [query, setQuery] = useState<QueryParams>({ asOf: todayIso(), customers: false, suppliers: false, filter: 'nonzero', partyIds: [] });
  const [selected, setSelected] = useState<string | null>(null);

  const partiesQuery = useQuery({ queryKey: ['parties-all'], queryFn: () => listParties() });
  const parties = partiesQuery.data ?? [];

  const resultQuery = useQuery({
    queryKey: ['balance-confirmation', query],
    queryFn: () => getBalanceConfirmation(query.asOf, query.customers, query.suppliers, query.filter, query.partyIds),
    enabled: !!query,
  });

  const detailQuery = useQuery({
    queryKey: ['balance-confirmation-detail', query?.asOf, selected],
    queryFn: () => getBalanceConfirmationDetail(query!.asOf, selected!),
    enabled: !!query && !!selected,
  });

  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });

  const rows = resultQuery.data?.rows ?? [];
  const totalReceivable = resultQuery.data?.totalReceivable ?? 0;
  const totalPayable = resultQuery.data?.totalPayable ?? 0;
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

  function toggleRole(nextCustomers: boolean, nextSuppliers: boolean) {
    setCustomers(nextCustomers);
    setSuppliers(nextSuppliers);
    setAllCheck(true);
    setSelectedPartyIds([]);
  }

  function toggleParty(p: PartyDto) {
    const on = selectedPartyIds.includes(p.id);
    if (on) {
      const remaining = selectedPartyIds.filter((id) => id !== p.id);
      if (remaining.length === 0) {
        setAllCheck(true);
        setSelectedPartyIds([]);
      } else {
        setSelectedPartyIds(remaining);
      }
    } else {
      setAllCheck(false);
      setSelectedPartyIds([...selectedPartyIds, p.id]);
    }
  }

  function generate() {
    setQuery({
      asOf,
      customers,
      suppliers,
      filter,
      partyIds: allCheck ? [] : selectedPartyIds,
    });
  }

  const dropLabel =
    allCheck || selectedPartyIds.length === 0
      ? `All parties${optionParties.length ? ` (${optionParties.length})` : ''}`
      : `${selectedPartyIds.length} selected`;

  const balanceLabel = (net: number) => (net > 0 ? 'Debtor' : net < 0 ? 'Creditor' : '—');

  return (
    <>
      <div className="toolbar" style={{ marginBottom: 12 }}>
        <div className="bc-filter">
          <div className="bc-toggle-row">
            <span className="muted" style={{ fontSize: 12 }}>Parties</span>
            <button type="button" role="checkbox" aria-checked={customers} className={`bc-toggle${customers ? ' on' : ''}`} onClick={() => toggleRole(!customers, suppliers)}>
              {customers ? '☑' : '☐'} Customers
            </button>
            <button type="button" role="checkbox" aria-checked={suppliers} className={`bc-toggle${suppliers ? ' on' : ''}`} onClick={() => toggleRole(customers, !suppliers)}>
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
                  value={partyDropFocus ? partySearch : dropLabel}
                  onFocus={() => {
                    setPartyDropFocus(true);
                    setPartyDropOpen(true);
                  }}
                  onBlur={() =>
                    window.setTimeout(() => {
                      setPartyDropFocus(false);
                      setPartyDropOpen(false);
                      setPartySearch('');
                    }, 150)
                  }
                  onChange={(e) => {
                    setPartySearch(e.target.value);
                    setPartyDropOpen(true);
                  }}
                />
                <button
                  type="button"
                  className="rf-customer-clear"
                  aria-label="Reset party selection"
                  onMouseDown={(e) => {
                    e.preventDefault();
                    setAllCheck(true);
                    setSelectedPartyIds([]);
                    setPartySearch('');
                  }}
                >
                  ✕
                </button>
              </div>
              {partyDropOpen && (
                <div className="bc-party-list">
                  <button
                    type="button"
                    className={`bc-party-opt${allCheck ? ' on' : ''}`}
                    onMouseDown={(e) => {
                      e.preventDefault();
                      setAllCheck(true);
                      setSelectedPartyIds([]);
                      setPartySearch('');
                      setPartyDropOpen(false);
                    }}
                  >
                    <span className="bc-party-tick">{allCheck ? '☑' : '☐'}</span>
                    <span className="bc-party-name">All parties</span>
                    {optionParties.length > 0 && <span className="rf-customer-phone">{optionParties.length}</span>}
                  </button>
                  <div className="bc-party-divider" />
                  {shownParties.length === 0 && (
                    <div className="rf-customer-empty">
                      {optionParties.length === 0 ? 'No parties match the selected party ticks.' : `No party named “${partySearch.trim()}”.`}
                    </div>
                  )}
                  {shownParties.map((p) => {
                    const on = allCheck || selectedPartyIds.includes(p.id);
                    return (
                      <button
                        key={p.id}
                        type="button"
                        className={`bc-party-opt${on ? ' on' : ''}`}
                        onMouseDown={(e) => {
                          e.preventDefault();
                          toggleParty(p);
                        }}
                      >
                        <span className="bc-party-tick">{on ? '☑' : '☐'}</span>
                        <span className="bc-party-name">{p.name}</span>
                        {p.phone && <span className="rf-customer-phone">{p.phone}</span>}
                      </button>
                    );
                  })}
                </div>
              )}
            </div>
          </div>

          <label className="muted" style={{ fontSize: 12 }}>
            Balance
            <select className="select-sm" style={{ marginLeft: 6 }} value={filter} onChange={(e) => setFilter(e.target.value)}>
              {BALANCE_FILTERS.map((f) => (
                <option key={f.value} value={f.value}>
                  {f.label}
                </option>
              ))}
            </select>
          </label>

          <label className="muted" style={{ fontSize: 12 }}>
            As on
            <input type="date" className="input" style={{ width: 150, padding: '8px 10px', marginLeft: 6 }} value={asOf} onChange={(e) => setAsOf(e.target.value)} />
            <input className="input" style={{ width: 128, padding: '8px 10px', marginLeft: 6, color: 'var(--text-faint)' }} readOnly value={isoToBsStr(asOf)} title="Bikram Sambat" />
          </label>

          <button type="button" className="btn btn-primary" onClick={generate}>
            Generate
          </button>
        </div>
        <p className="muted" style={{ fontSize: 12, marginTop: 4 }}>
          Pick Customers/Suppliers to narrow the party list; tick individual names below to generate only those, or leave “All parties” checked.
        </p>
      </div>

      <Banner banner={banner} onClear={clear} />

      <div className="toolbar">
        <div className="chip">
          {rows.length} part{rows.length === 1 ? 'y' : 'ies'} · Receivable {formatRs(totalReceivable)} · Payable {formatRs(totalPayable)}
        </div>
      </div>

      <div className="card">
        {resultQuery.isLoading ? (
          <div className="empty-state">
            <span className="spinner" />
          </div>
        ) : rows.length === 0 ? (
          <div className="empty-state" style={{ padding: 40 }}>
            No parties match this filter as of {formatDate(query?.asOf ?? asOf)}.
          </div>
        ) : (
          <div className="scroll-x">
            <table>
              <thead>
                <tr>
                  <th>Party</th>
                  <th>Type</th>
                  <th style={{ textAlign: 'right' }}>Receivable</th>
                  <th style={{ textAlign: 'right' }}>Payable</th>
                  <th style={{ textAlign: 'right' }}>Net</th>
                  <th style={{ textAlign: 'right' }}>Age</th>
                  <th style={{ width: 90 }}></th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={r.partyId} className="row-clickable" onClick={() => setSelected(r.partyId)}>
                    <td style={{ color: '#111' }}>{r.partyName}</td>
                    <td>
                      <span className={`badge${r.net > 0 ? ' badge-danger' : r.net < 0 ? ' badge-gold' : ''}`}>{balanceLabel(r.net)}</span>
                    </td>
                    <td style={{ textAlign: 'right' }} className="tabular">{r.receivable ? formatRs(r.receivable) : '—'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{r.payable ? formatRs(r.payable) : '—'}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{formatRs(r.net)}</td>
                    <td style={{ textAlign: 'right' }} className="tabular">{r.ageDays != null ? `${r.ageDays}d` : '—'}</td>
                    <td>
                      <button
                        type="button"
                        className="btn"
                        style={{ padding: '6px 12px', fontSize: 11, width: '100%' }}
                        onClick={(e) => {
                          e.stopPropagation();
                          setSelected(r.partyId);
                        }}
                      >
                        Letter
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <td colSpan={2}>Total</td>
                  <td style={{ textAlign: 'right' }}>{formatRs(totalReceivable)}</td>
                  <td style={{ textAlign: 'right' }}>{formatRs(totalPayable)}</td>
                  <td style={{ textAlign: 'right' }}>{formatRs(totalReceivable - totalPayable)}</td>
                  <td></td>
                  <td></td>
                </tr>
              </tfoot>
            </table>
          </div>
        )}
      </div>

      {selected && (
        <Modal title={`Balance Confirmation — ${detail?.partyName ?? ''}`} onClose={() => setSelected(null)} width={780}>
          {detailQuery.isLoading || !detail ? (
            <div className="pending-state">
              <span className="spinner" />
            </div>
          ) : (
            <>
              <div className="print-letter">
                <div className="bc-letter-head">
                  <div className="bc-letter-company">{profileQuery.data?.companyName ?? ''}</div>
                  <div className="bc-letter-meta">
                    {[profileQuery.data?.address, profileQuery.data?.city].filter(Boolean).join(', ')}
                    {profileQuery.data?.phone ? ` · ${profileQuery.data.phone}` : ''}
                    {profileQuery.data?.taxRegistrationType === 'Vat' ? profileQuery.data?.vatRegistrationNumber : profileQuery.data?.panNumber ? ` · Vat/Pan: ${profileQuery.data.panNumber}` : ''}
                  </div>
                </div>

                <div className="bc-letter-title">BALANCE CONFIRMATION</div>
                <div className="bc-letter-sub">
                  As on {formatDate(detail.asOfDate)} ({formatBsDateShort(detail.asOfDate)})
                </div>

                <div className="bc-letter-to">
                  <div>To,</div>
                  <div className="bc-letter-party">{detail.partyName}</div>
                  {detail.address && <div>{detail.address}</div>}
                  <div>
                    {detail.phone ? `${detail.phone}` : ''}
                    {detail.phone && detail.vatOrPanNumber ? ' · ' : ''}
                    {detail.vatOrPanNumber ? `Vat/Pan: ${detail.vatOrPanNumber}` : ''}
                  </div>
                </div>

                <p className="bc-letter-body">
                  As per our records, the outstanding balance between us as of the above date is{' '}
                  <strong>
                    {formatRs(Math.abs(detail.closingBalance))} ({detail.closingBalance < 0 ? 'Creditor' : 'Debtor'})
                  </strong>
                  . Kindly confirm the correctness of the balance shown below. If you find any discrepancy, please report it to
                  us within 15 days.
                </p>

                <table className="bc-letter-table">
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
                      <td style={{ textAlign: 'right' }} className="tabular">
                        {formatRs(detail.openingBalance)}
                      </td>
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
                      <td style={{ textAlign: 'right', fontWeight: 700 }} className="tabular">
                        {formatRs(detail.closingBalance)}
                      </td>
                    </tr>
                  </tbody>
                </table>

                <div className="bc-letter-confirm">
                  <div>
                    <span className="bc-letter-check">☐</span> Confirmed — balance is correct
                  </div>
                  <div>
                    <span className="bc-letter-check">☐</span> Discrepancy found — details enclosed
                  </div>
                  <div className="bc-letter-sign">
                    <div>Signature (Party)</div>
                    <div>Signature (Accountant)</div>
                  </div>
                </div>
              </div>

              <div className="bc-letter-actions">
                <button type="button" className="btn btn-primary" onClick={() => window.print()}>
                  Print
                </button>
                <button type="button" className="btn" onClick={() => setSelected(null)}>
                  Close
                </button>
              </div>
            </>
          )}
        </Modal>
      )}
    </>
  );
}