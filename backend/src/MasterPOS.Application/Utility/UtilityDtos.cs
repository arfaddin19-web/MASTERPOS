namespace MasterPOS.Application.Utility;

public record PrinterDto(
    Guid Id, Guid BranchId, string BranchName, string Name, string PrinterType,
    string? Station, string? ConnectionInfo, bool IsEnabled);

public record UpsertPrinterRequest(
    Guid BranchId, string Name, string PrinterType, string? Station, string? ConnectionInfo, bool IsEnabled);

public record PaymentModeSettingDto(
    Guid Id, string Code, bool IsEnabled, bool IsCustom,
    bool IsDynamicQrEnabled, string? QrMerchantId, string? QrMerchantName,
    string? QrUsername, string? QrPassword, string? QrEnvironment, string? QrReturnUrl,
    Guid? ChartOfAccountId, string? ChartOfAccountName,
    string? QrSecretKey = null);

public record SetPaymentModeEnabledRequest(bool IsEnabled);

public record CreatePaymentModeRequest(string Code);

public record SetPaymentModeAccountRequest(Guid? ChartOfAccountId);

public record UpdatePaymentModeQrRequest(
    bool IsDynamicQrEnabled, string? QrMerchantId, string? QrMerchantName,
    string? QrUsername, string? QrPassword, string? QrEnvironment, string? QrReturnUrl,
    string? QrSecretKey = null);

public record GenerateFonepayQrRequest(decimal Amount, string? Reference = null);

public record CheckFonepayQrRequest(string Prn);

public record FonepayQrCreatedDto(string Prn, string QrPayload);

public record FonepayQrStatusDto(bool Paid, string? Detail, bool Scanned = false);

public record GenerateEsewaQrRequest(decimal Amount, string? Reference = null);

public record CheckEsewaQrRequest(string BookingId, string CorrelationId);

public record EsewaQrCreatedDto(string BookingId, string CorrelationId, string QrPayload);

public record EsewaQrStatusDto(bool Paid, string? Detail);

// ---- Audit Log (read-only) ----

public record AuditLogEntryDto(
    Guid Id, Guid UserId, string Action, string EntityType, Guid? EntityId, string Description, DateTime OccurredAtUtc);

public record AuditTrailChangeDto(string Property, object? OldValue, object? NewValue);

public record AuditTrailEntryDto(
    Guid Id, Guid? UserId, string? UserName, string Action, string EntityName, Guid EntityId,
    string Summary, IReadOnlyList<AuditTrailChangeDto> Changes, DateTime OccurredAtUtc);

// ---- Backups ----

public record BackupLogEntryDto(
    Guid Id, DateTime BackupAtUtc, string FilePath, long? SizeBytes, Guid? TriggeredByUserId, string Status);

