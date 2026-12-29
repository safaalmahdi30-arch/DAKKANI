using System.Text;
using Dakkani.Application.Abstractions;

namespace Dakkani.Infrastructure.Logging;

public sealed class FileErrorLogger : IErrorLogger
{
    private readonly IAppPaths _appPaths;
    private static readonly object WriteLock = new();

    public FileErrorLogger(IAppPaths appPaths)
    {
        _appPaths = appPaths;
    }

    public void LogInfo(string message, string? context = null) => Write("INFO", message, null, context);
    public void LogWarning(string message, string? context = null) => Write("WARN", message, null, context);
    public void LogError(string message, Exception? exception = null, string? context = null) => Write("ERROR", message, exception, context);

    private void Write(string level, string message, Exception? exception, string? context)
    {
        try
        {
            _appPaths.EnsureDirectoriesExist();
            var logFile = Path.Combine(_appPaths.LogsDirectory, $"dakkani-{DateTime.UtcNow:yyyy-MM-dd}.log");
            var sb = new StringBuilder();
            sb.Append($"[{DateTime.UtcNow:O}] [{level}]");
            if (!string.IsNullOrWhiteSpace(context))
                sb.Append($" [{context}]");
            sb.Append($" {message}");
            if (exception is not null)
            {
                sb.AppendLine();
                sb.Append(exception);
            }
            sb.AppendLine();

            lock (WriteLock)
            {
                File.AppendAllText(logFile, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash business transactions.
        }
    }
}
