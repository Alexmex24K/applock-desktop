using System;
using System.Collections.Generic;
using AppLock.Core.Abstractions;
using AppLock.Core.Interop;
using AppLock.Core.Models;

namespace AppLock.Core.Windowing;

/// <summary>
/// Finds the top-level windows owned by a set of processes.
///
/// Two subtleties drive the filtering:
///  - Chromium creates message-only and zero-sized helper windows of class Chrome_WidgetWin_*.
///    Concealing those is harmless but pointless, and it inflates the window count shown to the
///    user, so anything with an empty rect is skipped.
///  - Owned windows (dialogs, popups) MUST be included. Hiding only the main window would leave a
///    modal dialog floating on screen with the app's content in it.
/// </summary>
public sealed class WindowEnumerator : IWindowEnumerator
{
    public IReadOnlyList<WindowInfo> GetTopLevelWindows(IReadOnlyCollection<int> processIds)
    {
        ArgumentNullException.ThrowIfNull(processIds);

        var wanted = new HashSet<int>(processIds);
        var found = new List<WindowInfo>();

        if (wanted.Count == 0)
            return found;

        NativeMethods.EnumWindows((hWnd, _unusedParam) =>
        {
            _ = NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (!wanted.Contains((int)pid))
                return true;

            var info = DescribeCore(hWnd, (int)pid);
            if (info is not null && IsInteresting(info))
                found.Add(info);

            return true;
        }, IntPtr.Zero);

        return found;
    }

    public WindowInfo? Describe(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !NativeMethods.IsWindow(handle))
            return null;

        _ = NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        return DescribeCore(handle, (int)pid);
    }

    public bool Exists(IntPtr handle) => handle != IntPtr.Zero && NativeMethods.IsWindow(handle);

    public WindowInfo? GetForegroundWindow()
    {
        var handle = NativeMethods.GetForegroundWindow();
        return handle == IntPtr.Zero ? null : Describe(handle);
    }

    public int GetWindowProcessId(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
            return 0;

        _ = NativeMethods.GetWindowThreadProcessId(handle, out var pid);
        return (int)pid;
    }

    private static WindowInfo? DescribeCore(IntPtr hWnd, int processId)
    {
        var style = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_STYLE).ToInt64();

        // Child windows are never concealed on their own: hiding the parent takes them with it.
        if ((style & NativeMethods.WS_CHILD) != 0)
            return null;

        return new WindowInfo
        {
            Handle = hWnd,
            ProcessId = processId,
            Title = NativeMethods.GetWindowTitle(hWnd),
            ClassName = NativeMethods.GetWindowClass(hWnd),
            IsVisible = NativeMethods.IsWindowVisible(hWnd),
            IsCloaked = NativeMethods.IsCloaked(hWnd),
        };
    }

    /// <summary>A window worth concealing: currently on screen and occupying real estate.</summary>
    private static bool IsInteresting(WindowInfo info)
    {
        if (!info.IsVisible)
            return false;

        if (!NativeMethods.GetWindowRect(info.Handle, out var rect))
            return false;

        // Minimized windows report a -32000 origin; they are still worth hiding because restoring
        // them from the taskbar would expose the content.
        var minimized = NativeMethods.IsIconic(info.Handle);
        if (minimized)
            return true;

        return rect.Width > 1 && rect.Height > 1;
    }
}
