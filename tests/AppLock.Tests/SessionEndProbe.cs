using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using AppLock.Core.Configuration;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Security;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Tells a running AppLock that the session is ending, and checks that everything gets locked.
///
/// The honest way to test this would be to log off or suspend the machine, which is not something
/// to do to somebody's working computer. So the probe sends the message Windows itself sends -
/// WM_QUERYENDSESSION - straight to the hidden window inside AppLock that listens for it. Same
/// handler, same code path, nobody's session disturbed.
///
///   AppLock.Tests.exe --ui-session &lt;AppLock.exe&gt; [output-dir]
/// </summary>
public static class SessionEndProbe
{
    private const int WmQueryEndSession = 0x0011;
    private const int EndSessionLogoff = unchecked((int)0x80000000);

    public static int Run(string appLockExe, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("  Ending the session with applications open");
        Console.WriteLine("  -----------------------------------------");

        if (!File.Exists(appLockExe) || File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine("  ABORT: missing executable, or a real configuration is present.");
            return 2;
        }

        Directory.CreateDirectory(outputDir);

        var notepad = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

        Process? app = null;
        Process? guarded = null;

        try
        {
            // Protected but deliberately NOT locked: the point is that leaving the machine is what
            // locks it.
            Provision();

            guarded = Process.Start(new ProcessStartInfo { FileName = notepad, UseShellExecute = false });
            if (guarded is null || !WaitFor(() => guarded.MainWindowHandle != IntPtr.Zero, 15_000))
            {
                Console.WriteLine("  FAIL: the application under test did not start.");
                return 1;
            }

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            var windows = new WindowEnumerator();
            Thread.Sleep(6000);

            var visibleBefore = VisibleWindows(windows, notepad);
            var lockedBefore = IsLockedOnDisk();
            Console.WriteLine($"    before: visible windows {visibleBefore}, marked locked {lockedBefore}");

            if (visibleBefore == 0 || lockedBefore)
            {
                Console.WriteLine("  FAIL: it was already locked, so the test proves nothing.");
                return 1;
            }

            // --- the message Windows sends when the user logs off ----------------
            var listener = FindBroadcastWindow(app.Id);
            if (listener == IntPtr.Zero)
            {
                Console.WriteLine("  FAIL: could not find the window that listens for session events.");
                return 1;
            }

            Console.WriteLine("    sending WM_QUERYENDSESSION (logoff) to AppLock");
            SendMessage(listener, WmQueryEndSession, IntPtr.Zero, new IntPtr(EndSessionLogoff));

            WaitFor(() => VisibleWindows(windows, notepad) == 0 && IsLockedOnDisk(), 15_000);

            var visibleAfter = VisibleWindows(windows, notepad);
            var lockedAfter = IsLockedOnDisk();
            var stillRunning = !HasExited(guarded);

            Console.WriteLine($"    after : visible windows {visibleAfter}, marked locked {lockedAfter}");
            Console.WriteLine($"    the application is still running: {stillRunning}");

            var ok = visibleAfter == 0 && lockedAfter && stillRunning;
            Console.WriteLine(ok
                ? "  OK: leaving the machine hid everything, wrote it down, and killed nothing"
                : "  FAIL: the session ending did not lock what was open");

            return ok ? 0 : 1;
        }
        finally
        {
            KillQuietly(guarded);
            UiDemo.ShutDownForProbe(app);

            foreach (var stray in Process.GetProcessesByName("notepad"))
                KillQuietly(stray);
        }
    }

    /// <summary>One protected application, unlocked, and the session-end setting on.</summary>
    private static void Provision()
    {
        var store = new StateStore(new DpapiProtector(), new NullLogger());
        var configuration = new ConfigurationService(store, new NullLogger());

        new PinService(configuration, new RecordingAuditLog()).CreatePin("2468");

        configuration.UpdateSettings(s =>
        {
            s.GuardianEnabled = false;
            s.StartMinimized = false;
            s.ShowLockScreenOnAttempt = false;
            s.LockAllOnSessionEnd = true;
            s.LockOnAppLaunch = false;
            s.LockAllOnStartup = false;
        });

        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

        configuration.AddApp(new AppLock.Core.Models.ProtectedApp
        {
            DisplayName = "notepad",
            ExecutablePath = path,
            FileName = "notepad.exe",
            IsLocked = false,
        });
    }

    /// <summary>Reads the persisted state, which is what the next session will read.</summary>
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
    /// The hidden window SystemEvents creates to receive broadcasts. Its class name is generated
    /// per process, so it is matched by prefix rather than looked up by name.
    /// </summary>
    private static IntPtr FindBroadcastWindow(int processId)
    {
        var found = IntPtr.Zero;

        EnumWindows((handle, _) =>
        {
            _ = GetWindowThreadProcessId(handle, out var pid);
            if (pid != processId)
                return true;

            var className = new StringBuilder(256);
            _ = GetClassName(handle, className, className.Capacity);

            if (!className.ToString().StartsWith(".NET-BroadcastEventWindow", StringComparison.Ordinal))
                return true;

            found = handle;
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static int VisibleWindows(WindowEnumerator windows, string executable)
    {
        var name = Path.GetFileNameWithoutExtension(executable);
        var pids = Process.GetProcessesByName(name).Select(p => p.Id).ToArray();
        return pids.Length == 0 ? 0 : windows.GetTopLevelWindows(pids).Count(w => w.IsVisible && !w.IsCloaked);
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
        finally
        {
            process.Dispose();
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

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr handle, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr handle, StringBuilder text, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
}
