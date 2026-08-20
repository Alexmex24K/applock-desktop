using System;
using System.Text.Json.Serialization;

namespace AppLock.Core.Models;

/// <summary>
/// A system-wide keyboard shortcut, stored as modifiers plus a virtual-key code.
///
/// A note on AltGr, because it surprises people: Windows implements AltGr as
/// <c>left Ctrl + right Alt</c>. Pressing Ctrl + AltGr + "." therefore reaches the system as
/// Ctrl + Alt + ".", and that is exactly what gets registered. There is no separate AltGr modifier
/// to record, and none is needed.
/// </summary>
public sealed class HotKeyDefinition : IEquatable<HotKeyDefinition>
{
    /// <summary>VK_OEM_PERIOD - the "." key on the main keyboard block.</summary>
    public const uint VkOemPeriod = 0xBE;

    /// <summary>VK_OEM_COMMA - the "," key, immediately left of the period.</summary>
    public const uint VkOemComma = 0xBC;

    /// <summary>The letter L.</summary>
    public const uint VkL = 0x4C;

    /// <summary>The letter U.</summary>
    public const uint VkU = 0x55;

    public bool Control { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Windows { get; set; }

    /// <summary>Win32 virtual-key code. 0 means "no shortcut".</summary>
    public uint VirtualKey { get; set; }

    /// <summary>
    /// A shortcut with no modifier would swallow a plain keystroke system-wide, so at least one is
    /// required. Windows itself refuses some combinations; that only shows up at registration time.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => VirtualKey != 0 && (Control || Alt || Shift || Windows);

    /// <summary>Ctrl + Alt + "." - i.e. Ctrl + AltGr + "." on a keyboard that has AltGr.</summary>
    public static HotKeyDefinition DefaultUnlockPicker() =>
        new() { Control = true, Alt = true, VirtualKey = VkOemPeriod };

    /// <summary>Ctrl + Alt + "," - the companion shortcut, one key to the left.</summary>
    public static HotKeyDefinition DefaultLockCurrent() =>
        new() { Control = true, Alt = true, VirtualKey = VkOemComma };

    /// <summary>Lock everything on the list at once. L for "lock", next to nothing else we use.</summary>
    public static HotKeyDefinition DefaultLockAll() =>
        new() { Control = true, Alt = true, VirtualKey = VkL };

    /// <summary>Unlock everything at once. U for "unlock"; still asks for the PIN.</summary>
    public static HotKeyDefinition DefaultUnlockAll() =>
        new() { Control = true, Alt = true, VirtualKey = VkU };

    /// <summary>Modifier bitmask for RegisterHotKey, with MOD_NOREPEAT so holding it fires once.</summary>
    public uint ToModifierFlags()
    {
        const uint modAlt = 0x0001;
        const uint modControl = 0x0002;
        const uint modShift = 0x0004;
        const uint modWin = 0x0008;
        const uint modNoRepeat = 0x4000;

        uint flags = modNoRepeat;
        if (Alt) flags |= modAlt;
        if (Control) flags |= modControl;
        if (Shift) flags |= modShift;
        if (Windows) flags |= modWin;
        return flags;
    }

    public HotKeyDefinition Clone() => (HotKeyDefinition)MemberwiseClone();

    public bool Equals(HotKeyDefinition? other) =>
        other is not null
        && Control == other.Control
        && Alt == other.Alt
        && Shift == other.Shift
        && Windows == other.Windows
        && VirtualKey == other.VirtualKey;

    public override bool Equals(object? obj) => Equals(obj as HotKeyDefinition);

    public override int GetHashCode() => HashCode.Combine(Control, Alt, Shift, Windows, VirtualKey);
}
