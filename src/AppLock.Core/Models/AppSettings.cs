namespace AppLock.Core.Models;

/// <summary>User preferences. Every field has a safe default so a missing/older file still loads.</summary>
/// <summary>
/// Where the locked-applications badge sits.
///
/// Corners rather than free placement: the overlay is click-through by design, so it cannot be
/// dragged - a window that ignores the mouse cannot also be moved with it. Four corners cover the
/// reason anyone moves it, which is that something else already lives where it landed.
/// </summary>
public enum OverlayCorner
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3,
}

public sealed class AppSettings
{
    // --- General -----------------------------------------------------------
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool ShowTrayNotifications { get; set; } = true;
    public AppTheme Theme { get; set; } = AppTheme.Dark;

    // --- Automatic locking -------------------------------------------------
    /// <summary>Lock every protected app as soon as AppLock starts with Windows.</summary>
    public bool LockAllOnStartup { get; set; }

    /// <summary>Re-apply the lock when an app that was locked is closed and opened again (requirement 8).</summary>
    public bool ReLockOnRelaunch { get; set; } = true;

    /// <summary>Lock a protected app the moment it launches, even if it was not locked before.</summary>
    public bool LockOnAppLaunch { get; set; }

    public bool LockOnSessionLock { get; set; } = true;
    public bool LockOnResume { get; set; } = true;

    /// <summary>
    /// Lock everything when the machine is left: logging off, shutting down, restarting, sleeping
    /// or hibernating.
    ///
    /// On by default. Every one of those is the user walking away, and the state is written before
    /// the machine goes, so whatever happens next - a resume, or someone else logging in tomorrow -
    /// finds the applications hidden.
    /// </summary>
    public bool LockAllOnSessionEnd { get; set; } = true;
    public bool AutoLockOnIdle { get; set; }
    public int IdleMinutes { get; set; } = 10;

    // --- Lock screen -------------------------------------------------------
    public bool ShowLockScreenOnAttempt { get; set; } = true;
    public bool HideAppIdentityOnLockScreen { get; set; }

    // --- Locked-apps overlay -----------------------------------------------
    /// <summary>
    /// Persistent corner badge listing what is currently locked. Without it a hidden application
    /// looks closed, so users relaunch it, get a fresh PIN prompt, and end up with stray windows.
    /// </summary>
    public bool ShowLockOverlay { get; set; } = true;

    /// <summary>0.15 - 1.0. Deliberately see-through so it never hides what is underneath.</summary>
    public double LockOverlayOpacity { get; set; } = 0.5;

    /// <summary>Bubbles shown before collapsing the rest into a "+N" counter.</summary>
    public int LockOverlayMaxBubbles { get; set; } = 5;

    /// <summary>Diameter of one bubble, in device-independent pixels.</summary>
    public int LockOverlayBubbleSize { get; set; } = 44;

    /// <summary>Which corner of the working area the badge hugs.</summary>
    public OverlayCorner LockOverlayCorner { get; set; } = OverlayCorner.TopLeft;

    /// <summary>
    /// Close windows that appeared while the application was locked, instead of revealing them on
    /// unlock. Launching a locked browser makes it open an empty window that the user never sees
    /// and never asked for; without this it surfaces as junk the moment they unlock.
    /// Safe by construction: a window created during a lock was hidden the whole time, so nobody
    /// could have typed anything into it. It is closed politely with WM_CLOSE, after being
    /// restored, so an application that declines simply keeps its window.
    /// </summary>
    public bool DiscardWindowsOpenedWhileLocked { get; set; } = true;

    /// <summary>
    /// Close a locked application's new windows straight away instead of keeping them hidden
    /// until the unlock.
    ///
    /// This is what makes clicking a locked application's icon do nothing at all. Without it the
    /// launch still succeeds - the window is simply concealed the instant it appears - so the
    /// application really did open something, it was just never seen.
    /// </summary>
    public bool BlockNewWindowsWhileLocked { get; set; } = true;

    // --- Shortcuts ----------------------------------------------------------
    /// <summary>
    /// System-wide shortcut that opens the "which application do you want to unlock?" picker.
    /// Default Ctrl + Alt + "." which is what Ctrl + AltGr + "." produces, since Windows maps
    /// AltGr to Ctrl+Alt.
    /// </summary>
    public HotKeyDefinition UnlockHotKey { get; set; } = HotKeyDefinition.DefaultUnlockPicker();

    /// <summary>
    /// Locks whatever application currently has the foreground. Default Ctrl + Alt + "," - the key
    /// next to the unlock shortcut, so the pair sits under the same fingers.
    /// </summary>
    public HotKeyDefinition LockCurrentHotKey { get; set; } = HotKeyDefinition.DefaultLockCurrent();

    /// <summary>Locks every protected application at once, from anywhere in Windows.</summary>
    public HotKeyDefinition LockAllHotKey { get; set; } = HotKeyDefinition.DefaultLockAll();

    /// <summary>Unlocks everything at once, after the PIN.</summary>
    public HotKeyDefinition UnlockAllHotKey { get; set; } = HotKeyDefinition.DefaultUnlockAll();

    // --- Security ----------------------------------------------------------
    public ExitProtectionMode ExitProtection { get; set; } = ExitProtectionMode.RequirePin;
    public bool GuardianEnabled { get; set; } = true;
    public int MaxAttemptsBeforeLockout { get; set; } = 5;

    // --- Advanced ----------------------------------------------------------
    public ConcealmentStrategy ConcealmentStrategy { get; set; } = ConcealmentStrategy.Auto;

    /// <summary>EnableWindow(false) on concealed windows. Redundant but covers re-show races.</summary>
    public bool DisableWindowInput { get; set; } = true;

    public int ProcessPollIntervalMs { get; set; } = 2000;
    public bool VerboseLogging { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
