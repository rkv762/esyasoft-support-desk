using System.Globalization;
using System.Text.RegularExpressions;
using EsyaTicketing.Models;

namespace EsyaTicketing.Services;

/// <summary>Formatting helpers used by views. All timestamps are stored in UTC and shown in IST.</summary>
public static class Fmt
{
    private static readonly TimeZoneInfo Tz = Resolve();

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* try next */ }
        }
        return TimeZoneInfo.Utc;
    }

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Tz);

    public static DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Tz);

    /// <summary>23:59 IST on the given local calendar date, as UTC. Used for expected closure dates.</summary>
    public static DateTime EndOfLocalDayUtc(DateTime localDate) => ToUtc(localDate.Date.AddHours(23).AddMinutes(59));

    public static DateTime EndOfDayUtc(DateTime utc) => EndOfLocalDayUtc(ToLocal(utc));

    public static int DaysBetween(DateTime fromUtc, DateTime toUtc) => (ToLocal(toUtc).Date - ToLocal(fromUtc).Date).Days;

    public static string InputDate(DateTime? utc) =>
        utc is null ? "" : ToLocal(utc.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Dt(DateTime? utc) =>
        utc is null ? "—" : ToLocal(utc.Value).ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    public static string D(DateTime? utc) =>
        utc is null ? "—" : ToLocal(utc.Value).ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    public static string InputDt(DateTime? utc) =>
        utc is null ? "" : ToLocal(utc.Value).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    public static string NowStamp() =>
        ToLocal(DateTime.UtcNow).ToString("dd-MM-yyyy hh:mm:sstt", CultureInfo.InvariantCulture);

    public static string Num(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public static string Pct(double p) => p.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static string Age(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}h ago";
        return $"{(int)span.TotalDays}d ago";
    }

    public static string Duration(double minutes)
    {
        if (minutes <= 0) return "—";
        if (minutes < 60) return $"{minutes:0}m";
        if (minutes < 60 * 24) return $"{minutes / 60:0.#}h";
        return $"{minutes / 1440:0.#}d";
    }

    public static string Days(double days) => days <= 0 ? "—" : days.ToString("0.#", CultureInfo.InvariantCulture) + " d";

    public static string Label(Enum e) => Label(e.ToString());

    public static string Label(string s)
    {
        var spaced = Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");
        return Regex.Replace(spaced, @"(?<!^)\b(For|Of|To|In)\b", m => m.Value.ToLowerInvariant());
    }

    public static string Pri(Priority p) => p switch
    {
        Priority.P1 => "P1 · Critical",
        Priority.P2 => "P2 · High",
        Priority.P3 => "P3 · Medium",
        _ => "P4 · Low"
    };

    public static string RoleLabel(string role) => role switch
    {
        Roles.ClientUser => "Client User",
        Roles.ClientAdmin => "Client Admin",
        Roles.SupportEngineer => "Support Engineer",
        Roles.ProductOwner => "Product Owner",
        Roles.EsyAdmin => "Esyasoft Admin",
        _ => role
    };

    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "?" : string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
    }

    public static string Size(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1048576.0:0.#} MB";

    public static string StatusClass(TicketStatus s) => "st-" + s.ToString().ToLowerInvariant();
}
