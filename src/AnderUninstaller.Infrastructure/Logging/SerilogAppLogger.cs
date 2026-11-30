using System.Globalization;
using AnderUninstaller.Core.Abstractions;
using Serilog;

namespace AnderUninstaller.Infrastructure.Logging;

public sealed class SerilogAppLogger : IAppLogger, IDisposable
{
    private readonly Serilog.Core.Logger _logger;

    public SerilogAppLogger(string logDirectory)
    {
        Directory.CreateDirectory(logDirectory);
        var logFile = Path.Combine(logDirectory, "anderuninstaller-.log");

        _logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                logFile,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                formatProvider: CultureInfo.InvariantCulture,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    public void LogInfo(string message) => _logger.Information("{Message}", message);

    public void LogWarning(string message) => _logger.Warning("{Message}", message);

    public void LogError(string message, Exception? exception = null)
    {
        if (exception is not null)
        {
            _logger.Error(exception, "{Message}", message);
        }
        else
        {
            _logger.Error("{Message}", message);
        }
    }

    public void Dispose() => _logger.Dispose();
}
