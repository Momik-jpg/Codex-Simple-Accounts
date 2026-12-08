using CodexAccountTray;
using System.Globalization;

namespace CodexAccountTray.Tests;

public sealed class LimitTextFormatterTests
{
    [Fact]
    public void Format_ShowsRemainingPercentAndResetTime()
    {
        long reset = new DateTimeOffset(2030, 1, 2, 16, 20, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var window = new RateLimitWindow(27, reset, 300);

        string text = LimitTextFormatter.Format(window, "5 h", TimeZoneInfo.Utc);

        Assert.Equal("5 h: 73 % frei · neu 02.01. 16:20", text);
    }

    [Theory]
    [InlineData(0, "UTC+02:00")]
    [InlineData(1, "UTC+01:00")]
    public void Format_DisambiguatesTheRepeatedHourAtTheEndOfSummerTime(int utcHour, string offset)
    {
        var summerStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var summerEnd = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        var adjustment = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), TimeSpan.FromHours(1), summerStart, summerEnd);
        var syntheticCentralEurope = TimeZoneInfo.CreateCustomTimeZone(
            "Fixture-Central-Europe", TimeSpan.FromHours(1), "Fixture", "Standard", "Summer", [adjustment]);
        var instant = new DateTimeOffset(2026, 10, 25, utcHour, 30, 0, TimeSpan.Zero);

        string text = LimitTextFormatter.Format(
            new RateLimitWindow(27, instant.ToUnixTimeSeconds(), 300), "5 h", syntheticCentralEurope);

        Assert.Equal($"5 h: 73 % frei · neu 25.10. 02:30 {offset}", text);
    }

    [Fact]
    public void Format_UsesTheAppsClockSeparatorsRegardlessOfThreadCulture()
    {
        var before = CultureInfo.CurrentCulture;
        var alternate = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        alternate.DateTimeFormat.TimeSeparator = ".";
        try
        {
            CultureInfo.CurrentCulture = alternate;
            long reset = new DateTimeOffset(2030, 1, 2, 16, 20, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            Assert.Equal("5 h: 73 % frei · neu 02.01. 16:20",
                LimitTextFormatter.Format(new RateLimitWindow(27, reset, 300), "5 h", TimeZoneInfo.Utc));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData(90L, "1 h 30 min")]
    [InlineData(45L, "45 min")]
    [InlineData(300L, "5 h")]
    [InlineData(1440L, "1 Tag")]
    [InlineData(10080L, "7 Tage")]
    [InlineData(null, "Limit 1")]
    [InlineData(0L, "Limit 1")]
    [InlineData(-10L, "Limit 1")]
    [InlineData(long.MaxValue, "Limit 1")]
    public void Format_LabelsTheReportedDurationWithoutGuessing(long? minutes, string label)
    {
        Assert.Equal($"{label}: 73 % frei",
            LimitTextFormatter.Format(new RateLimitWindow(27, null, minutes), "Limit 1", TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void UnrepresentableResetTimeKeepsTheRemainingPercentage(long epoch)
    {
        var window = new RateLimitWindow(27, epoch, 300);
        Assert.Equal("5 h: 73 % frei", LimitTextFormatter.Format(window, "5 h", TimeZoneInfo.Utc));
    }

    [Fact]
    public void Snapshot_UsesReportedDurationsAndMarksOldData()
    {
        var limits = new AccountLimits(
            new RateLimitWindow(27, null, 90), new RateLimitWindow(50, null, 1440),
            DateTimeOffset.UnixEpoch, IsStale: true);

        Assert.Equal("Veraltet · 1 h 30 min: 73 % frei" + Environment.NewLine + "Veraltet · 1 Tag: 50 % frei",
            LimitTextFormatter.FormatSnapshot(limits, TimeZoneInfo.Utc));
        Assert.DoesNotContain("Veraltet", LimitTextFormatter.FormatSnapshot(limits with { IsStale = false }, TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData(true, "Veraltet · 5 h: 73 % frei", "Limit 2: nicht verfügbar")]
    [InlineData(false, "Limit 1: nicht verfügbar", "Veraltet · 5 h: 73 % frei")]
    public void Snapshot_LabelsOnlyTheProvidedStaleValue(bool primary, string firstLine, string secondLine)
    {
        var window = new RateLimitWindow(27, null, 300);
        var limits = new AccountLimits(
            primary ? window : null, primary ? null : window,
            DateTimeOffset.UnixEpoch, IsStale: true);

        Assert.Equal(firstLine + Environment.NewLine + secondLine,
            LimitTextFormatter.FormatSnapshot(limits, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Snapshot_WithNoDataDoesNotGuessDuration()
    {
        Assert.Equal("Limit 1: nicht verfügbar" + Environment.NewLine + "Limit 2: nicht verfügbar",
            LimitTextFormatter.FormatSnapshot(null, TimeZoneInfo.Utc));
    }

    [Fact]
    public void FormatWithoutData_ShowsUnavailable()
    {
        Assert.Equal("Woche: nicht verfügbar", LimitTextFormatter.Format(null, "Woche", TimeZoneInfo.Utc));
    }
}
