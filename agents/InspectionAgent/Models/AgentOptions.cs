using Microsoft.Extensions.Configuration;

namespace InspectionAgent.Models;

public sealed class AgentOptions
{
    public required string ServerUrl { get; init; }
    public required string MachineId { get; init; }
    public required string MachineIp { get; init; }
    public required string ApiKey { get; init; }
    public required string DataDirectory { get; init; }
    public int HttpTimeoutSeconds { get; init; }
    public int PollIntervalSeconds { get; init; }
    public int HourlyJitterMaxMinutes { get; init; }
    public int HourlyCatchupHours { get; init; }
    public int QueueRetentionDays { get; init; }
    public int MaxBackoffMinutes { get; init; }
    public int LogRetentionDays { get; init; }

    public static AgentOptions Load(IConfiguration config) => new()
    {
        ServerUrl = Required(config, "server_url"),
        MachineId = Required(config, "machine_id"),
        MachineIp = Required(config, "machine_ip"),
        ApiKey = Required(config, "api_key"),
        DataDirectory = config["data_directory"] ?? @"C:\ProgramData\InspectionAgent",
        HttpTimeoutSeconds = Int(config, "http_timeout_seconds", 4, 3, 5),
        PollIntervalSeconds = Int(config, "poll_interval_seconds", 60, 15, 3600),
        HourlyJitterMaxMinutes = Int(config, "hourly_jitter_max_minutes", 10, 0, 10),
        HourlyCatchupHours = Int(config, "hourly_catchup_hours", 24, 1, 168),
        QueueRetentionDays = Int(config, "queue_retention_days", 30, 1, 365),
        MaxBackoffMinutes = Int(config, "max_backoff_minutes", 30, 1, 1440),
        LogRetentionDays = Int(config, "log_retention_days", 14, 1, 365)
    };

    private static string Required(IConfiguration config, string key) => config[key] is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"Missing required appsettings value: {key}");

    private static int Int(IConfiguration config, string key, int fallback, int min, int max) =>
        int.TryParse(config[key], out var value) ? Math.Clamp(value, min, max) : fallback;
}
