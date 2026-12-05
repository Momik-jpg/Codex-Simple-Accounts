using CodexAccountTray;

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

        Assert.Equal("1 h 30 min: 73 % frei" + Environment.NewLine + "1 Tag: 50 % frei · veraltet",
            LimitTextFormatter.FormatSnapshot(limits, TimeZoneInfo.Utc));
        Assert.DoesNotContain("veraltet", LimitTextFormatter.FormatSnapshot(limits with { IsStale = false }, TimeZoneInfo.Utc));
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
