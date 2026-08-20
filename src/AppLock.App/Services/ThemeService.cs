using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;

namespace AppLock.App.Services;

/// <summary>
/// The colours a theme supplies. Everything else in the design system derives from these.
///
/// Both themes are built on one blue-slate hue so light and dark are recognisably the same product,
/// with pastel tints doing the work that saturated colour used to: soft enough to stay corporate,
/// separated enough to be read at a glance. Every pairing below is contrast-checked by the test
/// suite, so a prettier colour that cannot be read will fail the build rather than ship.
/// </summary>
public sealed record ThemePalette(
    Color Background,
    Color Surface,
    Color Fill,
    Color Separator,
    Color MutedText,
    Color Text,
    Color Accent,
    Color OnAccent,
    Color Locked,
    Color Safe,
    Color Danger,
    Color LockedFill,
    Color SafeFill)
{
    /// <summary>Deep slate lit by pastels: amber for held, mint for watched, blue for actions.</summary>
    public static ThemePalette Dark { get; } = new(
        Background: Rgb(0x15, 0x1A, 0x23),
        Surface: Rgb(0x1F, 0x27, 0x32),
        Fill: Rgb(0x33, 0x40, 0x4F),
        Separator: Rgb(0x3D, 0x4B, 0x5C),
        MutedText: Rgb(0xA3, 0xB4, 0xC7),
        Text: Rgb(0xE9, 0xEE, 0xF5),
        Accent: Rgb(0xA8, 0xC6, 0xE8),
        OnAccent: Rgb(0x13, 0x1A, 0x24),
        Locked: Rgb(0xF0, 0xC0, 0x8A),
        Safe: Rgb(0x9E, 0xD8, 0xB8),
        Danger: Rgb(0xF0, 0xA9, 0xA0),
        LockedFill: Rgb(0x3A, 0x30, 0x25),
        SafeFill: Rgb(0x23, 0x36, 0x2E));

    /// <summary>
    /// The same hue family in daylight: pastel blue-white paper, white cards, and a slate blue for
    /// anything the user is meant to press.
    /// </summary>
    public static ThemePalette Light { get; } = new(
        Background: Rgb(0xF3, 0xF5, 0xF9),
        Surface: Rgb(0xFF, 0xFF, 0xFF),
        Fill: Rgb(0xE6, 0xEB, 0xF3),
        Separator: Rgb(0xD3, 0xDB, 0xE7),
        MutedText: Rgb(0x54, 0x61, 0x7A),
        Text: Rgb(0x1D, 0x27, 0x33),
        Accent: Rgb(0x3C, 0x5B, 0x7D),
        OnAccent: Rgb(0xFF, 0xFF, 0xFF),
        // Pastel reads as washed-out on white, so in daylight the state colours are the same hues
        // taken deeper. The pastel itself moves to the chip behind them.
        Locked: Rgb(0x8A, 0x5A, 0x2B),
        Safe: Rgb(0x3F, 0x6B, 0x57),
        Danger: Rgb(0x9A, 0x44, 0x36),
        LockedFill: Rgb(0xFA, 0xEB, 0xD7),
        SafeFill: Rgb(0xE1, 0xF0, 0xE7));

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
}

/// <summary>
/// Applies a theme by replacing the brush resources.
///
/// Mutating the existing brushes was the obvious approach and it does not work: WPF freezes
/// Freezables declared in a compiled ResourceDictionary, so their Color is read-only. Instead every
/// colour in the design system is referenced with DynamicResource, and this swaps the objects -
/// which repaints every open window, no reload and no restart.
/// </summary>
public sealed class ThemeService
{
    private const string Category = "Theme";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private readonly ILogger _logger;

    public ThemeService(ILogger logger) => _logger = logger;

    public AppTheme Current { get; private set; } = AppTheme.Dark;

    public void Apply(AppTheme theme)
    {
        Current = theme;
        var palette = Resolve(theme);

        var colours = new Dictionary<string, Color>(StringComparer.Ordinal)
        {
            ["BackgroundBrush"] = palette.Background,
            ["SurfaceBrush"] = palette.Surface,
            ["SurfaceHoverBrush"] = palette.Fill,
            ["FillBrush"] = palette.Fill,
            ["SeparatorBrush"] = palette.Separator,
            ["BorderBrush2"] = palette.Separator,
            ["TextBrush"] = palette.Text,
            ["MutedTextBrush"] = palette.MutedText,
            // Faint is a step down in emphasis, not a step down in legibility: this is real text
            // ("closes on its own after 3 s"), and the separator colour measured about 1.2:1 on the
            // light theme's paper - invisible. Hierarchy comes from size and weight instead.
            ["FaintTextBrush"] = palette.MutedText,
            ["AccentBrush"] = palette.Accent,
            ["AccentHoverBrush"] = palette.Accent,
            ["OnAccentBrush"] = palette.OnAccent,
            ["WarningBrush"] = palette.Locked,
            ["DangerBrush"] = palette.Danger,
            ["SuccessBrush"] = palette.Safe,
            ["LockedBrush"] = palette.Locked,
            ["LockedFillBrush"] = palette.LockedFill,
            ["SafeBrush"] = palette.Safe,
            ["SafeFillBrush"] = palette.SafeFill,
            ["OverlayPillBrush"] = palette.Surface,
            ["ScrimBrush"] = palette.Background,
        };

        var resources = Application.Current?.Resources;
        if (resources is null)
            return;

        foreach (var (key, colour) in colours)
        {
            // The opacity baked into the original resource is part of the design (translucent
            // hover fills, hairlines, the lock-screen scrim), so it is carried over rather than
            // reset to 1.
            var opacity = resources[key] is SolidColorBrush existing ? existing.Opacity : 1.0;

            var brush = new SolidColorBrush(colour) { Opacity = opacity };
            brush.Freeze();
            resources[key] = brush;
        }

        _logger.Info(Category, $"Applied {theme} theme.");
    }

    private ThemePalette Resolve(AppTheme theme) => theme switch
    {
        AppTheme.Light => ThemePalette.Light,
        AppTheme.System => IsWindowsInLightMode() ? ThemePalette.Light : ThemePalette.Dark,
        _ => ThemePalette.Dark,
    };

    /// <summary>Reads the Windows app-theme preference. Defaults to dark if the value is absent.</summary>
    private bool IsWindowsInLightMode()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            _logger.Warn(Category, "Could not read the Windows theme preference.", ex);
            return false;
        }
    }
}
