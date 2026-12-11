using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QMS.Api.Dtos;
using QMS.Api.Services;
using QMS.Domain.Entities;
using QMS.Domain.Enums;
using QMS.Domain.Time;
using QMS.Infrastructure.Persistence;

namespace QMS.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class BranchesController(QmsDbContext db, QmsQueueService queue, IBranchClock clock) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BranchDto>>> List(CancellationToken cancellationToken)
    {
        var list = await db.Branches.AsNoTracking()
            .Include(b => b.OperatingHoursSchedule)
            .Include(b => b.Services)
            .OrderBy(b => b.BranchCode)
            .ToListAsync(cancellationToken);
        return Ok(list.Select(MapBranchDto).ToList());
    }

    [AllowAnonymous]
    [HttpGet("{branchId:guid}/nearby")]
    public async Task<ActionResult<BranchDto>> Nearby(Guid branchId, [FromQuery] double lat, [FromQuery] double lng, CancellationToken cancellationToken)
    {
        return await Get(branchId, cancellationToken);
    }

    [AllowAnonymous]
    [HttpGet("{branchId:guid}")]
    public async Task<ActionResult<BranchDto>> Get(Guid branchId, CancellationToken cancellationToken)
    {
        var b = await db.Branches.AsNoTracking()
            .Include(x => x.OperatingHoursSchedule)
            .Include(x => x.Services)
            .Where(x => x.Id == branchId)
            .FirstOrDefaultAsync(cancellationToken);

        return b is null ? NotFound() : Ok(MapBranchDto(b));
    }

    /// <summary>Public lane metrics for the customer app (crowd, ETA, waiting count).</summary>
    [AllowAnonymous]
    [HttpGet("{branchId:guid}/services/{serviceTypeId:guid}/summary")]
    public async Task<ActionResult<ServiceLaneSummaryDto>> ServiceSummary(
        Guid branchId,
        Guid serviceTypeId,
        CancellationToken cancellationToken)
    {
        try
        {
            var s = await queue.GetServiceLaneSummaryAsync(branchId, serviceTypeId, cancellationToken);
            return Ok(s);
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// What-if wait estimates for the customer branch recommendation: per branch and service, the predicted
    /// wait for a walk-in joining now (ML → CounterSimulation → Formula). Read-only; creates no tickets.
    /// Example: GET /api/branches/wait-estimates?branchIds=id1,id2&amp;serviceTypeIds=svc1,svc2
    /// </summary>
    [AllowAnonymous]
    [HttpGet("wait-estimates")]
    public async Task<ActionResult<IReadOnlyList<BranchWaitEstimateDto>>> WaitEstimates(
        [FromQuery] string? branchIds,
        [FromQuery] string? serviceTypeIds,
        [FromServices] BranchWaitEstimateService estimates,
        CancellationToken cancellationToken)
    {
        if (!TryParseGuidList(branchIds, out var branchIdList) || branchIdList.Count == 0)
            return BadRequest(new { message = "branchIds must be a comma-separated list of branch ids." });
        if (!TryParseGuidList(serviceTypeIds, out var serviceIdList))
            return BadRequest(new { message = "serviceTypeIds must be a comma-separated list of service ids." });

        try
        {
            return Ok(await estimates.EstimateAsync(branchIdList, serviceIdList, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private static bool TryParseGuidList(string? csv, out List<Guid> ids)
    {
        ids = new List<Guid>();
        if (string.IsNullOrWhiteSpace(csv)) return true;
        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Guid.TryParse(part, out var id)) return false;
            ids.Add(id);
        }
        return true;
    }

    /// <summary>
    /// Current branch walk-in QR (staff/manager, for the branch display). The URL opens the public staff-web page
    /// <c>/walk-in?branch=..&amp;t=..</c>; <c>t</c> is a daily HMAC token that rotates at branch-local midnight.
    /// </summary>
    [Authorize(Policy = "Staff")]
    [HttpGet("{branchId:guid}/walk-in-link")]
    public async Task<ActionResult<WalkInLinkDto>> WalkInLink(
        Guid branchId,
        [FromServices] WalkInTokenService walkInTokens,
        [FromServices] Microsoft.Extensions.Options.IOptions<WalkInOptions> walkInOptions,
        CancellationToken cancellationToken)
    {
        var branchExists = await db.Branches.AsNoTracking().AnyAsync(b => b.Id == branchId, cancellationToken);
        if (!branchExists) return NotFound();
        if (!walkInTokens.IsConfigured)
            return Problem("Walk-in QR is not configured (WalkIn:TokenSecret).", statusCode: StatusCodes.Status503ServiceUnavailable);

        var today = clock.LocalToday;
        var token = walkInTokens.Compute(branchId, today);
        var validUntil = MalaysiaTime.DayEnd(today);

        var configured = walkInOptions.Value.PublicWebBaseUrl?.Trim().TrimEnd('/');
        var origin = string.IsNullOrEmpty(configured) ? $"{Request.Scheme}://{Request.Host.Value}" : configured;
        var qrUrl = $"{origin}/walk-in?branch={branchId}&t={token}";
        return Ok(new WalkInLinkDto(branchId, qrUrl, token, today.ToString("yyyy-MM-dd"),
            validUntil.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static BranchDto MapBranchDto(Branch b)
    {
        var weekly = b.OperatingHoursSchedule
            .OrderBy(h => DayOfWeekSortKey(h.DayOfWeek))
            .Select(h => new BranchOperatingHourRow(
                h.DayOfWeek,
                h.IsClosed,
                h.IsClosed ? null : (int?)h.OpenTime!.Value.TotalMinutes,
                h.IsClosed ? null : (int?)h.CloseTime!.Value.TotalMinutes))
            .ToList();
        return new BranchDto(
            b.Id,
            b.BranchCode,
            b.Name,
            b.Address,
            b.State,
            b.Latitude,
            b.Longitude,
            b.SlotDurationMinutes,
            b.GeofenceMeters,
            b.ServiceZoneOffsetMinutes,
            b.OperatingHours,
            b.OpeningStatus == BranchOpeningStatus.Open ? "Open" : "Closed",
            b.ImageUrl,
            weekly,
            b.Services.Select(s => new ServiceDto(s.Id, s.Code, s.Name, s.DefaultAvgServiceMinutes)).ToList());
    }

    private static int DayOfWeekSortKey(string dayOfWeek) =>
        dayOfWeek switch
        {
            "Monday" => 0,
            "Tuesday" => 1,
            "Wednesday" => 2,
            "Thursday" => 3,
            "Friday" => 4,
            "Saturday" => 5,
            "Sunday" => 6,
            _ => 99,
        };
}

public sealed record ServiceDto(Guid Id, string Code, string Name, int DefaultAvgServiceMinutes);
public sealed record BranchDto(
    Guid Id,
    int BranchCode,
    string Name,
    string Address,
    string State,
    double Latitude,
    double Longitude,
    int SlotDurationMinutes,
    int GeofenceMeters,
    int ServiceZoneOffsetMinutes,
    string? OperatingHours,
    string OpeningStatus,
    string? ImageUrl,
    IReadOnlyList<BranchOperatingHourRow> WeeklyOperatingHours,
    IReadOnlyList<ServiceDto> Services);

public sealed record WalkInLinkDto(
    Guid BranchId,
    string QrUrl,
    string Token,
    string BranchLocalDate,
    string ValidUntil);
