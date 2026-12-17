// Mirrors the backend's own DTOs field-for-field (see the record types in
// MasterPOS.Application/**/*Dtos.cs) — kept as plain interfaces, not
// generated, since the backend has no OpenAPI/codegen step yet.

export interface PermissionDto {
  module: string;
  feature: string;
  canView: boolean;
  canCreate: boolean;
  canEdit: boolean;
  canDelete: boolean;
  canPrint: boolean;
  canApprove: boolean;
}

export interface RoleBillingPolicyDto {
  roleId?: string;
  maxDiscountPct: number | null;
  maxDiscountAmount: number | null;
  allowCredit: boolean;
  creditLimit: number | null;
  allowCancelSale: boolean;
  allowStaffCredit: boolean;
  allowFreeItem: boolean;
}

export interface LoginResponse {
  accessToken: string;
  expiresAtUtc: string;
  userId: string;
  fullName: string;
  username: string;
  companyId: string;
  defaultBranchId: string | null;
  roleName: string;
  permissions: PermissionDto[];
  billing: RoleBillingPolicyDto;
  companyName: string;
  businessType: 'Cafe' | 'Trading' | 'Hotel';
  payrollEnabled: boolean;
  tdsEnabled: boolean;
  billPrintingEnabled: boolean;
  kitchenDisplayEnabled: boolean;
}

// ---- Branches (multi-branch, one business) ----

export interface BranchDto {
  id: string;
  name: string;
  city: string | null;
  address: string | null;
  phone: string | null;
  /** The setup branch: every pre-existing row is stamped with it, so it can
   *  be renamed but never deleted or deactivated. */
  isPrimary: boolean;
  isActive: boolean;
}

export interface CreateBranchRequest {
  name: string;
  city?: string | null;
  address?: string | null;
  phone?: string | null;
  /** Copy the primary branch's items, parties and chart of accounts into the
   *  new branch so it is usable immediately (default true, decision 11/29/2026). */
  copyCatalogue?: boolean;
}

export interface UpdateBranchRequest {
  name: string;
  city: string | null;
  address: string | null;
  phone: string | null;
  isActive: boolean;
}

export interface CompanyProfileDto {
  companyId: string;
  companyName: string;
  businessType: 'Cafe' | 'Trading' | 'Hotel';
  taxRegistrationType: 'Vat' | 'Pan';
  vatRegistrationNumber: string | null;
  vatRatePercent: number;
  panBillEnabled: boolean;
  payrollEnabled: boolean;
  autoGenerateItemCode: boolean;
  registeredName: string | null;
  panNumber: string | null;
  tdsEnabled: boolean;
  billingEnabled: boolean;
  billPrintingEnabled: boolean;
  branchId: string;
  branchName: string;
  city: string | null;
  address: string | null;
  phone: string | null;
  hasBranches: boolean;
  cbmsEnabled: boolean;
  cbmsSellerPan: string | null;
  cbmsUsername: string | null;
  cbmsPasswordConfigured: boolean;
  allowNegativeStock: boolean;
  kitchenDisplayEnabled: boolean;
  /** Hotel billing: % service charge posted on a folio at settle (0 = off). */
  serviceChargePercent: number;
  /** Hotel billing: settle must confirm the minibar was checked. */
  minibarCheckRequired: boolean;
  /** Modules: show the Website heading in the nav. */
  websiteEnabled: boolean;
}

export type PrintDocumentType =
  | 'Receipt'
  | 'Kot'
  | 'PurchaseInvoice'
  | 'PurchaseReturn'
  | 'StockTransfer'
  | 'OpeningStock'
  | 'Journal'
  | 'Payment';

export type PrintPaperFormat = 'Thermal' | 'A4';

export interface PrintFormatSettingDto {
  documentType: PrintDocumentType;
  format: PrintPaperFormat;
  showPhone: boolean;
  showAddress: boolean;
  showVat: boolean;
  showPan: boolean;
  footerText: string | null;
}

export type UpsertPrintFormatRequest = PrintFormatSettingDto;

export interface SettingsPinStatusDto {
  configured: boolean;
}

export interface VerifySettingsPinRequest {
  pin: string;
}

export interface SetSettingsPinRequest {
  currentPin: string | null;
  newPin: string;
}

export interface FiscalYearDto {
  id: string;
  label: string;
  startDate: string;
  endDate: string;
  isActiveNow: boolean;
  isCurrent: boolean;
}

export interface CreateFiscalYearRequest {
  label: string;
  startDate: string;
  endDate: string;
  isCurrent?: boolean;
}

export interface UpdateFiscalYearRequest {
  label: string;
  startDate: string;
  endDate: string;
  isCurrent: boolean;
}

export interface UpdateCompanyProfileRequest {
  companyName: string;
  businessType: 'Cafe' | 'Trading' | 'Hotel';
  taxRegistrationType: 'Vat' | 'Pan';
  vatRegistrationNumber: string | null;
  vatRatePercent: number;
  panBillEnabled: boolean;
  payrollEnabled: boolean;
  autoGenerateItemCode: boolean;
  registeredName: string | null;
  panNumber: string | null;
  tdsEnabled: boolean;
  billingEnabled: boolean;
  billPrintingEnabled: boolean;
  branchName: string;
  city: string | null;
  address: string | null;
  phone: string | null;
  hasBranches: boolean;
  cbmsEnabled: boolean;
  cbmsSellerPan: string | null;
  cbmsUsername: string | null;
  cbmsPassword: string | null;
  allowNegativeStock: boolean;
  kitchenDisplayEnabled: boolean;
  /** null = leave unchanged (hotel billing). */
  serviceChargePercent?: number | null;
  minibarCheckRequired?: boolean | null;
  /** Modules: show the Website heading in the nav (default on). */
  websiteEnabled?: boolean;
}

export interface SetupStatusResponse {
  isSetupComplete: boolean;
}

export interface SetupCompanyRequest {
  companyName: string;
  registeredName?: string | null;
  businessType: 'Cafe' | 'Trading' | 'Hotel';
  panNumber?: string | null;
  taxRegistrationType: 'Vat' | 'Pan';
  vatRegistrationNumber?: string | null;
  vatRatePercent: number;
  panBillEnabled?: boolean;
  payrollEnabled: boolean;
  tdsEnabled: boolean;
  billingEnabled: boolean;
  billPrintingEnabled: boolean;
  branchName: string;
  city?: string | null;
  address?: string | null;
  phone?: string | null;
  paymentModes?: SetupPaymentModeRequest[] | null;
  printers?: SetupPrinterRequest[] | null;
  adminFullName: string;
  adminUsername: string;
  adminPassword: string;
  adminEmail?: string | null;
}

export interface SetupPaymentModeRequest {
  code: string;
  isEnabled: boolean;
}

export interface SetupPrinterRequest {
  name: string;
  printerType: 'Receipt' | 'Kot';
  station?: 'Kitchen' | 'Bar' | null;
  connectionInfo?: string | null;
  isEnabled: boolean;
}

export interface ProductCategoryDto {
  id: string;
  name: string;
  parentCategoryId: string | null;
}

export interface UnitDto {
  id: string;
  name: string;
  shortCode: string;
}

export interface WarehouseDto {
  id: string;
  name: string;
  branchId: string;
  isDefault: boolean;
}

export type ProductType = 'Inventory' | 'Service' | 'Consumable' | 'Raw';

export interface ProductUnitConversionDto {
  unitId: string;
  unitName: string;
  factor: number;
}

export interface ProductDto {
  id: string;
  name: string;
  itemCode: string;
  productType: ProductType;
  categoryId: string | null;
  categoryName: string | null;
  groupId: string | null;
  groupName: string | null;
  unitId: string;
  unitName: string;
  defaultWarehouseId: string | null;
  defaultWarehouseName: string | null;
  barcode: string | null;
  purchasePrice: number;
  salePrice: number;
  isVatApplicable: boolean;
  reorderLevel: number;
  kotStation: 'Kitchen' | 'Bar' | null;
  prepTimeMinutes: number | null;
  trackInPos: boolean;
  isActive: boolean;
  isRecipe: boolean;
  unitConversions: ProductUnitConversionDto[];
  hasTransactions: boolean;
  imagePath: string | null;
  /** POS card position (see the Reorder flow on the counter screen). Null =
   *  never ordered — those items sort after every numbered one, then by name. */
  sortOrder: number | null;
  /** Published to the shop's website menu (GET /api/web/menu) — the "show on
   *  website" tick in the item form. */
  isOnlineVisible: boolean;
  /** Website-only description shown under the dish name; null = none. */
  onlineDescription: string | null;
}

/** A delivery area the checkout offers — name + what it costs. Set by the
 *  client in Website → Delivery areas; never sent by the customer. */
export interface DeliveryZoneDto {
  id: string;
  name: string;
  area: string | null;
  fee: number;
  minOrder: number | null;
  sortOrder: number;
}

/** One web order in the staff panel. Both status ladders are included on
 *  purpose: PaymentStatus is money, FulfilmentStatus is food. */
export interface WebOrderAdminDto {
  id: string;
  orderNumber: string;
  trackingCode: string;
  placedAtUtc: string;
  fulfilmentStatus: 'Received' | 'Preparing' | 'OutForDelivery' | 'Delivered' | 'Cancelled';
  paymentStatus: 'Pending' | 'Paid' | 'Failed' | 'Refunded';
  paymentMethod: 'cash' | 'fonepay' | 'esewa';
  grandTotal: number;
  deliveryFee: number;
  customerName: string;
  phone: string;
  deliveryAddress: string | null;
  customerNote: string | null;
  fulfilmentNote: string | null;
  lastPaymentDetail: string | null;
}

export interface DiningTableDto {
  id: string;
  branchId: string;
  branchName: string;
  tableNumber: string;
  floorLabel: string | null;
  seats: number;
  status: 'Vacant' | 'Occupied' | 'PartiallyPaid';
}

export interface TerminalDto {
  id: string;
  branchId: string;
  branchName: string;
  name: string;
  isActive: boolean;
}

/** A counter PC locked to one register (backend DeviceBindingService).
 *  The POS gate registers on first visit; server-side enforcement checks
 *  every session/order/payout of this device against terminalName. */
export interface DeviceBindingDto {
  id: string;
  branchId: string;
  deviceId: string;
  terminalName: string;
  boundAtUtc: string;
}

/** One enrolled Phase 3 print agent (Settings → Terminals): heartbeat
 *  freshness is the admin's "is my agent actually polling?" signal. */
export interface PrintAgentStatusDto {
  agentId: string;
  deviceId: string;
  terminalName: string;
  branchId: string;
  lastSeenUtc: string | null;
  agentVersion: string | null;
  online: boolean;
}

/** A one-time agent enrollment code — shown to the admin exactly once. */
export interface EnrollCodeDto {
  code: string;
  expiresAtUtc: string;
  branchId: string;
  name: string;
}

export type OrderType = 'DineIn' | 'Takeaway' | 'Delivery' | 'Counter';
export type OrderStatus = 'Open' | 'PartiallyPaid' | 'Paid' | 'Cancelled' | 'OnHold';

export interface OrderLineDto {
  id: string;
  productId: string;
  productName: string;
  quantity: number;
  unitPrice: number;
  note: string | null;
  kotStation: string | null;
  kotStatus: string;
  lineTotalAmount: number;
  cancelReason: string | null;
  unitName?: string | null;
  isVatApplicable: boolean;
}

/** Kitchen-display line. kotStatus: 'Sent' (to make), 'Preparing', or 'Ready'
 *  (released by the kitchen — the POS can no longer cancel it). */
export interface KitchenLineDto {
  id: string;
  productId: string;
  productName: string;
  quantity: number;
  note: string | null;
  kotStatus: string;
  kotStation: string | null;
  releasedAtUtc: string | null;
  prepTimeMinutes: number | null;
}

/** One order/ticket on the kitchen display, carrying that station's in-flight lines. */
export interface KitchenTicketDto {
  orderId: string;
  orderNumber: string;
  orderType: OrderType;
  tableNumber: string | null;
  guestCount: number | null;
  openedAtUtc: string;
  note: string | null;
  lines: KitchenLineDto[];
}

export interface OrderPaymentDto {
  id: string;
  amount: number;
  paymentMode: string;
  paidByLabel: string | null;
  paidAtUtc: string;
  chequeBankName: string | null;
  chequeNumber: string | null;
  chequeDate: string | null;
  /** Set only when paymentMode is StaffCredit — the employee the sale is charged to. */
  employeeId: string | null;
}

/** Optional fields carried only by Cheque/Pdc payments. */
export interface ChequeDetails {
  chequeBankName: string;
  chequeNumber: string;
  chequeDate: string;
}

/** One cheque the company is party to. Received cheques sit in Cheques in
 * Hand until deposited (POS sale = 'Order' source, or a party payment with
 * direction 'Received'); issued cheques (direction 'Paid') sit in the
 * Cheques Issued liability until the bank honours them. */
export interface OutstandingChequeDto {
  chequeId: string;
  source: string;
  direction: string | null;
  bankName: string;
  chequeNumber: string;
  chequeDate: string | null;
  amount: number;
  receivedFrom: string;
  receivedDate: string;
  maturityDate: string | null;
}

export interface OrderDto {
  id: string;
  orderNumber: string;
  orderType: OrderType;
  tableId: string | null;
  tableNumber: string | null;
  guestCount: number | null;
  customerId: string | null;
  customerName: string | null;
  status: OrderStatus;
  subTotalAmount: number;
  discountAmount: number;
  discountOfferId?: string | null;
  discountOfferName?: string | null;
  discountManagedByUser?: boolean;
  vatAmount: number;
  roundOffAmount: number;
  grandTotalAmount: number;
  amountPaid: number;
  amountRemaining: number;
  changeAmount: number;
  note: string | null;
  cancelReason: string | null;
  billType: 'Pan' | 'Vat' | null;
  billNo: string | null;
  terminalName: string | null;
  openedAtUtc: string;
  closedAtUtc: string | null;
  invoicePrintCount: number;
  cbmsSynced: boolean | null;
  cbmsSyncError: string | null;
  lines: OrderLineDto[];
  payments: OrderPaymentDto[];
}

export interface BillSerialState {
  panLastSerial: number;
  vatLastSerial: number;
  fiscalYearLabel: string;
}

export interface BillableSaleDto {
  orderId: string;
  billNo: string;
  billType: 'Vat' | 'Pan';
  orderNumber: string;
  closedAtUtc: string;
  customerName: string | null;
  terminalName: string | null;
  grandTotalAmount: number;
  lineCount: number;
}

export interface NextCreditNoteNumberDto {
  creditNoteNumber: string;
  serial: number;
  fiscalYearLabel: string;
}

export interface SalesReturnLineDto {
  id: string;
  productId: string;
  productName: string;
  quantity: number;
  unitPrice: number;
  lineTotalAmount: number;
}

export interface SalesReturnDto {
  id: string;
  creditNoteNumber: string;
  orderId: string;
  returnDate: string;
  returnDateBs: string | null;
  reason: string;
  billType: 'Vat' | 'Pan';
  originalBillNo: string;
  customerName: string | null;
  customerAddress: string | null;
  customerPhone: string | null;
  customerVatOrPanNumber: string | null;
  terminalName: string | null;
  subTotalAmount: number;
  discountAmount: number;
  vatAmount: number;
  roundOffAmount: number;
  grandTotalAmount: number;
  returnedAtUtc: string;
  lines: SalesReturnLineDto[];
  cbmsSynced: boolean | null;
  cbmsSyncError: string | null;
}

export interface PayoutDto {
  id: string;
  payoutNumber: string;
  payoutDate: string;
  payoutDateUtc: string;
  amount: number;
  reason: string;
  receivedByName: string | null;
  cashierName: string | null;
  terminalName: string | null;
  accountId: string;
  accountName: string;
  journalEntryId: string | null;
  voidedAtUtc: string | null;
}

export interface CreatePayoutRequest {
  amount: number;
  reason: string;
  receivedByName?: string | null;
  terminalName?: string | null;
  accountId?: string | null;
}

export interface OpenSessionRequest {
  terminalName: string;
  float: number;
}

export interface PosSessionSummaryDto {
  id: string;
  terminalName: string;
  cashierName: string | null;
  floatAmount: number;
  openedAtUtc: string;
  cashCollected: number;
  cardCollected: number;
  otherCollected: number;
  refundCash: number;
  payoutTotal: number;
  expectedCash: number;
  openedByUserId: string | null;
}

export interface OpenSessionListDto {
  id: string;
  terminalName: string;
  cashierName: string | null;
  floatAmount: number;
  openedAtUtc: string;
}

export interface ClosedSessionDto {
  id: string;
  terminalName: string;
  cashierName: string | null;
  floatAmount: number;
  openedAtUtc: string;
  closedAtUtc: string;
  cashCollected: number;
  cardCollected: number;
  otherCollected: number;
  refundCash: number;
  payoutTotal: number;
  expectedCash: number;
  declaredCash: number;
  variance: number;
}

export interface CloseSessionRequest {
  declaredCash: number;
  note?: string | null;
}

export interface BusinessDaySummaryDto {
  businessDate: string;
  notes: string | null;
  closedAtUtc: string | null;
  cashCollected: number;
  cardCollected: number;
  otherCollected: number;
  refundCash: number;
  payoutTotal: number;
  expectedCashTotal: number;
  sessions: ClosedSessionDto[];
  unclosedTerminals: string[];
  openTables: string[];
}

export interface EndDayRequest {
  businessDate: string;
  declaredCashTotal: number;
  notes?: string | null;
}

export interface ReturnableBillLineDto {
  orderLineId: string;
  productId: string;
  productName: string;
  quantity: number;
  unitPrice: number;
  lineTotalAmount: number;
  isVatApplicable: boolean;
  productType: string;
  isRecipe: boolean;
}

export interface ReturnableBillDto {
  orderId: string;
  orderNumber: string;
  billNo: string;
  billType: 'Vat' | 'Pan';
  closedAtUtc: string;
  customerName: string | null;
  terminalName: string | null;
  subTotalAmount: number;
  discountAmount: number;
  vatAmount: number;
  roundOffAmount: number;
  grandTotalAmount: number;
  vatRatePercent: number;
  lines: ReturnableBillLineDto[];
}

export interface CreateSalesReturnLineRequest {
  orderLineId: string;
  quantity: number;
}

export interface CreateSalesReturnRequest {
  orderId: string;
  reason: string;
  lines: CreateSalesReturnLineRequest[];
}

export interface DiscountOfferDto {
  id: string;
  name: string;
  discountType: 'Percent' | 'Amount';
  value: number;
  validFrom: string | null;
  validTo: string | null;
  dailyStartTime: string | null;
  dailyEndTime: string | null;
  applyToAllProducts: boolean;
  productIds: string[];
  productNames: string[];
  productGroupIds: string[];
  productGroupNames: string[];
  isActive: boolean;
  availability: 'Active' | 'Upcoming' | 'Closed' | 'Expired' | 'Inactive';
}

export interface SalesSummaryDto {
  fromDate: string;
  toDate: string;
  orderCount: number;
  subTotal: number;
  discount: number;
  vat: number;
  grandTotal: number;
  byPaymentMode: { paymentMode: string; amount: number }[];
}

export interface SalesForecastDayDto {
  date: string;
  dayOfWeek: string;
  isWeekend: boolean;
  predictedAmount: number;
  predictedOrders: number;
  basisAmount: number;
  sampleCount: number;
}

export interface SalesForecastHistoryDayDto {
  date: string;
  dayOfWeek: string;
  isWeekend: boolean;
  amount: number;
  orderCount: number;
}

export interface SalesForecastDto {
  fromDate: string;
  toDate: string;
  historyDays: number;
  forecastDays: number;
  historyTotal: number;
  historyAvgDaily: number;
  historyOrderCount: number;
  totalPredicted: number;
  avgPredictedDaily: number;
  trendPercent: number;
  method: string;
  rows: SalesForecastDayDto[];
  history: SalesForecastHistoryDayDto[];
}

export interface SalesItemwiseLineDto {
  orderId: string;
  orderNumber: string;
  productId: string;
  productName: string;
  categoryName: string | null;
  customerName: string | null;
  billNo: string | null;
  orderType: string;
  closedAtUtc: string;
  terminalName: string | null;
  quantity: number;
  unitPrice: number;
  amount: number;
}

export interface SalesItemwiseDto {
  fromDate: string;
  toDate: string;
  totalQuantity: number;
  totalAmount: number;
  lines: SalesItemwiseLineDto[];
}

export interface ReorderSuggestionDto {
  productId: string;
  productName: string;
  reorderLevel: number;
  currentBalance: number;
  shortBy: number;
}

// ---- Masters: Groups, Parties, Discount Offers ----

export interface ProductGroupDto {
  id: string;
  name: string;
  code: number;
}

export type PartyType = 'Supplier' | 'Customer' | 'Both';

export interface PartyDto {
  id: string;
  partyType: PartyType;
  name: string;
  phone: string | null;
  email: string | null;
  address: string | null;
  vatOrPanNumber: string | null;
  openingBalanceAmount: number;
  openingBalanceType: 'Dr' | 'Cr';
  creditLimit: number | null;
  isMember: boolean;
  grade: string | null;
  loyaltyPoints: number;
  isActive: boolean;
}

export interface LoyaltySettingsDto {
  silverEarnRate: number;
  goldEarnRate: number;
  platinumEarnRate: number;
  silverRedeemRsPerPoint: number;
  goldRedeemRsPerPoint: number;
  platinumRedeemRsPerPoint: number;
}

// ---- Auth: Roles & Users ----

export type PermissionSection = 'Billing' | 'Masters' | 'Transactions' | 'Reports' | 'Accounts' | 'Workforce' | 'Hotel' | 'Settings' | 'Appointments';
export const PERMISSION_SECTIONS: PermissionSection[] = ['Billing', 'Masters', 'Transactions', 'Reports', 'Accounts', 'Workforce', 'Hotel', 'Settings', 'Appointments'];

// Mirrors the backend's PermissionFeatures.ModuleByFeature mapper + the
// PermissionFeature enum (Enums.cs) 1:1 — keep these in sync when adding pages.
export interface PermissionFeatureInfo {
  feature: string;
  module: PermissionSection;
  label: string;
}

export const PERMISSION_FEATURES: PermissionFeatureInfo[] = [
  // Billing
  { feature: 'Dashboard', module: 'Billing', label: 'Dashboard' },
  { feature: 'Order', module: 'Billing', label: 'POS Billing' },
  { feature: 'Billing', module: 'Billing', label: 'Billing' },
  // Masters
  { feature: 'Product', module: 'Masters', label: 'Products' },
  { feature: 'Unit', module: 'Masters', label: 'Units' },
  { feature: 'Category', module: 'Masters', label: 'Categories' },
  { feature: 'ProductGroup', module: 'Masters', label: 'Product Groups' },
  { feature: 'Bom', module: 'Masters', label: 'BOMs' },
  { feature: 'Party', module: 'Masters', label: 'Parties' },
  { feature: 'Member', module: 'Masters', label: 'Members' },
  { feature: 'Table', module: 'Masters', label: 'Tables' },
  { feature: 'Warehouse', module: 'Masters', label: 'Warehouses' },
  { feature: 'DiscountOffer', module: 'Masters', label: 'Discount Offers' },
  // Transactions
  { feature: 'Purchase', module: 'Transactions', label: 'Purchases' },
  { feature: 'PurchaseReturn', module: 'Transactions', label: 'Purchase Returns' },
  { feature: 'StockTransfer', module: 'Transactions', label: 'Stock Transfers' },
  { feature: 'StockAdjustment', module: 'Transactions', label: 'Stock Adjustments' },
  { feature: 'StockSettlement', module: 'Transactions', label: 'Stock Settlements' },
  { feature: 'OpeningStock', module: 'Transactions', label: 'Opening Stock' },
  // Reports
  { feature: 'Report', module: 'Reports', label: 'Reports' },
  // Accounts
  { feature: 'AccountLedger', module: 'Accounts', label: 'Account Ledgers' },
  { feature: 'AccountSubLedger', module: 'Accounts', label: 'Account Sub-Ledgers' },
  { feature: 'AccountGroup', module: 'Accounts', label: 'Account Groups' },
  { feature: 'JournalVoucher', module: 'Accounts', label: 'Journal Vouchers' },
  { feature: 'PaymentVoucher', module: 'Accounts', label: 'Payment Vouchers' },
  { feature: 'ReceiptVoucher', module: 'Accounts', label: 'Receipt Vouchers' },
  { feature: 'BalanceConfirmation', module: 'Accounts', label: 'Balance Confirmations' },
  { feature: 'BankReconciliation', module: 'Accounts', label: 'Bank Reconciliation' },
  { feature: 'PartyReconciliation', module: 'Accounts', label: 'Party Reconciliation' },
  { feature: 'OpeningBalance', module: 'Accounts', label: 'Opening Balances' },
  // Workforce
  { feature: 'Employee', module: 'Workforce', label: 'Employees' },
  { feature: 'ShiftRoster', module: 'Workforce', label: 'Shift Rosters' },
  { feature: 'Attendance', module: 'Workforce', label: 'Attendance' },
  { feature: 'Leave', module: 'Workforce', label: 'Leave' },
  { feature: 'Advance', module: 'Workforce', label: 'Advances' },
  { feature: 'SalaryStructure', module: 'Workforce', label: 'Salary Structures' },
  { feature: 'Payroll', module: 'Workforce', label: 'Payroll' },
  // Hotel
  { feature: 'HotelRoomType', module: 'Hotel', label: 'Room Types' },
  { feature: 'HotelRoom', module: 'Hotel', label: 'Rooms' },
  { feature: 'HotelRatePlan', module: 'Hotel', label: 'Rate Plans' },
  { feature: 'HotelGuestCategory', module: 'Hotel', label: 'Guest Categories' },
  { feature: 'HotelCurrency', module: 'Hotel', label: 'Currencies & Rates' },
  { feature: 'HotelCancellationPolicy', module: 'Hotel', label: 'Cancellation Policies' },
  { feature: 'HotelGuest', module: 'Hotel', label: 'Guests' },
  { feature: 'HotelReservation', module: 'Hotel', label: 'Reservations' },
  { feature: 'HotelFrontDesk', module: 'Hotel', label: 'Front Desk' },
  { feature: 'HotelHousekeeping', module: 'Hotel', label: 'Housekeeping' },
  { feature: 'HotelNightAudit', module: 'Hotel', label: 'Night Audit' },
  { feature: 'HotelBanquet', module: 'Hotel', label: 'Banquet' },
  // Settings
  { feature: 'User', module: 'Settings', label: 'Users & Roles' },
  { feature: 'Utility', module: 'Settings', label: 'Utilities' },
  { feature: 'BusinessSetting', module: 'Settings', label: 'Business Settings' },
  // Appointments (barber/salon booking)
  { feature: 'Appointment', module: 'Appointments', label: 'Appointments' },
];

// Kept for backwards compatibility with call sites still using section names.
export const PERMISSION_MODULES: string[] = PERMISSION_SECTIONS;

export interface RoleDto {
  id: string;
  name: string;
  isSystemRole: boolean;
  permissions: PermissionDto[];
  billing: RoleBillingPolicyDto;
}

/** Client submits only page code + flags; the module grouping is derived
 * server-side from the feature (mirrors RolePermissionInput). */
export interface RolePermissionInput {
  feature: string;
  canView: boolean;
  canCreate: boolean;
  canEdit: boolean;
  canDelete: boolean;
  canPrint: boolean;
  canApprove: boolean;
}

export interface UpsertRoleRequest {
  name: string;
  permissions: RolePermissionInput[];
  billing: RoleBillingPolicyDto;
}

export interface UserDto {
  id: string;
  fullName: string;
  email: string | null;
  username: string;
  roleId: string;
  roleName: string;
  defaultBranchId: string | null;
  defaultBranchName: string | null;
  employeeId: string | null;
  isActive: boolean;
  lastLoginAtUtc: string | null;
}

// ---- Inventory: Adjustments, Transfers, Opening Stock, Ledger ----

export interface StockAdjustmentCountDto {
  productId: string;
  productName: string;
  unitName: string;
  balance: number;
}

export interface StockAdjustmentLineDto {
  id: string;
  productId: string;
  productName: string;
  systemQuantity: number;
  countedQuantity: number;
  variance: number;
}

export interface StockAdjustmentDto {
  id: string;
  adjustmentNumber: string;
  warehouseId: string;
  warehouseName: string;
  adjustmentDate: string;
  adjustmentDateBs?: string | null;
  narration?: string | null;
  status: 'Posted';
  lines: StockAdjustmentLineDto[];
}

export type StockTransferStatus = 'Draft' | 'InTransit' | 'Completed' | 'Cancelled';

export interface StockTransferLineDto {
  id: string;
  productId: string;
  productName: string;
  unitId: string;
  unitName: string;
  quantity: number;
}

export interface StockTransferDto {
  id: string;
  transferNumber: string;
  fromWarehouseId: string;
  fromWarehouseName: string;
  toWarehouseId: string;
  toWarehouseName: string;
  transferDate: string;
  transferDateBs?: string | null;
  narration?: string | null;
  status: StockTransferStatus;
  lines: StockTransferLineDto[];
}

export interface NextStockTransferNumberDto {
  transferNumber: string;
  serial: number;
  fiscalYear: string;
}

export interface NextStockAdjustmentNumberDto {
  adjustmentNumber: string;
  serial: number;
  fiscalYear: string;
}

export interface StockSettlementLineDto {
  id: string;
  productId: string;
  productName: string;
  unitName: string;
  systemQuantity: number;
  writeOffQuantity: number;
  remainingQuantity: number;
  reason?: string | null;
}

export interface StockSettlementDto {
  id: string;
  settlementNumber: string;
  warehouseId: string;
  warehouseName: string;
  settlementDate: string;
  settlementDateBs?: string | null;
  reason?: string | null;
  narration?: string | null;
  status: 'Posted';
  lines: StockSettlementLineDto[];
}

export interface NextStockSettlementNumberDto {
  settlementNumber: string;
  serial: number;
  fiscalYear: string;
}

export interface CreateStockTransferRequest {
  fromWarehouseId: string;
  toWarehouseId: string;
  transferDate: string;
  transferDateBs?: string | null;
  narration?: string | null;
}

export interface UpdateStockTransferHeaderRequest {
  fromWarehouseId: string;
  toWarehouseId: string;
  transferDate: string;
  transferDateBs?: string | null;
  narration?: string | null;
}

export interface AddStockTransferLineRequest {
  productId: string;
  unitId: string;
  quantity: number;
}

export interface UpdateStockTransferLineRequest {
  unitId: string;
  quantity: number;
}

export type OpeningStockStatus = 'Draft' | 'Posted';

export interface OpeningStockLineDto {
  id: string;
  productId: string;
  productName: string;
  quantity: number;
  unitCost: number;
}

export interface OpeningStockDto {
  id: string;
  voucherNumber: string;
  warehouseId: string;
  warehouseName: string;
  openingDate: string;
  openingDateBs?: string | null;
  narration?: string | null;
  status: OpeningStockStatus;
  totalValue: number;
  lines: OpeningStockLineDto[];
}

export interface NextOpeningStockNumberDto {
  voucherNumber: string;
  serial: number;
  fiscalYear: string;
}

export interface CarryForwardLineDto {
  productId: string;
  productName: string;
  quantity: number;
  unitCost: number;
}

export interface CarryForwardPreviewDto {
  warehouseId: string;
  warehouseName: string;
  openingDate: string;
  previousFiscalYear: string;
  lines: CarryForwardLineDto[];
}

export interface CreateOpeningStockLineRequest {
  productId: string;
  quantity: number;
  unitCost: number;
}

export interface CreateOpeningStockRequest {
  warehouseId: string;
  openingDate: string;
  openingDateBs?: string | null;
  narration?: string | null;
  lines: CreateOpeningStockLineRequest[];
}

export interface StockLedgerEntryDto {
  id: string;
  movementDate: string;
  productId: string;
  productName: string;
  warehouseId: string;
  warehouseName: string;
  quantityIn: number;
  quantityOut: number;
  runningBalance: number;
  referenceType: string;
  referenceId: string;
  referenceNo?: string | null;
  partyName?: string | null;
  unitPrice: number;
  amount: number;
}

export interface StockBalanceDto {
  productId: string;
  productName: string;
  warehouseId: string;
  warehouseName: string;
  balance: number;
}

export interface StockSummaryBreakdownDto {
  referenceType: string;
  quantityIn: number;
  quantityOut: number;
}

export interface StockSummaryRowDto {
  productId: string;
  productName: string;
  warehouseId: string;
  warehouseName: string;
  opening: number;
  stockIn: number;
  stockOut: number;
  balance: number;
  rate: number;
  amount: number;
  breakdown: StockSummaryBreakdownDto[];
}

// ---- Purchase ----

export type DocumentStatus = 'Draft' | 'Posted' | 'Cancelled';

export interface PurchaseInvoiceLineDto {
  id: string;
  productId: string | null;
  productName: string | null;
  accountId: string | null;
  accountName: string | null;
  description: string | null;
  unitId: string;
  unitName: string;
  quantity: number;
  rate: number;
  discountPercent: number;
  discountType: string;
  discountValue: number;
  vatPercent: number;
  lineAmount: number;
}

export interface PurchaseInvoiceDto {
  id: string;
  invoiceNumber: string;
  supplierId: string;
  supplierName: string;
  supplierReferenceNo: string | null;
  invoiceDate: string;
  invoiceDateBs: string | null;
  paymentTerms: string | null;
  billType: string;
  mode: string;
  discountType: string;
  discountValue: number;
  status: DocumentStatus;
  subTotalAmount: number;
  discountAmount: number;
  vatAmount: number;
  roundOffAmount: number;
  grandTotalAmount: number;
  amountPaid: number;
  amountRemaining: number;
  narration: string | null;
  chequeBankName: string | null;
  chequeNumber: string | null;
  chequeDate: string | null;
  ledgerAccountId: string | null;
  ledgerAccountName: string | null;
  subLedgerId: string | null;
  subLedgerName: string | null;
  lines: PurchaseInvoiceLineDto[];
}

export interface PurchaseReturnLineDto {
  id: string;
  productId: string | null;
  productName: string | null;
  accountId: string | null;
  accountName: string | null;
  description: string | null;
  unitId: string;
  unitName: string;
  quantity: number;
  rate: number;
  discountPercent: number;
  discountType: string;
  discountValue: number;
  vatPercent: number;
  lineAmount: number;
}

export interface PurchaseReturnDto {
  id: string;
  returnNumber: string;
  supplierId: string;
  supplierName: string;
  originalPurchaseInvoiceId: string | null;
  refInvoiceNumber: string | null;
  returnDate: string;
  returnDateBs: string | null;
  billType: string;
  mode: string;
  discountType: string;
  discountValue: number;
  status: DocumentStatus;
  subTotalAmount: number;
  discountAmount: number;
  vatAmount: number;
  roundOffAmount: number;
  grandTotalAmount: number;
  narration: string | null;
  lines: PurchaseReturnLineDto[];
}

export interface ReturnableItemDto {
  productId: string | null;
  productName: string | null;
  accountId: string | null;
  accountName: string | null;
  description: string | null;
  baseUnitId: string;
  baseUnitName: string;
  quantityPurchased: number;
  quantityReturned: number;
  quantityRemaining: number;
  rate: number;
  vatPercent: number;
}

export interface ReturnableItemsDto {
  invoiceId: string;
  items: ReturnableItemDto[];
}

// ---- Accounting ----

export type AccountType = 'Asset' | 'Liability' | 'Equity' | 'Income' | 'Expense';

export interface ChartOfAccountDto {
  id: string;
  name: string;
  accountType: AccountType;
  parentAccountId: string | null;
  parentAccountName: string | null;
  isSystemAccount: boolean;
  isGroup: boolean;
}

export interface JournalEntryLineDto {
  id: string;
  accountId: string;
  accountName: string;
  debitAmount: number;
  creditAmount: number;
  lineNarration: string | null;
}

export interface JournalEntryDto {
  id: string;
  journalNumber: string;
  entryDate: string;
  narration: string | null;
  status: DocumentStatus;
  totalDebit: number;
  totalCredit: number;
  lines: JournalEntryLineDto[];
}

/** Preview of the next JV- number, shown on the New Journal Entry form. */
export interface NextJournalNumberDto {
  journalNumber: string;
}

export interface PartyPaymentDto {
  id: string;
  partyId: string;
  partyName: string;
  direction: 'Paid' | 'Received';
  amount: number;
  paymentMode: string;
  voucherNumber: string;
  referenceType: string | null;
  referenceId: string | null;
  paymentDate: string;
  narration: string | null;
  chequeBankName: string | null;
  chequeNumber: string | null;
  chequeDate: string | null;
}

/** Preview of the next PV-/RV- voucher number for one direction, shown on
 *  the New Payment/Receipt Voucher form. */
export interface NextPartyPaymentVoucherNumberDto {
  voucherNumber: string;
}

export interface OpeningBalanceDto {
  id: string;
  partyId: string | null;
  partyName: string | null;
  accountId: string | null;
  accountName: string | null;
  amount: number;
  balanceType: 'Dr' | 'Cr';
  asOfDate: string;
}

/** One line of an Opening Balance voucher (exactly one target set). */
export interface OpeningBalanceVoucherLineDto {
  id: string;
  partyId: string | null;
  partyName: string | null;
  accountId: string | null;
  accountName: string | null;
  amount: number;
  balanceType: 'Dr' | 'Cr';
}

/** A whole Opening Balance voucher — every row sharing one "OP-…" number. */
export interface OpeningBalanceVoucherDto {
  voucherNumber: string;
  asOfDate: string;
  narration: string | null;
  totalDebit: number;
  totalCredit: number;
  lines: OpeningBalanceVoucherLineDto[];
}

export interface OpeningBalanceVoucherSummaryDto {
  voucherNumber: string;
  asOfDate: string;
  narration: string | null;
  lineCount: number;
  totalDebit: number;
  totalCredit: number;
}

/** Preview of the next OP- number shown on the New Opening Balance form. */
export interface NextOpeningBalanceNumberDto {
  voucherNumber: string;
}

// ---- Reports ----

export interface PurchaseSummaryDto {
  fromDate: string;
  toDate: string;
  invoiceCount: number;
  invoiceTotal: number;
  returnCount: number;
  returnTotal: number;
  netPurchase: number;
}

export interface VatSummaryDto {
  fromDate: string;
  toDate: string;
  salesVatCollected: number;
  purchaseVatPaid: number;
  netVatPayable: number;
}

export interface StockValuationRowDto {
  productId: string;
  productName: string;
  unitName: string;
  balance: number;
  unitCost: number;
  value: number;
}

export interface StockValuationDto {
  totalValue: number;
  rows: StockValuationRowDto[];
}

export interface TrialBalanceRowDto {
  accountId: string;
  accountName: string;
  accountType: string;
  debit: number;
  credit: number;
  /** Indentation depth in the hierarchical view (0 = top of a section). */
  level: number;
  /** True for a group row, whose debit/credit is the roll-up of everything
   *  beneath it — never sum group rows together with their own children. */
  isGroup: boolean;
}

export interface TrialBalanceDto {
  asOfDate: string;
  totalDebit: number;
  totalCredit: number;
  rows: TrialBalanceRowDto[];
  groupedRows: TrialBalanceRowDto[];
}

/** One row of a group-hierarchical statement (the Tally-style view): a group
 *  carries its subtree subtotal with its ledgers indented underneath; empty
 *  branches are dropped server-side, so a missing group means "nothing here". */
export interface ReportRowDto {
  accountId: string | null;
  name: string;
  accountType: string;
  level: number;
  isGroup: boolean;
  amount: number;
}

export interface CurrentBalanceDto {
  id: string;
  name: string;
  balanceType: 'Dr' | 'Cr';
  amount: number;
  asOfDate: string;
}

export interface ProfitLossLineDto {
  accountId: string;
  accountName: string;
  amount: number;
}

export interface ProfitLossDto {
  fromDate: string;
  toDate: string;
  totalIncome: number;
  totalExpenses: number;
  netProfit: number;
  incomeLines: ProfitLossLineDto[];
  expenseLines: ProfitLossLineDto[];
  incomeRows: ReportRowDto[];
  expenseRows: ReportRowDto[];
  directIncome: number;
  directExpenses: number;
  /** Direct Income − Direct Expenses; null when the chart has no Trading
   *  groups to build it from. */
  grossProfit: number | null;
}

export interface BalanceSheetLineDto {
  accountId: string;
  accountName: string;
  amount: number;
}

export interface BalanceSheetDto {
  asOfDate: string;
  totalAssets: number;
  totalLiabilities: number;
  totalEquity: number;
  retainedEarnings: number;
  totalLiabilitiesAndEquity: number;
  assetLines: BalanceSheetLineDto[];
  liabilityLines: BalanceSheetLineDto[];
  equityLines: BalanceSheetLineDto[];
  assetRows: ReportRowDto[];
  liabilityRows: ReportRowDto[];
  equityRows: ReportRowDto[];
}

/** A posted contra voucher (Tally F6): money moved between two of the
 *  company's own asset ledgers — Cash ↔ Bank — touching neither income nor
 *  expense. */
export interface ContraDto {
  journalEntryId: string;
  journalNumber: string;
  date: string;
  fromAccountId: string;
  fromAccountName: string;
  toAccountId: string;
  toAccountName: string;
  amount: number;
  narration: string | null;
}

export interface CreateContraRequest {
  date: string;
  fromAccountId: string;
  toAccountId: string;
  amount: number;
  narration?: string | null;
}

/** One row of the Day Book — ONE VOUCHER (unlike the Journal Register's
 *  one-row-per-account), with its type, number, source document and the
 *  ledgers it touched. */
export interface DayBookRowDto {
  journalEntryId: string;
  entryDate: string;
  journalNumber: string;
  voucherType: string | null;
  sourceDocumentNumber: string | null;
  narration: string | null;
  accounts: string;
  debit: number;
  credit: number;
}

export interface DayBookDto {
  fromDate: string;
  toDate: string;
  entryCount: number;
  totalDebit: number;
  totalCredit: number;
  rows: DayBookRowDto[];
}

export interface KotLineRowDto {
  orderLineId: string;
  productName: string;
  quantity: number;
  note: string | null;
  kotStatus: string;
}

export interface KotHistoryRowDto {
  printedAtUtc: string;
  orderNumber: string;
  tableName: string | null;
  station: string;
  isReprint: boolean;
  orderStatus: string;
  cashierName: string | null;
  lines: KotLineRowDto[];
}

export interface KotHistoryDto {
  fromDate: string;
  toDate: string;
  printCount: number;
  rows: KotHistoryRowDto[];
}

export interface KotProductSearchRowDto {
  printedAtUtc: string;
  orderNumber: string;
  tableName: string | null;
  station: string;
  quantity: number;
  isReprint: boolean;
  orderStatus: string;
  userName: string | null;
}

export interface KotProductSearchDto {
  fromDate: string;
  toDate: string;
  productName: string;
  rowCount: number;
  rows: KotProductSearchRowDto[];
}

export interface KotTimelineEventDto {
  timeUtc: string;
  kind: string;
  text: string;
  actor: string | null;
}

export interface KotTimelineRowDto {
  orderId: string;
  orderNumber: string;
  tableName: string | null;
  orderType: string;
  status: string;
  billNo: string | null;
  terminalName: string | null;
  openedAtUtc: string;
  closedAtUtc: string | null;
  grandTotalAmount: number;
  userName: string | null;
  events: KotTimelineEventDto[];
}

export interface KotTimelineDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  rows: KotTimelineRowDto[];
}

export interface RecipeSourcingLineDto {
  ingredientId: string;
  ingredientName: string;
  quantity: number;
  unitName: string;
  rate: number;
  lineCost: number;
  onHand: number;
}

export interface RecipeSourcingRowDto {
  recipeId: string;
  recipeName: string;
  unitCost: number;
  ingredients: RecipeSourcingLineDto[];
}

export interface RecipeSourcingDto {
  recipeCount: number;
  recipes: RecipeSourcingRowDto[];
}

export interface CashierBreakdownDto {
  cashierName: string;
  amount: number;
}

export interface SalesCollectionRowDto {
  paymentId: string;
  orderNumber: string;
  paidAtUtc: string;
  paymentMode: string;
  cashierName: string;
  amount: number;
}

export interface SalesCollectionDto {
  fromDate: string;
  toDate: string;
  totalCollected: number;
  byMode: { paymentMode: string; amount: number }[];
  byCashier: CashierBreakdownDto[];
  rows: SalesCollectionRowDto[];
}

export interface SalesBookRowDto {
  orderId: string;
  orderNumber: string;
  billNo: string | null;
  billType: string | null;
  orderType: string;
  tableName: string | null;
  customerName: string | null;
  closedAtUtc: string;
  lineCount: number;
  subTotal: number;
  discount: number;
  vat: number;
  roundOff: number;
  grandTotal: number;
  paymentModes: string | null;
  terminalName: string | null;
  /** The bill's optional remark (why credit was given, a name, a table note).
   *  Credit-note rows carry the return's mandatory reason instead. */
  remarks: string | null;
  /** The bill's items — present only when the report runs in Detail
   *  granularity; Summary leaves it null. */
  lines: SalesBookLineDto[] | null;
}

/** One item line inside a Sales Book bill (Detail granularity). */
export interface SalesBookLineDto {
  productName: string;
  quantity: number;
  unitPrice: number;
  amount: number;
}

export interface SalesBookDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalSubTotal: number;
  totalDiscount: number;
  totalVat: number;
  totalGrandTotal: number;
  rows: SalesBookRowDto[];
}

export interface MaterializedViewRowDto {
  fiscalYear: string;
  billNo: string;
  customerName: string;
  customerPan: string;
  billDate: string;
  amount: number;
  discount: number;
  taxableAmount: number;
  taxAmount: number;
  totalAmount: number;
  syncWithIrd: boolean;
  isBillPrinted: boolean;
  isBillActive: boolean;
  printedTime: string | null;
  printNo: number;
  enteredBy: string;
  printedBy: string;
  edate: string;
  stamp: string;
  isRealtime: boolean;
  paymentMethod: string;
  vatRefundAmount: number;
  transactionId: string;
}

export interface MaterializedViewDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalAmount: number;
  totalDiscount: number;
  totalTaxable: number;
  totalTax: number;
  totalGrand: number;
  rows: MaterializedViewRowDto[];
}

export interface VatSalesReturnRowDto {
  miti: string;
  invoiceNo: string;
  buyerName: string;
  buyerPan: string;
  itemName: string;
  qty: number;
  totalValue: number;
  nonTaxableValue: number;
  taxableValue: number;
  vat: number;
  exportValue: number;
  country: string;
  exportPpNo: string;
  exportPpDate: string;
}

export interface VatSalesReturnDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalValue: number;
  totalNonTaxable: number;
  totalTaxable: number;
  totalVat: number;
  totalExport: number;
  rows: VatSalesReturnRowDto[];
}

export interface VatSalesRegisterRowDto {
  miti: string;
  invoiceNo: string;
  buyerName: string;
  buyerPan: string;
  itemName: string;
  qty: number;
  unit: string;
  totalValue: number;
  nonTaxableValue: number;
  taxableValue: number;
  vat: number;
  exportValue: number;
  country: string;
  exportPpNo: string;
  exportPpDate: string;
}

export interface VatSalesRegisterDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalValue: number;
  totalNonTaxable: number;
  totalTaxable: number;
  totalVat: number;
  totalExport: number;
  rows: VatSalesRegisterRowDto[];
}

export interface SalesReturnReportLineDto {
  productId: string;
  productName: string;
  quantity: number;
  rate: number;
  amount: number;
}

export interface SalesReturnReportRowDto {
  returnId: string;
  returnDate: string;
  fiscalYear: string;
  creditNoteNumber: string;
  originalBillNo: string;
  billType: string;
  customerName: string;
  customerPan: string;
  returnDateBs: string;
  amount: number;
  discount: number;
  taxableAmount: number;
  taxAmount: number;
  totalAmount: number;
  reason: string;
  returnedAtUtc: string;
  lines: SalesReturnReportLineDto[];
}

export interface SalesReturnReportDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalAmount: number;
  totalDiscount: number;
  totalTaxable: number;
  totalTax: number;
  totalGrand: number;
  rows: SalesReturnReportRowDto[];
}

export interface VatPurchaseReturnRowDto {
  miti: string;
  returnNo: string;
  supplierName: string;
  supplierPan: string;
  itemName: string;
  qty: number;
  unit: string;
  totalValue: number;
  nonTaxableValue: number;
  taxableValue: number;
  vat: number;
  exportValue: number;
  country: string;
  exportPpNo: string;
  exportPpDate: string;
}

export interface VatPurchaseReturnDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalValue: number;
  totalNonTaxable: number;
  totalTaxable: number;
  totalVat: number;
  totalExport: number;
  rows: VatPurchaseReturnRowDto[];
}

export interface SalesProfitabilityRowDto {
  productId: string;
  productName: string;
  quantity: number;
  revenue: number;
  cogs: number;
  grossProfit: number;
  marginPercent: number;
}

export interface SalesProfitabilityDto {
  fromDate: string;
  toDate: string;
  totalRevenue: number;
  totalCogs: number;
  totalGrossProfit: number;
  rows: SalesProfitabilityRowDto[];
}

export interface SellerRankingDto {
  productId: string;
  productName: string;
  quantity: number;
  amount: number;
}

export interface SalesRankingDto {
  fromDate: string;
  toDate: string;
  rows: SellerRankingDto[];
}

export interface PurchaseBookRowDto {
  invoiceId: string;
  invoiceDate: string;
  invoiceNumber: string;
  supplierName: string;
  billType: string;
  lineCount: number;
  subTotal: number;
  discount: number;
  vat: number;
  roundOff: number;
  grandTotal: number;
}

export interface PurchaseBookDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalSubTotal: number;
  totalDiscount: number;
  totalVat: number;
  totalGrandTotal: number;
  rows: PurchaseBookRowDto[];
}

export interface PurchaseItemwiseLineDto {
  invoiceId: string;
  invoiceNumber: string;
  invoiceDate: string;
  supplierName: string;
  productId: string | null;
  productName: string | null;
  categoryName: string | null;
  quantity: number;
  rate: number;
  amount: number;
}

export interface PurchaseItemwiseDto {
  fromDate: string;
  toDate: string;
  totalQuantity: number;
  totalAmount: number;
  lines: PurchaseItemwiseLineDto[];
}

export interface PurchaseReturnLineDto {
  productId: string | null;
  productName: string | null;
  quantity: number;
  rate: number;
  amount: number;
}

export interface PurchaseReturnRowDto {
  returnId: string;
  returnDate: string;
  returnNumber: string;
  supplierName: string;
  originalInvoiceNumber: string | null;
  grandTotal: number;
  lines: PurchaseReturnLineDto[];
}

export interface PurchaseReturnDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalAmount: number;
  rows: PurchaseReturnRowDto[];
}

export interface VatPurchaseRegisterRowDto {
  miti: string;
  invoiceNo: string;
  supplierName: string;
  supplierPan: string;
  itemName: string;
  qty: number;
  unit: string;
  totalValue: number;
  nonTaxableValue: number;
  taxableValue: number;
  vat: number;
  exportValue: number;
  country: string;
  exportPpNo: string;
  exportPpDate: string;
}

export interface VatPurchaseRegisterDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalValue: number;
  totalNonTaxable: number;
  totalTaxable: number;
  totalVat: number;
  totalExport: number;
  rows: VatPurchaseRegisterRowDto[];
}

export interface CancelledKotRowDto {
  orderId: string;
  orderNumber: string;
  openedAtUtc: string;
  orderType: string;
  tableName: string | null;
  grandTotal: number;
  reason: string | null;
  cashierName: string | null;
}

export interface CancelledKotDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalAmount: number;
  rows: CancelledKotRowDto[];
}

export interface JournalRegisterRowDto {
  lineId: string;
  journalEntryId: string;
  entryDate: string;
  journalNumber: string;
  accountName: string;
  debit: number;
  credit: number;
  narration: string | null;
}

export interface JournalRegisterDto {
  fromDate: string;
  toDate: string;
  entryCount: number;
  totalDebit: number;
  totalCredit: number;
  rows: JournalRegisterRowDto[];
}

export interface CashBookRowDto {
  lineId: string;
  entryDate: string;
  journalNumber: string;
  accountName: string;
  debit: number;
  credit: number;
  narration: string | null;
}

export interface CashBookDto {
  fromDate: string;
  toDate: string;
  openingBalance: number;
  totalDebit: number;
  totalCredit: number;
  closingBalance: number;
  rows: CashBookRowDto[];
}

export interface AccountLedgerRowDto {
  lineId: string;
  entryDate: string;
  journalNumber: string;
  narration: string | null;
  debit: number;
  credit: number;
  balance: number;
  subLedgerAccountId: string | null;
  subLedgerName: string | null;
  voucherType: string | null;
}

export interface AccountLedgerDto {
  fromDate: string;
  toDate: string;
  accountId: string | null;
  accountName: string | null;
  openingBalance: number;
  totalDebit: number;
  totalCredit: number;
  closingBalance: number;
  sections: AccountLedgerSectionDto[];
}

export interface AccountLedgerSectionDto {
  accountId: string;
  accountName: string;
  openingBalance: number;
  totalDebit: number;
  totalCredit: number;
  closingBalance: number;
  rows: AccountLedgerRowDto[];
}

export interface PartyLedgerLineDto {
  sourceId: string;
  date: string;
  reference: string;
  narration: string | null;
  debit: number;
  credit: number;
  balance: number;
}

export interface PartyLedgerDto {
  fromDate: string;
  toDate: string;
  partyId: string | null;
  partyName: string | null;
  partyType: string | null;
  openingBalance: number;
  closingBalance: number;
  sections: PartyLedgerSectionDto[];
}

export interface PartyLedgerSectionDto {
  partyId: string;
  partyName: string;
  partyType: string;
  openingBalance: number;
  closingBalance: number;
  rows: PartyLedgerLineDto[];
}

export interface DebtorsCreditorsRowDto {
  partyId: string;
  partyName: string;
  partyType: string;
  receivable: number;
  payable: number;
  ageDays: number | null;
}

export interface DebtorsCreditorsDto {
  asOfDate: string;
  totalReceivable: number;
  totalPayable: number;
  rows: DebtorsCreditorsRowDto[];
}

export interface BalanceConfirmationRowDto {
  partyId: string;
  partyName: string;
  partyType: string;
  phone: string | null;
  address: string | null;
  vatOrPanNumber: string | null;
  receivable: number;
  payable: number;
  net: number;
  ageDays: number | null;
}

export interface BalanceConfirmationDto {
  asOfDate: string;
  partyCount: number;
  totalReceivable: number;
  totalPayable: number;
  rows: BalanceConfirmationRowDto[];
}

export interface BalanceConfirmationLineDto {
  sourceId: string;
  date: string;
  reference: string;
  narration: string | null;
  debit: number;
  credit: number;
  balance: number;
}

export interface BalanceConfirmationDetailDto {
  partyId: string;
  partyName: string;
  partyType: string;
  phone: string | null;
  address: string | null;
  vatOrPanNumber: string | null;
  asOfDate: string;
  openingBalance: number;
  closingBalance: number;
  lines: BalanceConfirmationLineDto[];
}

export interface BankReconAccountDto {
  accountId: string;
  accountName: string;
  balance: number;
}

export interface BankReconChequeRowDto {
  chequeId: string;
  source: string;
  reference: string;
  bankName: string;
  chequeNumber: string;
  chequeDate: string | null;
  amount: number;
}

export interface BankReconciliationDto {
  asOfDate: string;
  bookBalance: number;
  depositsInTransit: number;
  depositRows: BankReconChequeRowDto[];
  outstandingIssued: number;
  issuedRows: BankReconChequeRowDto[];
  computedStatementBalance: number;
  accounts: BankReconAccountDto[];
}

export interface PayrollSheetRowDto {
  employeeId: string;
  employeeName: string;
  branchName: string;
  periodMonth: number;
  periodYear: number;
  basic: number;
  lossOfPay: number;
  lateDeduction: number;
  allowances: number;
  overtime: number;
  deductions: number;
  advanceDeduction: number;
  pfEmployee: number;
  pfEmployer: number;
  ssfEmployee: number;
  ssfEmployer: number;
  tds: number;
  netPay: number;
}

export interface PayrollSheetDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalBasic: number;
  totalLossOfPay: number;
  totalLateDeduction: number;
  totalAllowances: number;
  totalOvertime: number;
  totalDeductions: number;
  totalAdvanceDeduction: number;
  totalTds: number;
  totalNetPay: number;
  rows: PayrollSheetRowDto[];
}

export interface AttendanceRegisterRowDto {
  employeeId: string;
  employeeName: string;
  branchName: string;
  attendanceDate: string;
  status: string;
  checkIn: string | null;
  checkOut: string | null;
  overtimeHours: number;
}

export interface AttendanceRegisterDto {
  fromDate: string;
  toDate: string;
  presentCount: number;
  lateCount: number;
  absentCount: number;
  leaveCount: number;
  rows: AttendanceRegisterRowDto[];
}

export interface AttendanceFinalizationDto {
  employeeId: string;
  employeeName: string;
  periodMonth: number;
  periodYear: number;
  status: 'Open' | 'Finalized' | 'Reopened';
  finalizedByUserId: string | null;
  finalizedAtUtc: string | null;
  reopenedByUserId: string | null;
  reopenedAtUtc: string | null;
  reopenReason: string | null;
}

export interface AttendanceReviewRowDto {
  employeeId: string;
  employeeName: string;
  status: 'Open' | 'Finalized' | 'Reopened';
  presentDays: number;
  lateDays: number;
  absentDays: number;
  leaveDays: number;
  markedDays: number;
  overtimeHours: number;
  finalizedAtUtc: string | null;
  reopenedAtUtc: string | null;
}

export interface AdvancesReportRowDto {
  advanceId: string;
  employeeName: string;
  advanceDate: string;
  amount: number;
  recovered: number;
  outstanding: number;
  status: string;
  reason: string | null;
}

export interface AdvancesReportDto {
  fromDate: string;
  toDate: string;
  rowCount: number;
  totalAmount: number;
  totalRecovered: number;
  totalOutstanding: number;
  rows: AdvancesReportRowDto[];
}

export interface TdsRegisterRowDto {
  employeeId: string;
  employeeName: string;
  periodMonth: number;
  periodYear: number;
  taxableIncome: number;
  tdsAmount: number;
}

export interface TdsRegisterDto {
  fromDate: string;
  toDate: string;
  totalTaxableIncome: number;
  totalTds: number;
  rows: TdsRegisterRowDto[];
}

// ---- Workforce ----

export type MaritalStatus = 'Single' | 'Couple';

/** What an EmployeeAdvance ledger row represents — a cash give or a staff-credit sale. */
export type DuesType = 'Advance' | 'StaffCredit';

export interface EmployeeDepartmentDto {
  id: string;
  name: string;
  isActive: boolean;
}

export interface EmployeeDto {
  id: string;
  branchId: string;
  branchName: string;
  fullName: string;
  roleTitle: string | null;
  phone: string | null;
  joinDate: string;
  basicSalary: number;
  shiftStart: string | null;
  shiftEnd: string | null;
  maritalStatus: MaritalStatus;
  isActive: boolean;
  /** Login username of the linked user account, if "Enable Login" was set. */
  linkedUsername: string | null;
  departmentId: string | null;
  departmentName: string | null;
}

export interface AttendanceDto {
  id: string;
  employeeId: string;
  employeeName: string;
  attendanceDate: string;
  checkInAtUtc: string | null;
  checkOutAtUtc: string | null;
  status: string;
  overtimeHours: number;
}

export interface TodayAttendanceRowDto {
  employeeId: string;
  employeeName: string;
  shiftStart: string | null;
  shiftEnd: string | null;
  checkInAtUtc: string | null;
  checkOutAtUtc: string | null;
  overtimeHours: number | null;
  status: string | null;
  shiftName: string | null;
  /** Sum of the shift's segment durations — the basis overtime is measured against. */
  standardHours: number | null;
}

export interface LeaveRequestDto {
  id: string;
  employeeId: string;
  employeeName: string;
  leaveType: string;
  fromDate: string;
  toDate: string;
  status: 'Pending' | 'Approved' | 'Rejected' | 'Cancelled';
  approvedByUserId: string | null;
  reason: string | null;
}

export interface EmployeeAdvanceRecoveryDto {
  id: string;
  amount: number;
  recoveryDate: string;
  paymentMode: string | null;
}

export interface EmployeeAdvanceDto {
  id: string;
  employeeId: string;
  employeeName: string;
  duesType: DuesType;
  amount: number;
  advanceDate: string;
  reason: string | null;
  amountRecovered: number;
  balance: number;
  status: 'Open' | 'PartiallyRecovered' | 'Recovered';
  /** For StaffCredit dues: the POS order the staff sale was closed against. */
  orderId: string | null;
  /** The channel the advance was handed over in (Cash, Bank, Cheque, Fonepay, …). */
  paymentMode: string | null;
  /** One row per manual recovery, with the channel the money came back in. */
  recoveries?: EmployeeAdvanceRecoveryDto[] | null;
}

export interface PayrollSettingsDto {
  overtimeEnabled: boolean;
  overtimeMultiplier: number;
  pfEnabled: boolean;
  pfEmployeePercent: number;
  pfEmployerPercent: number;
  ssfEnabled: boolean;
  ssfEmployeePercent: number;
  ssfEmployerPercent: number;
  tdsEnabled: boolean;
  festivalBonusEnabled: boolean;
  festivalBonusPercent: number;
  /** When on, outstanding staff-credit sales are recovered from the employee's pay. */
  staffCreditDeductionEnabled: boolean;
  /** Minutes of lateness tolerated per occurrence before a minute-wise deduction applies. */
  lateGraceMinutes: number;
  /** Company salary calendar: 'AD' (Gregorian) or 'BS' (Bikram Sambat) — drives month labels on the payroll screens & payslips. */
  calendarType: 'AD' | 'BS';
}

export interface TaxSlabDto {
  id: string;
  maritalStatus: MaritalStatus;
  lowerBound: number;
  upperBound: number | null;
  ratePercent: number;
}

export interface PayrollRunLineDto {
  id: string;
  employeeId: string;
  employeeName: string;
  roleTitle: string | null;
  basicAmount: number;
  lossOfPayAmount: number;
  lateDeductionAmount: number;
  allowancesAmount: number;
  overtimeAmount: number;
  deductionsAmount: number;
  pfEmployeeAmount: number;
  pfEmployerAmount: number;
  ssfEmployeeAmount: number;
  ssfEmployerAmount: number;
  tdsAmount: number;
  advanceDeductionAmount: number;
  staffCreditDeductionAmount: number;
  netPayAmount: number;
  lineStatus: 'AttendancePending' | 'LeaveDeduction' | 'Ready';
  paidDays: number;
  absentDays: number;
  totalDays: number;
}

export interface PayrollRunDto {
  id: string;
  branchId: string;
  branchName: string;
  periodMonth: number;
  periodYear: number;
  runType: 'Monthly' | 'FestivalBonus';
  status: 'Draft' | 'Calculated' | 'Reviewed' | 'Approved' | 'Paid' | 'Cancelled';
  runAtUtc: string | null;
  reviewedAtUtc: string | null;
  approvedAtUtc: string | null;
  paidAtUtc: string | null;
  /** How this run's disbursement was made ("Cash" or "Bank"), set when paid. */
  paymentMode: string | null;
  grossPayroll: number;
  netPayroll: number;
  lines: PayrollRunLineDto[];
}

/** One account the payroll "paid from Bank" dialog may credit. */
export interface PayrollBankAccountDto {
  id: string;
  name: string;
}

export interface PayrollPayslipDto {
  employeeId: string;
  employeeName: string;
  roleTitle: string | null;
  maritalStatus: MaritalStatus;
  joinDate: string;
  basicSalary: number;
  basicAmount: number;
  lossOfPayAmount: number;
  lateDeductionAmount: number;
  allowancesAmount: number;
  overtimeAmount: number;
  deductionsAmount: number;
  advanceDeductionAmount: number;
  staffCreditDeductionAmount: number;
  pfEmployeeAmount: number;
  pfEmployerAmount: number;
  ssfEmployeeAmount: number;
  ssfEmployerAmount: number;
  tdsAmount: number;
  netPayAmount: number;
  lineStatus: 'AttendancePending' | 'LeaveDeduction' | 'Ready';
  paidDays: number;
  absentDays: number;
  totalDays: number;
}

export interface PayrollPayslipsDto {
  runId: string;
  runType: 'Monthly' | 'FestivalBonus';
  periodMonth: number;
  periodYear: number;
  runStatus: 'Draft' | 'Completed';
  runAtUtc: string | null;
  companyName: string;
  taxLabel: string;
  taxRegistrationNumber: string | null;
  branchName: string;
  branchCity: string | null;
  branchAddress: string | null;
  branchPhone: string | null;
  payslips: PayrollPayslipDto[];
}

// ---- Contracts, Shifts & Roster, Salary Structure ----

export type EmployeeContractType = 'Probation' | 'Permanent' | 'FixedTerm' | 'Temporary' | 'Intern';
export type ContractStatus = 'Active' | 'Expired' | 'Resigned';

export interface EmployeeContractDto {
  id: string;
  employeeId: string;
  employeeName: string;
  contractType: EmployeeContractType;
  designation: string | null;
  startDate: string;
  endDate: string | null;
  resignationDate: string | null;
  status: ContractStatus;
  notes: string | null;
}

export interface ShiftSegmentDto {
  sequence: number;
  /** TimeOnly serialized as "HH:mm:ss". */
  startTime: string;
  endTime: string;
}

export interface ShiftDefinitionDto {
  id: string;
  name: string;
  /** Envelope (first start → last end) derived from segments, for display. */
  startTime: string;
  endTime: string;
  isActive: boolean;
  /** Sum of segment durations; the overtime basis. */
  standardHours: number;
  segments: ShiftSegmentDto[];
}

export interface RosterDto {
  id: string;
  employeeId: string;
  employeeName: string;
  shiftId: string;
  shiftName: string;
  startTime: string;
  endTime: string;
  rosterDate: string;
}

export interface SalaryComponentDto {
  id: string;
  name: string;
  componentType: 'Earning' | 'Deduction';
  isPercent: boolean;
  value: number;
  isActive: boolean;
}

export interface EmployeeSalaryComponentRowDto {
  id: string;
  componentId: string;
  componentName: string;
  componentType: 'Earning' | 'Deduction';
  isPercent: boolean;
  value: number;
  computedAmount: number;
}

export interface EmployeeSalaryStructureDto {
  employeeId: string;
  employeeName: string;
  basicSalary: number;
  components: EmployeeSalaryComponentRowDto[];
  totalEarnings: number;
  totalDeductions: number;
}

// ---- Utility ----

export interface PrinterDto {
  id: string;
  branchId: string;
  branchName: string;
  name: string;
  printerType: 'Receipt' | 'Kot';
  station: 'Kitchen' | 'Bar' | null;
  connectionInfo: string | null;
  isEnabled: boolean;
}

export interface PaymentModeSettingDto {
  id: string;
  code: string;
  isEnabled: boolean;
  isCustom: boolean;
  isDynamicQrEnabled: boolean;
  qrMerchantId: string | null;
  qrMerchantName: string | null;
  qrUsername: string | null;
  qrPassword: string | null;
  qrEnvironment: string | null;
  qrReturnUrl: string | null;
  chartOfAccountId: string | null;
  chartOfAccountName: string | null;
  qrSecretKey: string | null;
}

export interface UpdatePaymentModeQrRequest {
  isDynamicQrEnabled: boolean;
  qrMerchantId?: string | null;
  qrMerchantName?: string | null;
  qrUsername?: string | null;
  qrPassword?: string | null;
  qrEnvironment?: string | null;
  qrReturnUrl?: string | null;
  qrSecretKey?: string | null;
}

export interface GenerateFonepayQrRequest {
  amount: number;
  reference?: string | null;
}

export interface FonepayQrCreatedDto {
  prn: string;
  qrPayload: string;
}

export interface FonepayQrStatusDto {
  paid: boolean;
  /** True once Fonepay reports the customer opened/scanned this QR (websocket push). */
  scanned?: boolean;
  detail: string | null;
}

export interface AuditLogEntryDto {
  id: string;
  userId: string;
  action: string;
  entityType: string;
  entityId: string | null;
  description: string;
  occurredAtUtc: string;
}

/** One structured old→new difference in an audit-trail row (what the IRD
 * trail actually records per changed property — the frontend renders these
 * instead of the flat prose description). */
export interface AuditTrailChangeDto {
  property: string;
  oldValue: string | null;
  newValue: string | null;
}

/** Structured audit-trail entry carrying the field-level diffs. */
export interface AuditTrailEntryDto {
  id: string;
  userId: string | null;
  userName: string | null;
  action: string;
  entityName: string;
  entityId: string | null;
  summary: string;
  changes: AuditTrailChangeDto[];
  occurredAtUtc: string;
}

export interface BackupLogEntryDto {
  id: string;
  backupAtUtc: string;
  filePath: string;
  sizeBytes: number | null;
  triggeredByUserId: string | null;
  status: 'Success' | 'Failed';
}

// ---- Appointments (barber/salon booking) ----

export type AppointmentStatus = 'Booked' | 'Completed' | 'Cancelled' | 'NoShow';

export interface AppointmentDto {
  id: string;
  branchId: string | null;
  /** "yyyy-MM-dd" (DateOnly). */
  appointmentDate: string;
  /** TimeOnly serialized as "HH:mm:ss". */
  startTime: string;
  endTime: string;
  clientName: string;
  phone: string | null;
  serviceName: string;
  staffName: string | null;
  chargeAmount: number | null;
  status: AppointmentStatus;
  notes: string | null;
}

export interface AppointmentRequest {
  appointmentDate: string;
  startTime: string;
  endTime: string;
  clientName: string;
  phone?: string | null;
  serviceName: string;
  staffName?: string | null;
  chargeAmount?: number | null;
  notes?: string | null;
}

export interface AppointmentRegisterRowDto {
  id: string;
  appointmentDate: string;
  startTime: string;
  endTime: string;
  clientName: string;
  phone: string | null;
  serviceName: string;
  staffName: string | null;
  chargeAmount: number | null;
  status: AppointmentStatus;
  notes: string | null;
}

export interface AppointmentRegisterDto {
  fromDate: string;
  toDate: string;
  total: number;
  bookedCount: number;
  completedCount: number;
  cancelledCount: number;
  noShowCount: number;
  revenue: number;
  rows: AppointmentRegisterRowDto[];
}

export interface AppointmentStatusRowDto {
  status: AppointmentStatus;
  count: number;
  revenue: number;
}

export interface AppointmentDayRowDto {
  date: string;
  total: number;
  booked: number;
  completed: number;
  cancelled: number;
  noShow: number;
  revenueAppointments: number;
  revenue: number;
}

export interface AppointmentStaffRowDto {
  staffName: string;
  total: number;
  booked: number;
  completed: number;
  cancelled: number;
  noShow: number;
  revenueAppointments: number;
  revenue: number;
}

export interface AppointmentSummaryDto {
  fromDate: string;
  toDate: string;
  total: number;
  revenue: number;
  byStatus: AppointmentStatusRowDto[];
  byDay: AppointmentDayRowDto[];
  byStaff: AppointmentStaffRowDto[];
}

/** Previously used service/barber names for the pick-or-type dropdowns. */
export interface AppointmentOptionsDto {
  services: string[];
  staff: string[];
}
