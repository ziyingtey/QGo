using QMS.Domain.Time;

namespace QMS.Api.Services;

/// <summary>A completed visit: when service ended and how long the customer waited to be called.</summary>
public readonly record struct ServedVisit(DateTimeOffset ServedAt, double WaitMinutes);

/// <summary>
/// Pure rules for manager analytics over an inclusive range of Malaysia calendar days:
/// range validation, Malaysia hour-of-day buckets and the per-day trend series.
/// </summary>
public static class AnalyticsRange
{
    /// <summary>Longest range a manager can request (about one quarter).</summary>
    public const int MaxRangeDays = 92;

    /// <summary>Decimal places used for minute values in analytics responses.</summary>
    private const int MinutesDecimals = 1;

    /// <summary>Number of Malaysia days in the inclusive range.</summary>
    public static int DayCount(DateOnly from, DateOnly to) => to.DayNumber - from.DayNumber + 1;

    /// <summary>
    /// Validates an inclusive range against the current Malaysia date.
    /// Returns a user-facing error message, or <c>null</c> when the range is valid.
    /// </summary>
    public static string? Validate(DateOnly from, DateOnly to, DateOnly today)
    {
        if (from > to) return "'from' must be on or before 'to'.";
        if (to > today) return "'to' cannot be in the future (Malaysia time).";
        if (DayCount(from, to) > MaxRangeDays) return $"The range cannot be longer than {MaxRangeDays} days.";
        return null;
    }

    /// <summary>
    /// UTC instants bounding the range: start of <paramref name="from"/> (inclusive) to the start of the
    /// day after <paramref name="to"/> (exclusive), both in Malaysia time.
    /// </summary>
    public static (DateTimeOffset Start, DateTimeOffset End) UtcBounds(DateOnly from, DateOnly to)
        => (MalaysiaTime.DayStartUtc(from), MalaysiaTime.DayEndUtc(to));

    /// <summary>Counts instants by their Malaysia hour of day (0–23).</summary>
    public static Dictionary<int, int> CountByMalaysiaHour(IEnumerable<DateTimeOffset> instants)
    {
        var counts = new Dictionary<int, int>();
        foreach (var at in instants)
        {
            var hour = MalaysiaTime.ToLocal(at).Hour;
            counts[hour] = counts.GetValueOrDefault(hour) + 1;
        }

        return counts;
    }

    /// <summary>Hour buckets as "HH:00" rows in hour order (hours without data are omitted).</summary>
    public static List<HourlyCountDto> ToHourlyRows(IReadOnlyDictionary<int, int> countsByHour)
        => countsByHour.OrderBy(kv => kv.Key)
            .Select(kv => new HourlyCountDto(HourLabel(kv.Key), kv.Value))
            .ToList();

    /// <summary>"09:00" style label for a Malaysia hour of day.</summary>
    public static string HourLabel(int hour) => $"{hour:00}:00";

    /// <summary>
    /// One row per Malaysia day in [from, to] (days without activity are zero-filled):
    /// tickets issued on that service day, visits completed that day and their average wait.
    /// </summary>
    public static List<DailyAnalyticsDto> BuildDailySeries(
        DateOnly from,
        DateOnly to,
        IEnumerable<DateOnly> issuedServiceDays,
        IEnumerable<ServedVisit> servedVisits)
    {
        var issuedByDay = issuedServiceDays
            .GroupBy(d => d)
            .ToDictionary(g => g.Key, g => g.Count());
        var waitsByDay = servedVisits
            .GroupBy(v => MalaysiaTime.LocalDate(v.ServedAt))
            .ToDictionary(g => g.Key, g => g.Select(v => v.WaitMinutes).ToList());

        var days = new List<DailyAnalyticsDto>(DayCount(from, to));
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var waits = waitsByDay.GetValueOrDefault(day);
            days.Add(new DailyAnalyticsDto(
                day,
                issuedByDay.GetValueOrDefault(day),
                waits?.Count ?? 0,
                waits is { Count: > 0 } ? Math.Round(waits.Average(), MinutesDecimals) : null));
        }

        return days;
    }
}

/// <summary>One day of the analytics trend (Malaysia calendar date).</summary>
public sealed record DailyAnalyticsDto(DateOnly Date, int TicketsIssued, int Served, double? AvgWaitMinutes);
