using System;
using System.Collections.Generic;
using System.Text;
using AppLock.Core.Interop;
using AppLock.Core.Models;

namespace AppLock.Core.SystemIntegration;

/// <summary>
/// Turns a <see cref="HotKeyDefinition"/> into something a person can read.
///
/// Printable keys are resolved through the *active keyboard layout* rather than a hard-coded table,
/// so the same virtual key shows as the character actually printed on the user's keycap.
/// </summary>
public static class HotKeyFormatter
{
    /// <summary>Keys that have no character, or whose character would be unhelpful.</summary>
    private static readonly Dictionary<uint, string> NamedKeys = new()
    {
        [0x08] = "Retroceso",
        [0x09] = "Tab",
        [0x0D] = "Intro",
        [0x1B] = "Esc",
        [0x20] = "Espacio",
        [0x21] = "Re Pág",
        [0x22] = "Av Pág",
        [0x23] = "Fin",
        [0x24] = "Inicio",
        [0x25] = "←",
        [0x26] = "↑",
        [0x27] = "→",
        [0x28] = "↓",
        [0x2C] = "Impr Pant",
        [0x2D] = "Insert",
        [0x2E] = "Supr",
        [0x6A] = "* (num)",
        [0x6B] = "+ (num)",
        [0x6D] = "- (num)",
        [0x6E] = ". (num)",
        [0x6F] = "/ (num)",
    };

    public static string Describe(HotKeyDefinition? hotKey)
    {
        if (hotKey is null || !hotKey.IsValid)
            return "Sin asignar";

        var text = new StringBuilder();
        if (hotKey.Control) text.Append("Ctrl + ");
        if (hotKey.Alt) text.Append("Alt + ");
        if (hotKey.Shift) text.Append("Mayús + ");
        if (hotKey.Windows) text.Append("Win + ");
        text.Append(DescribeKey(hotKey.VirtualKey));

        return text.ToString();
    }

    /// <summary>
    /// Describes a combination that is still being pressed: the modifiers held so far, followed by
    /// an ellipsis standing in for the key that has not arrived yet.
    ///
    /// Shown live while the user holds the keys down, so a shortcut field stops being a box that
    /// swallows keystrokes silently and becomes one that shows its work.
    /// </summary>
    public static string DescribeInProgress(bool control, bool alt, bool shift, bool windows)
    {
        var text = new StringBuilder();
        if (control) text.Append("Ctrl + ");
        if (alt) text.Append("Alt + ");
        if (shift) text.Append("Mayús + ");
        if (windows) text.Append("Win + ");

        if (text.Length == 0)
            return string.Empty;

        text.Append('…');
        return text.ToString();
    }

    public static string DescribeKey(uint virtualKey)
    {
        if (NamedKeys.TryGetValue(virtualKey, out var named))
            return named;

        if (virtualKey is >= 0x70 and <= 0x87)
            return "F" + (virtualKey - 0x6F).ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (virtualKey is >= 0x60 and <= 0x69)
            return (virtualKey - 0x60).ToString(System.Globalization.CultureInfo.InvariantCulture) + " (num)";

        // MAPVK_VK_TO_CHAR: the unshifted character this key produces on the current layout.
        var mapped = NativeMethods.MapVirtualKey(virtualKey, NativeMethods.MAPVK_VK_TO_CHAR);
        if (mapped != 0)
        {
            var character = (char)(mapped & 0x7FFF);
            if (!char.IsControl(character) && !char.IsWhiteSpace(character))
                return char.ToUpperInvariant(character).ToString();
        }

        return "0x" + virtualKey.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
    }
}
