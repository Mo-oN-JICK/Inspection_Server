namespace InspectionAgent.Models;

public sealed record OutboxItem(
    Guid Id,
    string Kind,
    string Endpoint,
    string Payload,
    int AttemptCount,
    DateTimeOffset NextAttemptAt,
    Guid? AgentRequestId);

public sealed record AgentRequestItem(Guid Id, string RequestType);
public sealed record SendResult(bool Saved, string? Status, string? Error);
