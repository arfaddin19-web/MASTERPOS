namespace MasterPOS.Application.Utility;

public interface IPrinterService
{
    Task<PrinterDto> CreateAsync(UpsertPrinterRequest request, CancellationToken ct = default);
    Task<PrinterDto> UpdateAsync(Guid id, UpsertPrinterRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<PrinterDto>> ListAsync(Guid? branchId = null, CancellationToken ct = default);
}

/// <summary>Settings → Payment Modes. All five modes are auto-created
/// (Cash/Card enabled, the rest off) the first time anyone asks, same
/// lazy-default pattern as Payroll Settings — no explicit init step.
/// Custom modes the admin adds (IsCustom) can be deleted; seeded modes
/// re-appear. Fonepay carries an optional dynamic-QR credential set.</summary>
public interface IPaymentModeSettingService
{
    Task<IReadOnlyList<PaymentModeSettingDto>> ListAsync(CancellationToken ct = default);
    Task<PaymentModeSettingDto> SetEnabledAsync(string code, SetPaymentModeEnabledRequest request, CancellationToken ct = default);
    Task<PaymentModeSettingDto> SetAccountAsync(string code, SetPaymentModeAccountRequest request, CancellationToken ct = default);
    Task<PaymentModeSettingDto> CreateAsync(string code, CancellationToken ct = default);
    Task DeleteAsync(string code, CancellationToken ct = default);
    Task<PaymentModeSettingDto> UpdateQrAsync(string code, UpdatePaymentModeQrRequest request, CancellationToken ct = default);
}

/// <summary>Settings → Audit Trail. Read-only — every write comes from
/// IAuditLogger, called from the other modules' own business-significant
/// moments, not from here.</summary>
public interface IAuditLogQueryService
{
    Task<IReadOnlyList<AuditLogEntryDto>> ListAsync(
        DateOnly? fromDate = null, DateOnly? toDate = null, string? entityType = null, CancellationToken ct = default);

    /// <summary>The IRD field-level trail — every entity mutation with its
    /// old→new property diffs (see AuditTrailInterceptor). Prose events
    /// come from <see cref="ListAsync"/>; this is the raw "what changed".</summary>
    Task<IReadOnlyList<AuditTrailEntryDto>> ListStructuredAsync(
        DateOnly? fromDate = null, DateOnly? toDate = null, string? entityType = null, CancellationToken ct = default);
}

/// <summary>Settings → Backup. TriggerAsync runs a real
/// <c>BACKUP DATABASE</c> against the install's own SQL Server — matches
/// the local-server-per-client deployment model (see the backend
/// README): the database being backed up is always this install's one
/// Company, on the same machine the API runs on.</summary>
public interface IBackupService
{
    Task<BackupLogEntryDto> TriggerAsync(CancellationToken ct = default);
    Task<IReadOnlyList<BackupLogEntryDto>> ListAsync(CancellationToken ct = default);

    /// <summary>Resolves the on-disk .bak path for a successful, owned backup —
    /// the file the client wants saved somewhere. Throws <see cref="Common.AppException"/>
    /// if the entry isn't yours, didn't succeed, or the file is gone.</summary>
    Task<string> GetFilePathAsync(Guid id, CancellationToken ct = default);
}
