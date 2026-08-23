using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AppLock.Core.Configuration;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Security;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Kills AppLock the way Task Manager does and looks at what happens to what it was hiding.
///
/// The claim in the documentation is that this fails secure: a killed AppLock leaves the hidden
/// windows hidden, because nothing un-hides them and the state on disk still says locked. The user
/// reports otherwise, so this measures each half of that claim separately rather than trusting it.
///
///   AppLock.Tests.exe --ui-kill &lt;AppLock.exe&gt; [--guardian]
/// </summary>
public static class KillProbe
{
    public static int Run(string appLockExe, bool withGuardian, bool killTree)
    {
        Console.WriteLine();
        Console.WriteLine($"  Killing AppLock from Task Manager (watchdog {(withGuardian ? "on" : "off")})");
        Console.WriteLine("  ------------------------------------------------------");

        if (!File.Exists(appLockExe) || File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine("  ABORT: missing executable, or a real configuration is present.");
            return 2;
        }

        var notepad = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

        Process? app = null;
        Process? guarded = null;

        try
        {
            Provision(notepad, withGuardian);

            guarded = Process.Start(new ProcessStartInfo { FileName = notepad, UseShellExecute = false });
            if (guarded is null || !WaitFor(() => guarded.MainWindowHandle != IntPtr.Zero, 15_000))
                return 1;

            var target = guarded.MainWindowHandle;
            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            var windows = new WindowEnumerator();

            if (!WaitFor(() => !IsVisible(target), 30_000))
            {
                Console.WriteLine("  FAIL: AppLock never hid the window.");
                return 1;
            }

            Console.WriteLine($"    hidden, state on disk says locked: {IsLockedOnDisk()}, "
                              + $"windows written down: {TrackedWindows()}");

            // --- the kill --------------------------------------------------------
            // Only the main process, not the tree. That is what killing it from the Details tab of
            // Task Manager does, and it is the case that matters: the watchdog survives and gets to
            // do its job. Killing the tree removes the watchdog too and tests nothing about it.
            Console.WriteLine(killTree
                ? "  [1] ending the task, watchdog included - what Task Manager's \"End task\" does"
                : "  [1] killing the AppLock process, leaving its watchdog alive");
            app.Kill(entireProcessTree: killTree);
            app.WaitForExit(8000);
            Thread.Sleep(2500);

            Console.WriteLine($"      window still hidden : {!IsVisible(target)}");
            Console.WriteLine($"      state says locked   : {IsLockedOnDisk()}");
            Console.WriteLine($"      the application is still running: {!HasExited(guarded)}");

            var survivedTheKill = !IsVisible(target) && IsLockedOnDisk();

            // --- what someone would actually do next -----------------------------
            // With AppLock dead nothing is re-hiding anything, so the obvious move is to bring the
            // window back - Task Manager's "Switch to" does exactly this. That is the real question
            // behind "it is not locked any more".
            Console.WriteLine("  [2] revealing the window while AppLock is dead");
            _ = ShowWindow(target, SwShow);
            var cloak = 0;
            _ = DwmSetWindowAttribute(target, 14, ref cloak, sizeof(int));
            Thread.Sleep(400);
            Console.WriteLine($"      it came back on screen: {IsVisible(target)}");

            var exposedFrom = Environment.TickCount64;

            // --- and after it comes back ------------------------------------------
            var back = WaitFor(() => Process.GetProcessesByName("AppLock").Length > 0, 20_000);
            Console.WriteLine($"  [3] AppLock came back on its own: {back}");

            var rehidden = back && WaitFor(() => !IsVisible(target), 25_000);
            var exposedFor = (Environment.TickCount64 - exposedFrom) / 1000.0;

            if (back)
            {
                Console.WriteLine(rehidden
                    ? $"  [4] it hid the window again after {exposedFor:F1} s of exposure"
                    : "  [4] FAIL: it came back but left the window on screen");

                Thread.Sleep(2000);
                Console.WriteLine($"      window hidden now   : {!IsVisible(target)}");
                Console.WriteLine($"      state says locked   : {IsLockedOnDisk()}");

                var tracked = TrackedWindows();
                Console.WriteLine($"      windows it is tracking: {tracked} (0 means it lost them)");
                DumpLog();
            }

            var stillHidden = !IsVisible(target);
            var stillLocked = IsLockedOnDisk();

            // --- and the other direction --------------------------------------
            // A watchdog that outlives its parent must still know when to stop. Detaching it from
            // the process tree would be a poor trade if it left a process behind on every clean
            // exit - the user would end up with a graveyard of them.
            Console.WriteLine("  [5] asking AppLock to quit the way the tray menu does");
            RequestQuit();
            var allGone = WaitFor(() => Process.GetProcessesByName("AppLock").Length == 0, 15_000);
            Console.WriteLine(allGone
                ? "      everything exited, watchdog included"
                : $"      FAIL: {Process.GetProcessesByName("AppLock").Length} process(es) left behind");

            var ok = survivedTheKill && stillHidden && stillLocked && rehidden && allGone;
            Console.WriteLine(ok
                ? "  OK: killing AppLock did not reveal anything"
                : "  FAIL: killing AppLock lost the lock");

            return ok ? 0 : 1;
        }
        finally
        {
            foreach (var stray in Process.GetProcessesByName("AppLock"))
                KillQuietly(stray);

            Thread.Sleep(500);
            KillQuietly(guarded);

            foreach (var stray in Process.GetProcessesByName("notepad"))
                KillQuietly(stray);

            app?.Dispose();
            Cleanup();
        }
    }

    private static void Provision(string executable, bool withGuardian)
    {
        var store = new StateStore(new DpapiProtector(), new NullLogger());
        var configuration = new ConfigurationService(store, new NullLogger());

        new PinService(configuration, new RecordingAuditLog()).CreatePin("2468");

        configuration.UpdateSettings(s =>
        {
            s.GuardianEnabled = withGuardian;
            s.StartMinimized = true;
            s.ShowLockScreenOnAttempt = false;
            s.LockAllOnStartup = false;
            s.LockOnAppLaunch = false;
        });

        configuration.AddApp(new AppLock.Core.Models.ProtectedApp
        {
            DisplayName = "notepad",
            ExecutablePath = executable,
            FileName = "notepad.exe",
            IsLocked = true,
        });
    }

    /// <summary>What the persisted state says - the thing a restarted AppLock will read.</summary>
    private static bool IsLockedOnDisk()
    {
        try
        {
            var store = new StateStore(new DpapiProtector(), new NullLogger());
            return new ConfigurationService(store, new NullLogger()).Apps.Any(a => a.IsLocked);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// How many concealed windows AppLock has written down. Zero while an application is still
    /// hidden means it can no longer put that window back - the lock is stuck, not held.
    /// </summary>
    private static int TrackedWindows()
    {
        try
        {
            var store = new StateStore(new DpapiProtector(), new NullLogger());
            return new ConfigurationService(store, new NullLogger())
                .Apps.Sum(a => a.ConcealedWindows.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    /// <summary>What AppLock itself says it did, so a surprise is diagnosable in one run.</summary>
    private static void DumpLog()
    {
        try
        {
            var file = Directory.EnumerateFiles(AppPaths.LogDirectory, "*.log").FirstOrDefault();
            if (file is null)
                return;

            foreach (var line in File.ReadAllLines(file)
                         .Where(l => l.Contains("Adopt", StringComparison.OrdinalIgnoreCase)
                                     || l.Contains("Re-applying", StringComparison.Ordinal)
                                     || l.Contains("Conceal", StringComparison.OrdinalIgnoreCase))
                         .TakeLast(6))
            {
                Console.WriteLine($"      log: {line.Trim()}");
            }
        }
        catch (Exception ex) when (ex is IOException or DirectoryNotFoundException)
        {
        }
    }

    private static bool IsVisible(IntPtr handle) => NativeIsWindowVisible(handle) && !IsCloaked(handle);

    private static bool IsCloaked(IntPtr handle)
    {
        var cloaked = 0;
        _ = DwmGetWindowAttribute(handle, 14, out cloaked, sizeof(int));
        return cloaked != 0;
    }

    private static bool HasExited(Process? process)
    {
        if (process is null)
            return true;

        try
        {
            process.Refresh();
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static void KillQuietly(Process? process)
    {
        if (process is null)
            return;

        try
        {
            process.Refresh();
            if (!process.HasExited)
                process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static void Cleanup()
    {
        try
        {
            if (Directory.Exists(AppPaths.DataDirectory))
                Directory.Delete(AppPaths.DataDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The same named event the tray menu and the installer use.</summary>
    private static void RequestQuit()
    {
        try
        {
            if (!System.Threading.EventWaitHandle.TryOpenExisting(@"Local\AppLock.Quit.v1", out var handle))
                return;

            using (handle)
                handle.Set();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(250);
        }

        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    private static extern bool NativeIsWindowVisible(IntPtr hWnd);

    private const int SwShow = 5;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);
}
