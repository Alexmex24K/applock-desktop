using System;
using System.Collections.Generic;

namespace AppLock.Core.Models;

/// <summary>A live process that matched a protected app.</summary>
public sealed class ProcessInfo
{
    public int ProcessId { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;

    /// <summary>
    /// Lower-cased, fully resolved <see cref="ExecutablePath"/>, computed once when the snapshot
    /// entry is created. Matching compares this directly instead of canonicalising the path again
    /// for every protected application on every tick.
    /// </summary>
    public string CanonicalPath { get; init; } = string.Empty;

    public string ProcessName { get; init; } = string.Empty;
    public string? CompanyName { get; init; }
    public string? ProductName { get; init; }

    /// <summary>
    /// FileDescription from the version resource. This is what Task Manager shows and it is far
    /// more useful than ProductName, which for anything shipped by Microsoft is the useless
    /// "Microsoft Windows Operating System".
    /// </summary>
    public string? FileDescription { get; init; }

    public DateTime StartTimeUtc { get; init; }

    /// <summary>True when the process runs at a higher integrity level than AppLock (UIPI blocks us).</summary>
    public bool IsInaccessible { get; init; }
}

/// <summary>A top-level window belonging to a tracked process.</summary>
public sealed class WindowInfo
{
    public IntPtr Handle { get; init; }
    public int ProcessId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ClassName { get; init; } = string.Empty;
    public bool IsVisible { get; init; }
    public bool IsCloaked { get; init; }
}

/// <summary>
/// Memento of a window's pre-lock state. Restoring reverses exactly what was applied,
/// so we never leave an app with styles or a position it did not have before.
/// </summary>
public sealed class ConcealedWindow
{
    /// <summary>
    /// Serialized form of the handle. Persisting the record is what lets a restarted AppLock
    /// restore windows that its previous instance hid: an already-hidden window is invisible to
    /// the enumerator, so without this the user could never get them back.
    /// The handle is re-validated on adoption, so a stale value is harmless.
    /// </summary>
    public long HandleValue { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IntPtr Handle
    {
        get => new(HandleValue);
        init => HandleValue = value.ToInt64();
    }

    public int ProcessId { get; init; }
    public string AppId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;

    public bool OriginalVisible { get; init; }
    public bool OriginalCloaked { get; init; }
    public bool OriginalEnabled { get; init; }
    public int OriginalExStyle { get; init; }
    public bool OriginalMinimized { get; init; }
    public int OriginalLeft { get; init; }
    public int OriginalTop { get; init; }
    public int OriginalWidth { get; init; }
    public int OriginalHeight { get; init; }

    // What we actually did, so Restore only undoes real changes.
    public bool AppliedCloak { get; set; }
    public bool AppliedHide { get; set; }
    public bool AppliedExStyle { get; set; }
    public bool AppliedMove { get; set; }
    public bool AppliedDisable { get; set; }
    public bool AppliedTaskbarRemoval { get; set; }

    /// <summary>False when every technique failed; surfaced in the UI as a warning.</summary>
    public bool Verified { get; set; }

    /// <summary>
    /// True when this window appeared after the lock was applied, so the user never saw or used it.
    /// Drives the "discard windows opened while locked" behaviour.
    /// </summary>
    public bool CreatedWhileLocked { get; set; }

    public DateTimeOffset ConcealedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Live status of one protected app, projected to the UI.</summary>
public sealed class AppLockStatus
{
    public string AppId { get; init; } = string.Empty;
    public bool IsLocked { get; init; }
    public bool IsRunning { get; init; }
    public int WindowCount { get; init; }
    public int ProcessCount { get; init; }
    public bool RequiresElevation { get; init; }
    public bool ConcealmentDegraded { get; init; }
    public AppResolutionState Resolution { get; init; }
}

public sealed class LockStateChangedEventArgs : EventArgs
{
    public required IReadOnlyList<string> AppIds { get; init; }
    public required bool Locked { get; init; }
    public required LockReason Reason { get; init; }
}

public sealed class ProcessLifecycleEventArgs : EventArgs
{
    public required ProcessInfo Process { get; init; }
}

/// <summary>A candidate application shown in the "add application" picker.</summary>
public sealed class DiscoveredApp
{
    public string DisplayName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string? CompanyName { get; init; }
    public string? ProductName { get; init; }
    public bool IsRunning { get; init; }
    public string Source { get; init; } = string.Empty;
}
