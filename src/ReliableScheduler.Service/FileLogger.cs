using Microsoft.Extensions.Logging;

namespace ReliableScheduler.Service;

/// <summary>Minimal rolling file logger: %ProgramData%\ReliableScheduler\logs\service-yyyyMMdd.log</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly object _gate = new();

    public FileLoggerProvider()
    {
        _directory = SqliteStore.LogsDirectory;
        try { Directory.CreateDirectory(_directory); } catch { }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    internal void Write(string line)
    {
        try
        {
            lock (_gate)
            {
                File.AppendAllText(Path.Combine(_directory, $"service-{DateTime.UtcNow:yyyyMMdd}.log"), line + Environment.NewLine);
            }
        }
        catch
        {
            // Never let logging take the service down.
        }
    }

    public void Dispose() { }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category.Length > 40 ? category[(category.LastIndexOf('.') + 1)..] : category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var message = formatter(state, exception);
            var line = $"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss.fff} [{logLevel.ToString().ToUpper()}] {_category}: {message}";
            if (exception is not null) line += Environment.NewLine + exception;
            _provider.Write(line);
        }
    }
}
