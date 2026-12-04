namespace MasterPOS.Printing;

/// <summary>
/// The ESC/POS buzzer commands fused into the FRONT of every slip document
/// (beeps just before the slip prints), extracted verbatim from
/// BackgroundPrintService so the Phase 3 print agent can produce
/// byte-identical output on the shop side (PRINT-AGENT-PROTOCOL §10.2).
///
/// "PrintJobs:BuzzerCommandHex" (API) / the agent's config
/// <c>BuzzerCommandHex</c> is the per-install override: ONE exact ESC/POS
/// command for a specific printer model (hex bytes, space/hyphen-separated
/// allowed). When it is empty (or undecodable) the built-in default is
/// ESC B 03 02 (3 short beeps) — the buzzer command the generic ESC/POS
/// clone family speaks, i.e. almost every 80mm thermal with a sound
/// feature. Epson TM units (which use ESC ( A instead) and any other brand
/// must set their exact command via the override.
/// </summary>
public static class Buzzer
{
    /// <summary>Resolves the configured buzzer bytes (override or default),
    /// ready to fuse ahead of the slip text — empty when the printer has no
    /// sound command to send.</summary>
    public static byte[] Resolve(string? overrideHex)
    {
        var overrideBytes = Decode(overrideHex);
        if (overrideBytes.Length > 0) return overrideBytes;
        // ESC B 03 02 — 3 short beeps — the Xprinter / generic ESC/POS clone
        // family (the bulk of 80mm thermal sound units) command.
        // Deliberately NOT the Epson TM ESC ( A fallback: those bytes
        // include a literal 0x30 ('0') that clone firmwares print verbatim
        // as a stray "0" in the slip heading. Epson-only devices use the
        // per-install override with their exact ESC ( A sequence.
        return Decode("1B420302");
    }

    private static byte[] Decode(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return Array.Empty<byte>();

        try
        {
            hex = hex.Replace(" ", "").Replace("-", "");
            if (hex.Length % 2 != 0)
                throw new FormatException("odd hex length");
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return bytes;
        }
        catch
        {
            return Array.Empty<byte>();
        }
    }
}
