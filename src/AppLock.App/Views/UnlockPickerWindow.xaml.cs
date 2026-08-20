using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AppLock.App.Views;

/// <summary>
/// The chooser the global shortcut opens. It only names what is locked and routes to the PIN
/// prompt; it never unlocks anything by itself, because the shortcut is available to whoever is
/// sitting at the keyboard.
///
/// It also gets out of the way on its own: a window summoned by a global shortcut must not sit on
/// top of someone's work because they changed their mind.
/// </summary>
public partial class UnlockPickerWindow : Window
{
    /// <summary>
    /// Idle time before the sheet dismisses itself. The countdown restarts on any sign of
    /// attention - pointer inside, mouse moving, a key pressed - so it never yanks the list away
    /// from someone who is still reading it.
    /// </summary>
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Slightly longer than the entrance, and with almost no movement. A sheet that snaps out draws
    /// the eye to the moment it leaves, which is the one moment nothing needs looking at.
    /// </summary>
    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(190));

    private readonly DispatcherTimer _idleTimer;
    private bool _closing;

    public UnlockPickerWindow()
    {
        InitializeComponent();

        _idleTimer = new DispatcherTimer { Interval = IdleTimeout };
        _idleTimer.Tick += (_, _) => Dismiss();

        Loaded += (_, _) =>
        {
            Activate();

            // Queued rather than called straight away: at Loaded the ListBox has its items but not
            // necessarily its containers, and selecting an index with nothing to draw it on leaves
            // the sheet looking like nothing is chosen.
            Dispatcher.BeginInvoke(FocusFirstRow, DispatcherPriority.Loaded);

            _idleTimer.Start();
        };

        // Any sign that the user is engaged puts the clock back to zero.
        PreviewMouseMove += (_, _) => KeepAlive();
        PreviewMouseDown += (_, _) => KeepAlive();
        MouseEnter += (_, _) => KeepAlive();
        PreviewKeyDown += OnPreviewKeyDown;

        Deactivated += (_, _) => Dismiss();
        Closed += (_, _) => _idleTimer.Stop();
    }

    private void KeepAlive()
    {
        if (_closing)
            return;

        _idleTimer.Stop();
        _idleTimer.Start();
    }

    /// <summary>
    /// Puts the caret on the first application so the arrows work from the first keypress.
    ///
    /// A window summoned by a keyboard shortcut has to be finishable from the keyboard; landing on
    /// nothing would force the user back to the mouse they just avoided.
    /// </summary>
    private void FocusFirstRow()
    {
        if (AppList.Items.Count == 0)
            return;

        AppList.SelectedIndex = 0;
        AppList.UpdateLayout();

        if (AppList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem row)
        {
            row.Focus();
            return;
        }

        // Containers still not realised: ask again once the generator has caught up.
        AppList.Focus();
        AppList.ItemContainerGenerator.StatusChanged += OnContainersReady;
    }

    private void OnContainersReady(object? sender, EventArgs e)
    {
        if (AppList.ItemContainerGenerator.Status != GeneratorStatus.ContainersGenerated)
            return;

        AppList.ItemContainerGenerator.StatusChanged -= OnContainersReady;

        if (AppList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem row)
            row.Focus();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        KeepAlive();

        switch (e.Key)
        {
            case Key.Escape:
                Dismiss();
                e.Handled = true;
                return;

            case Key.Enter:
            case Key.Space:
                // Enter anywhere in the sheet means "the one I am on", which is what a list
                // implies. Buttons keep their own Enter because focus is on them, not here.
                if (Keyboard.FocusedElement is Button)
                    return;

                Activate(AppList.SelectedItem);
                e.Handled = true;
                return;

            case Key.Down:
            case Key.Up:
                // Arrow keys drive the list even when focus has wandered to a button below it.
                if (AppList.Items.Count == 0 || AppList.IsKeyboardFocusWithin)
                    return;

                FocusFirstRow();
                e.Handled = true;
                return;
        }
    }

    private void AppList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        Activate(AppList.SelectedItem);

    private void AppList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // A single click still chooses, the way the old buttons did. The row under the pointer is
        // resolved from the hit rather than from SelectedItem, which has not updated yet.
        if (e.OriginalSource is not DependencyObject source)
            return;

        var row = ItemsControl.ContainerFromElement(AppList, source) as ListBoxItem;
        if (row?.DataContext is null)
            return;

        Activate(row.DataContext);
        e.Handled = true;
    }

    /// <summary>Runs the view model's selection command for one row.</summary>
    private void Activate(object? item)
    {
        if (item is null || _closing)
            return;

        if (DataContext is not ViewModels.UnlockPickerViewModel model)
            return;

        if (model.SelectCommand.CanExecute(item))
            model.SelectCommand.Execute(item);
    }

    /// <summary>
    /// Closes at once, no fade.
    ///
    /// Used when another AppLock shortcut is taking over: the replacement window is about to
    /// appear, and a sheet still dissolving underneath it would read as two things fighting.
    /// </summary>
    public void CloseNow()
    {
        if (_closing)
            return;

        _closing = true;
        _idleTimer.Stop();
        Close();
    }

    /// <summary>Fades out and closes. Safe to call repeatedly.</summary>
    public void Dismiss()
    {
        if (_closing)
            return;

        _closing = true;
        _idleTimer.Stop();

        // The card is what the eye is tracking, so the card is what leaves: it shrinks and fades
        // while the window follows it out. Fading the window alone read as the sheet blinking off.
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

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}
