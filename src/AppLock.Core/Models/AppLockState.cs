using System;
using System.Collections.Generic;

namespace AppLock.Core.Models;

/// <summary>Root of the persisted document (DPAPI-protected JSON on disk).</summary>
public sealed class AppLockState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public PinVault? Pin { get; set; }

    public AppSettings Settings { get; set; } = new();

    public List<ProtectedApp> Apps { get; set; } = new();
}

/// <summary>PIN verifier material. The PIN itself is never stored, in any form.</summary>
public sealed class PinVault
{
    public string Algorithm { get; set; } = "PBKDF2-SHA256";

    public int Iterations { get; set; }

    /// <summary>Base64, 16 bytes.</summary>
    public string Salt { get; set; } = string.Empty;

    /// <summary>Base64, 32 bytes. Derived key, not the PIN.</summary>
    public string Hash { get; set; } = string.Empty;

    public int FailedAttempts { get; set; }

    /// <summary>Persisted so restarting AppLock does not reset the throttle.</summary>
    public DateTimeOffset? LockoutUntilUtc { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}
