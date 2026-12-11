using QMS.Domain.Enums;

namespace QMS.Api.Services;

/// <summary>One service lane at "now" for <see cref="ManagerQueuePressure.Evaluate"/>.</summary>
/// <param name="EligibleWaiting">Waiting, checked-in tickets with QueueEligibleAt &lt;= now (Call Next pool).</param>
/// <param name="ActiveCountersServing">Active counters whose allowed services include this lane.</param>
/// <param name="LongestWaitMinutes">now - oldest QueueEligibleAt among <paramref name="EligibleWaiting"/>.</param>
/// <param name="ExpectedArrivals">Tickets expected to join this lane in the next <see cref="ManagerQueuePressure.HorizonMinutes"/> minutes.</param>
/// <param name="EffectiveCounters">Counters' capacity available to this lane once shared lanes are split (see
/// <see cref="ManagerQueuePressure.EffectiveCounters"/>). Negative = unknown, use <paramref name="ActiveCountersServing"/>.</param>
/// <param name="AvgServiceMinutes">Recent measured minutes per customer for this lane (0 = unknown, no forecast).</param>
public sealed record QueuePressureLane(
    Guid ServiceTypeId, string ServiceName, string Prefix,
    int EligibleWaiting, int ActiveCountersServing, double LongestWaitMinutes,
    double ExpectedArrivals = 0, double AvgServiceMinutes = 0, double EffectiveCounters = -1);

/// <param name="Busy">Holding a Called/Serving ticket right now.</param>
public sealed record QueuePressureCounter(
    Guid Id, int Number, CounterMode Mode, IReadOnlyCollection<Guid> AllowedServiceIds, bool Busy);

public sealed record QueuePressureResult(ManagerInsightAlertDto Alert, ManagerSuggestionDto? Suggestion);

/// <summary>
/// Manager "queue pressure" alert: the live counterpart of the reactive manager in ml/generate_seed_data.py
/// (simulate_day, REACTIVE_* / REASSIGN_* constants). Pressure (waiting per serving counter >= threshold, or no counter serves the lane) suggests
/// opening a Closed counter, preferring one that already has the service ticked; a long wait with no pressure
/// suggests ticking the service on the least busy Active counter that does not serve it yet (mid-day service
/// reassignment), falling back to the other action when the preferred one is impossible. Never acts by itself.
/// </summary>
public static class ManagerQueuePressure
{
    public const string AlertKind = "queue_pressure";
    public const double HorizonMinutes = LaneArrivals.HorizonMinutes;

    /// <summary>
    /// Wait in minutes for the last customer who joins within the horizon: the backlog (waiting now plus expected
    /// arrivals) minus what the active counters finish in the horizon, spread over those counters.
    /// Infinity when customers are due but no counter serves the lane. 0 when unknown.
    /// </summary>
    public static double PredictWaitMinutes(QueuePressureLane lane)
    {
        if (lane.AvgServiceMinutes <= 0) return 0;
        var backlog = lane.EligibleWaiting + lane.ExpectedArrivals;
        if (backlog <= 0) return 0;
        if (lane.ActiveCountersServing <= 0) return double.PositiveInfinity;
        var counters = lane.EffectiveCounters >= 0 ? lane.EffectiveCounters : lane.ActiveCountersServing;
        if (counters <= 0) return double.PositiveInfinity;
        var served = counters * HorizonMinutes / lane.AvgServiceMinutes;
        return Math.Max(0, backlog - served) * lane.AvgServiceMinutes / counters;
    }

    /// <summary>
    /// How many whole counters this lane can count on. A counter that serves several lanes cannot work all of them
    /// at once, so each Active counter gives the lane its share of that counter's total demand (waiting plus
    /// expected arrivals across the lanes it serves). Equal split when none of its lanes has demand.
    /// </summary>
    public static double EffectiveCounters(
        Guid serviceTypeId, IReadOnlyList<QueuePressureCounter> counters, IReadOnlyDictionary<Guid, double> demandByService)
    {
        var total = 0.0;
        foreach (var c in counters)
        {
            if (c.Mode != CounterMode.Active || !c.AllowedServiceIds.Contains(serviceTypeId)) continue;
            var all = c.AllowedServiceIds.Sum(id => demandByService.GetValueOrDefault(id));
            total += all > 0 ? demandByService.GetValueOrDefault(serviceTypeId) / all : 1.0 / c.AllowedServiceIds.Count;
        }
        return total;
    }

    public static QueuePressureResult? Evaluate(
        QueuePressureLane lane,
        IReadOnlyList<QueuePressureCounter> counters,
        IReadOnlyDictionary<Guid, int> eligibleWaitingByService,
        ManagerAlertOptions options)
    {
        if (lane.EligibleWaiting <= 0 && lane.ExpectedArrivals <= 0) return null;

        var noCounter = lane.ActiveCountersServing <= 0;
        var perCounter = noCounter ? double.PositiveInfinity : (double)lane.EligibleWaiting / lane.ActiveCountersServing;
        var pressure = lane.EligibleWaiting > 0 && (noCounter || perCounter >= options.QueuePerCounterThreshold);
        var longWait = lane.LongestWaitMinutes >= options.LongestWaitMinutesThreshold;
        // Early warning: nothing is over its limit yet, but waiting plus expected arrivals will outrun the counters.
        var predicted = PredictWaitMinutes(lane);
        var early = !pressure && !longWait && lane.ExpectedArrivals > 0
                    && predicted >= options.PredictedWaitMinutesThreshold;
        if (!pressure && !longWait && !early) return null;

        // Closed counter to open: one that already serves the lane first, then the lowest number.
        var closed = counters
            .Where(c => c.Mode == CounterMode.Closed)
            .OrderByDescending(c => c.AllowedServiceIds.Contains(lane.ServiceTypeId))
            .ThenBy(c => c.Number)
            .FirstOrDefault();

        // Reassignment target: Active counter not serving the lane; idle first, then the fewest waiting tickets
        // in its own lanes (simulation: least busy counter by waiting load), then the lowest number.
        var reassign = counters
            .Where(c => c.Mode == CounterMode.Active && !c.AllowedServiceIds.Contains(lane.ServiceTypeId))
            .OrderBy(c => c.Busy)
            .ThenBy(c => c.AllowedServiceIds.Sum(s => eligibleWaitingByService.TryGetValue(s, out var n) ? n : 0))
            .ThenBy(c => c.Number)
            .FirstOrDefault();

        string action;
        QueuePressureCounter? target;
        if (pressure || early)
            (action, target) = closed != null ? ("open_counter", closed) : reassign != null ? ("add_service", reassign) : ("none", null);
        else
            (action, target) = reassign != null ? ("add_service", reassign) : closed != null ? ("open_counter", closed) : ("none", null);

        var longest = (int)Math.Round(lane.LongestWaitMinutes);
        var head = early
            ? $"{lane.ServiceName}: {lane.EligibleWaiting} waiting, about {Math.Round(lane.ExpectedArrivals)} more expected in {HorizonMinutes:0} min"
              + (double.IsInfinity(predicted) ? ", no counter serves it" : $", wait could reach ~{Math.Round(predicted)} min")
            : $"{lane.ServiceName}: {lane.EligibleWaiting} waiting, longest {longest} min";
        var servingText = noCounter ? "no counter serves it" : $"{lane.ActiveCountersServing} counter(s) serving";

        string message;
        ManagerSuggestionDto? suggestion = null;
        switch (action)
        {
            case "open_counter":
            {
                var servesAlready = target!.AllowedServiceIds.Contains(lane.ServiceTypeId);
                message = $"{head} — open a counter for {lane.Prefix} (counter #{target.Number})";
                suggestion = new ManagerSuggestionDto("open_counter",
                    $"Open counter #{target.Number}",
                    $"{lane.ServiceName} ({lane.Prefix}): {lane.EligibleWaiting} waiting, longest {longest} min, {servingText}. "
                    + (servesAlready
                        ? $"Counter #{target.Number} already serves {lane.Prefix}; set it to Active."
                        : $"Set counter #{target.Number} to Active and tick {lane.ServiceName}."),
                    lane.ServiceTypeId, target.Number, target.Id);
                break;
            }
            case "add_service":
                message = $"{head} — add {lane.Prefix} to counter #{target!.Number} ({(target.Busy ? "least busy" : "idle")})";
                suggestion = new ManagerSuggestionDto("add_service",
                    $"Add {lane.Prefix} to counter #{target.Number}",
                    $"{lane.ServiceName} ({lane.Prefix}): {lane.EligibleWaiting} waiting, longest {longest} min, {servingText}. "
                    + $"Counter #{target.Number} is {(target.Busy ? "the least busy" : "idle")}; tick {lane.ServiceName} on it.",
                    lane.ServiceTypeId, target.Number, target.Id);
                break;
            default:
                message = $"{head} — every counter is open and already serves {lane.Prefix}";
                break;
        }

        // Critical: nobody can serve the lane, or the queue is at least twice over a limit. Info: forecast only.
        var severe = noCounter || perCounter >= 2 * options.QueuePerCounterThreshold
                     || lane.LongestWaitMinutes >= 2 * options.LongestWaitMinutesThreshold;
        var severity = early ? "info" : severe ? "critical" : "warning";
        var alert = new ManagerInsightAlertDto(severity, message, AlertKind, lane.ServiceTypeId,
            action == "none" ? null : action, target?.Number);
        return new QueuePressureResult(alert, suggestion);
    }
}
