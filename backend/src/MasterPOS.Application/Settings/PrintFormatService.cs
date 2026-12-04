using MasterPOS.Application.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Settings;

public interface IPrintFormatService
{
    Task<IReadOnlyList<PrintFormatSettingDto>> GetAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PrintFormatSettingDto>> UpdateAsync(IReadOnlyList<UpsertPrintFormatRequest> request, CancellationToken ct = default);
}

/// <summary>
/// Per-document print-format profiles (paper format + which company contact
/// / tax lines print + footer). One row per document type per company; rows
/// that have never been saved fall back to the defaults below so the page
/// always has something to render. Provider-configured from
/// Utilities → Print Format.
/// </summary>
public class PrintFormatService : IPrintFormatService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuditLogger _auditLogger;

    public PrintFormatService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger)
    {
        _db = db;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    private static PrintFormatSettingDto DefaultFor(string documentType) => new(
        documentType,
        documentType switch
        {
            PrintDocumentType.PurchaseInvoice or PrintDocumentType.PurchaseReturn or
            PrintDocumentType.StockTransfer or PrintDocumentType.OpeningStock or
            PrintDocumentType.Journal or PrintDocumentType.Payment => "A4",
            _ => "Thermal",
        },
        true,
        true,
        true,
        true,
        null);

    public async Task<IReadOnlyList<PrintFormatSettingDto>> GetAsync(CancellationToken ct = default)
    {
        var rows = await _db.PrintFormatSettings
            .Where(p => p.CompanyId == _currentUser.CompanyId)
            .OrderBy(p => p.DocumentType)
            .ToListAsync(ct);

        var byType = rows.ToDictionary(r => r.DocumentType, ToDto);
        // Merge defaults for any document type the provider has not saved yet.
        var all = PrintDocumentType.All
            .Select(dt => byType.TryGetValue(dt, out var row) ? row : DefaultFor(dt))
            .OrderBy(d => d.DocumentType)
            .ToList();
        return all;
    }

    public async Task<IReadOnlyList<PrintFormatSettingDto>> UpdateAsync(IReadOnlyList<UpsertPrintFormatRequest> request, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        foreach (var r in request)
        {
            if (!PrintDocumentType.All.Contains(r.DocumentType))
                throw new AppException($"Unknown print document type '{r.DocumentType}'.");
            if (r.Format != "Thermal" && r.Format != "A4")
                throw new AppException($"Unknown paper format '{r.Format}'.");
        }

        var existing = await _db.PrintFormatSettings
            .Where(p => p.CompanyId == companyId)
            .ToListAsync(ct);

        foreach (var r in request)
        {
            var row = existing.FirstOrDefault(e => e.DocumentType == r.DocumentType);
            var footer = string.IsNullOrWhiteSpace(r.FooterText) ? null : r.FooterText.Trim();
            if (row == null)
            {
                _db.PrintFormatSettings.Add(new PrintFormatSetting
                {
                    CompanyId = companyId,
                    DocumentType = r.DocumentType,
                    Format = r.Format,
                    ShowPhone = r.ShowPhone,
                    ShowAddress = r.ShowAddress,
                    ShowVat = r.ShowVat,
                    ShowPan = r.ShowPan,
                    FooterText = footer,
                });
            }
            else
            {
                row.Format = r.Format;
                row.ShowPhone = r.ShowPhone;
                row.ShowAddress = r.ShowAddress;
                row.ShowVat = r.ShowVat;
                row.ShowPan = r.ShowPan;
                row.FooterText = footer;
            }
        }

        await _db.SaveChangesAsync(ct);
        await _auditLogger.LogAsync("Updated", "Settings.PrintFormats", companyId, "updated print formats", ct);
        return await GetAsync(ct);
    }

    private static PrintFormatSettingDto ToDto(PrintFormatSetting s) => new(
        s.DocumentType,
        s.Format,
        s.ShowPhone,
        s.ShowAddress,
        s.ShowVat,
        s.ShowPan,
        s.FooterText);
}