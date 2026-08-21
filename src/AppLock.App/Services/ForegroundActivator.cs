using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AppLock.App.Services;

/// <summary>
/// Brings a window to the front and gives it the keyboard, even from a process the user is not
/// currently interacting with.
///
/// <para>
/// Windows deliberately refuses <c>SetForegroundWindow</c> to a background process, so that
/// programs cannot steal what someone is typing. AppLock lives in the tray, so it is always the
/// background process: calling <c>Activate()</c> put the PIN screen on screen and left the keyboard
/// where it was, and the user had to click the window before they could type. Silently - the call
/// returns false and nothing says why.
/// </para>
///
/// <para>
/// The way out is the documented one: attach our input queue to the foreground window's thread for
/// the moment it takes to make the call. While two threads share an input queue they also share
/// foreground rights, so the call is allowed. This is the same mechanism the Windows shell uses,
/// not a trick against the rule - and AppLock only ever does it in response to the user themselves
/// touching a locked application.
/// </para>
/// </summary>
internal static class ForegroundActivator
{
    /// <summary>Puts <paramref name="window"/> in front with the keyboard pointed at it.</summary>
    public static void Take(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;

        // The polite version first: when AppLock happens to be the foreground process already,
        // this is all that is needed and nothing else has to be disturbed.
        window.Activate();
        if (GetForegroundWindow() == handle)
        {
            window.Focus();
            return;
        }

        var foreground = GetForegroundWindow();
        var target = GetWindowThreadProcessId(handle, out _);
        var current = GetCurrentThreadId();
        var owner = foreground == IntPtr.Zero
            ? 0u
            : GetWindowThreadProcessId(foreground, out _);

        var attachedToOwner = owner != 0 && owner != current && AttachThreadInput(current, owner, true);
        var attachedToTarget = target != current && AttachThreadInput(current, target, true);

        try
        {
            // Minimised windows have to be told to come back before they can be focused; a
            // full-screen PIN surface is never minimised, but the PIN dialog can be.
            if (IsIconic(handle))
                ShowWindow(handle, SwRestore);

            SetForegroundWindow(handle);
            BringWindowToTop(handle);
            SetActiveWindow(handle);
            SetFocus(handle);
        }
        finally
        {
            if (attachedToTarget)
                AttachThreadInput(current, target, false);
            if (attachedToOwner)
                AttachThreadInput(current, owner, false);
        }

        window.Activate();
        window.Focus();
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attachTo, uint attachFrom, bool attach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
