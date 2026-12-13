using MasterPOS.Application.Accounting;
using MasterPOS.Application.Appointments;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Common;
using MasterPOS.Application.Hotel;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Printing;
using MasterPOS.Application.Purchase;
using MasterPOS.Application.Reports;
using MasterPOS.Application.Sales;
using MasterPOS.Application.Setup;
using MasterPOS.Application.Settings;
using MasterPOS.Application.Utility;
using MasterPOS.Application.Web;
using MasterPOS.Application.Workforce;
using MasterPOS.Domain.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Application;

/// <summary>
/// Registers everything this layer owns. Api's Program.cs just calls
/// <c>builder.Services.AddApplication()</c> — extend this, not Program.cs,
/// when a new module's service is added.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IAuditLogger, AuditLogger>();

        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<IRoleService, RoleService>();
        services.AddScoped<IUserService, UserService>();
        // Self-service password reset by emailed OTP (anonymous endpoint).
        // SmtpOptions and the sender are singletons -- both wrap configuration,
        // not per-request state.
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();

        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IProductCategoryService, ProductCategoryService>();
        services.AddScoped<IProductGroupService, ProductGroupService>();
        services.AddScoped<IUnitService, UnitService>();
        services.AddScoped<IWarehouseService, WarehouseService>();
        services.AddScoped<IPartyService, PartyService>();
        services.AddScoped<IDiningTableService, DiningTableService>();
        services.AddScoped<ITerminalService, TerminalService>();
        services.AddScoped<IDeviceBindingService, DeviceBindingService>();
        services.AddScoped<ILoyaltySettingsService, LoyaltySettingsService>();

        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<ISalesReturnService, SalesReturnService>();
        services.AddScoped<IPayoutService, PayoutService>();
        services.AddScoped<IPosSessionService, PosSessionService>();
        services.AddScoped<IBusinessDayService, BusinessDayService>();
        services.AddScoped<IDiscountOfferService, DiscountOfferService>();

        services.AddScoped<IPurchaseInvoiceService, PurchaseInvoiceService>();
        services.AddScoped<IPurchaseReturnService, PurchaseReturnService>();

        services.AddScoped<IStockAdjustmentService, StockAdjustmentService>();
        services.AddScoped<IStockSettlementService, StockSettlementService>();
        services.AddScoped<IStockTransferService, StockTransferService>();
        services.AddScoped<IOpeningStockService, OpeningStockService>();
        services.AddScoped<IStockReportService, StockReportService>();
        services.AddScoped<IStockValueService, StockValueService>();

        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IEmployeeDepartmentService, EmployeeDepartmentService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<ILeaveRequestService, LeaveRequestService>();
        services.AddScoped<IEmployeeAdvanceService, EmployeeAdvanceService>();
        services.AddScoped<IPayrollSettingsService, PayrollSettingsService>();
        services.AddScoped<ITaxSlabService, TaxSlabService>();
        services.AddScoped<IPayrollRunService, PayrollRunService>();
        services.AddScoped<IEmployeeContractService, EmployeeContractService>();
        services.AddScoped<IShiftRosterService, ShiftRosterService>();
        services.AddScoped<ISalaryStructureService, SalaryStructureService>();

        services.AddScoped<IChartOfAccountService, ChartOfAccountService>();
        services.AddScoped<IJournalEntryService, JournalEntryService>();
        services.AddScoped<IPartyPaymentService, PartyPaymentService>();
        services.AddScoped<IOpeningBalanceService, OpeningBalanceService>();
        services.AddScoped<IChequeDepositService, ChequeDepositService>();
        services.AddScoped<IReconciliationService, ReconciliationService>();
        services.AddScoped<IContraVoucherService, ContraVoucherService>();

        services.AddScoped<IPrinterService, PrinterService>();
        services.AddScoped<IPaymentModeSettingService, PaymentModeSettingService>();
        services.AddScoped<IPrintJobService, PrintJobService>();
        services.AddScoped<IFonepayQrService, FonepayQrService>();
        services.AddScoped<IEsewaQrService, EsewaQrService>();
        services.AddScoped<ICbmsService, CbmsService>();
        services.AddScoped<IAuditLogQueryService, AuditLogQueryService>();
        services.AddScoped<IBackupService, BackupService>();

        services.AddScoped<ICompanyProfileService, CompanyProfileService>();
        services.AddScoped<IBranchService, BranchService>();
        services.AddScoped<IPrintFormatService, PrintFormatService>();
        services.AddScoped<IFiscalYearService, FiscalYearService>();
        services.AddScoped<ISettingsPinService, SettingsPinService>();
        services.AddScoped<IReportService, ReportService>();

        // Appointments (barber/salon booking)
        services.AddScoped<IAppointmentService, AppointmentService>();

    // Website admin panel (delivery areas + web orders) — authenticated, the
    // counterpart to the anonymous /api/web endpoints.
    services.AddScoped<IWebsiteAdminService, WebsiteAdminService>();

        services.AddScoped<IHotelCurrencyService, HotelCurrencyService>();
        services.AddScoped<IHotelExchangeRateService, HotelExchangeRateService>();
        services.AddScoped<IHotelAmenityService, HotelAmenityService>();
        services.AddScoped<IHotelRoomTypeService, HotelRoomTypeService>();
        services.AddScoped<IHotelFloorBlockService, HotelFloorBlockService>();
        services.AddScoped<IHotelRoomService, HotelRoomService>();
        services.AddScoped<IHotelGuestCategoryService, HotelGuestCategoryService>();
        services.AddScoped<IHotelCancellationPolicyService, HotelCancellationPolicyService>();
        services.AddScoped<IHotelRatePlanService, HotelRatePlanService>();

        // Hotel / HMS Phase 2 — Front Desk
        services.AddScoped<IHotelGuestService, HotelGuestService>();
        services.AddScoped<IHotelReservationService, HotelReservationService>();
        services.AddScoped<IHotelFrontDeskService, HotelFrontDeskService>();
        services.AddScoped<IHotelHousekeepingService, HotelHousekeepingService>();
        services.AddScoped<IHotelNightAuditService, HotelNightAuditService>();
        services.AddScoped<IHotelCityLedgerService, HotelCityLedgerService>();

        // Hotel / HMS — Reports
        services.AddScoped<IHotelReportService, HotelReportService>();

        // Hotel / HMS — Folio (guest bill)
        services.AddScoped<IHotelFolioService, HotelFolioService>();

        // One-time perpetual-inventory cutover removed (the UI that posted it
        // is gone); AutopostJournalWriter and IStockValueService stay — the
        // purchase/sale/adjustment paths still post Stock in Hand.

        return services;
    }
}