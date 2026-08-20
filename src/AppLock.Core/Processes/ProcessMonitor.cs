using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;
using AppLock.Core.Models;

namespace AppLock.Core.Processes;

/// <summary>
/// Differential process watcher.
///
/// Why polling instead of WMI (Win32_ProcessStartTrace): System.Management is a NuGet dependency,
/// the WMI event sink needs elevation for the reliable trace class, and it is markedly heavier at
/// runtime. A PID diff every two seconds costs 2-4 ms of CPU and is precise enough, because the
/// latency-critical path (a window appearing) is covered by WindowTracker's WinEvent hook, not here.
///
/// Image paths come from QueryFullProcessImageName, not Process.MainModule: MainModule throws for
/// higher-integrity and cross-bitness processes, which is exactly the population we care about.
/// </summary>
public sealed class ProcessMonitor : IProcessMonitor
{
    private const string Category = "ProcessMon";

    private readonly ILogger _logger;
    private readonly IConfigurationService _configuration;
    private readonly object _gate = new();

    /// <summary>Path -> version info. Reading FileVersionInfo is expensive; paths never change.</summary>
    private readonly ConcurrentDictionary<string, VersionInfo> _versionCache = new();

    private readonly record struct VersionInfo(string? Company, string? Product, string? Description);

    private Dictionary<int, ProcessInfo> _snapshot = new();
    private Timer? _timer;
    private int _polling;
    private bool _disposed;

    public ProcessMonitor(ILogger logger, IConfigurationService configuration)
    {
        _logger = logger;
        _configuration = configuration;
    }

    public event EventHandler<ProcessLifecycleEventArgs>? ProcessStarted;
    public event EventHandler<ProcessLifecycleEventArgs>? ProcessStopped;

    public void Start()
    {
        if (_disposed)
            return;

        lock (_gate)
        {
            if (_timer is not null)
                return;

            // Seed the baseline synchronously so the first tick does not report every running
            // process as "just started".
            _snapshot = BuildSnapshot();

            var interval = Math.Clamp(_configuration.Settings.ProcessPollIntervalMs, 500, 30_000);
            _timer = new Timer(_ => Poll(), null, interval, interval);
            _logger.Info(Category, $"Started (interval {interval} ms, {_snapshot.Count} processes).");
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void PollNow() => Poll();

    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        lock (_gate)
            return _snapshot.Values.ToArray();
    }

    public ProcessInfo? GetProcess(int processId)
    {
        lock (_gate)
            return _snapshot.TryGetValue(processId, out var info) ? info : null;
    }

    public IReadOnlyList<ProcessInfo> FindProcesses(AppIdentity identity)
    {
        ProcessInfo[] all;
        lock (_gate)
            all = _snapshot.Values.ToArray();

        return ProcessMatching.Find(all, identity);
    }

    private void Poll()
    {
        // A slow tick must never overlap itself; skipping is correct because the next tick
        // computes the same diff against the same baseline.
        if (Interlocked.Exchange(ref _polling, 1) == 1)
            return;

        try
        {
            var current = BuildSnapshot();
            List<ProcessInfo> started;
            List<ProcessInfo> stopped;

            lock (_gate)
            {
                var previous = _snapshot;
                started = current.Values.Where(p => !previous.ContainsKey(p.ProcessId)).ToList();
                stopped = previous.Values.Where(p => !current.ContainsKey(p.ProcessId)).ToList();
                _snapshot = current;
            }

            foreach (var info in started)
                Raise(ProcessStarted, info);

            foreach (var info in stopped)
                Raise(ProcessStopped, info);
        }
        catch (Exception ex)
        {
            _logger.Error(Category, "Poll failed.", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private void Raise(EventHandler<ProcessLifecycleEventArgs>? handler, ProcessInfo info)
    {
        if (handler is null)
            return;

        try
        {
            handler(this, new ProcessLifecycleEventArgs { Process = info });
        }
        catch (Exception ex)
        {
            // One bad subscriber must not stop the others or kill the timer thread.
            _logger.Error(Category, "Subscriber threw while handling a process event.", ex);
        }
    }

    private Dictionary<int, ProcessInfo> BuildSnapshot()
    {
        var result = new Dictionary<int, ProcessInfo>(256);

        Dictionary<int, ProcessInfo> previous;
        lock (_gate)
            previous = _snapshot;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var pid = process.Id;
                if (pid <= 4)
                    continue; // Idle and System are never interesting.

                // A process that was here last tick has not changed executable, so skip the
                // OpenProcess + QueryFullProcessImageName + path canonicalisation. On a typical
                // machine that is ~240 of the ~245 entries every two seconds. The process name
                // guards against Windows recycling the PID onto a different program.
                if (previous.TryGetValue(pid, out var known)
                    && string.Equals(known.ProcessName, process.ProcessName, StringComparison.Ordinal))
                {
                    result[pid] = known;
                    continue;
                }

                var path = NativeMethods.TryGetProcessImagePath(pid);
                var inaccessible = path is null;

                var version = path is null
                    ? default
                    : _versionCache.GetOrAdd(path, ReadVersionInfo);

                result[pid] = new ProcessInfo
                {
                    ProcessId = pid,
                    ExecutablePath = path ?? string.Empty,
                    CanonicalPath = path is null ? string.Empty : AppIdentity.Canonicalize(path),
                    ProcessName = process.ProcessName,
                    CompanyName = version.Company,
                    ProductName = version.Product,
                    FileDescription = version.Description,
                    IsInaccessible = inaccessible,
                };
            }
            catch (InvalidOperationException)
            {
                // The process exited between enumeration and inspection.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Access denied on a protected process; nothing we can do about it.
            }
            finally
            {
                process.Dispose();
            }
        }

        return result;
    }

    private static VersionInfo ReadVersionInfo(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new VersionInfo(info.CompanyName, info.ProductName, info.FileDescription);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
    }
}
