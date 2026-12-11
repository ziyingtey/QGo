using Microsoft.EntityFrameworkCore;
using QMS.Application.Waiting;
using QMS.Domain.Entities;
using QMS.Domain.Enums;
using QMS.Domain.Time;
using QMS.Infrastructure.Persistence;

namespace QMS.Api.Services;

/// <summary>
/// Read-only "what-if" wait estimates for the customer branch recommendation (UC-30): how long a customer
/// would wait if they took a walk-in ticket for a service right now.
/// Features come from <see cref="WaitTimeFeatureBuilder"/> for an in-memory walk-in probe that is never
/// added to the DbContext, so the estimate uses the same features and the same ML → CounterSimulation →
/// Formula chain as a real ticket ETA, without creating tickets or writing ML_TRAINING_DATA / WaitPredictions.
/// </summary>
public sealed class BranchWaitEstimateService(
    QmsDbContext db,
    IWaitTimeEstimator waitTimeEstimator,
    IBranchClock clock,
    IServiceScopeFactory scopeFactory,
    ILogger<BranchWaitEstimateService> logger)
{
    /// <summary>Most branches one request may ask for (the app ranks its nearest 10 eligible branches).</summary>
    public const int MaxBranchesPerRequest = 10;

    /// <summary>Lanes estimated at once per request (one DbContext and one sidecar call each); each sidecar call is bounded by MlWait:TimeoutMs.</summary>
    private const int MaxParallelLanes = 6;

    // Guaranteed-formula baseline for the ML sanity check (the injected estimator may be the ML wrapper).
    private static readonly FormulaWaitTimeEstimator FormulaEstimator = new();

    public async Task<IReadOnlyList<BranchWaitEstimateDto>> EstimateAsync(
        IReadOnlyCollection<Guid> branchIds,
        IReadOnlyCollection<Guid>? serviceTypeIds = null,
        CancellationToken ct = default)
    {
        var ids = branchIds.Distinct().ToList();
        if (ids.Count == 0)
            throw new ArgumentException("At least one branchId is required.", nameof(branchIds));
        if (ids.Count > MaxBranchesPerRequest)
            throw new ArgumentException($"At most {MaxBranchesPerRequest} branchIds are allowed.", nameof(branchIds));
        var serviceFilter = serviceTypeIds is { Count: > 0 } ? serviceTypeIds.ToHashSet() : null;

        var now = clock.UtcNow;
        var today = MalaysiaTime.LocalDate(now);

        // Batched lookups: branches (+ services, queues, weekly hours), active closures and Active counters.
        var branches = await db.Branches.AsNoTracking()
            .Include(b => b.Services).ThenInclude(s => s.Queue)
            .Include(b => b.OperatingHoursSchedule)
            .Where(b => ids.Contains(b.Id))
            .ToListAsync(ct);
        var closures = await db.BranchClosures.AsNoTracking()
            .Where(c => ids.Contains(c.BranchId) && c.ClosedFrom <= now && c.ClosedTo >= now)
            .ToListAsync(ct);
        var activeCounters = await db.Counters.AsNoTracking()
            .Include(c => c.AllowedServices)
            .Where(c => ids.Contains(c.BranchId) && c.Mode == CounterMode.Active)
            .ToListAsync(ct);

        var arrivals = await LaneArrivals.ExpectedAsync(db, ids, now, today, ct);

        // Pass 1 (sequential, shared DbContext): decide which lanes can be estimated.
        var lanes = new List<LaneWork>();
        var results = new List<(Guid BranchId, bool IsOpen, List<LaneWork> Lanes)>();
        foreach (var branch in branches.OrderBy(b => ids.IndexOf(b.Id)))
        {
            var isOpen = BranchHoursEvaluator.IsBranchOpenNow(
                branch,
                branch.OperatingHoursSchedule.ToList(),
                now,
                closures.Where(c => c.BranchId == branch.Id).ToList());
            var counters = activeCounters.Where(c => c.BranchId == branch.Id).ToList();
            var branchLanes = new List<LaneWork>();

            foreach (var service in branch.Services.OrderBy(s => s.Name))
            {
                if (serviceFilter is not null && !serviceFilter.Contains(service.Id)) continue;

                var lane = new LaneWork(service, counters.Count(c => CallNextQueueMath.CounterCanServeLane(c, service.Id)));
                branchLanes.Add(lane);

                if (!isOpen)
                {
                    lane.UnavailableReason = WaitUnavailableReason.BranchClosed;
                    continue;
                }
                // Same rule as walk-in: a ticket needs at least one Active counter serving the lane.
                if (lane.EligibleCounters == 0)
                {
                    lane.UnavailableReason = WaitUnavailableReason.NoActiveCounter;
                    continue;
                }

                lane.Branch = branch;
                lane.ExpectedArrivals = arrivals.GetValueOrDefault(service.Id);
                lanes.Add(lane);
            }
            results.Add((branch.Id, isOpen, branchLanes));
        }

        // Pass 2 (parallel, bounded): features and the estimate per lane. Each task uses its own scope, so its own
        // DbContext (a DbContext is not thread-safe). Building features one lane at a time cost ~45 ms each, which
        // made a 10-branch, all-services request take over 6 s.
        using var gate = new SemaphoreSlim(MaxParallelLanes);
        await Task.WhenAll(lanes.Select(async lane =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var probe = NewWalkInProbe(lane.Branch!, lane.Service, now, today);
                using (var scope = scopeFactory.CreateScope())
                {
                    var builder = scope.ServiceProvider.GetRequiredService<WaitTimeFeatureBuilder>();
                    lane.Features = await builder.BuildAsync(probe, lane.Branch!, lane.Service, now, ct);
                }
                lane.Estimate = await Task.Run(() => waitTimeEstimator.Estimate(lane.Features!), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // MlHttpWaitTimeEstimator already falls back internally; this guards feature building and other estimators.
                logger.LogWarning(ex, "Wait estimate failed for branch {BranchId} service {ServiceId}",
                    lane.Branch?.Id, lane.Service.Id);
                if (lane.Features is null) lane.UnavailableReason = WaitUnavailableReason.EstimateFailed;
            }
            finally
            {
                gate.Release();
            }
        }));

        return results
            .Select(r => new BranchWaitEstimateDto(r.BranchId, r.IsOpen, r.Lanes.Select(ToDto).ToList()))
            .ToList();
    }

    /// <summary>
    /// Choose the displayed wait, mirroring QmsQueueService.ResolveDisplayEtaMinutesAsync:
    /// ML when the sidecar answered (invalid ML output → formula); otherwise the Call Next counter
    /// simulation; otherwise the formula.
    /// </summary>
    public static (double Minutes, WaitEstimateSource Source) ResolveWait(
        (double Minutes, PredictionSource Source)? estimate, WaitTimeFeatures features)
    {
        var (formulaMinutes, _) = FormulaEstimator.Estimate(features);

        if (estimate is { Source: PredictionSource.Ml } ml)
        {
            var valid = !double.IsNaN(ml.Minutes) && !double.IsInfinity(ml.Minutes) && ml.Minutes >= 0;
            return valid
                ? (ml.Minutes, WaitEstimateSource.Ml)
                : (Math.Max(0, formulaMinutes), WaitEstimateSource.Formula);
        }

        if (features.CounterSimEtaMinutes is { } sim)
            return (sim, WaitEstimateSource.CounterSimulation);

        return (Math.Max(0, formulaMinutes), WaitEstimateSource.Formula);
    }

    /// <summary>
    /// In-memory walk-in ticket joining now, shaped like the entry WalkInAsync creates (checked in,
    /// queue-eligible now, created after every existing ticket). Never attached to the DbContext.
    /// </summary>
    internal static QueueEntry NewWalkInProbe(Branch branch, ServiceType service, DateTimeOffset now, DateOnly today) =>
        new()
        {
            Id = Guid.NewGuid(),
            BranchId = branch.Id,
            ServiceTypeId = service.Id,
            QueueId = service.QueueId,
            // Only the first letter is used (TicketPrefix feature), as for a real ticket from this queue.
            TicketNumber = service.Queue?.TicketPrefix ?? string.Empty,
            EntryType = QueueEntryType.WalkIn,
            State = QueueEntryState.Waiting,
            CreatedAt = now,
            ServiceDay = today,
            CheckedIn = true,
            QueueEligibleAt = now,
        };

    private static ServiceWaitEstimateDto ToDto(LaneWork lane)
    {
        if (lane.UnavailableReason is { } reason || lane.Features is null)
        {
            return new ServiceWaitEstimateDto(lane.Service.Id, lane.Service.Name, null, null, null,
                lane.EligibleCounters, (lane.UnavailableReason ?? WaitUnavailableReason.EstimateFailed).ToString());
        }

        var (minutes, source) = ResolveWait(lane.Estimate, lane.Features);
        return new ServiceWaitEstimateDto(lane.Service.Id, lane.Service.Name, Math.Round(minutes, 1),
            source.ToString(), lane.Features.PeopleAhead, lane.EligibleCounters, null,
            Math.Round(lane.Features.EffectiveAvgServiceMinutes, 2), Math.Round(lane.ExpectedArrivals, 2));
    }

    /// <summary>Per-lane working state shared by the two passes.</summary>
    private sealed class LaneWork(ServiceType service, int eligibleCounters)
    {
        public ServiceType Service { get; } = service;
        public int EligibleCounters { get; } = eligibleCounters;
        public WaitUnavailableReason? UnavailableReason { get; set; }
        public WaitTimeFeatures? Features { get; set; }
        public double ExpectedArrivals { get; set; }
        public Branch? Branch { get; set; }
        public (double Minutes, PredictionSource Source)? Estimate { get; set; }
    }
}

public enum WaitEstimateSource
{
    Ml,
    CounterSimulation,
    Formula,
}

public enum WaitUnavailableReason
{
    BranchClosed,
    NoActiveCounter,
    EstimateFailed,
}

/// <summary>What-if wait estimates for one branch.</summary>
public sealed record BranchWaitEstimateDto(
    Guid BranchId,
    bool IsOpen,
    IReadOnlyList<ServiceWaitEstimateDto> Services);

/// <summary>
/// What-if wait for one service. <c>EstimatedWaitMinutes</c>, <c>Source</c> and <c>PeopleAhead</c> are null
/// when <c>UnavailableReason</c> is set. <c>ActiveCounters</c> = Active counters serving this service.
/// <c>AvgServiceMinutes</c> and <c>ExpectedArrivalsNext30Min</c> let the app project the wait to the customer's arrival time.
/// </summary>
public sealed record ServiceWaitEstimateDto(
    Guid ServiceTypeId,
    string ServiceName,
    double? EstimatedWaitMinutes,
    string? Source,
    int? PeopleAhead,
    int ActiveCounters,
    string? UnavailableReason,
    double? AvgServiceMinutes = null,
    double? ExpectedArrivalsNext30Min = null);
