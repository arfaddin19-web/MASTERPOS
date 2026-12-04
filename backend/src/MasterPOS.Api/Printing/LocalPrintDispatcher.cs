namespace MasterPOS.Api.Printing;

using MasterPOS.Printing;

/// <summary>OnPrem implementation: resolves the request against the printers
/// actually installed on this machine via <see cref="RawPrinter"/> — the
/// exact behaviour <c>PrintController</c> had inline before the mode fork,
/// kept byte-for-byte (roadmap §4.2 rule 3). Singleton, like the
/// <see cref="RawPrinter"/> it wraps.</summary>
public sealed class LocalPrintDispatcher(RawPrinter printer) : IPrintDispatcher
{
    public string ResolvePrinter(string? requested) => printer.Resolve(requested);

    public (string? DefaultPrinter, IReadOnlyList<string> Printers) LocalPrinters()
        => (printer.Default(), printer.List());
}
