// Single source of truth for the top navigation. Each top-level "section" is
// a dropdown trigger whose items are the sub-headings. Each item maps to its
// own URL route so every sub-heading opens in a full (deep-linkable) page.
//
// The `feature` key is one of the backend's page-level PermissionFeature codes
// (see PERMISSION_FEATURES in api/types.ts and PermissionFeatures.cs) — the
// item is only shown when the signed-in role canView that feature, and the
// matching route requires it too. A section that ends up with no visible items
// is hidden entirely.

import { IS_CANTEEN, IS_HOTEL } from './lib/edition';

export interface NavItem {
  label: string;
  to?: string;
  feature?: string;
  /** Alternative to `feature`: the item shows when the role canView ANY of
   *  these codes. Used by Chart of Accounts, which merged the former
   *  Ledger Accounts / Sub Ledger Accounts pages into one screen — a role
   *  granted only the old per-tier code must still reach it. */
  anyFeature?: string[];
  children?: NavItem[];
}

export interface NavSection {
  name: string;
  path: string;
  items: NavItem[];
  /** When set, the whole section only shows if the role canView ANY page
   *  feature in this module (see PERMISSION_FEATURES in api/types.ts). Mirrors
   *  RequireAuth's `module` gate — used by Front Desk (module: 'Hotel'). */
  module?: string;
}

/** Permission codes that unlock Chart of Accounts. Groups, ledgers and
 *  sub-ledgers were three separate pages (three separate codes) before they
 *  merged into one screen, so a role may hold any subset of them. */
export const CHART_OF_ACCOUNTS_FEATURES = ['AccountGroup', 'AccountLedger', 'AccountSubLedger'];

export const NAV_SECTIONS: NavSection[] = [
  // Dashboard: hidden from the hotel edition's nav (user decision 12/16) —
  // a hotel operator's home is the front desk, and landingPath sends them
  // to the first allowed nav destination instead (Room Board for a full
  // admin). The /dashboard ROUTE still exists for deep links; the POS and
  // canteen editions keep the heading.
  ...(IS_HOTEL ? [] : [{
    name: 'Dashboard',
    path: '/dashboard',
    items: [{ label: 'Dashboard', to: '/dashboard', feature: 'Dashboard' }],
  }]),
  // HIDDEN FOR THE CAFE DEMO (11/21/2026) — the appointments module is a
  // barber/salon feature and must not appear in the nav while demoing to a
  // cafe client. Delete these two comment lines to bring the section back;
  // the /appointments/:tab? route, pages and permissions are untouched, so a
  // deep link still opens it.
  // {
  //   name: 'Appointments',
  //   path: '/appointments',
  //   items: [
  //     { label: 'Bookings', to: '/appointments/bookings', feature: 'Appointment' },
  //     { label: 'Reports', to: '/appointments/reports', feature: 'Appointment' },
  //   ],
  // },
  {
    name: 'Front Desk',
    path: '/front-desk',
    module: 'Hotel',
    // Each item carries its own feature so the sidebar matches the SERVER-side
    // gate exactly (RequireHotelPermission maps room-board/check-in/… →
    // HotelFrontDesk, reservations → HotelReservation, housekeeping →
    // HotelHousekeeping, night audit → HotelNightAudit). A role that holds only
    // one hotel feature now sees only the screens it may actually call,
    // instead of the whole section behind "any hotel feature".
    items: [
      { label: 'Room Board', to: '/front-desk/room-board', feature: 'HotelFrontDesk' },
      { label: 'Reservations', to: '/front-desk/reservations', feature: 'HotelReservation' },
      // Creating a booking is an ACTION on the Reservations/Room Board
      // screens (their "+ New booking" buttons) — a second nav entry for
      // the same screen was duplication, so the standalone item is gone.
      { label: 'Online Booking', to: '/book', feature: 'HotelFrontDesk' },
      { label: 'Check-in', to: '/front-desk/check-in', feature: 'HotelFrontDesk' },
      { label: 'Check-out', to: '/front-desk/check-out', feature: 'HotelFrontDesk' },
      { label: 'Guest Bills', to: '/front-desk/folios', feature: 'HotelFrontDesk' },
      { label: 'Group Bills', to: '/front-desk/master-folios', feature: 'HotelFrontDesk' },
      { label: 'City Ledger', to: '/front-desk/city-ledger', feature: 'HotelFrontDesk' },
      { label: 'Housekeeping', to: '/front-desk/housekeeping', feature: 'HotelHousekeeping' },
      { label: 'Night Audit', to: '/front-desk/night-audit', feature: 'HotelNightAudit' },
      { label: 'Banquet', to: '/front-desk/banquet', feature: 'HotelBanquet' },
      // "Reports" moved out: the nav has ONE Reports heading and hotel
      // reporting is a sub-heading under it now (see the Reports section).
    ],
  },
  {
    name: 'Hotel',
    path: '/hotel',
    items: [
      { label: 'Rooms', to: '/hotel/rooms', feature: 'HotelRoom' },
      { label: 'Room Types', to: '/hotel/room-types', feature: 'HotelRoomType' },
      { label: 'Floors & Blocks', to: '/hotel/floors', feature: 'HotelRoom' },
      { label: 'Amenities', to: '/hotel/amenities', feature: 'HotelRoomType' },
      { label: 'Rate Plans', to: '/hotel/rate-plans', feature: 'HotelRatePlan' },
      { label: 'Guest Categories', to: '/hotel/guest-categories', feature: 'HotelGuestCategory' },
      { label: 'Guests', to: '/hotel/guests', feature: 'HotelGuest' },
      { label: 'Currencies', to: '/hotel/currencies', feature: 'HotelCurrency' },
      { label: 'Exchange Rates', to: '/hotel/exchange-rates', feature: 'HotelCurrency' },
      { label: 'Cancellation Policies', to: '/hotel/cancellation-policies', feature: 'HotelCancellationPolicy' },
      { label: 'Banquet Setup', to: '/hotel/banquet', feature: 'HotelBanquet' },
    ],
  },
  {
    name: 'POS',
    path: '/pos',
    // The canteen build drives everything from the one counter screen: a single
    // "POS" entry straight to /pos, with no Order/Billing split (the pay-first
    // loop closes the bill in place). The POS edition keeps the split pages.
    items: IS_CANTEEN
      ? [
          { label: 'POS', to: '/pos', feature: 'Order' },
          { label: 'Kitchen Display', to: '/kitchen/display', feature: 'Order' },
        ]
      : [
          { label: 'Order', to: '/pos/order', feature: 'Order' },
          { label: 'Billing', to: '/pos/billing', feature: 'Billing' },
          { label: 'Kitchen Display', to: '/kitchen/display', feature: 'Order' },
          // The floor console (/kitchen) is intentionally left out of the nav — it
          // is a secondary view for the dining room, not a daily driver. The route
          // still works if anyone deep-links or bookmarks it.
        ],
  },
  {
    name: 'Masters',
    path: '/masters',
    items: [
      { label: 'Products', to: '/masters/products', feature: 'Product' },
      { label: 'Units', to: '/masters/units', feature: 'Unit' },
      { label: 'Categories', to: '/masters/categories', feature: 'Category' },
      { label: 'Groups', to: '/masters/groups', feature: 'ProductGroup' },
      { label: 'BOM / Recipe', to: '/masters/bom', feature: 'Bom' },
      { label: 'Parties', to: '/masters/parties', feature: 'Party' },
      { label: 'Members', to: '/masters/members', feature: 'Member' },
      { label: 'Dining Tables', to: '/masters/tables', feature: 'Table' },
      { label: 'Warehouses', to: '/masters/warehouses', feature: 'Warehouse' },
      { label: 'Discount Offers', to: '/masters/discount-offers', feature: 'DiscountOffer' },
    ],
  },
  {
    name: 'Transactions',
    path: '/transactions',
    items: [
      { label: 'Purchase', to: '/transactions/purchase', feature: 'Purchase' },
      { label: 'Purchase Return', to: '/transactions/purchase-return', feature: 'PurchaseReturn' },
      { label: 'Stock Transfer', to: '/transactions/stock-transfer', feature: 'StockTransfer' },
      { label: 'Stock Adjustment', to: '/transactions/stock-adjustment', feature: 'StockAdjustment' },
      { label: 'Stock Settlement', to: '/transactions/stock-settlement', feature: 'StockSettlement' },
      { label: 'Opening Stock', to: '/transactions/opening-stock', feature: 'OpeningStock' },
    ],
  },
  {
    name: 'Reports',
    path: '/reports',
    items: [
      // Hotel reporting sits under the ONE Reports heading as a GROUP
      // whose children are the individual reports (sub-headings, one deep
      // link each — they used to live only in the side panel of a single
      // page). Hotel-edition only: the route is denied in POS builds, so
      // the group must not appear there.
      ...(IS_HOTEL
        ? [{
            label: 'Hotel Reports',
            children: [
              { label: 'Daily Occupancy & Revenue', to: '/hotel/reports/occupancy', feature: 'HotelFrontDesk' },
              { label: 'Arrivals & Departures', to: '/hotel/reports/arrivals', feature: 'HotelFrontDesk' },
              { label: 'In-house Guests', to: '/hotel/reports/in-house', feature: 'HotelFrontDesk' },
              { label: 'Foreign Guest Register', to: '/hotel/reports/foreign-guests', feature: 'HotelFrontDesk' },
              { label: 'Revenue by Department', to: '/hotel/reports/revenue-department', feature: 'HotelFrontDesk' },
              { label: 'Cancellations & No-shows', to: '/hotel/reports/cancellations', feature: 'HotelFrontDesk' },
              { label: 'VAT Summary', to: '/hotel/reports/vat', feature: 'HotelFrontDesk' },
            ],
          }]
        : []),
      {
        label: 'Sales',
        children: [
          { label: 'Sales Collection', to: '/reports/sales/sales-collection', feature: 'Report' },
          { label: 'Sales Book', to: '/reports/sales/sales-book', feature: 'Report' },
          { label: 'Sales Itemwise', to: '/reports/sales/sales-itemwise', feature: 'Report' },
          { label: 'Sales Profitability', to: '/reports/sales/sales-profitability', feature: 'Report' },
          { label: 'Top Sellers', to: '/reports/sales/sales-ranking', feature: 'Report' },
          { label: 'Sales Forecast', to: '/reports/sales/sales-forecast', feature: 'Report' },
          { label: 'Sales Return', to: '/reports/sales/sales-return', feature: 'Report' },
        ],
      },
      {
        label: 'Purchase',
        children: [
          { label: 'Purchase Book', to: '/reports/purchase/purchase-book', feature: 'Report' },
          { label: 'Purchase Summary', to: '/reports/purchase/purchase-summary', feature: 'Report' },
          { label: 'Purchase Itemwise', to: '/reports/purchase/purchase-itemwise', feature: 'Report' },
          { label: 'Purchase Return', to: '/reports/purchase/purchase-return', feature: 'Report' },
        ],
      },
      {
        label: 'VAT Reports',
        children: [
          { label: 'VAT Sales', to: '/reports/vat/vat-sales', feature: 'Report' },
          { label: 'VAT Purchase', to: '/reports/vat/vat-purchase', feature: 'Report' },
          { label: 'VAT Sales Return', to: '/reports/vat/vat-sales-return', feature: 'Report' },
          { label: 'VAT Purchase Return', to: '/reports/vat/vat-purchase-return', feature: 'Report' },
          { label: 'Tax (TDS) Register', to: '/reports/vat/tax-register', feature: 'Report' },
          { label: 'Materialized View', to: '/reports/vat/materialized-view', feature: 'Report' },
          { label: 'Audit Trail', to: '/reports/vat/audit-trail', feature: 'Report' },
        ],
      },
      {
        label: 'KOT',
        children: [
          { label: 'KOT History', to: '/reports/kot/kot-history', feature: 'Report' },
          { label: 'Cancelled KOT', to: '/reports/kot/kot-cancelled', feature: 'Report' },
          { label: 'KOT Product Search', to: '/reports/kot/kot-product', feature: 'Report' },
          { label: 'KOT Timeline', to: '/reports/kot/kot-timeline', feature: 'Report' },
        ],
      },
      {
        label: 'Accounts',
        children: [
          { label: 'Ledger Report', to: '/reports/accounts/ledger', feature: 'Report' },
          { label: 'Party Ledger', to: '/reports/accounts/party-ledger', feature: 'Report' },
          { label: 'Debtors & Creditors', to: '/reports/accounts/debtors-creditors', feature: 'Report' },
          { label: 'Trial Balance', to: '/reports/accounts/trial-balance', feature: 'Report' },
          { label: 'Profit & Loss', to: '/reports/accounts/profit-loss', feature: 'Report' },
          { label: 'Balance Sheet', to: '/reports/accounts/balance-sheet', feature: 'Report' },
          { label: 'Journal Register', to: '/reports/accounts/journal', feature: 'Report' },
          { label: 'Day Book', to: '/reports/accounts/day-book', feature: 'Report' },
          { label: 'Cash Book', to: '/reports/accounts/cash-book', feature: 'Report' },
          { label: 'Bank Book', to: '/reports/accounts/bank-book', feature: 'Report' },
        ],
      },
      {
        label: 'Inventory',
        children: [
          { label: 'Stock Summary', to: '/reports/inventory/stock-summary', feature: 'Report' },
          { label: 'Stock Ledger', to: '/reports/inventory/stock-ledger', feature: 'Report' },
          { label: 'Stock Valuation', to: '/reports/inventory/stock-valuation', feature: 'Report' },
          { label: 'BOM / Recipe', to: '/reports/inventory/bom-recipe', feature: 'Report' },
          { label: 'Reorder', to: '/reports/inventory/reorder', feature: 'Report' },
        ],
      },
      {
        label: 'Payroll',
        children: [
          { label: 'Payroll Sheet', to: '/reports/payroll/payroll-sheet', feature: 'Report' },
          { label: 'Attendance Register', to: '/reports/payroll/attendance', feature: 'Report' },
          { label: 'Advances Report', to: '/reports/payroll/advances', feature: 'Report' },
        ],
      },
    ],
  },
  {
    name: 'Accounts',
    path: '/accounts',
    items: [
      { label: 'Chart of Accounts', to: '/accounts/group', anyFeature: CHART_OF_ACCOUNTS_FEATURES },
      { label: 'Journal Voucher', to: '/accounts/journal-voucher', feature: 'JournalVoucher' },
      { label: 'Contra', to: '/accounts/contra', feature: 'JournalVoucher' },
      { label: 'Payment/Receipt Voucher', to: '/accounts/payment-voucher', feature: 'PaymentVoucher' },
      { label: 'Opening Balance', to: '/accounts/opening-balance', feature: 'OpeningBalance' },
      {
        label: 'Reconciliation',
        children: [
          { label: 'Bank Reconc.', to: '/accounts/reconciliation/bank', feature: 'BankReconciliation' },
          { label: 'Party Reconc.', to: '/accounts/reconciliation/party', feature: 'PartyReconciliation' },
          { label: 'Balance Confirmation', to: '/accounts/balance-confirmation', feature: 'BalanceConfirmation' },
        ],
      },
    ],
  },
  {
    name: 'Payroll',
    path: '/payroll',
    items: [
      { label: 'Employees', to: '/payroll/employees', feature: 'Employee' },
      { label: 'Shifts & Roster', to: '/payroll/shifts-roster', feature: 'ShiftRoster' },
      { label: 'Attendance', to: '/payroll/attendance', feature: 'Attendance' },
      { label: 'Leave Management', to: '/payroll/leave', feature: 'Leave' },
      { label: 'Advances', to: '/payroll/advances', feature: 'Advance' },
      { label: 'Salary Structure', to: '/payroll/salary-structure', feature: 'SalaryStructure' },
      { label: 'Payroll', to: '/payroll/payroll', feature: 'Payroll' },
    ],
  },
  {
    name: 'Users',
    path: '/users',
    items: [{ label: 'Users', to: '/users/users', feature: 'User' }],
  },
  {
    name: 'Utilities',
    path: '/utilities',
    items: [
      { label: 'Database Backup', to: '/utilities/backup', feature: 'Utility' },
      { label: 'Import / Export', to: '/utilities/import-export', feature: 'Utility' },
    ],
  },
  {
    name: 'Website',
    path: '/website',
    items: [{ label: 'Website', to: '/website', feature: 'BusinessSetting' }],
  },
  {
    name: 'Settings',
    path: '/settings',
    items: [{ label: 'Settings', to: '/settings', feature: 'BusinessSetting' }],
  },
];

// Flattened lookup by route path so pages can resolve their nav title/feature.
export const NAV_ITEM_BY_PATH: Record<string, { section: string; label: string; feature?: string }> = {};
for (const section of NAV_SECTIONS) {
  for (const item of section.items) {
    if (item.to) {
      NAV_ITEM_BY_PATH[item.to] = { section: section.name, label: item.label, feature: item.feature };
    }
    for (const child of item.children ?? []) {
      if (child.to) {
        NAV_ITEM_BY_PATH[child.to] = { section: section.name, label: child.label, feature: child.feature };
      }
    }
  }
}
