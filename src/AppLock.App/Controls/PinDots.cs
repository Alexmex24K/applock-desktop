using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AppLock.App.Controls;

/// <summary>
/// The four PIN dots. A plain control instead of a PasswordBox on purpose:
///  - a fixed-length numeric PIN has no need for text editing, selection or clipboard;
///  - nothing ever holds the typed characters in a UI element, so they cannot be read back out of
///    the visual tree; the digits live only in the view model and are dropped after verification.
/// Input is fed in by the hosting window, which owns keyboard handling.
/// </summary>
public sealed class PinDots : ContentControl
{
    private readonly StackPanel _panel;

    public PinDots()
    {
        Focusable = false;
        _panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Built in code rather than through a themed template: no generic.xaml round-trip, and the
        // dot count is dynamic anyway.
        Content = _panel;
        Loaded += (_, _) => Rebuild();
    }

    public static readonly DependencyProperty LengthProperty = DependencyProperty.Register(
        nameof(Length), typeof(int), typeof(PinDots),
        new PropertyMetadata(4, OnLayoutChanged));

    public static readonly DependencyProperty FilledCountProperty = DependencyProperty.Register(
        nameof(FilledCount), typeof(int), typeof(PinDots),
        new PropertyMetadata(0, OnLayoutChanged));

    public static readonly DependencyProperty DotSizeProperty = DependencyProperty.Register(
        nameof(DotSize), typeof(double), typeof(PinDots),
        new PropertyMetadata(16.0, OnLayoutChanged));

    public static readonly DependencyProperty IsErrorProperty = DependencyProperty.Register(
        nameof(IsError), typeof(bool), typeof(PinDots),
        new PropertyMetadata(false, OnLayoutChanged));

    public int Length
    {
        get => (int)GetValue(LengthProperty);
        set => SetValue(LengthProperty, value);
    }

    public int FilledCount
    {
        get => (int)GetValue(FilledCountProperty);
        set => SetValue(FilledCountProperty, value);
    }

    public double DotSize
    {
        get => (double)GetValue(DotSizeProperty);
        set => SetValue(DotSizeProperty, value);
    }

    public bool IsError
    {
        get => (bool)GetValue(IsErrorProperty);
        set => SetValue(IsErrorProperty, value);
    }

    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((PinDots)d).Rebuild();

    private void Rebuild()
    {
        var accent = TryBrush("AccentBrush", Color.FromRgb(0xED, 0xED, 0xED));
        var danger = TryBrush("MutedTextBrush", Color.FromRgb(0x9C, 0xA3, 0xAF));
        var border = TryBrush("FillBrush", Color.FromRgb(0x4B, 0x55, 0x63));

        var filledBrush = IsError ? danger : accent;

        _panel.Children.Clear();
        for (var i = 0; i < Math.Max(1, Length); i++)
        {
            var filled = i < FilledCount;
            _panel.Children.Add(new Ellipse
            {
                Width = DotSize,
                Height = DotSize,
                Margin = new Thickness(DotSize * 0.55, 0, DotSize * 0.55, 0),
                Fill = filled ? filledBrush : Brushes.Transparent,
                Stroke = filled ? filledBrush : IsError ? danger : border,
                StrokeThickness = 2,
            });
        }
    }

    /// <summary>Horizontal shake used to signal a rejected PIN.</summary>
    public void Shake()
    {
        var transform = new TranslateTransform();
        RenderTransform = transform;

        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(320) };
        double[] offsets = { 0, -9, 8, -6, 4, -2, 0 };
        for (var i = 0; i < offsets.Length; i++)
        {
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(offsets[i],
                KeyTime.FromPercent((double)i / (offsets.Length - 1))));
        }

        transform.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private static Brush TryBrush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush)
            return brush;

        return new SolidColorBrush(fallback);
    }
}
