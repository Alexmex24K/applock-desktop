using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace AppLock.App.Views;

/// <summary>Data for a one-question action sheet.</summary>
public sealed class ConfirmSheetModel
{
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string ConfirmText { get; init; } = "Aceptar";

    /// <summary>False when the sheet is telling the user something rather than asking.</summary>
    public bool ShowCancel { get; init; } = true;

    public Visibility CancelVisibility => ShowCancel ? Visibility.Visible : Visibility.Collapsed;
    public BitmapImage? Icon { get; init; }

    public Visibility IconMissingVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// A yes/no sheet in the product's own visual language, rather than a Windows MessageBox that would
/// ignore the theme entirely. Esc and clicking away both mean "no".
/// </summary>
public partial class ConfirmSheetWindow : Window
{
    public ConfirmSheetWindow()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            Activate();
            ConfirmButton.Focus();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;

            Dismiss(false);
            e.Handled = true;
        };
    }

    /// <summary>
    /// Answers "no" and closes immediately, for when another AppLock shortcut supersedes the
    /// question. Skips the fade so the window that replaces it is not layered over a ghost.
    /// </summary>
    public void CancelNow()
    {
        if (_closing)
            return;

        _closing = true;
        Confirmed = false;
        Close();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => Dismiss(true);

    private void Cancel_Click(object sender, RoutedEventArgs e) => Dismiss(false);

    /// <summary>True only when the user chose the affirmative action.</summary>
    public bool Confirmed { get; private set; }

    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(190));

    private bool _closing;

    /// <summary>Answers, then leaves the way it arrived. Safe to call repeatedly.</summary>
    private void Dismiss(bool confirmed)
    {
        if (_closing)
            return;

        _closing = true;
        Confirmed = confirmed;

        // Let go of the top of the z-order before fading. A topmost modal window that is invisible
        // but not yet closed keeps the window underneath from settling, and the hand-back when it
        // finally closes reads as the application behind flickering.
        Topmost = false;

        var shrink = new DoubleAnimation(0.99, FadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };

        if (Card.RenderTransform is TransformGroup group
            && group.Children.Count > 0
            && group.Children[0] is ScaleTransform scale)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        }

        var fade = new DoubleAnimation(0, FadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}
