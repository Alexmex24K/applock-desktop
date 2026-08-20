using System;
using System.Diagnostics;
using System.Linq;
using AppLock.Core.Configuration;
using AppLock.Core.Processes;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Runs the application-discovery pipeline exactly as the first-run wizard does and prints what it
/// finds, including the full exception if it fails. Invoked with --inventory.
/// </summary>
public static class InventoryDiagnostic
{
    public static int Run()
    {
        Console.WriteLine();
        Console.WriteLine("  Application inventory diagnostic");
        Console.WriteLine("  ---------------------------------");

        var logger = new ConsoleLogger();
        var configuration = new ConfigurationService(new InMemoryStateStore(), logger);
        var processes = new ProcessMonitor(logger, configuration);
        var windows = new WindowEnumerator();
        var inventory = new AppInventoryService(logger, windows, processes);

        // The wizard runs before ProcessMonitor.Start(), so reproduce that ordering first.
        Console.WriteLine();
        Console.WriteLine("  [1] Running apps WITHOUT starting the process monitor (wizard ordering)");
        Report(() => inventory.GetRunningApps().Count);

        Console.WriteLine();
        Console.WriteLine("  [2] Running apps AFTER starting the process monitor");
        processes.Start();
        Report(() => inventory.GetRunningApps().Count);

        Console.WriteLine();
        Console.WriteLine("  [3] Full DiscoverAsync()");
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var all = inventory.DiscoverAsync().GetAwaiter().GetResult();
            stopwatch.Stop();
            Console.WriteLine($"      OK: {all.Count} application(s) in {stopwatch.ElapsedMilliseconds} ms");

            foreach (var group in all.GroupBy(a => a.Source))
                Console.WriteLine($"        {group.Key,-16} {group.Count()}");

            Console.WriteLine();
            foreach (var app in all.Take(15))
                Console.WriteLine($"        - {app.DisplayName,-34} {app.ExecutablePath}");
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            Console.WriteLine($"      THREW after {stopwatch.ElapsedMilliseconds} ms:");
            Console.WriteLine();
            Console.WriteLine(ex.ToString());
            processes.Dispose();
            return 1;
        }

        processes.Dispose();
        return 0;
    }

    private static void Report(Func<int> action)
    {
        try
        {
            Console.WriteLine($"      OK: {action()} application(s)");
        }
        catch (Exception ex)
        {
            Console.WriteLine("      THREW:");
            Console.WriteLine(ex.ToString());
        }
    }

    private sealed class ConsoleLogger : AppLock.Core.Abstractions.ILogger
    {
        public bool VerboseEnabled { get; set; } = true;
        public string LogDirectory => System.IO.Path.GetTempPath();

        public void Write(AppLock.Core.Models.LogLevel level, string category, string message,
            Exception? exception = null)
        {
            Console.WriteLine($"      [{level}] {category}: {message}"
                + (exception is null ? string.Empty : $" | {exception}"));
        }
    }
}
