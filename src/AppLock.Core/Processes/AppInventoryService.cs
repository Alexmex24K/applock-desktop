using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;
using AppLock.Core.Models;

namespace AppLock.Core.Processes;

/// <summary>
/// Builds the "add an application" list from three sources, in order of usefulness:
///   1. running processes that own a visible top-level window  (what the user most likely wants)
///   2. Start Menu shortcuts, resolved through IShellLink       (the installed-apps catalogue)
///   3. well-known browser locations                            (browsers are the headline use case)
/// Manual file picking is handled by the UI and does not need this service.
///
/// The registry Uninstall keys were evaluated as a fourth source and dropped: they frequently point
/// at uninstallers rather than the app binary, which produced wrong entries.
/// </summary>
public sealed class AppInventoryService : IAppInventoryService
{
    private const string Category = "Inventory";

    private readonly ILogger _logger;
    private readonly IWindowEnumerator _windows;
    private readonly IProcessMonitor _processes;

    public AppInventoryService(ILogger logger, IWindowEnumerator windows, IProcessMonitor processes)
    {
        _logger = logger;
        _windows = windows;
        _processes = processes;
    }

    public async Task<IReadOnlyList<DiscoveredApp>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        var running = GetRunningApps();
        var installed = await Task.Run(() => ScanStartMenu(cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        var browsers = ScanKnownBrowsers();

        var merged = new Dictionary<string, DiscoveredApp>(StringComparer.Ordinal);

        foreach (var app in running.Concat(browsers).Concat(installed))
        {
            var key = AppIdentity.Canonicalize(app.ExecutablePath);
            if (key.Length == 0)
                continue;

            // First writer wins, so a running app keeps its "running" flag and better name.
            merged.TryAdd(key, app);
        }

        return merged.Values
            .OrderByDescending(a => a.IsRunning)
            .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<DiscoveredApp> GetRunningApps()
    {
        var result = new Dictionary<string, DiscoveredApp>(StringComparer.Ordinal);
        var processes = _processes.Snapshot();
        var pidsWithWindows = _windows
            .GetTopLevelWindows(processes.Select(p => p.ProcessId).ToArray())
            .Select(w => w.ProcessId)
            .ToHashSet();

        foreach (var process in processes)
        {
            if (!pidsWithWindows.Contains(process.ProcessId))
                continue;
            if (string.IsNullOrEmpty(process.ExecutablePath))
                continue;
            if (IsSystemNoise(process.ExecutablePath))
                continue;

            var key = AppIdentity.Canonicalize(process.ExecutablePath);
            result.TryAdd(key, new DiscoveredApp
            {
                DisplayName = FriendlyName(process.ExecutablePath, process.FileDescription,
                    process.ProductName),
                ExecutablePath = process.ExecutablePath,
                CompanyName = process.CompanyName,
                ProductName = process.ProductName,
                IsRunning = true,
                Source = "En ejecución",
            });
        }

        return result.Values.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public DiscoveredApp? Describe(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return null;

        string? company = null;
        string? product = null;
        string? description = null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(executablePath);
            company = info.CompanyName;
            product = info.ProductName;
            description = info.FileDescription;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var canonical = AppIdentity.Canonicalize(executablePath);
        var running = _processes.Snapshot().Any(p => AppIdentity.Canonicalize(p.ExecutablePath) == canonical);

        return new DiscoveredApp
        {
            DisplayName = FriendlyName(executablePath, description, product),
            ExecutablePath = executablePath,
            CompanyName = company,
            ProductName = product,
            IsRunning = running,
            Source = "Manual",
        };
    }

    private DiscoveredApp[] ScanStartMenu(CancellationToken cancellationToken)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        };

        var result = new Dictionary<string, DiscoveredApp>(StringComparer.Ordinal);

        // Enumeration is lazy, so a try/catch around EnumerateFiles catches nothing: the exception
        // surfaces while iterating. And the SearchOption overload uses "compatible" options that
        // neither ignore inaccessible directories nor skip reparse points, which made the scan
        // die inside the hidden Start Menu junction that localised Windows installs create
        // (for example C:\ProgramData\Microsoft\Windows\Start Menu\Programas on Spanish Windows).
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            MaxRecursionDepth = 8,
        };

        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)))
        {
            IEnumerable<string> shortcuts;
            try
            {
                shortcuts = Directory.EnumerateFiles(root, "*.lnk", enumeration);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                _logger.Warn(Category, $"Could not enumerate '{root}'.", ex);
                continue;
            }

            // The enumerator itself can still fail mid-iteration on an exotic file system, so the
            // loop is driven manually and a failure degrades to "fewer results", never to a crash.
            using var iterator = shortcuts.GetEnumerator();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (!iterator.MoveNext())
                        break;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    _logger.Warn(Category, $"Stopped enumerating '{root}' early.", ex);
                    break;
                }

                var shortcut = iterator.Current;

                var target = ShellInterop.ResolveShortcut(shortcut);
                if (string.IsNullOrWhiteSpace(target))
                    continue;
                if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!File.Exists(target))
                    continue;
                if (IsSystemNoise(target))
                    continue;

                var key = AppIdentity.Canonicalize(target);
                if (result.ContainsKey(key))
                    continue;

                string? company = null;
                string? product = null;
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(target);
                    company = info.CompanyName;
                    product = info.ProductName;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }

                result[key] = new DiscoveredApp
                {
                    DisplayName = Path.GetFileNameWithoutExtension(shortcut),
                    ExecutablePath = target,
                    CompanyName = company,
                    ProductName = product,
                    IsRunning = false,
                    Source = "Menú Inicio",
                };
            }
        }

        _logger.Info(Category, $"Start Menu scan found {result.Count} applications.");
        return result.Values.ToArray();
    }

    private static DiscoveredApp[] ScanKnownBrowsers()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var candidates = new (string Name, string Path)[]
        {
            ("Google Chrome", Path.Combine(programFiles, @"Google\Chrome\Application\chrome.exe")),
            ("Google Chrome", Path.Combine(programFilesX86, @"Google\Chrome\Application\chrome.exe")),
            ("Google Chrome", Path.Combine(localAppData, @"Google\Chrome\Application\chrome.exe")),
            ("Microsoft Edge", Path.Combine(programFilesX86, @"Microsoft\Edge\Application\msedge.exe")),
            ("Microsoft Edge", Path.Combine(programFiles, @"Microsoft\Edge\Application\msedge.exe")),
            ("Mozilla Firefox", Path.Combine(programFiles, @"Mozilla Firefox\firefox.exe")),
            ("Mozilla Firefox", Path.Combine(programFilesX86, @"Mozilla Firefox\firefox.exe")),
            ("Brave", Path.Combine(programFiles, @"BraveSoftware\Brave-Browser\Application\brave.exe")),
            ("Opera", Path.Combine(localAppData, @"Programs\Opera\opera.exe")),
        };

        return candidates
            .Where(c => File.Exists(c.Path))
            .Select(c => new DiscoveredApp
            {
                DisplayName = c.Name,
                ExecutablePath = c.Path,
                IsRunning = false,
                Source = "Navegador",
            })
            .ToArray();
    }

    /// <summary>
    /// Filters out Windows plumbing that would only clutter the picker, plus AppLock itself:
    /// letting the user protect AppLock with AppLock would let someone hide the very window needed
    /// to unlock everything else.
    /// </summary>
    private static bool IsSystemNoise(string path)
    {
        var fileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(fileName))
            return true;

        // Two checks, because the running executable is only known when AppLock itself is scanning:
        // the path comparison covers the live app, the name covers any other AppLock install found
        // on disk. Someone with an unrelated AppLock.exe can still add it with "Examinar archivo".
        if (AppIdentity.Canonicalize(path) == AppIdentity.Canonicalize(Hosting.AppPaths.ExecutablePath))
            return true;

        if (string.Equals(fileName, "applock.exe", StringComparison.OrdinalIgnoreCase))
            return true;

        string[] noisyNames =
        {
            // Shell and UI infrastructure
            "applicationframehost.exe", "systemsettings.exe", "textinputhost.exe",
            "shellexperiencehost.exe", "searchhost.exe", "startmenuexperiencehost.exe",
            "runtimebroker.exe", "dwm.exe", "csrss.exe", "winlogon.exe", "sihost.exe",
            "explorer.exe", "taskmgr.exe", "lockapp.exe", "widgets.exe", "wwahost.exe",
            "ctfmon.exe", "fontdrvhost.exe", "shellhost.exe", "useroobebroker.exe",
            // Generic hosts: whatever window they own belongs to something else
            "svchost.exe", "dllhost.exe", "rundll32.exe", "conhost.exe", "backgroundtaskhost.exe",
            "wermgr.exe", "werfault.exe", "msiexec.exe", "smartscreen.exe", "sppsvc.exe",
        };

        if (noisyNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
            return true;

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return path.StartsWith(Path.Combine(windows, "SystemApps"), StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Path.Combine(windows, "ImmersiveControlPanel"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// FileDescription first: it is what Task Manager shows and what users recognise. ProductName
    /// is the fallback because for Microsoft binaries it is the unhelpful
    /// "Microsoft Windows Operating System" for hundreds of different executables.
    /// </summary>
    private static string FriendlyName(string path, string? fileDescription, string? productName)
    {
        if (!string.IsNullOrWhiteSpace(fileDescription))
            return fileDescription.Trim();

        if (!string.IsNullOrWhiteSpace(productName))
            return productName.Trim();

        var name = Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrEmpty(name) ? path : char.ToUpperInvariant(name[0]) + name[1..];
    }
}
