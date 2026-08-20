using System.Data.Common;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

namespace InspectionServer;

public static class ServerSetup
{
    public static void Run(string directory)
    {
        var file = Path.Combine(directory, "appsettings.json");
        var root = Load(file);
        var connection = new DbConnectionStringBuilder { ConnectionString = root["ConnectionStrings"]?["InspectionDb"]?.GetValue<string>() ?? "" };
        Console.WriteLine("InspectionServer Setup");
        Console.WriteLine("Enter 키를 누르면 대괄호 안의 기존 값을 유지합니다.");

        var host = Read("PostgreSQL host", Get(connection, "Host", "localhost"));
        var port = Read("PostgreSQL port", Get(connection, "Port", "5432"));
        var database = Read("Database", Get(connection, "Database", "inspection_server"));
        var username = Read("PostgreSQL user", Get(connection, "Username", "postgres"));
        var password = ReadSecret("PostgreSQL password", Get(connection, "Password", ""));
        var originalApiKey = root["Security"]?["ApiKey"]?.GetValue<string>();
        var suggestedApiKey = ExistingOrNew(originalApiKey, 32);
        var apiKey = ReadSecret("API key", suggestedApiKey);
        var url = Read("Server URL", root["Server"]?["Url"]?.GetValue<string>() ?? "http://0.0.0.0:18080");

        var updatedConnection = new DbConnectionStringBuilder
        {
            ["Host"] = host,
            ["Port"] = port,
            ["Database"] = database,
            ["Username"] = username,
            ["Password"] = password
        };
        root["ConnectionStrings"] = new JsonObject { ["InspectionDb"] = updatedConnection.ConnectionString };
        root["Security"] = new JsonObject { ["ApiKey"] = apiKey };
        root["Server"] = new JsonObject { ["Url"] = url };
        Save(file, root);
        Console.WriteLine($"Saved: {file}");
        if (string.IsNullOrWhiteSpace(originalApiKey) || originalApiKey.StartsWith("change-this", StringComparison.Ordinal))
            Console.WriteLine($"Generated API key: {apiKey}");
        Console.WriteLine("Run Check-InspectionServer.cmd to verify PostgreSQL access.");
    }

    public static async Task CheckAsync(string directory)
    {
        var root = Load(Path.Combine(directory, "appsettings.json"));
        var connectionString = root["ConnectionStrings"]?["InspectionDb"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:InspectionDb is missing. Run setup first.");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync();
        Console.WriteLine("PASS: PostgreSQL connection succeeded.");
    }

    public static void Show(string directory)
    {
        var root = Load(Path.Combine(directory, "appsettings.json"));
        Console.WriteLine("InspectionServer configuration");
        Console.WriteLine($"Server URL: {root["Server"]?["Url"]?.GetValue<string>()}");
        Console.WriteLine($"Database: {RedactPassword(root["ConnectionStrings"]?["InspectionDb"]?.GetValue<string>() ?? "")}");
        Console.WriteLine($"API key: {Mask(root["Security"]?["ApiKey"]?.GetValue<string>() ?? "")}");
    }

    private static JsonObject Load(string file) => File.Exists(file)
        ? JsonNode.Parse(File.ReadAllText(file))?.AsObject() ?? new JsonObject()
        : new JsonObject();

    private static void Save(string file, JsonObject root) => File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    private static string Get(DbConnectionStringBuilder values, string key, string fallback) => values.TryGetValue(key, out var value) ? value?.ToString() ?? fallback : fallback;
    private static string Read(string label, string current) { Console.Write($"{label} [{current}]: "); return Console.ReadLine() is { Length: > 0 } value ? value : current; }
    private static string ReadSecret(string label, string current)
    {
        Console.Write($"{label} [{(string.IsNullOrEmpty(current) ? "required" : "keep current")}]: ");
        var value = new List<char>();
        ConsoleKeyInfo key;
        while ((key = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace && value.Count > 0) value.RemoveAt(value.Count - 1);
            else if (!char.IsControl(key.KeyChar)) value.Add(key.KeyChar);
        }
        Console.WriteLine();
        return value.Count == 0 ? current : new string(value.ToArray());
    }
    private static string ExistingOrNew(string? current, int bytes) => string.IsNullOrWhiteSpace(current) || current.StartsWith("change-this", StringComparison.Ordinal) ? Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant() : current;
    private static string Mask(string value) => value.Length < 8 ? "********" : $"{value[..4]}...{value[^4..]}";
    private static string RedactPassword(string connectionString) => System.Text.RegularExpressions.Regex.Replace(connectionString, "Password=[^;]*", "Password=***", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
