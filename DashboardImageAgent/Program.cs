using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

ApplicationConfiguration.Initialize();
Application.Run(new AgentForm());

/// <summary>체결 최종 이미지를 축소해 웹 대시보드로 보내는 테스트용 화면.</summary>
internal sealed class AgentForm : Form
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private static readonly Regex FrameSuffix = new(@"^(?<serial>.+)[_-](?<frame>[0-3])$", RegexOptions.Compiled);
    private static readonly Regex Invalid = new("[^A-Za-z0-9_-]", RegexOptions.Compiled);
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp"];
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DashboardImageAgent", "settings.json");

    private readonly TextBox _serverUrl = new() { Width = 320, Text = "http://127.0.0.1:8000" };
    private readonly TextBox _apiKey = new() { Width = 200, UseSystemPasswordChar = true };
    private readonly TextBox _root = new() { Width = 360 };
    private readonly DateTimePicker _date = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Width = 110 };
    private readonly CheckBox _useDateFolder = new() { Text = "루트 아래 날짜 폴더 사용", Checked = true, AutoSize = true };
    private readonly ComboBox _scale = new() { Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown _quality = new() { Width = 60, Minimum = 40, Maximum = 95, Value = 80 };
    private readonly TextBox _serialOverride = new() { Width = 200 };
    private readonly Button _send = new() { Text = "전송 시작", Width = 110, Height = 30 };
    private readonly Button _stop = new() { Text = "중지", Width = 70, Height = 30, Enabled = false };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 18 };
    private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White, Font = new Font("Consolas", 9) };
    private CancellationTokenSource? _cancel;

    public AgentForm()
    {
        Text = "Dashboard Image Agent (테스트용)";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(820, 600);
        Size = new Size(880, 660);
        BackColor = Color.FromArgb(245, 247, 250);
        _scale.Items.AddRange(["1/1", "1/2", "1/4", "1/8"]);
        _scale.SelectedIndex = 2;

        var browse = new Button { Text = "찾아보기", Width = 80 };
        browse.Click += (_, _) => PickFolder();
        var check = new Button { Text = "연결 테스트", Width = 100 };
        check.Click += async (_, _) => await CheckConnectionAsync();
        _send.Click += async (_, _) => await SendAsync();
        _stop.Click += (_, _) => _cancel?.Cancel();

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
        for (var i = 0; i < 4; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(Group("서버", Row([Label("주소"), _serverUrl, Label("API Key"), _apiKey, check])), 0, 0);
        root.Controls.Add(Group("이미지 폴더", Row([Label("루트"), _root, browse, Label("날짜"), _date, _useDateFolder])), 0, 1);
        root.Controls.Add(Group("전송 설정", Row([Label("해상도"), _scale, Label("JPEG 품질"), _quality, Label("Serial 덮어쓰기(선택)"), _serialOverride])), 0, 2);
        root.Controls.Add(Row([_send, _stop, _progress]), 0, 3);
        root.Controls.Add(_log, 0, 4);
        Controls.Add(root);

        Load += (_, _) => LoadSettings();
        FormClosing += (_, _) => SaveSettings();
    }

    private static Label Label(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 9, 2, 0) };

    private static FlowLayoutPanel Row(Control[] controls)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(6) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static GroupBox Group(string title, Control content) =>
        new() { Text = title, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 8), Controls = { content } };

    private void PickFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "체결 최종 이미지가 있는 루트 폴더", ShowNewFolderButton = false };
        if (Directory.Exists(_root.Text)) dialog.SelectedPath = _root.Text;
        if (dialog.ShowDialog(this) == DialogResult.OK) _root.Text = dialog.SelectedPath;
    }

    private string SourceDirectory()
    {
        var root = _root.Text.Trim();
        if (!_useDateFolder.Checked) return root;
        return Path.Combine(root, _date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    private void Log(string message) => _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");

    private async Task CheckConnectionAsync()
    {
        var url = _serverUrl.Text.Trim().TrimEnd('/');
        try
        {
            // 로그인 화면이 200으로 뜨면 서버까지의 경로는 살아 있다는 뜻.
            var started = Stopwatch.StartNew();
            using var response = await Http.GetAsync($"{url}/login");
            Log($"연결 {(response.IsSuccessStatusCode ? "성공" : "실패")} · HTTP {(int)response.StatusCode} · {started.ElapsedMilliseconds}ms");
        }
        catch (Exception ex)
        {
            Log($"연결 실패: {ex.Message}");
        }
    }

    private double ScaleFactor() => _scale.SelectedItem?.ToString() switch
    {
        "1/2" => 0.5,
        "1/4" => 0.25,
        "1/8" => 0.125,
        _ => 1.0,
    };

    private async Task SendAsync()
    {
        var directory = SourceDirectory();
        if (!Directory.Exists(directory))
        {
            Log($"폴더가 없습니다: {directory}");
            return;
        }
        var files = Directory.EnumerateFiles(directory)
            .Where(path => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
        {
            Log($"이미지가 없습니다: {directory}");
            return;
        }

        var url = _serverUrl.Text.Trim().TrimEnd('/');
        var apiKey = _apiKey.Text.Trim();
        var scale = ScaleFactor();
        var quality = (long)_quality.Value;
        var label = _scale.SelectedItem?.ToString() ?? "1/1";
        var machineId = Environment.MachineName;
        var over = Invalid.Replace(_serialOverride.Text.Trim(), "_");

        _cancel = new CancellationTokenSource();
        _send.Enabled = false;
        _stop.Enabled = true;
        _progress.Value = 0;
        _progress.Maximum = files.Count;
        Log($"{directory} · {files.Count}장 · {label} · 품질 {quality} 전송 시작");

        long totalBytes = 0, encodeMs = 0, uploadMs = 0, serverMs = 0;
        var sent = 0;
        var overall = Stopwatch.StartNew();
        try
        {
            for (var index = 0; index < files.Count; index++)
            {
                _cancel.Token.ThrowIfCancellationRequested();
                var file = files[index];
                var (serial, frame) = Identify(file, over, index);

                var encodeStarted = Stopwatch.StartNew();
                var blob = await Task.Run(() => Downscale(file, scale, quality), _cancel.Token);
                encodeStarted.Stop();

                var uploadStarted = Stopwatch.StartNew();
                var server = await UploadAsync(url, apiKey, machineId, serial, frame, blob, label, _cancel.Token);
                uploadStarted.Stop();

                totalBytes += blob.Length;
                encodeMs += encodeStarted.ElapsedMilliseconds;
                uploadMs += uploadStarted.ElapsedMilliseconds;
                serverMs += (long)server;
                sent++;
                _progress.Value = index + 1;
                Log($"{Path.GetFileName(file)} → {serial}/{frame} · {blob.Length / 1024}KB · 인코딩 {encodeStarted.ElapsedMilliseconds}ms · 업로드 {uploadStarted.ElapsedMilliseconds}ms · 서버 {server:F1}ms");
            }
        }
        catch (OperationCanceledException)
        {
            Log("사용자가 중지했습니다.");
        }
        catch (Exception ex)
        {
            Log($"전송 실패: {ex.Message}");
        }
        finally
        {
            _send.Enabled = true;
            _stop.Enabled = false;
            _cancel.Dispose();
            _cancel = null;
        }

        if (sent > 0)
            Log($"완료 {sent}/{files.Count}장 · 합계 {totalBytes / 1024}KB · 인코딩 {encodeMs}ms · 업로드 {uploadMs}ms · 서버 {serverMs}ms · 전체 {overall.ElapsedMilliseconds}ms " +
                $"· 장당 평균 {(double)overall.ElapsedMilliseconds / sent:F0}ms");
    }

    /// <summary>파일명 규칙 &lt;serial&gt;_&lt;frame&gt;을 우선 쓰고, 없으면 파일명을 serial로 본다.</summary>
    private static (string Serial, int Frame) Identify(string file, string over, int index)
    {
        if (over.Length > 0) return (over, index % 4);
        var name = Path.GetFileNameWithoutExtension(file);
        var match = FrameSuffix.Match(name);
        return match.Success
            ? (Invalid.Replace(match.Groups["serial"].Value, "_"), int.Parse(match.Groups["frame"].Value))
            : (Invalid.Replace(name, "_"), 0);
    }

    private static byte[] Downscale(string file, double scale, long quality)
    {
        using var source = new Bitmap(file);
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var resized = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(resized))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            graphics.DrawImage(source, 0, 0, width, height);
        }
        var encoder = ImageCodecInfo.GetImageEncoders().First(item => item.MimeType == "image/jpeg");
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, quality);
        using var buffer = new MemoryStream();
        resized.Save(buffer, encoder, parameters);
        return buffer.ToArray();
    }

    private static async Task<double> UploadAsync(string url, string apiKey, string machineId, string serial, int frame,
                                                  byte[] blob, string label, CancellationToken token)
    {
        using var content = new ByteArrayContent(blob);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{url}/api/agent/images/{serial}/{frame}") { Content = content };
        request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
        request.Headers.TryAddWithoutValidation("X-Machine-Id", machineId);
        request.Headers.TryAddWithoutValidation("X-Scale", label);
        request.Headers.TryAddWithoutValidation("X-Captured-At", DateTimeOffset.Now.ToString("O"));
        using var response = await Http.SendAsync(request, token);
        var body = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"HTTP {(int)response.StatusCode} {body}");
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("serverMs", out var value) ? value.GetDouble() : 0;
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            using var json = JsonDocument.Parse(File.ReadAllText(SettingsPath));
            var root = json.RootElement;
            if (root.TryGetProperty("serverUrl", out var url)) _serverUrl.Text = url.GetString() ?? _serverUrl.Text;
            if (root.TryGetProperty("root", out var folder)) _root.Text = folder.GetString() ?? "";
            if (root.TryGetProperty("scale", out var scale)) _scale.SelectedItem = scale.GetString();
            if (root.TryGetProperty("quality", out var quality)) _quality.Value = Math.Clamp(quality.GetInt32(), 40, 95);
            if (root.TryGetProperty("useDateFolder", out var useDate)) _useDateFolder.Checked = useDate.GetBoolean();
            _scale.SelectedIndex = _scale.SelectedIndex < 0 ? 2 : _scale.SelectedIndex;
        }
        catch (Exception ex)
        {
            Log($"설정을 읽지 못했습니다: {ex.Message}");
        }
    }

    private void SaveSettings()
    {
        // API Key는 저장하지 않는다. 테스트 도구라도 키를 평문으로 남기지 않는다.
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new
            {
                serverUrl = _serverUrl.Text.Trim(),
                root = _root.Text.Trim(),
                scale = _scale.SelectedItem?.ToString(),
                quality = (int)_quality.Value,
                useDateFolder = _useDateFolder.Checked,
            }));
        }
        catch
        {
            // 설정 저장 실패는 테스트 진행을 막지 않는다.
        }
    }
}
