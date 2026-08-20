using System.Windows;
using System.Windows.Input;
using AppLock.App.ViewModels;

namespace AppLock.App.Views;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private SetupViewModel? ViewModel => DataContext as SetupViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Focus();

        if (ViewModel is not null)
            ViewModel.ShakeRequested += (_, _) => Dots.Shake();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel || viewModel.IsAppsStep)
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
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
