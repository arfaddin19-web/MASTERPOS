namespace MasterPOS.Application.Hotel;

/// <summary>Maps a guest's free-text Nationality to a preset guest-category
/// code (parked item, decided 12/15/2026). The reservation service applies
/// it ONLY when a booking leaves the category blank — an explicit choice
/// always wins — and only resolves it against categories the company actually
/// has (so installs that never ran "Add presets" behave exactly as before).
///
/// Rules: Nepali → DOMESTIC; the SAARC neighbours (India, Bangladesh,
/// Sri Lanka, Pakistan, Bhutan, Maldives, Afghanistan) → SAARC; any other
/// NON-BLANK nationality → INTERNATIONAL. Blank nationality deliberately
/// maps to NOTHING (null): pricing a guest as foreign because the desk
/// left a field empty would be a money error, so an empty field stays
/// unset — the status quo.</summary>
public static class NationalityCategory
{
    public const string Domestic = "DOMESTIC";
    public const string Saarc = "SAARC";
    public const string International = "INTERNATIONAL";

    /// <summary>Substring keywords, lower-case — matched against the
    /// lower-cased nationality, so "Indian", "India" and "Bangladeshi" all
    /// hit their country stem.</summary>
    private static readonly string[] SaarcKeywords =
    {
        "india", "banglad", "sri lank", "pakistan", "bhutan", "maldiv", "afghan",
    };

    /// <summary>The preset code for a nationality, or null when nothing
    /// should be mapped (blank/unknown field).</summary>
    public static string? ResolveCode(string? nationality)
    {
        var n = (nationality ?? "").Trim().ToLowerInvariant();
        if (n.Length == 0) return null;
        if (n.Contains("nepal")) return Domestic; // Nepal, Nepali
        foreach (var k in SaarcKeywords)
            if (n.Contains(k)) return Saarc;
        return International;
    }
}
