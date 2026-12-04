import { useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { AppShell } from '../../components/AppShell';
import { PageActionBar } from '../../components/Shared';
import { listAccounts } from '../../api/accounting';
import { LedgerAccountBrowser, CHART_OF_ACCOUNTS_VIEWS, MODE_DEF, tierCounts, type CreateMode, type LedgerAccountBrowserHandle, type LedgerAccountBrowserNewState, type ViewFilter } from './LedgerAccountBrowser';

export function LedgerGroupTab() {
  const ref = useRef<LedgerAccountBrowserHandle>(null);
  const [newState, setNewState] = useState<LedgerAccountBrowserNewState>({ createMode: 'group', open: false });
  const [view, setView] = useState<ViewFilter>('all');

  const accountsQuery = useQuery({ queryKey: ['chart-of-accounts'], queryFn: listAccounts });
  const all = accountsQuery.data ?? [];
  const counts = tierCounts(all);

  const modes: CreateMode[] = ['group', 'ledger', 'subLedger'];

  return (
    <AppShell noTopbar contentClass="txn-content">
      <div className="txn-page">
        <PageActionBar title="Chart of Accounts">
          {CHART_OF_ACCOUNTS_VIEWS.map((v) => (
            <button key={v.key} className={`btn${view === v.key ? ' btn-primary' : ''}`} onClick={() => setView(v.key)}>
              {v.label}
            </button>
          ))}
          <div className="chip">
            {counts[view]} {CHART_OF_ACCOUNTS_VIEWS.find((v) => v.key === view)?.plural ?? 'Accounts'}
          </div>
          {modes.map((m) => {
            const openThis = newState.open && newState.createMode === m;
            return (
              <button
                key={m}
                className={`btn${MODE_DEF[m].isGroup ? ' btn-primary' : ''}`}
                onClick={() => {
                  if (openThis) ref.current?.lockNew();
                  else ref.current?.openNew(m);
                }}
              >
                {openThis ? '✕ Close' : `+ New ${MODE_DEF[m].noun}`}
              </button>
            );
          })}
        </PageActionBar>

        <LedgerAccountBrowser
          ref={ref}
          all={all}
          rows={all}
          createModes={modes}
          plural="Accounts"
          hideToolbar
          hideFilter
          viewFilter={view}
          onViewFilterChange={setView}
          onNewStateChange={setNewState}
        />
      </div>
    </AppShell>
  );
}
