import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { AppShell } from '../../components/AppShell';
import { Banner, useBanner, Modal } from '../../components/Shared';
import {
  getFolioForStay,
  getRoomBoard,
  postFolioCharge,
  addFolioPayment,
  settleFolio,
  voidFolioCharge,
  refundFolioPayment,
  voidFolio,
  refundFolioExcess,
  extendRoomStay,
  moveRoomStay,
  createMasterFolio,
  unlinkFolioFromMaster,
  FOLIO_CHARGE_TYPES,
  FOLIO_PAYMENT_MODES,
  FOLIO_PAYMENT_MODE_LABELS,
} from '../../api/hotel';
import { listParties } from '../../api/masters';

function money(n: number) {
  return n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

function day(s: string) {
  return new Date(`${s}T00:00:00`).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
}

/** Front Desk — Guest bill (folio). Posts charges, takes payments and settles
 *  the stay (Settle &amp; check out). */
export function FolioPage() {
  const { stayId } = useParams<{ stayId: string }>();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const folioQuery = useQuery({
    queryKey: ['folio-stay', stayId],
    queryFn: () => getFolioForStay(stayId!),
    enabled: !!stayId,
  });
  const folio = folioQuery.data;
  const open = folio?.status === 'Open';

  const [chargeType, setChargeType] = useState('Other');
  const [chargeDesc, setChargeDesc] = useState('');
  const [chargeQty, setChargeQty] = useState('1');
  const [chargeRate, setChargeRate] = useState('');
  const [payMode, setPayMode] = useState('Cash');
  const [payAmount, setPayAmount] = useState('');
  const [payRef, setPayRef] = useState('');
  const [companyPartyId, setCompanyPartyId] = useState('');
  const [moveMode, setMoveMode] = useState(false);

  // The city-ledger account for a "Company" tender — fetched only when the
  // chip is picked.
  const companiesQuery = useQuery({
    queryKey: ['parties-customer'],
    queryFn: () => listParties({ partyType: 'Customer', activeOnly: true }),
    enabled: !!folio && open && payMode === 'Company',
  });
  const companyTenderNeedsParty = payMode === 'Company' && !companyPartyId;

  // Vacant rooms for the move picker — only fetched while picking.
  const boardQuery = useQuery({ queryKey: ['frontdesk-room-board'], queryFn: getRoomBoard, enabled: moveMode });
  const vacantRooms = (boardQuery.data ?? []).filter((r) => r.occupancy === 'Vacant' && r.roomNumber !== folio?.roomNumber);

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['folio-stay', stayId] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-stays'] });
    queryClient.invalidateQueries({ queryKey: ['frontdesk-room-board'] });
    queryClient.invalidateQueries({ queryKey: ['hotel-folios'] });
  };

  const addCharge = useMutation({
    mutationFn: () => postFolioCharge(folio!.id, {
      chargeType,
      description: chargeDesc.trim(),
      quantity: Number(chargeQty) || 1,
      unitPrice: Number(chargeRate) || 0,
    }),
    onSuccess: () => { invalidate(); succeed('Charge posted.'); setChargeDesc(''); setChargeRate(''); setChargeQty('1'); },
    onError: fail,
  });

  const addPayment = useMutation({
    mutationFn: () => addFolioPayment(folio!.id, {
      paymentMode: payMode,
      amount: Number(payAmount) || 0,
      reference: payRef.trim() || null,
      companyPartyId: payMode === 'Company' ? companyPartyId || null : null,
    }),
    onSuccess: () => { invalidate(); succeed('Payment recorded.'); setPayAmount(''); setPayRef(''); },
    onError: fail,
  });

  const settle = useMutation({
    mutationFn: () => settleFolio(folio!.id, {
      paymentMode: payMode,
      amount: Number(payAmount) || 0,
      reference: payRef.trim() || null,
      minibarChecked: folio!.minibarCheckRequired,
      companyPartyId: payMode === 'Company' ? companyPartyId || null : null,
    }),
    onSuccess: () => { invalidate(); succeed('Bill settled and guest checked out.'); navigate('/front-desk/check-out'); },
    onError: fail,
  });

  // Corrections: a reason is mandatory (it lands on the reversal row and in
  // the audit trail). Replaces the old native window.prompt (QA UI-002 —
  // unstyled, unvalidated, Esc dismissed it silently and the void then did
  // nothing): the modal refuses an empty reason BEFORE the mutation fires,
  // so the operator always sees what they are confirming.
  type ReasonKind = 'void-charge' | 'refund-excess' | 'refund-payment' | 'void-folio';
  const [reasonDlg, setReasonDlg] = useState<{ kind: ReasonKind; chargeId?: string; paymentId?: string } | null>(null);
  const [reasonText, setReasonText] = useState('');
  const REASON_META: Record<ReasonKind, { title: string; hint: string; submit: string }> = {
    'void-charge': { title: 'Void charge', hint: 'Shown on the reversal row and in the audit trail.', submit: 'Void charge' },
    'refund-excess': { title: 'Refund excess credit', hint: 'The refund posts against this bill.', submit: 'Refund' },
    'refund-payment': { title: 'Refund payment', hint: 'The refund posts as a linked reversal.', submit: 'Refund' },
    'void-folio': { title: 'Void bill', hint: 'The whole bill is reversed; the stay stays open.', submit: 'Void bill' },
  };
  const closeReasonDlg = () => { setReasonDlg(null); setReasonText(''); };
  const confirmReason = () => {
    if (!reasonDlg) return;
    const reason = reasonText.trim();
    if (!reason) return;
    switch (reasonDlg.kind) {
      case 'void-charge': voidCharge.mutate({ chargeId: reasonDlg.chargeId!, reason }); break;
      case 'refund-excess': refundExcess.mutate(reason); break;
      case 'refund-payment': refundPayment.mutate({ paymentId: reasonDlg.paymentId!, reason }); break;
      case 'void-folio': voidBill.mutate(reason); break;
    }
    closeReasonDlg();
  };

  const voidCharge = useMutation({
    mutationFn: ({ chargeId, reason }: { chargeId: string; reason: string }) => voidFolioCharge(folio!.id, chargeId, reason),
    onSuccess: () => { invalidate(); succeed('Charge voided — the reversal is on the bill.'); },
    onError: fail,
  });

  const refundPayment = useMutation({
    mutationFn: ({ paymentId, reason }: { paymentId: string; reason: string }) => refundFolioPayment(folio!.id, paymentId, reason),
    onSuccess: () => { invalidate(); succeed('Payment refunded.'); },
    onError: fail,
  });

  const voidBill = useMutation({
    mutationFn: (reason: string) => voidFolio(folio!.id, reason),
    onSuccess: () => { invalidate(); succeed('Folio voided.'); },
    onError: fail,
  });

  const refundExcess = useMutation({
    mutationFn: (reason: string) => refundFolioExcess(
      folio!.id, reason, payMode, payMode === 'Company' ? companyPartyId || null : null),
    onSuccess: () => { invalidate(); succeed('Excess refunded.'); },
    onError: fail,
  });

  // Stay changes (extend / move room) — the third leg of the stay lifecycle
  // alongside check-in and settle & check out.
  const extendStay = useMutation({
    mutationFn: (expectedCheckOut: string) => extendRoomStay(stayId!, expectedCheckOut),
    onSuccess: () => { invalidate(); succeed('Stay extended.'); },
    onError: fail,
  });

  const moveStay = useMutation({
    mutationFn: (roomId: string) => moveRoomStay(stayId!, roomId),
    onSuccess: () => { invalidate(); succeed('Guest moved.'); setMoveMode(false); },
    onError: fail,
  });

  // Group bill (master folio): create one around THIS bill, or leave an
  // existing one — joining happens from the group's own screen.
  const createGroup = useMutation({
    mutationFn: (groupName: string) => createMasterFolio({ name: groupName, folioIds: [folio!.id] }),
    onSuccess: (d) => { invalidate(); succeed(`Added to group bill "${d.master.name}".`); },
    onError: fail,
  });

  const leaveGroup = useMutation({
    mutationFn: () => unlinkFolioFromMaster(folio!.masterFolioId!, folio!.id),
    onSuccess: () => { invalidate(); succeed('Bill removed from the group.'); },
    onError: fail,
  });

  return (
    <AppShell title="Guest Bill">
      <div className="hms-page">
        <Banner banner={banner} onClear={clear} />

        {reasonDlg && (
          <Modal
            title={REASON_META[reasonDlg.kind].title}
            onClose={closeReasonDlg}
            width={440}
          >
            <p style={{ margin: '0 0 6px', fontSize: 14, lineHeight: 1.6, color: 'var(--text)' }}>
              {REASON_META[reasonDlg.kind].hint}
            </p>
            <div className="field" style={{ marginTop: 8 }}>
              <label>Reason (required)</label>
              <textarea
                className="input"
                rows={3}
                value={reasonText}
                autoFocus
                placeholder="Why is this correction being made?"
                onChange={(e) => setReasonText(e.target.value)}
                style={{ resize: 'vertical' }}
              />
            </div>
            <div style={{ display: 'flex', gap: 10, justifyContent: 'flex-end', marginTop: 14 }}>
              <button className="btn btn-ghost" onClick={closeReasonDlg}>Cancel</button>
              <button
                className="btn btn-danger"
                disabled={!reasonText.trim()}
                onClick={confirmReason}
              >
                {REASON_META[reasonDlg.kind].submit}
              </button>
            </div>
          </Modal>
        )}

        {folioQuery.isLoading ? (
          <div className="cd"><span className="spinner" /></div>
        ) : folioQuery.isError || !folio ? (
          <div className="cd">No folio for this stay.</div>
        ) : (
          <div className="cols">
            <div className="mainc">
              <div className="tp">
                <span className="doc-sub">Room {folio.roomNumber} · {folio.guestName}</span>
                <div className="tbs">
                  <span className={`pl${folio.status === 'Settled' ? ' gn' : open ? ' am' : ''}`}>{folio.status}</span>
                  {folio.roomTypeName ? <span className="pl">{folio.roomTypeName}</span> : null}
                  {folio.checkInDate && folio.expectedCheckOut ? (
                    <span className="pl">{day(folio.checkInDate)} – {day(folio.expectedCheckOut)}</span>
                  ) : null}
                  {folio.nightlyRate > 0 ? <span className="pl">{money(folio.nightlyRate)} per night</span> : null}
                  {folio.masterFolioName ? (
                    <>
                      <Link className="pl gn" style={{ marginTop: 0 }} to={`/front-desk/master-folios/${folio.masterFolioId}`}>
                        Group: {folio.masterFolioName}
                      </Link>
                      {open && folio.status === 'Open' ? (
                        <button
                          className="bt bo"
                          title="Leave the group bill"
                          disabled={leaveGroup.isPending}
                          onClick={() => {
                            if (!window.confirm('Remove this bill from the group?')) return;
                            leaveGroup.mutate();
                          }}
                        >
                          Leave group
                        </button>
                      ) : null}
                    </>
                  ) : open ? (
                    <button
                      className="bt bo"
                      title="Settle several rooms as one account"
                      disabled={createGroup.isPending}
                      onClick={() => {
                        const groupName = window.prompt('Group bill name (e.g. "Sharma Wedding — main bill"):');
                        if (groupName === null) return;
                        if (!groupName.trim()) { fail(new Error('A name is required.')); return; }
                        createGroup.mutate(groupName.trim());
                      }}
                    >
                      Group bill
                    </button>
                  ) : null}
                  {open ? (
                    <>
                      <button
                        className="bt bo"
                        title="Change the expected check-out date"
                        disabled={extendStay.isPending}
                        onClick={() => {
                          const next = window.prompt('New expected check-out (yyyy-mm-dd):', folio.expectedCheckOut ?? '');
                          if (next === null) return;
                          if (!/^\d{4}-\d{2}-\d{2}$/.test(next.trim())) { fail(new Error('Use the format yyyy-mm-dd.')); return; }
                          extendStay.mutate(next.trim());
                        }}
                      >
                        Extend stay
                      </button>
                      {moveMode ? (
                        <>
                          {vacantRooms.length === 0 ? <span className="pl">No vacant rooms</span> : null}
                          {vacantRooms.map((r) => (
                            <button key={r.roomId} className="rm" title={`Move to ${r.roomNumber}`} onClick={() => moveStay.mutate(r.roomId)}>
                              → {r.roomNumber}
                            </button>
                          ))}
                          <button className="bt bo" onClick={() => setMoveMode(false)}>Cancel</button>
                        </>
                      ) : (
                        <button className="bt bo" title="Move this guest to another room" onClick={() => setMoveMode(true)}>Move room</button>
                      )}
                    </>
                  ) : null}
                </div>
              </div>

              <div className="cd bl">
                <div className="tp" style={{ marginBottom: 8 }}>
                  <b>Bill</b>
                  <span className="ch">Opened {new Date(folio.openedAtUtc).toLocaleString()}</span>
                </div>
                <table>
                  <thead>
                    <tr>
                      <th>Item</th>
                      <th style={{ width: 60 }} className="n">Qty</th>
                      <th style={{ width: 110 }} className="n">Rate</th>
                      <th style={{ width: 120 }} className="n">Amount</th>
                      {open && <th style={{ width: 84 }} />}
                    </tr>
                  </thead>
                  <tbody>
                    {folio.charges.map((c) => (
                      <tr key={c.id}>
                        <td>{c.description}{c.chargeType !== 'Room' ? <small style={{ display: 'block', color: 'var(--text-faint)' }}>{c.chargeType}</small> : null}</td>
                        <td className="n mono">{c.quantity}</td>
                        <td className="n mono">{money(c.unitPrice)}</td>
                        <td className="n mono" style={c.amount < 0 ? { color: '#a33b3b' } : undefined}>{money(c.amount)}</td>
                        {open && (
                          <td className="n">
                            {c.amount > 0 && !folio.charges.some((x) => x.sourceChargeId === c.id) ? (
                              <button
                                className="bt bo"
                                title="Void this charge"
                                disabled={voidCharge.isPending}
                                onClick={() => { setReasonText(''); setReasonDlg({ kind: 'void-charge', chargeId: c.id }); }}
                              >
                                Void
                              </button>
                            ) : (
                              <span className={`pl ${c.amount > 0 ? 'rd' : ''}`} style={{ marginTop: 0 }}>{c.amount > 0 ? 'Voided' : 'Reversal'}</span>
                            )}
                          </td>
                        )}
                      </tr>
                    ))}
                    {folio.charges.length === 0 && (
                      <tr><td colSpan={open ? 5 : 4} className="muted" style={{ textAlign: 'center', padding: 24 }}>No charges posted yet.</td></tr>
                    )}
                  </tbody>
                </table>
              </div>

              {open && (
                <div className="cd">
                  <h2>Add charge</h2>
                  <div className="fm">
                    <div className="fd">
                      <label>Type</label>
                      <select className="input" value={chargeType} onChange={(e) => setChargeType(e.target.value)}>
                        {FOLIO_CHARGE_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
                      </select>
                    </div>
                    <div className="fd"><label>Description</label><input className="input" value={chargeDesc} onChange={(e) => setChargeDesc(e.target.value)} /></div>
                    <div className="fd"><label>Qty</label><input className="input" type="number" min={1} value={chargeQty} onChange={(e) => setChargeQty(e.target.value)} /></div>
                    <div className="fd"><label>Unit price</label><input className="input" type="number" min={0} value={chargeRate} onChange={(e) => setChargeRate(e.target.value)} /></div>
                    <div className="fd" style={{ flex: 'none' }}>
                      <button className="bt bo" disabled={addCharge.isPending || (Number(chargeRate) || 0) <= 0} onClick={() => addCharge.mutate()}>Post charge</button>
                    </div>
                  </div>
                </div>
              )}
            </div>

            <div className="sd">
              <div className="cd" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                <h2>Bill total</h2>
                <div className="tot"><span>Total bill</span><span>{money(folio.totalCharges)}</span></div>
                {folio.serviceChargePercent > 0 && folio.serviceChargeAdjustment !== 0 ? (
                  <div className="tot">
                    <span>Service charge ({folio.serviceChargePercent}%)</span>
                    <span className="mono" style={folio.serviceChargeAdjustment < 0 ? { color: '#a33b3b' } : undefined}>
                      {money(folio.serviceChargeAdjustment)}
                    </span>
                  </div>
                ) : null}
                <div className="tot"><span>Advance</span><span>{money(folio.advanceAmount)}</span></div>
                <div className="tot"><span>Payments</span><span>{money(folio.paymentsTotal)}</span></div>
                <div className="tot bal"><span>Balance due</span><span>{money(folio.balance)}</span></div>
                {open && folio.balance < 0 ? (
                  <div className="tot" style={{ alignItems: 'center' }}>
                    <span>
                      Excess credit
                      <small style={{ display: 'block', color: 'var(--text-faint)' }}>overpaid — refundable</small>
                    </span>
                    <span style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                      <span className="mono">{money(-folio.balance)}</span>
                      <button
                        className="bt bo"
                        title={`Refund in the selected tender (${payMode})`}
                        disabled={refundExcess.isPending}
                        onClick={() => { setReasonText(''); setReasonDlg({ kind: 'refund-excess' }); }}
                      >
                        Refund excess
                      </button>
                    </span>
                  </div>
                ) : null}

                {folio.payments.length > 0 && (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                    {folio.payments.map((p) => (
                      <div className="tot" key={p.id}>
                        <span>
                          {FOLIO_PAYMENT_MODE_LABELS[p.paymentMode as keyof typeof FOLIO_PAYMENT_MODE_LABELS] ?? p.paymentMode}{p.reference ? ` · ${p.reference}` : ''}
                          {p.amount < 0 ? <small style={{ display: 'block', color: '#a33b3b' }}>Refund{p.notes ? ` · ${p.notes}` : ''}</small> : null}
                        </span>
                        <span style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                          <span className="mono" style={p.amount < 0 ? { color: '#a33b3b' } : undefined}>{money(p.amount)}</span>
                          {open && p.amount > 0 && !folio.payments.some((x) => x.refundOfPaymentId === p.id) ? (
                            <button
                              className="bt bo"
                              title="Refund this payment"
                              disabled={refundPayment.isPending}
                              onClick={() => { setReasonText(''); setReasonDlg({ kind: 'refund-payment', paymentId: p.id }); }}
                            >
                              Refund
                            </button>
                          ) : null}
                        </span>
                      </div>
                    ))}
                  </div>
                )}

                {open && (
                  <>
                    <div className="field">
                      <label>Payment mode</label>
                      <div className="tbs">
                        {FOLIO_PAYMENT_MODES.map((m) => (
                          <button
                            key={m}
                            type="button"
                            className={`rm${payMode === m ? ' on' : ''}`}
                            onClick={() => setPayMode(m)}
                          >
                            {FOLIO_PAYMENT_MODE_LABELS[m]}
                          </button>
                        ))}
                      </div>
                    </div>
                    <div className="field">
                      <label>Amount</label>
                      <input className="input" type="number" min={0} value={payAmount} onChange={(e) => setPayAmount(e.target.value)} />
                    </div>
                    {payMode === 'Company' ? (
                      <div className="field">
                        <label>Company (city ledger)</label>
                        <select className="input" value={companyPartyId} onChange={(e) => setCompanyPartyId(e.target.value)}>
                          <option value="">— select company —</option>
                          {(companiesQuery.data ?? []).map((p) => (
                            <option key={p.id} value={p.id}>{p.name}</option>
                          ))}
                        </select>
                        <small className="muted" style={{ fontSize: 11 }}>
                          Charged to this company's city-ledger account and collected later from the City Ledger screen.
                        </small>
                      </div>
                    ) : null}
                    <div className="field">
                      <label>Reference (optional)</label>
                      <input className="input" value={payRef} onChange={(e) => setPayRef(e.target.value)} />
                    </div>
                    {folio.balance > 0 && (Number(payAmount) || 0) > folio.balance ? (
                      <div className="tot">
                        <span>Change due</span>
                        <span className="mono">{money((Number(payAmount) || 0) - folio.balance)}</span>
                      </div>
                    ) : null}
                    <button
                      className={`bt${(Number(payAmount) || 0) > 0 && !companyTenderNeedsParty ? '' : ' dis'}`}
                      disabled={(Number(payAmount) || 0) <= 0 || addPayment.isPending || companyTenderNeedsParty}
                      onClick={() => addPayment.mutate()}
                    >
                      {addPayment.isPending ? 'Saving…' : 'Add payment'}
                    </button>
                    <button
                      className="bt bo"
                      disabled={(Number(payAmount) || 0) < folio.balance || settle.isPending || companyTenderNeedsParty}
                      onClick={() => {
                        // Hotel billing gate: the company can require a minibar
                        // check before any bill settles (enforced server-side
                        // too — this is the staff-facing prompt).
                        if (folio.minibarCheckRequired
                          && !window.confirm('Minibar check required — has the minibar been checked for this room?')) return;
                        settle.mutate();
                      }}
                    >
                      {settle.isPending ? 'Checking out…' : 'Settle & check out'}
                    </button>
                  </>
                )}
                <button className="bt bo" onClick={() => window.print()}>Print bill</button>
                {open && folio.payments.length === 0 && (
                  <button
                    className="bt bo"
                    disabled={voidBill.isPending}
                    onClick={() => { setReasonText(''); setReasonDlg({ kind: 'void-folio' }); }}
                  >
                    Void folio
                  </button>
                )}
              </div>
            </div>
          </div>
        )}
      </div>
    </AppShell>
  );
}

export default FolioPage;
