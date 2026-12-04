namespace MasterPOS.Domain.Core;

/// <summary>
/// One print-format profile per printable document type (receipt, KOT, and
/// the office vouchers). Configured by the provider from Utilities → Print
/// Format; the printing screens read the profile for their document type.
/// </summary>
public class PrintFormatSetting
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    /// <summary>One of <see cref="PrintDocumentType"/> names.</summary>
    public string DocumentType { get; set; } = null!;

    /// <summary>Paper format: "Thermal" (80mm) or "A4".</summary>
    public string Format { get; set; } = "Thermal";

    public bool ShowPhone { get; set; } = true;
    public bool ShowAddress { get; set; } = true;
    public bool ShowVat { get; set; } = true;
    public bool ShowPan { get; set; } = true;
    public string? FooterText { get; set; }
}