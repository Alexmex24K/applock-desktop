using System.Windows;
using System.Windows.Input;
using AppLock.App.ViewModels;

namespace AppLock.App.Views;

public partial class PinPromptWindow : Window
{
    public PinPromptWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Same reason as the lock screen: AppLock is a tray application, so Windows will not hand
        // it the keyboard just because it asked. See ForegroundActivator.
        Services.ForegroundActivator.Take(this);
        Keyboard.Focus(this);

        if (DataContext is PinPadViewModel viewModel)
            viewModel.ShakeRequested += (_, _) => Dots.Shake();
    }

    /// <summary>
    /// Keyboard handling lives in the window rather than in a text control: nothing in the visual
    /// tree ever holds the typed digits.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not PinPadViewModel viewModel)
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
                DialogResult = false;
                e.Handled = true;
                break;
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
