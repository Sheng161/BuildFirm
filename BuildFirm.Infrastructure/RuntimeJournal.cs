using System.Diagnostics;
using BuildFirm.Application;
using Microsoft.Extensions.Logging;

namespace BuildFirm.Infrastructure;

internal sealed class RuntimeJournal(string path) : ILoggerProvider, IRuntimeJournal
{
    private readonly object gate = new();
    public string Path => path;

    public Task<string> ReadAsync() => Task.Run(() =>
    {
        lock (gate)
            return File.Exists(path) ? string.Join(Environment.NewLine, File.ReadLines(path).TakeLast(400)) : "";
    });

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);
    public void Dispose() { }

    private sealed class FileLogger(RuntimeJournal journal, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Information and < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {logLevel} {category}[{eventId.Id}] {formatter(state, exception)}";
            if (exception is not null)
                line += Environment.NewLine + exception;
            Debug.WriteLine(line);
            try
            {
                lock (journal.gate)
                    File.AppendAllText(journal.Path, line + Environment.NewLine);
            }
            catch (IOException ex) { Debug.WriteLine(ex); }
            catch (UnauthorizedAccessException ex) { Debug.WriteLine(ex); }
        }
    }
}
