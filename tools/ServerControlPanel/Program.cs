using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

ApplicationConfiguration.Initialize();
Application.Run(new ControlPanelForm());

/// <summary>서버 PC에서 대시보드를 설정하고 켜고 끄는 화면. README 1부를 버튼으로 옮긴 것이다.</summary>
internal sealed class ControlPanelForm : Form
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private readonly string _root;
    private readonly string _serverDir;

    private readonly Label _pythonLight = Light();
    private readonly Label _pythonText = StatusText();
    private readonly Label _venvLight = Light();
    private readonly Label _venvText = StatusText();
    private readonly Label _configLight = Light();
    private readonly Label _configText = StatusText();
    private readonly Label _serverLight = Light();
    private readonly Label _serverText = StatusText();
    private readonly Label _address = new() { AutoSize = true, Font = new Font("Consolas", 11, FontStyle.Bold), Margin = new Padding(8, 8, 0, 0) };

    private readonly NumericUpDown _port = new() { Minimum = 1024, Maximum = 65535, Value = 8000, Width = 80 };
    private readonly RadioButton _useSqlite = new() { Text = "SQLite (혼자 시험용, 설치 불필요)", AutoSize = true, Checked = true };
    private readonly RadioButton _usePostgres = new() { Text = "PostgreSQL (운영 권장)", AutoSize = true };
    private readonly TextBox _pgHost = new() { Width = 130, Text = "localhost" };
    private readonly NumericUpDown _pgPort = new() { Minimum = 1, Maximum = 65535, Value = 5432, Width = 70 };
    private readonly TextBox _pgDatabase = new() { Width = 110, Text = "inspection" };
    private readonly TextBox _pgUser = new() { Width = 110, Text = "inspection" };
    private readonly TextBox _pgPassword = new() { Width = 130, UseSystemPasswordChar = true };
    private readonly TextBox _apiKey = new() { Width = 260 };
    private readonly TextBox _adminPassword = new() { Width = 150, UseSystemPasswordChar = true };

    private readonly Button _install = new() { Text = "가상환경 만들기 / 패키지 설치", AutoSize = true };
    private readonly Button _start = new() { Text = "서버 시작", Width = 100, Height = 30 };
    private readonly Button _stop = new() { Text = "서버 중지", Width = 100, Height = 30, Enabled = false };
    private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, Font = new Font("Consolas", 9) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };

    private Process? _server;

    public ControlPanelForm()
    {
        _root = FindRepositoryRoot();
        _serverDir = Path.Combine(_root, "server");

        Text = "대시보드 서버 관리";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 700);
        Size = new Size(960, 780);
        BackColor = Color.FromArgb(245, 247, 250);
        AutoScaleMode = AutoScaleMode.Dpi;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 6, AutoScroll = true };
        for (var i = 0; i < 5; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(StatusGroup(), 0, 0);
        root.Controls.Add(SettingsGroup(), 0, 1);
        root.Controls.Add(DatabaseGroup(), 0, 2);
        root.Controls.Add(ServerGroup(), 0, 3);
        root.Controls.Add(WindowsGroup(), 0, 4);
        root.Controls.Add(_log, 0, 5);
        Controls.Add(root);

        _useSqlite.CheckedChanged += (_, _) => UpdateDatabaseFields();
        _timer.Tick += async (_, _) => await RefreshStatusAsync();
        Shown += async (_, _) =>
        {
            Log($"프로젝트 폴더: {_root}");
            LoadSettings();
            UpdateDatabaseFields();
            await RefreshStatusAsync();
            _timer.Start();
        };
        FormClosing += (_, _) => StopServer(quiet: true);
    }

    // ------------------------------------------------------------------ 화면 구성

    private GroupBox StatusGroup()
    {
        var refresh = Button("다시 확인", async (_, _) => await RefreshStatusAsync());
        var pythonSite = Button("Python 받기", (_, _) => OpenUrl("https://www.python.org/downloads/windows/"));
        var pgSite = Button("PostgreSQL 받기", (_, _) => OpenUrl("https://www.postgresql.org/download/windows/"));
        _install.Click += async (_, _) => await InstallDependenciesAsync();

        var rows = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Padding = new Padding(10) };
        rows.Controls.Add(_pythonLight, 0, 0); rows.Controls.Add(_pythonText, 1, 0); rows.Controls.Add(Flow([pythonSite, pgSite]), 2, 0);
        rows.Controls.Add(_venvLight, 0, 1); rows.Controls.Add(_venvText, 1, 1); rows.Controls.Add(Flow([_install]), 2, 1);
        rows.Controls.Add(_configLight, 0, 2); rows.Controls.Add(_configText, 1, 2); rows.Controls.Add(Flow([refresh]), 2, 2);
        return new GroupBox { Text = "1. 준비 상태", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { rows } };
    }

    private GroupBox SettingsGroup()
    {
        var generate = Button("새 열쇠 만들기", (_, _) =>
        {
            _apiKey.Text = RandomKey();
            Log("새 API 열쇠를 만들었습니다. 저장한 뒤 설비 PC의 Agent에도 같은 값을 넣으세요.");
        });
        var copy = Button("열쇠 복사", (_, _) =>
        {
            if (_apiKey.Text.Length > 0) { Clipboard.SetText(_apiKey.Text); Log("API 열쇠를 클립보드에 복사했습니다."); }
        });
        var save = Button("설정 저장", async (_, _) => await SaveSettingsAsync());

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        grid.Controls.Add(Caption("서버 포트"), 0, 0);
        grid.Controls.Add(Flow([_port, Hint("기본 8000. 바꾸면 방화벽도 다시 열어야 합니다.")]), 1, 0);
        grid.Controls.Add(Caption("Agent 열쇠"), 0, 1);
        grid.Controls.Add(Flow([_apiKey, generate, copy]), 1, 1);
        grid.Controls.Add(Caption("관리자 비밀번호"), 0, 2);
        grid.Controls.Add(Flow([_adminPassword, Hint("대시보드에 admin 으로 로그인할 때 씁니다.")]), 1, 2);
        grid.Controls.Add(new Label { Text = "", AutoSize = true }, 0, 3);
        grid.Controls.Add(Flow([save]), 1, 3);
        return new GroupBox { Text = "2. 설정", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { grid } };
    }

    private GroupBox DatabaseGroup()
    {
        var create = Button("DB·계정 만들기", async (_, _) => await CreateDatabaseAsync());
        var test = Button("연결 테스트", async (_, _) => await TestDatabaseAsync());

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        grid.Controls.Add(Caption("종류"), 0, 0);
        grid.Controls.Add(Flow([_useSqlite, _usePostgres]), 1, 0);
        grid.Controls.Add(Caption("접속"), 0, 1);
        grid.Controls.Add(Flow([Caption("호스트"), _pgHost, Caption("포트"), _pgPort, Caption("DB"), _pgDatabase]), 1, 1);
        grid.Controls.Add(Caption("계정"), 0, 2);
        grid.Controls.Add(Flow([Caption("사용자"), _pgUser, Caption("비밀번호"), _pgPassword]), 1, 2);
        grid.Controls.Add(new Label { Text = "", AutoSize = true }, 0, 3);
        grid.Controls.Add(Flow([create, test, Hint("만들기는 PostgreSQL 관리자(postgres) 비밀번호를 물어봅니다.")]), 1, 3);
        return new GroupBox { Text = "3. 데이터베이스", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { grid } };
    }

    private GroupBox ServerGroup()
    {
        _start.Click += async (_, _) => await StartServerAsync();
        _stop.Click += (_, _) => StopServer(quiet: false);
        var open = Button("브라우저로 열기", (_, _) => OpenUrl($"http://127.0.0.1:{(int)_port.Value}/"));

        var panel = Flow([_serverLight, _serverText, _start, _stop, open, _address]);
        return new GroupBox { Text = "4. 서버", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { panel } };
    }

    private GroupBox WindowsGroup()
    {
        var firewall = Button("방화벽 열기", (_, _) => RunAsAdmin(
            $"New-NetFirewallRule -DisplayName 'Inspection Dashboard {(int)_port.Value}' -Direction Inbound -Protocol TCP -LocalPort {(int)_port.Value} -Action Allow",
            $"TCP {(int)_port.Value} 인바운드 허용"));
        var register = Button("부팅 시 자동 실행 등록", (_, _) => RegisterStartupTask());
        var unregister = Button("자동 실행 해제", (_, _) => RunAsAdmin(
            "Unregister-ScheduledTask -TaskName 'InspectionDashboard' -Confirm:$false", "자동 실행 해제"));

        var panel = Flow([firewall, register, unregister, Hint("세 가지 모두 관리자 권한 창이 뜹니다. 예를 눌러 주세요.")]);
        return new GroupBox { Text = "5. Windows 설정", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10), Controls = { panel } };
    }

    private void UpdateDatabaseFields()
    {
        var postgres = _usePostgres.Checked;
        foreach (Control control in new Control[] { _pgHost, _pgPort, _pgDatabase, _pgUser, _pgPassword })
            control.Enabled = postgres;
    }

    // ------------------------------------------------------------------ 상태 확인

    private async Task RefreshStatusAsync()
    {
        var python = FindSystemPython();
        SetStatus(_pythonLight, _pythonText, python is not null,
            python is null ? "Python 이 없습니다. 'Python 받기' 로 설치하세요 (Add to PATH 체크)" : $"Python 준비됨 ({python})");

        var venv = VenvPython();
        var ready = File.Exists(venv);
        SetStatus(_venvLight, _venvText, ready,
            ready ? "가상환경 준비됨" : "가상환경이 없습니다. 오른쪽 버튼을 누르세요");

        var envFile = EnvFile();
        var missing = MissingSettings();
        SetStatus(_configLight, _configText, File.Exists(envFile) && missing.Count == 0,
            !File.Exists(envFile) ? "설정 파일이 없습니다. 2번에서 저장하세요"
            : missing.Count > 0 ? $"채워야 할 설정: {string.Join(", ", missing)}"
            : "설정 완료");

        var port = (int)_port.Value;
        var up = await IsHealthyAsync($"http://127.0.0.1:{port}");
        SetStatus(_serverLight, _serverText, up, up ? "서버 실행 중" : "서버 꺼짐");
        _address.Text = up ? $"http://{LocalAddress()}:{port}" : "";
        _stop.Enabled = _server is { HasExited: false };
        _start.Enabled = !_stop.Enabled;
    }

    private List<string> MissingSettings()
    {
        var missing = new List<string>();
        if (_apiKey.Text.Trim().Length < 8) missing.Add("Agent 열쇠");
        if (_adminPassword.Text.Length < 4) missing.Add("관리자 비밀번호");
        if (_usePostgres.Checked && _pgPassword.Text.Length == 0) missing.Add("DB 비밀번호");
        return missing;
    }

    // ------------------------------------------------------------------ 설치

    private async Task InstallDependenciesAsync()
    {
        var python = FindSystemPython();
        if (python is null) { Log("Python 을 먼저 설치하세요."); return; }

        _install.Enabled = false;
        try
        {
            if (!File.Exists(VenvPython()))
            {
                Log("가상환경을 만드는 중입니다...");
                if (await RunAsync(python, "-m venv .venv", _serverDir) != 0) { Log("가상환경 만들기에 실패했습니다."); return; }
            }
            Log("패키지를 내려받는 중입니다. 몇 분 걸릴 수 있습니다...");
            var code = await RunAsync(VenvPython(), "-m pip install -r requirements.txt", _serverDir);
            Log(code == 0 ? "패키지 설치를 마쳤습니다." : "패키지 설치에 실패했습니다. 위 메시지를 확인하세요.");
        }
        finally
        {
            _install.Enabled = true;
            await RefreshStatusAsync();
        }
    }

    // ------------------------------------------------------------------ 설정 파일

    private string EnvFile() => Path.Combine(_serverDir, ".env");

    private void LoadSettings()
    {
        var values = ReadEnv();
        if (values.TryGetValue("AGENT_API_KEY", out var key) && key != "change-me-agent-key") _apiKey.Text = key;
        if (_apiKey.Text.Length == 0) _apiKey.Text = RandomKey();
        if (values.TryGetValue("ADMIN_PASSWORD", out var admin) && admin != "바꾸세요") _adminPassword.Text = admin;
        if (values.TryGetValue("SERVER_PORT", out var port) && int.TryParse(port, out var number)) _port.Value = Math.Clamp(number, 1024, 65535);

        if (values.TryGetValue("DATABASE_URL", out var url) && url.StartsWith("postgresql", StringComparison.OrdinalIgnoreCase))
        {
            _usePostgres.Checked = true;
            // postgresql+psycopg://user:password@host:port/database
            var body = url[(url.IndexOf("://", StringComparison.Ordinal) + 3)..];
            var at = body.LastIndexOf('@');
            if (at > 0)
            {
                var credentials = body[..at].Split(':', 2);
                _pgUser.Text = Uri.UnescapeDataString(credentials[0]);
                if (credentials.Length > 1) _pgPassword.Text = Uri.UnescapeDataString(credentials[1]);
                var rest = body[(at + 1)..].Split('/', 2);
                var hostPort = rest[0].Split(':', 2);
                _pgHost.Text = hostPort[0];
                if (hostPort.Length > 1 && int.TryParse(hostPort[1], out var pgPort)) _pgPort.Value = pgPort;
                if (rest.Length > 1) _pgDatabase.Text = rest[1];
            }
        }
    }

    private async Task SaveSettingsAsync()
    {
        var missing = MissingSettings();
        if (missing.Count > 0)
        {
            MessageBox.Show(this, $"먼저 채워야 합니다: {string.Join(", ", missing)}", "설정", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var values = ReadEnv();
        if (!values.TryGetValue("SECRET_KEY", out var secret) || secret.Length < 16 || secret == "change-me-in-production")
            secret = RandomKey();

        WriteEnv(new Dictionary<string, string>
        {
            ["SECRET_KEY"] = secret,
            ["AGENT_API_KEY"] = _apiKey.Text.Trim(),
            ["DATABASE_URL"] = DatabaseUrl(),
            ["ADMIN_USERNAME"] = "admin",
            ["ADMIN_PASSWORD"] = _adminPassword.Text,
            ["ADMIN_NAME"] = "관리자",
            ["SERVER_PORT"] = ((int)_port.Value).ToString(),
        });
        Log($"설정을 저장했습니다: {EnvFile()}");
        if (_server is { HasExited: false }) Log("설정을 반영하려면 서버를 중지했다가 다시 시작하세요.");
        await RefreshStatusAsync();
    }

    private string DatabaseUrl() => _usePostgres.Checked
        ? $"postgresql+psycopg://{Uri.EscapeDataString(_pgUser.Text)}:{Uri.EscapeDataString(_pgPassword.Text)}@{_pgHost.Text}:{(int)_pgPort.Value}/{_pgDatabase.Text}"
        : "sqlite:///quality_dashboard.db";

    private Dictionary<string, string> ReadEnv()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(EnvFile())) return values;
        foreach (var line in File.ReadAllLines(EnvFile()))
        {
            var text = line.Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            var split = text.IndexOf('=');
            if (split > 0) values[text[..split].Trim()] = text[(split + 1)..].Trim();
        }
        return values;
    }

    /// <summary>주석은 남기고 값만 바꿔 쓴다. 사람이 열어 봤을 때 설명이 사라져 있으면 곤란하다.</summary>
    private void WriteEnv(Dictionary<string, string> updates)
    {
        var lines = File.Exists(EnvFile())
            ? File.ReadAllLines(EnvFile()).ToList()
            : File.ReadAllLines(Path.Combine(_serverDir, ".env.example")).ToList();
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < lines.Count; index++)
        {
            var text = lines[index].Trim();
            if (text.Length == 0 || text.StartsWith('#')) continue;
            var split = text.IndexOf('=');
            if (split <= 0) continue;
            var key = text[..split].Trim();
            if (updates.TryGetValue(key, out var value))
            {
                lines[index] = $"{key}={value}";
                written.Add(key);
            }
        }
        foreach (var (key, value) in updates.Where(pair => !written.Contains(pair.Key)))
            lines.Add($"{key}={value}");

        File.WriteAllLines(EnvFile(), lines, Utf8NoBom);
    }

    // ------------------------------------------------------------------ 데이터베이스

    private async Task CreateDatabaseAsync()
    {
        if (!_usePostgres.Checked) { Log("SQLite 는 따로 만들 것이 없습니다. 서버를 시작하면 파일이 생깁니다."); return; }
        var psql = FindPsql();
        if (psql is null) { Log("psql.exe 를 찾지 못했습니다. PostgreSQL 을 설치했는지 확인하세요."); return; }
        if (_pgPassword.Text.Length == 0) { Log("계정 비밀번호를 먼저 입력하세요."); return; }

        var adminPassword = Prompt("PostgreSQL 설치할 때 정한 postgres 계정 비밀번호를 입력하세요.");
        if (adminPassword is null) return;

        var environment = new Dictionary<string, string> { ["PGPASSWORD"] = adminPassword };
        var user = _pgUser.Text.Replace("'", "''");
        var password = _pgPassword.Text.Replace("'", "''");
        var database = _pgDatabase.Text.Replace("\"", "");

        Log("계정을 만드는 중입니다...");
        await RunAsync(psql, $"-U postgres -h {_pgHost.Text} -p {(int)_pgPort.Value} -c \"CREATE USER {user} WITH PASSWORD '{password}';\"", _serverDir, environment);
        Log("데이터베이스를 만드는 중입니다...");
        var code = await RunAsync(psql, $"-U postgres -h {_pgHost.Text} -p {(int)_pgPort.Value} -c \"CREATE DATABASE {database} OWNER {user};\"", _serverDir, environment);
        Log(code == 0 ? "만들기를 마쳤습니다. '연결 테스트' 로 확인하세요." : "이미 있거나 실패했습니다. 위 메시지를 확인하세요.");
    }

    private async Task TestDatabaseAsync()
    {
        if (!File.Exists(VenvPython())) { Log("먼저 가상환경을 만드세요."); return; }
        if (!_usePostgres.Checked) { Log("SQLite 는 파일이라 연결 테스트가 필요 없습니다."); return; }

        var url = DatabaseUrl().Replace("postgresql+psycopg://", "postgresql://");
        var script = $"import psycopg,sys\ntry:\n    psycopg.connect({Quote(url)}, connect_timeout=5).close()\n    print('OK')\nexcept Exception as error:\n    print('FAIL', error); sys.exit(1)\n";
        var file = Path.Combine(Path.GetTempPath(), "inspection_db_check.py");
        await File.WriteAllTextAsync(file, script, Utf8NoBom);
        var code = await RunAsync(VenvPython(), $"\"{file}\"", _serverDir);
        Log(code == 0 ? "데이터베이스 연결에 성공했습니다." : "데이터베이스에 연결하지 못했습니다.");
        File.Delete(file);
    }

    // ------------------------------------------------------------------ 서버

    private async Task StartServerAsync()
    {
        if (!File.Exists(VenvPython())) { Log("먼저 가상환경을 만드세요."); return; }
        if (!File.Exists(EnvFile())) { Log("먼저 2번에서 설정을 저장하세요."); return; }
        if (_server is { HasExited: false }) { Log("이미 실행 중입니다."); return; }

        var port = (int)_port.Value;
        var info = new ProcessStartInfo(VenvPython(), $"-m waitress --host=0.0.0.0 --port={port} run:app")
        {
            WorkingDirectory = _serverDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _server = new Process { StartInfo = info, EnableRaisingEvents = true };
        _server.OutputDataReceived += (_, e) => { if (e.Data is not null) BeginInvoke(() => Log($"[서버] {e.Data}")); };
        _server.ErrorDataReceived += (_, e) => { if (e.Data is not null) BeginInvoke(() => Log($"[서버] {e.Data}")); };
        _server.Exited += (_, _) => BeginInvoke(() => Log("서버가 종료되었습니다."));

        try
        {
            _server.Start();
            _server.BeginOutputReadLine();
            _server.BeginErrorReadLine();
            Log($"서버를 시작했습니다. 포트 {port}");
        }
        catch (Exception ex)
        {
            Log($"서버를 시작하지 못했습니다: {ex.Message}");
            _server = null;
        }

        await Task.Delay(2500);
        await RefreshStatusAsync();
        if (_server is { HasExited: false } && !await IsHealthyAsync($"http://127.0.0.1:{port}"))
            Log("아직 응답이 없습니다. 잠시 뒤 다시 확인하거나 위 메시지를 보세요.");
    }

    private void StopServer(bool quiet)
    {
        if (_server is null || _server.HasExited)
        {
            if (!quiet) Log("실행 중인 서버가 없습니다.");
            _server = null;
            return;
        }
        try
        {
            _server.Kill(entireProcessTree: true);
            _server.WaitForExit(5000);
            if (!quiet) Log("서버를 중지했습니다.");
        }
        catch (Exception ex)
        {
            if (!quiet) Log($"중지하지 못했습니다: {ex.Message}");
        }
        _server = null;
    }

    private void RegisterStartupTask()
    {
        var python = VenvPython();
        if (!File.Exists(python)) { Log("먼저 가상환경을 만드세요."); return; }
        var command =
            $"$action = New-ScheduledTaskAction -Execute '{python}' -Argument '-m waitress --host=0.0.0.0 --port={(int)_port.Value} run:app' -WorkingDirectory '{_serverDir}'; " +
            "$trigger = New-ScheduledTaskTrigger -AtStartup; " +
            "Register-ScheduledTask -TaskName 'InspectionDashboard' -Action $action -Trigger $trigger -RunLevel Highest -User 'SYSTEM' -Force";
        RunAsAdmin(command, "부팅 시 자동 실행 등록");
    }

    // ------------------------------------------------------------------ 도구

    private string VenvPython() => Path.Combine(_serverDir, ".venv", "Scripts", "python.exe");

    private static string? FindSystemPython()
    {
        foreach (var (file, arguments) in new[] { ("py", "-3 --version"), ("python", "--version") })
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(file, arguments)
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
                if (process is null) continue;
                process.StandardOutput.ReadToEnd();
                process.WaitForExit(4000);
                if (process.ExitCode == 0) return file == "py" ? "py -3" : "python";
            }
            catch { /* 다음 후보를 시도한다 */ }
        }
        return null;
    }

    private static string? FindPsql()
    {
        var bases = new[] { @"C:\Program Files\PostgreSQL", @"C:\Program Files (x86)\PostgreSQL" };
        return bases.Where(Directory.Exists)
            .SelectMany(path => Directory.GetDirectories(path))
            .Select(path => Path.Combine(path, "bin", "psql.exe"))
            .Where(File.Exists)
            .OrderDescending()
            .FirstOrDefault();
    }

    private async Task<int> RunAsync(string file, string arguments, string workingDirectory, Dictionary<string, string>? environment = null)
    {
        // "py -3" 처럼 실행 파일과 인자가 붙어 오는 경우를 갈라 준다.
        var parts = file.Split(' ', 2);
        var info = new ProcessStartInfo(parts[0], parts.Length > 1 ? $"{parts[1]} {arguments}" : arguments)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (key, value) in environment ?? []) info.Environment[key] = value;

        try
        {
            using var process = new Process { StartInfo = info };
            process.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) BeginInvoke(() => Log($"  {e.Data}")); };
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) BeginInvoke(() => Log($"  {e.Data}")); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Log($"실행하지 못했습니다: {ex.Message}");
            return -1;
        }
    }

    private void RunAsAdmin(string command, string description)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{command.Replace("\"", "\\\"")}\"")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            process?.WaitForExit(30000);
            Log(process?.ExitCode == 0 ? $"{description}: 완료" : $"{description}: 실패했거나 취소되었습니다");
        }
        catch (Exception ex)
        {
            Log($"{description}: {ex.Message}");
        }
    }

    private static async Task<bool> IsHealthyAsync(string url)
    {
        try
        {
            using var response = await Http.GetAsync(url.TrimEnd('/') + "/healthz");
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    private static string LocalAddress()
    {
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up && item.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(item => item.GetIPProperties().UnicastAddresses)
            .Select(item => item.Address)
            .FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item));
        return address?.ToString() ?? "127.0.0.1";
    }

    /// <summary>프로젝트 폴더를 찾는다. exe 가 tools 아래에 있든 release 아래에 있든 위로 훑는다.</summary>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "server", "run.py"))) return directory.FullName;
            directory = directory.Parent;
        }
        return AppContext.BaseDirectory;
    }

    private static string RandomKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
        .Replace("+", "").Replace("/", "").Replace("=", "");

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private string? Prompt(string message)
    {
        using var dialog = new Form { Text = "입력", Width = 460, Height = 190, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var label = new Label { Text = message, Left = 16, Top = 16, Width = 410, Height = 40 };
        var input = new TextBox { Left = 16, Top = 62, Width = 410, UseSystemPasswordChar = true };
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, Left = 250, Top = 100, Width = 80 };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Left = 344, Top = 100, Width = 80 };
        dialog.Controls.AddRange([label, input, ok, cancel]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK && input.Text.Length > 0 ? input.Text : null;
    }

    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private static FlowLayoutPanel Flow(Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static Button Button(string text, EventHandler action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(8, 3, 0, 3), Padding = new Padding(8, 3, 8, 3), UseVisualStyleBackColor = true };
        button.Click += action;
        return button;
    }

    private static Label Light() => new() { Text = "●", AutoSize = true, Font = new Font("Segoe UI", 18), ForeColor = Color.DarkGray, Margin = new Padding(0, 0, 2, 0) };
    private static Label StatusText() => new() { AutoSize = true, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 7, 8, 0), Text = "확인 중", MinimumSize = new Size(420, 0) };
    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 8, 4, 0) };
    private static Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(10, 8, 0, 0) };

    private static void SetStatus(Label light, Label text, bool ok, string message)
    {
        light.ForeColor = ok ? Color.ForestGreen : Color.Firebrick;
        text.Text = message;
    }

    private void Log(string message) => _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
}
