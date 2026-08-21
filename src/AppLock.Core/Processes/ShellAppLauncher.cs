using System;
using System.Diagnostics;
using System.IO;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;

namespace AppLock.Core.Processes;

/// <summary>
/// Starts an application the way double-clicking its icon does.
///
/// UseShellExecute rather than a bare CreateProcess: the shell sets the working directory the
/// application expects, honours its manifest - including an elevation prompt if it asks for one -
/// and resolves anything the path points at. A protected application started differently from how
/// the user normally starts it is a support call waiting to happen.
/// </summary>
public sealed class ShellAppLauncher : IAppLauncher
{
    private const string Category = "Launcher";

    private readonly ILogger _logger;

    public ShellAppLauncher(ILogger logger) => _logger = logger;

    public bool Launch(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            _logger.Warn(Category, $"Cannot start '{executablePath}': it is not there.");
            return false;
        }

        try
        {
            using var started = Process.Start(
                new ProcessStartInfo(executablePath) { UseShellExecute = true });

            _logger.Info(Category, $"Started '{executablePath}'.");
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception
                                       or FileNotFoundException
                                       or InvalidOperationException)
        {
            // A cancelled elevation prompt lands here too, and that is a decision, not a fault.
            _logger.Warn(Category, $"Could not start '{executablePath}': {ex.Message}");
            return false;
        }
    }
}
