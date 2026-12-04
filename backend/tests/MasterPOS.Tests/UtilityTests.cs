using System.Net;
using MasterPOS.Application.Auth;
using MasterPOS.Application.Utility;
using MasterPOS.Domain.Common;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

[Collection(ApiCollection.Name)]
public class UtilityTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Kot_printer_accepts_a_station_and_a_receipt_printer_rejects_one()
    {
        var kot = await Client.PostJsonAsync("/api/utility/printers", new UpsertPrinterRequest(
            fixture.BranchId, ApiTestFixture.Unique("Kitchen Printer"), "Kot", "Kitchen", null, true));
        Assert.Equal(HttpStatusCode.OK, kot.StatusCode);

        var receiptWithStation = await Client.PostJsonAsync("/api/utility/printers", new UpsertPrinterRequest(
            fixture.BranchId, ApiTestFixture.Unique("Counter Printer"), "Receipt", "Kitchen", null, true));
        Assert.Equal(HttpStatusCode.BadRequest, receiptWithStation.StatusCode);
    }

    [Fact]
    public async Task Payment_modes_lazy_seed_all_with_Cash_and_Card_on_by_default()
    {
        var modes = await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes");

        Assert.Equal(8, modes!.Count);
        Assert.Equal(
            new[] { "Cash", "Card", "ESewa", "Khalti", "BankTransfer", "Fonepay", "Cheque", "Pdc" }.OrderBy(c => c),
            modes.Select(m => m.Code).OrderBy(c => c));
        Assert.True(modes.Single(m => m.Code == "Cash").IsEnabled);
        Assert.True(modes.Single(m => m.Code == "Card").IsEnabled);
        Assert.False(modes.Single(m => m.Code == "Fonepay").IsDynamicQrEnabled);
    }

    [Fact]
    public async Task Toggling_a_payment_mode_persists()
    {
        await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes"); // ensure seeded

        var disabled = await (await Client.PatchJsonAsync("/api/utility/payment-modes/ESewa", new SetPaymentModeEnabledRequest(false)))
            .ReadAsAsync<PaymentModeSettingDto>();
        Assert.False(disabled.IsEnabled);

        var reEnabled = await (await Client.PatchJsonAsync("/api/utility/payment-modes/ESewa", new SetPaymentModeEnabledRequest(true)))
            .ReadAsAsync<PaymentModeSettingDto>();
        Assert.True(reEnabled.IsEnabled);
    }

    [Fact]
    public async Task Adding_and_removing_a_custom_payment_mode()
    {
        await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes"); // ensure seeded

        var created = await (await Client.PostJsonAsync("/api/utility/payment-modes", new { code = "InstaQR" }))
            .ReadAsAsync<PaymentModeSettingDto>();
        Assert.True(created.IsCustom);

        var modes = await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes");
        Assert.Contains(modes!, m => m.Code == "InstaQR");

        var removeResponse = await Client.DeleteAsync("/api/utility/payment-modes/InstaQR");
        Assert.Equal(HttpStatusCode.NoContent, removeResponse.StatusCode);
    }

    [Fact]
    public async Task A_seeded_payment_mode_cannot_be_removed()
    {
        await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes"); // ensure seeded

        var response = await Client.DeleteAsync("/api/utility/payment-modes/Cash");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Fonepay_dynamic_qr_credentials_persist_and_are_seeded_off()
    {
        await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes"); // ensure seeded

        var saved = await (await Client.PutJsonAsync("/api/utility/payment-modes/Fonepay/qr", new UpdatePaymentModeQrRequest(
            true, "M1001", "Tech Café", "api-user", "secret", "Sandbox", "https://till.example/qr-callback")))
            .ReadAsAsync<PaymentModeSettingDto>();

        Assert.True(saved.IsDynamicQrEnabled);
        Assert.Equal("M1001", saved.QrMerchantId);

        var modes = await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes");
        var fonepay = modes!.Single(m => m.Code == "Fonepay");
        Assert.Equal("api-user", fonepay.QrUsername);
        Assert.Equal("Sandbox", fonepay.QrEnvironment);
    }

    [Fact]
    public async Task Esewa_dynamic_qr_credentials_persist_environment_and_secret()
    {
        await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes"); // ensure seeded

        var saved = await (await Client.PutJsonAsync("/api/utility/payment-modes/ESewa/qr", new UpdatePaymentModeQrRequest(
            true, "INTENT", "Tech Café", null, null, "rc", "https://till.example/esewa-callback", "LB0REg8HUSw3MTYrI1s6JTE8Kyc6JyAqJiA3MQ==")))
            .ReadAsAsync<PaymentModeSettingDto>();

        Assert.True(saved.IsDynamicQrEnabled);
        Assert.Equal("INTENT", saved.QrMerchantId);
        Assert.Equal("rc", saved.QrEnvironment);

        var modes = await Client.GetJsonAsync<List<PaymentModeSettingDto>>("/api/utility/payment-modes");
        var esewa = modes!.Single(m => m.Code == "ESewa");
        Assert.Equal("rc", esewa.QrEnvironment);
        Assert.Equal("LB0REg8HUSw3MTYrI1s6JTE8Kyc6JyAqJiA3MQ==", esewa.QrSecretKey);
    }

    [Fact]
    public async Task Esewa_qr_without_dynamic_qr_enabled_fails_with_a_clear_message()
    {
        // Deterministic regardless of test order: pin ESewa to a known-disabled
        // state first, then the request must fail on the pre-flight check BEFORE
        // any network call (assert the message, never the eSewa host).
        await Client.PutJsonAsync("/api/utility/payment-modes/ESewa/qr", new UpdatePaymentModeQrRequest(false, null, null, null, null, null, null));

        var response = await Client.PostJsonAsync("/api/utility/payment-modes/esewa/qr", new { amount = 100m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Dynamic QR is disabled for eSewa", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Esewa_qr_rejects_non_positive_amounts()
    {
        var response = await Client.PostJsonAsync("/api/utility/payment-modes/esewa/qr", new { amount = 0m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Amount must be greater than zero", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Esewa_qr_status_requires_a_booking_id()
    {
        var response = await Client.PostJsonAsync("/api/utility/payment-modes/esewa/qr/status", new { bookingId = "", correlationId = "ABC123" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Booking ID is required", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Audit_log_records_a_role_creation()
    {
        // RoleService logs under the "Auth.Roles" entity type — not the bare
        // module name.
        var before = await Client.GetJsonAsync<List<AuditLogEntryDto>>("/api/utility/audit-log?entityType=Auth.Roles");

        var roleName = ApiTestFixture.Unique("Audited Role");
        var permissions = Enum.GetValues<PermissionModule>()
            .Select(m => new RolePermissionInput(m.ToString(), true, false, false, false, false, false))
            .ToList();
        await Client.PostJsonAsync("/api/auth/roles", new UpsertRoleRequest(roleName, permissions, new RoleBillingPolicyInput(false, false, false, false, null, null, null)));

        var after = await Client.GetJsonAsync<List<AuditLogEntryDto>>("/api/utility/audit-log?entityType=Auth.Roles");

        Assert.True(after!.Count > before!.Count);
        Assert.Contains(after, e => e.Description.Contains(roleName));
    }

    [Fact]
    public async Task An_unconfigured_backup_directory_fails_with_a_clear_message_not_a_stack_trace()
    {
        // This test host never sets Backup:Directory — matching a fresh
        // install before the on-site admin configures it.
        var response = await Client.PostJsonAsync("/api/utility/backups", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("directory", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Downloading_a_backup_that_does_not_exist_is_rejected()
    {
        var response = await Client.GetAsync($"/api/utility/backups/{Guid.NewGuid()}/download");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
