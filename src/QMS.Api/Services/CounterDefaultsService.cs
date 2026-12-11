using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using QMS.Api.Hubs;
using QMS.Domain.Entities;
using QMS.Domain.Enums;
using QMS.Domain.Time;
using QMS.Infrastructure.Persistence;

namespace QMS.Api.Services;

public sealed record CounterDefaultRowDto(
    Guid CounterId,
    int Number,
    Guid? StaffId,
    string? StaffEmail,
    string? StaffName,
    IReadOnlyList<Guid> ServiceTypeIds,
    IReadOnlyList<string> ServiceNames,
    Guid? DedicatedServiceTypeId);

public sealed record CounterDefaultsDto(
    bool AutoApplyEnabled,
    string? LastAppliedDate,
    IReadOnlyList<CounterDefaultRowDto> Counters);

public sealed record ApplyDefaultsSkippedDto(int CounterNumber, string Reason);

public sealed record ApplyDefaultsResultDto(
    IReadOnlyList<int> OpenedCounters,
    IReadOnlyList<ApplyDefaultsSkippedDto> Skipped);

/// <summary>One counter's default as edited by the manager (teller + lanes). No teller and no lanes = no default.</summary>
public sealed record CounterDefaultInput(Guid CounterId, Guid? StaffId, IReadOnlyList<Guid>? ServiceTypeIds);

/// <summary>
/// Manager "default daily schedule": remembers which staff sits at which counter and which lanes it serves, and
/// re-applies that set-up (staff + lanes + open) once per Malaysia day when the branch opens. The nightly
/// after-hours sweep clears staff and closes counters, so without this the manager re-does it every morning.
/// Manual changes always win: auto-apply never runs on a day the manager already arranged counters by hand,
/// and it never touches a counter that is currently calling or serving a ticket.
/// </summary>
public sealed class CounterDefaultsService(QmsDbContext db, IHubContext<QueueHub> hub)
{
    private static DateOnly TodayMalaysia(DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(MalaysiaTime.ToLocal(utcNow).DateTime);

    public async Task<CounterDefaultsDto> GetAsync(Guid branchId, CancellationToken ct = default)
    {
        var counters = await db.Counters.AsNoTracking()
            .Where(c => c.BranchId == branchId)
            .OrderBy(c => c.Number)
            .ToListAsync(ct);

        var defaults = await db.CounterDefaults.AsNoTracking()
            .Include(d => d.Staff)
            .Include(d => d.Services).ThenInclude(s => s.ServiceType)
            .Where(d => d.Counter.BranchId == branchId)
            .ToListAsync(ct);
        var byCounter = defaults.ToDictionary(d => d.CounterId);

        var state = await db.BranchCounterDefaultStates.AsNoTracking()
            .FirstOrDefaultAsync(s => s.BranchId == branchId, ct);

        var rows = counters.Select(c =>
        {
            if (!byCounter.TryGetValue(c.Id, out var d))
                return new CounterDefaultRowDto(c.Id, c.Number, null, null, null, [], [], null);
            var services = d.Services.OrderBy(s => s.ServiceType.Name).ToList();
            return new CounterDefaultRowDto(
                c.Id,
                c.Number,
                d.StaffId,
                d.Staff?.Email,
                d.Staff?.Name,
                services.Select(s => s.ServiceTypeId).ToList(),
                services.Select(s => s.ServiceType.Name).ToList(),
                d.DedicatedServiceTypeId);
        }).ToList();

        return new CounterDefaultsDto(
            state?.AutoApplyEnabled ?? true,
            state?.LastAppliedDate?.ToString("yyyy-MM-dd"),
            rows);
    }

    /// <summary>Save the counters' current staff + lanes as the branch default (replaces the old default).</summary>
    public async Task SaveCurrentAsync(Guid branchId, CancellationToken ct = default)
    {
        var counters = await db.Counters
            .Include(c => c.AllowedServices)
            .Where(c => c.BranchId == branchId)
            .ToListAsync(ct);
        var existing = await db.CounterDefaults
            .Include(d => d.Services)
            .Where(d => d.Counter.BranchId == branchId)
            .ToListAsync(ct);
        var existingByCounter = existing.ToDictionary(d => d.CounterId);

        foreach (var counter in counters)
        {
            // Temporary lane assignments are one-off overrides, never part of the default.
            var serviceIds = counter.AllowedServices
                .Where(a => !a.IsTemporary)
                .Select(a => a.ServiceTypeId)
                .Distinct()
                .ToList();

            existingByCounter.TryGetValue(counter.Id, out var def);

            if (serviceIds.Count == 0 && counter.StaffId is null)
            {
                if (def is not null) db.CounterDefaults.Remove(def);
                continue;
            }

            if (def is null)
            {
                def = new CounterDefault { CounterId = counter.Id };
                db.CounterDefaults.Add(def);
            }

            def.StaffId = counter.StaffId;
            def.DedicatedServiceTypeId =
                counter.CurrentServiceTypeId is { } dedicated && serviceIds.Contains(dedicated) ? dedicated : null;

            // Diff instead of Clear()+Add so unchanged (CounterId, ServiceTypeId) keys are not re-inserted.
            foreach (var stale in def.Services.Where(s => !serviceIds.Contains(s.ServiceTypeId)).ToList())
                def.Services.Remove(stale);
            foreach (var missing in serviceIds.Where(sid => def.Services.All(s => s.ServiceTypeId != sid)).ToList())
                def.Services.Add(new CounterDefaultService { CounterId = counter.Id, ServiceTypeId = missing });
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Replace the default for the given counters with what the manager edited. Only the saved default changes:
    /// today's live counters are not touched. Counters missing from <paramref name="items"/> keep their default.
    /// </summary>
    public async Task SaveDefaultsAsync(Guid branchId, IReadOnlyList<CounterDefaultInput> items, CancellationToken ct = default)
    {
        if (items.Select(i => i.CounterId).Distinct().Count() != items.Count)
            throw new InvalidOperationException("The same counter was sent twice.");

        var counters = await db.Counters.AsNoTracking().Where(c => c.BranchId == branchId).ToListAsync(ct);
        var counterById = counters.ToDictionary(c => c.Id);
        var validServiceIds = (await db.ServiceTypes.AsNoTracking()
                .Where(s => s.BranchId == branchId)
                .Select(s => s.Id)
                .ToListAsync(ct))
            .ToHashSet();
        var staffNameById = (await db.StaffMembers.AsNoTracking()
                .Where(s => s.BranchId == branchId)
                .Select(s => new { s.Id, s.Name })
                .ToListAsync(ct))
            .ToDictionary(s => s.Id, s => s.Name);

        // Validate everything first so a bad row never leaves a half-saved default.
        var tellerAt = new Dictionary<Guid, int>();
        foreach (var item in items)
        {
            if (!counterById.TryGetValue(item.CounterId, out var counter))
                throw new InvalidOperationException("Counter not found for this branch.");

            var serviceIds = (item.ServiceTypeIds ?? []).Distinct().ToList();
            if (serviceIds.Any(id => !validServiceIds.Contains(id)))
                throw new InvalidOperationException($"A service on counter {counter.Number} is not valid for this branch.");

            if (item.StaffId is not { } staffId) continue;
            if (!staffNameById.TryGetValue(staffId, out var staffName))
                throw new InvalidOperationException($"The teller on counter {counter.Number} was not found for this branch.");
            if (serviceIds.Count == 0)
                throw new InvalidOperationException($"Counter {counter.Number} has a teller but no services. Pick at least one service.");
            if (tellerAt.TryGetValue(staffId, out var otherNumber))
                throw new InvalidOperationException(
                    $"{staffName} is set on counter {otherNumber} and counter {counter.Number}. A teller can only sit at one counter.");
            tellerAt[staffId] = counter.Number;
        }

        var existing = await db.CounterDefaults
            .Include(d => d.Services)
            .Where(d => d.Counter.BranchId == branchId)
            .ToListAsync(ct);
        var existingByCounter = existing.ToDictionary(d => d.CounterId);

        foreach (var item in items)
        {
            var serviceIds = (item.ServiceTypeIds ?? []).Distinct().ToList();
            existingByCounter.TryGetValue(item.CounterId, out var def);

            if (serviceIds.Count == 0 && item.StaffId is null)
            {
                if (def is not null) db.CounterDefaults.Remove(def);
                continue;
            }

            if (def is null)
            {
                def = new CounterDefault { CounterId = item.CounterId };
                db.CounterDefaults.Add(def);
            }

            def.StaffId = item.StaffId;
            def.DedicatedServiceTypeId =
                def.DedicatedServiceTypeId is { } dedicated && serviceIds.Contains(dedicated) ? dedicated : null;

            foreach (var stale in def.Services.Where(s => !serviceIds.Contains(s.ServiceTypeId)).ToList())
                def.Services.Remove(stale);
            foreach (var missing in serviceIds.Where(sid => def.Services.All(s => s.ServiceTypeId != sid)).ToList())
                def.Services.Add(new CounterDefaultService { CounterId = item.CounterId, ServiceTypeId = missing });
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task SetAutoApplyAsync(Guid branchId, bool enabled, CancellationToken ct = default)
    {
        var state = await GetOrCreateStateAsync(branchId, ct);
        state.AutoApplyEnabled = enabled;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Apply the saved default now: set lanes, place staff, open counters that have staff. Counters that are
    /// serving a ticket are skipped. Counters whose default staff is unavailable keep their lanes but stay closed.
    /// </summary>
    public async Task<ApplyDefaultsResultDto> ApplyAsync(Guid branchId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        await EnsureBranchOpenAsync(branchId, now, ct);

        var defaults = await db.CounterDefaults
            .Include(d => d.Services)
            .Where(d => d.Counter.BranchId == branchId)
            .ToListAsync(ct);
        var counters = await db.Counters
            .Include(c => c.AllowedServices)
            .Where(c => c.BranchId == branchId)
            .ToListAsync(ct);
        var countersById = counters.ToDictionary(c => c.Id);

        var busyCounterIds = (await db.QueueEntries
                .Where(q => q.BranchId == branchId
                            && q.CounterId != null
                            && (q.State == QueueEntryState.Called || q.State == QueueEntryState.Serving))
                .Select(q => q.CounterId!.Value)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();
        var validServiceIds = (await db.ServiceTypes.AsNoTracking()
                .Where(s => s.BranchId == branchId)
                .Select(s => s.Id)
                .ToListAsync(ct))
            .ToHashSet();
        var staffIds = (await db.StaffMembers.AsNoTracking()
                .Where(s => s.BranchId == branchId)
                .Select(s => s.Id)
                .ToListAsync(ct))
            .ToHashSet();

        var opened = new List<int>();
        var skipped = new List<ApplyDefaultsSkippedDto>();
        var staffPlaced = new HashSet<Guid>();

        foreach (var def in defaults.OrderBy(d => countersById.TryGetValue(d.CounterId, out var c) ? c.Number : int.MaxValue))
        {
            if (!countersById.TryGetValue(def.CounterId, out var counter)) continue;

            if (busyCounterIds.Contains(counter.Id))
            {
                skipped.Add(new(counter.Number, "Serving a ticket right now, left unchanged."));
                continue;
            }

            var wanted = def.Services.Select(s => s.ServiceTypeId).Where(validServiceIds.Contains).Distinct().ToList();
            if (wanted.Count == 0)
            {
                skipped.Add(new(counter.Number, "Default has no valid service lanes."));
                continue;
            }

            // Lanes: replace the counter's set with the default (diff, not Clear()+Add).
            foreach (var stale in counter.AllowedServices.Where(a => !wanted.Contains(a.ServiceTypeId)).ToList())
                counter.AllowedServices.Remove(stale);
            foreach (var missing in wanted.Where(sid => counter.AllowedServices.All(a => a.ServiceTypeId != sid)).ToList())
                counter.AllowedServices.Add(new CounterAllowedService { ServiceTypeId = missing });
            counter.CurrentServiceTypeId =
                def.DedicatedServiceTypeId is { } dedicated && wanted.Contains(dedicated) ? dedicated : null;

            // Staff: only open the counter if someone can actually sit there.
            string? staffNote = null;
            var staffId = def.StaffId;
            if (staffId is null)
            {
                staffNote = "No default staff.";
            }
            else if (!staffIds.Contains(staffId.Value))
            {
                staffNote = "Default staff no longer exists.";
                staffId = null;
            }
            else if (staffPlaced.Contains(staffId.Value))
            {
                staffNote = "Default staff is already placed at another counter.";
                staffId = null;
            }
            else
            {
                var other = counters.FirstOrDefault(c => c.Id != counter.Id && c.StaffId == staffId);
                if (other is not null)
                {
                    if (busyCounterIds.Contains(other.Id))
                    {
                        staffNote = $"Default staff is serving at counter {other.Number}.";
                        staffId = null;
                    }
                    else
                    {
                        other.StaffId = null;
                    }
                }
            }

            if (staffId is { } placed)
            {
                counter.StaffId = placed;
                counter.Mode = CounterMode.Active;
                staffPlaced.Add(placed);
                opened.Add(counter.Number);
            }
            else
            {
                skipped.Add(new(counter.Number, $"{staffNote} Lanes set, counter left closed."));
            }
        }

        var state = await GetOrCreateStateAsync(branchId, ct);
        state.LastAppliedDate = TodayMalaysia(now);

        await db.SaveChangesAsync(ct);
        await NotifyAsync(branchId, ct);
        return new ApplyDefaultsResultDto(opened.OrderBy(n => n).ToList(), skipped);
    }

    /// <summary>
    /// Called every minute by the hosted service. For each branch with a saved default, auto-apply once per day
    /// as soon as the branch is open — unless auto-apply is off, or the manager already arranged counters today.
    /// </summary>
    public async Task<int> RunAutoApplyAsync(ILogger logger, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var today = TodayMalaysia(now);

        var branchIds = await db.CounterDefaults.AsNoTracking()
            .Select(d => d.Counter.BranchId)
            .Distinct()
            .ToListAsync(ct);

        var appliedBranches = 0;
        foreach (var branchId in branchIds)
        {
            var state = await db.BranchCounterDefaultStates.FirstOrDefaultAsync(s => s.BranchId == branchId, ct);
            if (state is { AutoApplyEnabled: false }) continue;
            if (state?.LastAppliedDate == today) continue;
            if (!await IsBranchOpenAsync(branchId, now, ct)) continue;

            // The manager (or a previous run before this feature existed) already set counters up today: leave it.
            var alreadyArranged = await db.Counters.AnyAsync(
                c => c.BranchId == branchId && (c.StaffId != null || c.Mode == CounterMode.Active), ct);
            if (alreadyArranged)
            {
                state ??= await GetOrCreateStateAsync(branchId, ct);
                state.LastAppliedDate = today;
                await db.SaveChangesAsync(ct);
                continue;
            }

            var result = await ApplyAsync(branchId, ct);
            appliedBranches++;
            logger.LogInformation(
                "Auto-applied default counter schedule for branch {BranchId}: opened [{Opened}], skipped {SkippedCount}.",
                branchId,
                string.Join(",", result.OpenedCounters),
                result.Skipped.Count);
        }

        return appliedBranches;
    }

    private async Task<BranchCounterDefaultState> GetOrCreateStateAsync(Guid branchId, CancellationToken ct)
    {
        var state = await db.BranchCounterDefaultStates.FirstOrDefaultAsync(s => s.BranchId == branchId, ct);
        if (state is not null) return state;
        state = new BranchCounterDefaultState { BranchId = branchId };
        db.BranchCounterDefaultStates.Add(state);
        return state;
    }

    private async Task<bool> IsBranchOpenAsync(Guid branchId, DateTimeOffset now, CancellationToken ct)
    {
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct);
        if (branch is null) return false;
        var hours = await db.BranchOperatingHours.AsNoTracking().Where(h => h.BranchId == branchId).ToListAsync(ct);
        var closures = await db.BranchClosures.AsNoTracking()
            .Where(c => c.BranchId == branchId && c.ClosedFrom <= now && c.ClosedTo >= now)
            .ToListAsync(ct);
        return BranchHoursEvaluator.IsBranchOpenNow(branch, hours, now, closures);
    }

    private async Task EnsureBranchOpenAsync(Guid branchId, DateTimeOffset now, CancellationToken ct)
    {
        if (!await IsBranchOpenAsync(branchId, now, ct))
            throw new InvalidOperationException(
                "The branch is closed right now. The default schedule is applied automatically when it opens.");
    }

    private async Task NotifyAsync(Guid branchId, CancellationToken ct)
    {
        await hub.Clients.Group(QueueHub.BranchGroup(branchId)).SendAsync("CountersUpdated", branchId, ct);
        await hub.Clients.Group(QueueHub.BranchGroup(branchId)).SendAsync("QueueUpdated", branchId, ct);
    }
}
