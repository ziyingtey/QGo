using Microsoft.EntityFrameworkCore;
using QMS.Domain.Enums;
using QMS.Infrastructure.Persistence;

namespace QMS.Api.Services;

/// <summary>
/// Expected new tickets per service lane over the next 30 minutes: bookings starting in the window that have not
/// checked in (discounted for no-shows) plus the walk-ins that joined in the last 30 minutes (the current rate).
/// Shared by the manager queue alerts and the customer branch recommendation so both forecast the same way.
/// </summary>
public static class LaneArrivals
{
    public const double HorizonMinutes = 30;
    public const double ShowUpRate = 0.85;

    public static async Task<Dictionary<Guid, double>> ExpectedAsync(
        QmsDbContext db, IReadOnlyCollection<Guid> branchIds, DateTimeOffset nowUtc, DateOnly today,
        CancellationToken ct = default)
    {
        var horizon = TimeSpan.FromMinutes(HorizonMinutes);
        var ids = branchIds.ToList();
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => ids.Contains(b.BranchId)
                        && (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
                        && b.SlotStart > nowUtc && b.SlotStart <= nowUtc + horizon)
            .Select(b => b.ServiceTypeId)
            .ToListAsync(ct);
        var walkIns = await db.QueueEntries.AsNoTracking()
            .Where(q => ids.Contains(q.BranchId) && q.EntryType == QueueEntryType.WalkIn
                        && q.ServiceDay == today && q.CreatedAt > nowUtc - horizon)
            .Select(q => q.ServiceTypeId)
            .ToListAsync(ct);

        var expected = new Dictionary<Guid, double>();
        foreach (var id in bookings) expected[id] = expected.GetValueOrDefault(id) + ShowUpRate;
        foreach (var id in walkIns) expected[id] = expected.GetValueOrDefault(id) + 1;
        return expected;
    }
}
