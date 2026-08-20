using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AppLock.App.Controls;
using AppLock.Core.Models;
using AppLock.Core.SystemIntegration;

namespace AppLock.Tests;

/// <summary>
/// Drives the shortcut-capture field with a real mouse click and a real key combination.
///
/// "Clicking the box does not let me edit it" is a hit-testing and focus question, and neither can
/// be answered by a unit test or by reading the XAML: the only honest check is to put the control on
/// screen, click it where the user would, and look at what happened.
///
///   AppLock.Tests.exe --ui-hotkey &lt;output-dir&gt;
/// </summary>
public static class HotKeyBoxProbe
{
    /// <summary>True when the probe should first claim the combination as a system-wide shortcut.</summary>
    private static bool _withGlobalHotKey;

    /// <summary>Wire the real service the way App does, so the fix itself is under test.</summary>
    private static bool _withService;

    public static int Run(string outputDir, bool withGlobalHotKey = false, bool withService = false)
    {
        Directory.CreateDirectory(outputDir);
        _withGlobalHotKey = withGlobalHotKey;
        _withService = withService;

        var exitCode = 1;
        var thread = new Thread(() => exitCode = Drive(outputDir));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return exitCode;
    }

    private static int Drive(string outputDir)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // The real design system, so the probe exercises the same brushes the product uses.
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AppLock;component/Themes/Theme.xaml", UriKind.Absolute),
        });

        var box = new HotKeyBox { HotKey = HotKeyDefinition.DefaultUnlockPicker() };
        // Something else to move focus to, the way the settings window has other controls.
        var elsewhere = new Button { Content = "otro control", Margin = new Thickness(0, 16, 0, 0) };
        var panel = new StackPanel { Margin = new Thickness(40) };
        panel.Children.Add(box);
        panel.Children.Add(elsewhere);

        var window = new Window
        {
            Title = "HotKeyBox probe",
            Width = 420,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = panel,
            Topmost = true,
        };

        var ok = false;

        window.ContentRendered += (_, _) =>
        {
            window.Activate();
            Pump();

            // Reproduces the real situation: AppLock already owns this combination system-wide.
            var helper = new System.Windows.Interop.WindowInteropHelper(window);

            AppLock.App.Services.HotKeyService? service = null;
            if (_withService)
            {
                service = new AppLock.App.Services.HotKeyService(new NullLogger());
                service.Apply(AppLock.App.Services.HotKeyAction.UnlockPicker, new HotKeyDefinition
                {
                    Control = true, Alt = true, VirtualKey = VkK,
                });
                Console.WriteLine($"    AppLock holds Ctrl+Alt+K: {service.IsRegistered(AppLock.App.Services.HotKeyAction.UnlockPicker)}");

                // Exactly the wiring App installs.
                HotKeyBox.CaptureStarted += (_, _) => service.SuspendAll();
                HotKeyBox.CaptureEnded += (_, _) => service.ResumeAll();
            }

            if (_withGlobalHotKey)
            {
                var claimed = RegisterHotKey(helper.Handle, ProbeHotKeyId,
                    ModControl | ModAlt | ModNoRepeat, VkK);
                Console.WriteLine($"    claimed Ctrl+Alt+K as a global shortcut first: {claimed}");
            }

            // Creating the shortcut sink is a window creation, and that moves activation. The real
            // application does it at startup, long before any settings window exists; the probe has
            // to put activation back by hand.
            window.Activate();
            Pump();
            Thread.Sleep(250);
            Pump();

            // --- click the field exactly where a user would ----------------------
            var origin = box.PointToScreen(new System.Windows.Point(box.ActualWidth / 2, box.ActualHeight / 2));
            Click((int)origin.X, (int)origin.Y);
            Pump();
            Thread.Sleep(250);
            Pump();

            var focused = box.IsKeyboardFocusWithin;
            Console.WriteLine($"    after the click, the field has keyboard focus: {focused}");
            Capture(Path.Combine(outputDir, "hotkey-01-clicked.png"));

            // --- press a new combination ----------------------------------------
            var before = HotKeyFormatter.Describe(box.HotKey);
            SendCtrlAltK();
            Pump();
            Thread.Sleep(250);
            Pump();

            var after = HotKeyFormatter.Describe(box.HotKey);
            Console.WriteLine($"    combination before: {before}");
            Console.WriteLine($"    combination after : {after}");
            Capture(Path.Combine(outputDir, "hotkey-02-captured.png"));

            ok = focused && !string.Equals(before, after, StringComparison.Ordinal);

            if (_withGlobalHotKey)
                UnregisterHotKey(helper.Handle, ProbeHotKeyId);

            if (service is not null)
            {
                Console.WriteLine($"    while the field is listening, the shortcut is released: {service.IsSuspended}");

                // Leave the field the way a user would: move to another control.
                elsewhere.Focus();
                Pump();
                Thread.Sleep(200);
                Pump();

                Console.WriteLine($"      still suspended? {service.IsSuspended}   "
                                  + $"still focused? {box.IsKeyboardFocusWithin}   "
                                  + $"registered? {service.IsRegistered(AppLock.App.Services.HotKeyAction.UnlockPicker)}   "
                                  + $"error: {service.ErrorFor(AppLock.App.Services.HotKeyAction.UnlockPicker) ?? "none"}");
                var restored = !service.IsSuspended
                               && service.IsRegistered(AppLock.App.Services.HotKeyAction.UnlockPicker);
                Console.WriteLine($"    after leaving the field, the shortcut is claimed again: {restored}");
                ok = ok && restored;

                ok = SavingWhileCapturingKeepsTheShortcut(service) && ok;
                service.Dispose();
            }

            Console.WriteLine(ok
                ? "    OK: the field accepted a click, recorded the new combination, and the"
                  + " shortcuts came back"
                : "    FAIL: clicking the field did not let the user change the combination");

            window.Close();
            app.Shutdown();
        };

        window.Show();
        app.Run();
        return ok ? 0 : 1;
    }

    /// <summary>
    /// The whole settings round trip, in order: the field takes focus, the view model saves the new
    /// combination while the field still has it, then focus leaves.
    ///
    /// This is where a newly configured shortcut used to disappear. Saving re-registered it
    /// immediately even though the shortcuts were meant to be released, and the release on the way
    /// out then tried to register the same combination a second time, got
    /// ERROR_HOTKEY_ALREADY_REGISTERED, and dropped it. The setting looked saved and nothing worked.
    /// </summary>
    private static bool SavingWhileCapturingKeepsTheShortcut(AppLock.App.Services.HotKeyService service)
    {
        const AppLock.App.Services.HotKeyAction action = AppLock.App.Services.HotKeyAction.UnlockPicker;
        var chosen = new HotKeyDefinition { Control = true, Shift = true, VirtualKey = 0x4A }; // Ctrl+Shift+J

        Console.WriteLine();
        Console.WriteLine("    the settings round trip: focus, save, blur");

        service.SuspendAll();                 // the field takes focus
        service.Apply(action, chosen);        // the view model writes the setting straight away
        var quietWhileTyping = service.IsSuspended;
        service.ResumeAll();                  // focus leaves the field

        var registered = service.IsRegistered(action);
        var error = service.ErrorFor(action);

        Console.WriteLine($"      still released while the field had focus: {quietWhileTyping}");
        Console.WriteLine($"      registered afterwards                   : {registered}");
        Console.WriteLine($"      error reported                          : {error ?? "none"}");

        var ok = quietWhileTyping && registered && error is null;
        Console.WriteLine(ok
            ? "      OK: a shortcut configured from the settings window survives"
            : "      FAIL: the shortcut was lost between saving it and leaving the field");

        return ok;
    }

    /// <summary>Lets WPF finish the work the probe just triggered before it looks at the result.</summary>
    private static void Pump() =>
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
            () => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);

    private static void Capture(string path)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
        bitmap.Save(path, ImageFormat.Png);
    }

    // --- input synthesis ------------------------------------------------------

    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const byte VkControl = 0x11;
    private const byte VkMenu = 0x12;
    private const byte VkK = 0x4B;
    private const uint KeyUp = 0x0002;

    private static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(80);
        mouse_event(MouseLeftDown, 0, 0, 0, UIntPtr.Zero);
        Thread.Sleep(40);
        mouse_event(MouseLeftUp, 0, 0, 0, UIntPtr.Zero);
    }

    private static void SendCtrlAltK()
    {
        keybd_event(VkControl, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkK, 0, 0, UIntPtr.Zero);
        Thread.Sleep(60);
        keybd_event(VkK, 0, KeyUp, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);
        keybd_event(VkControl, 0, KeyUp, UIntPtr.Zero);
    }

    private const int ProbeHotKeyId = 0xB001;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
