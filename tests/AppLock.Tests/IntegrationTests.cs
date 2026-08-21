using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AppLock.Core.Configuration;
using AppLock.Core.Locking;
using AppLock.Core.Models;
using AppLock.Core.Windowing;

namespace AppLock.Tests;

/// <summary>
/// Tests that drive the real Win32 code against a real window.
///
/// These are the ones that actually prove the product's central claim - "hide the window, keep the
/// process running" - because everything else in the suite runs against fakes. They are opt-in
/// (pass --integration) since they spawn a visible application and need an interactive session.
/// </summary>
public static class IntegrationTests
{
    private const string Suite = "Integration (real windows)";

    public static void Register()
    {
        Test.Case(Suite, "A real window is hidden while its process keeps running", () =>
        {
            using var subject = TestApplication.Launch();

            var enumerator = new WindowEnumerator();
            var concealer = new WindowConcealer(new NullLogger(), new RecordingAuditLog());

            var windows = enumerator.GetTopLevelWindows(new[] { subject.ProcessId });
            Assert.True(windows.Count > 0, "the test application must own a visible top-level window");

            var window = windows[0];
            Assert.True(Native.IsWindowVisible(window.Handle), "it starts out visible");

            var record = concealer.Conceal(window, "test-app", ConcealmentStrategy.Auto, disableInput: true);

            Assert.NotNull(record, "concealment must return a restore record");
            Assert.True(record!.Verified,
                "concealment must verify: this is the core claim of the product");
            Assert.False(Native.IsWindowVisible(window.Handle), "the window must no longer be visible");

            subject.Process.Refresh();
            Assert.False(subject.Process.HasExited,
                "THE PROCESS MUST STILL BE RUNNING - hiding must never terminate anything");

            concealer.Restore(record, bringToFront: false);
            Assert.True(WaitFor(() => Native.IsWindowVisible(window.Handle)),
                "restoring must bring the window back");
        });

        Test.Case(Suite, "The concealed window disappears from the enumerator's view", () =>
        {
            using var subject = TestApplication.Launch();

            var enumerator = new WindowEnumerator();
            var concealer = new WindowConcealer(new NullLogger(), new RecordingAuditLog());

            var window = enumerator.GetTopLevelWindows(new[] { subject.ProcessId })[0];
            var record = concealer.Conceal(window, "test-app", ConcealmentStrategy.Auto, disableInput: true);

            var stillListed = enumerator.GetTopLevelWindows(new[] { subject.ProcessId });
            Assert.Equal(0, stillListed.Count,
                "a hidden window is out of Alt+Tab, the taskbar and hit-testing");

            concealer.Restore(record!, bringToFront: false);
        });

        Test.Case(Suite, "Restore puts back the exact original geometry and styles", () =>
        {
            using var subject = TestApplication.Launch();

            var enumerator = new WindowEnumerator();
            var concealer = new WindowConcealer(new NullLogger(), new RecordingAuditLog());
            var window = enumerator.GetTopLevelWindows(new[] { subject.ProcessId })[0];

            Native.GetWindowRect(window.Handle, out var before);
            var exStyleBefore = Native.GetWindowLongPtr(window.Handle, Native.GwlExStyle).ToInt64();

            var record = concealer.Conceal(window, "test-app", ConcealmentStrategy.Auto, disableInput: true);
            concealer.Restore(record!, bringToFront: false);
            WaitFor(() => Native.IsWindowVisible(window.Handle));

            Native.GetWindowRect(window.Handle, out var after);
            var exStyleAfter = Native.GetWindowLongPtr(window.Handle, Native.GwlExStyle).ToInt64();

            Assert.Equal(before.Left, after.Left, "the window must not have moved");
            Assert.Equal(before.Top, after.Top, "the window must not have moved");
            Assert.Equal(exStyleBefore, exStyleAfter, "extended styles must be exactly as before");
            Assert.True(Native.IsWindowEnabled(window.Handle), "input must be re-enabled");
        });

        Test.Case(Suite, "The watchdog re-hides a window that is forced back on screen", () =>
        {
            using var subject = TestApplication.Launch();

            var configuration = new ConfigurationService(new InMemoryStateStore(), new NullLogger());
            var app = new ProtectedApp
            {
                DisplayName = "Test subject",
                ExecutablePath = subject.ExecutablePath,
                FileName = System.IO.Path.GetFileName(subject.ExecutablePath),
            };
            configuration.AddApp(app);

            var processes = new AppLock.Core.Processes.ProcessMonitor(new NullLogger(), configuration);
            var tracker = new WindowTracker(new NullLogger());
            using var manager = new LockManager(
                configuration,
                processes,
                new WindowEnumerator(),
                new WindowConcealer(new NullLogger(), new RecordingAuditLog()),
                tracker,
                new NullLogger(),
                new RecordingAuditLog(),
                new FakeAppLauncher());

            try
            {
                manager.Start();
                Assert.True(WaitFor(() => tracker.IsRunning), "the WinEvent hooks must install");

                manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();
                Assert.True(WaitFor(() => !Native.IsWindowVisible(subject.WindowHandle)),
                    "locking must hide the window");

                // This is exactly what "Switch to" in Task Manager does.
                Native.ShowWindow(subject.WindowHandle, Native.SwShow);
                Native.SetForegroundWindow(subject.WindowHandle);

                Assert.True(WaitFor(() => !Native.IsWindowVisible(subject.WindowHandle), 3000),
                    "the watchdog must re-impose concealment within a moment");
            }
            finally
            {
                processes.Dispose();
                tracker.Dispose();
            }
        });

        Test.Case(Suite, "Application discovery survives inaccessible Start Menu folders", () =>
        {
            // Regression: Directory.EnumerateFiles with SearchOption.AllDirectories is lazy AND its
            // compatibility options neither ignore inaccessible directories nor skip reparse
            // points, so the scan died inside the hidden Start Menu junction that localised Windows
            // installs create. The wizard then showed an empty list with no explanation.
            var logger = new NullLogger();
            var configuration = new AppLock.Core.Configuration.ConfigurationService(
                new InMemoryStateStore(), logger);
            using var processes = new AppLock.Core.Processes.ProcessMonitor(logger, configuration);
            processes.Start();

            var inventory = new AppLock.Core.Processes.AppInventoryService(
                logger, new WindowEnumerator(), processes);

            var discovered = inventory.DiscoverAsync().GetAwaiter().GetResult();

            Assert.True(discovered.Count > 0,
                "the scan must return applications, not die on the first unreadable folder");

            Assert.False(
                discovered.Any(a => System.IO.Path.GetFileName(a.ExecutablePath)
                    .Equals("AppLock.exe", StringComparison.OrdinalIgnoreCase)),
                "AppLock must never offer to protect itself: that would hide the unlock UI");

            Assert.False(discovered.Any(a => a.ExecutablePath.EndsWith("svchost.exe", StringComparison.OrdinalIgnoreCase)),
                "generic service hosts are noise, not applications");
        });

        Test.Case(Suite, "Locking finds the process through the configured executable path", () =>
        {
            using var subject = TestApplication.Launch();

            var configuration = new ConfigurationService(new InMemoryStateStore(), new NullLogger());
            var app = new ProtectedApp
            {
                DisplayName = "Test subject",
                // Deliberately different casing from what the OS reports.
                ExecutablePath = subject.ExecutablePath.ToUpperInvariant(),
                FileName = System.IO.Path.GetFileName(subject.ExecutablePath),
            };
            configuration.AddApp(app);

            using var processes = new AppLock.Core.Processes.ProcessMonitor(new NullLogger(), configuration);
            processes.Start();

            var matches = processes.FindProcesses(app.Identity);
            Assert.True(matches.Any(p => p.ProcessId == subject.ProcessId),
                "path matching must be case-insensitive against the live process table");
        });
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(30);
        }

        return condition();
    }

    /// <summary>Spawns Notepad as a disposable stand-in for a protected application.</summary>
    private sealed class TestApplication : IDisposable
    {
        private TestApplication(Process process, IntPtr windowHandle, string executablePath)
        {
            Process = process;
            WindowHandle = windowHandle;
            ExecutablePath = executablePath;
        }

        public Process Process { get; }
        public IntPtr WindowHandle { get; }
        public string ExecutablePath { get; }
        public int ProcessId => Process.Id;

        public static TestApplication Launch()
        {
            var path = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");

            var process = Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = false,
            }) ?? throw new InvalidOperationException("Could not start the test application.");

            var handle = IntPtr.Zero;
            var deadline = Environment.TickCount64 + 10_000;
            while (Environment.TickCount64 < deadline)
            {
                process.Refresh();
                handle = process.MainWindowHandle;
                if (handle != IntPtr.Zero && Native.IsWindowVisible(handle))
                    break;
                Thread.Sleep(50);
            }

            if (handle == IntPtr.Zero)
            {
                process.Kill(entireProcessTree: true);
                process.Dispose();
                throw new InvalidOperationException("The test application never showed a window.");
            }

            // Let the window settle so its rect is final before we snapshot it.
            Thread.Sleep(250);
            return new TestApplication(process, handle, path);
        }

        public void Dispose()
        {
            try
            {
                if (!Process.HasExited)
                    Process.Kill(entireProcessTree: true);

                Process.WaitForExit(3000);
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
            finally
            {
                Process.Dispose();
            }
        }
    }

    /// <summary>The handful of Win32 calls the assertions need, kept out of Core's internal surface.</summary>
    private static class Native
    {
        public const int GwlExStyle = -20;
        public const int SwShow = 5;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
