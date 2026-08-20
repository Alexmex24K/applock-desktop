using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using AppLock.Core.Models;

namespace AppLock.App.ViewModels;

/// <summary>One circle in the overlay: either a locked application or the "+N" overflow counter.</summary>
public sealed class LockBubbleViewModel
{
    private LockBubbleViewModel()
    {
    }

    public static LockBubbleViewModel ForApp(string displayName, BitmapImage? icon) => new()
    {
        DisplayName = displayName,
        Icon = icon,
        // Two-letter monogram behind the icon, so a missing icon still identifies the app.
        Initials = BuildInitials(displayName),
        ToolTip = displayName + " - bloqueada",
    };

    public static LockBubbleViewModel ForOverflow(int hidden, IReadOnlyList<string> names) => new()
    {
        IsOverflow = true,
        DisplayName = "+" + hidden.ToString(System.Globalization.CultureInfo.CurrentCulture),
        Initials = "+" + hidden.ToString(System.Globalization.CultureInfo.CurrentCulture),
        ToolTip = string.Join(Environment.NewLine, names),
    };

    public string DisplayName { get; private init; } = string.Empty;
    public string Initials { get; private init; } = string.Empty;
    public string ToolTip { get; private init; } = string.Empty;
    public BitmapImage? Icon { get; private init; }
    public bool IsOverflow { get; private init; }
    public bool HasIcon => Icon is not null;

    /// <summary>
    /// Identity for "is this the same bubble as before?". Used to leave the overlay alone when a
    /// refresh produces the set it already has.
    /// </summary>
    public string Key => (IsOverflow ? "+" : "@") + DisplayName;

    private static string BuildInitials(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "?";

        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2
            ? string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[1][0]))
            : char.ToUpperInvariant(name.Trim()[0]).ToString();
    }
}

/// <summary>
/// Backs the corner overlay. Holds only what the window draws; deciding when to show it is the
/// service's job.
/// </summary>
public sealed class LockOverlayViewModel : ViewModelBase
{
    private double _overlayOpacity = 0.5;
    private double _bubbleSize = 44;

    public ObservableCollection<LockBubbleViewModel> Bubbles { get; } = new();

    /// <summary>Diameter of one bubble. Everything inside it is derived from this.</summary>
    public double BubbleSize
    {
        get => _bubbleSize;
        set
        {
            if (!Set(ref _bubbleSize, value))
                return;

            Raise(nameof(IconSize));
            Raise(nameof(IconInset));
            Raise(nameof(InitialsFontSize));
            Raise(nameof(PillCornerRadius));
        }
    }

    /// <summary>The icon sits inside the ring with a little air around it.</summary>
    public double IconSize => Math.Round(_bubbleSize * 0.77);

    public Thickness IconInset => new(Math.Round(_bubbleSize * 0.115));

    public double InitialsFontSize => Math.Max(9, Math.Round(_bubbleSize * 0.34));

    /// <summary>Half the bubble plus the pill's padding, so the pill stays a stadium shape.</summary>
    public CornerRadius PillCornerRadius => new((_bubbleSize / 2) + 6);

    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set => Set(ref _overlayOpacity, value);
    }

    public bool HasBubbles => Bubbles.Count > 0;

    /// <summary>
    /// Replaces the set, and says whether anything actually changed.
    ///
    /// The check is not an optimisation. Refresh runs on every configuration change - including
    /// ones that have nothing to do with locking, like pressing "Restablecer" next to a shortcut -
    /// and clearing the collection destroys every bubble's container, which replays the entrance
    /// animation. From the corner of the eye that reads as the overlay jumping around for no
    /// reason. Same set in, nothing touched.
    /// </summary>
    public bool Replace(IEnumerable<LockBubbleViewModel> bubbles)
    {
        ArgumentNullException.ThrowIfNull(bubbles);

        var incoming = bubbles as IList<LockBubbleViewModel> ?? bubbles.ToList();

        if (incoming.Count == Bubbles.Count)
        {
            var same = true;
            for (var i = 0; i < incoming.Count; i++)
            {
                if (string.Equals(incoming[i].Key, Bubbles[i].Key, StringComparison.Ordinal))
                    continue;

                same = false;
                break;
            }

            if (same)
                return false;
        }

        Bubbles.Clear();
        foreach (var bubble in incoming)
            Bubbles.Add(bubble);

        Raise(nameof(HasBubbles));
        return true;
    }

    /// <summary>
    /// Turns the locked applications into bubbles.
    ///
    /// The rule is "N primary slots plus an extra counter bubble", not "N slots one of which is the
    /// counter": with maxBubbles = 5, six locked apps render as five icons and a "+1", i.e. six
    /// circles. Sorted by name so bubbles keep their position as apps lock and unlock.
    /// </summary>
    public static IReadOnlyList<LockBubbleViewModel> BuildBubbles(
        IReadOnlyList<ProtectedApp> locked,
        int maxBubbles,
        Func<ProtectedApp, BitmapImage?> iconFor)
    {
        ArgumentNullException.ThrowIfNull(locked);
        ArgumentNullException.ThrowIfNull(iconFor);

        var ordered = locked
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var slots = Math.Max(1, maxBubbles);
        var shown = Math.Min(ordered.Length, slots);

        var bubbles = new List<LockBubbleViewModel>(shown + 1);
        for (var i = 0; i < shown; i++)
            bubbles.Add(LockBubbleViewModel.ForApp(ordered[i].DisplayName, iconFor(ordered[i])));

        var hidden = ordered.Skip(shown).Select(a => a.DisplayName).ToArray();
        if (hidden.Length > 0)
            bubbles.Add(LockBubbleViewModel.ForOverflow(hidden.Length, hidden));

        return bubbles;
    }
}
