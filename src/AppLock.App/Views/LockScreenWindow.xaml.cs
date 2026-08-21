using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AppLock.App.ViewModels;

namespace AppLock.App.Views;

/// <summary>
/// Full-screen PIN surface, one instance per monitor so focus cannot simply be moved to another
/// screen. It is a PIN prompt, not the concealment mechanism: the protected windows are already
/// hidden by the time this appears.
/// </summary>
public partial class LockScreenWindow : Window
{
    public LockScreenWindow(System.Drawing.Rectangle screenBounds, bool isPrimary)
    {
        InitializeComponent();

        IsPrimary = isPrimary;
        _screenBounds = screenBounds;

        // Positioned manually in device pixels rather than maximized: a maximized transparent
        // window covers the taskbar and behaves badly on mixed-DPI multi-monitor setups.
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private readonly System.Drawing.Rectangle _screenBounds;

    public bool IsPrimary { get; }

    private void OnSourceInitialized(object? sender, System.EventArgs e)
    {
        var source = PresentationSource.FromVisual(this);
        var scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        Left = _screenBounds.Left / scaleX;
        Top = _screenBounds.Top / scaleY;
        Width = _screenBounds.Width / scaleX;
        Height = _screenBounds.Height / scaleY;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        FocusPin();

        if (DataContext is PinPadViewModel viewModel)
            viewModel.ShakeRequested += (_, _) => Dots.Shake();
    }

    /// <summary>
    /// Takes the keyboard, not merely the screen.
    ///
    /// Activate() alone was not enough and failed without saying so: Windows refuses the foreground
    /// to a background process, and AppLock is always the background process because it lives in
    /// the tray. The PIN screen appeared and the keys went somewhere else, so the user had to click
    /// it first. Typing digits at a lock screen you have to click first is not a lock screen.
    /// </summary>
    public void FocusPin()
    {
        Services.ForegroundActivator.Take(this);
        Keyboard.Focus(this);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not LockScreenViewModel viewModel)
            return;

        switch (e.Key)
        {
            case >= Key.D0 and <= Key.D9:
                viewModel.AppendDigit((char)('0' + (e.Key - Key.D0)));
                e.Handled = true;
                break;

            case >= Key.NumPad0 and <= Key.NumPad9:
                viewModel.AppendDigit((char)('0' + (e.Key - Key.NumPad0)));
                e.Handled = true;
                break;

            case Key.Back or Key.Delete:
                viewModel.Backspace();
                e.Handled = true;
                break;

            case Key.Escape:
                // Dismissing only closes this prompt. The application stays locked and hidden;
                // there is nothing to reveal by pressing Esc.
                viewModel.DismissCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }
}
