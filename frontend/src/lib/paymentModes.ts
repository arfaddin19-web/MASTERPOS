import type { ChartOfAccountDto, PaymentModeSettingDto } from '../api/types';

/**
 * The built-in codes the server accepts (the PaymentMode enum + the
 * OrderPayments CHECK constraint). Settings can also define free-text custom
 * modes, but accounting/billing can't post those yet, so they stay out of the
 * payment pickers until the backend stores arbitrary mode codes.
 */
export const BUILTIN_PAYMENT_MODE_CODES = new Set([
  'Cash',
  'Card',
  'ESewa',
  'Khalti',
  'BankTransfer',
  'Fonepay',
  'Cheque',
  'Pdc',
  'StaffCredit',
  'Credit',
  'RoomCharge',
]);

export const PAYMENT_MODE_LABELS: Record<string, string> = {
  Cash: 'Cash',
  Card: 'Card',
  ESewa: 'eSewa',
  Khalti: 'Khalti',
  BankTransfer: 'Bank',
  Fonepay: 'Fonepay',
  Cheque: 'Cheque',
  Pdc: 'PDC',
  StaffCredit: 'Staff Credit',
  Credit: 'Credit',
  RoomCharge: 'Room',
};

export function paymentModeLabel(code: string): string {
  return PAYMENT_MODE_LABELS[code] ?? code;
}

export interface PaymentModeOption {
  value: string;
  label: string;
}

export const ALL_BUILTIN_PAYMENT_MODES: PaymentModeOption[] = [
  'Cash',
  'Card',
  'BankTransfer',
  'ESewa',
  'Khalti',
  'Fonepay',
  'Cheque',
  'Pdc',
  'Credit',
  'StaffCredit',
  'RoomCharge',
].map((code) => ({ value: code, label: paymentModeLabel(code) }));

/** Options for a payment picker: the built-in modes the logged-in company has
 *  enabled in Settings → Payment Modes. Before the settings have loaded (or
 *  after a fetch failure) the full built-in set is used so the screen is never
 *  a dead panel; once loaded, only the enabled modes appear. */
export function paymentModeOptions(modes: PaymentModeSettingDto[] | undefined): PaymentModeOption[] {
  if (!modes) return ALL_BUILTIN_PAYMENT_MODES;
  return modes.filter((m) => m.isEnabled && BUILTIN_PAYMENT_MODE_CODES.has(m.code)).map((m) => ({ value: m.code, label: paymentModeLabel(m.code) }));
}

/**
 * Purchase pays a supplier, so it never offers the billing-only modes
 * (Staff Credit = an employee's dining tab, Card/wallets = counter sales).
 * Cheque carries a "PDC" toggle at entry time; Bank asks which bank ledger.
 */
export const PURCHASE_ENTRY_PAYMENT_MODES: PaymentModeOption[] = [
  { value: 'Cash', label: 'Cash' },
  { value: 'Credit', label: 'Credit (on account)' },
  { value: 'Cheque', label: 'Cheque' },
  { value: 'BankTransfer', label: 'Bank' },
];

/** Same set minus "Credit" — a payment must actually move money. */
export const PURCHASE_RECORD_PAYMENT_MODES: PaymentModeOption[] = PURCHASE_ENTRY_PAYMENT_MODES.filter((m) => m.value !== 'Credit');

/** The "Cheque" picker collapses Cheque/PDC into one option; ticking PDC
 *  stores the post-dated variant so the backend parks it in Cheques Issued. */
export function effectivePaymentMode(mode: string, isPdc: boolean): string {
  return mode === 'Cheque' && isPdc ? 'Pdc' : mode;
}

/** Leaf asset ledgers sitting under the "Bank" node — the accounts a "Bank"
 *  payment can actually leave from. Falls back to the Bank node itself when it
 *  has no children yet (so a freshly-seeded chart still lets you pay). */
export function bankAccountOptions(accounts: ChartOfAccountDto[] | undefined): PaymentModeOption[] {
  const all = accounts ?? [];
  const bankNode = all.find((a) => a.accountType === 'Asset' && /^bank$/i.test(a.name.trim()));
  if (!bankNode) return [];
  const leaves: ChartOfAccountDto[] = [];
  const walk = (parentId: string) => {
    for (const a of all.filter((x) => x.parentAccountId === parentId)) {
      if (a.isGroup) walk(a.id);
      else leaves.push(a);
    }
  };
  walk(bankNode.id);
  if (leaves.length === 0 && !bankNode.isGroup) leaves.push(bankNode);
  return leaves.map((a) => ({ value: a.id, label: a.name }));
}