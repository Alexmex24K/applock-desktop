using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using AppLock.Core.Abstractions;
using AppLock.Core.Configuration;
using AppLock.Core.Locking;
using AppLock.Core.Models;
using AppLock.Core.Security;

namespace AppLock.Tests;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (args.Any(a => string.Equals(a, "--ui-tray-exit", StringComparison.OrdinalIgnoreCase)))
            return TrayExitProbe.Run();

        var fullRun = Array.FindIndex(args,
            a => string.Equals(a, "--ui-all", StringComparison.OrdinalIgnoreCase));
        if (fullRun >= 0 && fullRun + 1 < args.Length)
        {
            var dir = fullRun + 2 < args.Length
                ? args[fullRun + 2]
                : Path.Combine(Path.GetTempPath(), "applock-pruebas");
            var onlyAt = Array.FindIndex(args,
                a => string.Equals(a, "--only", StringComparison.OrdinalIgnoreCase));
            var only = onlyAt >= 0 && onlyAt + 1 < args.Length ? args[onlyAt + 1] : null;

            return FullRun.Run(args[fullRun + 1], dir, only);
        }

        var animationProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-animation", StringComparison.OrdinalIgnoreCase));
        if (animationProbe >= 0 && animationProbe + 1 < args.Length)
        {
            var dir = animationProbe + 2 < args.Length
                ? args[animationProbe + 2]
                : Path.Combine(Path.GetTempPath(), "applock-animation");
            return WindowAnimationProbe.Run(args[animationProbe + 1], dir);
        }

        var killProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-kill", StringComparison.OrdinalIgnoreCase));
        if (killProbe >= 0 && killProbe + 1 < args.Length)
        {
            var guardian = args.Any(a => string.Equals(a, "--guardian", StringComparison.OrdinalIgnoreCase));
            var tree = args.Any(a => string.Equals(a, "--tree", StringComparison.OrdinalIgnoreCase));
            return KillProbe.Run(args[killProbe + 1], guardian, tree);
        }

        var launchProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-launch", StringComparison.OrdinalIgnoreCase));
        if (launchProbe >= 0 && launchProbe + 1 < args.Length)
        {
            var dir = launchProbe + 2 < args.Length
                ? args[launchProbe + 2]
                : Path.Combine(Path.GetTempPath(), "applock-launch");
            return LaunchFlowProbe.Run(args[launchProbe + 1], dir);
        }

        var sessionProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-session", StringComparison.OrdinalIgnoreCase));
        if (sessionProbe >= 0 && sessionProbe + 1 < args.Length)
        {
            var dir = sessionProbe + 2 < args.Length
                ? args[sessionProbe + 2]
                : Path.Combine(Path.GetTempPath(), "applock-session");
            return SessionEndProbe.Run(args[sessionProbe + 1], dir);
        }

        var relaunchProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-relaunch", StringComparison.OrdinalIgnoreCase));
        if (relaunchProbe >= 0 && relaunchProbe + 1 < args.Length)
        {
            var dir = relaunchProbe + 2 < args.Length
                ? args[relaunchProbe + 2]
                : Path.Combine(Path.GetTempPath(), "applock-relaunch");
            return RelaunchProbe.Run(args[relaunchProbe + 1], dir);
        }

        var swapProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-swap", StringComparison.OrdinalIgnoreCase));
        if (swapProbe >= 0 && swapProbe + 2 < args.Length)
            return ShortcutSwapProbe.Run(args[swapProbe + 1], args[swapProbe + 2]);

        var settingsProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-settings", StringComparison.OrdinalIgnoreCase));
        if (settingsProbe >= 0 && settingsProbe + 2 < args.Length)
            return SettingsProbe.Run(args[settingsProbe + 1], args[settingsProbe + 2]);

        var hotKeyProbe = Array.FindIndex(args,
            a => string.Equals(a, "--ui-hotkey", StringComparison.OrdinalIgnoreCase));
        if (hotKeyProbe >= 0)
        {
            var dir = hotKeyProbe + 1 < args.Length
                ? args[hotKeyProbe + 1]
                : Path.Combine(Path.GetTempPath(), "applock-hotkey");
            var withGlobal = args.Any(a => string.Equals(a, "--with-global", StringComparison.OrdinalIgnoreCase));
            var withService = args.Any(a => string.Equals(a, "--with-service", StringComparison.OrdinalIgnoreCase));
            return HotKeyBoxProbe.Run(dir, withGlobal, withService);
        }

        if (args.Any(a => string.Equals(a, "--inventory", StringComparison.OrdinalIgnoreCase)))
            return InventoryDiagnostic.Run();

        // --ui-demo <AppLock.exe> <output-dir> [lockedCount] - visual + performance QA.
        var uiIndex = Array.FindIndex(args,
            a => string.Equals(a, "--ui-demo", StringComparison.OrdinalIgnoreCase));
        if (uiIndex >= 0 && uiIndex + 2 < args.Length)
        {
            var count = uiIndex + 3 < args.Length
                && int.TryParse(args[uiIndex + 3], out var parsed) ? parsed : 3;
            var theme = args.Any(a => string.Equals(a, "light", StringComparison.OrdinalIgnoreCase))
                ? AppTheme.Light
                : AppTheme.Dark;
            return UiDemo.Run(args[uiIndex + 1], args[uiIndex + 2], count, theme);
        }

        // --smoke <path-to-AppLock.exe> runs the end-to-end check instead of the unit suite.
        var smokeIndex = Array.FindIndex(args,
            a => string.Equals(a, "--smoke", StringComparison.OrdinalIgnoreCase));
        if (smokeIndex >= 0 && smokeIndex + 1 < args.Length)
            return SmokeTest.Run(args[smokeIndex + 1]);

        Console.WriteLine();
        Console.WriteLine("  AppLock automated test suite");
        Console.WriteLine("  (see docs/04-plan-de-pruebas.md for the manual scenarios)");

        RegisterIdentityTests();
        RegisterPinTests();
        RegisterConfigurationTests();
        RegisterLockManagerTests();
        RegisterCryptoTests();
        RegisterOverlayTests();
        RegisterGuardianTests();
        RegisterHotKeyTests();
        RegisterUnlockPickerTests();
        RegisterThemeTests();

        // Opt-in: these spawn a real window and need an interactive desktop session.
        if (args.Any(a => string.Equals(a, "--integration", StringComparison.OrdinalIgnoreCase)))
            IntegrationTests.Register();
        else
            Console.WriteLine("  (pass --integration to also run the real-window tests)");

        return Test.RunAll();
    }

    // =====================================================================
    // AppIdentity - requirement 15: never trust the process name alone
    // =====================================================================
    private static void RegisterIdentityTests()
    {
        const string suite = "AppIdentity";

        Test.Case(suite, "Path matching ignores case and trailing quotes", () =>
        {
            var identity = new AppIdentity(@"C:\Program Files\Google\Chrome\Application\chrome.exe");
            Assert.True(identity.MatchesPath(@"c:\program files\google\chrome\application\CHROME.EXE"),
                "case must not matter on Windows paths");
            Assert.True(identity.MatchesPath("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\""),
                "quoted paths come from the registry and must still match");
        });

        Test.Case(suite, "Two different executables with the same file name do not match", () =>
        {
            var identity = new AppIdentity(@"C:\Vendor A\updater.exe", "Vendor A", "Product A");
            Assert.False(identity.MatchesPath(@"C:\Vendor B\updater.exe"),
                "same file name in a different folder is a different application");
        });

        Test.Case(suite, "Metadata fallback needs the file name plus company or product", () =>
        {
            var identity = new AppIdentity(@"C:\Old\app-1.0\myapp.exe", "Contoso", "MyApp");

            Assert.True(identity.MatchesMetadata(@"C:\New\app-2.0\myapp.exe", "Contoso", null),
                "an update that relocated the binary must still be recognised");
            Assert.False(identity.MatchesMetadata(@"C:\New\other.exe", "Contoso", "MyApp"),
                "a different file name is a different application");
            Assert.False(identity.MatchesMetadata(@"C:\New\myapp.exe", "Someone Else", "Something Else"),
                "matching the bare file name is not enough");
        });

        Test.Case(suite, "Empty and null paths never match anything", () =>
        {
            var identity = new AppIdentity(string.Empty);
            Assert.False(identity.MatchesPath(@"C:\anything.exe"), "an empty identity matches nothing");
            Assert.False(identity.MatchesPath(null), "null must not match an empty identity");
        });

        Test.Case(suite, "Environment variables are expanded before comparing", () =>
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var identity = new AppIdentity(System.IO.Path.Combine(windows, "explorer.exe"));
            Assert.True(identity.MatchesPath(@"%WINDIR%\explorer.exe"),
                "%WINDIR% and the literal path are the same executable");
        });
    }

    // =====================================================================
    // PIN service
    // =====================================================================
    private static void RegisterPinTests()
    {
        const string suite = "PinService";

        Test.Case(suite, "A correct PIN is accepted and a wrong one is not", () =>
        {
            var (pin, _, _) = BuildPinService();
            pin.CreatePin("2648");

            Assert.True(pin.Verify("2648").Success, "the created PIN must verify");
            Assert.False(pin.Verify("2649").Success, "a different PIN must be rejected");
        });

        Test.Case(suite, "The PIN is never stored in clear text", () =>
        {
            var (pin, configuration, _) = BuildPinService();
            pin.CreatePin("7391");

            var vault = configuration.GetPinVault();
            Assert.NotNull(vault, "a vault must exist after creating the PIN");
            Assert.NotEqual("7391", vault!.Hash, "the hash must not be the PIN");

            var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(vault.Hash));
            Assert.False(decoded.Contains("7391", StringComparison.Ordinal),
                "the PIN must not appear anywhere in the stored material");
            Assert.Equal(32, Convert.FromBase64String(vault.Hash).Length, "PBKDF2 output is 32 bytes");
            Assert.Equal(16, Convert.FromBase64String(vault.Salt).Length, "the salt is 16 bytes");
            Assert.True(vault.Iterations >= 210_000, "iteration count must meet the OWASP baseline");
        });

        Test.Case(suite, "The same PIN produces different material on two installs", () =>
        {
            var (first, firstConfig, _) = BuildPinService();
            var (second, secondConfig, _) = BuildPinService();
            first.CreatePin("1357");
            second.CreatePin("1357");

            Assert.NotEqual(firstConfig.GetPinVault()!.Hash, secondConfig.GetPinVault()!.Hash,
                "per-install salting must prevent rainbow tables");
        });

        Test.Case(suite, "Repeated failures trigger a temporary lockout", () =>
        {
            var (pin, configuration, audit) = BuildPinService();
            configuration.UpdateSettings(s => s.MaxAttemptsBeforeLockout = 3);
            pin.CreatePin("4812");

            Assert.Equal(2, pin.Verify("0000").RemainingAttempts, "first failure leaves 2 attempts");
            Assert.Equal(1, pin.Verify("0000").RemainingAttempts, "second failure leaves 1 attempt");

            var third = pin.Verify("0000");
            Assert.True(third.IsLockedOut, "the third failure must start a lockout");
            Assert.True(third.LockoutRemaining > TimeSpan.Zero, "the lockout must have a duration");
            Assert.Equal(1, audit.CountOf(AuditEventType.LockoutStarted), "the lockout must be audited");
        });

        Test.Case(suite, "The correct PIN is refused while the lockout is active", () =>
        {
            var (pin, configuration, _) = BuildPinService();
            configuration.UpdateSettings(s => s.MaxAttemptsBeforeLockout = 3);
            pin.CreatePin("5555");

            pin.Verify("0000");
            pin.Verify("0000");
            pin.Verify("0000");

            Assert.False(pin.Verify("5555").Success,
                "a lockout must not be bypassable by then entering the right PIN");
        });

        Test.Case(suite, "The lockout survives a restart of the service", () =>
        {
            var store = new InMemoryStateStore();
            var logger = new NullLogger();
            var configuration = new ConfigurationService(store, logger);
            configuration.UpdateSettings(s => s.MaxAttemptsBeforeLockout = 3);

            var pin = new PinService(configuration, new RecordingAuditLog());
            pin.CreatePin("9021");
            pin.Verify("0000");
            pin.Verify("0000");
            pin.Verify("0000");

            // A new service over the same persisted state: this is what killing AppLock does.
            var restarted = new PinService(new ConfigurationService(store, logger), new RecordingAuditLog());
            Assert.True(restarted.GetLockoutRemaining() > TimeSpan.Zero,
                "restarting AppLock must not reset the throttle");
        });

        Test.Case(suite, "A successful entry clears the failure counter", () =>
        {
            var (pin, configuration, _) = BuildPinService();
            configuration.UpdateSettings(s => s.MaxAttemptsBeforeLockout = 5);
            pin.CreatePin("3141");

            pin.Verify("0000");
            pin.Verify("0000");
            Assert.True(pin.Verify("3141").Success, "the right PIN still works before the lockout");
            Assert.Equal(4, pin.Verify("0000").RemainingAttempts,
                "the counter must restart after a success");
        });

        Test.Case(suite, "Changing the PIN requires the current one", () =>
        {
            var (pin, _, _) = BuildPinService();
            pin.CreatePin("1470");

            Assert.False(pin.ChangePin("0000", "2580").Success, "a wrong current PIN must block the change");
            Assert.True(pin.Verify("1470").Success, "the original PIN must still work");

            Assert.True(pin.ChangePin("1470", "2580").Success, "the correct current PIN allows the change");
            Assert.True(pin.Verify("2580").Success, "the new PIN must work");
            Assert.False(pin.Verify("1470").Success, "the old PIN must stop working");
        });

        Test.Case(suite, "Malformed PINs are rejected up front", () =>
        {
            var (pin, _, _) = BuildPinService();
            Assert.Throws<ArgumentException>(() => pin.CreatePin("123"), "three digits is not a PIN");
            Assert.Throws<ArgumentException>(() => pin.CreatePin("12a4"), "letters are not allowed");
            Assert.Throws<ArgumentException>(() => pin.CreatePin("12345"), "five digits is not a PIN");
        });

        Test.Case(suite, "Creating a second PIN over an existing one is refused", () =>
        {
            var (pin, _, _) = BuildPinService();
            pin.CreatePin("8080");
            Assert.Throws<InvalidOperationException>(() => pin.CreatePin("9090"),
                "replacing a PIN must go through ChangePin, which verifies the old one");
        });

        Test.Case(suite, "Weak PINs are detected (as a warning, not a block)", () =>
        {
            Assert.True(PinPolicy.IsWeak("0000"), "repeated digits are weak");
            Assert.True(PinPolicy.IsWeak("1234"), "ascending runs are weak");
            Assert.True(PinPolicy.IsWeak("8765"), "descending runs are weak");
            Assert.False(PinPolicy.IsWeak("4917"), "an unremarkable PIN is not flagged");
        });
    }

    // =====================================================================
    // Configuration
    // =====================================================================
    private static void RegisterConfigurationTests()
    {
        const string suite = "Configuration";

        Test.Case(suite, "Adding an app persists it and notifies listeners", () =>
        {
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            var notified = 0;
            configuration.Changed += (_, _) => notified++;

            configuration.AddApp(NewApp("Chrome", @"C:\Apps\chrome.exe"));

            Assert.Equal(1, configuration.Apps.Count, "the app must be in the list");
            Assert.Equal(1, notified, "listeners must be told once");
            Assert.True(store.SaveCount > 0, "the change must reach the store");
        });

        Test.Case(suite, "The same executable cannot be added twice", () =>
        {
            var configuration = new ConfigurationService(new InMemoryStateStore(), new NullLogger());
            configuration.AddApp(NewApp("Chrome", @"C:\Apps\chrome.exe"));
            configuration.AddApp(NewApp("Chrome again", @"C:\APPS\CHROME.EXE"));

            Assert.Equal(1, configuration.Apps.Count, "duplicate paths must be ignored, case-insensitively");
        });

        Test.Case(suite, "Lock state is persisted so it survives a restart", () =>
        {
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            var app = NewApp("Spotify", @"C:\Apps\spotify.exe");
            configuration.AddApp(app);
            configuration.UpdateApp(app.Id, a => a.IsLocked = true);

            var reloaded = new ConfigurationService(store, new NullLogger());
            Assert.True(reloaded.Apps.Single().IsLocked,
                "a locked app must come back locked, or a crash would release the lock");
        });

        Test.Case(suite, "Settings round-trip through the store", () =>
        {
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            configuration.UpdateSettings(s =>
            {
                s.AutoLockOnIdle = true;
                s.IdleMinutes = 3;
                s.ExitProtection = ExitProtectionMode.AlwaysOn;
            });

            var reloaded = new ConfigurationService(store, new NullLogger());
            Assert.True(reloaded.Settings.AutoLockOnIdle, "the idle flag must persist");
            Assert.Equal(3, reloaded.Settings.IdleMinutes, "the idle threshold must persist");
            Assert.Equal(ExitProtectionMode.AlwaysOn, reloaded.Settings.ExitProtection,
                "the exit policy must persist");
        });

        Test.Case(suite, "FindByPath normalises the path before comparing", () =>
        {
            var configuration = new ConfigurationService(new InMemoryStateStore(), new NullLogger());
            configuration.AddApp(NewApp("VLC", @"C:\Program Files\VideoLAN\VLC\vlc.exe"));

            Assert.NotNull(configuration.FindByPath(@"c:\program files\videolan\vlc\VLC.EXE"),
                "lookup must be case-insensitive");
            Assert.Null(configuration.FindByPath(@"C:\Other\vlc.exe"), "a different path is a different app");
        });
    }

    // =====================================================================
    // LockManager - the orchestration rules
    // =====================================================================
    private static void RegisterLockManagerTests()
    {
        const string suite = "LockManager";

        Test.Case(suite, "Locking an app conceals every one of its windows", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0x1001, 100, "Ventana 1");
            harness.AddWindow(0x1002, 100, "Ventana 2");

            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(2, harness.Concealer.ConcealCalls.Count, "both windows must be hidden");
            Assert.True(harness.Configuration.FindById(app.Id)!.IsLocked, "the app must be marked locked");
            Assert.Equal(1, harness.Audit.CountOf(AuditEventType.AppLocked), "the lock must be audited");
        });

        Test.Case(suite, "Multi-process apps are matched by executable path", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");

            // One browser process owning the windows plus renderer children, as Chromium does.
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddProcess(101, @"C:\Apps\chrome.exe");
            harness.AddProcess(102, @"C:\Apps\chrome.exe");
            harness.AddProcess(200, @"C:\Apps\notepad.exe");
            harness.AddWindow(0x2001, 100, "Chrome");
            harness.AddWindow(0x2002, 200, "Notepad");

            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(1, harness.Concealer.ConcealCalls.Count, "only Chrome's window may be hidden");
            Assert.Equal(new IntPtr(0x2001), harness.Concealer.ConcealCalls[0], "Notepad must be untouched");
        });

        Test.Case(suite, "Unlocking restores exactly the windows that were concealed", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0x3001, 100, "Ventana");

            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(1, harness.Concealer.RestoreCalls.Count, "the window must be restored");
            Assert.False(harness.Configuration.FindById(app.Id)!.IsLocked, "the app must no longer be locked");
        });

        Test.Case(suite, "A window that reappears is concealed again (Alt+Tab / Task Manager)", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0x4001, 100, "Ventana");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.Concealer.SimulateReappearance(new IntPtr(0x4001));
            harness.Tracker.Raise(new IntPtr(0x4001), WindowEventKind.Foreground);

            Assert.Equal(1, harness.Concealer.ReconcealCalls.Count,
                "the watchdog must re-impose concealment");
        });

        Test.Case(suite, "A window that is still hidden is not re-concealed pointlessly", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0x5001, 100, "Ventana");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.Tracker.Raise(new IntPtr(0x5001), WindowEventKind.Shown);

            Assert.Equal(0, harness.Concealer.ReconcealCalls.Count,
                "no work should happen when nothing is exposed");
        });

        Test.Case(suite, "A new window of a locked app is concealed on sight", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0x6001, 100, "Principal");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            // A dialog or popup appears afterwards.
            harness.AddWindow(0x6002, 100, "Diálogo");
            harness.Tracker.Raise(new IntPtr(0x6002), WindowEventKind.Created);

            Assert.Equal(2, harness.Concealer.ConcealCalls.Count, "the new window must be hidden too");
        });

        Test.Case(suite, "Windows of an unprotected app are never touched", () =>
        {
            var harness = new LockHarness();
            harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(300, @"C:\Apps\notepad.exe");
            harness.AddWindow(0x7001, 300, "Notepad");

            harness.Tracker.Raise(new IntPtr(0x7001), WindowEventKind.Foreground);

            Assert.Equal(0, harness.Concealer.ConcealCalls.Count, "unprotected apps must be left alone");
        });

        Test.Case(suite, "Relaunching a locked app re-applies the lock (requirement 8)", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.Configuration.UpdateApp(app.Id, a => a.IsLocked = true);
            harness.Configuration.UpdateSettings(s => s.ReLockOnRelaunch = true);

            var process = new ProcessInfo { ProcessId = 400, ExecutablePath = @"C:\Apps\chrome.exe" };
            harness.Windows.Add(new WindowInfo
            {
                Handle = new IntPtr(0x8001),
                ProcessId = 400,
                Title = "Chrome",
                IsVisible = true,
            });

            harness.Processes.RaiseStarted(process);

            Assert.True(WaitFor(() => harness.Concealer.ConcealCalls.Count > 0),
                "the relaunched window must be concealed automatically");
        });

        Test.Case(suite, "Protection disabled means the app is never locked", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.Configuration.UpdateApp(app.Id, a => a.ProtectionEnabled = false);
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0x9001, 100, "Ventana");

            harness.Manager.LockAllAsync(LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(0, harness.Concealer.ConcealCalls.Count,
                "an app with protection turned off must be skipped");
        });

        Test.Case(suite, "A failed concealment is reported as degraded, not as success", () =>
        {
            var harness = new LockHarness();
            harness.Concealer.FailConcealment = true;
            var app = harness.AddApp("Stubborn", @"C:\Apps\stubborn.exe");
            harness.AddProcess(100, @"C:\Apps\stubborn.exe");
            harness.AddWindow(0xA001, 100, "Ventana");

            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.True(harness.Manager.GetStatus(app.Id).ConcealmentDegraded,
                "the UI must be able to warn the user that concealment did not verify");
        });

        Test.Case(suite, "Elevated processes are flagged so the UI can explain the failure", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Elevated", @"C:\Apps\elevated.exe");
            harness.Processes.Add(new ProcessInfo
            {
                ProcessId = 500,
                ExecutablePath = @"C:\Apps\elevated.exe",
                IsInaccessible = true,
            });

            Assert.True(harness.Manager.GetStatus(app.Id).RequiresElevation,
                "an inaccessible process must surface as 'needs elevation'");
        });

        Test.Case(suite, "After being killed, a restarted AppLock can still restore hidden windows", () =>
        {
            // Regression: an already-hidden window has no WS_VISIBLE, so the enumerator cannot see
            // it. Without persisted mementos the second instance would have nothing to restore and
            // the user's application would stay hidden forever, PIN or no PIN.
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            var windows = new FakeWindowEnumerator();
            var processes = new FakeProcessMonitor();

            var app = NewApp("Chrome", @"C:\Apps\chrome.exe");
            configuration.AddApp(app);
            processes.Add(new ProcessInfo { ProcessId = 100, ExecutablePath = @"C:\Apps\chrome.exe" });
            windows.Add(new WindowInfo
            {
                Handle = new IntPtr(0xC001),
                ProcessId = 100,
                Title = "Chrome",
                IsVisible = true,
            });

            var firstConcealer = new FakeConcealer();
            var first = new LockManager(configuration, processes, windows, firstConcealer,
                new FakeWindowTracker(), new NullLogger(), new RecordingAuditLog(), new FakeAppLauncher());
            first.Start();
            first.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(1, configuration.FindById(app.Id)!.ConcealedWindows.Count,
                "the memento must be persisted, not just held in memory");

            // AppLock is killed: no restore, no clean shutdown.
            first.Dispose();

            // The window is now hidden, so a fresh enumerator would not report it as visible.
            windows.Remove(new IntPtr(0xC001));
            windows.Add(new WindowInfo
            {
                Handle = new IntPtr(0xC001),
                ProcessId = 100,
                Title = "Chrome",
                IsVisible = false,
            });

            var secondConcealer = new FakeConcealer();
            using var second = new LockManager(
                new ConfigurationService(store, new NullLogger()),
                processes, windows, secondConcealer,
                new FakeWindowTracker(), new NullLogger(), new RecordingAuditLog(),
                new FakeAppLauncher());
            second.Start();

            var restored = configuration.FindById(app.Id)!;
            second.UnlockAsync(new[] { restored.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(1, secondConcealer.RestoreCalls.Count,
                "the new instance must restore the window its predecessor hid");
            Assert.Equal(new IntPtr(0xC001), secondConcealer.RestoreCalls[0], "and the right one");
        });

        Test.Case(suite, "A stale persisted handle is discarded instead of restored blindly", () =>
        {
            // Windows recycles handles and PIDs. Adopting a record whose window now belongs to
            // something else would make AppLock manipulate an unrelated application's window.
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            var app = NewApp("Chrome", @"C:\Apps\chrome.exe");
            app.IsLocked = true;
            app.ConcealedWindows.Add(new ConcealedWindow
            {
                Handle = new IntPtr(0xDEAD),
                ProcessId = 999,
                AppId = app.Id,
                Title = "Ventana que ya no existe",
            });
            configuration.AddApp(app);

            var windows = new FakeWindowEnumerator();
            var processes = new FakeProcessMonitor();
            var concealer = new FakeConcealer();

            using var manager = new LockManager(configuration, processes, windows, concealer,
                new FakeWindowTracker(), new NullLogger(), new RecordingAuditLog(), new FakeAppLauncher());
            manager.Start();
            manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(0, concealer.RestoreCalls.Count,
                "a handle that no longer exists must never be acted on");
            Assert.Equal(0, configuration.FindById(app.Id)!.ConcealedWindows.Count,
                "and the stale record must be pruned");
        });

        Test.Case(suite, "EnforceNow re-imposes concealment on windows exposed while asleep", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xE001, 100, "Ventana");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            // A suspend/resume cycle restarted DWM and the window came back.
            harness.Concealer.SimulateReappearance(new IntPtr(0xE001));
            harness.Manager.EnforceNow();

            Assert.Equal(1, harness.Concealer.ReconcealCalls.Count,
                "EnforceNow must verify what it holds, not only look for new windows");
        });

        Test.Case(suite, "A burst of child processes produces exactly one PIN prompt", () =>
        {
            // Regression: Chromium starts one renderer process per tab, all sharing chrome.exe.
            // OnProcessStarted fired per process and each raised an access attempt, so opening ten
            // tabs made the user type the PIN ten times.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.Configuration.UpdateApp(app.Id, a => a.IsLocked = true);
            harness.Configuration.UpdateSettings(s =>
            {
                s.ReLockOnRelaunch = true;
                s.ShowLockScreenOnAttempt = true;
            });

            var prompts = 0;
            harness.Manager.LockedAppAccessAttempted += (_, _) => Interlocked.Increment(ref prompts);

            // The browser process owns the window; the rest are renderers with no window at all.
            harness.Windows.Add(new WindowInfo
            {
                Handle = new IntPtr(0xF001),
                ProcessId = 900,
                Title = "Chrome",
                IsVisible = true,
            });
            for (var pid = 900; pid < 910; pid++)
            {
                harness.Processes.RaiseStarted(new ProcessInfo
                {
                    ProcessId = pid,
                    ExecutablePath = @"C:\Apps\chrome.exe",
                });
            }

            Assert.True(WaitFor(() => harness.Concealer.ConcealCalls.Count > 0),
                "the browser window must still be concealed");
            Thread.Sleep(400);

            Assert.Equal(1, prompts, "ten processes must cost the user exactly one PIN prompt");
        });

        Test.Case(suite, "Repeated access attempts inside the cooldown are coalesced", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF101, 100, "Principal");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            var prompts = 0;
            harness.Manager.LockedAppAccessAttempted += (_, _) => Interlocked.Increment(ref prompts);

            // Five new windows appear at once, as a browser restoring a session does.
            for (var i = 0; i < 5; i++)
            {
                var handle = 0xF200 + i;
                harness.AddWindow(handle, 100, "Ventana " + i);
                harness.Tracker.Raise(new IntPtr(handle), WindowEventKind.Created);
            }

            Assert.Equal(6, harness.Concealer.ConcealCalls.Count, "every window must still be hidden");
            Assert.Equal(1, prompts, "but the user is asked for the PIN only once");
        });

        Test.Case(suite, "No prompt is raised for an app that was unlocked meanwhile", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF301, 100, "Principal");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            var prompts = 0;
            harness.Manager.LockedAppAccessAttempted += (_, _) => Interlocked.Increment(ref prompts);

            harness.AddWindow(0xF302, 100, "Ventana nueva");
            harness.Tracker.Raise(new IntPtr(0xF302), WindowEventKind.Created);

            Assert.Equal(0, prompts, "an unlocked app must never ask for the PIN");
        });

        Test.Case(suite, "Unlocking is not undone by the show events it causes", () =>
        {
            // Field regression, seen in a real audit log: UnlockAsync restored the windows before
            // clearing IsLocked, so the EVENT_OBJECT_SHOW that restoring produces made the watchdog
            // hide them again ~60 ms later. The user typed the PIN, saw nothing, and typed it again.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF401, 100, "Nueva pestana");
            harness.AddWindow(0xF402, 100, "YouTube");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            var concealsBefore = harness.Concealer.ConcealCalls.Count;

            // Windows really do fire their show event while the restore is still running.
            harness.Concealer.DuringRestore = record =>
                harness.Tracker.Raise(record.Handle, WindowEventKind.Shown);

            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(concealsBefore, harness.Concealer.ConcealCalls.Count,
                "unlocking must not re-hide the very windows it just restored");
            Assert.Equal(0, harness.Concealer.ReconcealCalls.Count,
                "and must not re-impose concealment either");
            Assert.False(harness.Configuration.FindById(app.Id)!.IsLocked,
                "the app must end up unlocked");
        });

        Test.Case(suite, "A window appearing just after an unlock is left alone", () =>
        {
            // Same race, one step later: the browser opens a tab moments after the unlock.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.Configuration.UpdateSettings(s => s.LockOnAppLaunch = true);
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF501, 100, "Principal");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            var before = harness.Concealer.ConcealCalls.Count;
            harness.AddWindow(0xF502, 100, "Pestana nueva");
            harness.Tracker.Raise(new IntPtr(0xF502), WindowEventKind.Created);

            Assert.Equal(before, harness.Concealer.ConcealCalls.Count,
                "LockOnAppLaunch must not re-lock an app the user just unlocked");
            Assert.False(harness.Configuration.FindById(app.Id)!.IsLocked, "and it stays unlocked");
        });

        Test.Case(suite, "An in-flight relaunch lock gives up when the user unlocks", () =>
        {
            // Field regression: launching a locked app starts a task that polls for its window for
            // up to 1.5 s. If the user unlocked while that task was running, it re-hid the windows
            // the unlock had just restored and silently set IsLocked back to true - so the PIN had
            // to be entered twice.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.Configuration.UpdateApp(app.Id, a => a.IsLocked = true);
            harness.Configuration.UpdateSettings(s => s.ReLockOnRelaunch = true);

            // The process starts but its window does not exist yet, so the task keeps polling.
            harness.Processes.RaiseStarted(new ProcessInfo
            {
                ProcessId = 700,
                ExecutablePath = @"C:\Apps\chrome.exe",
            });

            // The user unlocks while that task is still looping.
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            // Now the window finally appears - the abandoned task must not grab it.
            harness.AddWindow(0xF601, 700, "Ventana tardia");
            Thread.Sleep(1800);

            Assert.Equal(0, harness.Concealer.ConcealCalls.Count,
                "the abandoned relaunch task must not conceal anything");
            Assert.False(harness.Configuration.FindById(app.Id)!.IsLocked,
                "and must not silently re-lock the app behind the user");
        });

        Test.Case(suite, "A window opened while locked is discarded on unlock", () =>
        {
            // The fallback path: with the immediate block off, a window born under lock survives
            // hidden and is thrown away at unlock rather than surfacing as a stray blank tab.
            var harness = new LockHarness();
            harness.Configuration.UpdateSettings(s => s.BlockNewWindowsWhileLocked = false);
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF701, 100, "Ventana real");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            // The user clicks the icon; the browser opens a blank window that we hide at once.
            harness.AddWindow(0xF702, 100, "Nueva pestana");
            harness.Tracker.Raise(new IntPtr(0xF702), WindowEventKind.Created);

            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(2, harness.Concealer.RestoreCalls.Count,
                "both windows are restored first, so a refused close never strands one hidden");
            Assert.Equal(1, harness.Concealer.CloseRequests.Count, "exactly one window is discarded");
            Assert.Equal(new IntPtr(0xF702), harness.Concealer.CloseRequests[0],
                "and it is the one born during the lock, never the user's real window");
        });

        static bool Wait(Func<bool> until, int timeoutMs)
        {
            var deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                if (until())
                    return true;
                Thread.Sleep(50);
            }

            return false;
        }

        Test.Case(suite, "A locked application cannot open a new window at all", () =>
        {
            // The point of the whole feature: clicking a locked application's icon should achieve
            // nothing. Concealing was not enough - the launch still happened and an empty window
            // sat waiting for the unlock.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF701, 100, "Ventana real");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.AddWindow(0xF702, 100, "Nueva pestana");
            harness.Tracker.Raise(new IntPtr(0xF702), WindowEventKind.Created);

            // The close is posted from a background task; give it room to land.
            Assert.True(Wait(() => harness.Concealer.CloseRequests.Count == 1, 3000),
                "the window opened while locked is closed straight away, not kept hidden");

            Assert.Equal(new IntPtr(0xF702), harness.Concealer.CloseRequests[0],
                "and it is that window, never the one the user already had");

            // The record is dropped only after the application has been given its moment to obey,
            // so wait for that rather than for the request that starts it.
            Assert.True(Wait(() => harness.Configuration.FindById(app.Id)?.ConcealedWindows.Count == 1, 3000),
                "once it is gone, AppLock stops tracking it");

            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(1, harness.Concealer.RestoreCalls.Count,
                "only the real window comes back; the turned-away one is already gone");
            Assert.Equal(1, harness.Concealer.CloseRequests.Count,
                "and it is not asked to close a second time at unlock");
        });

        Test.Case(suite, "Unlocking reopens an application whose launch was refused", () =>
        {
            // The case the user hit: the application was NOT running, they clicked its icon,
            // AppLock closed the window that opened, and then the PIN revealed nothing at all -
            // there was nothing left to reveal. Unlocking has to finish what the click started.
            var harness = new LockHarness();
            var app = harness.AddApp("Bloc", @"C:\Windows\System32
otepad.exe");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            // It starts, shows a window, and the window is turned away.
            harness.AddProcess(100, @"C:\Windows\System32
otepad.exe");
            harness.AddWindow(0xD001, 100, "Sin titulo");
            harness.Tracker.Raise(new IntPtr(0xD001), WindowEventKind.Created);

            // Waiting for the audit entry, not for the close request: the request is only the
            // first step, and the note that a launch was blocked is written once the window has
            // actually gone. Unlocking before that would be racing the very thing under test.
            Assert.True(Wait(() => harness.Audit.CountOf(AuditEventType.WindowDiscarded) == 1, 4000),
                "the launch is refused");

            // ...and with it the process, exactly as a single-window application would.
            harness.RemoveProcess(100);

            var before = harness.Launcher.Started.Count;
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(before + 1, harness.Launcher.Started.Count,
                "the PIN opens the application the user was trying to open");
            Assert.Equal(@"C:\Windows\System32
otepad.exe", harness.Launcher.Started[^1],
                "and it is that application, started from its own executable");
        });

        Test.Case(suite, "Unlocking does not start a second copy of something already running", () =>
        {
            // If windows came back, the user already has what they asked for. Starting another copy
            // of a browser on top of the one that just reappeared would be its own bug.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xD101, 100, "Correo");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.AddWindow(0xD102, 100, "Nueva pestana");
            harness.Tracker.Raise(new IntPtr(0xD102), WindowEventKind.Created);
            Assert.True(Wait(() => harness.Audit.CountOf(AuditEventType.WindowDiscarded) == 1, 4000),
                "refused");

            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(0, harness.Launcher.Started.Count,
                "the real window came back, so there is nothing to start");
        });

        Test.Case(suite, "An ordinary unlock never starts anything", () =>
        {
            // No blocked launch, no reopening. Unlocking from the tray or the chooser must not
            // resurrect an application the user closed themselves.
            var harness = new LockHarness();
            var app = harness.AddApp("Bloc", @"C:\Windows\System32
otepad.exe");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(0, harness.Launcher.Started.Count,
                "unlocking is not the same as launching");
        });

        Test.Case(suite, "The process is never touched, only the window", () =>
        {
            // "Hide it, do not kill it" is the premise of the product. Turning a window away must
            // not become a way of shutting the application down.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF701, 100, "Reproduciendo musica");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.AddWindow(0xF702, 100, "Nueva pestana");
            harness.Tracker.Raise(new IntPtr(0xF702), WindowEventKind.Created);
            Assert.True(Wait(() => harness.Concealer.CloseRequests.Count == 1, 3000), "the new window is closed");

            Assert.False(harness.Concealer.CloseRequests.Contains(new IntPtr(0xF701)),
                "the window that was already there is left alone");
            Assert.Equal(1, harness.Concealer.CloseRequests.Count,
                "one window asked to go, and nothing else - the process is never touched, so "
                + "whatever it was playing keeps playing");
        });

        Test.Case(suite, "An application that refuses to close keeps its window hidden", () =>
        {
            // Some applications ask "close 3 tabs?" instead of obeying. The safe answer is the old
            // behaviour: stay hidden, be dealt with at unlock. Never leave it visible.
            var harness = new LockHarness();
            harness.Concealer.RefuseClose = true;
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF701, 100, "Ventana real");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.AddWindow(0xF702, 100, "Nueva pestana");
            harness.Tracker.Raise(new IntPtr(0xF702), WindowEventKind.Created);
            Thread.Sleep(1200);

            Assert.Equal(2, harness.Concealer.ConcealCalls.Count,
                "the stubborn window is still concealed rather than left on screen");
        });

        // Logging off, shutting down, restarting, sleeping: the manager sees two reasons.
        var LeavingReasons = new[] { LockReason.SessionEnding, LockReason.SystemSuspending };

        Test.Case(suite, "Leaving the machine locks everything that was open", () =>
        {
            // Logging off, shutting down, restarting, sleeping: four ways of walking away, one
            // requirement. What matters is that the state says "locked" before the machine goes,
            // because that is what the next session reads.
            foreach (var reason in LeavingReasons)
            {
                var harness = new LockHarness();
                var chrome = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
                var vlc = harness.AddApp("VLC", @"C:\Apps\vlc.exe");
                harness.AddProcess(100, @"C:\Apps\chrome.exe");
                harness.AddProcess(200, @"C:\Apps\vlc.exe");
                harness.AddWindow(0xE001, 100, "Correo");
                harness.AddWindow(0xE002, 200, "Reproduciendo");

                harness.Manager.LockAllAsync(reason).GetAwaiter().GetResult();

                Assert.True(harness.Configuration.FindById(chrome.Id)!.IsLocked,
                    $"{reason}: the first application is locked");
                Assert.True(harness.Configuration.FindById(vlc.Id)!.IsLocked,
                    $"{reason}: and so is the second");
                Assert.Equal(2, harness.Concealer.ConcealCalls.Count,
                    $"{reason}: both windows are hidden");
                Assert.Equal(0, harness.Concealer.CloseRequests.Count,
                    $"{reason}: and nothing is closed - the applications keep running");
            }
        });

        Test.Case(suite, "What was locked before leaving survives to the next session", () =>
        {
            // The whole point: come back to a machine that is still hidden. State goes through the
            // store, so this reloads from it rather than trusting the object in memory.
            var store = new InMemoryStateStore();
            var harness = new LockHarness(store);
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xE001, 100, "Correo");

            harness.Manager.LockAllAsync(LockReason.SessionEnding).GetAwaiter().GetResult();

            var afterReboot = new ConfigurationService(store, new NullLogger());
            Assert.True(afterReboot.FindById(app.Id)!.IsLocked,
                "the lock is on disk before the machine goes, not only in memory");
        });

        Test.Case(suite, "An application that is not running can still be locked", () =>
        {
            // The useful case, and the one that used to be refused: nothing is open, and the lock
            // is what stops it being opened. There are no windows to conceal and that is fine -
            // the lock is a decision, not an operation on windows.
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");

            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.True(harness.Configuration.FindById(app.Id)!.IsLocked,
                "it is locked even with nothing to hide");
            Assert.Equal(0, harness.Concealer.ConcealCalls.Count, "and nothing was concealed");
            Assert.True(harness.Audit.CountOf(AuditEventType.AppLocked) > 0, "and it is recorded");
        });

        Test.Case(suite, "Locking everything does not skip what is closed", () =>
        {
            var harness = new LockHarness();
            var open = harness.AddApp("VLC", @"C:\Apps\vlc.exe");
            var closed = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\vlc.exe");
            harness.AddWindow(0xC001, 100, "Reproduciendo");

            harness.Manager.LockAllAsync(LockReason.Manual).GetAwaiter().GetResult();

            Assert.True(harness.Configuration.FindById(open.Id)!.IsLocked, "the open one is locked");
            Assert.True(harness.Configuration.FindById(closed.Id)!.IsLocked,
                "and so is the one that was not running");
        });

        Test.Case(suite, "Windows that predate the lock are never discarded", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF801, 100, "Ventana real");
            harness.AddWindow(0xF802, 100, "Otra ventana real");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(0, harness.Concealer.CloseRequests.Count,
                "the user's own windows must come back untouched");
        });

        Test.Case(suite, "Discarding can be turned off", () =>
        {
            var harness = new LockHarness();
            harness.Configuration.UpdateSettings(s => s.BlockNewWindowsWhileLocked = false);
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.Configuration.UpdateSettings(s => s.DiscardWindowsOpenedWhileLocked = false);
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xF901, 100, "Ventana real");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.AddWindow(0xF902, 100, "Nueva pestana");
            harness.Tracker.Raise(new IntPtr(0xF902), WindowEventKind.Created);
            harness.Manager.UnlockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            Assert.Equal(0, harness.Concealer.CloseRequests.Count, "the setting is honoured");
            Assert.Equal(2, harness.Concealer.RestoreCalls.Count, "both windows simply come back");
        });

        Test.Case(suite, "Disposing the manager leaves locked windows concealed (fail-secure)", () =>
        {
            var harness = new LockHarness();
            var app = harness.AddApp("Chrome", @"C:\Apps\chrome.exe");
            harness.AddProcess(100, @"C:\Apps\chrome.exe");
            harness.AddWindow(0xB001, 100, "Ventana");
            harness.Manager.LockAsync(new[] { app.Id }, LockReason.Manual).GetAwaiter().GetResult();

            harness.Manager.Dispose();

            Assert.Equal(0, harness.Concealer.RestoreCalls.Count,
                "killing AppLock must not be a way to reveal locked applications");
            Assert.True(harness.Configuration.FindById(app.Id)!.IsLocked,
                "the persisted state must still say locked so the next start re-adopts it");
        });
    }

    // =====================================================================
    // Locked-apps overlay
    // =====================================================================
    private static void RegisterOverlayTests()
    {
        const string suite = "LockOverlay";

        static IReadOnlyList<AppLock.App.ViewModels.LockBubbleViewModel> Build(int lockedCount, int slots)
        {
            var apps = Enumerable.Range(1, lockedCount)
                .Select(i => new ProtectedApp { DisplayName = $"App {i:00}", ExecutablePath = $@"C:{i}.exe" })
                .ToArray();
            return AppLock.App.ViewModels.LockOverlayViewModel.BuildBubbles(apps, slots, _ => null);
        }

        Test.Case(suite, "Fewer apps than slots means one bubble each and no counter", () =>
        {
            var bubbles = Build(lockedCount: 3, slots: 5);
            Assert.Equal(3, bubbles.Count, "three locked apps, three bubbles");
            Assert.False(bubbles.Any(b => b.IsOverflow), "no overflow counter is needed");
        });

        Test.Case(suite, "Exactly five apps fill the primary slots without a counter", () =>
        {
            var bubbles = Build(lockedCount: 5, slots: 5);
            Assert.Equal(5, bubbles.Count, "five slots, five bubbles");
            Assert.False(bubbles.Any(b => b.IsOverflow), "a counter would be misleading here");
        });

        Test.Case(suite, "Six apps render as five icons plus a sixth +1 bubble", () =>
        {
            // The requirement is five primary slots PLUS a counter, so six circles - not five
            // circles one of which is the counter.
            var bubbles = Build(lockedCount: 6, slots: 5);
            Assert.Equal(6, bubbles.Count, "five icons and one counter");
            Assert.Equal(5, bubbles.Count(b => !b.IsOverflow), "the five primary slots stay filled");
            Assert.Equal("+1", bubbles[^1].DisplayName, "the counter shows how many did not fit");
        });

        Test.Case(suite, "Many apps collapse into a single counter", () =>
        {
            var bubbles = Build(lockedCount: 12, slots: 5);
            Assert.Equal(6, bubbles.Count, "never more than slots + 1 bubbles");
            Assert.Equal("+7", bubbles[^1].DisplayName, "12 locked - 5 shown = 7 hidden");
        });

        Test.Case(suite, "The counter tooltip names the apps it hides", () =>
        {
            var bubbles = Build(lockedCount: 7, slots: 5);
            var overflow = bubbles[^1];
            Assert.True(overflow.ToolTip.Contains("App 06", StringComparison.Ordinal)
                        && overflow.ToolTip.Contains("App 07", StringComparison.Ordinal),
                "hovering the counter must reveal what it stands for");
        });

        Test.Case(suite, "Bubbles are ordered by name so they do not jump around", () =>
        {
            var apps = new[]
            {
                new ProtectedApp { DisplayName = "Zoom", ExecutablePath = @"C:\z.exe" },
                new ProtectedApp { DisplayName = "Chrome", ExecutablePath = @"C:\c.exe" },
                new ProtectedApp { DisplayName = "Spotify", ExecutablePath = @"C:\s.exe" },
            };
            var bubbles = AppLock.App.ViewModels.LockOverlayViewModel.BuildBubbles(apps, 5, _ => null);
            Assert.Equal("Chrome", bubbles[0].DisplayName, "alphabetical, not insertion order");
            Assert.Equal("Zoom", bubbles[2].DisplayName, "alphabetical, not insertion order");
        });

        Test.Case(suite, "A bubble without an icon still identifies its app", () =>
        {
            var bubbles = Build(lockedCount: 1, slots: 5);
            Assert.False(bubbles[0].HasIcon, "this app has no extractable icon");
            Assert.NotEqual(string.Empty, bubbles[0].Initials, "a monogram stands in for it");
        });
    }

    // =====================================================================
    // Guardian clean-exit signalling
    // =====================================================================
    private static void RegisterGuardianTests()
    {
        const string suite = "Guardian";

        static string FreshName() =>
            @"Local\AppLock.Tests.CleanExit." + Guid.NewGuid().ToString("N");

        Test.Case(suite, "A clean exit is still visible after the app process is gone", () =>
        {
            // Field regression: the user chose Exit, typed the PIN, and the watchdog relaunched
            // AppLock anyway - twice. With the watchdog on, quitting was impossible.
            var name = FreshName();

            using var watchdog = new AppLock.Core.SystemIntegration.CleanExitSignal(name);
            Assert.False(watchdog.IsSignalled, "nothing has been signalled yet");

            // The application signals a deliberate shutdown and then exits, closing its handle.
            var app = new AppLock.Core.SystemIntegration.CleanExitSignal(name);
            app.Signal();
            app.Dispose();

            Assert.True(watchdog.IsSignalled,
                "the watchdog must still see the flag once the app has exited");
        });

        Test.Case(suite, "The flag evaporates when nobody holds it (the original defect)", () =>
        {
            // Documents WHY the watchdog must open the event before waiting: a named kernel object
            // is destroyed with its last handle, so checking afterwards found nothing.
            var name = FreshName();

            using (var app = new AppLock.Core.SystemIntegration.CleanExitSignal(name))
                app.Signal();

            Assert.False(EventWaitHandle.TryOpenExisting(name, out _),
                "with no handle held the event no longer exists, which is what made a clean exit "
                + "look like a crash");
        });

        Test.Case(suite, "Opening an existing signal does not clear it", () =>
        {
            var name = FreshName();

            using var first = new AppLock.Core.SystemIntegration.CleanExitSignal(name);
            first.Signal();

            using var second = new AppLock.Core.SystemIntegration.CleanExitSignal(name);
            Assert.True(second.IsSignalled,
                "a second holder must not reset the flag by opening it");
        });

        Test.Case(suite, "Reset clears a stale signal from an earlier generation", () =>
        {
            var name = FreshName();

            using var watchdog = new AppLock.Core.SystemIntegration.CleanExitSignal(name);
            watchdog.Signal();

            using var restarted = new AppLock.Core.SystemIntegration.CleanExitSignal(name);
            restarted.Reset();

            Assert.False(watchdog.IsSignalled,
                "a new generation starts from a clean slate, so a leftover signal cannot suppress "
                + "a legitimate restart");
        });
    }

    // =====================================================================
    // Global shortcut
    // =====================================================================
    private static void RegisterHotKeyTests()
    {
        const string suite = "HotKey";

        Test.Case(suite, "The default shortcut is Ctrl + Alt + period", () =>
        {
            // Which is what Ctrl + AltGr + "." produces: Windows delivers AltGr as Ctrl+Alt, so
            // there is no third modifier to record.
            var hotKey = HotKeyDefinition.DefaultUnlockPicker();

            Assert.True(hotKey.Control, "Ctrl is part of it");
            Assert.True(hotKey.Alt, "Alt is part of it - AltGr supplies both Ctrl and Alt");
            Assert.False(hotKey.Shift, "Shift is not");
            Assert.Equal(HotKeyDefinition.VkOemPeriod, hotKey.VirtualKey, "and the key is the period");
            Assert.True(hotKey.IsValid, "the default must be registrable");
        });

        Test.Case(suite, "A shortcut without modifiers is rejected", () =>
        {
            // Registering a bare key would swallow that keystroke across the whole desktop.
            var bare = new HotKeyDefinition { VirtualKey = HotKeyDefinition.VkOemPeriod };
            Assert.False(bare.IsValid, "a lone key is not an acceptable global shortcut");

            var empty = new HotKeyDefinition { Control = true };
            Assert.False(empty.IsValid, "modifiers alone are not a shortcut either");
        });

        Test.Case(suite, "Modifier flags match what RegisterHotKey expects", () =>
        {
            const uint modAlt = 0x0001, modControl = 0x0002, modShift = 0x0004,
                       modWin = 0x0008, modNoRepeat = 0x4000;

            var flags = new HotKeyDefinition
            {
                Control = true, Alt = true, Shift = true, Windows = true,
                VirtualKey = HotKeyDefinition.VkOemPeriod,
            }.ToModifierFlags();

            Assert.Equal(modControl | modAlt | modShift | modWin | modNoRepeat, flags,
                "every modifier plus MOD_NOREPEAT, so holding the keys fires once");

            Assert.Equal(modControl | modAlt | modNoRepeat,
                HotKeyDefinition.DefaultUnlockPicker().ToModifierFlags(), "and nothing extra");
        });

        Test.Case(suite, "A shortcut reads back the way the user typed it", () =>
        {
            var text = AppLock.Core.SystemIntegration.HotKeyFormatter.Describe(
                HotKeyDefinition.DefaultUnlockPicker());

            Assert.True(text.StartsWith("Ctrl + Alt + ", StringComparison.Ordinal),
                "expected a readable Ctrl + Alt prefix, got: " + text);
            Assert.False(text.Contains("0x", StringComparison.Ordinal),
                "the key must resolve to a character, not a raw code: " + text);
        });

        Test.Case(suite, "An unassigned shortcut says so", () =>
        {
            Assert.Equal("Sin asignar",
                AppLock.Core.SystemIntegration.HotKeyFormatter.Describe(new HotKeyDefinition()),
                "an empty definition must not render as a broken key name");
            Assert.Equal("Sin asignar",
                AppLock.Core.SystemIntegration.HotKeyFormatter.Describe(null),
                "and neither must null");
        });

        Test.Case(suite, "Named keys are spelled out, function keys numbered", () =>
        {
            Assert.Equal("F5", AppLock.Core.SystemIntegration.HotKeyFormatter.DescribeKey(0x74),
                "function keys read as F<n>");
            Assert.Equal("Esc", AppLock.Core.SystemIntegration.HotKeyFormatter.DescribeKey(0x1B),
                "keys with no character get a name");
        });

        Test.Case(suite, "The shortcut survives a save and reload", () =>
        {
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            configuration.UpdateSettings(s => s.UnlockHotKey = new HotKeyDefinition
            {
                Control = true,
                Shift = true,
                VirtualKey = 0x55,
            });

            var reloaded = new ConfigurationService(store, new NullLogger()).Settings.UnlockHotKey;
            Assert.NotNull(reloaded, "the shortcut must persist");
            Assert.True(reloaded!.Control && reloaded.Shift && !reloaded.Alt, "modifiers round-trip");
            Assert.Equal(0x55u, reloaded.VirtualKey, "and so does the key");
        });
    }

    // =====================================================================
    // Unlock picker
    // =====================================================================
    private static void RegisterUnlockPickerTests()
    {
        const string suite = "UnlockPicker";

        static ProtectedApp App(string name, bool locked) => new()
        {
            DisplayName = name,
            ExecutablePath = @"C:\apps\" + name + ".exe",
            IsLocked = locked,
        };

        Test.Case(suite, "Only locked applications are offered", () =>
        {
            var rows = AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                new[] { App("Chrome", true), App("Spotify", false), App("VLC", true) },
                _ => null, _ => 1);

            Assert.Equal(2, rows.Count, "an unlocked app has nothing to unlock");
            Assert.False(rows.Any(r => r.DisplayName == "Spotify"), "and must not be listed");
        });

        Test.Case(suite, "Rows are alphabetical", () =>
        {
            var rows = AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                new[] { App("Zoom", true), App("Chrome", true) }, _ => null, _ => 1);

            Assert.Equal("Chrome", rows[0].DisplayName, "so the list does not reshuffle each time");
        });

        Test.Case(suite, "Each row says how much is hidden", () =>
        {
            var one = AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                new[] { App("Chrome", true) }, _ => null, _ => 1);
            Assert.Equal("1 ventana oculta", one[0].Detail, "singular reads naturally");

            var many = AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                new[] { App("Chrome", true) }, _ => null, _ => 4);
            Assert.Equal("4 ventanas ocultas", many[0].Detail, "and so does plural");
        });

        Test.Case(suite, "With nothing locked the picker says so instead of looking broken", () =>
        {
            var vm = new AppLock.App.ViewModels.UnlockPickerViewModel(
                AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                    new[] { App("Chrome", false) }, _ => null, _ => 0));

            Assert.False(vm.HasApps, "there is nothing to show");
            Assert.Equal("Nada bloqueado", vm.Title, "and the title admits it");
            Assert.False(vm.CanUnlockAll, "'unlock everything' would be meaningless");
        });

        Test.Case(suite, "Unlock-all appears only when it saves the user work", () =>
        {
            var single = new AppLock.App.ViewModels.UnlockPickerViewModel(
                AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                    new[] { App("Chrome", true) }, _ => null, _ => 1));
            Assert.False(single.CanUnlockAll, "with one app it is just a duplicate button");

            var several = new AppLock.App.ViewModels.UnlockPickerViewModel(
                AppLock.App.ViewModels.UnlockPickerViewModel.BuildRows(
                    new[] { App("Chrome", true), App("VLC", true) }, _ => null, _ => 1));
            Assert.True(several.CanUnlockAll, "with several it is worth offering");
        });
    }

    // =====================================================================
    // Theming
    // =====================================================================
    private static void RegisterThemeTests()
    {
        const string suite = "Theme";

        static double Relative(System.Windows.Media.Color c)
        {
            static double Channel(byte v)
            {
                var s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }

        static double Contrast(System.Windows.Media.Color a, System.Windows.Media.Color b)
        {
            var la = Relative(a);
            var lb = Relative(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        var themes = new (string Name, AppLock.App.Services.ThemePalette Palette)[]
        {
            ("dark", AppLock.App.Services.ThemePalette.Dark),
            ("light", AppLock.App.Services.ThemePalette.Light),
        };

        Test.Case(suite, "Every text pairing in both themes clears WCAG AA", () =>
        {
            // Pastel is easy to get wrong: the colours that look best on a designer's screen are
            // usually the ones nobody can read. Rather than spot-check, this walks every foreground
            // the product actually puts on every background it puts it on.
            foreach (var (name, p) in themes)
            {
                var pairs = new (string What, System.Windows.Media.Color Fg, System.Windows.Media.Color Bg)[]
                {
                    ("body text on the page", p.Text, p.Background),
                    ("body text on a card", p.Text, p.Surface),
                    ("secondary text on the page", p.MutedText, p.Background),
                    ("secondary text on a card", p.MutedText, p.Surface),
                    ("a filled button's label", p.OnAccent, p.Accent),
                    ("\"locked\" on the page", p.Locked, p.Background),
                    ("\"locked\" on a card", p.Locked, p.Surface),
                    ("\"protected\" on the page", p.Safe, p.Background),
                    ("\"protected\" on a card", p.Safe, p.Surface),
                    ("an error message", p.Danger, p.Background),
                    ("\"locked\" inside its own chip", p.Locked, p.LockedFill),
                    ("\"protected\" inside its own chip", p.Safe, p.SafeFill),
                };

                foreach (var (what, fg, bg) in pairs)
                {
                    var ratio = Contrast(fg, bg);
                    Assert.True(ratio >= 4.5,
                        $"{name} theme: {what} measures {ratio:F2}:1, below the 4.5:1 minimum");
                }
            }
        });

        Test.Case(suite, "The state colours are told apart by hue, not only by brightness", () =>
        {
            // The previous design carried meaning in brightness alone. Now that there is colour,
            // "held" and "watched" must not collapse into the same tone for anyone reading quickly.
            foreach (var (name, p) in themes)
            {
                var gap = Math.Abs(Relative(p.Locked) - Relative(p.Safe));
                Assert.True(gap < 0.25,
                    $"{name} theme: locked and protected differ mostly in brightness ({gap:F2}); "
                    + "they are meant to differ in hue");
                Assert.False(p.Locked == p.Safe, $"{name} theme: the two states share a colour");
            }
        });

        Test.Case(suite, "The two themes are genuinely different", () =>
        {
            var dark = AppLock.App.Services.ThemePalette.Dark;
            var light = AppLock.App.Services.ThemePalette.Light;

            Assert.True(Relative(light.Background) > Relative(dark.Background),
                "the light theme must actually be lighter");
            Assert.True(Relative(light.Text) < Relative(light.Background),
                "and its ink darker than its paper");
            Assert.True(Relative(dark.Text) > Relative(dark.Background),
                "while the dark theme's ink is lighter than its page");
        });

        Test.Case(suite, "Surfaces are separable from the page behind them", () =>
        {
            // A card that measures the same as the page is not a card. 1.08:1 is about the point
            // where the edge stops being visible on an ordinary office monitor.
            foreach (var (name, p) in themes)
            {
                var ratio = Contrast(p.Surface, p.Background);
                Assert.True(ratio >= 1.08,
                    $"{name} theme: cards sit at {ratio:F2}:1 against the page and vanish into it");
            }
        });

        Test.Case(suite, "The indicator's settings persist, corner included", () =>
        {
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());

            Assert.Equal(OverlayCorner.TopLeft, configuration.Settings.LockOverlayCorner, "default corner");
            Assert.Equal(44, configuration.Settings.LockOverlayBubbleSize, "default bubble size");
            Assert.Equal(5, configuration.Settings.LockOverlayMaxBubbles, "default bubble count");

            configuration.UpdateSettings(s =>
            {
                s.LockOverlayCorner = OverlayCorner.BottomRight;
                s.LockOverlayBubbleSize = 68;
                s.LockOverlayMaxBubbles = 3;
                s.LockOverlayOpacity = 0.8;
            });

            var reloaded = new ConfigurationService(store, new NullLogger()).Settings;
            Assert.Equal(OverlayCorner.BottomRight, reloaded.LockOverlayCorner, "corner survives a reload");
            Assert.Equal(68, reloaded.LockOverlayBubbleSize, "so does the size");
            Assert.Equal(3, reloaded.LockOverlayMaxBubbles, "and the count");
            Assert.True(Math.Abs(reloaded.LockOverlayOpacity - 0.8) < 0.001, "and the opacity");
        });

        Test.Case(suite, "Everything inside a bubble follows its size", () =>
        {
            var model = new AppLock.App.ViewModels.LockOverlayViewModel { BubbleSize = 44 };
            var smallIcon = model.IconSize;
            var smallText = model.InitialsFontSize;

            model.BubbleSize = 68;

            Assert.True(model.IconSize > smallIcon, "a bigger bubble carries a bigger icon");
            Assert.True(model.InitialsFontSize > smallText, "and bigger initials");
            Assert.True(model.IconSize < model.BubbleSize,
                "the icon has to stay inside the ring, not cover it");
            Assert.True(Math.Abs(model.PillCornerRadius.TopLeft - ((68 / 2.0) + 6)) < 0.001,
                "the pill stays a stadium shape rather than a rounded rectangle");
        });

        Test.Case(suite, "The bubble count drives when the counter appears", () =>
        {
            // The setting is the number of icons shown; the counter is extra, not one of them.
            var apps = Enumerable.Range(0, 8)
                .Select(i => new ProtectedApp { DisplayName = "App" + i, IsLocked = true })
                .ToArray();

            int[] counts = [1, 3, 5];
            foreach (var max in counts)
            {
                var bubbles = AppLock.App.ViewModels.LockOverlayViewModel.BuildBubbles(apps, max, _ => null);
                Assert.Equal(max + 1, bubbles.Count, $"{max} icons plus one counter");
                Assert.True(bubbles[^1].IsOverflow, "the last one is the counter");
                Assert.Equal("+" + (8 - max), bubbles[^1].DisplayName, "and it counts what is missing");
            }
        });

        Test.Case(suite, "The theme choice persists", () =>
        {
            var store = new InMemoryStateStore();
            var configuration = new ConfigurationService(store, new NullLogger());
            Assert.Equal(AppTheme.Dark, configuration.Settings.Theme, "dark is the default");

            configuration.UpdateSettings(s => s.Theme = AppTheme.Light);
            Assert.Equal(AppTheme.Light,
                new ConfigurationService(store, new NullLogger()).Settings.Theme,
                "and the choice survives a reload");
        });

        Test.Case(suite, "The four shortcuts are valid and none collides", () =>
        {
            var unlock = HotKeyDefinition.DefaultUnlockPicker();
            var lockCurrent = HotKeyDefinition.DefaultLockCurrent();
            var lockAll = HotKeyDefinition.DefaultLockAll();
            var unlockAll = HotKeyDefinition.DefaultUnlockAll();

            var all = new[] { unlock, lockCurrent, lockAll, unlockAll };
            Assert.Equal(all.Length, all.Select(AppLock.Core.SystemIntegration.HotKeyFormatter.Describe).Distinct().Count(),
                "no two shortcuts may resolve to the same combination");

            foreach (var (name, key) in new[]
                     {
                         ("unlock picker", unlock), ("lock current", lockCurrent),
                         ("lock all", lockAll), ("unlock all", unlockAll),
                     })
            {
                Assert.True(key.IsValid, $"the {name} shortcut must be registrable out of the box");
                Assert.True(key.Control && key.Alt, $"the {name} shortcut shares the Ctrl+Alt gesture");
            }

            Assert.Equal(HotKeyDefinition.VkOemComma, lockCurrent.VirtualKey, "comma, next to the period");
            Assert.Equal(HotKeyDefinition.VkL, lockAll.VirtualKey, "L for lock");
            Assert.Equal(HotKeyDefinition.VkU, unlockAll.VirtualKey, "U for unlock");

            Assert.False(unlock.Equals(lockCurrent), "unlock and lock-current must differ");
            Assert.False(unlock.Equals(lockAll), "unlock and lock-all must differ");
            Assert.False(lockCurrent.Equals(lockAll), "the two locking shortcuts must differ");
        });

        Test.Case(suite, "A half-pressed combination reads as what is held so far", () =>
        {
            Assert.Equal("Ctrl + …",
                AppLock.Core.SystemIntegration.HotKeyFormatter.DescribeInProgress(true, false, false, false),
                "one modifier down");
            Assert.Equal("Ctrl + Alt + …",
                AppLock.Core.SystemIntegration.HotKeyFormatter.DescribeInProgress(true, true, false, false),
                "two modifiers down, in the same order the finished combination uses");
            Assert.Equal("Ctrl + Alt + Mayús + …",
                AppLock.Core.SystemIntegration.HotKeyFormatter.DescribeInProgress(true, true, true, false),
                "three");
            Assert.Equal(string.Empty,
                AppLock.Core.SystemIntegration.HotKeyFormatter.DescribeInProgress(false, false, false, false),
                "nothing held means nothing to show, so the field keeps its invitation");
        });

        Test.Case(suite, "Every shortcut has its own registration id", () =>
        {
            // The enum values double as RegisterHotKey ids; two actions sharing one would silently
            // overwrite each other's registration.
            var ids = Enum.GetValues<AppLock.App.Services.HotKeyAction>()
                .Select(a => (int)a)
                .ToArray();

            Assert.Equal(ids.Length, ids.Distinct().Count(), "the ids must all be different");
        });
    }

    // =====================================================================
    // DPAPI
    // =====================================================================
    private static void RegisterCryptoTests()
    {
        const string suite = "SecureStorage";

        Test.Case(suite, "DPAPI round-trips the state blob", () =>
        {
            var protector = new DpapiProtector();
            var plaintext = System.Text.Encoding.UTF8.GetBytes("{\"pin\":\"never in clear\"}");

            var ciphertext = protector.Protect(plaintext);
            Assert.NotEqual(Convert.ToBase64String(plaintext), Convert.ToBase64String(ciphertext),
                "the protected blob must not be the plaintext");

            var recovered = protector.Unprotect(ciphertext);
            Assert.Equal(Convert.ToBase64String(plaintext), Convert.ToBase64String(recovered),
                "the round-trip must be lossless");
        });

        Test.Case(suite, "Encrypting the same input twice gives different ciphertext", () =>
        {
            var protector = new DpapiProtector();
            var input = System.Text.Encoding.UTF8.GetBytes("same input");

            Assert.NotEqual(
                Convert.ToBase64String(protector.Protect(input)),
                Convert.ToBase64String(protector.Protect(input)),
                "DPAPI must not be deterministic");
        });

        Test.Case(suite, "A tampered blob fails to decrypt instead of returning garbage", () =>
        {
            var protector = new DpapiProtector();
            var ciphertext = protector.Protect(System.Text.Encoding.UTF8.GetBytes("payload"));
            ciphertext[^1] ^= 0xFF;

            Assert.Throws<System.ComponentModel.Win32Exception>(() => protector.Unprotect(ciphertext),
                "integrity failures must be loud");
        });
    }

    // =====================================================================
    // Helpers
    // =====================================================================
    private static (PinService Pin, ConfigurationService Configuration, RecordingAuditLog Audit)
        BuildPinService()
    {
        var configuration = new ConfigurationService(new InMemoryStateStore(), new NullLogger());
        var audit = new RecordingAuditLog();
        return (new PinService(configuration, audit), configuration, audit);
    }

    private static ProtectedApp NewApp(string name, string path) => new()
    {
        DisplayName = name,
        ExecutablePath = path,
        FileName = System.IO.Path.GetFileName(path),
    };

    /// <summary>Polls a condition; used for the fire-and-forget relaunch path.</summary>
    private static bool WaitFor(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(25);
        }

        return condition();
    }

    /// <summary>Wires a LockManager over fakes so orchestration can be tested without real windows.</summary>
    private sealed class LockHarness
    {
        public LockHarness() : this(new InMemoryStateStore())
        {
        }

        /// <summary>Takes the store so a test can reload from it and see what survived.</summary>
        public LockHarness(InMemoryStateStore store)
        {
            Configuration = new ConfigurationService(store, new NullLogger());
            Processes = new FakeProcessMonitor();
            Windows = new FakeWindowEnumerator();
            Concealer = new FakeConcealer();
            Tracker = new FakeWindowTracker();
            Audit = new RecordingAuditLog();
            Launcher = new FakeAppLauncher();

            Manager = new LockManager(Configuration, Processes, Windows, Concealer, Tracker,
                new NullLogger(), Audit, Launcher);
            Manager.Start();
        }

        public ConfigurationService Configuration { get; }
        public FakeProcessMonitor Processes { get; }
        public FakeWindowEnumerator Windows { get; }
        public FakeConcealer Concealer { get; }
        public FakeWindowTracker Tracker { get; }
        public RecordingAuditLog Audit { get; }
        public FakeAppLauncher Launcher { get; }
        public LockManager Manager { get; }

        public ProtectedApp AddApp(string name, string path)
        {
            var app = NewApp(name, path);
            Configuration.AddApp(app);
            return Configuration.FindById(app.Id)!;
        }

        public void AddProcess(int pid, string path) =>
            Processes.Add(new ProcessInfo { ProcessId = pid, ExecutablePath = path });

        public void RemoveProcess(int pid) => Processes.Remove(pid);

        public void AddWindow(int handle, int pid, string title) =>
            Windows.Add(new WindowInfo
            {
                Handle = new IntPtr(handle),
                ProcessId = pid,
                Title = title,
                IsVisible = true,
            });
    }
}
