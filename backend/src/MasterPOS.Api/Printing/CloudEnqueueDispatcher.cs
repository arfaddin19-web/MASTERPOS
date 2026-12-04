namespace MasterPOS.Api.Printing;

/// <summary>Cloud implementation: NO Win32, no local state — this is what
/// makes the Cloud enqueue path print-free and OS-agnostic (roadmap Phase 2).
/// The requested name is stored as-is for the Phase 3 shop-side agent to
/// resolve against the printers that actually exist in the shop; the printer
/// list is empty because this host has none.</summary>
public sealed class CloudEnqueueDispatcher : IPrintDispatcher
{
    // The queue column is nvarchar(200): a longer name would only fail as a
    // SqlException (500) deep in EnqueueAsync, so reject it here as the
    // user-facing 400 the interface contract promises.
    private const int MaxPrinterNameLength = 200;

    public string ResolvePrinter(string? requested)
    {
        var name = requested?.Trim() ?? string.Empty;
        if (name.Length > MaxPrinterNameLength)
            throw new InvalidOperationException(
                $"Printer name must be {MaxPrinterNameLength} characters or fewer.");
        return name;
    }

    public (string? DefaultPrinter, IReadOnlyList<string> Printers) LocalPrinters()
        => (null, Array.Empty<string>());
}
