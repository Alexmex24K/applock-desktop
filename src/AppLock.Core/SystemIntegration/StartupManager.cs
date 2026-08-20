using System;
using System.Globalization;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using Microsoft.Win32;

namespace AppLock.Core.SystemIntegration;

/// <summary>
/// Registers AppLock in HKCU\...\Run.
///
/// HKCU rather than HKLM on purpose: it needs no elevation, it is per-user (matching AppLock's
/// per-user threat model), and uninstalling cannot leave a machine-wide orphan. The trade-off is
/// documented: any user who can run regedit can also remove it.
/// </summary>
public sealed class StartupManager : IStartupManager
{
    private const string Category = "Startup";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AppLock";

    /// <summary>Passed to the second instance so it starts hidden in the tray.</summary>
    public const string SilentArgument = "--silent";

    private readonly ILogger _logger;

    public StartupManager(ILogger logger) => _logger = logger;

    public bool IsEnabled
    {
        get
        {
            var configured = GetConfiguredCommand();
            if (configured is null)
                return false;

            // A stale entry pointing at an old install location counts as "not enabled" so the
            // UI does not claim protection that would silently fail at boot.
            return configured.Contains(AppPaths.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        }
    }

    public string? GetConfiguredCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            _logger.Warn(Category, "Could not read the Run key.", ex);
            return null;
        }
    }

    public void Enable()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                _logger.Error(Category, "Could not open the Run key for writing.");
                return;
            }

            var command = string.Format(CultureInfo.InvariantCulture, "\"{0}\" {1}",
                AppPaths.ExecutablePath, SilentArgument);
            key.SetValue(ValueName, command, RegistryValueKind.String);
            _logger.Info(Category, $"Enabled: {command}");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            _logger.Error(Category, "Could not enable start with Windows.", ex);
        }
    }

    public void Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            _logger.Info(Category, "Disabled.");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            _logger.Error(Category, "Could not disable start with Windows.", ex);
        }
    }
}
