using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Configuration;
using AppLock.Core.Hosting;
using AppLock.Core.Models;
using AppLock.Core.Processes;
using AppLock.Core.Security;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Visual and performance QA harness.
///
/// Two things about this product cannot be judged by a unit test: whether the interface actually
/// looks right, and whether a program that runs all day is cheap enough to leave running. This
/// provisions a throwaway configuration, starts AppLock, screenshots it, fires the real global
/// shortcut through the keyboard, samples CPU and memory, and cleans up after itself.
///
///   AppLock.Tests.exe --ui-demo &lt;AppLock.exe&gt; &lt;output-dir&gt; [lockedAppCount]
/// </summary>
public static class UiDemo
{
    private const string ProvisionedPin = "2468";

    private static string _outputDir = ".";

    private static readonly string[] CandidateExecutables =
    {
        "notepad.exe", "mspaint.exe", "calc.exe", "charmap.exe",
        "write.exe", "magnify.exe", "cmd.exe", "SnippingTool.exe",
    };

    public static int Run(string appLockExe, string outputDir, int lockedCount,
        AppTheme theme = AppTheme.Dark)
    {
        Console.WriteLine();
        Console.WriteLine($"  AppLock UI + performance demo ({lockedCount} locked app(s), {theme} theme)");
        Console.WriteLine("  ------------------------------------------------------");

        if (!File.Exists(appLockExe))
        {
            Console.WriteLine($"  ABORT: '{appLockExe}' not found.");
            return 2;
        }

        if (File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine($"  ABORT: a real configuration exists at {AppPaths.DataDirectory}.");
            return 2;
        }

        Directory.CreateDirectory(outputDir);
        Process? app = null;

        try
        {
            Console.WriteLine($"  Provisioned {Provision(lockedCount, theme)} locked app(s).");

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
            {
                Console.WriteLine("  FAIL: AppLock did not start.");
                return 1;
            }

            var enumerator = new WindowEnumerator();
            if (!WaitFor(() => { app.Refresh(); return !app.HasExited && enumerator.GetTopLevelWindows(new[] { app.Id }).Count > 0; }, 25_000))
            {
                Console.WriteLine("  FAIL: no window appeared.");
                return 1;
            }

            Thread.Sleep(2500);
            foreach (var w in enumerator.GetTopLevelWindows(new[] { app.Id }))
                Console.WriteLine($"    window: \"{w.Title}\"");

            Capture(Path.Combine(outputDir, "01-main.png"));
            Console.WriteLine("  [1] main window + overlay captured");

            var lockable = ClosedApplicationsCanBeLocked();
            Console.WriteLine(lockable
                ? "      an application that is not running can be locked from the list"
                : "      FAIL: the lock button is greyed out for applications that are not running");

            // --- the real global shortcut, delivered through the keyboard -------
            Console.WriteLine("  [2] pressing Ctrl + Alt + '.' ...");
            SendCtrlAltPeriod();

            // Waiting for the window, not for a stopwatch. A second and a half is usually plenty
            // and occasionally is not - the shortcut has to be registered, the sheet built and its
            // entrance animated - and a probe that fails on a slow moment teaches you to ignore red.
            var picker = WaitFor(() => enumerator.GetTopLevelWindows(new[] { app.Id })
                .Any(w => w.Title.Contains("Desbloquear", StringComparison.OrdinalIgnoreCase)), 10_000);
            Console.WriteLine(picker
                ? "      the shortcut opened the unlock picker"
                : "      WARNING: no picker window appeared - the shortcut did not register");

            Capture(Path.Combine(outputDir, "02-picker.png"));

            _outputDir = outputDir;
            var keyboard = picker && DriveThePickerWithTheKeyboard(enumerator, app);

            Measure(app);
            return picker && keyboard && lockable ? 0 : 1;
        }
        finally
        {
            Terminate(app);
            Cleanup();
            Console.WriteLine("  Cleaned up the throwaway configuration.");
        }
    }

    /// <summary>
    /// Finishes the picker without touching the mouse: arrow down, Enter, and the PIN prompt should
    /// be waiting. A window opened by a keyboard shortcut has to be completable from the keyboard,
    /// and that is a claim only real keystrokes can settle.
    /// </summary>
    private static bool DriveThePickerWithTheKeyboard(WindowEnumerator enumerator, Process app)
    {
        Console.WriteLine("  [2b] driving the picker with the arrow keys");

        Send(VkDown);
        Thread.Sleep(300);
        Send(VkDown);
        Thread.Sleep(300);
        Send(VkUp);
        Thread.Sleep(400);

        Capture(Path.Combine(_outputDir, "03-keyboard.png"));

        Send(VkReturn);

        var pin = WaitFor(() => enumerator.GetTopLevelWindows(new[] { app.Id })
            .Any(w => w.Title.Equals("AppLock", StringComparison.OrdinalIgnoreCase)), 10_000);

        var windows = enumerator.GetTopLevelWindows(new[] { app.Id });

        Console.WriteLine(pin
            ? "      Enter on the highlighted row opened the PIN prompt"
            : "      WARNING: Enter did not reach the selected row");

        foreach (var w in windows)
            Console.WriteLine($"      window: \"{w.Title}\"");

        // Leave nothing on screen for the next step.
        Send(VkEscape);
        Thread.Sleep(500);

        return pin;
    }

    /// <summary>
    /// Whether the list offers to lock something that is not running.
    ///
    /// Every application the demo provisions is closed, so every "Bloquear" button in the window is
    /// this case. The button used to be disabled, which is exactly what made it impossible to say
    /// "keep this shut until I enter my PIN" about an application you had already closed.
    /// </summary>
    private static bool ClosedApplicationsCanBeLocked()
    {
        var buttons = System.Windows.Automation.AutomationElement.RootElement.FindAll(
            System.Windows.Automation.TreeScope.Descendants,
            new System.Windows.Automation.AndCondition(
                new System.Windows.Automation.PropertyCondition(
                    System.Windows.Automation.AutomationElement.NameProperty, "Bloquear"),
                new System.Windows.Automation.PropertyCondition(
                    System.Windows.Automation.AutomationElement.ControlTypeProperty,
                    System.Windows.Automation.ControlType.Button)));

        var total = 0;
        var enabled = 0;

        foreach (System.Windows.Automation.AutomationElement button in buttons)
        {
            total++;
            if (button.Current.IsEnabled)
                enabled++;
        }

        Console.WriteLine($"      \"Bloquear\" buttons: {enabled} of {total} enabled");
        return total > 0 && enabled == total;
    }

    /// <summary>Samples the cost of leaving AppLock running: this thing lives in the tray all day.</summary>
    private static void Measure(Process app)
    {
        Console.WriteLine();
        Console.WriteLine("  [3] performance while idle (10 s)");

        app.Refresh();
        var cpuBefore = app.TotalProcessorTime;
        var watch = Stopwatch.StartNew();
        Thread.Sleep(10_000);
        watch.Stop();
        app.Refresh();

        var cpuSeconds = (app.TotalProcessorTime - cpuBefore).TotalSeconds;
        var cpuPercent = cpuSeconds / (watch.Elapsed.TotalSeconds * Environment.ProcessorCount) * 100.0;

        Console.WriteLine($"      CPU            {cpuPercent:F2} % of one machine ({Environment.ProcessorCount} cores)");
        Console.WriteLine($"      Working set    {app.WorkingSet64 / 1024.0 / 1024.0:F1} MB");
        Console.WriteLine($"      Private bytes  {app.PrivateMemorySize64 / 1024.0 / 1024.0:F1} MB");
        Console.WriteLine($"      Handles        {app.HandleCount}");
        Console.WriteLine($"      Threads        {app.Threads.Count}");
    }

    /// <summary>Same throwaway configuration other probes need. Returns how many ended up locked.</summary>
    internal static int ProvisionForProbe(int lockedCount, AppTheme theme = AppTheme.Dark) =>
        Provision(lockedCount, theme);

    /// <summary>Asks AppLock to leave, then removes the throwaway configuration.</summary>
    internal static void ShutDownForProbe(Process? app)
    {
        Terminate(app);

        if (string.Equals(Environment.GetEnvironmentVariable("APPLOCK_KEEP_STATE"), "1",
                StringComparison.Ordinal))
        {
            Console.WriteLine($"  Left the throwaway configuration at {AppPaths.DataDirectory}.");
            return;
        }

        Cleanup();
    }

    private static int Provision(int lockedCount, AppTheme theme)
    {
        var store = new StateStore(new DpapiProtector(), new NullLogger());
        var configuration = new ConfigurationService(store, new NullLogger());
        var icons = new IconService(new NullLogger(), store);

        new PinService(configuration, new RecordingAuditLog()).CreatePin(ProvisionedPin);

        configuration.UpdateSettings(s =>
        {
            s.GuardianEnabled = false;          // else killing AppLock would restart it
            s.StartMinimized = false;
            s.StartWithWindows = false;
            s.ShowTrayNotifications = false;
            s.ShowLockScreenOnAttempt = false;  // no PIN window covering the screenshots
            s.ShowLockOverlay = true;
            s.Theme = theme;

            // Lets a run exercise a non-default indicator without a settings round trip.
            if (int.TryParse(Environment.GetEnvironmentVariable("APPLOCK_DEMO_BUBBLE"), out var size))
                s.LockOverlayBubbleSize = size;
            if (Enum.TryParse<OverlayCorner>(Environment.GetEnvironmentVariable("APPLOCK_DEMO_CORNER"),
                    ignoreCase: true, out var corner))
                s.LockOverlayCorner = corner;
            if (string.Equals(Environment.GetEnvironmentVariable("APPLOCK_DEMO_NOBLOCK"), "1",
                    StringComparison.Ordinal))
                s.BlockNewWindowsWhileLocked = false;
        });

        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var added = 0;

        foreach (var name in CandidateExecutables)
        {
            var path = Path.Combine(system, name);
            if (!File.Exists(path))
                continue;

            var app = new ProtectedApp
            {
                DisplayName = Path.GetFileNameWithoutExtension(path),
                ExecutablePath = path,
                FileName = name,
                IsLocked = added < lockedCount,
            };
            app.IconFile = icons.CacheIcon(app.Id, path);
            configuration.AddApp(app);

            if (++added >= lockedCount + 2)
                break;   // a couple of unlocked rows too, so the list shows both states
        }

        return Math.Min(added, lockedCount);
    }

    // --- input synthesis -----------------------------------------------------

    private const byte VkControl = 0x11;
    private const byte VkMenu = 0x12;
    private const byte VkOemPeriod = 0xBE;
    private const byte VkDown = 0x28;
    private const byte VkUp = 0x26;
    private const byte VkReturn = 0x0D;
    private const byte VkEscape = 0x1B;
    private const uint KeyEventKeyUp = 0x0002;

    private static void Send(byte virtualKey)
    {
        keybd_event(virtualKey, 0, 0, UIntPtr.Zero);
        Thread.Sleep(40);
        keybd_event(virtualKey, 0, KeyEventKeyUp, UIntPtr.Zero);
    }

    /// <summary>
    /// Presses the default shortcut for real. Ctrl+Alt+'.' is exactly what a keyboard produces for
    /// Ctrl+AltGr+'.', since Windows delivers AltGr as Ctrl+Alt.
    /// </summary>
    private static void SendCtrlAltPeriod()
    {
        keybd_event(VkControl, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkOemPeriod, 0, 0, UIntPtr.Zero);
        Thread.Sleep(60);
        keybd_event(VkOemPeriod, 0, KeyEventKeyUp, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyEventKeyUp, UIntPtr.Zero);
        keybd_event(VkControl, 0, KeyEventKeyUp, UIntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    // --- plumbing ------------------------------------------------------------

    private static void Capture(string outputPng)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds
                     ?? new Rectangle(0, 0, 1920, 1080);

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);

        bitmap.Save(outputPng, ImageFormat.Png);
    }

    private static void Terminate(Process? app)
    {
        if (app is null)
            return;

        try
        {
            app.Refresh();
            if (app.HasExited)
                return;

            // Ask it to leave rather than killing it. A killed process never gets to remove its
            // notification-area icon, and Windows leaves the dead icon on the taskbar until the
            // pointer happens to pass over it - so every kill here littered the real user's tray.
            if (AppLock.App.App.RequestExternalQuit(TimeSpan.FromSeconds(8)))
            {
                app.WaitForExit(3000);
            }

            app.Refresh();
            if (!app.HasExited)
            {
                Console.WriteLine("  WARNING: AppLock ignored the quit request; killing it "
                                  + "(this will leave a stale tray icon until you hover over it).");
                app.Kill(entireProcessTree: true);
                app.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            app.Dispose();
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
            Console.WriteLine($"  WARNING: could not remove {AppPaths.DataDirectory}: {ex.Message}");
        }
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(150);
        }

        return false;
    }
}
