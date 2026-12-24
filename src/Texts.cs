using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Pouch;

/// <summary>Human-readable sizes and times. Words are English, dates and numbers follow the region set in Windows.</summary>
static class Text
{
    public static CultureInfo Region = CultureInfo.CurrentCulture;
    static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    public static string Size(long n)
    {
        if (n <= 0) return "";
        double v = n; var i = 0;
        while (v >= 1000 && i < Units.Length - 1) { v /= 1024; i++; }
        return (v < 10 && i > 1 ? v.ToString("0.#", Region) : Math.Round(v).ToString("0", Region)) + " " + Units[i];
    }

    /// <summary>For comparing: small letters, no accents, one kind of apostrophe. Takes its time on a long text.</summary>
    public static string Plain(string t)
    {
        if (t.All(c => c < 128)) return t.ToLowerInvariant();
        // Half of an emoji, where a text was cut, is no text at all.
        try { t = t.Normalize(NormalizationForm.FormKD); } catch (ArgumentException) { }
        var b = new StringBuilder(t.Length);
        foreach (var c in t) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) switch (c) { case '\u2019' or '\u2018': b.Append('\''); break; case 'œ' or 'Œ': b.Append("oe"); break; case 'æ' or 'Æ': b.Append("ae"); break; case 'ß': b.Append("ss"); break; default: b.Append(char.ToLowerInvariant(c)); break; }
        return b.ToString();
    }

    /// <summary>Times are kept in universal time and shown in local time.</summary>
    static DateTime Local(DateTime t) => t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;

    public static string Clock(DateTime t) => Local(t).ToString("t", Region);

    /// <summary>Everything a day can be called, for the search: "today", "yesterday", "Monday 21 December 2026".</summary>
    public static string Day(DateTime then, DateTime now)
    {
        then = Local(then); now = Local(now); var near = then.Date == now.Date ? "today " : then.Date == now.Date.AddDays(-1) ? "yesterday " : "";
        return near + then.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>As short as it can be said: "15 min ago", then "11:20", "Yesterday 11:20", "Monday", "23 Nov".</summary>
    public static string Short(DateTime then, DateTime now)
    {
        var d = now.ToUniversalTime() - then.ToUniversalTime(); then = Local(then); now = Local(now);
        if (d.TotalSeconds < 45) return "Just now";
        if (d.TotalMinutes < 60) return Math.Max(1, (int)Math.Round(d.TotalMinutes)) + " min ago";
        if (then.Date == now.Date) return Clock(then);
        if (then.Date == now.Date.AddDays(-1)) return "Yesterday " + Clock(then);
        return d.TotalDays < 6 ? then.ToString("dddd", CultureInfo.InvariantCulture) : then.ToString(then.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }
}
