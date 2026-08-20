using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AppLock.Core.Abstractions;
using AppLock.Core.Hosting;
using AppLock.Core.Models;

namespace AppLock.Core.Diagnostics;

/// <summary>
/// Daily rolling text log. Deliberately dependency-free and failure-tolerant: logging must never
/// be able to crash the app or block the window watchdog.
/// </summary>
public sealed class FileLogger : ILogger, IDisposable
{
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxRetainedDays = 14;

    private readonly object _gate = new();
    private readonly string _directory;
    private StreamWriter? _writer;
    private DateOnly _writerDate;
    private bool _disposed;

    public FileLogger(string? directory = null)
    {
        _directory = directory ?? AppPaths.LogDirectory;
        Directory.CreateDirectory(_directory);
        PurgeOldFiles();
    }

    public bool VerboseEnabled { get; set; }

    public string LogDirectory => _directory;

    public void Write(LogLevel level, string category, string message, Exception? exception = null)
    {
        if (level == LogLevel.Debug && !VerboseEnabled)
            return;

        var line = new StringBuilder(160)
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(level.ToString().ToUpperInvariant().PadRight(5)).Append("] ")
            .Append(category.PadRight(18)).Append(" | ")
            .Append(message);

        if (exception is not null)
            line.Append(" | ").Append(exception.GetType().Name).Append(": ").Append(exception.Message);

        AppendLine(line.ToString());
    }

    private void AppendLine(string line)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            try
            {
                EnsureWriter();
                _writer?.WriteLine(line);
            }
            catch (IOException)
            {
                // Disk full or the file is locked; drop the line rather than fail the caller.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void EnsureWriter()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var path = Path.Combine(_directory, $"applock-{today:yyyyMMdd}.log");

        if (_writer is not null && _writerDate == today)
        {
            if (_writer.BaseStream.Length < MaxFileBytes)
                return;

            // Roll oversized files within the same day.
            _writer.Dispose();
            _writer = null;
            var rolled = Path.Combine(_directory,
                $"applock-{today:yyyyMMdd}-{DateTime.Now:HHmmss}.log");
            try
            {
                File.Move(path, rolled, overwrite: true);
            }
            catch (IOException)
            {
            }
        }

        _writer?.Dispose();
        _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            AutoFlush = true,
        };
        _writerDate = today;
    }

    private void PurgeOldFiles()
    {
        try
        {
            var cutoff = DateTime.Now.AddDays(-MaxRetainedDays);
            foreach (var file in Directory.EnumerateFiles(_directory, "applock-*.log"))
            {
                if (File.GetLastWriteTime(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}

/// <summary>Convenience wrappers so call sites read cleanly.</summary>
public static class LoggerExtensions
{
    public static void Debug(this ILogger logger, string category, string message) =>
        logger.Write(LogLevel.Debug, category, message);

    public static void Info(this ILogger logger, string category, string message) =>
        logger.Write(LogLevel.Info, category, message);

    public static void Warn(this ILogger logger, string category, string message, Exception? ex = null) =>
        logger.Write(LogLevel.Warn, category, message, ex);

    public static void Error(this ILogger logger, string category, string message, Exception? ex = null) =>
        logger.Write(LogLevel.Error, category, message, ex);
}

/// <summary>
/// Append-only JSONL audit trail, separate from the diagnostic log so it can be reviewed on its own.
/// The PIN, its hash and its salt are never passed to this class.
/// </summary>
public sealed class AuditLog : IAuditLog
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly ILogger _logger;

    public AuditLog(ILogger logger, string? path = null)
    {
        _logger = logger;
        _path = path ?? AppPaths.AuditFile;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
    }

    public void Record(AuditEventType type, string? detail = null, string? appId = null)
    {
        var entry = new AuditEntry
        {
            Timestamp = DateTimeOffset.Now,
            Event = type.ToString(),
            AppId = appId,
            Detail = detail,
        };

        var json = System.Text.Json.JsonSerializer.Serialize(entry, AuditJsonContext.Options);

        lock (_gate)
        {
            try
            {
                File.AppendAllText(_path, json + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException ex)
            {
                _logger.Warn("Audit", "Could not append audit entry", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.Warn("Audit", "Could not append audit entry", ex);
            }
        }

        _logger.Info("Audit", detail is null ? type.ToString() : $"{type}: {detail}");
    }

    public IReadOnlyList<string> ReadRecent(int maxLines)
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path))
                    return Array.Empty<string>();

                var all = File.ReadAllLines(_path);
                var take = Math.Min(maxLines, all.Length);
                var result = new string[take];
                Array.Copy(all, all.Length - take, result, 0, take);
                Array.Reverse(result);
                return result;
            }
            catch (IOException)
            {
                return Array.Empty<string>();
            }
        }
    }

    private sealed class AuditEntry
    {
        public DateTimeOffset Timestamp { get; set; }
        public string Event { get; set; } = string.Empty;
        public string? AppId { get; set; }
        public string? Detail { get; set; }
    }

    private static class AuditJsonContext
    {
        public static readonly System.Text.Json.JsonSerializerOptions Options = new()
        {
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
    }
}
