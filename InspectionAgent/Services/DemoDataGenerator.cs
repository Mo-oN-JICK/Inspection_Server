using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using InspectionAgent.Models;

namespace InspectionAgent.Services;

public interface IInspectionDataGenerator
{
    string CreateHourly(AgentOptions options, DateTimeOffset periodStart, DateTimeOffset periodEnd);
    string CreateModelChange(AgentOptions options, Guid requestId);
    string CreateSnapshot(AgentOptions options);
}

public sealed class DemoDataGenerator : IInspectionDataGenerator
{
    public string CreateHourly(AgentOptions options, DateTimeOffset periodStart, DateTimeOffset periodEnd)
    {
        var total = Random.Shared.Next(900, 1201);
        var ng = Random.Shared.Next(0, 11);
        return JsonSerializer.Serialize(new
        {
            machine_id = options.MachineId,
            machine_ip = options.MachineIp,
            period_start = periodStart,
            period_end = periodEnd,
            generated_at = DateTimeOffset.Now,
            class_count = new { ok = total - ng, ng },
            cluster = new { cluster_a = Random.Shared.Next(40, 61), cluster_b = Random.Shared.Next(40, 61) }
        });
    }

    public string CreateModelChange(AgentOptions options, Guid requestId) => JsonSerializer.Serialize(new
    {
        machine_id = options.MachineId,
        machine_ip = options.MachineIp,
        change_time = DateTimeOffset.Now,
        model = $"DEMO-MODEL-{Random.Shared.Next(1, 4):00}",
        request_id = requestId,
        class_count = new { ok = Random.Shared.Next(900, 1200), ng = Random.Shared.Next(0, 10) },
        cluster = new { cluster_a = Random.Shared.Next(40, 61), cluster_b = Random.Shared.Next(40, 61) }
    });

    public string CreateSnapshot(AgentOptions options)
    {
        using var process = Process.GetCurrentProcess();
        return JsonSerializer.Serialize(new
        {
            machine_id = options.MachineId,
            machine_ip = options.MachineIp,
            snapshot_time = DateTimeOffset.Now,
            pc_performance = new
            {
                processor_count = Environment.ProcessorCount,
                process_working_set_mb = Math.Round(process.WorkingSet64 / 1024d / 1024d, 1)
            },
            program_version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown"
        });
    }
}
