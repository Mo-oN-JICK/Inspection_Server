namespace InspectionServer.Models;

public sealed class Machine
{
    public string MachineId { get; set; } = null!;
    public string? DisplayName { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public abstract class StoredReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string MachineId { get; set; } = null!;
    public bool IsRegistered { get; set; }
    public string? ClassCountJson { get; set; }
    public string? ClusterJson { get; set; }
    public string RawPayloadJson { get; set; } = null!;
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class HourlyReport : StoredReport
{
    public DateTimeOffset PeriodStart { get; set; }
    public DateTimeOffset PeriodEnd { get; set; }
}

public sealed class ModelChangeReport : StoredReport
{
    public DateTimeOffset ChangeTime { get; set; }
    public string Model { get; set; } = null!;
}

public sealed class MachineSnapshot : StoredReport
{
    public DateTimeOffset SnapshotTime { get; set; }
}

public sealed class AgentRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string MachineId { get; set; } = null!;
    public string RequestType { get; set; } = null!;
    public string? PayloadJson { get; set; }
    public string Status { get; set; } = "pending";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastPolledAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
}
