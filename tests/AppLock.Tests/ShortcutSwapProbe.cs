using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Hosting;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Presses the wrong shortcut, then the right one.
///
/// A person who reaches for "unlock" and hits "lock this window" gets a question on screen. That
/// question used to be a dead end: it is modal, so the chooser could not appear over it, and the
/// lock shortcut refused to run while it was up. Whichever way round, the second shortcut did
/// nothing and the only way out was the mouse.
///
///   AppLock.Tests.exe --ui-swap &lt;AppLock.exe&gt; &lt;output-dir&gt;
/// </summary>
public static class ShortcutSwapProbe
{
    private const string SheetTitle = "AppLock";
    private const string PickerTitle = "Desbloquear aplicación";

    public static int Run(string appLockExe, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("  Wrong shortcut, then the right one");
        Console.WriteLine("  ----------------------------------");

        if (!File.Exists(appLockExe) || File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine("  ABORT: missing executable, or a real configuration is present.");
            return 2;
        }

        Directory.CreateDirectory(outputDir);
        Process? app = null;
        Process? bystander = null;

        try
        {
            // charmap is deliberately left off the protected list by the provisioning helper, so
            // locking it is the case that raises the "add it?" question.
            UiDemo.ProvisionForProbe(1);

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            var windows = new WindowEnumerator();
            if (!WaitFor(() => Titles(windows, app).Any(t => t.Contains("AppLock Desktop", StringComparison.Ordinal)), 25_000))
            {
                Console.WriteLine("  FAIL: AppLock never showed its window.");
                return 1;
            }

            Thread.Sleep(1500);

            bystander = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "charmap.exe"),
                UseShellExecute = false,
            });

            if (bystander is null || !WaitFor(() => bystander.MainWindowHandle != IntPtr.Zero, 15_000))
            {
                Console.WriteLine("  FAIL: could not put an unprotected window in front.");
                return 1;
            }

            bystander.Refresh();
            if (!BringToFront(bystander.MainWindowHandle))
            {
                // Windows refuses foreground changes from a process the user is not interacting
                // with. Reporting that honestly beats reporting a product failure that is not one.
                Console.WriteLine("  INCONCLUSIVE: Windows would not give the test window the "
                                  + "foreground, so the case under test never started.");
                return 2;
            }

            // --- the mistake: lock this window ---------------------------------
            Console.WriteLine("  [1] Ctrl+Alt+',' on a window that is not on the list");
            Chord(VkOemComma);
            Thread.Sleep(2000);

            var sheetUp = Titles(windows, app).Any(t => t.Equals(SheetTitle, StringComparison.Ordinal));
            Console.WriteLine(sheetUp
                ? "      the \"add it?\" question is on screen"
                : "      FAIL: no question appeared, so the case under test never happened");

            Capture(Path.Combine(outputDir, "swap-01-question.png"));

            if (!sheetUp)
                return 1;

            // --- the correction: no, I meant unlock ----------------------------
            Console.WriteLine("  [2] Ctrl+Alt+'.' while that question is still up");
            Chord(VkOemPeriod);
            Thread.Sleep(2500);

            var titles = Titles(windows, app).ToArray();
            var pickerUp = titles.Any(t => t.Contains("Desbloquear", StringComparison.OrdinalIgnoreCase));
            var sheetGone = !titles.Any(t => t.Equals(SheetTitle, StringComparison.Ordinal));

            foreach (var t in titles)
                Console.WriteLine($"      window: \"{t}\"");

            Console.WriteLine(pickerUp
                ? "      the chooser took over"
                : "      FAIL: the second shortcut was swallowed");
            Console.WriteLine(sheetGone
                ? "      the question stepped aside"
                : "      FAIL: the question is still on screen underneath");

            Capture(Path.Combine(outputDir, "swap-02-chooser.png"));

            // --- and the mirror image: chooser up, lock shortcut pressed --------
            Console.WriteLine("  [3] Ctrl+Alt+',' while the chooser is up");
            BringToFront(bystander.MainWindowHandle);
            Chord(VkOemComma);
            Thread.Sleep(2500);

            var after = Titles(windows, app).ToArray();
            var pickerGone = !after.Any(t => t.Contains("Desbloquear", StringComparison.OrdinalIgnoreCase));
            var questionBack = after.Any(t => t.Equals(SheetTitle, StringComparison.Ordinal));

            Console.WriteLine(pickerGone
                ? "      the chooser stepped aside"
                : "      FAIL: the chooser stayed up");
            Console.WriteLine(questionBack
                ? "      the lock shortcut got through"
                : "      FAIL: the lock shortcut was swallowed by the chooser");

            Capture(Path.Combine(outputDir, "swap-03-reverse.png"));

            Send(VkEscape);
            Thread.Sleep(600);

            var ok = pickerUp && sheetGone && pickerGone && questionBack;
            Console.WriteLine(ok
                ? "  OK: a mistyped shortcut no longer traps the user"
                : "  FAIL: the popup still blocks the other action");

            return ok ? 0 : 1;
        }
        finally
        {
            if (bystander is not null)
            {
                try
                {
                    bystander.Refresh();
                    if (!bystander.HasExited)
                        bystander.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                }

                bystander.Dispose();
            }

            UiDemo.ShutDownForProbe(app);
        }
    }

    /// <summary>Puts a window in front and confirms it got there, rather than assuming.</summary>
    private static bool BringToFront(IntPtr handle)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            // Windows only lets a process take the foreground if it is the one the user last gave
            // input to. A test harness never is, so it hands itself that right the documented way:
            // a synthetic keystroke first, then borrow the current foreground thread's input queue
            // for the moment the call takes. Without this the probe reported "inconclusive" every
            // run, which is nearly as useless as a false failure.
            keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
            keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);

            var foreground = GetForegroundWindow();
            var owner = foreground == IntPtr.Zero ? 0u : GetWindowThreadProcessId(foreground, out _);
            var target = GetWindowThreadProcessId(handle, out _);
            var current = GetCurrentThreadId();

            var attachedToOwner = owner != 0 && owner != current && AttachThreadInput(current, owner, true);
            var attachedToTarget = target != current && AttachThreadInput(current, target, true);

            try
            {
                SetForegroundWindow(handle);
                BringWindowToTop(handle);
            }
            finally
            {
                if (attachedToTarget)
                    AttachThreadInput(current, target, false);
                if (attachedToOwner)
                    AttachThreadInput(current, owner, false);
            }

            Thread.Sleep(400);

            if (GetForegroundWindow() == handle)
                return true;
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attachTo, uint attachFrom, bool attach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private static string[] Titles(WindowEnumerator windows, Process app)
    {
        app.Refresh();
        return app.HasExited
            ? Array.Empty<string>()
            : windows.GetTopLevelWindows(new[] { app.Id }).Select(w => w.Title).ToArray();
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(200);
        }

        return false;
    }

    private static void Capture(string path)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
        bitmap.Save(path, ImageFormat.Png);
    }

    private const byte VkControl = 0x11;
    private const byte VkMenu = 0x12;
    private const byte VkOemPeriod = 0xBE;
    private const byte VkOemComma = 0xBC;
    private const byte VkEscape = 0x1B;
    private const uint KeyUp = 0x0002;

    private static void Chord(byte key)
    {
        keybd_event(VkControl, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 0, UIntPtr.Zero);
        Thread.Sleep(70);
        keybd_event(key, 0, KeyUp, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);
        keybd_event(VkControl, 0, KeyUp, UIntPtr.Zero);
    }

    private static void Send(byte key)
    {
        keybd_event(key, 0, 0, UIntPtr.Zero);
        Thread.Sleep(50);
        keybd_event(key, 0, KeyUp, UIntPtr.Zero);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
