using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AppLock.App.Views;

/// <summary>
/// Always-on-top badge in the top-left corner listing the applications that are currently locked.
///
/// It is deliberately inert: click-through, never activated, absent from Alt+Tab and the taskbar.
/// An indicator that could steal focus or swallow a click would be worse than no indicator, and the
/// whole point is that it must not get in the way of whatever is underneath it.
/// </summary>
public partial class LockOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    /// <summary>Gap from the working-area corner, in device-independent pixels.</summary>
    private const double CornerInset = 16;

    public LockOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => Reposition();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();

        // WS_EX_TRANSPARENT makes the window invisible to hit-testing, so clicks land on whatever
        // is behind it. WS_EX_NOACTIVATE keeps it from taking focus, WS_EX_TOOLWINDOW keeps it out
        // of Alt+Tab.
        SetWindowLongPtr(handle, GwlExStyle,
            new IntPtr(exStyle | WsExTransparent | WsExToolWindow | WsExNoActivate));

        Reposition();
    }

    /// <summary>Which corner to hug. Changing it moves the badge on the next reposition.</summary>
    public AppLock.Core.Models.OverlayCorner Corner { get; set; } =
        AppLock.Core.Models.OverlayCorner.TopLeft;

    /// <summary>
    /// Anchors to the primary monitor's working area rather than to the raw screen bounds, so the
    /// badge never lands underneath a docked taskbar whichever edge it is on.
    /// </summary>
    public void Reposition()
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea;
        if (area is not { } bounds)
            return;

        var source = PresentationSource.FromVisual(this);
        var scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var left = bounds.Left / scaleX;
        var top = bounds.Top / scaleY;
        var right = bounds.Right / scaleX;
        var bottom = bounds.Bottom / scaleY;

        // ActualWidth is zero until the first layout pass; SizeChanged calls back in, so the
        // right-hand corners settle on the second pass rather than sticking to the edge.
        var width = ActualWidth;
        var height = ActualHeight;

        Left = Corner is AppLock.Core.Models.OverlayCorner.TopRight
                      or AppLock.Core.Models.OverlayCorner.BottomRight
            ? right - width - CornerInset
            : left + CornerInset;

        Top = Corner is AppLock.Core.Models.OverlayCorner.BottomLeft
                     or AppLock.Core.Models.OverlayCorner.BottomRight
            ? bottom - height - CornerInset
            : top + CornerInset;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
