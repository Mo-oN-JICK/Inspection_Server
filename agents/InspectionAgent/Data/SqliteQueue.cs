using InspectionAgent.Models;
using Microsoft.Data.Sqlite;

namespace InspectionAgent.Data;

public sealed class SqliteQueue(AgentOptions options)
{
    private readonly string _databasePath = Path.Combine(options.DataDirectory, "outbox.db");

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;", cancellationToken);
        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS outbox (
                id TEXT PRIMARY KEY,
                kind TEXT NOT NULL,
                endpoint TEXT NOT NULL,
                dedup_key TEXT NOT NULL UNIQUE,
                payload TEXT NOT NULL,
                agent_request_id TEXT NULL,
                created_at TEXT NOT NULL,
                attempt_count INTEGER NOT NULL DEFAULT 0,
                next_attempt_at TEXT NOT NULL,
                sent_at TEXT NULL,
                last_error TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_outbox_ready ON outbox(sent_at, next_attempt_at);
            """, cancellationToken);
    }

    public async Task EnqueueAsync(string kind, string endpoint, string dedupKey, string payload, Guid? agentRequestId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO outbox (id, kind, endpoint, dedup_key, payload, agent_request_id, created_at, next_attempt_at)
            VALUES ($id, $kind, $endpoint, $dedupKey, $payload, $requestId, $now, $now)
            ON CONFLICT(dedup_key) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$endpoint", endpoint);
        command.Parameters.AddWithValue("$dedupKey", dedupKey);
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$requestId", (object?)agentRequestId?.ToString() ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", now);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OutboxItem>> GetReadyAsync(int limit, CancellationToken cancellationToken)
    {
        var items = new List<OutboxItem>();
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, endpoint, payload, attempt_count, next_attempt_at, agent_request_id
            FROM outbox
            WHERE sent_at IS NULL AND next_attempt_at <= $now
            ORDER BY created_at
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(new OutboxItem(
                Guid.Parse(reader.GetString(0)),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4),
                DateTimeOffset.Parse(reader.GetString(5)),
                reader.IsDBNull(6) ? null : Guid.Parse(reader.GetString(6))));
        }
        return items;
    }

    public Task MarkSentAsync(Guid id, CancellationToken cancellationToken) => UpdateAsync(
        "UPDATE outbox SET sent_at = $now, last_error = NULL WHERE id = $id;",
        id,
        cancellationToken,
        ("$now", DateTimeOffset.UtcNow.ToString("O")));

    public Task RegisterFailureAsync(Guid id, int attempts, DateTimeOffset nextAttemptAt, string? error, CancellationToken cancellationToken) => UpdateAsync(
        "UPDATE outbox SET attempt_count = $attempts, next_attempt_at = $nextAttemptAt, last_error = $error WHERE id = $id;",
        id,
        cancellationToken,
        ("$attempts", attempts),
        ("$nextAttemptAt", nextAttemptAt.ToString("O")),
        ("$error", error is { Length: > 1000 } ? error[..1000] : (object?)error ?? DBNull.Value));

    public async Task<int> PruneExpiredAsync(CancellationToken cancellationToken)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM outbox WHERE created_at < $cutoff;";
        command.Parameters.AddWithValue("$cutoff", DateTimeOffset.UtcNow.AddDays(-options.QueueRetentionDays).ToString("O"));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private SqliteConnection Open() => new($"Data Source={_databasePath};Cache=Shared");

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task UpdateAsync(string sql, Guid id, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var connection = Open();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id.ToString());
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
