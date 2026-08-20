using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace InspectionServer.Models;

public abstract class ReportRequest
{
    [Required, MaxLength(100), RegularExpression("^[^_\\s]+_[^_\\s]+$")]
    public string MachineId { get; init; } = null!;
    public JsonElement? ClassCount { get; init; }
    public JsonElement? Cluster { get; init; }
}

public sealed class HourlyReportRequest : ReportRequest
{
    public DateTimeOffset PeriodStart { get; init; }
    public DateTimeOffset PeriodEnd { get; init; }
}

public sealed class ModelChangeReportRequest : ReportRequest
{
    public DateTimeOffset ChangeTime { get; init; }
    [Required, MaxLength(200)] public string Model { get; init; } = null!;
}

public sealed class MachineSnapshotRequest : ReportRequest
{
    public DateTimeOffset SnapshotTime { get; init; }
}

public sealed class CreateAgentRequest
{
    [Required, MaxLength(100), RegularExpression("^[^_\\s]+_[^_\\s]+$")]
    public string MachineId { get; init; } = null!;
    [Required, MaxLength(100)] public string RequestType { get; init; } = null!;
    public JsonElement? Payload { get; init; }
}

public sealed class AcknowledgeAgentRequest
{
    [Required, MaxLength(100), RegularExpression("^[^_\\s]+_[^_\\s]+$")]
    public string MachineId { get; init; } = null!;
}

public sealed record IngestResponse(string Status, bool Saved, Guid? ReceivedId = null, string? Message = null);
public sealed record AgentRequestResponse(Guid Id, string RequestType, JsonElement? Payload, DateTimeOffset CreatedAt);
