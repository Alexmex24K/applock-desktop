using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Hosting;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Locks an application that is already running, then launches it again the way clicking its icon
/// would, and checks that nothing appears.
///
/// This is the case the user reported: a locked browser still opened a window when its icon was
/// clicked. AppLock hid it immediately, so nobody saw it, but the launch had succeeded and an empty
/// window was waiting for the unlock. Concealment alone cannot answer that; only closing can.
///
///   AppLock.Tests.exe --ui-relaunch &lt;AppLock.exe&gt; [output-dir]
/// </summary>
public static class RelaunchProbe
{
    public static int Run(string appLockExe, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("  Relaunching a locked application");
        Console.WriteLine("  --------------------------------");

        if (!File.Exists(appLockExe) || File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine("  ABORT: missing executable, or a real configuration is present.");
            return 2;
        }

        Directory.CreateDirectory(outputDir);

        var notepad = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

        Process? app = null;
        Process? first = null;
        Process? second = null;

        try
        {
            // notepad is the first candidate the helper locks.
            UiDemo.ProvisionForProbe(1);

            // Running before AppLock starts, so AppLock conceals it on startup.
            first = Process.Start(new ProcessStartInfo { FileName = notepad, UseShellExecute = false });
            if (first is null || !WaitFor(() => first.MainWindowHandle != IntPtr.Zero, 15_000))
            {
                Console.WriteLine("  FAIL: the application under test did not start.");
                return 1;
            }

            Console.WriteLine($"    it is running with a visible window (pid {first.Id})");

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            var windows = new WindowEnumerator();

            if (!WaitFor(() => VisibleWindows(windows, notepad) == 0, 30_000))
            {
                Console.WriteLine("  FAIL: AppLock never hid the window it was told to lock.");
                return 1;
            }

            Console.WriteLine("    AppLock hid it, and the process is still alive: "
                              + $"{!HasExited(first)}");

            // --- the reported case: launch it again ------------------------------
            Console.WriteLine("    launching it again, the way clicking its icon would");
            second = Process.Start(new ProcessStartInfo { FileName = notepad, UseShellExecute = false });

            // Waiting on the outcome, not on a stopwatch. The sweep runs every two seconds, the
            // lock has to have settled, and the application is given time to act on the close - a
            // fixed sleep made this pass or fail depending on where in that cycle it landed.
            WaitFor(() => Process.GetProcessesByName("notepad").Length == 1, 15_000);

            var visible = VisibleWindows(windows, notepad);
            var processes = Process.GetProcessesByName("notepad").Length;
            var stillPlaying = !HasExited(first);

            // The discriminating check. "Nothing visible" was already true before this feature -
            // the window was concealed the instant it appeared - so on its own it proves nothing.
            // A window that is really turned away takes its process with it, because that process
            // has nothing left to show; a merely concealed one leaves the process running.
            var noGhost = processes == 1;

            Console.WriteLine($"    visible windows afterwards : {visible}");
            Console.WriteLine($"    processes left             : {processes} (1 = only the original)");
            Console.WriteLine($"    the original is still alive: {stillPlaying}");
            DumpLog();

            var ok = visible == 0 && noGhost && stillPlaying;
            Console.WriteLine(ok
                ? "  OK: the relaunch achieved nothing, and what was already running was untouched"
                : "  FAIL: the relaunch left a window behind, or disturbed what was running");

            return ok ? 0 : 1;
        }
        finally
        {
            KillQuietly(second);
            KillQuietly(first);
            UiDemo.ShutDownForProbe(app);

            // AppLock leaves locked windows hidden on purpose; nothing of ours should survive.
            foreach (var stray in Process.GetProcessesByName("notepad"))
                KillQuietly(stray);
        }
    }

    /// <summary>How many top-level windows the application currently shows on screen.</summary>
    private static int VisibleWindows(WindowEnumerator windows, string executable)
    {
        var name = Path.GetFileNameWithoutExtension(executable);
        var pids = Process.GetProcessesByName(name).Select(p => p.Id).ToArray();
        if (pids.Length == 0)
            return 0;

        return windows.GetTopLevelWindows(pids).Count(w => w.IsVisible && !w.IsCloaked);
    }

    /// <summary>Shows what AppLock says it did, so a failure is diagnosable from one run.</summary>
    private static void DumpLog()
    {
        try
        {
            var file = Directory.EnumerateFiles(AppPaths.LogDirectory, "*.log").FirstOrDefault();
            if (file is null)
            {
                Console.WriteLine($"      (no log under {AppPaths.LogDirectory})");
                return;
            }

            foreach (var line in File.ReadAllLines(file).TakeLast(10))
                Console.WriteLine($"      log: {line.Trim()}");
        }
        catch (Exception ex) when (ex is IOException or DirectoryNotFoundException)
        {
        }
    }

    /// <summary>Every top-level window the application owns, concealed ones included.</summary>
    private static int AllWindows(WindowEnumerator windows, string executable)
    {
        var name = Path.GetFileNameWithoutExtension(executable);
        var pids = Process.GetProcessesByName(name).Select(p => p.Id).ToArray();
        return pids.Length == 0 ? 0 : windows.GetTopLevelWindows(pids).Count;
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
}
