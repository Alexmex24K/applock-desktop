using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;
using AppLock.Core.Models;

namespace AppLock.Core.Locking;

/// <summary>
/// The orchestrator: owns what is locked, applies concealment, re-imposes it when an application
/// fights back, and restores everything on unlock.
///
/// Invariants:
///  - Lock state is persisted on every change, so a crash, a kill or a reboot never silently
///    releases a lock. If AppLock dies while apps are hidden they stay hidden (fail-secure), and
///    the next start re-adopts them.
///  - The process is never touched. Only windows are.
///  - All state mutation happens under a single lock; the WinEvent path is kept allocation-light
///    and never blocks on the UI.
/// </summary>
public sealed class LockManager : ILockManager
{
    private const string Category = "LockManager";

    /// <summary>Minimum gap between two re-concealments of the same window, to damp event storms.</summary>
    private const long ReconcealCooldownMs = 80;

    /// <summary>
    /// Minimum gap between two PIN prompts for the same app. A browser opening several windows,
    /// or spawning one renderer process per tab, must cost the user exactly one prompt.
    /// </summary>
    private const long AccessAttemptCooldownMs = 5_000;

    /// <summary>
    /// How long after an unlock the watchdog ignores this app. Restoring a window is asynchronous
    /// (ShowWindowAsync), so its EVENT_OBJECT_SHOW lands after UnlockAsync has returned; without a
    /// grace period the app would be re-hidden the instant the user unlocked it.
    /// </summary>
    private const long UnlockGraceMs = 3_000;

    /// <summary>How long to let an application act on WM_CLOSE before judging that it will not.</summary>
    private const int CloseGraceMs = 700;

    /// <summary>
    /// How long a lock is treated as "still settling".
    ///
    /// Everything a sweep finds during this window is taken to be a window that already existed -
    /// the user's real windows at the moment of locking, or the ones waiting when AppLock itself
    /// starts up with locks restored from the last session. Turning those away would close the very
    /// work the user asked to hide. Only what turns up afterwards can have been opened under lock.
    /// </summary>
    private const long LockSettleMs = 2_500;

    /// <summary>
    /// How long a turned-away launch counts as "they were trying to open it". Long enough to cover
    /// hunting for the PIN, short enough that an unlock half an hour later is not treated as the
    /// answer to a click nobody remembers making.
    /// </summary>
    private const long LaunchIntentMs = 10 * 60 * 1000;

    /// <summary>
    /// Grace given to an application AppLock itself starts after an unlock. The usual three seconds
    /// are not enough: a browser can take longer than that to put its first window on screen, and
    /// "lock protected apps as soon as they start" would then hide the very window the user just
    /// paid a PIN to see.
    /// </summary>
    private const long LaunchGraceMs = 25_000;

    private const int PidCacheCap = 2048;

    private readonly IConfigurationService _configuration;
    private readonly IProcessMonitor _processes;
    private readonly IWindowEnumerator _windows;
    private readonly IWindowConcealer _concealer;
    private readonly IAppLauncher _launcher;
    private readonly IWindowTracker _tracker;
    private readonly ILogger _logger;
    private readonly IAuditLog _audit;

    private readonly object _gate = new();

    /// <summary>appId -> (hwnd -> memento).</summary>
    private readonly Dictionary<string, Dictionary<IntPtr, ConcealedWindow>> _concealed =
        new(StringComparer.Ordinal);

    /// <summary>pid -> appId, or null when the pid belongs to nothing we protect.</summary>
    private readonly Dictionary<int, string?> _pidToApp = new();

    private readonly Dictionary<IntPtr, long> _lastReconcealTicks = new();

    /// <summary>appId -> last time we asked the user for the PIN, to coalesce bursts.</summary>
    private readonly Dictionary<string, long> _lastAttemptTicks = new(StringComparer.Ordinal);

    /// <summary>Apps with a relaunch-lock task already running, so N processes do not start N tasks.</summary>
    private readonly HashSet<string> _relaunchInFlight = new(StringComparer.Ordinal);

    /// <summary>appId -> moment it was unlocked, to ignore the show events that unlocking causes.</summary>
    private readonly Dictionary<string, long> _unlockGraceTicks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lockSettledTicks = new(StringComparer.Ordinal);

    /// <summary>
    /// When a launch was last turned away, per application.
    ///
    /// Refusing the launch is only half an answer. The user clicked the icon because they wanted the
    /// application; if it was not already running there is nothing left to reveal, so unlocking
    /// would put the PIN in and produce nothing at all. This is the note that says "they were trying
    /// to open it", so the unlock can finish the job they started.
    /// </summary>
    private readonly Dictionary<string, long> _launchBlockedTicks = new(StringComparer.Ordinal);

    private bool _started;
    private bool _disposed;

    public LockManager(
        IConfigurationService configuration,
        IProcessMonitor processes,
        IWindowEnumerator windows,
        IWindowConcealer concealer,
        IWindowTracker tracker,
        ILogger logger,
        IAuditLog audit,
        IAppLauncher launcher)
    {
        _launcher = launcher;
        _configuration = configuration;
        _processes = processes;
        _windows = windows;
        _concealer = concealer;
        _tracker = tracker;
        _logger = logger;
        _audit = audit;
    }

    public event EventHandler<LockStateChangedEventArgs>? LockStateChanged;
    public event EventHandler<LockAttemptEventArgs>? LockedAppAccessAttempted;

    public bool AnyLocked => _configuration.Apps.Any(a => a.IsLocked);

    public void Start()
    {
        if (_started || _disposed)
            return;
        _started = true;

        _tracker.WindowEvent += OnWindowEvent;
        _processes.ProcessStarted += OnProcessStarted;
        _processes.ProcessStopped += OnProcessStopped;
        _configuration.Changed += OnConfigurationChanged;

        _tracker.Start();
        _processes.Start();

        // Re-adopt anything that was locked when we last ran (reboot, crash, or a forced kill).
        AdoptPersistedRecords();

        var previouslyLocked = _configuration.Apps.Where(a => a.IsLocked).Select(a => a.Id).ToArray();
        if (previouslyLocked.Length > 0)
        {
            _logger.Info(Category, $"Re-applying {previouslyLocked.Length} lock(s) persisted from the last session.");
            _ = LockAsync(previouslyLocked, LockReason.Restored);
        }

        _logger.Info(Category, "Started.");
    }

    // --- public operations --------------------------------------------------

    public Task LockAllAsync(LockReason reason) =>
        LockAsync(_configuration.Apps.Where(a => a.ProtectionEnabled).Select(a => a.Id).ToArray(), reason);

    public Task UnlockAllAsync(LockReason reason) =>
        UnlockAsync(_configuration.Apps.Where(a => a.IsLocked).Select(a => a.Id).ToArray(), reason);

    public Task LockAsync(IReadOnlyList<string> appIds, LockReason reason)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        if (appIds.Count == 0)
            return Task.CompletedTask;

        // Concealment verification sleeps up to 300 ms per stubborn window, so never run it on
        // the caller's thread (which is usually the UI).
        return Task.Run(() =>
        {
            var affected = new List<string>();

            foreach (var appId in appIds)
            {
                var app = _configuration.FindById(appId);
                if (app is null || !app.ProtectionEnabled)
                    continue;

                // An explicit lock overrides any lingering post-unlock grace period.
                lock (_gate)
                    _unlockGraceTicks.Remove(appId);

                // An explicit lock hides what the user already had; none of it is new.
                var concealedCount = ConcealApp(app, bornUnderLock: false);
                if (concealedCount > 0)
                    PersistRecords(appId);

                if (!app.IsLocked)
                {
                    _configuration.UpdateApp(appId, a => a.IsLocked = true);
                    affected.Add(appId);
                    _audit.Record(AuditEventType.AppLocked,
                        $"{app.DisplayName} ({concealedCount} window(s), reason={reason})", appId);
                }
                else if (concealedCount > 0)
                {
                    affected.Add(appId);
                }
            }

            if (affected.Count > 0)
                RaiseLockStateChanged(affected, locked: true, reason);
        });
    }

    public Task UnlockAsync(IReadOnlyList<string> appIds, LockReason reason)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        if (appIds.Count == 0)
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            var affected = new List<string>();

            foreach (var appId in appIds)
            {
                var app = _configuration.FindById(appId);
                if (app is null)
                    continue;

                // Clear the locked flag BEFORE restoring. RestoreApp makes the windows visible
                // again, which fires EVENT_OBJECT_SHOW; while the app still read as locked the
                // watchdog re-hid them within ~60 ms and the user was asked for the PIN again,
                // over and over. Observed in the field, see docs/07-hardening.md H5.
                var wasLocked = app.IsLocked;
                if (wasLocked)
                {
                    _configuration.UpdateApp(appId, a =>
                    {
                        a.IsLocked = false;
                        a.ConcealedWindows.Clear();
                    });
                }

                lock (_gate)
                {
                    // The next genuine access attempt must prompt at once rather than be swallowed
                    // as a duplicate of the one just satisfied.
                    _lastAttemptTicks.Remove(appId);
                    _lockSettledTicks.Remove(appId);
                    _unlockGraceTicks[appId] = Environment.TickCount64;
                }

                var restored = RestoreApp(appId, bringToFront: appIds.Count == 1);

                if (wasLocked)
                    _audit.Record(AuditEventType.AppUnlocked, $"{app.DisplayName} (reason={reason})", appId);

                if (wasLocked && restored == 0)
                    ReopenIfTheLaunchWasBlocked(app);

                affected.Add(appId);
            }

            if (affected.Count > 0)
                RaiseLockStateChanged(affected, locked: false, reason);
        });
    }

    public void EnforceNow()
    {
        foreach (var app in _configuration.Apps.Where(a => a.IsLocked))
        {
            var strategy = app.StrategyOverride ?? _configuration.Settings.ConcealmentStrategy;
            var disableInput = _configuration.Settings.DisableWindowInput;

            ConcealedWindow[] held;
            lock (_gate)
            {
                held = _concealed.TryGetValue(app.Id, out var map)
                    ? map.Values.ToArray()
                    : Array.Empty<ConcealedWindow>();
            }

            // A suspend/resume cycle restarts DWM and can drop our cloak, and some applications
            // re-show themselves on wake. Verify every window we are holding before assuming the
            // concealment survived.
            foreach (var record in held)
            {
                if (_concealer.IsStillConcealed(record, strategy))
                    continue;

                _logger.Warn(Category, $"'{app.DisplayName}' was exposed again; re-imposing.");
                _concealer.Reconceal(record, strategy, disableInput);
            }

            // Then pick up anything new that appeared while we were not watching.
            if (ConcealApp(app) > 0)
                PersistRecords(app.Id);
        }
    }

    public IReadOnlyList<AppLockStatus> GetStatuses()
    {
        var apps = _configuration.Apps;
        if (apps.Count == 0)
            return Array.Empty<AppLockStatus>();

        // One process-table read and ONE window enumeration for the whole list. Building each
        // status independently meant a full EnumWindows sweep per protected application, every
        // refresh tick, while the main window was open.
        var snapshot = _processes.Snapshot();
        var processesByApp = new Dictionary<string, IReadOnlyList<ProcessInfo>>(apps.Count, StringComparer.Ordinal);
        var pids = new HashSet<int>();

        foreach (var app in apps)
        {
            var processes = AppLock.Core.Processes.ProcessMatching.Find(snapshot, app.Identity);
            processesByApp[app.Id] = processes;
            foreach (var process in processes)
                pids.Add(process.ProcessId);
        }

        var windowsByPid = new Dictionary<int, int>();
        if (pids.Count > 0)
        {
            foreach (var window in _windows.GetTopLevelWindows(pids))
            {
                windowsByPid.TryGetValue(window.ProcessId, out var count);
                windowsByPid[window.ProcessId] = count + 1;
            }
        }

        var statuses = new AppLockStatus[apps.Count];
        for (var i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var processes = processesByApp[app.Id];
            var windowCount = processes.Sum(p => windowsByPid.TryGetValue(p.ProcessId, out var c) ? c : 0);
            statuses[i] = BuildStatus(app, processes, windowCount);
        }

        return statuses;
    }

    public AppLockStatus GetStatus(string appId)
    {
        var app = _configuration.FindById(appId);
        return app is null
            ? new AppLockStatus { AppId = appId, Resolution = AppResolutionState.Unresolved }
            : BuildStatus(app);
    }

    private AppLockStatus BuildStatus(ProtectedApp app)
    {
        var processes = _processes.FindProcesses(app.Identity);
        var pids = processes.Select(p => p.ProcessId).ToArray();
        var windowCount = pids.Length == 0 ? 0 : _windows.GetTopLevelWindows(pids).Count;
        return BuildStatus(app, processes, windowCount);
    }

    private AppLockStatus BuildStatus(ProtectedApp app, IReadOnlyList<ProcessInfo> processes, int windowCount)
    {
        int concealedCount;
        bool degraded;
        lock (_gate)
        {
            var records = _concealed.TryGetValue(app.Id, out var map) ? map.Values.ToArray() : Array.Empty<ConcealedWindow>();
            concealedCount = records.Length;
            degraded = records.Any(r => !r.Verified);
        }

        var resolution = ResolveState(app, processes);

        return new AppLockStatus
        {
            AppId = app.Id,
            IsLocked = app.IsLocked,
            IsRunning = processes.Count > 0,
            ProcessCount = processes.Count,
            // While locked the windows are hidden, so the enumerator no longer sees them:
            // report what we are holding instead, which is the number the user cares about.
            WindowCount = app.IsLocked ? concealedCount : windowCount,
            RequiresElevation = processes.Any(p => p.IsInaccessible),
            ConcealmentDegraded = degraded,
            Resolution = resolution,
        };
    }

    private static AppResolutionState ResolveState(ProtectedApp app, IReadOnlyList<ProcessInfo> processes)
    {
        if (System.IO.File.Exists(app.ExecutablePath))
            return AppResolutionState.Resolved;

        return processes.Count > 0 ? AppResolutionState.MovedButMatched : AppResolutionState.Unresolved;
    }

    // --- concealment --------------------------------------------------------

    /// <param name="bornUnderLock">
    /// True when the caller already knows these windows cannot predate the lock - the relaunch
    /// path, which only runs because a process appeared *after* the app was locked. Null leaves it
    /// to the settle heuristic, which is all a periodic sweep can honestly say.
    /// </param>
    private int ConcealApp(ProtectedApp app, bool? bornUnderLock = null)
    {
        var strategy = app.StrategyOverride ?? _configuration.Settings.ConcealmentStrategy;
        var disableInput = _configuration.Settings.DisableWindowInput;

        // The sweep and the window hook race each other, and the sweep often wins: by the time the
        // hook reports a new window, the sweep has already concealed it and the hook treats it as
        // one it knows. So the sweep has to recognise a window born under lock too - but only once
        // the lock has settled, or it would mistake the user's own windows for intruders.
        var known = HasLockSettled(app.Id);
        var settled = bornUnderLock ?? known;
        var turnAway = settled && _configuration.Settings.BlockNewWindowsWhileLocked;

        var processes = _processes.FindProcesses(app.Identity);
        if (processes.Count == 0)
            return 0;

        if (processes.Any(p => p.IsInaccessible))
        {
            _audit.Record(AuditEventType.ElevationRequired,
                $"{app.DisplayName} runs at a higher integrity level; AppLock must be elevated to manage it.",
                app.Id);
        }

        var pids = processes.Select(p => p.ProcessId).ToArray();
        var windows = _windows.GetTopLevelWindows(pids);
        var concealed = 0;

        foreach (var window in windows)
        {
            lock (_gate)
            {
                if (_concealed.TryGetValue(app.Id, out var existing) && existing.ContainsKey(window.Handle))
                    continue;
            }

            var record = _concealer.Conceal(window, app.Id, strategy, disableInput);
            if (record is null)
                continue;

            record.CreatedWhileLocked = settled;

            lock (_gate)
            {
                if (!_concealed.TryGetValue(app.Id, out var map))
                    _concealed[app.Id] = map = new Dictionary<IntPtr, ConcealedWindow>();
                map[window.Handle] = record;
            }

            concealed++;
            _audit.Record(AuditEventType.WindowConcealed, window.Title, app.Id);

            if (turnAway)
                _ = TurnAwayNewWindowAsync(app.Id, app.DisplayName, window.Handle, window.Title);
        }

        return concealed;
    }

    /// <summary>
    /// Starts an application whose launch AppLock refused while it was locked.
    ///
    /// Only when there was nothing to restore, which is the case that used to end in nothing
    /// happening: the application was not running, the user clicked its icon, AppLock closed the
    /// window that opened, and then the PIN revealed an application that no longer existed. If
    /// windows came back, the user has what they asked for and nothing needs starting.
    /// </summary>
    private void ReopenIfTheLaunchWasBlocked(ProtectedApp app)
    {
        lock (_gate)
        {
            if (!_launchBlockedTicks.TryGetValue(app.Id, out var blockedAt))
                return;

            _launchBlockedTicks.Remove(app.Id);

            if (Environment.TickCount64 - blockedAt > LaunchIntentMs)
                return;

            // The application gets room to put its first window up without "lock on launch"
            // grabbing it back.
            _unlockGraceTicks[app.Id] = Environment.TickCount64 + LaunchGraceMs - UnlockGraceMs;
        }

        if (_processes.FindProcesses(app.Identity).Count > 0)
        {
            // Still running after all - it had windows we could not see rather than none at all.
            _logger.Info(Category, $"'{app.DisplayName}' is already running; not starting a second copy.");
            return;
        }

        if (!_launcher.Launch(app.ExecutablePath))
        {
            _logger.Warn(Category,
                $"'{app.DisplayName}' was unlocked after a blocked launch, but could not be started.");
            return;
        }

        _audit.Record(AuditEventType.AppUnlocked,
            $"{app.DisplayName} reopened after the PIN (its launch had been blocked)", app.Id);
    }

    /// <returns>How many windows were actually put back on screen.</returns>
    private int RestoreApp(string appId, bool bringToFront)
    {
        ConcealedWindow[] records;
        lock (_gate)
        {
            if (!_concealed.Remove(appId, out var map))
                return 0;
            records = map.Values.ToArray();
        }

        var discardStrays = _configuration.Settings.DiscardWindowsOpenedWhileLocked;
        var restored = 0;

        // Restore the largest window last so it ends up on top for the user.
        foreach (var record in records.OrderBy(r => (long)r.OriginalWidth * r.OriginalHeight))
        {
            try
            {
                // Restored first in every case: if the application declines to close, the window
                // ends up visible rather than stranded invisible, which is the safe failure.
                _concealer.Restore(record, bringToFront && !record.CreatedWhileLocked);

                if (!discardStrays || !record.CreatedWhileLocked)
                {
                    // Only windows that stay on screen count as restored. The ones born under lock
                    // are about to be closed again, so they must not make an application look like
                    // it came back when nothing did.
                    restored++;
                    continue;
                }

                if (_concealer.RequestClose(record.Handle))
                {
                    _audit.Record(AuditEventType.WindowDiscarded,
                        $"opened while locked: {record.Title}", appId);
                }
            }
            catch (Exception ex)
            {
                _logger.Error(Category, $"Failed to restore a window of app {appId}.", ex);
            }
        }

        return restored;
    }

    // --- event handlers -----------------------------------------------------

    private void OnWindowEvent(object? sender, WindowEventArgs e)
    {
        if (_disposed)
            return;

        var pid = _windows.GetWindowProcessId(e.Handle);
        if (pid <= 0)
            return;

        var app = ResolveApp(pid);
        if (app is null || !app.ProtectionEnabled)
            return;

        // Windows reappearing because the user just unlocked must not be re-hidden, and must not
        // trip LockOnAppLaunch either.
        if (IsWithinUnlockGrace(app.Id))
            return;

        var strategy = app.StrategyOverride ?? _configuration.Settings.ConcealmentStrategy;
        var disableInput = _configuration.Settings.DisableWindowInput;

        ConcealedWindow? known;
        lock (_gate)
        {
            known = _concealed.TryGetValue(app.Id, out var map) && map.TryGetValue(e.Handle, out var found)
                ? found
                : null;

            if (!ShouldAct(e.Handle))
                return;
        }

        if (!app.IsLocked)
        {
            // "Lock protected apps as soon as they start" (requirement 5). Driving it from the
            // window event instead of only from the process poll cuts the exposure from up to two
            // seconds down to the time it takes to paint the first frame.
            if (_configuration.Settings.LockOnAppLaunch)
                _ = LockAsync(new[] { app.Id }, LockReason.AppLaunched);

            return;
        }

        if (known is not null)
        {
            // A window we already hid has come back (Task Manager "Switch to", the app re-showing
            // itself, a virtual-desktop change). Re-impose immediately.
            if (_concealer.IsStillConcealed(known, strategy))
                return;

            _concealer.Reconceal(known, strategy, disableInput);
            _logger.Debug(Category, $"Re-concealed a window of '{app.DisplayName}' after {e.Kind}.");
            return;
        }

        // A brand-new window of a locked app: a popup, a dialog, or the app being relaunched.
        var info = _windows.Describe(e.Handle);
        if (info is null || !info.IsVisible)
            return;

        var record = _concealer.Conceal(info, app.Id, strategy, disableInput);
        if (record is null)
            return;

        // Born after the lock: the user never saw it, so it can be discarded on unlock instead of
        // surfacing as a stray empty window.
        record.CreatedWhileLocked = true;

        lock (_gate)
        {
            if (!_concealed.TryGetValue(app.Id, out var map))
                _concealed[app.Id] = map = new Dictionary<IntPtr, ConcealedWindow>();
            map[e.Handle] = record;
        }

        PersistRecords(app.Id);
        _audit.Record(AuditEventType.WindowConcealed, $"new window: {info.Title}", app.Id);
        RaiseAccessAttempt(app);

        if (_configuration.Settings.BlockNewWindowsWhileLocked)
            _ = TurnAwayNewWindowAsync(app.Id, app.DisplayName, e.Handle, info.Title);
    }

    /// <summary>
    /// Sends a window born under lock away again.
    ///
    /// Concealing alone was not enough. Clicking a locked application's icon still opened something
    /// - a fresh browser window, say - and AppLock only made it invisible, so the launch had
    /// happened and an empty window was waiting for the unlock. Closing it means the click achieves
    /// nothing, which is what "locked" is supposed to mean.
    ///
    /// It is deliberately narrow: only windows created *after* the lock, only that window, never
    /// the process. Whatever the application was already doing - playing audio, downloading,
    /// rendering - carries on untouched, which is the entire premise of hiding instead of killing.
    /// </summary>
    private async Task TurnAwayNewWindowAsync(string appId, string appName, IntPtr handle, string title)
    {
        try
        {
            // Concealed first, closed second, so nothing flashes on screen in between.
            if (!_concealer.RequestClose(handle))
                return;

            // WM_CLOSE is posted, not sent: give the application a moment to act on it before
            // deciding whether it did.
            await Task.Delay(CloseGraceMs).ConfigureAwait(false);

            if (_concealer.IsWindowAlive(handle))
            {
                // It refused - a browser asking "close 3 tabs?", or an app that ignores WM_CLOSE.
                // The window stays hidden and will be dealt with at unlock, as before.
                _logger.Info(Category,
                    $"'{appName}' kept a window opened while locked; leaving it concealed.");
                return;
            }

            lock (_gate)
            {
                if (_concealed.TryGetValue(appId, out var map))
                    map.Remove(handle);
            }

            lock (_gate)
                _launchBlockedTicks[appId] = Environment.TickCount64;

            PersistRecords(appId);
            _audit.Record(AuditEventType.WindowDiscarded, $"blocked while locked: {title}", appId);
            _logger.Info(Category, $"Turned away a window '{appName}' opened while locked.");
        }
        catch (Exception ex)
        {
            _logger.Error(Category, $"Failed to turn away a new window of '{appName}'.", ex);
        }
    }

    /// <summary>
    /// False while a lock is still being imposed, true once it has been in place long enough that
    /// anything newly appearing must have been opened after it. The clock starts the first time a
    /// concealment pass runs for the app, which covers both an explicit lock and a lock restored at
    /// startup without either of them having to remember to say so.
    /// </summary>
    private bool HasLockSettled(string appId)
    {
        lock (_gate)
        {
            if (_lockSettledTicks.TryGetValue(appId, out var since))
                return Environment.TickCount64 - since > LockSettleMs;

            _lockSettledTicks[appId] = Environment.TickCount64;
            return false;
        }
    }

    /// <summary>True while an app is inside its post-unlock grace period.</summary>
    private bool IsWithinUnlockGrace(string appId)
    {
        lock (_gate)
        {
            if (!_unlockGraceTicks.TryGetValue(appId, out var unlockedAt))
                return false;

            if (Environment.TickCount64 - unlockedAt < UnlockGraceMs)
                return true;

            _unlockGraceTicks.Remove(appId);
            return false;
        }
    }

    /// <summary>Rate limiter for one window. Must be called while holding <see cref="_gate"/>.</summary>
    private bool ShouldAct(IntPtr handle)
    {
        var now = Environment.TickCount64;
        if (_lastReconcealTicks.TryGetValue(handle, out var last) && now - last < ReconcealCooldownMs)
            return false;

        _lastReconcealTicks[handle] = now;

        if (_lastReconcealTicks.Count > PidCacheCap)
        {
            var stale = _lastReconcealTicks.Where(kv => now - kv.Value > 60_000).Select(kv => kv.Key).ToArray();
            foreach (var key in stale)
                _lastReconcealTicks.Remove(key);
        }

        return true;
    }

    private void OnProcessStarted(object? sender, ProcessLifecycleEventArgs e)
    {
        if (_disposed)
            return;

        var app = MatchApp(e.Process.ExecutablePath, e.Process.CompanyName, e.Process.ProductName);
        if (app is null || !app.ProtectionEnabled)
            return;

        lock (_gate)
            _pidToApp[e.Process.ProcessId] = app.Id;

        if (IsWithinUnlockGrace(app.Id))
            return;

        var settings = _configuration.Settings;

        // Requirement 8 and success criteria 10-12: a protected app that was locked comes back
        // locked, and optionally any protected app locks itself the moment it starts.
        var shouldLock = (app.IsLocked && settings.ReLockOnRelaunch) || settings.LockOnAppLaunch;
        if (!shouldLock)
            return;

        // Chromium starts one renderer process per tab, and every one of them matches the same
        // executable path. Without this guard, opening ten tabs started ten identical lock tasks.
        lock (_gate)
        {
            if (!_relaunchInFlight.Add(app.Id))
            {
                _logger.Debug(Category,
                    $"'{app.DisplayName}' already has a lock task in flight; pid {e.Process.ProcessId} folded into it.");
                return;
            }
        }

        _logger.Info(Category, $"'{app.DisplayName}' launched (pid {e.Process.ProcessId}); applying lock.");

        _ = Task.Run(async () =>
        {
            var concealed = 0;
            try
            {
                // Give the app a moment to create its main window; the WinEvent hook catches
                // anything that appears later, this just shortens the exposure of the first frame.
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    // Re-checked every iteration, not just on entry. This loop lives for up to
                    // 1.5 s; if the user unlocks while it runs, carrying on would re-hide the very
                    // windows the unlock just restored and silently re-lock the app - which is
                    // exactly what happened in the field.
                    if (IsWithinUnlockGrace(app.Id))
                    {
                        _logger.Info(Category,
                            $"'{app.DisplayName}' was unlocked while its relaunch lock was pending; abandoning it.");
                        return;
                    }

                    // This loop only exists because the process appeared after the lock, so its
                    // windows are new by definition - no heuristic needed.
                    concealed = ConcealApp(app, bornUnderLock: true);
                    if (concealed > 0)
                        break;
                    await Task.Delay(150).ConfigureAwait(false);
                }

                if (IsWithinUnlockGrace(app.Id))
                    return;

                if (concealed > 0)
                    PersistRecords(app.Id);

                if (!app.IsLocked)
                {
                    _configuration.UpdateApp(app.Id, a => a.IsLocked = true);
                    RaiseLockStateChanged(new[] { app.Id }, locked: true,
                        settings.LockOnAppLaunch ? LockReason.AppLaunched : LockReason.AppRelaunched);
                }

                // Only prompt when this launch actually put a window on screen. A helper or
                // renderer process owns no top-level window, and prompting for it asked the user
                // for the PIN over and over with nothing visible to unlock.
                if (concealed > 0)
                    RaiseAccessAttempt(app);
            }
            finally
            {
                lock (_gate)
                    _relaunchInFlight.Remove(app.Id);
            }
        });
    }

    private void OnProcessStopped(object? sender, ProcessLifecycleEventArgs e)
    {
        var affected = new List<string>();

        lock (_gate)
        {
            _pidToApp.Remove(e.Process.ProcessId);

            // Drop mementos for windows that died with the process; their handles are invalid and
            // keeping them would make the UI report phantom windows.
            foreach (var (appId, map) in _concealed)
            {
                var dead = map.Where(kv => kv.Value.ProcessId == e.Process.ProcessId)
                    .Select(kv => kv.Key)
                    .ToArray();

                if (dead.Length == 0)
                    continue;

                foreach (var handle in dead)
                    map.Remove(handle);

                affected.Add(appId);
            }
        }

        foreach (var appId in affected)
            PersistRecords(appId);
    }

    private void OnConfigurationChanged(object? sender, EventArgs e)
    {
        // Executable paths may have been edited; drop the resolution cache.
        lock (_gate)
            _pidToApp.Clear();
    }

    // --- persistence of concealment records ---------------------------------

    /// <summary>
    /// Writes the current mementos for one app into the configuration.
    ///
    /// Without this, killing AppLock while applications are hidden would strand them: an already
    /// hidden window has no WS_VISIBLE, so WindowEnumerator cannot see it, and the next instance
    /// would have nothing to restore even with the correct PIN.
    /// </summary>
    private void PersistRecords(string appId)
    {
        List<ConcealedWindow> snapshot;
        lock (_gate)
        {
            snapshot = _concealed.TryGetValue(appId, out var map)
                ? map.Values.ToList()
                : new List<ConcealedWindow>();
        }

        _configuration.UpdateApp(appId, a => a.ConcealedWindows = snapshot);
    }

    /// <summary>
    /// Re-attaches to windows a previous instance concealed. Each handle is validated twice: the
    /// window must still exist, and its process must still be the configured application - PIDs
    /// and window handles are both recycled by Windows, so a stale record must never be adopted.
    /// </summary>
    private void AdoptPersistedRecords()
    {
        foreach (var app in _configuration.Apps)
        {
            if (!app.IsLocked || app.ConcealedWindows.Count == 0)
                continue;

            var adopted = new Dictionary<IntPtr, ConcealedWindow>();

            foreach (var record in app.ConcealedWindows)
            {
                if (!_windows.Exists(record.Handle))
                    continue;

                var pid = _windows.GetWindowProcessId(record.Handle);
                if (pid <= 0)
                    continue;

                if (!app.Identity.MatchesPath(ResolveProcessPath(pid)))
                    continue;

                adopted[record.Handle] = record;
            }

            lock (_gate)
                _concealed[app.Id] = adopted;

            _logger.Info(Category,
                $"Adopted {adopted.Count} of {app.ConcealedWindows.Count} persisted window(s) "
                + $"for '{app.DisplayName}'.");

            if (adopted.Count != app.ConcealedWindows.Count)
                PersistRecords(app.Id);
        }
    }

    // --- resolution ---------------------------------------------------------

    private ProtectedApp? ResolveApp(int pid)
    {
        lock (_gate)
        {
            if (_pidToApp.TryGetValue(pid, out var cachedId))
                return cachedId is null ? null : _configuration.FindById(cachedId);
        }

        var process = _processes.GetProcess(pid);
        var app = MatchApp(ResolveProcessPath(pid), process?.CompanyName, process?.ProductName);

        lock (_gate)
        {
            if (_pidToApp.Count > PidCacheCap)
                _pidToApp.Clear();
            _pidToApp[pid] = app?.Id;
        }

        return app;
    }

    /// <summary>
    /// Process table first (cheap, already cached), then a direct query for processes that started
    /// since the last poll - the window hook routinely fires before the 2 s process tick.
    /// </summary>
    private string? ResolveProcessPath(int pid)
    {
        var path = _processes.GetProcess(pid)?.ExecutablePath;
        return string.IsNullOrEmpty(path) ? NativeMethods.TryGetProcessImagePath(pid) : path;
    }

    private ProtectedApp? MatchApp(string? executablePath, string? company, string? product)
    {
        if (string.IsNullOrEmpty(executablePath))
            return null;

        var apps = _configuration.Apps;

        foreach (var app in apps)
        {
            if (app.Identity.MatchesPath(executablePath))
                return app;
        }

        // Fallback only for apps whose configured binary has disappeared (an update moved it).
        foreach (var app in apps)
        {
            if (System.IO.File.Exists(app.ExecutablePath))
                continue;
            if (app.Identity.MatchesMetadata(executablePath, company, product))
                return app;
        }

        return null;
    }

    // --- notifications ------------------------------------------------------

    private void RaiseLockStateChanged(IReadOnlyList<string> appIds, bool locked, LockReason reason)
    {
        try
        {
            LockStateChanged?.Invoke(this, new LockStateChangedEventArgs
            {
                AppIds = appIds,
                Locked = locked,
                Reason = reason,
            });
        }
        catch (Exception ex)
        {
            _logger.Error(Category, "A LockStateChanged subscriber threw.", ex);
        }
    }

    private void RaiseAccessAttempt(ProtectedApp app)
    {
        if (!_configuration.Settings.ShowLockScreenOnAttempt)
            return;

        // The app may have been unlocked while this attempt was queued behind a Task.Run.
        if (!app.IsLocked)
            return;

        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (_lastAttemptTicks.TryGetValue(app.Id, out var last)
                && now - last < AccessAttemptCooldownMs)
            {
                return;
            }

            _lastAttemptTicks[app.Id] = now;
        }

        try
        {
            LockedAppAccessAttempted?.Invoke(this, new LockAttemptEventArgs
            {
                AppId = app.Id,
                DisplayName = app.DisplayName,
            });
        }
        catch (Exception ex)
        {
            _logger.Error(Category, "A LockedAppAccessAttempted subscriber threw.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _tracker.WindowEvent -= OnWindowEvent;
        _processes.ProcessStarted -= OnProcessStarted;
        _processes.ProcessStopped -= OnProcessStopped;
        _configuration.Changed -= OnConfigurationChanged;

        // Deliberately does NOT restore concealed windows. Shutting AppLock down - including being
        // killed from Task Manager - must not be a way to reveal locked applications. They stay
        // hidden and the next start re-adopts them from the persisted state.
        _logger.Info(Category, "Disposed; locked windows intentionally left concealed.");
    }
}
