using System.Text;
using System.Text.Json;
using InspectionAgent.Models;

namespace InspectionAgent.Services;

public sealed class ServerClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };
    private readonly HttpClient _client;
    private readonly ILogger<ServerClient> _logger;

    public ServerClient(AgentOptions options, ILogger<ServerClient> logger)
    {
        _logger = logger;
        _client = new HttpClient
        {
            BaseAddress = new Uri(options.ServerUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(options.HttpTimeoutSeconds)
        };
        _client.DefaultRequestHeaders.Add("X-API-Key", options.ApiKey);
    }

    public async Task<SendResult> SendAsync(OutboxItem item, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new StringContent(item.Payload, Encoding.UTF8, "application/json");
            using var response = await _client.PostAsync(item.Endpoint, content, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new(false, null, $"HTTP {(int)response.StatusCode}: {body}");

            var result = JsonSerializer.Deserialize<IngestResponse>(body, JsonOptions);
            return result is { Saved: true } && (result.Status == "success" || result.Status == "unregistered")
                ? new(true, result.Status, null)
                : new(false, result?.Status, result?.Message ?? "Server did not confirm persistence.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(false, null, "HTTP timeout.");
        }
        catch (HttpRequestException ex)
        {
            return new(false, null, ex.Message);
        }
    }

    public async Task<IReadOnlyList<AgentRequestItem>> PollAsync(string machineId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _client.GetAsync($"api/v1/agent-requests?machine_id={Uri.EscapeDataString(machineId)}", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Agent request poll returned HTTP {StatusCode}.", (int)response.StatusCode);
                return [];
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<List<AgentRequestItem>>(body, JsonOptions) ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning("Agent request poll failed: {Message}", ex.Message);
            return [];
        }
    }

    public async Task<bool> AcknowledgeAsync(Guid requestId, string machineId, CancellationToken cancellationToken)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new { machine_id = machineId });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await _client.PostAsync($"api/v1/agent-requests/{requestId}/ack", content, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning("Could not acknowledge agent request {RequestId}: {Message}", requestId, ex.Message);
            return false;
        }
    }

    private sealed class IngestResponse
    {
        public string? Status { get; init; }
        public bool Saved { get; init; }
        public string? Message { get; init; }
    }

    public void Dispose() => _client.Dispose();
}
