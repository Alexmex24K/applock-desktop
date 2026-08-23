using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Hosting;

namespace AppLock.Tests;

/// <summary>
/// Measures whether the main window actually animates when it is minimised and restored.
///
/// "It animates now" is not something to take on trust from a code change, and a screenshot cannot
/// show motion. So this films it: it triggers the minimise, grabs frames a few milliseconds apart,
/// and counts how much of the window is still on screen in each one. A window that is animating
/// leaves a trail of partial frames; one that simply disappears goes from all to nothing between
/// two consecutive grabs.
///
///   AppLock.Tests.exe --ui-animation &lt;AppLock.exe&gt; [output-dir]
/// </summary>
public static class WindowAnimationProbe
{
    private const int FrameCount = 14;
    private const int FrameIntervalMs = 25;

    public static int Run(string appLockExe, string outputDir)
    {
        Console.WriteLine();
        Console.WriteLine("  Minimise and restore animations");
        Console.WriteLine("  -------------------------------");

        if (!File.Exists(appLockExe) || File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine("  ABORT: missing executable, or a real configuration is present.");
            return 2;
        }

        Directory.CreateDirectory(outputDir);

        if (!SystemAnimationsEnabled())
        {
            Console.WriteLine("  INCONCLUSIVE: this machine has window animations turned off in");
            Console.WriteLine("  Windows itself, so nothing here could animate whatever the code says.");
            return 2;
        }

        Process? app = null;

        try
        {
            UiDemo.ProvisionForProbe(0);

            app = Process.Start(new ProcessStartInfo { FileName = appLockExe, UseShellExecute = false });
            if (app is null)
                return 1;

            if (!WaitFor(() => MainWindow(app) != IntPtr.Zero, 25_000))
            {
                Console.WriteLine("  FAIL: no main window appeared.");
                return 1;
            }

            Thread.Sleep(3000);
            var window = MainWindow(app);

            Console.WriteLine($"    WS_CAPTION present: {HasCaption(window)}  "
                              + "(Windows will not animate a window without it)");

            // The whole screen, not the window's rectangle. Minimising shrinks the window towards
            // the taskbar, so within a couple of frames there is nothing left inside its original
            // bounds whether it animated or not - measuring there answers the wrong question.
            var area = ScreenArea();

            // --- minimise ---------------------------------------------------------
            Console.WriteLine("  [1] minimising");
            _ = PostMessage(window, WmSysCommand, new IntPtr(ScMinimize), IntPtr.Zero);
            var down = Film(area, Path.Combine(outputDir, "minimise"));

            WaitFor(() => IsIconic(window), 4000);
            Thread.Sleep(600);

            // --- restore ----------------------------------------------------------
            Console.WriteLine("  [2] restoring");
            _ = PostMessage(window, WmSysCommand, new IntPtr(ScRestore), IntPtr.Zero);
            var up = Film(area, Path.Combine(outputDir, "restore"));

            // --- and nothing about the window changed to get it ---------------------
            // WS_CAPTION is a real window style, so the thing to check is that Windows did not
            // start drawing a real title bar or mis-size the maximised window over the taskbar.
            Console.WriteLine("  [3] checking the window still looks and behaves the same");
            Grab(area).Save(Path.Combine(outputDir, "state-01-normal.png"), ImageFormat.Png);

            _ = PostMessage(window, WmSysCommand, new IntPtr(ScMaximize), IntPtr.Zero);
            Thread.Sleep(1200);
            Grab(area).Save(Path.Combine(outputDir, "state-02-maximised.png"), ImageFormat.Png);

            GetWindowRect(window, out var maximised);
            var work = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea
                       ?? new Rectangle(0, 0, 1920, 1040);

            var coversTaskbar = maximised.Bottom > work.Bottom + 8;
            Console.WriteLine($"      maximised to {maximised.Right - maximised.Left}"
                              + $"x{maximised.Bottom - maximised.Top}, work area is {work.Width}x{work.Height}");
            Console.WriteLine(coversTaskbar
                ? "      FAIL: it is covering the taskbar"
                : "      it respects the taskbar");

            _ = PostMessage(window, WmSysCommand, new IntPtr(ScRestore), IntPtr.Zero);
            Thread.Sleep(1200);
            Grab(area).Save(Path.Combine(outputDir, "state-03-restored.png"), ImageFormat.Png);

            var minimiseAnimated = Partial(down) > 0;
            var restoreAnimated = Partial(up) > 0;

            Console.WriteLine();
            Console.WriteLine($"    minimise: {Describe(down)}");
            Console.WriteLine($"    restore : {Describe(up)}");

            var ok = minimiseAnimated && restoreAnimated && !coversTaskbar;
            Console.WriteLine(ok
                ? "  OK: both directions pass through intermediate frames - it animates"
                : "  FAIL: the window jumps straight from present to absent");

            return ok ? 0 : 1;
        }
        finally
        {
            UiDemo.ShutDownForProbe(app);
        }
    }

    /// <summary>
    /// Grabs a burst of frames and reports, for each, how much of the window is still there.
    /// </summary>
    private static double[] Film(Rectangle area, string prefix)
    {
        var frames = new Bitmap[FrameCount];

        for (var i = 0; i < FrameCount; i++)
        {
            frames[i] = Grab(area);
            Thread.Sleep(FrameIntervalMs);
        }

        // Everything is judged against how the screen ends up. A frame that matches the ending is
        // a frame after the movement finished; one that does not is the movement itself.
        Thread.Sleep(700);
        using var settled = Grab(area);

        var similarity = new double[FrameCount];

        for (var i = 0; i < FrameCount; i++)
        {
            similarity[i] = Similarity(settled, frames[i]);

            if (similarity[i] is > 0.02 and < 0.98)
                frames[i].Save($"{prefix}-{i:00}.png", ImageFormat.Png);

            frames[i].Dispose();
        }

        return similarity;
    }

    private static Rectangle ScreenArea() =>
        System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);

    /// <summary>Frames caught mid-movement: not yet the screen the motion ends on.</summary>
    private static int Partial(double[] similarity) =>
        similarity.Count(s => s is > 0.02 and < 0.98);

    private static string Describe(double[] similarity)
    {
        var partial = Partial(similarity);
        var trail = string.Join(" ", similarity.Select(s => $"{s * 100:F0}%"));
        return $"{partial} intermediate frame(s) of {FrameCount}   [{trail}]";
    }

    /// <summary>How much of <paramref name="frame"/> already matches where things end up.</summary>
    private static double Similarity(Bitmap before, Bitmap frame)
    {
        if (before.Width != frame.Width || before.Height != frame.Height)
            return 0;

        var same = 0;
        var total = 0;

        // Sampled on a grid: comparing a million pixels ten times would itself take long enough to
        // distort what is being measured.
        for (var y = 0; y < before.Height; y += 8)
        {
            for (var x = 0; x < before.Width; x += 8)
            {
                total++;
                if (before.GetPixel(x, y) == frame.GetPixel(x, y))
                    same++;
            }
        }

        return total == 0 ? 0 : (double)same / total;
    }

    private static Bitmap Grab(Rectangle area)
    {
        var bitmap = new Bitmap(Math.Max(area.Width, 1), Math.Max(area.Height, 1),
            PixelFormat.Format32bppArgb);

        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size);
        return bitmap;
    }

    private static IntPtr MainWindow(Process app)
    {
        app.Refresh();
        return app.HasExited ? IntPtr.Zero : app.MainWindowHandle;
    }

    private static bool HasCaption(IntPtr window) =>
        (GetWindowLong(window, GwlStyle) & WsCaption) == WsCaption;

    /// <summary>Whether Windows itself is willing to animate anything.</summary>
    private static bool SystemAnimationsEnabled()
    {
        var info = new AnimationInfo { Size = (uint)Marshal.SizeOf<AnimationInfo>() };
        return SystemParametersInfo(SpiGetAnimation, info.Size, ref info, 0) && info.MinAnimate != 0;
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(100);
        }

        return false;
    }

    private const int GwlStyle = -16;
    private const int WsCaption = 0x00C00000;
    private const int WmSysCommand = 0x0112;
    private const int ScMinimize = 0xF020;
    private const int ScRestore = 0xF120;
    private const int ScMaximize = 0xF030;
    private const uint SpiGetAnimation = 0x0048;

    [StructLayout(LayoutKind.Sequential)]
    private struct AnimationInfo
    {
        public uint Size;
        public int MinAnimate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint param, ref AnimationInfo info, uint update);
}
