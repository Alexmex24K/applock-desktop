using System;
using System.Collections.Generic;
using System.Linq;
using AppLock.Core.Abstractions;
using AppLock.Core.Models;

namespace AppLock.Tests;

/// <summary>In-memory state store: no disk, no DPAPI, no cross-test contamination.</summary>
public sealed class InMemoryStateStore : IStateStore
{
    private AppLockState _state = new();

    public int SaveCount { get; private set; }

    public string DataDirectory => System.IO.Path.GetTempPath();

    public string IconDirectory => System.IO.Path.GetTempPath();

    public AppLockState Load() => _state;

    public void Save(AppLockState state)
    {
        _state = state;
        SaveCount++;
    }
}

public sealed class NullLogger : ILogger
{
    public bool VerboseEnabled { get; set; }
    public string LogDirectory => System.IO.Path.GetTempPath();
    public void Write(LogLevel level, string category, string message, Exception? exception = null) { }
}

public sealed class RecordingAuditLog : IAuditLog
{
    public List<(AuditEventType Type, string? Detail)> Events { get; } = new();

    public void Record(AuditEventType type, string? detail = null, string? appId = null) =>
        Events.Add((type, detail));

    public IReadOnlyList<string> ReadRecent(int maxLines) =>
        Events.Select(e => e.Type.ToString()).ToArray();

    public int CountOf(AuditEventType type) => Events.Count(e => e.Type == type);
}

/// <summary>Deterministic process table so identity matching can be tested without real processes.</summary>
public sealed class FakeProcessMonitor : IProcessMonitor
{
    private readonly List<ProcessInfo> _processes = new();

    public event EventHandler<ProcessLifecycleEventArgs>? ProcessStarted;
    public event EventHandler<ProcessLifecycleEventArgs>? ProcessStopped;

    public void Add(ProcessInfo process) => _processes.Add(Canonicalised(process));

    /// <summary>The process went away - the usual end of a single-window application.</summary>
    public void Remove(int processId) => _processes.RemoveAll(p => p.ProcessId == processId);

    /// <summary>The real monitor fills CanonicalPath when it builds a snapshot; mirror that here.</summary>
    private static ProcessInfo Canonicalised(ProcessInfo process) =>
        process.CanonicalPath.Length > 0
            ? process
            : new ProcessInfo
            {
                ProcessId = process.ProcessId,
                ExecutablePath = process.ExecutablePath,
                CanonicalPath = AppIdentity.Canonicalize(process.ExecutablePath),
                ProcessName = process.ProcessName,
                CompanyName = process.CompanyName,
                ProductName = process.ProductName,
                FileDescription = process.FileDescription,
                IsInaccessible = process.IsInaccessible,
            };

    public void RaiseStarted(ProcessInfo process)
    {
        _processes.Add(Canonicalised(process));
        ProcessStarted?.Invoke(this, new ProcessLifecycleEventArgs { Process = process });
    }

    public void RaiseStopped(ProcessInfo process)
    {
        _processes.RemoveAll(p => p.ProcessId == process.ProcessId);
        ProcessStopped?.Invoke(this, new ProcessLifecycleEventArgs { Process = process });
    }

    public void Start() { }
    public void Stop() { }
    public void PollNow() { }
    public void Dispose() { }

    public IReadOnlyList<ProcessInfo> Snapshot() => _processes.ToArray();

    public ProcessInfo? GetProcess(int processId) => _processes.FirstOrDefault(p => p.ProcessId == processId);

    public IReadOnlyList<ProcessInfo> FindProcesses(AppIdentity identity) =>
        AppLock.Core.Processes.ProcessMatching.Find(_processes.ToArray(), identity);
}

/// <summary>Records concealment calls instead of touching real windows.</summary>
public sealed class FakeConcealer : IWindowConcealer
{
    private readonly HashSet<IntPtr> _concealed = new();

    public List<IntPtr> ConcealCalls { get; } = new();
    public List<IntPtr> ReconcealCalls { get; } = new();
    public List<IntPtr> RestoreCalls { get; } = new();

    /// <summary>Simulates an application that refuses to be hidden.</summary>
    public bool FailConcealment { get; set; }

    /// <summary>
    /// Runs inside Restore, which is where Windows really fires EVENT_OBJECT_SHOW. Lets a test
    /// reproduce the "window reappears while the unlock is still in progress" race exactly.
    /// </summary>
    public Action<ConcealedWindow>? DuringRestore { get; set; }

    public ConcealedWindow? Conceal(WindowInfo window, string appId, ConcealmentStrategy strategy,
        bool disableInput)
    {
        ConcealCalls.Add(window.Handle);
        if (!FailConcealment)
            _concealed.Add(window.Handle);

        return new ConcealedWindow
        {
            Handle = window.Handle,
            ProcessId = window.ProcessId,
            AppId = appId,
            Title = window.Title,
            OriginalVisible = true,
            OriginalEnabled = true,
            AppliedHide = !FailConcealment,
            Verified = !FailConcealment,
        };
    }

    public bool Reconceal(ConcealedWindow record, ConcealmentStrategy strategy, bool disableInput)
    {
        ReconcealCalls.Add(record.Handle);
        _concealed.Add(record.Handle);
        return true;
    }

    public void Restore(ConcealedWindow record, bool bringToFront)
    {
        RestoreCalls.Add(record.Handle);
        _concealed.Remove(record.Handle);
        DuringRestore?.Invoke(record);
    }

    public List<IntPtr> CloseRequests { get; } = new();

    /// <summary>Simulates an application that refuses to honour WM_CLOSE.</summary>
    public bool RefuseClose { get; set; }

    public bool RequestClose(IntPtr handle)
    {
        if (RefuseClose)
            return false;

        CloseRequests.Add(handle);
        return true;
    }

    /// <summary>A window is "gone" once a close has been accepted for it.</summary>
    public bool IsWindowAlive(IntPtr handle) => !CloseRequests.Contains(handle);

    public bool IsStillConcealed(ConcealedWindow record, ConcealmentStrategy strategy) =>
        _concealed.Contains(record.Handle);

    /// <summary>Simulates the application re-showing one of its windows.</summary>
    public void SimulateReappearance(IntPtr handle) => _concealed.Remove(handle);
}

public sealed class FakeWindowEnumerator : IWindowEnumerator
{
    private readonly List<WindowInfo> _windows = new();

    public void Add(WindowInfo window) => _windows.Add(window);

    public void Remove(IntPtr handle) => _windows.RemoveAll(w => w.Handle == handle);

    public IReadOnlyList<WindowInfo> GetTopLevelWindows(IReadOnlyCollection<int> processIds) =>
        _windows.Where(w => processIds.Contains(w.ProcessId)).ToArray();

    public WindowInfo? Describe(IntPtr handle) => _windows.FirstOrDefault(w => w.Handle == handle);

    public int GetWindowProcessId(IntPtr handle) =>
        _windows.FirstOrDefault(w => w.Handle == handle)?.ProcessId ?? 0;

    public bool Exists(IntPtr handle) => _windows.Any(w => w.Handle == handle);

    /// <summary>Whatever the test declared as focused.</summary>
    public WindowInfo? Foreground { get; set; }

    public WindowInfo? GetForegroundWindow() => Foreground;
}

public sealed class FakeWindowTracker : IWindowTracker
{
    public event EventHandler<AppLock.Core.Abstractions.WindowEventArgs>? WindowEvent;

    public bool IsRunning { get; private set; }

    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
    public void Dispose() => IsRunning = false;

    public void Raise(IntPtr handle, WindowEventKind kind) =>
        WindowEvent?.Invoke(this, new AppLock.Core.Abstractions.WindowEventArgs
        {
            Handle = handle,
            Kind = kind,
        });
}

/// <summary>Records what would have been started, and starts nothing.</summary>
public sealed class FakeAppLauncher : IAppLauncher
{
    public List<string> Started { get; } = new();

    /// <summary>Set to make every launch fail, the way a cancelled elevation prompt does.</summary>
    public bool Refuse { get; set; }

    public bool Launch(string executablePath)
    {
        if (Refuse)
            return false;

        Started.Add(executablePath);
        return true;
    }
}
