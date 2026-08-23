using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Hosting;
using AppLock.Core.Models;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Opens the settings window the way a user does - click, PIN, click - and then closes it, so that
/// what happens to the main window afterwards can be observed instead of guessed at.
///
///   AppLock.Tests.exe --ui-settings &lt;AppLock.exe&gt; &lt;output-dir&gt;
/// </summary>
public static class SettingsProbe
{
    private const string SettingsTitle = "Configuración de AppLock";
    private const string MainTitle = "AppLock Desktop";

    public static int Run(string appLockExe, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("  Settings window probe");
        Console.WriteLine("  ---------------------");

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
        var ok = false;

        try
        {
            UiDemo.ProvisionForProbe(2);

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            var windows = new WindowEnumerator();
            if (!WaitFor(() => Find(windows, app, MainTitle) is not null, 25_000))
            {
                Console.WriteLine("  FAIL: the main window never appeared.");
                return 1;
            }

            Thread.Sleep(2000);
            var main = Find(windows, app, MainTitle)!;
            GetWindowRect(main.Handle, out var mainRect);
            Console.WriteLine($"    main window at {mainRect.Left},{mainRect.Top} "
                              + $"{mainRect.Right - mainRect.Left}x{mainRect.Bottom - mainRect.Top}");

            // "Configuración" sits in the bottom-right corner of the window.
            Click(mainRect.Right - 90, mainRect.Bottom - 40);
            Thread.Sleep(1500);

            // The PIN prompt stands between the user and the settings.
            Console.WriteLine("    typing the PIN...");
            foreach (var digit in "2468")
                Send((byte)('0' + (digit - '0')));
            Thread.Sleep(300);
            Send(VkReturn);
            Thread.Sleep(2000);

            var settings = Find(windows, app, SettingsTitle);
            if (settings is null)
            {
                Console.WriteLine("    FAIL: the settings window did not open.");
                Capture(Path.Combine(outputDir, "settings-failed.png"));
                return 1;
            }

            GetWindowRect(settings.Handle, out var setRect);
            Console.WriteLine($"    settings window at {setRect.Left},{setRect.Top} "
                              + $"{setRect.Right - setRect.Left}x{setRect.Bottom - setRect.Top}");
            Capture(Path.Combine(outputDir, "settings-01-open.png"));

            // Scroll until the shortcut field is actually on screen, rather than a fixed number of
            // notches. The fixed number was tuned by hand while looking for a different section,
            // and every later change to the settings layout silently moved the target: the click
            // ended up landing on whatever application happened to be behind the window.
            if (!ScrollFieldIntoView(settings.Handle, setRect))
            {
                Console.WriteLine("  FAIL: could not bring the shortcut field into view.");
                return 1;
            }

            Thread.Sleep(500);
            Capture(Path.Combine(outputDir, "settings-01b-shortcuts.png"));

            var shortcutOk = DriveTheShortcutField(settings.Handle, outputDir);

            Console.WriteLine($"    before closing: main minimised = {IsIconic(main.Handle)}, "
                              + $"visible = {IsWindowVisible(main.Handle)}");

            // The close glyph in its custom title bar.
            Click(setRect.Right - 26, setRect.Top + 22);
            Thread.Sleep(1800);

            var stillOpen = Find(windows, app, SettingsTitle) is not null;
            var minimised = IsIconic(main.Handle);
            var visible = IsWindowVisible(main.Handle);
            var foreground = GetForegroundWindow() == main.Handle;

            Console.WriteLine($"    settings still open : {stillOpen}");
            Console.WriteLine($"    main minimised      : {minimised}");
            Console.WriteLine($"    main visible        : {visible}");
            Console.WriteLine($"    main in foreground  : {foreground}");

            Capture(Path.Combine(outputDir, "settings-02-closed.png"));

            ok = !stillOpen && !minimised && visible && shortcutOk;
            Console.WriteLine(ok
                ? "    OK: closing the settings left the main window up"
                : "    FAIL: closing the settings disturbed the main window");

            return ok ? 0 : 1;
        }
        finally
        {
            UiDemo.ShutDownForProbe(app);
        }
    }

    /// <summary>
    /// Scrolls the settings window until the shortcut field is inside it, and says whether it got
    /// there. Bounded, so a layout that never shows the field fails loudly instead of spinning.
    /// </summary>
    private static bool ScrollFieldIntoView(IntPtr settingsHandle, Rect window)
    {
        SetCursorPos((window.Left + window.Right) / 2, (window.Top + window.Bottom) / 2);
        Thread.Sleep(200);

        // Above the title strip, and above the footer that carries the Cerrar button - a field
        // technically inside the window but underneath the footer cannot be clicked.
        var top = window.Top + 60;
        var bottom = window.Bottom - 100;
        var previousTop = double.NaN;

        for (var attempt = 0; attempt < 40; attempt++)
        {
            var field = FindField(settingsHandle);
            if (field is null)
            {
                Console.WriteLine("      the field is not in the accessibility tree");
                return false;
            }

            var box = field.Current.BoundingRectangle;

            if (box.Top >= top && box.Bottom <= bottom)
            {
                Console.WriteLine($"      field in view after {attempt} scroll notch(es)");
                return true;
            }

            // Compare the edge that is actually out of bounds. Testing the field's *top* against
            // the band's *bottom* made it oscillate: one notch is about 48 px, so near the boundary
            // the field bounced between just-above and just-below and never satisfied either test.
            var direction = box.Bottom > bottom ? -360 : 360;

            if (Math.Abs(box.Top - previousTop) < 0.5)
            {
                Console.WriteLine("      the list will not scroll any further");
                return false;
            }

            previousTop = box.Top;
            mouse_event(MouseWheel, 0, 0, unchecked((uint)direction), UIntPtr.Zero);
            Thread.Sleep(110);
        }

        return false;
    }

    /// <summary>The shortcut field, by class: its accessible name carries its value too.</summary>
    private static System.Windows.Automation.AutomationElement? FindField(IntPtr settingsHandle) =>
        System.Windows.Automation.AutomationElement.FromHandle(settingsHandle).FindFirst(
            System.Windows.Automation.TreeScope.Descendants,
            new System.Windows.Automation.PropertyCondition(
                System.Windows.Automation.AutomationElement.ClassNameProperty, "HotKeyBox"));

    /// <summary>
    /// Clicks the real shortcut field in the real settings window and types a combination into it.
    ///
    /// Every earlier check of this ran against the control in isolation or against the service
    /// directly. The user reports it still does not work in the actual window, and the only way to
    /// settle that is to find the field through the accessibility tree, click where it really is,
    /// and read back what it really says.
    /// </summary>
    private static bool DriveTheShortcutField(IntPtr settingsHandle, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("    the shortcut field, in the real settings window");

        var field = FindField(settingsHandle);

        if (field is null)
        {
            Console.WriteLine("      FAIL: the field is not in the accessibility tree at all");
            return false;
        }

        var box = field.Current.BoundingRectangle;
        Console.WriteLine($"      field at {box.Left},{box.Top} {box.Width}x{box.Height}");

        var before = ReadFieldText(field);
        Console.WriteLine($"      shows before the click: \"{before}\"");

        Click((int)(box.Left + box.Width / 2), (int)(box.Top + box.Height / 2));
        Thread.Sleep(600);

        try
        {
            var focused = System.Windows.Automation.AutomationElement.FocusedElement;
            Console.WriteLine($"      focus landed on: \"{focused.Current.Name}\" "
                              + $"({focused.Current.ControlType.ProgrammaticName}, "
                              + $"class {focused.Current.ClassName})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"      could not read the focused element: {ex.GetType().Name}");
        }

        var whileFocused = ReadFieldText(field);
        Console.WriteLine($"      shows after the click : \"{whileFocused}\"");
        Capture(Path.Combine(outputDir, "settings-01c-field-focused.png"));

        // Press the combination one key at a time, reading the field between each, so the live
        // feedback can be seen rather than assumed.
        keybd_event(0x11, 0, 0, UIntPtr.Zero);                       // Ctrl down
        Thread.Sleep(450);
        Console.WriteLine($"      holding Ctrl         : \"{ReadFieldText(field)}\"");

        keybd_event(0x12, 0, 0, UIntPtr.Zero);                       // Alt down
        Thread.Sleep(450);
        var midPress = ReadFieldText(field);
        Console.WriteLine($"      holding Ctrl+Alt     : \"{midPress}\"");
        Capture(Path.Combine(outputDir, "settings-01e-mid-press.png"));

        keybd_event(0x4A, 0, 0, UIntPtr.Zero);                       // J down
        Thread.Sleep(250);
        keybd_event(0x4A, 0, KeyUp, UIntPtr.Zero);
        keybd_event(0x12, 0, KeyUp, UIntPtr.Zero);
        keybd_event(0x11, 0, KeyUp, UIntPtr.Zero);
        Thread.Sleep(600);
        Console.WriteLine($"      still in the field   : \"{ReadFieldText(field)}\"");

        // Leave the field the way a user would, then let it render the stored combination.
        Send(0x09); // Tab
        Thread.Sleep(900);

        var after = ReadFieldText(field);
        Console.WriteLine($"      shows after typing    : \"{after}\"");
        Capture(Path.Combine(outputDir, "settings-01d-field-typed.png"));

        var focusWorked = whileFocused.Contains("Pulse la combinación", StringComparison.Ordinal);
        var captureWorked = after.Contains("Ctrl + Alt + J", StringComparison.Ordinal);
        var liveWorked = midPress.Contains("Ctrl + Alt + …", StringComparison.Ordinal);
        Console.WriteLine(liveWorked
            ? "      the field showed the keys as they were held"
            : "      FAIL: the field gave no feedback while the keys were held");

        Console.WriteLine(focusWorked
            ? "      the click put the field into capture mode"
            : "      FAIL: clicking the field did not put it into capture mode");
        Console.WriteLine(captureWorked
            ? "      OK: the field recorded Ctrl + Alt + J"
            : "      FAIL: the combination was not recorded");

        return focusWorked && captureWorked && liveWorked;
    }

    /// <summary>
    /// The text the field is actually showing, which is a Text element inside it - not the field's
    /// own accessible name. Reading the name instead made this probe report failure while the
    /// screenshots showed it working, which is worse than no check at all.
    /// </summary>
    private static string ReadFieldText(System.Windows.Automation.AutomationElement field)
    {
        var texts = field.FindAll(
            System.Windows.Automation.TreeScope.Descendants,
            new System.Windows.Automation.PropertyCondition(
                System.Windows.Automation.AutomationElement.ControlTypeProperty,
                System.Windows.Automation.ControlType.Text));

        foreach (System.Windows.Automation.AutomationElement child in texts)
        {
            var name = child.Current.Name;
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        // The control announces its own state in its accessible name.
        return field.Current.Name;
    }

    private static WindowInfo? Find(WindowEnumerator windows, Process app, string title)
    {
        app.Refresh();
        if (app.HasExited)
            return null;

        return windows.GetTopLevelWindows(new[] { app.Id })
            .FirstOrDefault(w => w.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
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

    // --- input ---------------------------------------------------------------

    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseWheel = 0x0800;
    private const byte VkReturn = 0x0D;
    private const uint KeyUp = 0x0002;

    private static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(120);
        mouse_event(MouseLeftDown, 0, 0, 0, UIntPtr.Zero);
        Thread.Sleep(50);
        mouse_event(MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
    }

    private static void Send(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        Thread.Sleep(50);
        keybd_event(vk, 0, KeyUp, UIntPtr.Zero);
        Thread.Sleep(60);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
