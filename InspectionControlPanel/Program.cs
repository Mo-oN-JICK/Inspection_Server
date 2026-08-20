using System.Diagnostics;
using System.Text.Json;

ApplicationConfiguration.Initialize();
Application.Run(new ControlPanelForm());

internal sealed class ControlPanelForm : Form
{
    private readonly string _releaseDirectory;
    private readonly Label _serverLight = Light();
    private readonly Label _agentLight = Light();
    private readonly Label _connectionLight = Light();
    private readonly Label _serverText = StatusText();
    private readonly Label _agentText = StatusText();
    private readonly Label _connectionText = StatusText();
    private readonly TextBox _result = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, Font = new Font("Consolas", 9) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };

    public ControlPanelForm()
    {
        _releaseDirectory = FindReleaseDirectory();
        Text = "Inspection Control Panel";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(720, 480);
        Size = new Size(800, 560);
        BackColor = Color.FromArgb(245, 247, 250);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 4 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(new Label { Text = "Inspection Control Panel", AutoSize = true, Font = new Font(Font.FontFamily, 18, FontStyle.Bold), Margin = new Padding(0, 0, 0, 12) }, 0, 0);
        root.Controls.Add(CreateServerGroup(), 0, 1);
        root.Controls.Add(CreateAgentGroup(), 0, 2);
        root.Controls.Add(_result, 0, 3);
        Controls.Add(root);

        _timer.Tick += async (_, _) => await RefreshStatusAsync();
        Shown += async (_, _) =>
        {
            Log($"Release folder: {_releaseDirectory}");
            await RefreshStatusAsync();
            _timer.Start();
        };
    }

    private GroupBox CreateServerGroup()
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(10) };
        panel.Controls.AddRange([
            _serverLight, _serverText,
            Button("Setup", (_, _) => StartConsole("InspectionServer", "--setup")),
            Button("Check", async (_, _) => await RunCheckAsync("InspectionServer")),
            Button("Start Server", async (_, _) => await StartServerAsync()),
            Button("Open Dashboard", (_, _) => OpenDashboard())
        ]);
        return new GroupBox { Text = "InspectionServer", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { panel } };
    }

    private GroupBox CreateAgentGroup()
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(10) };
        panel.Controls.AddRange([
            _agentLight, _agentText,
            Button("Agent Setup", (_, _) => StartConsole("InspectionAgent", "--setup")),
            Button("Agent Check", async (_, _) => await RunCheckAsync("InspectionAgent")),
            Button("Start Agent", (_, _) => StartConsole("InspectionAgent", "")),
            _connectionLight, _connectionText
        ]);
        return new GroupBox { Text = "InspectionAgent", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { panel } };
    }

    private static Button Button(string text, EventHandler action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(8, 3, 0, 3), Padding = new Padding(8, 3, 8, 3), UseVisualStyleBackColor = true };
        button.Click += action;
        return button;
    }
    private static Label Light() => new() { Text = "●", AutoSize = true, Font = new Font("Segoe UI", 18), ForeColor = Color.DarkGray, Margin = new Padding(0, 0, 2, 0) };
    private static Label StatusText() => new() { AutoSize = true, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 7, 8, 0), Text = "확인 중" };

    private async Task RefreshStatusAsync()
    {
        var serverUrl = ReadServerUrl();
        var serverUp = await IsHealthyAsync(serverUrl);
        SetStatus(_serverLight, _serverText, serverUp, serverUp ? $"Server 정상 ({serverUrl})" : $"Server 연결 안 됨 ({serverUrl})");

        var agentRunning = Process.GetProcessesByName("InspectionAgent").Length > 0;
        SetStatus(_agentLight, _agentText, agentRunning, agentRunning ? "Agent 실행 중" : "Agent 실행 안 됨");

        var agentServerUrl = ReadAgentServerUrl();
        var agentConnected = !string.IsNullOrWhiteSpace(agentServerUrl) && await IsHealthyAsync(agentServerUrl);
        SetStatus(_connectionLight, _connectionText, agentConnected, agentConnected ? "Agent Server 연결 가능" : "Agent Server 연결 안 됨");
    }

    private async Task StartServerAsync()
    {
        if (Process.GetProcessesByName("InspectionServer").Length == 0)
        {
            var file = AppFile("InspectionServer");
            Process.Start(new ProcessStartInfo(file) { WorkingDirectory = Path.GetDirectoryName(file)!, UseShellExecute = false, CreateNoWindow = true });
            Log("InspectionServer 시작 요청 완료");
        }
        else Log("InspectionServer가 이미 실행 중입니다.");

        await Task.Delay(1000);
        await RefreshStatusAsync();
    }

    private async Task RunCheckAsync(string appName)
    {
        try
        {
            var file = AppFile(appName);
            using var process = Process.Start(new ProcessStartInfo(file, "--check") { WorkingDirectory = Path.GetDirectoryName(file)!, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Log($"{appName} Check: {(process.ExitCode == 0 ? "PASS" : "FAIL")}\r\n{output}{error}");
        }
        catch (Exception ex) { Log($"{appName} Check 실패: {ex.Message}"); }

        await RefreshStatusAsync();
    }

    private void StartConsole(string appName, string arguments)
    {
        try
        {
            var file = AppFile(appName);
            Process.Start(new ProcessStartInfo(file, arguments) { WorkingDirectory = Path.GetDirectoryName(file)!, UseShellExecute = true });
        }
        catch (Exception ex) { Log($"{appName} 실행 실패: {ex.Message}"); }
    }

    private void OpenDashboard()
    {
        var url = ReadServerUrl().TrimEnd('/') + "/";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private string AppFile(string appName) => Path.Combine(_releaseDirectory, appName, $"{appName}.exe");
    private string ReadServerUrl() => NormalizeLocalBinding(ReadJson(Path.Combine(_releaseDirectory, "InspectionServer", "appsettings.json"), "Server", "Url") ?? "http://localhost:18080");
    private string ReadAgentServerUrl() => ReadJson(Path.Combine(_releaseDirectory, "InspectionAgent", "appsettings.json"), "server_url") ?? "";

    private static string? ReadJson(string file, params string[] path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var value = document.RootElement;
            foreach (var part in path) value = value.GetProperty(part);
            return value.GetString();
        }
        catch { return null; }
    }

    private static async Task<bool> IsHealthyAsync(string url)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            using var response = await client.GetAsync(url.TrimEnd('/') + "/healthz");
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    private static string NormalizeLocalBinding(string url) => url.Replace("://0.0.0.0", "://127.0.0.1", StringComparison.OrdinalIgnoreCase);

    private static string FindReleaseDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var release = Path.Combine(directory.FullName, "release");
            if (HasApplications(release)) return release;
            if (HasApplications(directory.FullName)) return directory.FullName;
            directory = directory.Parent;
        }
        return AppContext.BaseDirectory;
    }

    private static bool HasApplications(string directory) =>
        File.Exists(Path.Combine(directory, "InspectionServer", "InspectionServer.exe")) &&
        File.Exists(Path.Combine(directory, "InspectionAgent", "InspectionAgent.exe"));

    private static void SetStatus(Label light, Label text, bool ok, string message)
    {
        light.ForeColor = ok ? Color.ForestGreen : Color.Firebrick;
        text.Text = message;
    }

    private void Log(string message) => _result.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\r\n");
}
