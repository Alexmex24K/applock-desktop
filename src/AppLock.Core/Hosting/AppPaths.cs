using System;
using System.IO;

namespace AppLock.Core.Hosting;

/// <summary>Single source of truth for where AppLock keeps its files.</summary>
public static class AppPaths
{
    public const string ProductName = "AppLock";

    /// <summary>%LOCALAPPDATA%\AppLock — per-user, never roamed (DPAPI blobs do not roam well).</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductName);

    public static string StateFile => Path.Combine(DataDirectory, "state.dat");
    public static string BackupStateFile => Path.Combine(DataDirectory, "state.bak");
    public static string TempStateFile => Path.Combine(DataDirectory, "state.tmp");
    public static string LogDirectory => Path.Combine(DataDirectory, "logs");
    public static string IconDirectory => Path.Combine(DataDirectory, "icons");
    public static string AuditFile => Path.Combine(LogDirectory, "audit.jsonl");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(IconDirectory);
    }

    /// <summary>Path of the running executable, resolved for single-file publishing.</summary>
    public static string ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
                return path;

            var main = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
            return main ?? AppContext.BaseDirectory;
        }
    }
}
