using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AppLock.Core.Models;

/// <summary>
/// A single application the user has put under AppLock's protection.
/// Persisted verbatim inside <see cref="AppLockState"/>.
/// </summary>
public sealed class ProtectedApp
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Full path of the executable, as configured. May go stale after an update.</summary>
    public string ExecutablePath
    {
        get => _executablePath;
        set { _executablePath = value; _identity = null; }
    }

    /// <summary>Bare file name (chrome.exe). Used as a fallback matcher, never on its own.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>From FileVersionInfo. Part of the fallback identity so we do not trust the name alone.</summary>
    public string? CompanyName
    {
        get => _companyName;
        set { _companyName = value; _identity = null; }
    }

    public string? ProductName
    {
        get => _productName;
        set { _productName = value; _identity = null; }
    }

    /// <summary>When false the app stays in the list but is never locked.</summary>
    public bool ProtectionEnabled { get; set; } = true;

    /// <summary>Persisted so a reboot or a crash cannot silently drop the lock.</summary>
    public bool IsLocked { get; set; }

    /// <summary>File name of the cached PNG icon inside the icons folder.</summary>
    public string? IconFile { get; set; }

    public DateTimeOffset AddedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Per-app override. Null means "use the global setting".</summary>
    public ConcealmentStrategy? StrategyOverride { get; set; }

    /// <summary>
    /// Windows this app currently has concealed, persisted so that killing AppLock (or a reboot
    /// with the target app still running) does not strand them permanently hidden. Re-validated
    /// against the live window list on start-up; stale entries are dropped.
    /// </summary>
    public List<ConcealedWindow> ConcealedWindows { get; set; } = new();

    private string _executablePath = string.Empty;
    private string? _companyName;
    private string? _productName;
    private AppIdentity? _identity;

    /// <summary>
    /// Cached: building an identity canonicalises the path, which touches the file system. This is
    /// read once per protected application for every process in the machine on every refresh tick,
    /// so recomputing it was costing roughly 1,500 path resolutions every two seconds.
    /// Invalidated automatically whenever any field it derives from changes.
    /// </summary>
    [JsonIgnore]
    public AppIdentity Identity => _identity ??= AppIdentity.FromApp(this);

    public ProtectedApp Clone() => (ProtectedApp)MemberwiseClone();
}
