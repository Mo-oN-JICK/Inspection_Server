using InspectionServer.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InspectionServer.Controllers;

[ApiController]
[Route("api/v1/dashboard")]
public sealed class DashboardController(InspectionDbContext db) : ControllerBase
{
    [HttpGet("overview")]
    public async Task<ActionResult> Overview([FromQuery] int hours = 24)
    {
        hours = Math.Clamp(hours, 1, 168);
        var since = DateTimeOffset.UtcNow.AddHours(-hours);

        var hourlyCount = await db.HourlyReports.CountAsync(x => x.ReceivedAt >= since);
        var modelChangeCount = await db.ModelChangeReports.CountAsync(x => x.ReceivedAt >= since);
        var snapshotCount = await db.MachineSnapshots.CountAsync(x => x.ReceivedAt >= since);
        var unregisteredCount = await db.HourlyReports.CountAsync(x => x.ReceivedAt >= since && !x.IsRegistered);

        var hourly = await db.HourlyReports.AsNoTracking()
            .Where(x => x.ReceivedAt >= since)
            .OrderByDescending(x => x.ReceivedAt)
            .Take(20)
            .Select(x => new DashboardEvent("hourly", x.MachineId, x.IsRegistered, x.ReceivedAt, null, x.ClassCountJson, x.ClusterJson))
            .ToListAsync();
        var changes = await db.ModelChangeReports.AsNoTracking()
            .Where(x => x.ReceivedAt >= since)
            .OrderByDescending(x => x.ReceivedAt)
            .Take(20)
            .Select(x => new DashboardEvent("model_change", x.MachineId, x.IsRegistered, x.ReceivedAt, x.Model, x.ClassCountJson, x.ClusterJson))
            .ToListAsync();
        var snapshots = await db.MachineSnapshots.AsNoTracking()
            .Where(x => x.ReceivedAt >= since)
            .OrderByDescending(x => x.ReceivedAt)
            .Take(20)
            .Select(x => new DashboardEvent("snapshot", x.MachineId, x.IsRegistered, x.ReceivedAt, null, x.ClassCountJson, x.ClusterJson))
            .ToListAsync();

        return Ok(new
        {
            generated_at = DateTimeOffset.UtcNow,
            hours,
            totals = new { hourly_reports = hourlyCount, model_changes = modelChangeCount, snapshots = snapshotCount, unregistered_hourly = unregisteredCount },
            recent_events = hourly.Concat(changes).Concat(snapshots).OrderByDescending(x => x.ReceivedAt).Take(40)
        });
    }

    private sealed record DashboardEvent(string ReportType, string MachineId, bool IsRegistered, DateTimeOffset ReceivedAt, string? Model, string? ClassCount, string? Cluster);
}
