using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AppLock.App.Views;

/// <summary>
/// The main window is only a viewer. Protection, the tray icon and the global shortcut all live in
/// services that outlive it, so closing this window changes nothing about what is enforced.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Clicking empty space in a WPF window does not move keyboard focus, because empty space is
        // not focusable. The search field therefore kept the caret and its focus ring for the rest
        // of the session, which reads as "it will not let go".
        PreviewMouseLeftButtonDown += ReleaseFocusOnBackgroundClick;
        SourceInitialized += RestoreTheCaptionStyle;
    }

    /// <summary>
    /// Gives the window back the one style it needs to animate.
    ///
    /// Windows only plays the minimise and restore animations for a window that carries
    /// WS_CAPTION, and WindowStyle="None" takes it away - so this window vanished and reappeared
    /// instantly while every other window on the desktop glided. Measured before touching anything:
    /// the style was 0x360F0000, with the minimise and maximise boxes present and the caption bit
    /// missing, on a machine where the system animation setting was on.
    ///
    /// Nothing is drawn as a result. WindowChrome already extends the client area over the whole
    /// frame, so the caption exists as far as the window manager is concerned and as far as the
    /// user is concerned it does not exist at all - which is precisely the arrangement every
    /// custom-chrome application uses.
    /// </summary>
    private void RestoreTheCaptionStyle(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;

        var style = GetWindowLong(handle, GwlStyle);
        if ((style & WsCaption) == WsCaption)
            return;

        _ = SetWindowLong(handle, GwlStyle, style | WsCaption);
    }

    private const int GwlStyle = -16;
    private const int WsCaption = 0x00C00000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr handle, int index, int value);

    private void ReleaseFocusOnBackgroundClick(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
            return;

        // Only text entry is affected: buttons and list rows manage their own focus, and stealing
        // it from them would break keyboard navigation.
        if (focused is not TextBoxBase and not System.Windows.Controls.PasswordBox)
            return;

        if (e.OriginalSource is DependencyObject source && IsWithin(source, focused))
            return;

        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, null);
    }

    private static bool IsWithin(DependencyObject candidate, DependencyObject ancestor)
    {
        for (var node = candidate; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, ancestor))
                return true;
        }

        return false;
    }

    // --- custom title bar -------------------------------------------------------

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>
    /// Closing only hides the window: AppLock keeps enforcing from the tray. Actually quitting goes
    /// through the tray menu, which applies the exit-protection policy.
    /// </summary>
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void MoreActions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.ContextMenu is null)
            return;

        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }
}
