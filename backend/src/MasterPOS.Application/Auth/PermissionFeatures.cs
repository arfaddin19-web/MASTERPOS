using MasterPOS.Domain.Common;

namespace MasterPOS.Application.Auth;

/// <summary>Maps each page-level PermissionFeature to the UI section it is
/// grouped under in the matrix editor, and knows the full feature universe so
/// role validation can demand every page is present. Mirrors the frontend's
/// PERMISSION_FEATURES table 1:1 — keep the two in sync when adding pages.</summary>
public static class PermissionFeatures
{
    private static readonly IReadOnlyDictionary<PermissionFeature, string> ModuleByFeature =
        new Dictionary<PermissionFeature, string>
        {
            // Billing
            [PermissionFeature.Dashboard] = "Billing",
            [PermissionFeature.Order] = "Billing",
            [PermissionFeature.Billing] = "Billing",
            // Masters
            [PermissionFeature.Product] = "Masters",
            [PermissionFeature.Unit] = "Masters",
            [PermissionFeature.Category] = "Masters",
            [PermissionFeature.ProductGroup] = "Masters",
            [PermissionFeature.Bom] = "Masters",
            [PermissionFeature.Party] = "Masters",
            [PermissionFeature.Member] = "Masters",
            [PermissionFeature.Table] = "Masters",
            [PermissionFeature.Warehouse] = "Masters",
            [PermissionFeature.DiscountOffer] = "Masters",
            // Transactions
            [PermissionFeature.Purchase] = "Transactions",
            [PermissionFeature.PurchaseReturn] = "Transactions",
            [PermissionFeature.StockTransfer] = "Transactions",
            [PermissionFeature.StockAdjustment] = "Transactions",
            [PermissionFeature.StockSettlement] = "Transactions",
            [PermissionFeature.OpeningStock] = "Transactions",
            // Reports
            [PermissionFeature.Report] = "Reports",
            // Accounts
            [PermissionFeature.AccountLedger] = "Accounts",
            [PermissionFeature.AccountSubLedger] = "Accounts",
            [PermissionFeature.AccountGroup] = "Accounts",
            [PermissionFeature.JournalVoucher] = "Accounts",
            [PermissionFeature.PaymentVoucher] = "Accounts",
            [PermissionFeature.ReceiptVoucher] = "Accounts",
            [PermissionFeature.BalanceConfirmation] = "Accounts",
            [PermissionFeature.BankReconciliation] = "Accounts",
            [PermissionFeature.PartyReconciliation] = "Accounts",
            [PermissionFeature.OpeningBalance] = "Accounts",
            // Workforce
            [PermissionFeature.Employee] = "Workforce",
            [PermissionFeature.ShiftRoster] = "Workforce",
            [PermissionFeature.Attendance] = "Workforce",
            [PermissionFeature.Leave] = "Workforce",
            [PermissionFeature.Advance] = "Workforce",
            [PermissionFeature.SalaryStructure] = "Workforce",
            [PermissionFeature.Payroll] = "Workforce",
            // Settings
            [PermissionFeature.User] = "Settings",
            [PermissionFeature.Utility] = "Settings",
            [PermissionFeature.BusinessSetting] = "Settings",
            // Hotel
            [PermissionFeature.HotelRoomType] = "Hotel",
            [PermissionFeature.HotelRoom] = "Hotel",
            [PermissionFeature.HotelRatePlan] = "Hotel",
            [PermissionFeature.HotelGuestCategory] = "Hotel",
            [PermissionFeature.HotelCurrency] = "Hotel",
            [PermissionFeature.HotelCancellationPolicy] = "Hotel",
            // Hotel (HMS) Phase 2 — Front Desk
            [PermissionFeature.HotelGuest] = "Hotel",
            [PermissionFeature.HotelReservation] = "Hotel",
            [PermissionFeature.HotelFrontDesk] = "Hotel",
            [PermissionFeature.HotelHousekeeping] = "Hotel",
            [PermissionFeature.HotelNightAudit] = "Hotel",
            // Hotel (HMS) Banquet
            [PermissionFeature.HotelBanquet] = "Hotel",
            // Appointments (barber/salon booking)
            [PermissionFeature.Appointment] = "Appointments",
        };

    public static IReadOnlyList<PermissionFeature> All { get; } = Enum.GetValues<PermissionFeature>().OrderBy(f => (int)f).ToList();

    public static string ModuleFor(PermissionFeature feature)
        => ModuleByFeature.TryGetValue(feature, out var module) ? module : "Settings";
}