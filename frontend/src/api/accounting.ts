import { apiClient } from './client';
import type {
  AccountType,
  ChartOfAccountDto,
  ContraDto,
  CreateContraRequest,
  JournalEntryDto,
  NextJournalNumberDto,
  NextOpeningBalanceNumberDto,
  NextPartyPaymentVoucherNumberDto,
  OpeningBalanceDto,
  OpeningBalanceVoucherDto,
  OpeningBalanceVoucherSummaryDto,
  OutstandingChequeDto,
  PartyPaymentDto,
} from './types';

export async function listAccounts() {
  const { data } = await apiClient.get<ChartOfAccountDto[]>('/accounting/chart-of-accounts');
  return data;
}

export async function createAccount(request: { name: string; accountType: AccountType; parentAccountId?: string | null; isGroup?: boolean }) {
  const { data } = await apiClient.post<ChartOfAccountDto>('/accounting/chart-of-accounts', request);
  return data;
}

export async function updateAccount(id: string, request: { name: string; accountType: AccountType; parentAccountId?: string | null; isGroup?: boolean }) {
  const { data } = await apiClient.put<ChartOfAccountDto>(`/accounting/chart-of-accounts/${id}`, request);
  return data;
}

export async function deleteAccount(id: string) {
  await apiClient.delete(`/accounting/chart-of-accounts/${id}`);
}

export async function seedDefaultAccounts() {
  const { data } = await apiClient.post<ChartOfAccountDto[]>('/accounting/chart-of-accounts/seed-defaults');
  return data;
}

export async function listJournalEntries(status?: string) {
  const { data } = await apiClient.get<JournalEntryDto[]>('/accounting/journal-entries', { params: { status } });
  return data;
}

export async function getJournalEntry(id: string) {
  const { data } = await apiClient.get<JournalEntryDto>(`/accounting/journal-entries/${id}`);
  return data;
}

/** Preview of the next JV- number for the New Journal Entry form — read-only
 *  (reserves nothing); the real number is claimed when the entry posts. */
export async function getNextJournalNumber() {
  const { data } = await apiClient.get<NextJournalNumberDto>('/accounting/journal-entries/next-number');
  return data;
}

export async function createJournalEntry(request: { entryDate: string; narration?: string | null }) {
  const { data } = await apiClient.post<JournalEntryDto>('/accounting/journal-entries', request);
  return data;
}

export async function addJournalLine(
  entryId: string,
  request: { accountId: string; debitAmount: number; creditAmount: number; lineNarration?: string | null },
) {
  const { data } = await apiClient.post<JournalEntryDto>(`/accounting/journal-entries/${entryId}/lines`, request);
  return data;
}

export async function removeJournalLine(entryId: string, lineId: string) {
  const { data } = await apiClient.delete<JournalEntryDto>(`/accounting/journal-entries/${entryId}/lines/${lineId}`);
  return data;
}

export async function postJournalEntry(id: string) {
  const { data } = await apiClient.post<JournalEntryDto>(`/accounting/journal-entries/${id}/post`);
  return data;
}

export interface UpdateJournalEntryRequest {
  entryDate: string;
  narration?: string | null;
  lines: { accountId: string; debitAmount: number; creditAmount: number; lineNarration?: string | null }[];
}

/** Replaces a journal entry's lines in place, keeping the same JV- number, so
 *  correcting a voucher never consumes a new one from the manual sequence. */
export async function updateJournalEntry(id: string, request: UpdateJournalEntryRequest) {
  const { data } = await apiClient.put<JournalEntryDto>(`/accounting/journal-entries/${id}`, request);
  return data;
}

/** Voids a posted journal entry by posting a reversing entry — the original
 *  is marked Cancelled and linked to the reversal. Returns the original DTO. */
export async function voidJournalEntry(id: string) {
  const { data } = await apiClient.post<JournalEntryDto>(`/accounting/journal-entries/${id}/void`);
  return data;
}

export async function cancelJournalEntry(id: string) {
  const { data } = await apiClient.post<JournalEntryDto>(`/accounting/journal-entries/${id}/cancel`);
  return data;
}

export async function listPartyPayments(partyId?: string) {
  const { data } = await apiClient.get<PartyPaymentDto[]>('/accounting/party-payments', { params: { partyId } });
  return data;
}

/** Preview of the next PV-/RV- voucher number for one direction, for the New
 *  Payment/Receipt Voucher form — read-only (reserves nothing). */
export async function getNextPartyPaymentNumber(direction: 'Paid' | 'Received') {
  const { data } = await apiClient.get<NextPartyPaymentVoucherNumberDto>('/accounting/party-payments/next-number', {
    params: { direction },
  });
  return data;
}

export async function createPartyPayment(request: {
  partyId: string;
  direction: 'Paid' | 'Received';
  amount: number;
  paymentMode: string;
  referenceType?: string | null;
  referenceId?: string | null;
  paymentDate: string;
  narration?: string | null;
  chequeBankName?: string | null;
  chequeNumber?: string | null;
  chequeDate?: string | null;
  bankAccountId?: string | null;
}) {
  const { data } = await apiClient.post<PartyPaymentDto>('/accounting/party-payments', request);
  return data;
}

/** Voids a recorded payment/receipt by posting a reversal (same amount,
 *  opposite direction, mirror ledger) so both books net back to zero while
 *  both vouchers stay in the register. Returns the original DTO. */
export async function voidPartyPayment(id: string) {
  const { data } = await apiClient.post<PartyPaymentDto>(`/accounting/party-payments/${id}/void`);
  return data;
}

export async function listOpeningBalances() {
  const { data } = await apiClient.get<OpeningBalanceDto[]>('/accounting/opening-balances');
  return data;
}

export async function createOpeningBalance(request: {
  partyId?: string | null;
  accountId?: string | null;
  amount: number;
  balanceType: 'Dr' | 'Cr';
  asOfDate: string;
}) {
  const { data } = await apiClient.post<OpeningBalanceDto>('/accounting/opening-balances', request);
  return data;
}

export async function deleteOpeningBalance(id: string) {
  await apiClient.delete(`/accounting/opening-balances/${id}`);
}

/** Preview of the next OP- number for the New Opening Balance form. */
export async function getNextOpeningBalanceNumber(date: string) {
  const { data } = await apiClient.get<NextOpeningBalanceNumberDto>('/accounting/opening-balances/next-number', { params: { date } });
  return data;
}

/** Every OP- voucher, one row per voucher, newest first. */
export async function listOpeningBalanceVouchers() {
  const { data } = await apiClient.get<OpeningBalanceVoucherSummaryDto[]>('/accounting/opening-balances/vouchers');
  return data;
}

/** One voucher's lines. `number` travels as a query param — "OP-3-83/84"
 *  contains a slash and must not be a route segment. */
export async function getOpeningBalanceVoucher(number: string) {
  const { data } = await apiClient.get<OpeningBalanceVoucherDto>('/accounting/opening-balances/voucher', { params: { number } });
  return data;
}

/** Saves a whole voucher — many party/account lines under one OP- number. */
export async function createOpeningBalanceVoucher(request: {
  asOfDate: string;
  narration?: string | null;
  lines: { partyId?: string | null; accountId?: string | null; amount: number; balanceType: 'Dr' | 'Cr' }[];
}) {
  const { data } = await apiClient.post<OpeningBalanceVoucherDto>('/accounting/opening-balances/voucher', request);
  return data;
}

/** Soft-deletes every line sharing the voucher number. */
export async function deleteOpeningBalanceVoucher(number: string) {
  await apiClient.delete('/accounting/opening-balances/voucher', { params: { number } });
}

export async function listOutstandingCheques() {
  const { data } = await apiClient.get<OutstandingChequeDto[]>('/accounting/cheques/outstanding');
  return data;
}

export async function listDepositedCheques() {
  const { data } = await apiClient.get<OutstandingChequeDto[]>('/accounting/cheques/deposited');
  return data;
}

export async function listClearedCheques() {
  const { data } = await apiClient.get<OutstandingChequeDto[]>('/accounting/cheques/cleared');
  return data;
}

/** Deposits a received cheque to the bank: stamps it + posts Dr Bank / Cr Cheques in Hand. */
export async function depositCheque(chequeId: string, source: string) {
  const { data } = await apiClient.post<OutstandingChequeDto>(`/accounting/cheques/${chequeId}/deposit`, null, { params: { source } });
  return data;
}

/** Marks an issued cheque as honoured by the bank: stamps it + posts Dr Cheques Issued / Cr Bank. */
export async function clearCheque(chequeId: string, source: string) {
  const { data } = await apiClient.post<OutstandingChequeDto>(`/accounting/cheques/${chequeId}/clear`, null, { params: { source } });
  return data;
}

// ---- Contra (Tally F6: cash ↔ bank) ----

export async function listContras(count = 50) {
  const { data } = await apiClient.get<ContraDto[]>('/accounting/contras', { params: { count } });
  return data;
}

/** Posts one contra voucher: Dr the receiving ledger, Cr the paying one,
 *  as a single linked journal. The server refuses groups, non-Asset ledgers
 *  and a non-positive amount. */
export async function createContra(request: CreateContraRequest) {
  const { data } = await apiClient.post<ContraDto>('/accounting/contras', request);
  return data;
}
