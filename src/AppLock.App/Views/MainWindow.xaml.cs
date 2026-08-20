using System.Windows;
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
    }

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
