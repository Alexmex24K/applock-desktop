using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AppLock.Core.Models;

namespace AppLock.Core.Abstractions;

// --- Diagnostics ---------------------------------------------------------------

public interface ILogger
{
    void Write(LogLevel level, string category, string message, Exception? exception = null);
    bool VerboseEnabled { get; set; }
    string LogDirectory { get; }
}

public interface IAuditLog
{
    void Record(AuditEventType type, string? detail = null, string? appId = null);
    IReadOnlyList<string> ReadRecent(int maxLines);
}

// --- Storage & configuration ---------------------------------------------------

public interface IStateStore
{
    AppLockState Load();
    void Save(AppLockState state);
    string DataDirectory { get; }
    string IconDirectory { get; }
}

public interface IConfigurationService
{
    AppSettings Settings { get; }
    IReadOnlyList<ProtectedApp> Apps { get; }

    event EventHandler? Changed;

    ProtectedApp? FindById(string appId);
    ProtectedApp? FindByPath(string executablePath);
    void AddApp(ProtectedApp app);
    void RemoveApp(string appId);
    void UpdateApp(string appId, Action<ProtectedApp> mutate);
    void UpdateSettings(Action<AppSettings> mutate);
    PinVault? GetPinVault();
    void SetPinVault(PinVault vault);
    void Save();
}

// --- Security ------------------------------------------------------------------

public readonly record struct PinVerificationResult(bool Success, int RemainingAttempts, TimeSpan LockoutRemaining)
{
    public bool IsLockedOut => LockoutRemaining > TimeSpan.Zero;
}

public interface IPinService
{
    bool IsConfigured { get; }

    /// <summary>Creates the very first PIN. Throws if one already exists.</summary>
    void CreatePin(string pin);

    PinVerificationResult Verify(string pin);

    /// <summary>Verifies the current PIN and, if it matches, replaces it.</summary>
    PinVerificationResult ChangePin(string currentPin, string newPin);

    TimeSpan GetLockoutRemaining();
}

public interface ISecretProtector
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] ciphertext);
}

// --- Processes -----------------------------------------------------------------

public interface IProcessMonitor : IDisposable
{
    event EventHandler<ProcessLifecycleEventArgs>? ProcessStarted;
    event EventHandler<ProcessLifecycleEventArgs>? ProcessStopped;

    void Start();
    void Stop();

    /// <summary>Forces an immediate diff instead of waiting for the next tick.</summary>
    void PollNow();

    IReadOnlyList<ProcessInfo> Snapshot();
    IReadOnlyList<ProcessInfo> FindProcesses(AppIdentity identity);
    ProcessInfo? GetProcess(int processId);
}

public interface IAppInventoryService
{
    Task<IReadOnlyList<DiscoveredApp>> DiscoverAsync(CancellationToken cancellationToken = default);
    IReadOnlyList<DiscoveredApp> GetRunningApps();
    DiscoveredApp? Describe(string executablePath);
}

public interface IIconService
{
    /// <summary>Extracts the executable icon as PNG bytes and caches it. Returns the cached file name.</summary>
    string? CacheIcon(string appId, string executablePath);
    byte[]? LoadIcon(string? iconFile);
    byte[]? ExtractPng(string executablePath);
}

// --- Windowing -----------------------------------------------------------------

public interface IWindowEnumerator
{
    IReadOnlyList<WindowInfo> GetTopLevelWindows(IReadOnlyCollection<int> processIds);
    WindowInfo? Describe(IntPtr handle);
    int GetWindowProcessId(IntPtr handle);

    /// <summary>True while the handle still refers to a live window, visible or not.</summary>
    bool Exists(IntPtr handle);

    /// <summary>The window the user is currently working in, or null if there is none.</summary>
    WindowInfo? GetForegroundWindow();
}

public interface IWindowConcealer
{
    /// <summary>Hides a window and returns the memento needed to restore it, or null on total failure.</summary>
    ConcealedWindow? Conceal(WindowInfo window, string appId, ConcealmentStrategy strategy, bool disableInput);

    /// <summary>Re-applies concealment to a window that fought back. Cheap; called from the watchdog.</summary>
    bool Reconceal(ConcealedWindow record, ConcealmentStrategy strategy, bool disableInput);

    void Restore(ConcealedWindow record, bool bringToFront);

    /// <summary>
    /// Asks the window to close (WM_CLOSE). Posted, never sent, so a hung application cannot block
    /// us, and advisory: an app is free to ignore it.
    /// </summary>
    bool RequestClose(IntPtr handle);

    bool IsStillConcealed(ConcealedWindow record, ConcealmentStrategy strategy);

    /// <summary>False once the window has actually gone away.</summary>
    bool IsWindowAlive(IntPtr handle);
}

public enum WindowEventKind
{
    Created,
    Shown,
    Uncloaked,
    Foreground,
    MinimizeEnd,
}

public sealed class WindowEventArgs : EventArgs
{
    public required IntPtr Handle { get; init; }
    public required WindowEventKind Kind { get; init; }
}

public interface IWindowTracker : IDisposable
{
    event EventHandler<WindowEventArgs>? WindowEvent;
    void Start();
    void Stop();
    bool IsRunning { get; }
}

// --- Locking -------------------------------------------------------------------

public interface ILockManager : IDisposable
{
    event EventHandler<LockStateChangedEventArgs>? LockStateChanged;

    /// <summary>Raised when someone launches or focuses an app that is currently locked.</summary>
    event EventHandler<LockAttemptEventArgs>? LockedAppAccessAttempted;

    IReadOnlyList<AppLockStatus> GetStatuses();
    AppLockStatus GetStatus(string appId);
    bool AnyLocked { get; }

    void Start();
    Task LockAsync(IReadOnlyList<string> appIds, LockReason reason);
    Task UnlockAsync(IReadOnlyList<string> appIds, LockReason reason);
    Task LockAllAsync(LockReason reason);
    Task UnlockAllAsync(LockReason reason);

    /// <summary>Re-hides every window of every locked app. Used after resume and on demand.</summary>
    void EnforceNow();
}

public sealed class LockAttemptEventArgs : EventArgs
{
    public required string AppId { get; init; }
    public required string DisplayName { get; init; }
}

// --- System integration --------------------------------------------------------

public interface IStartupManager
{
    bool IsEnabled { get; }
    void Enable();
    void Disable();
    string? GetConfiguredCommand();
}

public interface IIdleMonitor : IDisposable
{
    event EventHandler? IdleThresholdReached;
    TimeSpan Threshold { get; set; }
    bool Enabled { get; set; }
    TimeSpan GetIdleTime();
    void Start();
}

/// <summary>
/// Starts an application. A seam rather than a call to Process.Start, because "does unlocking
/// reopen what the user was trying to open?" is a question worth answering in a test, and a test
/// that really launched programs would be a test nobody dares run.
/// </summary>
public interface IAppLauncher
{
    /// <summary>Starts <paramref name="executablePath"/>. False if it could not be started.</summary>
    bool Launch(string executablePath);
}

public interface ISessionMonitor : IDisposable
{
    event EventHandler? SessionLocked;
    event EventHandler? SystemResumed;

    /// <summary>
    /// The user is logging off, or the machine is shutting down or restarting.
    ///
    /// Handlers run on borrowed time - Windows waits only a few seconds before it stops asking and
    /// starts killing - so whatever they do has to be quick and has to finish, not be started.
    /// </summary>
    event EventHandler? SessionEnding;

    /// <summary>The machine is about to sleep or hibernate. Same brevity applies.</summary>
    event EventHandler? SystemSuspending;

    void Start();
}

// --- UI marshalling (implemented by the App layer) -----------------------------

public interface IUiDispatcher
{
    void Post(Action action);
    void Send(Action action);
    bool IsOnUiThread { get; }
}
