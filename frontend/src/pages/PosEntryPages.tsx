import { useLocation, useNavigate } from 'react-router-dom';
import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { AppShell } from '../components/AppShell';
import { Tabs } from '../components/Shared';
import { FloorGrid } from './floor/FloorGrid';
import { getOrder, getSalesReturn, registerCreditNotePrint, registerInvoicePrint } from '../api/sales';
import { printCreditNoteSlip } from '../lib/printCreditNote';
import { printTokenSlip } from '../lib/printToken';
import { IS_CANTEEN } from '../lib/edition';
import { listTerminals } from '../api/terminals';
import { deviceBindingKey, fetchDeviceBinding } from '../api/devices';
import { BillingActionsPanel } from '../components/BillingActionsPanel';
import { ReturnBillPicker } from '../components/ReturnBillPicker';
import { BillsPreviewModal } from '../components/BillsPreviewModal';
import { PayoutEntryModal } from '../components/PayoutEntryModal';
  import { SessionEndModal } from '../components/SessionEndModal';
  import { OpenSessionModal } from '../components/OpenSessionModal';
  import { SessionGateCard, sessionGateState, useBillingSession } from '../components/SessionGate';
import { DayEndModal } from '../components/DayEndModal';
import { useAuth } from '../auth/AuthContext';
import { apiErrorMessage } from '../api/client';
import { getPrintFormats, getCompanyProfile } from '../api/settings';
import { listPrinters } from '../api/utility';
import { printInvoice, paymentSummary, type PrintCompanyInfo, type PrintReceiptConfig } from '../lib/printKot';
import { printFormatsByType, profileCompanyInfo, formatToConfig } from '../lib/printFormat';
import type { CompanyProfileDto, PrintDocumentType, PrintFormatSettingDto } from '../api/types';

type Tab = 'Order' | 'Billing';

const TAB_ROUTES: Record<Tab, string> = {
  Order: '/pos/order',
  Billing: '/pos/billing',
};

function billPrintOptions(
  profile: CompanyProfileDto | undefined,
  formatsByType: Record<PrintDocumentType, PrintFormatSettingDto>,
): { company: PrintCompanyInfo; receipt: PrintReceiptConfig } {
  return {
    company: profileCompanyInfo(profile),
    receipt: formatToConfig(formatsByType.Receipt),
  };
}

// POS entry: floor grid (table service) with takeaway/delivery orders shown as
// tiles in the same grid. The Order tab continues adding items, the Billing
// tab jumps straight to payment — same behaviour as picking a table.
export function PosEntryPage() {
  const location = useLocation();
  const navigate = useNavigate();
  const { canView, session } = useAuth();
  const [showSalesReturn, setShowSalesReturn] = useState(false);
  const [showBills, setShowBills] = useState(false);
  const [showPayout, setShowPayout] = useState(false);
  const [showSessionEnd, setShowSessionEnd] = useState(false);
  const [showOpenSession, setShowOpenSession] = useState(false);
  const [showDayEnd, setShowDayEnd] = useState(false);
  // The floor grid belongs to the Order page; Billing (payment, returns,
  // payout, session/day-end) is a separate feature so a waiter role never
  // sees that tab — only roles with the Billing permission do.
  const tabs: Tab[] = canView('Billing') ? ['Order', 'Billing'] : ['Order'];
  const activeTab: Tab = location.pathname.endsWith('/billing') ? 'Billing' : 'Order';

  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const formatsQuery = useQuery({ queryKey: ['print-formats'], queryFn: getPrintFormats });
  const printersQuery = useQuery({ queryKey: ['printers'], queryFn: () => listPrinters() });
  const formatsByType = printFormatsByType(formatsQuery.data);
  const vatRate = profileQuery.data?.vatRatePercent ?? 13;
  const [terminalName, setTerminalName] = useState(() => {
    try { return localStorage.getItem('pos.terminalName')?.trim() ?? ''; } catch { return ''; }
  });
  function saveTerminalName(v: string) {
    setTerminalName(v);
    try { localStorage.setItem('pos.terminalName', v); } catch { /* ignore */ }
  }
  const terminalsQuery = useQuery({ queryKey: ['terminals', { active: true }], queryFn: () => listTerminals({ activeOnly: true }) });
  // This device's registration (DeviceGate already fetched it — same query
  // key hits the cache): locks the terminal picker to the registered
  // register even before a session opens.
  const deviceBindingQuery = useQuery({ queryKey: deviceBindingKey, queryFn: fetchDeviceBinding, staleTime: 30_000 });
  useEffect(() => {
    const terminals = terminalsQuery.data ?? [];
    const names = terminals.map((t) => t.name);
    if (names.length === 0) return;
    if (terminalName && !names.includes(terminalName)) saveTerminalName('');
    // Single-register store: adopt the only active terminal so the receipt's
    // "Terminal:" line carries the real register name without a manual pick.
    if (!terminalName && terminals.filter((t) => t.isActive).length === 1)
      saveTerminalName(terminals.filter((t) => t.isActive)[0].name);
  }, [terminalsQuery.data, terminalName]);
  // Billing tab is locked at this terminal until a session is open there by
  // THIS cashier (background: gate summary refetched every 20s, so opening a
  // session via the modal flips the tab open without a reload).
  const { terminal: gateTerminal, summary: gateSummary } = useBillingSession(terminalName);
  const gate = sessionGateState(gateSummary, session?.userId);
  const [banner, setBanner] = useState<{ kind: 'error' | 'success'; text: string } | null>(null);

  return (
    <AppShell noTopbar noFooter contentClass={'floor-content' + (activeTab === 'Billing' ? ' floor-content-billing' : '')}>
      <div className="floor-tabbar">
        <Tabs tabs={tabs} active={activeTab} onChange={(tab) => navigate(TAB_ROUTES[tab])} />
      </div>
      {activeTab === 'Order' ? (
        <>
          <FloorGrid
            onPick={(tableId) => navigate('/pos', { state: { tableId } })}
            onOpenTakeaway={(orderId) => navigate('/pos', { state: { orderId } })}
            actions={
              <button className="btn btn-primary" onClick={() => navigate('/pos', { state: { orderType: 'Takeaway' } })}>
                Takeaway
              </button>
            }
          />
        </>
      ) : gate !== 'ok' ? (
        <div style={{ display: 'flex', justifyContent: 'center', padding: 24 }}>
          <SessionGateCard
            state={gate}
            terminal={gateTerminal}
            openedBy={gateSummary?.cashierName}
            onOpenSession={() => setShowOpenSession(true)}
            onDayEnd={() => setShowDayEnd(true)}
          />
        </div>
      ) : (
        <div className="billing-split" style={{ display: 'flex', gap: 14, alignItems: 'stretch' }}>
          <div style={{ flex: 1, minWidth: 0, minHeight: 0, display: 'flex', flexDirection: 'column' }}>
            <FloorGrid
              onPick={(tableId) => navigate('/pos', { state: { tableId, mode: 'billing' } })}
              onRecall={(orderId) => navigate('/pos', { state: { orderId, mode: 'billing' } })}
              onOpenTakeaway={(orderId) => navigate('/pos', { state: { orderId, mode: 'billing' } })}
            />
          </div>
          <BillingActionsPanel
            terminals={terminalsQuery.data}
            terminalName={terminalName}
            onTerminalChange={saveTerminalName}
            terminalLocked={!!gateSummary || !!deviceBindingQuery.data}
            lockLabel={gateSummary ? undefined : 'Locked — this device'}
            onSalesReturn={() => setShowSalesReturn(true)}
            onBills={() => setShowBills(true)}
            onPayout={() => setShowPayout(true)}
            onSessionEnd={() => setShowSessionEnd(true)}
            onDayEnd={() => setShowDayEnd(true)}
          />
        </div>
      )}

      {showSalesReturn && (
        <ReturnBillPicker onClose={() => setShowSalesReturn(false)} onPick={(bill) => navigate(`/pos/returns/${bill.orderId}`)} />
      )}

      {showBills && (
        <BillsPreviewModal
          onClose={() => setShowBills(false)}
          onReprint={async (orderId) => {
            try {
              const bill = await getOrder(orderId);
              const billNo = bill.billNo || bill.orderNumber;
              if (!billNo) throw new Error('This bill has no invoice number yet.');
              const count = await registerInvoicePrint(orderId);
              const copyLabel = count <= 1 ? undefined : `Copy of Invoice (${count - 1})`;
              await printInvoice(bill, {
                billType: bill.billType ?? 'Pan',
                billNo,
                customer: bill.customerName ? { name: bill.customerName } : undefined,
                vatRate: bill.billType === 'Pan' ? 0 : vatRate / 100,
                printers: printersQuery.data,
                ...billPrintOptions(profileQuery.data, formatsByType),
                copyLabel,
                paymentLabel: paymentSummary(bill.payments),
                terminal: bill.terminalName ?? null,
                cashier: session?.fullName,
              });
              setBanner({ kind: 'success', text: `Reprinted ${billNo}${copyLabel ? ` — ${copyLabel}` : ''} sent to the receipt printer.` });
              // Canteen: the token rides along with a reprinted bill, marked
              // REPRINT — the kitchen works off the token, not the invoice.
              if (IS_CANTEEN) {
                try {
                  await printTokenSlip(bill, { config: formatToConfig(formatsByType.Receipt), printers: printersQuery.data, reprint: true });
                } catch (err) {
                  setBanner({ kind: 'error', text: `Token reprint failed — ${apiErrorMessage(err)}.` });
                }
              }
            } catch (err) {
              setBanner({ kind: 'error', text: `Reprint failed — ${apiErrorMessage(err)}.` });
            }
          }}
          onReprintCN={async (retId) => {
            try {
              const ret = await getSalesReturn(retId);
              if (!ret.creditNoteNumber) throw new Error('This credit note has no slip number yet.');
              const count = await registerCreditNotePrint(retId);
              const copyLabel = count <= 1 ? undefined : `Copy of Invoice (${count - 1})`;
              await printCreditNoteSlip(ret, { ...billPrintOptions(profileQuery.data, formatsByType), printers: printersQuery.data, cashier: session?.fullName, copyLabel });
              setBanner({ kind: 'success', text: `Reprinted CN ${ret.creditNoteNumber} sent to the receipt printer.` });
            } catch (err) {
              setBanner({ kind: 'error', text: `CN reprint failed — ${apiErrorMessage(err)}.` });
            }
          }}
        />
      )}

      {showPayout && <PayoutEntryModal onClose={() => setShowPayout(false)} />}

      {showSessionEnd && (
        <SessionEndModal
          onClose={() => setShowSessionEnd(false)}
          terminalName={terminalName}
          onTerminalSaved={saveTerminalName}
        />
      )}

      {showOpenSession && (
        <OpenSessionModal
          onClose={() => setShowOpenSession(false)}
          terminalName={terminalName}
          onTerminalChosen={(t) => saveTerminalName(t)}
        />
      )}

      {showDayEnd && <DayEndModal onClose={() => setShowDayEnd(false)} />}

      {banner && (
        <div
          className="card"
          style={{
            padding: '10px 16px',
            borderColor: banner.kind === 'error' ? 'var(--danger)' : 'var(--success)',
            color: banner.kind === 'error' ? 'var(--danger)' : 'var(--success)',
            display: 'flex',
            justifyContent: 'space-between',
          }}
        >
          <span>{banner.text}</span>
          <button className="btn-ghost" style={{ border: 'none', background: 'none' }} onClick={() => setBanner(null)}>✕</button>
        </div>
      )}
    </AppShell>
  );
}