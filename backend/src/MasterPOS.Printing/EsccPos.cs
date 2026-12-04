using System.Text;
using QRCoder;

namespace MasterPOS.Printing;

/// <summary>Turns a plain 44-column slip (the same layout the frontend builds
/// for its thermal slips) into a minimal ESC/POS byte stream for an 80mm
/// thermal printer: initialise, print the text with CR/LF line endings, feed
/// the last row well past the cutter blade, then cut the paper.</summary>
public static class EsccPos
{
    public const byte Esc = 0x1B;
    public const byte Gs = 0x1D;

    public static byte[] Compose(string text, bool cut = true, byte[]? buzzer = null, int feedLines = 6, string? qrPayload = null)
    {
        // Thermal printers in the field default to variant code pages made for
        // Latin alphabets; every character these slips emit is ASCII (the UI
        // renders Nepali/Devnagari via the browser font, not the printer).
        // Latin-1 maps each char < 256 to the same byte, so ASCII passes through
        // untouched and anything exotic degrades to a clear signal rather than
        // silently mangling a rupee sign.
        var payload = Encoding.Latin1.GetBytes(
            (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n"));

        using var stream = new MemoryStream(payload.Length + 32);
        stream.WriteByte(Esc); stream.WriteByte(0x40); // ESC @  — reset printer
        // Buzzer bytes, when supplied, ride in the SAME document (before the
        // slip text): one raw job per slip, so no buzzer-only document can feed
        // a stray blank line. The printer beeps just before this slip prints.
        if (buzzer is { Length: > 0 }) stream.Write(buzzer);
        // XP-T80Q-family printers ship with a Chinese/GBK character mode as the
        // default. Every byte this slip emits is ASCII (< 0x80), which those
        // firmwares still pair up into wide CJK glyphs unless told to stop.
        // Exit Chinese mode (FS .), then pin a single-byte Latin code page
        // (ESC t 0 = PC437) and the US/ASCII international set (ESC R 13) so
        // the ASCII bytes print as-is on any 80mm ESC/POS device. Printers that
        // don't understand any of these simply ignore them.
        stream.WriteByte(0x1C); stream.WriteByte(0x2E); // FS .  — exit Chinese char set
        stream.WriteByte(Esc); stream.WriteByte((byte)'t'); stream.WriteByte(0x00); // ESC t 0 — PC437
        stream.WriteByte(Esc); stream.WriteByte((byte)'R'); stream.WriteByte(0x0D); // ESC R 13 — USA
        stream.Write(payload);
        // Dynamic payment QR (Fonepay and similar): an optional raster image
        // fused into the SAME document, right after the slip text. Only printf
        // when a payload was supplied — receipts whose till showed a live
        // scan-to-pay QR print the identical QR on paper so the customer can
        // still settle after leaving the counter.
        if (!string.IsNullOrWhiteSpace(qrPayload))
        {
            var qr = BuildQrRaster(qrPayload);
            if (qr.Length > 0)
            {
                stream.WriteByte(0x0D); stream.WriteByte(0x0A); // one blank row above the QR
                stream.Write(qr);
                stream.WriteByte(0x0D); stream.WriteByte(0x0A); // one blank row below
            }
        }
        if (cut)
        {
            // Feed the last row well clear of the cutter blade BEFORE cutting.
            // Three trailing line feeds (≈9mm) left the final line between the
            // print head and the blade, so the cut severed it and that remnant
            // printed at the top of the NEXT slip — the "last line of the KOT
            // visible in the receipt heading" report. ESC d n feeds n lines at
            // the default ~3mm spacing; the default 6 lines (~18mm) clears a
            // standard ~15mm head-to-cutter gap and leaves roughly a one-line
            // tail on the slip. Printers with a LARGER gap need a bigger n
            // (otherwise the cut lands above the last line and leaves a long
            // blank tail) — tune via "PrintJobs:FeedLinesBeforeCut".
            stream.WriteByte(Esc); stream.WriteByte((byte)'d'); stream.WriteByte((byte)Math.Clamp(feedLines, 0, 255)); // ESC d n — feed past the blade
            stream.WriteByte(Gs); stream.WriteByte((byte)'V'); stream.WriteByte(0); // GS V 0 — full cut
        }
        else
        {
            stream.WriteByte(0x0D); stream.WriteByte(0x0A); // clean CRLF after the last line
        }
        return stream.ToArray();
    }

    /// <summary>Renders a QR payload string into the ESC/POS raster image
    /// command GS v 0 ("print raster bit image") so any 80mm thermal printer
    /// reproduces a scannable square. A fixed white quiet zone of 4 modules is
    /// added around the symbol (the printing guarantee the scanner needs); the
    /// module grid is scaled 5×5 dots (~0.6mm per cell at 203dpi) which lands a
    /// typical payment QR at roughly 23–31mm — comfortably scannable and well
    /// inside the printable width. Errors (a payload too long to encode, etc.)
    /// return empty bytes, and the caller prints the slip without the QR rather
    /// than failing the whole job.</summary>
    private static byte[] BuildQrRaster(string payload)
    {
        try
        {
            using var generator = new QRCodeGenerator();
            var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
            var matrix = data.ModuleMatrix;
            int mods = matrix.Count;

            const int margin = 4;   // white quiet zone, in modules
            const int scale = 5;    // dots per module
            int totalMods = mods + (margin * 2);
            int widthDots = totalMods * scale;
            int padDots = (8 - (widthDots % 8)) % 8;  // GS v 0 rows are byte-aligned
            int widthBytes = (widthDots + padDots) / 8;
            int heightDots = totalMods * scale;

            var bits = new byte[widthBytes * heightDots];
            int symbolMax = margin + mods;               // module coord just past the symbol
            for (int row = 0; row < heightDots; row++)
            {
                int modY = margin + (row / scale);
                bool rowValid = modY < symbolMax;        // rows in the bottom quiet zone stay white
                int rowBase = row * widthBytes;
                for (int byteIdx = 0; byteIdx < widthBytes; byteIdx++)
                {
                    byte b = 0;
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int xDot = (byteIdx * 8) + bit;
                        if (xDot >= widthDots) break;          // byte-align pad stays white
                        int modX = margin + (xDot / scale);
                        bool black = rowValid
                            && modX >= margin && modX < symbolMax
                            && matrix[modY - margin][modX - margin];
                        if (black) b |= (byte)(1 << (7 - bit)); // MSB = leftmost dot
                    }
                    bits[rowBase + byteIdx] = b;
                }
            }

            if (widthBytes > ushort.MaxValue || heightDots > ushort.MaxValue)
                return Array.Empty<byte>();

            using var ms = new MemoryStream(bits.Length + 8);
            ms.WriteByte(Gs); ms.WriteByte(0x76); ms.WriteByte(0x30); ms.WriteByte(0x00); // GS v 0 m=0
            ms.WriteByte((byte)(widthBytes & 0xFF));
            ms.WriteByte((byte)((widthBytes >> 8) & 0xFF));
            ms.WriteByte((byte)(heightDots & 0xFF));
            ms.WriteByte((byte)((heightDots >> 8) & 0xFF));
            ms.Write(bits);
            return ms.ToArray();
        }
        catch
        {
            return Array.Empty<byte>();
        }
    }
}