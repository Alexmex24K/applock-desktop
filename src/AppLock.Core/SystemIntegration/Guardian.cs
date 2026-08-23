using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;

namespace AppLock.Core.SystemIntegration;

/// <summary>
/// The "this shutdown was deliberate" flag shared between AppLock and its watchdog.
///
/// It is a named kernel event, and a named kernel object is destroyed the moment its last handle
/// closes. The watchdog therefore has to hold a handle for the entire time it is waiting: checking
/// only after the parent had exited found nothing at all, so every deliberate shutdown looked like
/// a crash and AppLock relaunched itself. With the watchdog enabled the user simply could not quit.
/// </summary>
public sealed class CleanExitSignal : IDisposable
{
    private readonly EventWaitHandle _handle;

    public CleanExitSignal(string name)
    {
        // An existing event keeps its state: the initial value is ignored when we are not the
        // creator, so opening the flag can never clear a signal somebody else already set.
        _handle = new EventWaitHandle(false, EventResetMode.ManualReset, name, out _);
    }

    public bool IsSignalled => _handle.WaitOne(TimeSpan.Zero);

    public void Signal() => _handle.Set();

    public void Reset() => _handle.Reset();

    public void Dispose() => _handle.Dispose();
}

/// <summary>
/// Optional anti-termination watchdog.
///
/// AppLock relaunches itself as a tiny second process ("--guardian &lt;pid&gt;") that does nothing but
/// wait on the main process handle. If the main process disappears without signalling a clean exit,
/// the guardian restarts it.
///
/// Be honest about what this buys: it is a **speed bump**, not a security boundary. Anyone who can
/// open Task Manager can kill the guardian too, and an administrator can do it in either order.
/// What it does defeat is the casual "End task on AppLock and use Chrome" attempt, because ending
/// AppLock does not reveal anything (windows stay hidden) and the guardian brings enforcement back
/// within a second.
///
/// Guard rails against a runaway respawn loop: at most <see cref="MaxRestarts"/> restarts inside
/// <see cref="RestartWindow"/>.
/// </summary>
public sealed class Guardian : IDisposable
{
    private const string Category = "Guardian";
    private const string CleanExitEventName = @"Local\AppLock.CleanExit.v1";
    private const int MaxRestarts = 5;

    private static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(5);

    public const string GuardianArgument = "--guardian";

    private readonly ILogger _logger;
    private Process? _child;
    private CleanExitSignal? _cleanExit;
    private bool _disposed;

    public Guardian(ILogger logger) => _logger = logger;

    /// <summary>The watchdog's process id. It is no longer a child, so Process is not enough.</summary>
    private int _childId;

    /// <summary>
    /// Whether the watchdog we started is still running. Asked by process id rather than through a
    /// Process object, because a detached watchdog is not ours to hold a handle to.
    /// </summary>
    private bool IsWatchdogAlive()
    {
        if (_child is { HasExited: false })
            return true;

        if (_childId <= 0)
            return false;

        try
        {
            using var watchdog = Process.GetProcessById(_childId);
            return !watchdog.HasExited;
        }
        catch (ArgumentException)
        {
            // No process with that id: it is gone.
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Spawns the watchdog child. Safe to call when one is already running.</summary>
    public void Start()
    {
        if (_disposed || IsWatchdogAlive())
            return;

        try
        {
            // Cleared before spawning the watchdog so a leftover signal from an earlier
            // generation can never suppress a legitimate restart.
            _cleanExit = new CleanExitSignal(CleanExitEventName);
            _cleanExit.Reset();

            var arguments =
                $"{GuardianArgument} {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}";

            // Parented to the shell rather than to AppLock. As an ordinary child it died in the
            // same click as its parent - "End task" ends the tree - so the watchdog guarded against
            // nothing in the one case it exists for. Measured; see docs/07-hardening.md H30.
            var shell = DetachedProcess.FindShellProcessId();
            if (shell > 0)
            {
                var detached = DetachedProcess.Start(
                    AppPaths.ExecutablePath, arguments, shell, _logger);

                if (detached > 0)
                {
                    _childId = detached;
                    _child = null;
                    return;
                }
            }

            // Falling back to a plain child is worse but not nothing: it still covers a crash, and
            // an application that quietly gives up protecting itself would be worse still.
            var startInfo = new ProcessStartInfo
            {
                FileName = AppPaths.ExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(GuardianArgument);
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

            _child = Process.Start(startInfo);
            _childId = _child?.Id ?? 0;
            _logger.Warn(Category,
                $"Watchdog started as an ordinary child (pid {_childId}); ending the task tree will "
                + "take it down too.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _logger.Error(Category, "Could not start the watchdog.", ex);
        }
        catch (System.IO.IOException ex)
        {
            _logger.Error(Category, "Could not start the watchdog.", ex);
        }
    }

    /// <summary>Tells the watchdog that this shutdown is intentional, so it must not restart us.</summary>
    public void SignalCleanExit()
    {
        try
        {
            _cleanExit ??= new CleanExitSignal(CleanExitEventName);
            _cleanExit.Signal();
            _logger.Info(Category, "Clean exit signalled.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException)
        {
            _logger.Warn(Category, "Could not signal a clean exit.", ex);
        }
    }

    /// <summary>
    /// Entry point of the guardian child process. Blocks until the parent exits, then either quits
    /// (clean exit) or relaunches AppLock.
    /// </summary>
    public static int RunAsGuardian(int parentProcessId, ILogger logger)
    {
        logger.Info(Category, $"Guardian attached to pid {parentProcessId}.");

        // Held for the whole wait, so the flag survives the parent's exit and can still be read
        // afterwards. Opening it only once the parent had died was the bug that made every clean
        // shutdown look like a crash.
        using var cleanExit = new CleanExitSignal(CleanExitEventName);

        try
        {
            using var parent = Process.GetProcessById(parentProcessId);
            parent.WaitForExit();
        }
        catch (ArgumentException)
        {
            // The parent was already gone before we attached; fall through to the restart decision.
            logger.Warn(Category, "Parent process was not found at attach time.");
        }

        if (cleanExit.IsSignalled)
        {
            logger.Info(Category, "Parent exited cleanly; guardian stopping.");
            return 0;
        }

        logger.Warn(Category, "Parent terminated unexpectedly.");
        return Restart(logger) ? 0 : 1;
        // Whatever happens, this guardian exits here: the relaunched instance spawns its own,
        // which keeps exactly one watchdog alive instead of a growing chain.
    }

    /// <summary>
    /// Restart throttle. The counter lives in a file because each guardian generation is a fresh
    /// process: an in-memory counter would reset on every restart and never trip.
    /// </summary>
    private static bool Restart(ILogger logger)
    {
        if (!TryRecordRestartAttempt(logger))
            return false;

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = AppPaths.ExecutablePath,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add(StartupManager.SilentArgument);

            using var started = Process.Start(startInfo);
            if (started is null)
            {
                logger.Error(Category, "Restart returned no process.");
                return false;
            }

            logger.Info(Category, $"AppLock restarted (pid {started.Id}).");
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            logger.Error(Category, "Restart failed.", ex);
            return false;
        }
    }

    private static bool TryRecordRestartAttempt(ILogger logger)
    {
        var path = System.IO.Path.Combine(AppPaths.DataDirectory, "guardian-restarts.txt");

        try
        {
            var now = DateTimeOffset.UtcNow;
            var recent = new System.Collections.Generic.List<DateTimeOffset>();

            if (System.IO.File.Exists(path))
            {
                foreach (var line in System.IO.File.ReadAllLines(path))
                {
                    if (DateTimeOffset.TryParse(line, CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind, out var stamp)
                        && now - stamp <= RestartWindow)
                    {
                        recent.Add(stamp);
                    }
                }
            }

            if (recent.Count >= MaxRestarts)
            {
                logger.Error(Category,
                    $"Refusing to restart: {recent.Count} restarts within "
                    + $"{RestartWindow.TotalMinutes:F0} minutes. Something is crashing AppLock repeatedly.");
                return false;
            }

            recent.Add(now);
            System.IO.File.WriteAllLines(path,
                recent.ConvertAll(s => s.ToString("O", CultureInfo.InvariantCulture)));
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // If we cannot read the throttle we still restart once: availability of the lock
            // matters more than a perfect counter.
            logger.Warn(Category, "Restart throttle unavailable; proceeding once.", ex);
            return true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _cleanExit?.Dispose();
        _cleanExit = null;
        _child?.Dispose();
        _child = null;
    }
}
