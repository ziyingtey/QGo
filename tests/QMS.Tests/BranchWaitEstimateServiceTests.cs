using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QMS.Api.Services;
using QMS.Application.Waiting;
using QMS.Domain.Entities;
using QMS.Domain.Enums;
using QMS.Domain.Time;
using QMS.Infrastructure.Persistence;

namespace QMS.Tests;

/// <summary>
/// What-if wait estimates for the branch recommendation (UC-30). Uses the EF in-memory provider because the
/// feature builder / counter simulation use DateTimeOffset arithmetic that SQLite cannot translate.
/// Seeded branches have no weekly hours, so they count as open unless OpeningStatus is Closed.
/// </summary>
public class BranchWaitEstimateServiceTests : IDisposable
{
    private readonly QmsDbContext _db;
    private readonly IBranchClock _clock = new BranchClock(TimeProvider.System);

    private readonly ServiceProvider _provider;

    public BranchWaitEstimateServiceTests()
    {
        var dbName = $"wait-estimates-{Guid.NewGuid()}";
        // The service builds features in its own scopes, so they must reach the same in-memory database.
        _provider = new ServiceCollection()
            .AddDbContext<QmsDbContext>(o => o.UseInMemoryDatabase(dbName))
            .AddScoped<WaitTimeFeatureBuilder>()
            .BuildServiceProvider();
        _db = _provider.GetRequiredService<QmsDbContext>();
    }

    public void Dispose()
    {
        _db.Dispose();
        _provider.Dispose();
    }

    [Fact]
    public async Task MlAnswer_IsUsedWithPeopleAheadAndCounters()
    {
        var (branch, service) = SeedOpenLane(waitingTickets: 2);
        var estimator = new FakeEstimator((7.5, PredictionSource.Ml));

        var result = await CreateService(estimator).EstimateAsync([branch.Id]);

        var lane = Assert.Single(Assert.Single(result).Services);
        Assert.Equal(service.Id, lane.ServiceTypeId);
        Assert.Equal(7.5, lane.EstimatedWaitMinutes);
        Assert.Equal("Ml", lane.Source);
        Assert.Equal(2, lane.PeopleAhead);
        Assert.Equal(1, lane.ActiveCounters);
        Assert.Null(lane.UnavailableReason);
    }

    [Fact]
    public async Task SidecarDown_FallsBackToCounterSimulation()
    {
        var (branch, _) = SeedOpenLane(waitingTickets: 2);
        var ml = new MlHttpWaitTimeEstimator(
            new FailingHttpClientFactory(),
            new FormulaWaitTimeEstimator(),
            Options.Create(new MlWaitOptions { Enabled = true }),
            NullLogger<MlHttpWaitTimeEstimator>.Instance);

        var result = await CreateService(ml).EstimateAsync([branch.Id]);

        var lane = Assert.Single(Assert.Single(result).Services);
        // One idle counter, two tickets ahead at the 10-minute default (no service logs yet): 10 + 10.
        Assert.Equal("CounterSimulation", lane.Source);
        Assert.Equal(20, lane.EstimatedWaitMinutes);
    }

    [Fact]
    public void ResolveWait_NoMlAndNoSimulation_UsesFormula()
    {
        var features = new WaitTimeFeatures
        {
            PeopleAhead = 3,
            NowServing = 1,
            ServiceEligibleActiveCounters = 2,
            DefaultAvgServiceMinutes = 10,
            CounterSimEtaMinutes = null,
        };

        var (minutes, source) = BranchWaitEstimateService.ResolveWait((20, PredictionSource.FormulaFallback), features);

        // (3 + 1) * 10 / 2 = 20
        Assert.Equal(20, minutes);
        Assert.Equal(WaitEstimateSource.Formula, source);
    }

    [Fact]
    public void ResolveWait_InvalidMlOutput_UsesFormula()
    {
        var features = new WaitTimeFeatures
        {
            PeopleAhead = 2,
            NowServing = 0,
            ServiceEligibleActiveCounters = 1,
            DefaultAvgServiceMinutes = 5,
            CounterSimEtaMinutes = 4,
        };

        var (minutes, source) = BranchWaitEstimateService.ResolveWait((double.NaN, PredictionSource.Ml), features);

        Assert.Equal(10, minutes);
        Assert.Equal(WaitEstimateSource.Formula, source);
    }

    [Fact]
    public async Task NoActiveCounter_ReturnsNullWaitWithReason_AndSkipsEstimator()
    {
        var branch = SeedBranch();
        SeedService(branch, "DEP", "Deposit");
        var estimator = new FakeEstimator((5, PredictionSource.Ml));

        var result = await CreateService(estimator).EstimateAsync([branch.Id]);

        var lane = Assert.Single(Assert.Single(result).Services);
        Assert.Null(lane.EstimatedWaitMinutes);
        Assert.Null(lane.Source);
        Assert.Equal(0, lane.ActiveCounters);
        Assert.Equal("NoActiveCounter", lane.UnavailableReason);
        Assert.Equal(0, estimator.Calls);
    }

    [Fact]
    public async Task ClosedBranch_ReturnsNullWaitWithReason()
    {
        var (branch, _) = SeedOpenLane(waitingTickets: 1);
        branch.OpeningStatus = BranchOpeningStatus.Closed;
        _db.SaveChanges();
        var estimator = new FakeEstimator((5, PredictionSource.Ml));

        var result = await CreateService(estimator).EstimateAsync([branch.Id]);

        var dto = Assert.Single(result);
        Assert.False(dto.IsOpen);
        Assert.Equal("BranchClosed", Assert.Single(dto.Services).UnavailableReason);
        Assert.Equal(0, estimator.Calls);
    }

    [Fact]
    public async Task Estimate_WritesNothing()
    {
        var (branch, _) = SeedOpenLane(waitingTickets: 3);
        _db.ChangeTracker.Clear();
        var entriesBefore = await _db.QueueEntries.CountAsync();

        await CreateService(new FakeEstimator((12, PredictionSource.Ml))).EstimateAsync([branch.Id]);

        Assert.DoesNotContain(_db.ChangeTracker.Entries(), e => e.State != EntityState.Unchanged);
        Assert.Equal(entriesBefore, await _db.QueueEntries.CountAsync());
        Assert.Equal(0, await _db.MlTrainingObservations.CountAsync());
        Assert.Equal(0, await _db.WaitPredictions.CountAsync());
    }

    [Fact]
    public async Task ServiceFilter_ReturnsOnlyRequestedServices()
    {
        var (branch, service) = SeedOpenLane(waitingTickets: 0);
        SeedService(branch, "WDR", "Withdrawal");

        var result = await CreateService(new FakeEstimator((1, PredictionSource.Ml)))
            .EstimateAsync([branch.Id], [service.Id]);

        Assert.Equal(service.Id, Assert.Single(Assert.Single(result).Services).ServiceTypeId);
    }

    [Fact]
    public async Task TooManyBranches_Throws()
    {
        var ids = Enumerable.Range(0, BranchWaitEstimateService.MaxBranchesPerRequest + 1)
            .Select(_ => Guid.NewGuid()).ToList();

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(new FakeEstimator((1, PredictionSource.Ml))).EstimateAsync(ids));
    }

    // ── helpers ──

    private BranchWaitEstimateService CreateService(IWaitTimeEstimator estimator) =>
        new(_db, estimator, _clock, _provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<BranchWaitEstimateService>.Instance);

    private (Branch Branch, ServiceType Service) SeedOpenLane(int waitingTickets)
    {
        var branch = SeedBranch();
        var service = SeedService(branch, "TST", "Test Service");

        var counter = new Counter { Id = Guid.NewGuid(), BranchId = branch.Id, Number = 1, Mode = CounterMode.Active };
        counter.AllowedServices.Add(new CounterAllowedService { CounterId = counter.Id, ServiceTypeId = service.Id });
        _db.Counters.Add(counter);

        var now = _clock.UtcNow;
        for (var i = 0; i < waitingTickets; i++)
        {
            _db.QueueEntries.Add(new QueueEntry
            {
                Id = Guid.NewGuid(),
                BranchId = branch.Id,
                ServiceTypeId = service.Id,
                TicketNumber = $"T{i + 1:000}",
                EntryType = QueueEntryType.WalkIn,
                State = QueueEntryState.Waiting,
                CheckedIn = true,
                ServiceDay = MalaysiaTime.LocalDate(now),
                CreatedAt = now.AddMinutes(-10 + i),
                QueueEligibleAt = now.AddMinutes(-10 + i),
            });
        }
        _db.SaveChanges();
        return (branch, service);
    }

    private Branch SeedBranch()
    {
        var branch = new Branch { Id = Guid.NewGuid(), BranchCode = 1, Name = "Test Branch", ServiceZoneOffsetMinutes = 480 };
        _db.Branches.Add(branch);
        _db.SaveChanges();
        return branch;
    }

    private ServiceType SeedService(Branch branch, string code, string name)
    {
        var service = new ServiceType
        {
            Id = Guid.NewGuid(),
            BranchId = branch.Id,
            Code = code,
            Name = name,
            DefaultAvgServiceMinutes = 10,
        };
        _db.ServiceTypes.Add(service);
        _db.SaveChanges();
        return service;
    }
}

/// <summary>Returns a fixed estimate and counts calls (thread-safe: calls run in parallel).</summary>
file sealed class FakeEstimator((double Minutes, PredictionSource Source) result) : IWaitTimeEstimator
{
    private int _calls;
    public int Calls => _calls;

    public (double Minutes, PredictionSource Source) Estimate(WaitTimeFeatures features)
    {
        Interlocked.Increment(ref _calls);
        return result;
    }
}

/// <summary>HTTP client whose every request fails, simulating a down ML sidecar.</summary>
file sealed class FailingHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name) =>
        new(new FailingHandler()) { BaseAddress = new Uri("http://127.0.0.1:5099/") };

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("sidecar down", null, HttpStatusCode.ServiceUnavailable);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("sidecar down", null, HttpStatusCode.ServiceUnavailable);
    }
}

