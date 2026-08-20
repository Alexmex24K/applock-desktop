using System.Windows;
using System.Windows.Input;
using AppLock.App.ViewModels;

namespace AppLock.App.Views;

public partial class AddAppWindow : Window
{
    public AddAppWindow()
    {
        InitializeComponent();
        Closed += (_, _) => (DataContext as AddAppViewModel)?.Cancel();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;

            Close();
            e.Handled = true;
        };
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
