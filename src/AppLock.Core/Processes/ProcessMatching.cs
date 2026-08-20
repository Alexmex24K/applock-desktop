using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AppLock.Core.Models;

namespace AppLock.Core.Processes;

/// <summary>
/// The "configured application -> running processes" rule, in one place so the live monitor and
/// the status projection cannot drift apart, and so callers that already hold a snapshot can match
/// against it without asking for another copy.
/// </summary>
public static class ProcessMatching
{
    public static IReadOnlyList<ProcessInfo> Find(IReadOnlyList<ProcessInfo> snapshot, AppIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // Tier 1: exact executable path. Covers every Chrome/Edge child process for free.
        var byPath = snapshot.Where(p => identity.MatchesCanonicalPath(p.CanonicalPath)).ToArray();
        if (byPath.Length > 0)
            return byPath;

        // Tier 2: only when the configured binary is gone, i.e. an update relocated it.
        if (identity.CanonicalPath.Length > 0 && File.Exists(identity.CanonicalPath))
            return Array.Empty<ProcessInfo>();

        return snapshot
            .Where(p => identity.MatchesMetadata(p.ExecutablePath, p.CompanyName, p.ProductName))
            .ToArray();
    }
}
