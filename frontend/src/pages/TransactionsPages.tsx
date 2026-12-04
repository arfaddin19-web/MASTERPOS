import { AppShell } from '../components/AppShell';
import { PurchaseInvoiceTab } from './transactions/PurchaseInvoiceTab';
import { PurchaseReturnTab } from './transactions/PurchaseReturnTab';
import { StockTransferTab } from './transactions/StockTransferTab';
import { AdjustmentsTab } from './inventory/AdjustmentsTab';
import { SettlementsTab } from './inventory/SettlementsTab';
import { OpeningStockTab } from './inventory/OpeningStockTab';
import { JournalEntryTab } from './transactions/JournalEntryTab';
import { ContraTab } from './transactions/ContraTab';
import { PaymentEntryTab } from './transactions/PaymentEntryTab';
import { LedgerGroupTab } from './transactions/LedgerGroupTab';
import { BalanceConfirmationTab } from './transactions/BalanceConfirmationTab';
import { BankReconciliationTab } from './transactions/BankReconciliationTab';
import { PartyReconciliationTab } from './transactions/PartyReconciliationTab';
import { OpeningBalanceTab } from './transactions/OpeningBalanceTab';

export function TransactionsPurchasePage() {
  return <AppShell noTopbar contentClass="txn-content"><PurchaseInvoiceTab /></AppShell>;
}
export function TransactionsPurchaseReturnPage() {
  return <AppShell noTopbar contentClass="txn-content"><PurchaseReturnTab /></AppShell>;
}
export function TransactionsStockTransferPage() {
  return <AppShell noTopbar contentClass="txn-content"><StockTransferTab /></AppShell>;
}
export function TransactionsStockAdjustmentPage() {
  return <AppShell noTopbar contentClass="txn-content"><AdjustmentsTab /></AppShell>;
}
export function TransactionsStockSettlementPage() {
  return <AppShell noTopbar contentClass="txn-content"><SettlementsTab /></AppShell>;
}
export function TransactionsOpeningStockPage() {
  return <AppShell noTopbar contentClass="txn-content"><OpeningStockTab /></AppShell>;
}

// Accounts section reuses the existing accounting transaction tabs
export function AccountsGroupPage() {
  return <LedgerGroupTab />;
}
export function AccountsJournalVoucherPage() {
  return <AppShell noTopbar contentClass="txn-content"><JournalEntryTab /></AppShell>;
}
export function AccountsContraPage() {
  // Contra (Tally F6) — the PageActionBar inside the tab is the heading,
  // same contract as the Journal Voucher screen next to it.
  return <AppShell noTopbar contentClass="txn-content"><ContraTab /></AppShell>;
}
export function AccountsPaymentVoucherPage() {
  return <AppShell noTopbar contentClass="txn-content"><PaymentEntryTab /></AppShell>;
}
export function AccountsReceiptVoucherPage() {
  return <AppShell noTopbar contentClass="txn-content"><PaymentEntryTab /></AppShell>;
}
export function AccountsBalanceConfirmationPage() {
  return (
    <AppShell title="Balance Confirmation" subtitle="Party balance confirmation statements">
      <BalanceConfirmationTab />
    </AppShell>
  );
}
export function AccountsBankReconciliationPage() {
  return (
    <AppShell noTopbar contentClass="txn-content">
      <BankReconciliationTab />
    </AppShell>
  );
}
export function AccountsPartyReconciliationPage() {
  return (
    <AppShell noTopbar contentClass="txn-content">
      <PartyReconciliationTab />
    </AppShell>
  );
}
export function AccountsOpeningBalancePage() {
  // No AppShell title/subtitle — the PageActionBar inside the tab is the
  // only heading (same as Opening Stock / Journal Voucher).
  return <AppShell noTopbar contentClass="txn-content"><OpeningBalanceTab /></AppShell>;
}
