using System.Text;
using MasterPOS.Printing;
using Xunit;

namespace MasterPOS.Tests;

/// <summary>Pure-function tests for the raster payment-QR fused into the
/// ESC/POS slip by <see cref="EsccPos.Compose"/>. No DB, no printer — just
/// byte-level assertions on the composed document.</summary>
public class EsccPosQrTests
{
    // Mimics the Fonepay dynamic-payment payload the till mints (which includes a
    // unique PPN, the amount and a trailing signature). Arbitrary length is
    // irrelevant to the assertions; the symbol must simply be a valid QR.
    private const string Payload =
        "fonepay://pay?ppn=ppn202609271530#merchant=M1&amount=1250.00&ref=ORD-10459";

    [Fact]
    public void Compose_WithQrPayload_ContainsGsV0_RasterBetweenTextAndCut()
    {
        var bytes = EsccPos.Compose("SOME REGULAR SLIP TEXT\r\n", cut: true, qrPayload: Payload);

        // GS v 0 m  = 1D 76 30 00
        int qr = IndexOf(bytes, new byte[] { 0x1D, 0x76, 0x30, 0x00 });
        Assert.True(qr > 0, "raster command must be present");

        // Slip text stays the head of the document.
        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 64));
        Assert.Contains("SOME REGULAR SLIP TEXT", head, StringComparison.Ordinal);

        // QR lands AFTER the printed text…
        var textRun = IndexOf(bytes, Encoding.ASCII.GetBytes("SLIP TEXT"));
        Assert.True(qr > textRun, $"QR (at {qr}) must follow the text (at {textRun})");

        // …and raster rows are byte-aligned with a sane size.
        int w = bytes[qr + 4] | (bytes[qr + 5] << 8);
        int h = bytes[qr + 6] | (bytes[qr + 7] << 8);
        Assert.InRange(w, 8, 400);
        Assert.InRange(h, 8, 400);
        int expectedLen = w * h;
        Assert.True(bytes.Length - (qr + 8) >= expectedLen, "raster data length must match header");

        // Feed (ESC d n) then full cut (GS V 0) still close the document:
        // [.. QR ..] 0D 0A ESC d 06 GS V 00
        Assert.Equal((byte)0x1B, bytes[bytes.Length - 6]);   // ESC
        Assert.Equal((byte)0x64, bytes[bytes.Length - 5]);   // d
        Assert.Equal((byte)0x1D, bytes[bytes.Length - 3]);   // GS
        Assert.Equal((byte)0x56, bytes[bytes.Length - 2]);   // V
        Assert.Equal((byte)0x00, bytes[bytes.Length - 1]);   // 0 — full cut
    }

    [Fact]
    public void Compose_WithoutQrPayload_HasNoGsV0()
    {
        var bytes = EsccPos.Compose("PLAIN SLIP\r\n", cut: true, qrPayload: null);
        Assert.Equal(-1, IndexOf(bytes, new byte[] { 0x1D, 0x76, 0x30, 0x00 }));
    }

    [Fact]
    public void Compose_WithOversizedQrPayload_StillPrintsSlip()
    {
        // ~5 KB of payload far exceeds QR v40's storage: QRCoder throws, the
        // raster must degrade to nothing, and the slip itself must survive.
        var oversized = new string('A', 5000);
        var bytes = EsccPos.Compose("RESILIENT SLIP\r\n", cut: true, qrPayload: oversized);
        Assert.Contains("RESILIENT SLIP", Encoding.ASCII.GetString(bytes));
        Assert.Equal(-1, IndexOf(bytes, new byte[] { 0x1D, 0x76, 0x30, 0x00 }));
        Assert.Equal((byte)0x1D, bytes[bytes.Length - 3]); // full cut still closes the doc
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
                if (haystack[i + j] != needle[j]) { match = false; break; }
            if (match) return i;
        }
        return -1;
    }
}