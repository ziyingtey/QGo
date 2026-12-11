using QMS.Api.Services;
using QMS.Domain.Enums;

namespace QMS.Tests;

public class ManagerQueuePressureTests
{
    private static readonly ManagerAlertOptions Opts = new();
    private static readonly Guid Lane = Guid.NewGuid();

    private static QueuePressureLane L(int waiting, int active, double longest = 0, double arrivals = 0, double avg = 5)
        => new(Lane, "Deposit", "D", waiting, active, longest, arrivals, avg);

    private static readonly QueuePressureCounter[] Spare =
        [new(Guid.NewGuid(), 4, CounterMode.Closed, [Lane], false)];

    private static QueuePressureResult? Run(QueuePressureLane lane)
        => ManagerQueuePressure.Evaluate(lane, Spare, new Dictionary<Guid, int>(), Opts);

    [Fact]
    public void CalmLane_NoAlert() => Assert.Null(Run(L(waiting: 2, active: 2)));

    [Fact]
    public void ForecastOnly_WarnsEarlyAsInfo()
    {
        // 3 waiting, 1 counter at 5 min each: fine now (3 per counter). 10 more due in 30 min: backlog 13, served 6, ~35 min wait.
        var r = Run(L(waiting: 3, active: 1, arrivals: 10));
        Assert.NotNull(r);
        Assert.Equal("info", r!.Alert.Severity);
        Assert.Equal("open_counter", r.Alert.SuggestedAction);
    }

    [Fact]
    public void ForecastBelowThreshold_NoAlert() => Assert.Null(Run(L(waiting: 1, active: 2, arrivals: 2)));

    [Fact]
    public void NoCounterAndCustomersDue_WarnsBeforeAnyoneIsWaiting()
    {
        var r = Run(L(waiting: 0, active: 0, arrivals: 3));
        Assert.NotNull(r);
        Assert.Equal("info", r!.Alert.Severity);
    }

    [Fact]
    public void CurrentPressure_StaysWarning() =>
        Assert.Equal("warning", Run(L(waiting: 5, active: 1))!.Alert.Severity);

    [Fact]
    public void NoCounterWithPeopleWaiting_IsCritical() =>
        Assert.Equal("critical", Run(L(waiting: 2, active: 0))!.Alert.Severity);

    [Fact]
    public void QueueTwiceOverLimit_IsCritical() =>
        Assert.Equal("critical", Run(L(waiting: 9, active: 1))!.Alert.Severity);

    [Fact]
    public void UnknownServiceTime_NoForecast() => Assert.Null(Run(L(waiting: 1, active: 1, arrivals: 20, avg: 0)));

    [Fact]
    public void SharedCounter_IsSplitByDemand()
    {
        var other = Guid.NewGuid();
        var shared = new QueuePressureCounter(Guid.NewGuid(), 1, CounterMode.Active, [Lane, other], false);
        var demand = new Dictionary<Guid, double> { [Lane] = 6, [other] = 2 };
        Assert.Equal(0.75, ManagerQueuePressure.EffectiveCounters(Lane, [shared], demand), 3);
        Assert.Equal(0.25, ManagerQueuePressure.EffectiveCounters(other, [shared], demand), 3);
    }

    [Fact]
    public void SharedCounter_NoDemandAnywhere_SplitsEvenly()
    {
        var other = Guid.NewGuid();
        var shared = new QueuePressureCounter(Guid.NewGuid(), 1, CounterMode.Active, [Lane, other], false);
        Assert.Equal(0.5, ManagerQueuePressure.EffectiveCounters(Lane, [shared], new Dictionary<Guid, double>()), 3);
    }

    [Fact]
    public void InactiveCounter_GivesNoCapacity()
    {
        var closed = new QueuePressureCounter(Guid.NewGuid(), 1, CounterMode.Closed, [Lane], false);
        Assert.Equal(0, ManagerQueuePressure.EffectiveCounters(Lane, [closed], new Dictionary<Guid, double> { [Lane] = 5 }));
    }

    [Fact]
    public void ForecastUsesSharedCapacity_WarnsWhereFullCounterWouldNot()
    {
        // 3 waiting + 3 due, 5 min each. A whole counter serves 6 in 30 min (wait 0). Half a counter serves 3 (wait 15 min... 
        // backlog 6 - 3 = 3, 3 * 5 / 0.5 = 30 min), which is over the 20 minute line.
        var full = L(waiting: 3, active: 1, arrivals: 3);
        Assert.Null(Run(full));
        var shared = full with { EffectiveCounters = 0.5 };
        var r = Run(shared);
        Assert.NotNull(r);
        Assert.Equal("info", r!.Alert.Severity);
    }
}
