using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Configuration;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Security;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// The whole journey a user takes when they click a locked application's icon.
///
/// Click the shortcut, nothing opens, the PIN screen appears, type the PIN <em>without touching the
/// mouse</em>, and the application should be there. Two separate faults hid in this sequence: the
/// PIN opened nothing at all when the application had not been running, and the PIN screen came up
/// without the keyboard so the digits went nowhere.
///
///   AppLock.Tests.exe --ui-launch &lt;AppLock.exe&gt; [output-dir]
/// </summary>
public static class LaunchFlowProbe
{
    private const string Pin = "2468";

    public static int Run(string appLockExe, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("  Clicking the icon of a locked application");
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

        try
        {
            Provision(notepad);

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            var windows = new WindowEnumerator();
            Thread.Sleep(6000);

            if (Running("notepad") != 0)
            {
                Console.WriteLine("  FAIL: the application was already running; the case needs it closed.");
                return 1;
            }

            // --- the click ------------------------------------------------------
            Console.WriteLine("  [1] launching it, the way clicking its shortcut does");
            using (Process.Start(new ProcessStartInfo(notepad) { UseShellExecute = true })) { }

            var turnedAway = WaitFor(() => Running("notepad") == 0, 15_000);
            Console.WriteLine(turnedAway
                ? "      the launch was refused - nothing opened"
                : "      FAIL: it opened anyway");

            // --- the PIN screen has to be usable from the keyboard --------------
            var lockScreen = WaitFor(() => HasLockScreen(windows, app), 10_000);
            Console.WriteLine(lockScreen
                ? "  [2] the PIN screen appeared"
                : "  [2] FAIL: no PIN screen");

            if (!lockScreen)
                return 1;

            Thread.Sleep(1200);
            var focused = ForegroundBelongsTo(app.Id);
            Console.WriteLine(focused
                ? "      it has the keyboard without being clicked"
                : "      FAIL: the keyboard is somewhere else - the user would have to click it");

            Capture(Path.Combine(outputDir, "launch-01-pin.png"));

            // --- type it, mouse untouched ---------------------------------------
            Console.WriteLine("  [3] typing the PIN");
            foreach (var digit in Pin)
                Send((byte)('0' + (digit - '0')));

            var reopened = WaitFor(() => Running("notepad") == 1, 20_000);
            Thread.Sleep(1500);
            Capture(Path.Combine(outputDir, "launch-02-after-pin.png"));

            var visible = VisibleWindows(windows, notepad);
            Console.WriteLine($"      processes after the PIN: {Running("notepad")}");
            Console.WriteLine($"      visible windows        : {visible}");

            var ok = turnedAway && focused && reopened && visible >= 1;
            Console.WriteLine(ok
                ? "  OK: refused the launch, took the keyboard, and the PIN opened the application"
                : "  FAIL: the journey does not complete");

            return ok ? 0 : 1;
        }
        finally
        {
            foreach (var stray in Process.GetProcessesByName("notepad"))
                KillQuietly(stray);

            UiDemo.ShutDownForProbe(app);
        }
    }

    /// <summary>One protected application, locked, and not running.</summary>
    private static void Provision(string executable)
    {
        var store = new StateStore(new DpapiProtector(), new NullLogger());
        var configuration = new ConfigurationService(store, new NullLogger());

        new PinService(configuration, new RecordingAuditLog()).CreatePin(Pin);

        configuration.UpdateSettings(s =>
        {
            s.GuardianEnabled = false;
            s.StartMinimized = true;
            s.ShowLockScreenOnAttempt = true;   // the screen under test
            s.BlockNewWindowsWhileLocked = true;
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

    private static int Running(string name) => Process.GetProcessesByName(name).Length;

    private static bool HasLockScreen(WindowEnumerator windows, Process app)
    {
        app.Refresh();
        return !app.HasExited
               && windows.GetTopLevelWindows(new[] { app.Id })
                   .Any(w => w.IsVisible && w.Title.Contains("AppLock", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the keyboard is pointed at AppLock, which is the question in bug two.</summary>
    private static bool ForegroundBelongsTo(int processId)
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;

        _ = GetWindowThreadProcessId(foreground, out var pid);
        return pid == processId;
    }

    private static int VisibleWindows(WindowEnumerator windows, string executable)
    {
        var name = Path.GetFileNameWithoutExtension(executable);
        var pids = Process.GetProcessesByName(name).Select(p => p.Id).ToArray();
        return pids.Length == 0 ? 0 : windows.GetTopLevelWindows(pids).Count(w => w.IsVisible && !w.IsCloaked);
    }

    private static void Capture(string path)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
        bitmap.Save(path, ImageFormat.Png);
    }

    private static void KillQuietly(Process process)
    {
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

    private const uint KeyUp = 0x0002;

    private static void Send(byte virtualKey)
    {
        keybd_event(virtualKey, 0, 0, UIntPtr.Zero);
        Thread.Sleep(60);
        keybd_event(virtualKey, 0, KeyUp, UIntPtr.Zero);
        Thread.Sleep(120);
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
