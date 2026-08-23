using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AppLock.Core.Hosting;

namespace AppLock.Tests;

/// <summary>
/// Runs every probe there is, in one command, and gives back one answer.
///
/// <para>
/// The probes grew one at a time, each chasing a specific report, and each ended up with its own
/// flags and its own preconditions. Running them meant remembering nine command lines and - every
/// single time - shutting AppLock down and moving the real configuration out of the way by hand,
/// because a probe refuses to run on top of somebody's actual PIN and application list. Doing that
/// by hand nine times is how a PIN eventually gets lost.
/// </para>
///
/// <para>
/// So the config is set aside once, restored in a finally, and restored even if a probe crashes or
/// the run is interrupted. That is the part worth automating; the rest is just a loop.
/// </para>
///
///   AppLock.Tests.exe --ui-all &lt;AppLock.exe&gt; [output-dir]
/// </summary>
public static class FullRun
{
    private sealed record Probe(string Name, string What, string[] Arguments);

    public static int Run(string appLockExe, string outputDir)
    {
        if (!File.Exists(appLockExe))
        {
            Console.WriteLine($"  ABORT: '{appLockExe}' not found.");
            return 2;
        }

        Directory.CreateDirectory(outputDir);

        string Out(string name) => Path.Combine(outputDir, name);

        var probes = new[]
        {
            new Probe("interfaz", "ventana principal, overlay, selector y teclado",
                ["--ui-demo", appLockExe, Out("interfaz"), "3"]),

            new Probe("atajos", "el campo de atajos acepta clic y combinación",
                ["--ui-hotkey", Out("atajos"), "--with-service"]),

            new Probe("ajustes", "abrir Configuración con PIN y cerrarla",
                ["--ui-settings", appLockExe, Out("ajustes")]),

            new Probe("atajo-erroneo", "un atajo sustituye al popup del otro",
                ["--ui-swap", appLockExe, Out("atajo-erroneo")]),

            new Probe("relanzar", "una app bloqueada no puede abrir ventanas",
                ["--ui-relaunch", appLockExe, Out("relanzar")]),

            new Probe("acceso-directo", "pulsar el icono, PIN sin ratón, la app abre",
                ["--ui-launch", appLockExe, Out("acceso-directo")]),

            new Probe("cierre-sesion", "dejar el equipo bloquea todo",
                ["--ui-session", appLockExe, Out("cierre-sesion")]),

            new Probe("finalizar-tarea", "el vigilante sobrevive a End task",
                ["--ui-kill", appLockExe, "--guardian", "--tree"]),

            new Probe("salir-bandeja", "la confirmación de salida sin ventana propietaria",
                ["--ui-tray-exit"]),

            new Probe("animaciones", "minimizar y restaurar se animan",
                ["--ui-animation", appLockExe, Out("animaciones")]),
        };

        Console.WriteLine();
        Console.WriteLine("  ╔══════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("  ║  AppLock - todas las pruebas contra la aplicación real            ║");
        Console.WriteLine("  ╚══════════════════════════════════════════════════════════════════╝");
        Console.WriteLine($"  {probes.Length} bancos. Van a abrirse y cerrarse ventanas: no toque el ratón.");

        var backup = SetUserConfigurationAside();
        var results = new List<(string Name, string What, int Code, double Seconds)>();

        try
        {
            foreach (var probe in probes)
            {
                Console.WriteLine();
                Console.WriteLine($"  ── {probe.Name} ── {probe.What}");

                QuitAnyAppLock();
                RemoveThrowawayConfiguration();

                var watch = Stopwatch.StartNew();
                var code = RunInItsOwnProcess(probe);
                watch.Stop();

                results.Add((probe.Name, probe.What, code, watch.Elapsed.TotalSeconds));
            }
        }
        finally
        {
            QuitAnyAppLock();
            RemoveThrowawayConfiguration();
            RestoreUserConfiguration(backup);
        }

        return Report(results);
    }

    /// <summary>
    /// Runs one probe as a separate process.
    ///
    /// In-process was the obvious choice and it does not work: two of these host WPF, and a process
    /// may only ever create one Application. The second one to run threw
    /// "No se puede crear más de una instancia System.Windows.Application" and took the whole run
    /// with it. Separate processes also mean no probe can leave static state behind for the next
    /// one, which for a suite that pokes at global window hooks is worth having on purpose.
    /// </summary>
    private static int RunInItsOwnProcess(Probe probe)
    {
        var self = Environment.ProcessPath;
        if (self is null)
        {
            Console.WriteLine("      EXCEPTION: cannot find my own executable to re-run.");
            return 1;
        }

        var startInfo = new ProcessStartInfo { FileName = self, UseShellExecute = false };
        foreach (var argument in probe.Arguments)
            startInfo.ArgumentList.Add(argument);

        try
        {
            using var child = Process.Start(startInfo);
            if (child is null)
                return 1;

            // Generous: the slowest of these waits on a watchdog restart and a suspend.
            if (child.WaitForExit(180_000))
                return child.ExitCode;

            Console.WriteLine("      EXCEPTION: the probe did not finish in three minutes; killing it.");
            child.Kill(entireProcessTree: true);
            return 1;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.WriteLine($"      EXCEPTION: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static int Report(List<(string Name, string What, int Code, double Seconds)> results)
    {
        var passed = results.Count(r => r.Code == 0);
        var failed = results.Where(r => r.Code == 1).ToArray();
        var skipped = results.Where(r => r.Code is not (0 or 1)).ToArray();

        Console.WriteLine();
        Console.WriteLine("  ══════════════════════════════════════════════════════════════════");
        foreach (var (name, what, code, seconds) in results)
        {
            var verdict = code switch
            {
                0 => "BIEN     ",
                1 => "FALLA    ",
                _ => "SIN DATOS",
            };

            Console.WriteLine($"   {verdict} {name,-16} {seconds,5:F0}s  {what}");
        }

        Console.WriteLine("  ══════════════════════════════════════════════════════════════════");
        Console.WriteLine($"   {passed} bien, {failed.Length} fallan, {skipped.Length} sin datos"
                          + $"   (total {results.Sum(r => r.Seconds) / 60:F1} min)");

        if (skipped.Length > 0)
        {
            Console.WriteLine();
            Console.WriteLine("   \"sin datos\" no es lo mismo que \"bien\": el banco decidió que no podía");
            Console.WriteLine("   medir nada -Windows le negó el primer plano, o el caso no llegó a darse-");
            Console.WriteLine("   y prefiere decirlo a inventarse un aprobado.");
        }

        Console.WriteLine();
        return failed.Length > 0 ? 1 : 0;
    }

    // --- the user's data, handled once and carefully ---------------------------

    /// <summary>
    /// Moves the real configuration out of the way and returns where it went.
    ///
    /// The probes refuse to run when one exists, and for good reason: they create PINs, add
    /// applications and delete the directory when they finish. This is the only place that touches
    /// it, and it moves rather than copies so there is never a second copy of somebody's PIN.
    /// </summary>
    private static string? SetUserConfigurationAside()
    {
        if (!Directory.Exists(AppPaths.DataDirectory))
            return null;

        QuitAnyAppLock();

        var backup = AppPaths.DataDirectory + ".en-pruebas";

        try
        {
            if (Directory.Exists(backup))
            {
                Console.WriteLine($"  Ya había una copia en {backup}; se conserva y se usará al terminar.");
                return backup;
            }

            Directory.Move(AppPaths.DataDirectory, backup);
            Console.WriteLine($"  Su configuración está a salvo en {backup} y volverá al terminar.");
            return backup;
        }
        catch (IOException ex)
        {
            Console.WriteLine($"  ABORT: no se pudo apartar su configuración: {ex.Message}");
            throw;
        }
    }

    private static void RestoreUserConfiguration(string? backup)
    {
        if (backup is null || !Directory.Exists(backup))
            return;

        try
        {
            if (Directory.Exists(AppPaths.DataDirectory))
                Directory.Delete(AppPaths.DataDirectory, recursive: true);

            Directory.Move(backup, AppPaths.DataDirectory);
            Console.WriteLine($"  Su configuración ha vuelto a {AppPaths.DataDirectory}.");
        }
        catch (IOException ex)
        {
            // Loud, because the alternative is somebody discovering their PIN is gone tomorrow.
            Console.WriteLine();
            Console.WriteLine($"  ATENCIÓN: no se pudo devolver su configuración: {ex.Message}");
            Console.WriteLine($"  Está intacta en {backup}. Muévala a mano a {AppPaths.DataDirectory}.");
        }
    }

    private static void RemoveThrowawayConfiguration()
    {
        try
        {
            if (Directory.Exists(AppPaths.DataDirectory))
                Directory.Delete(AppPaths.DataDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Asks nicely first; a killed AppLock leaves a dead icon in the notification area.</summary>
    private static void QuitAnyAppLock()
    {
        if (Process.GetProcessesByName("AppLock").Length == 0)
            return;

        try
        {
            if (System.Threading.EventWaitHandle.TryOpenExisting(@"Local\AppLock.Quit.v1", out var handle))
            {
                using (handle)
                    handle.Set();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }

        var deadline = Environment.TickCount64 + 8000;
        while (Environment.TickCount64 < deadline && Process.GetProcessesByName("AppLock").Length > 0)
            Thread.Sleep(200);

        foreach (var stray in Process.GetProcessesByName("AppLock"))
        {
            try
            {
                stray.Kill();
                stray.WaitForExit(3000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
            finally
            {
                stray.Dispose();
            }
        }
    }
}
