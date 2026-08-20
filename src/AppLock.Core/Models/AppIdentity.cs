using System;
using System.IO;

namespace AppLock.Core.Models;

/// <summary>
/// Robust "configured app -> running process" matcher.
/// Requirement 15 explicitly forbids trusting the process name alone, so matching is tiered:
///   1. canonical executable path  (covers every Chrome child process for free)
///   2. file name + company + product  (covers updates that relocate the binary)
/// A bare file-name match is never accepted: two different updater.exe are two different apps.
/// </summary>
public readonly struct AppIdentity : IEquatable<AppIdentity>
{
    public string CanonicalPath { get; }
    public string FileName { get; }
    public string? CompanyName { get; }
    public string? ProductName { get; }

    public AppIdentity(string executablePath, string? companyName = null, string? productName = null)
    {
        CanonicalPath = Canonicalize(executablePath);
        FileName = SafeFileName(executablePath);
        CompanyName = Normalize(companyName);
        ProductName = Normalize(productName);
    }

    public static AppIdentity FromApp(ProtectedApp app) =>
        new(app.ExecutablePath, app.CompanyName, app.ProductName);

    /// <summary>Strong match: same executable on disk.</summary>
    public bool MatchesPath(string? candidatePath) =>
        MatchesCanonicalPath(Canonicalize(candidatePath));

    /// <summary>
    /// Same as <see cref="MatchesPath"/> for a path that has already been canonicalised. Used on
    /// the hot path, where canonicalising per comparison meant a file-system round trip per
    /// process per application.
    /// </summary>
    public bool MatchesCanonicalPath(string? canonicalCandidate) =>
        CanonicalPath.Length > 0 &&
        string.Equals(CanonicalPath, canonicalCandidate, StringComparison.Ordinal);

    /// <summary>
    /// Weak match, only valid once the configured path no longer exists. Requires the file name AND
    /// at least one version-info field to line up, so it cannot collide across vendors.
    /// </summary>
    public bool MatchesMetadata(string? candidatePath, string? company, string? product)
    {
        if (!string.Equals(FileName, SafeFileName(candidatePath), StringComparison.Ordinal))
            return false;

        var companyMatches = CompanyName is { Length: > 0 } && CompanyName == Normalize(company);
        var productMatches = ProductName is { Length: > 0 } && ProductName == Normalize(product);
        return companyMatches || productMatches;
    }

    /// <summary>
    /// Lower-cases, trims quotes, expands environment variables and resolves 8.3 short names so
    /// "C:\PROGRA~1\..." and "C:\Program Files\..." compare equal.
    /// </summary>
    public static string Canonicalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var value = path.Trim().Trim('"');
        try
        {
            value = Environment.ExpandEnvironmentVariables(value);
            value = Path.GetFullPath(value);

            // Path.GetFullPath keeps 8.3 components; resolve them through the file system when we can.
            if (value.Contains('~', StringComparison.Ordinal) && File.Exists(value))
            {
                var resolved = new FileInfo(value).LinkTarget ?? value;
                var directory = Path.GetDirectoryName(resolved);
                if (directory is not null)
                {
                    var entries = Directory.GetFiles(directory, Path.GetFileName(resolved));
                    if (entries.Length == 1)
                        value = entries[0];
                }
            }
        }
        catch (ArgumentException) { /* keep the raw value */ }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (NotSupportedException) { }

        return value.ToLowerInvariant();
    }

    private static string SafeFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        try
        {
            return Path.GetFileName(path.Trim().Trim('"')).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    public bool Equals(AppIdentity other) =>
        string.Equals(CanonicalPath, other.CanonicalPath, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is AppIdentity other && Equals(other);

    public override int GetHashCode() => CanonicalPath.GetHashCode(StringComparison.Ordinal);

    public static bool operator ==(AppIdentity left, AppIdentity right) => left.Equals(right);

    public static bool operator !=(AppIdentity left, AppIdentity right) => !left.Equals(right);

    public override string ToString() => CanonicalPath;
}
