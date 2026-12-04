import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { clearCheque, depositCheque, listClearedCheques, listDepositedCheques, listOutstandingCheques } from '../../api/accounting';
import type { OutstandingChequeDto } from '../../api/types';
import { Banner, useBanner } from '../../components/Shared';
import { formatDate, formatRs } from '../../lib/format';

const VIEWS = ['Outstanding', 'Deposited', 'Cleared'] as const;
type View = (typeof VIEWS)[number];

export function OutstandingChequesTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const [view, setView] = useState<View>('Outstanding');

  const outstandingQuery = useQuery({ queryKey: ['cheques-outstanding'], queryFn: listOutstandingCheques, enabled: view === 'Outstanding' });
  const depositedQuery = useQuery({ queryKey: ['cheques-deposited'], queryFn: listDepositedCheques, enabled: view === 'Deposited' });
  const clearedQuery = useQuery({ queryKey: ['cheques-cleared'], queryFn: listClearedCheques, enabled: view === 'Cleared' });

  const rows: OutstandingChequeDto[] =
    view === 'Outstanding' ? (outstandingQuery.data ?? []) : view === 'Deposited' ? (depositedQuery.data ?? []) : (clearedQuery.data ?? []);
  const total = rows.reduce((s, c) => s + c.amount, 0);

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['cheques-outstanding'] });
    queryClient.invalidateQueries({ queryKey: ['cheques-deposited'] });
    queryClient.invalidateQueries({ queryKey: ['cheques-cleared'] });
  };

  const depositMutation = useMutation({
    mutationFn: (c: OutstandingChequeDto) => depositCheque(c.chequeId, c.source),
    onSuccess: (deposited) => {
      invalidate();
      succeed(`Cheque #${deposited.chequeNumber} deposited to bank — Rs. ${formatRs(deposited.amount)}.`);
    },
    onError: fail,
  });

  const clearMutation = useMutation({
    mutationFn: (c: OutstandingChequeDto) => clearCheque(c.chequeId, c.source),
    onSuccess: (cleared) => {
      invalidate();
      succeed(`Cheque #${cleared.chequeNumber} honoured by the bank — Rs. ${formatRs(cleared.amount)}.`);
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="toolbar">
        <div className="type-seg">
          {VIEWS.map((v) => (
            <button key={v} className={`type-seg-btn${view === v ? ' on' : ''}`} onClick={() => setView(v)}>
              {v}
            </button>
          ))}
        </div>
        <div className="chip">
          {rows.length} cheque{rows.length === 1 ? '' : 's'} · {formatRs(total)}
        </div>
      </div>

      <div className="card">
        <div className="scroll-x">
          <table>
            <thead>
              <tr>
                <th>Bank</th>
                <th>Cheque No.</th>
                <th>Date</th>
                <th>{view === 'Cleared' ? 'Issued to' : 'From'}</th>
                <th style={{ textAlign: 'right' }}>Amount</th>
                <th style={{ width: 150 }}></th>
              </tr>
            </thead>
            <tbody>
              {rows.map((c) => (
                <tr key={`${c.source}-${c.chequeId}`}>
                  <td style={{ color: 'var(--text)' }}>{c.bankName}</td>
                  <td className="tabular">#{c.chequeNumber}</td>
                  <td>{formatDate(c.chequeDate)}</td>
                  <td>{c.receivedFrom}</td>
                  <td style={{ textAlign: 'right' }} className="tabular">
                    {formatRs(c.amount)}
                  </td>
                  <td>
                    {view === 'Outstanding' ? (
                      c.direction === 'Paid' ? (
                        <button
                          className="btn btn-primary"
                          style={{ padding: '6px 12px', fontSize: 11, width: '100%' }}
                          disabled={clearMutation.isPending}
                          onClick={() => {
                            if (window.confirm(`Mark cheque #${c.chequeNumber} (Rs. ${formatRs(c.amount)}) issued to ${c.receivedFrom} as honoured by the bank?`)) clearMutation.mutate(c);
                          }}
                        >
                          {clearMutation.isPending ? <span className="spinner" /> : 'Mark Cleared'}
                        </button>
                      ) : (
                        <button
                          className="btn btn-primary"
                          style={{ padding: '6px 12px', fontSize: 11, width: '100%' }}
                          disabled={depositMutation.isPending}
                          onClick={() => {
                            if (window.confirm(`Deposit cheque #${c.chequeNumber} (Rs. ${formatRs(c.amount)}) into the bank?`)) depositMutation.mutate(c);
                          }}
                        >
                          {depositMutation.isPending ? <span className="spinner" /> : 'Deposit to Bank'}
                        </button>
                      )
                    ) : view === 'Deposited' ? (
                      <span className="badge badge-success">Deposited</span>
                    ) : (
                      <span className="badge badge-success">Cleared</span>
                    )}
                  </td>
                </tr>
              ))}
              {rows.length === 0 && (
                <tr>
                  <td colSpan={6} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    {view === 'Outstanding'
                      ? 'No outstanding cheques — nothing to deposit or clear right now.'
                      : view === 'Deposited'
                        ? 'No received cheques deposited yet.'
                        : 'No issued cheques cleared yet.'}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
      <p className="muted" style={{ fontSize: 12 }}>
        Received cheques deposit to Bank the day you bank them; issued cheques move from Cheques Issued to Bank only when the bank honours them.
      </p>
    </>
  );
}