using System.Globalization;

namespace CodexAccountTray;

public static class LimitTextFormatter
{
    private static readonly long MinUnixSeconds = DateTimeOffset.MinValue.ToUnixTimeSeconds();
    private static readonly long MaxUnixSeconds = DateTimeOffset.MaxValue.ToUnixTimeSeconds();

    public static string FormatSnapshot(AccountLimits? limits, TimeZoneInfo timeZone)
    {
        bool isStale = limits?.IsStale == true;
        string FormatLine(RateLimitWindow? window, string label) =>
            (isStale && window is not null ? "Veraltet · " : string.Empty) +
            Format(window, label, timeZone);

        return FormatLine(limits?.Primary, "Limit 1") + Environment.NewLine +
               FormatLine(limits?.Secondary, "Limit 2");
    }

    public static string Format(RateLimitWindow? window, string fallbackLabel, TimeZoneInfo timeZone)
    {
        string label = WindowLabel(window?.WindowDurationMins, fallbackLabel);
        if (window is null)
        {
            return $"{label}: nicht verfügbar";
        }

        string reset = string.Empty;
        if (window.ResetsAt is long unixTime && unixTime >= MinUnixSeconds && unixTime <= MaxUnixSeconds)
        {
            DateTimeOffset local = TimeZoneInfo.ConvertTime(
                DateTimeOffset.FromUnixTimeSeconds(unixTime),
                timeZone);
            string clock = local.ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture);
            if (timeZone.IsAmbiguousTime(local.DateTime))
            {
                // Keep the original instant distinguishable when this clock time occurs twice.
                clock += " UTC" + local.ToString("zzz", CultureInfo.InvariantCulture);
            }

            reset = $" · neu {clock}";
        }

        return $"{label}: {window.RemainingPercent} % frei{reset}";
    }

    private static string WindowLabel(long? minutes, string fallbackLabel)
    {
        // An absent/out-of-range duration must not imply a particular plan or reset window.
        const long day = 24 * 60;
        if (minutes is not long value || value is < 1 or > 365 * day)
        {
            return fallbackLabel;
        }

        long days = value / day;
        long hours = value % day / 60;
        long remainder = value % 60;
        var parts = new List<string>(3);
        if (days > 0) parts.Add(days == 1 ? "1 Tag" : $"{days} Tage");
        if (hours > 0) parts.Add($"{hours} h");
        if (remainder > 0) parts.Add($"{remainder} min");
        return string.Join(" ", parts);
    }
}
