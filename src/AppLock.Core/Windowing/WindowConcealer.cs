using System;
using System.Threading;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;
using AppLock.Core.Models;

namespace AppLock.Core.Windowing;

/// <summary>
/// Hides a window belonging to another process without touching its process.
///
/// The pipeline and the reasoning behind each step are documented in docs/01-analisis-tecnico.md.
/// In short:
///   cloak (no frame leaks during the transition, and the app is not notified)
///   -> remove the taskbar button
///   -> SW_HIDE (kills rendering, hit-testing, Alt+Tab and the thumbnail in one move)
///   -> verify, because none of these calls report whether the app fought back
///   -> degrade to tool-window + transparent + off-screen if verification fails
///
/// ShowWindowAsync is used rather than ShowWindow: the synchronous variant does a cross-process
/// SendMessage and would block us on a hung application.
/// </summary>
public sealed class WindowConcealer : IWindowConcealer
{
    private const string Category = "Concealer";

    /// <summary>How long we wait for the app's UI thread to process the hide before degrading.</summary>
    private const int VerifyTimeoutMs = 300;
    private const int VerifyPollMs = 15;

    private readonly ILogger _logger;
    private readonly IAuditLog _audit;

    public WindowConcealer(ILogger logger, IAuditLog audit)
    {
        _logger = logger;
        _audit = audit;
    }

    public ConcealedWindow? Conceal(WindowInfo window, string appId, ConcealmentStrategy strategy,
        bool disableInput)
    {
        ArgumentNullException.ThrowIfNull(window);

        var hWnd = window.Handle;
        if (hWnd == IntPtr.Zero || !NativeMethods.IsWindow(hWnd))
            return null;

        NativeMethods.GetWindowRect(hWnd, out var rect);

        var record = new ConcealedWindow
        {
            Handle = hWnd,
            ProcessId = window.ProcessId,
            AppId = appId,
            Title = window.Title,
            OriginalVisible = NativeMethods.IsWindowVisible(hWnd),
            OriginalCloaked = NativeMethods.IsCloaked(hWnd),
            OriginalEnabled = NativeMethods.IsWindowEnabled(hWnd),
            OriginalExStyle = (int)NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64(),
            OriginalMinimized = NativeMethods.IsIconic(hWnd),
            OriginalLeft = rect.Left,
            OriginalTop = rect.Top,
            OriginalWidth = rect.Width,
            OriginalHeight = rect.Height,
        };

        var applied = Apply(record, strategy, disableInput, verify: true);
        record.Verified = applied;

        if (!applied)
        {
            _audit.Record(AuditEventType.ConcealmentFailed,
                $"'{Describe(record)}' resisted every concealment technique", appId);
            _logger.Warn(Category, $"Could not conceal {Describe(record)}.");
        }
        else
        {
            _logger.Debug(Category, $"Concealed {Describe(record)}.");
        }

        return record;
    }

    public bool Reconceal(ConcealedWindow record, ConcealmentStrategy strategy, bool disableInput)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!NativeMethods.IsWindow(record.Handle))
            return false;

        // Re-imposition runs on the watchdog path and must be fast: no verification poll, the next
        // WinEvent will tell us if it did not take.
        var result = Apply(record, strategy, disableInput, verify: false);
        if (result)
            _audit.Record(AuditEventType.WindowReconcealed, Describe(record), record.AppId);

        return result;
    }

    public bool RequestClose(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !NativeMethods.IsWindow(handle))
            return false;

        // Posted rather than sent: SendMessage across processes blocks on the target's message
        // loop, and this runs on the unlock path where a hung app must not freeze AppLock.
        return NativeMethods.PostMessage(handle, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public bool IsWindowAlive(IntPtr handle) =>
        handle != IntPtr.Zero && NativeMethods.IsWindow(handle);

    public bool IsStillConcealed(ConcealedWindow record, ConcealmentStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(record);

        // A window that no longer exists cannot expose anything.
        return IsHidden(record.Handle, strategy);
    }

    public void Restore(ConcealedWindow record, bool bringToFront)
    {
        ArgumentNullException.ThrowIfNull(record);

        var hWnd = record.Handle;
        if (hWnd == IntPtr.Zero || !NativeMethods.IsWindow(hWnd))
            return;

        // Undo in the exact reverse order of application so the app never observes an
        // intermediate state it did not have before.
        if (record.AppliedDisable && record.OriginalEnabled)
            NativeMethods.EnableWindow(hWnd, true);

        if (record.AppliedMove)
        {
            NativeMethods.SetWindowPos(hWnd, IntPtr.Zero,
                record.OriginalLeft, record.OriginalTop, record.OriginalWidth, record.OriginalHeight,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
        }

        if (record.AppliedExStyle)
        {
            NativeMethods.SetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE,
                new IntPtr(record.OriginalExStyle));
            NativeMethods.SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER
                | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
        }

        if (record.AppliedHide && record.OriginalVisible)
        {
            // SW_SHOWNA restores visibility in the window's current state (minimized stays
            // minimized) without stealing focus; whether to activate is the caller's decision.
            NativeMethods.ShowWindowAsync(hWnd, NativeMethods.SW_SHOWNA);
        }

        if (record.AppliedCloak && !record.OriginalCloaked)
            NativeMethods.SetCloaked(hWnd, false);

        if (record.AppliedTaskbarRemoval)
            ShellInterop.SetTaskbarButton(hWnd, visible: true);

        if (bringToFront && !record.OriginalMinimized)
            TryBringToFront(hWnd);

        _audit.Record(AuditEventType.WindowRestored, Describe(record), record.AppId);
        _logger.Debug(Category, $"Restored {Describe(record)}.");
    }

    // --- pipeline -----------------------------------------------------------

    private bool Apply(ConcealedWindow record, ConcealmentStrategy strategy, bool disableInput, bool verify)
    {
        var hWnd = record.Handle;

        switch (strategy)
        {
            case ConcealmentStrategy.Cloak:
                ApplyCloak(record);
                break;

            case ConcealmentStrategy.Hide:
                ApplyHide(record);
                break;

            case ConcealmentStrategy.OffScreen:
                ApplyOffScreen(record);
                break;

            case ConcealmentStrategy.Auto:
            default:
                ApplyCloak(record);
                ApplyTaskbarRemoval(record);
                ApplyHide(record);
                break;
        }

        if (disableInput)
            ApplyDisable(record);

        if (!verify)
            return IsHidden(hWnd, strategy);

        if (WaitUntilHidden(hWnd, strategy))
            return true;

        // The application refused to hide (Electron/Qt tray logic, or it re-showed itself).
        // Degrade rather than give up.
        if (strategy != ConcealmentStrategy.OffScreen)
        {
            _logger.Warn(Category, $"{Describe(record)} resisted; falling back to off-screen relocation.");
            ApplyOffScreen(record);
            ApplyTaskbarRemoval(record);
            ApplyDisable(record);
            return WaitUntilHidden(hWnd, ConcealmentStrategy.OffScreen) || IsOffScreen(hWnd);
        }

        return IsOffScreen(hWnd);
    }

    private static void ApplyCloak(ConcealedWindow record)
    {
        if (record.AppliedCloak || record.OriginalCloaked)
            return;

        if (NativeMethods.SetCloaked(record.Handle, true))
            record.AppliedCloak = true;
    }

    private static void ApplyHide(ConcealedWindow record)
    {
        if (NativeMethods.ShowWindowAsync(record.Handle, NativeMethods.SW_HIDE))
            record.AppliedHide = true;
        else if (record.OriginalVisible)
            record.AppliedHide = true; // The call can report false when the window was already hidden.
    }

    private static void ApplyTaskbarRemoval(ConcealedWindow record)
    {
        if (record.AppliedTaskbarRemoval)
            return;

        if (ShellInterop.SetTaskbarButton(record.Handle, visible: false))
            record.AppliedTaskbarRemoval = true;
    }

    private static void ApplyOffScreen(ConcealedWindow record)
    {
        var hWnd = record.Handle;

        // WS_EX_TOOLWINDOW removes it from Alt+Tab; WS_EX_TRANSPARENT makes it invisible to
        // hit-testing so clicks fall through to whatever is underneath.
        var exStyle = record.OriginalExStyle;
        var newExStyle = (exStyle | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TRANSPARENT)
                         & ~NativeMethods.WS_EX_APPWINDOW;

        if (newExStyle != exStyle)
        {
            NativeMethods.SetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE, new IntPtr(newExStyle));
            record.AppliedExStyle = true;
        }

        if (NativeMethods.SetWindowPos(hWnd, IntPtr.Zero,
                NativeMethods.OFFSCREEN_X, NativeMethods.OFFSCREEN_Y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE
                | NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_FRAMECHANGED))
        {
            record.AppliedMove = true;
        }
    }

    private static void ApplyDisable(ConcealedWindow record)
    {
        if (record.AppliedDisable || !record.OriginalEnabled)
            return;

        NativeMethods.EnableWindow(record.Handle, false);
        record.AppliedDisable = true;
    }

    private static bool WaitUntilHidden(IntPtr hWnd, ConcealmentStrategy strategy)
    {
        var deadline = Environment.TickCount64 + VerifyTimeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (IsHidden(hWnd, strategy))
                return true;

            Thread.Sleep(VerifyPollMs);
        }

        return IsHidden(hWnd, strategy);
    }

    /// <summary>
    /// A window counts as hidden when it is gone, or not visible (no rendering, no hit-testing),
    /// or cloaked AND out of the way.
    ///
    /// Cloaked-but-on-screen is deliberately NOT enough under Auto: WS_VISIBLE is still set, so the
    /// window keeps swallowing every click inside its invisible rectangle. The one exception is the
    /// explicit Cloak strategy, where the user has opted into that trade-off knowingly.
    /// </summary>
    private static bool IsHidden(IntPtr hWnd, ConcealmentStrategy strategy)
    {
        if (!NativeMethods.IsWindow(hWnd))
            return true;

        if (!NativeMethods.IsWindowVisible(hWnd))
            return true;

        if (!NativeMethods.IsCloaked(hWnd))
            return false;

        return strategy == ConcealmentStrategy.Cloak || IsOffScreen(hWnd);
    }

    private static bool IsOffScreen(IntPtr hWnd)
    {
        if (!NativeMethods.GetWindowRect(hWnd, out var rect))
            return false;

        return rect.Left <= NativeMethods.OFFSCREEN_X + 1000 && rect.Top <= NativeMethods.OFFSCREEN_Y + 1000;
    }

    /// <summary>
    /// Foreground activation from a background process is blocked by Windows unless we borrow the
    /// input queue of the current foreground thread. Best effort: failure only means the user has
    /// to click the window once.
    /// </summary>
    private static void TryBringToFront(IntPtr hWnd)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == hWnd)
            return;

        var foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = NativeMethods.GetCurrentThreadId();

        var attached = foregroundThread != 0
                       && foregroundThread != currentThread
                       && NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);

        try
        {
            NativeMethods.BringWindowToTop(hWnd);
            NativeMethods.SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached)
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    private static string Describe(ConcealedWindow record)
    {
        var title = string.IsNullOrWhiteSpace(record.Title) ? "(untitled)" : record.Title;
        return $"hwnd=0x{record.Handle.ToInt64():X} pid={record.ProcessId} \"{Truncate(title, 40)}\"";
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "...";
}
