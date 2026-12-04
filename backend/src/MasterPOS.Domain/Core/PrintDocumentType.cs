namespace MasterPOS.Domain.Core;

/// <summary>
/// Known printable document types that the provider can configure a print
/// format for (paper size, which company contact/tax lines print, footer).
/// Mirrors the frontend's PRINT_DOC_TYPES table 1:1 — keep in sync.
/// </summary>
public static class PrintDocumentType
{
    public const string Receipt = "Receipt";
    public const string Kot = "Kot";
    public const string PurchaseInvoice = "PurchaseInvoice";
    public const string PurchaseReturn = "PurchaseReturn";
    public const string StockTransfer = "StockTransfer";
    public const string OpeningStock = "OpeningStock";
    public const string Journal = "Journal";
    public const string Payment = "Payment";

    public static IReadOnlyList<string> All { get; } = new[]
    {
        Receipt, Kot, PurchaseInvoice, PurchaseReturn, StockTransfer,
        OpeningStock, Journal, Payment,
    };
}