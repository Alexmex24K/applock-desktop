namespace AppLock.Core.Models;

/// <summary>Concealment technique used to hide a protected window.</summary>
public enum ConcealmentStrategy
{
    /// <summary>Cloak + hide + verify, degrading to off-screen relocation when the app resists.</summary>
    Auto = 0,

    /// <summary>DWM cloaking only. Leaves WS_VISIBLE set, so the window still swallows clicks.</summary>
    Cloak = 1,

    /// <summary>ShowWindow(SW_HIDE) only.</summary>
    Hide = 2,

    /// <summary>Tool-window + transparent + moved off-screen. Last resort for stubborn apps.</summary>
    OffScreen = 3,
}

/// <summary>What happens when the user tries to quit AppLock.</summary>
public enum ExitProtectionMode
{
    /// <summary>Anyone can close it from the tray.</summary>
    Free = 0,

    /// <summary>Closing requires the PIN. Recommended.</summary>
    RequirePin = 1,

    /// <summary>Exit is not offered at all; the process must be killed externally.</summary>
    AlwaysOn = 2,
}

/// <summary>Why a lock or unlock happened. Recorded in the audit log.</summary>
public enum LockReason
{
    Manual = 0,
    Startup = 1,
    AppRelaunched = 2,
    AppLaunched = 3,
    Idle = 4,
    SessionLocked = 5,
    SystemResumed = 6,
    HotKey = 7,
    UnlockPicker = 9,
    Restored = 8,

    /// <summary>The user is logging off, or the machine is shutting down or restarting.</summary>
    SessionEnding = 10,

    /// <summary>The machine is going to sleep or hibernating.</summary>
    SystemSuspending = 11,
}

/// <summary>Whether the configured executable could be matched against the file system.</summary>
public enum AppResolutionState
{
    Resolved = 0,
    MovedButMatched = 1,
    Unresolved = 2,
}

public enum AuditEventType
{
    ServiceStarted,
    ServiceStopped,
    PinCreated,
    PinChanged,
    PinAccepted,
    PinRejected,
    LockoutStarted,
    AppProtected,
    AppUnprotected,
    AppRemoved,
    AppLocked,
    AppUnlocked,
    WindowConcealed,
    WindowReconcealed,
    WindowRestored,
    WindowDiscarded,
    ConcealmentFailed,
    SettingsChanged,
    ElevationRequired,
    MonitorError,
}

/// <summary>Which colour scheme the interface uses.</summary>
public enum AppTheme
{
    Dark = 0,
    Light = 1,

    /// <summary>Follow the Windows app-theme preference.</summary>
    System = 2,
}

public enum LogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3,
}
