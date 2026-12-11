using QMS.Api.Services;

namespace QMS.Tests;

public class AnalyticsRangeTests
{
    private static readonly DateOnly Today = new(2026, 10, 29);

    private static DateTimeOffset Utc(string iso) => DateTimeOffset.Parse(iso);

    [Fact]
    public void Validate_SingleDayToday_IsValid()
    {
        Assert.Null(AnalyticsRange.Validate(Today, Today, Today));
    }

    [Fact]
    public void Validate_FromAfterTo_IsRejected()
    {
        Assert.NotNull(AnalyticsRange.Validate(Today, Today.AddDays(-1), Today));
    }

    [Fact]
    public void Validate_ToInTheFuture_IsRejected()
    {
        Assert.NotNull(AnalyticsRange.Validate(Today, Today.AddDays(1), Today));
    }

    [Fact]
    public void Validate_MaxRange_IsAllowed_OneMoreDayIsRejected()
    {
        var maxFrom = Today.AddDays(-(AnalyticsRange.MaxRangeDays - 1));
        Assert.Null(AnalyticsRange.Validate(maxFrom, Today, Today));
        Assert.NotNull(AnalyticsRange.Validate(maxFrom.AddDays(-1), Today, Today));
    }

    [Fact]
    public void UtcBounds_AreMalaysiaMidnights()
    {
        var (start, end) = AnalyticsRange.UtcBounds(new DateOnly(2026, 10, 27), new DateOnly(2026, 10, 28));

        Assert.Equal(Utc("2026-10-26T16:00Z"), start);
        Assert.Equal(Utc("2026-10-28T16:00Z"), end);
    }

    [Theory]
    [InlineData("2026-10-26T23:30Z", true)]  // 27 Oct 07:30 MYT: first day of the range
    [InlineData("2026-10-26T15:59Z", false)] // 26 Oct 23:59 MYT: day before the range
    [InlineData("2026-10-28T15:59Z", true)]  // 28 Oct 23:59 MYT: last minute of the range
    [InlineData("2026-10-28T16:30Z", false)] // 29 Oct 00:30 MYT: day after the range
    public void UtcBounds_UseMalaysiaDayBoundaries(string instant, bool expected)
    {
        var from = new DateOnly(2026, 10, 27);
        var to = new DateOnly(2026, 10, 28);

        var (start, end) = AnalyticsRange.UtcBounds(from, to);
        var at = Utc(instant);

        Assert.Equal(expected, at >= start && at < end);
    }

    [Fact]
    public void CountByMalaysiaHour_UsesMalaysiaHour()
    {
        // 01:15Z = 09:15 MYT; 23:30Z = 07:30 MYT the next day.
        var counts = AnalyticsRange.CountByMalaysiaHour([Utc("2026-10-29T01:15Z"), Utc("2026-10-29T23:30Z")]);

        Assert.Equal(1, counts[9]);
        Assert.Equal(1, counts[7]);
        Assert.False(counts.ContainsKey(1));
        Assert.False(counts.ContainsKey(23));
    }

    [Fact]
    public void ToHourlyRows_IsOrderedWithHourLabels()
    {
        var rows = AnalyticsRange.ToHourlyRows(new Dictionary<int, int> { [14] = 2, [9] = 5 });

        Assert.Equal(["09:00", "14:00"], rows.Select(r => r.HourLabel));
        Assert.Equal([5, 2], rows.Select(r => r.Count));
    }

    [Fact]
    public void BuildDailySeries_SplitsVisitsByMalaysiaDay_AndZeroFillsGaps()
    {
        var from = new DateOnly(2026, 10, 27);
        var to = new DateOnly(2026, 10, 29);
        var visits = new[]
        {
            new ServedVisit(Utc("2026-10-27T02:00Z"), 4), // 27 Oct 10:00 MYT
            new ServedVisit(Utc("2026-10-27T15:59Z"), 8), // 27 Oct 23:59 MYT
            new ServedVisit(Utc("2026-10-28T23:30Z"), 6), // 29 Oct 07:30 MYT (next Malaysia day)
        };
        var issued = new[] { from, from, to };

        var days = AnalyticsRange.BuildDailySeries(from, to, issued, visits);

        Assert.Equal([from, from.AddDays(1), to], days.Select(d => d.Date));
        Assert.Equal(new DailyAnalyticsDto(from, 2, 2, 6), days[0]);
        Assert.Equal(new DailyAnalyticsDto(from.AddDays(1), 0, 0, null), days[1]);
        Assert.Equal(new DailyAnalyticsDto(to, 1, 1, 6), days[2]);
    }
}
