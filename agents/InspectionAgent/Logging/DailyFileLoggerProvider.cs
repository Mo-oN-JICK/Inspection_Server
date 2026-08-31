using Microsoft.Extensions.Logging;

namespace InspectionAgent.Logging;

public sealed class DailyFileLoggerProvider : ILoggerProvider
{
    private readonly object _lock = new();
    private readonly string _directory;
    private readonly int _retentionDays;

    public DailyFileLoggerProvider(string directory, int retentionDays)
    {
        _directory = directory;
        _retentionDays = retentionDays;
        Directory.CreateDirectory(_directory);
        foreach (var file in Directory.EnumerateFiles(_directory, "agent-*.log"))
        {
            if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-_retentionDays))
                File.Delete(file);
        }
    }

    public ILogger CreateLogger(string categoryName) => new DailyFileLogger(this, categoryName);
    public void Dispose() { }

    private void Write(LogLevel level, string category, string message, Exception? exception)
    {
        lock (_lock)
        {
            var now = DateTimeOffset.Now;
            var file = Path.Combine(_directory, $"agent-{now:yyyyMMdd}.log");
            File.AppendAllText(file, $"{now:O} [{level}] {category}: {message}{(exception is null ? "" : Environment.NewLine + exception)}{Environment.NewLine}");
        }
    }

    private sealed class DailyFileLogger(DailyFileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                provider.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
