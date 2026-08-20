using System.Text.Json;
using InspectionServer.Data;
using InspectionServer.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InspectionServer.Controllers;

[ApiController]
[Route("api/v1/reports")]
public sealed class ReportsController(InspectionDbContext db) : ControllerBase
{
    [HttpPost("hourly")]
    public async Task<ActionResult<IngestResponse>> SaveHourly(HourlyReportRequest request)
    {
        var periodStart = request.PeriodStart.ToUniversalTime();
        var periodEnd = request.PeriodEnd.ToUniversalTime();
        if (periodEnd <= periodStart)
            return BadRequest(Error("period_end must be later than period_start."));

        var report = new HourlyReport
        {
            MachineId = request.MachineId,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            ClassCountJson = Json(request.ClassCount),
            ClusterJson = Json(request.Cluster),
            RawPayloadJson = Raw(request)
        };
        return Ok(await SaveAsync(
            () => db.HourlyReports.AsNoTracking().FirstOrDefaultAsync(x => x.MachineId == request.MachineId && x.PeriodStart == periodStart && x.PeriodEnd == periodEnd),
            report));
    }

    [HttpPost("model-changes")]
    public async Task<ActionResult<IngestResponse>> SaveModelChange(ModelChangeReportRequest request)
    {
        var changeTime = request.ChangeTime.ToUniversalTime();
        var report = new ModelChangeReport
        {
            MachineId = request.MachineId,
            ChangeTime = changeTime,
            Model = request.Model,
            ClassCountJson = Json(request.ClassCount),
            ClusterJson = Json(request.Cluster),
            RawPayloadJson = Raw(request)
        };
        return Ok(await SaveAsync(
            () => db.ModelChangeReports.AsNoTracking().FirstOrDefaultAsync(x => x.MachineId == request.MachineId && x.ChangeTime == changeTime && x.Model == request.Model),
            report));
    }

    [HttpPost("snapshots")]
    public async Task<ActionResult<IngestResponse>> SaveSnapshot(MachineSnapshotRequest request)
    {
        var snapshotTime = request.SnapshotTime.ToUniversalTime();
        var report = new MachineSnapshot
        {
            MachineId = request.MachineId,
            SnapshotTime = snapshotTime,
            ClassCountJson = Json(request.ClassCount),
            ClusterJson = Json(request.Cluster),
            RawPayloadJson = Raw(request)
        };
        return Ok(await SaveAsync(
            () => db.MachineSnapshots.AsNoTracking().FirstOrDefaultAsync(x => x.MachineId == request.MachineId && x.SnapshotTime == snapshotTime),
            report));
    }

    private async Task<IngestResponse> SaveAsync<T>(Func<Task<T?>> findExisting, T report) where T : StoredReport
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var existing = await findExisting();
        if (existing is not null)
            return ToIngestResponse(existing);

        report.IsRegistered = await db.Machines.AsNoTracking().AnyAsync(x => x.MachineId == report.MachineId);
        db.Add(report);
        try
        {
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return ToIngestResponse(report);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            existing = await findExisting();
            if (existing is not null)
                return ToIngestResponse(existing);
            throw;
        }
    }

    private static IngestResponse ToIngestResponse(StoredReport report) => new(report.IsRegistered ? "success" : "unregistered", true, report.Id);

    private static IngestResponse Error(string message) => new("error", false, null, message);

    private string Raw<T>(T request) => HttpContext.Items["raw_payload"] as string
        ?? JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

    private static string? Json(JsonElement? value) => value?.GetRawText();
}
