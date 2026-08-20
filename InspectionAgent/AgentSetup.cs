using System.Text.Json;
using System.Text.Json.Nodes;

namespace InspectionAgent;

public static class AgentSetup
{
    public static void Run(string directory)
    {
        var file = Path.Combine(directory, "appsettings.json");
        var root = Load(file);
        Console.WriteLine("InspectionAgent Setup");
        Console.WriteLine("Enter 키를 누르면 대괄호 안의 기존 값을 유지합니다.");

        root["server_url"] = Read("Server URL", Value(root, "server_url", "http://10.233.117.10:18080"));
        root["machine_id"] = Read("Machine ID", Value(root, "machine_id", "LINE01_FASTEN"));
        root["machine_ip"] = Read("Machine IP", Value(root, "machine_ip", "10.233.117.119"));
        root["api_key"] = ReadSecret("API key", Value(root, "api_key", ""));
        root["data_directory"] = Read("Data directory", Value(root, "data_directory", @"C:\ProgramData\InspectionAgent"));
        root["hourly_jitter_max_minutes"] = ReadInt("Hourly jitter minutes", Value(root, "hourly_jitter_max_minutes", "10"));
        Save(file, root);
        Console.WriteLine($"Saved: {file}");
        Console.WriteLine("Run Check-InspectionAgent.cmd to verify the Server connection.");
    }

    public static async Task CheckAsync(string directory)
    {
        var root = Load(Path.Combine(directory, "appsettings.json"));
        var serverUrl = Value(root, "server_url", "").TrimEnd('/');
        if (string.IsNullOrWhiteSpace(serverUrl))
            throw new InvalidOperationException("server_url is missing. Run setup first.");

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var response = await client.GetAsync($"{serverUrl}/healthz");
            response.EnsureSuccessStatusCode();
            Console.WriteLine("PASS: InspectionServer health check succeeded.");
        }
        catch (TaskCanceledException)
        {
            Console.Error.WriteLine($"FAIL: Server did not respond within 5 seconds: {serverUrl}/healthz");
            Console.Error.WriteLine("Confirm InspectionServer.exe is running, the Server URL is correct, and TCP 18080 is allowed by the Server firewall.");
            Environment.ExitCode = 1;
        }
        catch (HttpRequestException ex)
        {
            Console.Error.WriteLine($"FAIL: Could not reach {serverUrl}/healthz. {ex.Message}");
            Console.Error.WriteLine("Confirm InspectionServer.exe is running, the Server URL is correct, and TCP 18080 is allowed by the Server firewall.");
            Environment.ExitCode = 1;
        }
    }

    public static void Show(string directory)
    {
        var root = Load(Path.Combine(directory, "appsettings.json"));
        Console.WriteLine("InspectionAgent configuration");
        Console.WriteLine($"Server URL: {Value(root, "server_url", "")}");
        Console.WriteLine($"Machine ID: {Value(root, "machine_id", "")}");
        Console.WriteLine($"Machine IP: {Value(root, "machine_ip", "")}");
        Console.WriteLine($"Data directory: {Value(root, "data_directory", "")}");
        Console.WriteLine($"API key: {Mask(Value(root, "api_key", ""))}");
    }

    private static JsonObject Load(string file) => File.Exists(file)
        ? JsonNode.Parse(File.ReadAllText(file))?.AsObject() ?? new JsonObject()
        : new JsonObject();

    private static void Save(string file, JsonObject root) => File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    private static string Value(JsonObject root, string key, string fallback) => root[key]?.ToString() ?? fallback;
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
    private static int ReadInt(string label, string current)
    {
        while (true)
        {
            var value = Read(label, current);
            if (int.TryParse(value, out var parsed) && parsed >= 0)
                return parsed;
            Console.WriteLine("0 이상의 정수를 입력하세요.");
        }
    }
    private static string Mask(string value) => value.Length < 8 ? "********" : $"{value[..4]}...{value[^4..]}";
}
