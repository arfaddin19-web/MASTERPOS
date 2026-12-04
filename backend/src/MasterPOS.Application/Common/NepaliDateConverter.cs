using System.Globalization;

namespace MasterPOS.Application.Common;

/// <summary>
/// Bikram Sambat (Nepali) date conversion from the AD/Gregorian calendar.
/// Uses the same published Nepali month-length reference table as the
/// frontend's <c>lib/nepaliDate.ts</c> (community-verified, valid for roughly
/// BS 2056-2099 / AD 1999-2043 — beyond any document date this app
/// generates). Ported so the backend can stamp B.S. dates on statutory
/// documents (credit notes) and build CBMS payload dates without a second
/// source of truth.
/// </summary>
public static class NepaliDateConverter
{
    // Number of days in each BS month, indexed by BS year (2056..2099).
    // Same table as frontend/src/lib/nepaliDate.ts.
    private static readonly Dictionary<int, int[]> BsYears = new()
    {
        [2056] = [31, 31, 32, 31, 32, 30, 30, 29, 30, 29, 30, 30],
        [2057] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
        [2058] = [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 29, 31],
        [2059] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2060] = [31, 31, 32, 32, 31, 30, 30, 29, 30, 29, 30, 30],
        [2061] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
        [2062] = [30, 32, 31, 32, 31, 31, 29, 30, 29, 30, 29, 31],
        [2063] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2064] = [31, 31, 32, 32, 31, 30, 30, 29, 30, 29, 30, 30],
        [2065] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
        [2066] = [31, 31, 31, 32, 31, 31, 29, 30, 30, 29, 29, 31],
        [2067] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2068] = [31, 31, 32, 32, 31, 30, 30, 29, 30, 29, 30, 30],
        [2069] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
        [2070] = [31, 31, 31, 32, 31, 31, 29, 30, 30, 29, 30, 30],
        [2071] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2072] = [31, 32, 31, 32, 31, 30, 30, 29, 30, 29, 30, 30],
        [2073] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 31],
        [2074] = [31, 31, 31, 32, 31, 31, 30, 29, 30, 29, 30, 30],
        [2075] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2076] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 30],
        [2077] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 30, 29, 31],
        [2078] = [31, 31, 31, 32, 31, 31, 30, 29, 30, 29, 30, 30],
        [2079] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2080] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 29, 30, 30],
        [2081] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 30, 29, 31],
        [2082] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2083] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 29, 30, 30],
        [2084] = [31, 31, 32, 31, 31, 30, 30, 30, 29, 30, 30, 30],
        [2085] = [31, 32, 31, 32, 30, 31, 30, 30, 29, 30, 30, 30],
        [2086] = [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
        [2087] = [31, 31, 32, 31, 31, 31, 30, 30, 29, 30, 30, 30],
        [2088] = [30, 31, 32, 32, 30, 31, 30, 30, 29, 30, 30, 30],
        [2089] = [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
        [2090] = [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
        [2091] = [31, 31, 32, 31, 31, 31, 30, 30, 29, 30, 30, 30],
        [2092] = [30, 31, 32, 32, 31, 30, 30, 30, 29, 30, 30, 30],
        [2093] = [30, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
        [2094] = [31, 31, 32, 31, 31, 30, 30, 30, 29, 30, 30, 30],
        [2095] = [31, 31, 32, 31, 31, 31, 30, 29, 30, 30, 30, 30],
        [2096] = [30, 31, 32, 32, 31, 30, 30, 30, 30, 29, 30, 30],
        [2097] = [31, 32, 31, 32, 31, 30, 30, 30, 29, 30, 30, 30],
        [2098] = [31, 31, 32, 31, 31, 31, 29, 30, 29, 30, 29, 31],
        [2099] = [31, 31, 32, 31, 31, 31, 30, 29, 29, 30, 30, 30],
    };

    // AD 2000-01-01 == BS 2056-09-17 (17 Poush, 2056), the 9th month.
    private const int BsRefYear = 2056;
    private const int BsRefMonth = 9; // Poush (1-indexed)
    private const int BsRefDay = 17;
    private static readonly DateTime AdRefUtc = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static int YearDays(int year) => BsYears.TryGetValue(year, out var months) ? months.Sum() : 365;

    private static int DaysInMonth(int year, int month)
        => BsYears.TryGetValue(year, out var months) && month >= 1 && month <= months.Length ? months[month - 1] : 30;

    /// <summary>Converts an AD date to a Bikram Sambat date as "yyyy/MM/dd"
    /// (the stored/stamped form the rest of the app uses). Returns null when
    /// the AD date falls outside the reference table's validity range.</summary>
    public static string? ToBsString(DateTime ad)
    {
        var day = ad.Date;
        if (day < AdRefUtc.Date)
            return null;

        // Absolute day index in the BS calendar, where Baishakh 1, 2056 == 1.
        var daysFromRef = (day - AdRefUtc.Date).Days;
        var absIndex = daysFromRef;
        for (var m = 1; m < BsRefMonth; m++) absIndex += DaysInMonth(BsRefYear, m);
        absIndex += BsRefDay;

        // Walk down to a year, then a month, then the day.
        var year = BsRefYear;
        while (absIndex > YearDays(year))
        {
            absIndex -= YearDays(year);
            year++;
            if (year > 2099) return null;
        }

        var month = 1;
        while (absIndex > DaysInMonth(year, month))
        {
            absIndex -= DaysInMonth(year, month);
            month++;
        }

        return $"{year:0000}/{month:00}/{absIndex:00}";
    }

    /// <summary>Stored form "yyyy/MM/dd" → "yyyy.MM.dd", the separator the
    /// IRD CBMS API expects for invoice/credit-note dates. Null when the
    /// source is null/blank.</summary>
    public static string? ToCbmsDateFormat(string? bsString)
    {
        if (string.IsNullOrWhiteSpace(bsString)) return null;
        var trimmed = bsString.Trim();
        return trimmed.Length == 10 && trimmed[4] == '/' && trimmed[7] == '/'
            ? $"{trimmed[..4]}.{trimmed.Substring(5, 2)}.{trimmed[8..]}"
            : trimmed.Replace('/', '.');
    }
}