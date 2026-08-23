using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using AppLock.App.Services;
using AppLock.App.Views;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Models;
using AppLock.Core.SystemIntegration;

namespace AppLock.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\AppLock.SingleInstance.v1";
    private const string ActivationEventName = @"Local\AppLock.Activate.v1";

    /// <summary>
    /// Lets another process ask AppLock to shut down the way the tray menu does.
    ///
    /// This exists because of the notification area: an icon is removed by its own process, so a
    /// process that is killed leaves a dead icon behind that Windows only sweeps away when the
    /// pointer happens to pass over it. Test harnesses and the installer used to kill AppLock and
    /// each kill left one of those.
    /// </summary>
    private const string QuitEventName = @"Local\AppLock.Quit.v1";

    private ServiceContainer? _container;
    private TrayService? _tray;
    private DialogService? _dialogs;
    private Guardian? _guardian;
    private LockOverlayService? _overlay;
    private HotKeyService? _hotKeys;
    private ThemeService? _theme;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activationEvent;
    private EventWaitHandle? _quitEvent;
    private Thread? _activationListener;
    private volatile bool _shuttingDown;

    /// <summary>
    /// Set while the machine is being left. Locking writes to the configuration, which normally
    /// re-applies every setting including the shortcuts - and re-registering shortcuts has to reach
    /// the interface thread, which at logoff is being torn down. Four shortcuts times a two-second
    /// timeout would eat the whole budget Windows gives us to write the lock down.
    /// </summary>
    private volatile bool _leavingMachine;

    /// <summary>Composition root, exposed so windows can resolve services they need late.</summary>
    public ServiceContainer? Services => _container;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args;

        // --- guardian child process: no UI, no state, just a watchdog ---------
        if (args.Length >= 2 && string.Equals(args[0], Guardian.GuardianArgument, StringComparison.Ordinal)
            && int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parentPid))
        {
            RunGuardian(parentPid);
            return;
        }

        if (!AcquireSingleInstance())
        {
            // Wake the existing instance and step aside.
            SignalExistingInstance();
            Shutdown();
            return;
        }

        var silent = args.Any(a => string.Equals(a, StartupManager.SilentArgument, StringComparison.Ordinal));

        try
        {
            StartApplication(silent);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"AppLock no pudo iniciarse.\n\n{ex.GetType().Name}: {ex.Message}",
                "AppLock", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>
    /// Locks everything because the machine is being left: logged off, shut down, restarted, put to
    /// sleep or hibernated.
    ///
    /// Waits for the lock to finish instead of firing it off. Every one of these events runs on
    /// borrowed time - Windows gives a handler a few seconds and then stops asking - and a lock
    /// that is merely *started* when the process is frozen or killed leaves the state saying
    /// "unlocked", which is the wrong answer to come back to. The wait is bounded so a hung
    /// application cannot hold up the shutdown; if the deadline passes, that is written down rather
    /// than passed over in silence.
    ///
    /// This runs on the SystemEvents thread, never the UI thread, so blocking it blocks nothing the
    /// user can see.
    /// </summary>
    private static void LockBeforeLeaving(IConfigurationService configuration,
        ILockManager lockManager, ILogger logger, LockReason reason, string what)
    {
        if (!configuration.Settings.LockAllOnSessionEnd)
            return;

        var pending = configuration.Apps.Count(a => a.ProtectionEnabled && !a.IsLocked);
        logger.Info("App", $"{what}: locking everything ({pending} still open).");

        try
        {
            if (lockManager.LockAllAsync(reason).Wait(SessionEndLockTimeout))
            {
                logger.Info("App", $"{what}: everything is locked.");
                return;
            }

            logger.Warn("App",
                $"{what}: the lock did not finish within {SessionEndLockTimeout.TotalSeconds:F0} s. "
                + "Applications may come back visible.");
        }
        catch (Exception ex)
        {
            logger.Error("App", $"{what}: locking failed.", ex);
        }
    }

    /// <summary>
    /// How long to hold up a shutdown or a suspend. Windows allows a handler roughly five seconds
    /// before it stops waiting, so this stays under it: better an honest warning in the log than a
    /// machine that seems to hang when the user asked it to sleep.
    /// </summary>
    private static readonly TimeSpan SessionEndLockTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Hides everything on the list, from anywhere in Windows. Deliberately asymmetric with the
    /// unlock shortcut: locking needs no PIN because it never exposes anything, while unlocking
    /// always asks.
    /// </summary>
    private static async void LockEverything(ILockManager lockManager, IAuditLog audit, ILogger logger)
    {
        try
        {
            await lockManager.LockAllAsync(LockReason.Manual).ConfigureAwait(true);
            audit.Record(AuditEventType.AppLocked, "lock-all shortcut");
        }
        catch (Exception ex)
        {
            // async void on a hot-key callback: an escaping exception would take the process down.
            logger.Error("HotKey", "Lock-all shortcut failed.", ex);
        }
    }

    private void RunGuardian(int parentPid)
    {
        var logger = new FileLogger();
        var exitCode = Guardian.RunAsGuardian(parentPid, logger);
        logger.Dispose();
        Shutdown(exitCode);
    }

    private void StartApplication(bool silent)
    {
        _container = Bootstrapper.Build(Dispatcher);

        var logger = _container.Get<ILogger>();
        var audit = _container.Get<IAuditLog>();
        var configuration = _container.Get<IConfigurationService>();
        var pin = _container.Get<IPinService>();
        var lockManager = _container.Get<ILockManager>();

        DispatcherUnhandledException += (_, args) =>
        {
            logger.Error("App", "Unhandled dispatcher exception.", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            logger.Error("App", "Unhandled domain exception.", args.ExceptionObject as Exception);

        // The tray icon is a WinForms NotifyIcon, so its menu handlers run under the WinForms
        // message pump - not WPF's. An exception there never reached the handler above: WinForms
        // caught it first and put up its own raw ".NET has encountered a problem" dialog, and
        // nothing was written down. That is how a crash on the Exit menu item left no trace in the
        // log at all. Now it is logged, and the user is told in the product's own words.
        System.Windows.Forms.Application.ThreadException += (_, args) =>
        {
            logger.Error("App", "Unhandled exception on the tray thread.", args.Exception);
            _dialogs?.Inform("AppLock",
                "Algo ha fallado dentro de AppLock y la acción no se ha completado. "
                + $"({args.Exception.GetType().Name}: {args.Exception.Message}) "
                + "La protección sigue activa; el detalle está en el registro.");
        };

        System.Windows.Forms.Application.SetUnhandledExceptionMode(
            System.Windows.Forms.UnhandledExceptionMode.CatchException);

        audit.Record(AuditEventType.ServiceStarted,
            $"v{typeof(App).Assembly.GetName().Version} silent={silent}");

        // Applied before any window is shown, so the first-run wizard already wears the theme.
        _theme = new ThemeService(logger);
        _theme.Apply(configuration.Settings.Theme);

        _dialogs = new DialogService(_container);
        _container.AddInstance<IDialogService>(_dialogs);

        // The wizard lists running applications first, which needs a populated process table.
        // LockManager starts the monitor too, but only after the wizard has been shown, so seed it
        // here. Start() is idempotent.
        _container.Get<IProcessMonitor>().Start();

        // --- first run: a PIN is mandatory before anything can be protected ---
        if (!pin.IsConfigured && !_dialogs.ShowFirstRunSetup())
        {
            logger.Info("App", "First-run setup cancelled; exiting.");
            Shutdown();
            return;
        }

        _tray = new TrayService(configuration, lockManager, _dialogs, pin, logger);
        _tray.ExitRequested += (_, _) => ShutdownGracefully();
        _dialogs.AttachTray(_tray);

        WireAutomaticLocking(configuration, lockManager, logger);

        // The overlay starts before the lock manager so that locks restored from the previous
        // session light it up immediately, with no window of ambiguity at boot.
        _overlay = new LockOverlayService(configuration, lockManager,
            _container.Get<IconImageCache>(), _container.Get<IUiDispatcher>(), logger);
        _overlay.Start();

        // Lives on its own hidden window, so the shortcut keeps working with the main window
        // closed - which is the normal state for a tray application.
        _hotKeys = new HotKeyService(logger);
        _hotKeys.Pressed += (_, action) =>
        {
            switch (action)
            {
                case HotKeyAction.UnlockPicker:
                    _dialogs?.ShowUnlockPicker();
                    break;
                case HotKeyAction.LockCurrent:
                    _dialogs?.LockForegroundApplication();
                    break;
                case HotKeyAction.LockAll:
                    // Same courtesy as the other two: a chooser or a question left over from a
                    // mistyped shortcut steps aside instead of blocking this one.
                    _dialogs?.DismissSupersededPopups();
                    LockEverything(lockManager, audit, logger);
                    break;
                case HotKeyAction.UnlockAll:
                    _dialogs?.UnlockEverything();
                    break;
            }
        };
        _hotKeys.Apply(HotKeyAction.UnlockPicker, configuration.Settings.UnlockHotKey);
        _hotKeys.Apply(HotKeyAction.LockCurrent, configuration.Settings.LockCurrentHotKey);
        _hotKeys.Apply(HotKeyAction.LockAll, configuration.Settings.LockAllHotKey);
        _hotKeys.Apply(HotKeyAction.UnlockAll, configuration.Settings.UnlockAllHotKey);

        // While the settings field is listening, Windows must own nothing: a registered shortcut
        // is swallowed by RegisterHotKey before any window sees the keystroke, which made the field
        // impossible to change to - or away from - a combination AppLock already held.
        Controls.HotKeyBox.CaptureStarted += (_, _) => _hotKeys?.SuspendAll();
        Controls.HotKeyBox.CaptureEnded += (_, _) => _hotKeys?.ResumeAll();

        lockManager.Start();

        if (configuration.Settings.LockAllOnStartup && silent)
            _ = lockManager.LockAllAsync(LockReason.Startup);

        StartActivationListener();

        if (!silent || !configuration.Settings.StartMinimized)
            _dialogs.ShowMain();

        logger.Info("App", "Startup complete.");
    }

    /// <summary>Connects idle, session-lock and resume events to the lock manager.</summary>
    private void WireAutomaticLocking(IConfigurationService configuration, ILockManager lockManager,
        ILogger logger)
    {
        var idle = _container!.Get<IIdleMonitor>();
        var session = _container.Get<ISessionMonitor>();

        void ApplySettings()
        {
            idle.Enabled = configuration.Settings.AutoLockOnIdle;
            idle.Threshold = TimeSpan.FromMinutes(Math.Clamp(configuration.Settings.IdleMinutes, 1, 600));

            // On the way out, none of this matters and all of it costs time we do not have.
            if (_leavingMachine)
                return;

            // Turning the watchdog on in Settings used to do nothing until the next restart, which
            // left the user believing they were protected when they were not.
            // Re-applied on every settings change so edits take effect at once, no restart.
            _theme?.Apply(configuration.Settings.Theme);
            _hotKeys?.Apply(HotKeyAction.UnlockPicker, configuration.Settings.UnlockHotKey);
            _hotKeys?.Apply(HotKeyAction.LockCurrent, configuration.Settings.LockCurrentHotKey);
            _hotKeys?.Apply(HotKeyAction.LockAll, configuration.Settings.LockAllHotKey);
            _hotKeys?.Apply(HotKeyAction.UnlockAll, configuration.Settings.UnlockAllHotKey);

            if (configuration.Settings.GuardianEnabled && _guardian is null)
            {
                _guardian = _container!.Get<Guardian>();
                _guardian.Start();
                logger.Info("App", "Watchdog enabled from settings.");
            }
        }

        ApplySettings();
        configuration.Changed += (_, _) => ApplySettings();

        idle.IdleThresholdReached += (_, _) =>
        {
            logger.Info("App", "Idle threshold reached; locking everything.");
            _ = lockManager.LockAllAsync(LockReason.Idle);
        };

        session.SessionLocked += (_, _) =>
        {
            if (configuration.Settings.LockOnSessionLock)
                _ = lockManager.LockAllAsync(LockReason.SessionLocked);
        };

        // Leaving the machine, by any of the four routes Windows offers.
        session.SessionEnding += (_, _) =>
        {
            _leavingMachine = true;
            LockBeforeLeaving(configuration, lockManager, logger,
                LockReason.SessionEnding, "session ending");
        };

        session.SystemSuspending += (_, _) =>
        {
            _leavingMachine = true;
            try
            {
                LockBeforeLeaving(configuration, lockManager, logger,
                    LockReason.SystemSuspending, "system suspending");
            }
            finally
            {
                // A suspend is not the end: the machine comes back and everything must work again.
                _leavingMachine = false;
            }
        };

        session.SystemResumed += (_, _) =>
        {
            // Window state can drift across a suspend and DWM restarts, so re-impose rather than
            // assume the concealment survived.
            lockManager.EnforceNow();

            if (configuration.Settings.LockOnResume)
                _ = lockManager.LockAllAsync(LockReason.SystemResumed);
        };

        lockManager.LockedAppAccessAttempted += (_, args) =>
            Dispatcher.BeginInvoke(() => _dialogs?.ShowLockScreen(args.AppId, args.DisplayName));

        lockManager.LockStateChanged += (_, args) => Dispatcher.BeginInvoke(() =>
        {
            _tray?.Refresh();
            if (args.Reason != LockReason.Manual)
                return;

            _tray?.Notify("AppLock", args.Locked
                ? $"{args.AppIds.Count} aplicación(es) bloqueada(s)."
                : $"{args.AppIds.Count} aplicación(es) desbloqueada(s).");
        });

        idle.Start();
        session.Start();
    }

    // --- single instance ------------------------------------------------------

    private bool AcquireSingleInstance()
    {
        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        return createdNew;
    }

    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ActivationEventName, out var handle))
            {
                using (handle)
                    handle.Set();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException)
        {
            // Nothing to do: the user simply will not see the window pop up.
        }
    }

    /// <summary>
    /// Asks a running AppLock to exit cleanly and waits for it to go. Returns false if none was
    /// running or it did not finish in time.
    /// </summary>
    public static bool RequestExternalQuit(TimeSpan timeout)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(QuitEventName, out var handle))
                return false;

            using (handle)
                handle.Set();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }

        // The mutex is released on exit, so acquiring it means the old instance is gone.
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var mutex = new Mutex(false, SingleInstanceMutexName);
                if (mutex.WaitOne(TimeSpan.FromMilliseconds(250)))
                {
                    mutex.ReleaseMutex();
                    return true;
                }
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
        }

        return false;
    }

    private void StartActivationListener()
    {
        _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName, out _);
        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName, out _);

        var handles = new WaitHandle[] { _activationEvent, _quitEvent };

        _activationListener = new Thread(() =>
        {
            while (!_shuttingDown)
            {
                var signalled = WaitHandle.WaitAny(handles, TimeSpan.FromSeconds(1));

                if (signalled == 0)
                    Dispatcher.BeginInvoke(() => _dialogs?.ShowMain());
                else if (signalled == 1)
                    Dispatcher.BeginInvoke(ShutdownGracefully);
            }
        })
        {
            IsBackground = true,
            Name = "AppLock.ActivationListener",
        };
        _activationListener.Start();
    }

    // --- shutdown -------------------------------------------------------------

    private void ShutdownGracefully()
    {
        if (_shuttingDown)
            return;
        _shuttingDown = true;

        // Tell the watchdog this is intentional so it does not relaunch us.
        _guardian?.SignalCleanExit();
        _container?.GetOptional<IAuditLog>()?.Record(AuditEventType.ServiceStopped, "user requested exit");

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;

        // OnExit runs only when the message loop ends normally - never on TerminateProcess - so
        // reaching here always means a deliberate shutdown, including Windows logging off. Killing
        // AppLock from Task Manager still skips this and still triggers a watchdog restart.
        _guardian?.SignalCleanExit();

        _hotKeys?.Dispose();
        _overlay?.Dispose();
        _tray?.Dispose();
        _activationEvent?.Dispose();
        _quitEvent?.Dispose();

        // Note: disposing the container does NOT restore concealed windows. Locked applications
        // stay hidden across an AppLock shutdown - that is the fail-secure behaviour.
        _container?.Dispose();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not the owner (guardian path); nothing to release.
            }

            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}
