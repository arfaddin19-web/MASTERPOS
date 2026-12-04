using MasterPOS.Printing;

namespace MasterPOS.PrintAgent.Core;

/// <summary>
/// Where a leased job's bytes actually go. The engine owns every decision
/// (lane order, timeouts, dedup, ack); this seam owns only delivery — which
/// is what lets the whole loop be tested with a recording fake and no
/// printer (protocol §13.1).
/// </summary>
public interface IPrintSink
{
    /// <summary>Blocking until the spooler accepts every copy (or throwing).
    /// The engine applies the 15 s-per-copy bound around this call — same
    /// as the on-prem drainer.</summary>
    void Print(string printer, string docName, string text, string? qrPayload,
        int copies, bool cut, byte[] buzzerBytes, int feedLinesBeforeCut);
}

/// <summary>The production sink: compose once per copy with the shared
/// <see cref="EsccPos"/> (identical bytes to the on-prem drainer) and hand
/// the raw stream to <see cref="RawPrinter"/>. Windows-only at runtime.</summary>
public sealed class RawPrinterSink : IPrintSink
{
    public void Print(string printer, string docName, string text, string? qrPayload,
        int copies, bool cut, byte[] buzzerBytes, int feedLinesBeforeCut)
    {
        var raw = new RawPrinter();
        for (var copy = 1; copy <= Math.Max(copies, 1); copy++)
        {
            var bytes = EsccPos.Compose(text, cut, buzzerBytes, feedLinesBeforeCut, qrPayload);
            raw.SendRaw(printer, docName, bytes);
        }
    }
}
