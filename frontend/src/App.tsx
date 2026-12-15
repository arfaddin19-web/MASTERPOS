import { useEffect, useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { getSetupStatus } from './api/setup';
import { posAbandon } from './lib/posAbandon';
import { IS_CANTEEN } from './lib/edition';
import { RequireAuth } from './auth/RequireAuth';
import { CHART_OF_ACCOUNTS_FEATURES } from './nav';
import { LoginPage } from './pages/LoginPage';
import { SetupPage } from './pages/SetupPage';
import { DashboardPage } from './pages/DashboardPage';
import { DeviceGate } from './components/DeviceGate';
import { PosPage } from './pages/PosPage';
import { KitchenPage } from './pages/KitchenPage';
import { KitchenDisplayPage } from './pages/KitchenDisplayPage';
import { PosEntryPage } from './pages/PosEntryPages';
import { SalesReturnEntryPage } from './pages/SalesReturnEntryPage';
import { SalesReturnsPage } from './pages/SalesReturnsPage';
import {
  MastersProductsPage,
  MastersUnitsPage,
  MastersCategoriesPage,
  MastersGroupsPage,
  MastersBomPage,
  MastersPartiesPage,
  MastersMembersPage,
  MastersTablesPage,
  MastersWarehousesPage,
  MastersDiscountOffersPage,
} from './pages/MastersPages';
import { HotelPage } from './pages/hotel/HotelPage';
import { HotelReportsPage } from './pages/hotel/HotelReportsPage';
import { AppointmentsPage } from './pages/appointments/AppointmentsPage';
import { RoomBoardPage } from './pages/frontdesk/RoomBoardPage';
import { ReservationsPage } from './pages/frontdesk/ReservationsPage';
import { CheckInPage } from './pages/frontdesk/CheckInPage';
import { NewBookingPage } from './pages/frontdesk/NewBookingPage';
import { HousekeepingPage } from './pages/frontdesk/HousekeepingPage';
import { NightAuditPage } from './pages/frontdesk/NightAuditPage';
import { CityLedgerPage } from './pages/frontdesk/CityLedgerPage';
import { BanquetPage } from './pages/frontdesk/BanquetPage';
import { MasterFoliosPage } from './pages/frontdesk/MasterFoliosPage';
import { MasterFolioPage } from './pages/frontdesk/MasterFolioPage';
import { BookingPage } from './pages/booking/BookingPage';
import { ReservationEditPage } from './pages/frontdesk/ReservationEditPage';
import { CheckOutPage } from './pages/frontdesk/CheckOutPage';
import { FolioPage } from './pages/frontdesk/FolioPage';
import { FoliosPage } from './pages/frontdesk/FoliosPage';
import {
  TransactionsPurchasePage,
  TransactionsPurchaseReturnPage,
  TransactionsStockTransferPage,
  TransactionsStockAdjustmentPage,
  TransactionsStockSettlementPage,
  TransactionsOpeningStockPage,
  AccountsGroupPage,
  AccountsJournalVoucherPage,
  AccountsContraPage,
  AccountsPaymentVoucherPage,
  AccountsReceiptVoucherPage,
  AccountsBalanceConfirmationPage,
  AccountsBankReconciliationPage,
  AccountsPartyReconciliationPage,
  AccountsOpeningBalancePage,
} from './pages/TransactionsPages';
import { ReportsPage } from './pages/ReportsPage';
import {
  PayrollEmployeesPage,
  PayrollAttendancePage,
  PayrollShiftsRosterPage,
  PayrollSalaryStructurePage,
  PayrollExitPage,
  PayrollLeavePage,
  PayrollAdvancesPage,
  PayrollPage,
} from './pages/PayrollPages';
import {
  UsersUsersPage,
  UsersRolesPage,
  UsersPosPermissionsPage,
  UtilitiesBackupPage,
  UtilitiesImportExportPage,
  SettingsPage,
} from './pages/UserSettingsPages';
import { WebsiteHomePage } from './pages/website/WebsiteHomePage';

/** The very first thing the app checks — no company yet means every route
 * except /setup is meaningless, so gate the whole tree on it once at boot. */
function RootRedirect() {
  const { data, isLoading } = useQuery({ queryKey: ['setup-status'], queryFn: getSetupStatus });
  if (isLoading) {
    return (
      <div className="empty-state" style={{ height: '100vh' }}>
        <span className="spinner" />
      </div>
    );
  }
  return <Navigate to={data?.isSetupComplete ? '/login' : '/setup'} replace />;
}

/** Sits beside <Routes> (never unmounted) and watches navigation for the one
 * transition PosPage can't see: leaving the POS section entirely. When that
 * happens it asks posAbandon to discard any abandoned, un-punched draft order
 * — covering topbar/home clicks, browser/system back, and POS→Picker→Dashboard
 * bounces where PosPage itself is already unmounted. */
function PosExitWatcher() {
  const location = useLocation();
  const prevRef = useRef(location.pathname);
  useEffect(() => {
    const prev = prevRef.current;
    prevRef.current = location.pathname;
    const next = location.pathname;
    if (!prev.startsWith('/pos')) return;
    // Abandonment = leaving the POS section entirely, OR walking away from the
    // capture screen (/pos) back to the floor/other POS flows. Going from the
    // capture screen to the Billing picker (/pos/billing) is the settle-flow
    // (add items then pay) and must NOT drop the draft.
    const leftPos = !next.startsWith('/pos');
    const leftCaptureToOrderFlow = prev === '/pos' && next !== '/pos' && !next.startsWith('/pos/billing');
    if (leftPos || leftCaptureToOrderFlow) posAbandon.fire();
  }, [location.pathname]);
  return null;
}

export default function App() {
  return (
    <>
      <PosExitWatcher />
      <Routes>
      <Route path="/" element={<RootRedirect />} />
      <Route path="/setup" element={<SetupPage />} />
      <Route path="/login" element={<LoginPage />} />
      {/* Public booking page — no sign-in; the server answers 404 until the
          operator turns BookingEngine:Enabled on. */}
      <Route path="/book" element={<BookingPage />} />

      {/* Legacy aggregate routes (kept for deep links / bookmarks) */}
      <Route path="/dashboard" element={<RequireAuth feature="Dashboard"><DashboardPage /></RequireAuth>} />
      {/* DeviceGate = the multi-terminal registration lock: an unregistered
          browser picks its register before the POS renders; a bound one gets
          its terminal forced from the binding (server-enforced as well). */}
      <Route path="/pos" element={<RequireAuth feature="Order"><DeviceGate><PosPage /></DeviceGate></RequireAuth>} />
      <Route path="/kitchen" element={<RequireAuth feature="Order"><KitchenPage /></RequireAuth>} />
      <Route path="/kitchen/display" element={<RequireAuth feature="Order" kitchenDisplay><KitchenDisplayPage /></RequireAuth>} />

      {/* POS — floor grid: Order tab for any role that can take orders, Billing
          and Sales Returns are cashier-only (Billing feature).
          The canteen build is direct counter billing — no floor, no takeaway —
          so both routes collapse onto /pos. Otherwise a hand-typed URL, or the
          legacy /order and /billing redirects below, would open the table
          picker and the Takeaway button that build must never show. */}
      <Route path="/pos/order" element={IS_CANTEEN ? <Navigate to="/pos" replace /> : <RequireAuth feature="Order"><DeviceGate><PosEntryPage /></DeviceGate></RequireAuth>} />
      <Route path="/pos/billing" element={IS_CANTEEN ? <Navigate to="/pos" replace /> : <RequireAuth feature="Billing"><DeviceGate><PosEntryPage /></DeviceGate></RequireAuth>} />
      <Route path="/pos/returns" element={<RequireAuth feature="Billing"><SalesReturnsPage /></RequireAuth>} />
      <Route path="/pos/returns/:orderId" element={<RequireAuth feature="Billing"><SalesReturnEntryPage /></RequireAuth>} />

      {/* Legacy redirects for bookmarks */}
      <Route path="/order" element={<Navigate to="/pos/order" replace />} />
      <Route path="/billing" element={<Navigate to="/pos/billing" replace />} />

      {/* Masters — each sub-heading its own page */}
      <Route path="/masters/products" element={<RequireAuth feature="Product"><MastersProductsPage /></RequireAuth>} />
      <Route path="/masters/units" element={<RequireAuth feature="Unit"><MastersUnitsPage /></RequireAuth>} />
      <Route path="/masters/categories" element={<RequireAuth feature="Category"><MastersCategoriesPage /></RequireAuth>} />
      <Route path="/masters/groups" element={<RequireAuth feature="ProductGroup"><MastersGroupsPage /></RequireAuth>} />
      <Route path="/masters/bom" element={<RequireAuth feature="Bom"><MastersBomPage /></RequireAuth>} />
      <Route path="/masters/parties" element={<RequireAuth feature="Party"><MastersPartiesPage /></RequireAuth>} />
      <Route path="/masters/members" element={<RequireAuth feature="Member"><MastersMembersPage /></RequireAuth>} />
      <Route path="/masters/tables" element={<RequireAuth feature="Table"><MastersTablesPage /></RequireAuth>} />
      <Route path="/masters/warehouses" element={<RequireAuth feature="Warehouse"><MastersWarehousesPage /></RequireAuth>} />
      <Route path="/masters/discount-offers" element={<RequireAuth feature="DiscountOffer"><MastersDiscountOffersPage /></RequireAuth>} />

      {/* Hotel (HMS) — one screen, tab per master; the tab slug deep-links.
          /hotel/reports is its own route (more specific than /hotel/:tab, so it
          wins the match) — it renders the standalone report screen with a
          deep-linkable report slug. The tab screen stays module-gated (its own
          tabs gate per feature); the report screen matches the server's
          HotelFrontDesk mapping. */}
      <Route path="/hotel/reports/:reportId?" element={<RequireAuth feature="HotelFrontDesk"><HotelReportsPage /></RequireAuth>} />
      <Route path="/hotel/:tab?" element={<RequireAuth module="Hotel"><HotelPage /></RequireAuth>} />

      {/* Appointments (barber/salon booking) — one screen, tab deep-links
          (/appointments/bookings, /appointments/reports) */}
      <Route path="/appointments/:tab?" element={<RequireAuth feature="Appointment"><AppointmentsPage /></RequireAuth>} />

      {/* Front Desk (HMS operations) — each route gates on ITS OWN feature,
          mirroring RequireHotelPermission's route→feature table on the server,
          so a role that may only run housekeeping cannot even load the
          reservation screens (they would 403 at the API anyway). */}
      <Route path="/front-desk" element={<Navigate to="/front-desk/room-board" replace />} />
      <Route path="/front-desk/room-board" element={<RequireAuth feature="HotelFrontDesk"><RoomBoardPage /></RequireAuth>} />
      <Route path="/front-desk/reservations" element={<RequireAuth feature="HotelReservation"><ReservationsPage /></RequireAuth>} />
      <Route path="/front-desk/reservations/:id" element={<RequireAuth feature="HotelReservation"><ReservationEditPage /></RequireAuth>} />
      <Route path="/front-desk/check-in" element={<RequireAuth feature="HotelFrontDesk"><CheckInPage /></RequireAuth>} />
      <Route path="/front-desk/check-out" element={<RequireAuth feature="HotelFrontDesk"><CheckOutPage /></RequireAuth>} />
      <Route path="/front-desk/folios" element={<RequireAuth feature="HotelFrontDesk"><FoliosPage /></RequireAuth>} />
      <Route path="/front-desk/folio/:stayId" element={<RequireAuth feature="HotelFrontDesk"><FolioPage /></RequireAuth>} />
      <Route path="/front-desk/new-booking" element={<RequireAuth feature="HotelReservation"><NewBookingPage /></RequireAuth>} />
      <Route path="/front-desk/housekeeping" element={<RequireAuth feature="HotelHousekeeping"><HousekeepingPage /></RequireAuth>} />
      <Route path="/front-desk/night-audit" element={<RequireAuth feature="HotelNightAudit"><NightAuditPage /></RequireAuth>} />
      <Route path="/front-desk/city-ledger" element={<RequireAuth feature="HotelFrontDesk"><CityLedgerPage /></RequireAuth>} />
      <Route path="/front-desk/banquet" element={<RequireAuth feature="HotelBanquet"><BanquetPage /></RequireAuth>} />
      <Route path="/front-desk/master-folios" element={<RequireAuth feature="HotelFrontDesk"><MasterFoliosPage /></RequireAuth>} />
      <Route path="/front-desk/master-folios/:id" element={<RequireAuth feature="HotelFrontDesk"><MasterFolioPage /></RequireAuth>} />

      {/* Transactions */}
      <Route path="/transactions/purchase" element={<RequireAuth feature="Purchase"><TransactionsPurchasePage /></RequireAuth>} />
      <Route path="/transactions/purchase-return" element={<RequireAuth feature="PurchaseReturn"><TransactionsPurchaseReturnPage /></RequireAuth>} />
      <Route path="/transactions/stock-transfer" element={<RequireAuth feature="StockTransfer"><TransactionsStockTransferPage /></RequireAuth>} />
      <Route path="/transactions/stock-adjustment" element={<RequireAuth feature="StockAdjustment"><TransactionsStockAdjustmentPage /></RequireAuth>} />
      <Route path="/transactions/stock-settlement" element={<RequireAuth feature="StockSettlement"><TransactionsStockSettlementPage /></RequireAuth>} />
      <Route path="/transactions/opening-stock" element={<RequireAuth feature="OpeningStock"><TransactionsOpeningStockPage /></RequireAuth>} />

      {/* Accounts — Chart of Accounts serves groups, ledgers and sub-ledgers on
          one screen; the old per-tier pages redirect here. */}
      <Route path="/accounts/ledger" element={<Navigate to="/accounts/group" replace />} />
      <Route path="/accounts/sub-ledger" element={<Navigate to="/accounts/group" replace />} />
      <Route path="/accounts/group" element={<RequireAuth anyFeature={CHART_OF_ACCOUNTS_FEATURES}><AccountsGroupPage /></RequireAuth>} />
      <Route path="/accounts/journal-voucher" element={<RequireAuth feature="JournalVoucher"><AccountsJournalVoucherPage /></RequireAuth>} />
      <Route path="/accounts/contra" element={<RequireAuth feature="JournalVoucher"><AccountsContraPage /></RequireAuth>} />
      <Route path="/accounts/payment-voucher" element={<RequireAuth feature="PaymentVoucher"><AccountsPaymentVoucherPage /></RequireAuth>} />
      <Route path="/accounts/receipt-voucher" element={<RequireAuth feature="ReceiptVoucher"><AccountsReceiptVoucherPage /></RequireAuth>} />
      <Route path="/accounts/balance-confirmation" element={<RequireAuth feature="BalanceConfirmation"><AccountsBalanceConfirmationPage /></RequireAuth>} />
      <Route path="/accounts/reconciliation/bank" element={<RequireAuth feature="BankReconciliation"><AccountsBankReconciliationPage /></RequireAuth>} />
      <Route path="/accounts/reconciliation/party" element={<RequireAuth feature="PartyReconciliation"><AccountsPartyReconciliationPage /></RequireAuth>} />
      <Route path="/accounts/opening-balance" element={<RequireAuth feature="OpeningBalance"><AccountsOpeningBalancePage /></RequireAuth>} />

      {/* Reports */}
      <Route path="/reports/:cat/:reportId" element={<RequireAuth feature="Report"><ReportsPage /></RequireAuth>} />
      <Route path="/reports" element={<RequireAuth feature="Report"><ReportsPage /></RequireAuth>} />

      {/* Payroll */}
      <Route path="/payroll/employees" element={<RequireAuth feature="Employee" payroll><PayrollEmployeesPage /></RequireAuth>} />
      <Route path="/payroll/shifts-roster" element={<RequireAuth feature="ShiftRoster" payroll><PayrollShiftsRosterPage /></RequireAuth>} />
      <Route path="/payroll/attendance" element={<RequireAuth feature="Attendance" payroll><PayrollAttendancePage /></RequireAuth>} />
      <Route path="/payroll/leave" element={<RequireAuth feature="Leave" payroll><PayrollLeavePage /></RequireAuth>} />
      <Route path="/payroll/advances" element={<RequireAuth feature="Advance" payroll><PayrollAdvancesPage /></RequireAuth>} />
      <Route path="/payroll/salary-structure" element={<RequireAuth feature="SalaryStructure" payroll><PayrollSalaryStructurePage /></RequireAuth>} />
      <Route path="/payroll/payroll" element={<RequireAuth feature="Payroll" payroll><PayrollPage /></RequireAuth>} />
      <Route path="/payroll/exit-settlement" element={<RequireAuth feature="Employee" payroll><PayrollExitPage /></RequireAuth>} />

      {/* Users */}
      <Route path="/users/users" element={<RequireAuth feature="User"><UsersUsersPage /></RequireAuth>} />
      <Route path="/users/roles" element={<RequireAuth feature="User"><UsersRolesPage /></RequireAuth>} />
      <Route path="/users/pos-permissions" element={<RequireAuth feature="User"><UsersPosPermissionsPage /></RequireAuth>} />

      {/* Utilities */}
      <Route path="/utilities/backup" element={<RequireAuth feature="Utility"><UtilitiesBackupPage /></RequireAuth>} />
      <Route path="/utilities/import-export" element={<RequireAuth feature="Utility"><UtilitiesImportExportPage /></RequireAuth>} />

      {/* Settings */}
      <Route path="/settings" element={<RequireAuth feature="BusinessSetting"><SettingsPage /></RequireAuth>} />
      {/* The website's own panel (orders + delivery pricing) — kept out of
          Settings on purpose: it runs the online shop, not the counter. */}
      <Route path="/website" element={<RequireAuth feature="BusinessSetting"><WebsiteHomePage /></RequireAuth>} />

      <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </>
  );
}




