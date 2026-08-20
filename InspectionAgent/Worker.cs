using System.Security.Cryptography;
using System.Text;
using InspectionAgent.Data;
using InspectionAgent.Models;
using InspectionAgent.Services;

namespace InspectionAgent;

public sealed class Worker(
    SqliteQueue queue,
    IInspectionDataGenerator generator,
    ServerClient server,
    AgentOptions options,
    ILogger<Worker> logger) : BackgroundService
{
    private DateTimeOffset _lastPrune = DateTimeOffset.MinValue;
    private DateTimeOffset _nextPollAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await queue.InitializeAsync(stoppingToken);
        var removed = await queue.PruneExpiredAsync(stoppingToken);
        if (removed > 0)
            logger.LogWarning("Removed {Count} expired queue items.", removed);

        await DrainQueueAsync(stoppingToken); // Always retry existing outbox data before generating new data.

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await QueueDueHourlyReportsAsync(stoppingToken);
                if (DateTimeOffset.UtcNow >= _nextPollAt)
                {
                    _nextPollAt = DateTimeOffset.UtcNow.AddSeconds(options.PollIntervalSeconds);
                    await PollAgentRequestsAsync(stoppingToken);
                }
                await DrainQueueAsync(stoppingToken);

                if (DateTimeOffset.UtcNow - _lastPrune > TimeSpan.FromHours(1))
                {
                    _lastPrune = DateTimeOffset.UtcNow;
                    removed = await queue.PruneExpiredAsync(stoppingToken);
                    if (removed > 0)
                        logger.LogWarning("Removed {Count} expired queue items.", removed);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Agent loop failed; retrying on the next cycle.");
            }

            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }

    private async Task QueueDueHourlyReportsAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.Now;
        var thisHour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset);
        for (var i = 0; i < options.HourlyCatchupHours; i++)
        {
            var periodEnd = thisHour.AddHours(-i);
            if (now < periodEnd.AddSeconds(JitterSeconds(periodEnd)))
                continue;

            var periodStart = periodEnd.AddHours(-1);
            var payload = generator.CreateHourly(options, periodStart, periodEnd);
            var key = $"hourly:{options.MachineId}:{periodStart:O}:{periodEnd:O}";
            await queue.EnqueueAsync("hourly", "api/v1/reports/hourly", key, payload, null, cancellationToken);
        }
    }

    private async Task PollAgentRequestsAsync(CancellationToken cancellationToken)
    {
        var requests = await server.PollAsync(options.MachineId, cancellationToken);
        foreach (var request in requests.Where(x => string.Equals(x.RequestType, "model_history", StringComparison.OrdinalIgnoreCase)))
        {
            var payload = generator.CreateModelChange(options, request.Id);
            var key = $"model-history:{options.MachineId}:{request.Id}";
            await queue.EnqueueAsync("model_change", "api/v1/reports/model-changes", key, payload, request.Id, cancellationToken);
        }
    }

    private async Task DrainQueueAsync(CancellationToken cancellationToken)
    {
        foreach (var item in await queue.GetReadyAsync(10, cancellationToken))
        {
            var result = await server.SendAsync(item, cancellationToken);
            if (!result.Saved)
            {
                await RetryLaterAsync(item, result.Error, cancellationToken);
                continue;
            }

            if (item.AgentRequestId is not null && !await server.AcknowledgeAsync(item.AgentRequestId.Value, options.MachineId, cancellationToken))
            {
                await RetryLaterAsync(item, "Agent request acknowledgement failed.", cancellationToken);
                continue;
            }

            await queue.MarkSentAsync(item.Id, cancellationToken);
            logger.LogInformation("Sent {Kind} {Id} ({Status}).", item.Kind, item.Id, result.Status);

            if (result.Status == "unregistered" && item.Kind != "snapshot")
            {
                var snapshot = generator.CreateSnapshot(options);
                await queue.EnqueueAsync("snapshot", "api/v1/reports/snapshots", $"snapshot:{item.Id}", snapshot, null, cancellationToken);
            }
        }
    }

    private async Task RetryLaterAsync(OutboxItem item, string? error, CancellationToken cancellationToken)
    {
        var attempts = item.AttemptCount + 1;
        var seconds = Math.Min(5 * Math.Pow(2, Math.Min(attempts, 12)), options.MaxBackoffMinutes * 60);
        var delay = TimeSpan.FromSeconds(seconds * (1 + Random.Shared.NextDouble() * 0.2));
        await queue.RegisterFailureAsync(item.Id, attempts, DateTimeOffset.UtcNow.Add(delay), error, cancellationToken);
        logger.LogWarning("Deferred {Kind} {Id} for {Delay}. {Error}", item.Kind, item.Id, delay, error);
    }

    private int JitterSeconds(DateTimeOffset periodEnd)
    {
        if (options.HourlyJitterMaxMinutes <= 0)
            return 0;

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{options.MachineId}:{periodEnd:O}"));
        return BitConverter.ToUInt16(bytes, 0) % (options.HourlyJitterMaxMinutes * 60 + 1);
    }
}
