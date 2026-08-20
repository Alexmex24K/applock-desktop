using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AppLock.Core.Configuration;
using AppLock.Core.Hosting;
using AppLock.Core.Models;
using AppLock.Core.Security;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// End-to-end smoke test of the shipped executable: provisions a throwaway configuration, starts
/// AppLock, and verifies it actually boots and paints its main window.
///
/// It exists because everything else in the suite tests Core in isolation - XAML parse errors,
/// missing resources and DI wiring mistakes only ever show up when the real process runs.
///
/// The configuration is written to the real per-user data directory (there is nowhere else the app
/// would read it from), so the test refuses to run when a real installation is already present and
/// always removes what it created.
/// </summary>
public static class SmokeTest
{
    private const string ProvisionedPin = "2468";

    public static int Run(string executablePath)
    {
        Console.WriteLine();
        Console.WriteLine("  AppLock end-to-end smoke test");
        Console.WriteLine("  ------------------------------");

        if (!File.Exists(executablePath))
        {
            Console.WriteLine($"  ABORT: '{executablePath}' does not exist. Build the app first.");
            return 2;
        }

        if (Directory.Exists(AppPaths.DataDirectory) && File.Exists(AppPaths.StateFile))
        {
            Console.WriteLine($"  ABORT: a real AppLock configuration already exists at");
            Console.WriteLine($"         {AppPaths.DataDirectory}");
            Console.WriteLine("         Refusing to overwrite it. Remove it manually to run this test.");
            return 2;
        }

        Process? app = null;
        try
        {
            Provision();
            Console.WriteLine($"  Provisioned a throwaway configuration (PIN {ProvisionedPin}).");

            app = Process.Start(new ProcessStartInfo
            {
                FileName = executablePath,
                UseShellExecute = false,
            });

            if (app is null)
            {
                Console.WriteLine("  FAIL: the process did not start.");
                return 1;
            }

            Console.WriteLine($"  Started AppLock (pid {app.Id}). Waiting for the main window...");

            var enumerator = new WindowEnumerator();
            var windowSeen = WaitFor(() =>
            {
                app.Refresh();
                if (app.HasExited)
                    return false;

                return enumerator.GetTopLevelWindows(new[] { app.Id })
                    .Any(w => w.IsVisible && !string.IsNullOrEmpty(w.Title));
            }, 25_000);

            app.Refresh();
            if (app.HasExited)
            {
                Console.WriteLine($"  FAIL: AppLock exited early with code {app.ExitCode}.");
                DumpLog();
                return 1;
            }

            if (!windowSeen)
            {
                Console.WriteLine("  FAIL: no visible window appeared within 25 s.");
                DumpLog();
                return 1;
            }

            var titles = enumerator.GetTopLevelWindows(new[] { app.Id })
                .Where(w => w.IsVisible && !string.IsNullOrEmpty(w.Title))
                .Select(w => $"\"{w.Title}\" ({w.ClassName})")
                .ToArray();

            Console.WriteLine("  PASS: main window is up -> " + string.Join(", ", titles));

            // Give the background services a couple of seconds to settle, then confirm the process
            // is still healthy (a crash in the process monitor or the WinEvent pump shows up here).
            Thread.Sleep(3000);
            app.Refresh();
            if (app.HasExited)
            {
                Console.WriteLine($"  FAIL: AppLock died after start-up (exit code {app.ExitCode}).");
                DumpLog();
                return 1;
            }

            Console.WriteLine("  PASS: still running after start-up settled.");
            DumpLog();
            return 0;
        }
        finally
        {
            Terminate(app);
            Cleanup();
            Console.WriteLine("  Cleaned up the throwaway configuration.");
        }
    }

    /// <summary>
    /// Writes a state file that skips the first-run wizard. The guardian is disabled on purpose:
    /// otherwise killing the app at the end of the test would make it restart itself.
    /// </summary>
    private static void Provision()
    {
        var store = new StateStore(new DpapiProtector(), new NullLogger());
        var configuration = new ConfigurationService(store, new NullLogger());

        new PinService(configuration, new RecordingAuditLog()).CreatePin(ProvisionedPin);

        configuration.UpdateSettings(s =>
        {
            s.GuardianEnabled = false;
            s.StartMinimized = false;
            s.StartWithWindows = false;
            s.LockAllOnStartup = false;
            s.ShowTrayNotifications = false;
            s.VerboseLogging = true;
        });

        configuration.AddApp(new ProtectedApp
        {
            DisplayName = "Bloc de notas (prueba)",
            ExecutablePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe"),
            FileName = "notepad.exe",
        });
    }

    private static void Terminate(Process? app)
    {
        if (app is null)
            return;

        try
        {
            app.Refresh();
            if (!app.HasExited)
                app.Kill(entireProcessTree: true);
            app.WaitForExit(5000);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            app.Dispose();
        }
    }

    private static void DumpLog()
    {
        try
        {
            var log = Directory.Exists(AppPaths.LogDirectory)
                ? Directory.GetFiles(AppPaths.LogDirectory, "applock-*.log").OrderBy(f => f).LastOrDefault()
                : null;

            if (log is null)
            {
                Console.WriteLine("  (no log file was produced)");
                return;
            }

            Console.WriteLine();
            Console.WriteLine("  --- AppLock log ---");

            // AppLock still holds the file open for writing, so the default File.ReadAllLines
            // sharing mode would throw. Open it read-only alongside the live writer.
            using (var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
            {
                var lines = new System.Collections.Generic.List<string>();
                while (reader.ReadLine() is { } line)
                    lines.Add(line);

                foreach (var line in lines.TakeLast(25))
                    Console.WriteLine("  " + line);
            }

            Console.WriteLine("  -------------------");
        }
        catch (IOException)
        {
        }
    }

    private static void Cleanup()
    {
        try
        {
            if (Directory.Exists(AppPaths.DataDirectory))
                Directory.Delete(AppPaths.DataDirectory, recursive: true);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"  WARNING: could not remove {AppPaths.DataDirectory}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine($"  WARNING: could not remove {AppPaths.DataDirectory}: {ex.Message}");
        }
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(100);
        }

        return false;
    }
}
