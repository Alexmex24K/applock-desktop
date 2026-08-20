using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AppLock.Core.Models;
using AppLock.Core.SystemIntegration;

namespace AppLock.App.Controls;

/// <summary>
/// "Press the shortcut you want" field.
///
/// Capturing beats a pair of drop-downs here: the user presses the very combination they will use,
/// so what they see is what will be registered. Notably this makes AltGr behave correctly without
/// explanation - Windows delivers AltGr as Ctrl+Alt, so pressing Ctrl+AltGr+"." records exactly the
/// Ctrl+Alt+"." that RegisterHotKey will later match.
/// </summary>
public sealed class HotKeyBox : Control
{
    private TextBlock? _display;
    private Border? _shell;

    /// <summary>True once this focus session has recorded a combination, so the field shows it
    /// instead of falling back to the invitation.</summary>
    private bool _capturedThisSession;

    public HotKeyBox()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        FocusVisualStyle = null;
        Height = 40;
        MinWidth = 190;

        Template = BuildTemplate();

        GotKeyboardFocus += (_, _) =>
        {
            _capturedThisSession = false;
            CaptureStarted?.Invoke(this, EventArgs.Empty);
            Render();
            AnnounceStateChange();
        };

        LostKeyboardFocus += (_, _) =>
        {
            CaptureEnded?.Invoke(this, EventArgs.Empty);
            Render();
            AnnounceStateChange();
        };

        Unloaded += (_, _) =>
        {
            // Closing the window while the field still had focus would otherwise leave the
            // shortcuts suspended for the rest of the session.
            if (IsKeyboardFocusWithin)
                CaptureEnded?.Invoke(this, EventArgs.Empty);
        };
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += (_, _) => Render();
        Loaded += (_, _) => Render();
    }

    /// <summary>
    /// Raised while this field is listening for a combination. Whoever owns the system-wide
    /// shortcuts must release them in response, because RegisterHotKey consumes its combination
    /// before any window is offered the keystroke - so a registered shortcut can never be typed
    /// into a capture field while it is still registered.
    /// </summary>
    public static event EventHandler? CaptureStarted;

    /// <summary>Raised when the field stops listening and the shortcuts can be claimed again.</summary>
    public static event EventHandler? CaptureEnded;

    public static readonly DependencyProperty HotKeyProperty = DependencyProperty.Register(
        nameof(HotKey), typeof(HotKeyDefinition), typeof(HotKeyBox),
        new FrameworkPropertyMetadata(null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnHotKeyChanged));

    public HotKeyDefinition? HotKey
    {
        get => (HotKeyDefinition?)GetValue(HotKeyProperty);
        set => SetValue(HotKeyProperty, value);
    }

    private static void OnHotKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((HotKeyBox)d).Render();

    /// <summary>
    /// Takes focus on a click, and keeps it.
    ///
    /// Marking the event handled is the whole point. ScrollViewer focuses itself when a click
    /// bubbles up to it unhandled, and in the settings window this control lives inside one - so
    /// the field took focus and the ScrollViewer took it straight back, a few microseconds later.
    /// The field looked like it simply ignored the click. Outside a ScrollViewer the same code
    /// worked perfectly, which is exactly why this survived two rounds of testing.
    /// </summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        if (Focus())
            e.Handled = true;
    }

    /// <summary>
    /// Without this the control is invisible to assistive technology and to UI automation: a plain
    /// Control subclass creates no automation peer, so AutomationProperties.Name on it goes
    /// nowhere. A screen reader could not announce the field, and nothing outside the process could
    /// find it - which is also how this went unnoticed.
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new HotKeyBoxAutomationPeer(this);

    private sealed class HotKeyBoxAutomationPeer : FrameworkElementAutomationPeer
    {
        public HotKeyBoxAutomationPeer(HotKeyBox owner) : base(owner)
        {
        }

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(HotKeyBox);

        /// <summary>
        /// Announces the field together with what it currently holds. A shortcut field whose value
        /// is only rendered as pixels tells a screen-reader user the control exists and nothing
        /// about what is in it.
        /// </summary>
        protected override string GetNameCore()
        {
            var label = base.GetNameCore();
            var box = (HotKeyBox)Owner;
            var state = box.DescribeCurrentState(box.IsKeyboardFocusWithin, out _);

            return string.IsNullOrEmpty(label) ? state : $"{label}: {state}";
        }

        protected override bool IsKeyboardFocusableCore() => true;

        protected override string GetHelpTextCore() =>
            "Pulse la combinación de teclas que desee. Retroceso la borra.";
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _display = GetTemplateChild("PART_Display") as TextBlock;
        _shell = GetTemplateChild("PART_Shell") as Border;
        Render();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // With Alt held, WPF reports Key.System and puts the real key in SystemKey.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Tab belongs to the form, not to the field. Swallowing it - which is what happens when
        // every key is handled - left no way to leave the field except the mouse, and answered the
        // keypress with "add Ctrl, Alt or Shift", which reads as the field rejecting the shortcut
        // the user had just successfully recorded.
        if (key == Key.Tab)
            return;

        e.Handled = true;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            // Modifier alone: keep waiting for the real key, but say so on screen. A field that
            // shows nothing until the combination is complete looks like it is ignoring the keys.
            Render();
            return;
        }

        if (key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (key is Key.Back or Key.Delete && modifiers == ModifierKeys.None)
        {
            HotKey = new HotKeyDefinition();   // cleared
            return;
        }

        if (modifiers == ModifierKeys.None)
        {
            // A bare key would swallow that keystroke everywhere in Windows.
            Render($"{HotKeyFormatter.DescribeKey((uint)KeyInterop.VirtualKeyFromKey(key))}"
                   + " — añada Ctrl, Alt o Mayús");
            return;
        }

        _capturedThisSession = true;

        HotKey = new HotKeyDefinition
        {
            Control = modifiers.HasFlag(ModifierKeys.Control),
            Alt = modifiers.HasFlag(ModifierKeys.Alt),
            Shift = modifiers.HasFlag(ModifierKeys.Shift),
            Windows = modifiers.HasFlag(ModifierKeys.Windows),
            VirtualKey = (uint)KeyInterop.VirtualKeyFromKey(key),
        };

        AnnounceStateChange();
    }

    /// <summary>
    /// What the field should be saying right now.
    ///
    /// While it has focus the field follows the keyboard: the modifiers currently held appear as
    /// they are pressed, the finished combination stays on screen once it is recorded, and the
    /// invitation only shows when nothing is happening. Out of focus it simply states its value.
    /// </summary>
    private string DescribeCurrentState(bool focused, out bool emphasised)
    {
        if (!focused)
        {
            emphasised = HotKey?.IsValid == true;
            return HotKeyFormatter.Describe(HotKey);
        }

        var modifiers = Keyboard.Modifiers;
        var inProgress = HotKeyFormatter.DescribeInProgress(
            modifiers.HasFlag(ModifierKeys.Control),
            modifiers.HasFlag(ModifierKeys.Alt),
            modifiers.HasFlag(ModifierKeys.Shift),
            modifiers.HasFlag(ModifierKeys.Windows));

        if (inProgress.Length > 0)
        {
            emphasised = true;
            return inProgress;
        }

        if (_capturedThisSession && HotKey?.IsValid == true)
        {
            emphasised = true;
            return HotKeyFormatter.Describe(HotKey);
        }

        emphasised = false;
        return "Pulse la combinación...";
    }

    /// <summary>Tells assistive technology that what this field says has changed.</summary>
    private void AnnounceStateChange()
    {
        if (UIElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, null, peer.GetName());
    }

    private void Render(string? overrideText = null)
    {
        if (_display is null)
            return;

        var focused = IsKeyboardFocusWithin;
        var text = DescribeCurrentState(focused, out var emphasised);

        if (overrideText is not null)
        {
            text = overrideText;
            emphasised = true;
        }

        _display.Text = text;
        _display.Foreground = (Brush)FindResource(emphasised ? "TextBrush" : "MutedTextBrush");

        if (_shell is not null)
        {
            _shell.BorderBrush = (Brush)FindResource(focused ? "AccentBrush" : "SeparatorBrush");
        }
    }

    private static ControlTemplate BuildTemplate()
    {
        const string xaml = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Border x:Name="PART_Shell" CornerRadius="10" BorderThickness="1"
                      Background="{DynamicResource SurfaceBrush}"
                      BorderBrush="{DynamicResource SeparatorBrush}">
                <TextBlock x:Name="PART_Display" VerticalAlignment="Center"
                           HorizontalAlignment="Center" Margin="14,0" FontSize="13.5" />
              </Border>
            </ControlTemplate>
            """;

        return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
    }
}
