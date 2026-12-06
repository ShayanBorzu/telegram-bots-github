using System.Text;

/// <summary>Writes log lines to logs/bot-yyyyMMdd.log next to the app (keeps 14 days).</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _dir;
    private readonly object _lock = new();

    public FileLoggerProvider(string dir)
    {
        _dir = dir;
        try
        {
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir, "bot-*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-14)) File.Delete(f);
        }
        catch { /* logging must never stop the bot */ }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose() { }

    private void Write(string text)
    {
        try
        {
            var path = Path.Combine(_dir, $"bot-{DateTime.Now:yyyyMMdd}.log");
            lock (_lock) File.AppendAllText(path, text + Environment.NewLine, Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information && level != LogLevel.None;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex,
                                Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(' ')
              .Append(level.ToString()[..3].ToUpperInvariant()).Append(' ')
              .Append(category.Split('.').Last()).Append(": ")
              .Append(formatter(state, ex));
            if (ex != null) sb.AppendLine().Append(ex);
            owner.Write(sb.ToString());
        }
    }
}
