using System.Windows;
using System.Windows.Input;
using AppLock.App.ViewModels;

namespace AppLock.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow() => InitializeComponent();

    private SettingsViewModel? ViewModel => DataContext as SettingsViewModel;

    // PasswordBox.Password is not a DependencyProperty, so it cannot be bound. Pushing the value
    // through explicitly keeps the PIN out of the binding engine's caches too.
    private void CurrentPin_Changed(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
            ViewModel.CurrentPin = CurrentPinBox.Password;
    }

    private void NewPin_Changed(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
            ViewModel.NewPin = NewPinBox.Password;
    }

    private void ConfirmPin_Changed(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not null)
            ViewModel.ConfirmPin = ConfirmPinBox.Password;
    }

    /// <summary>Clears the boxes after the command has run, whatever the outcome.</summary>
    private void ChangePin_Click(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (ViewModel is { PinMessageIsError: false })
            {
                CurrentPinBox.Clear();
                NewPinBox.Clear();
                ConfirmPinBox.Clear();
            }
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
