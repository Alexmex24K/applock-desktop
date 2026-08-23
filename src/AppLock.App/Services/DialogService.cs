using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using AppLock.App.ViewModels;
using AppLock.App.Views;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Models;

namespace AppLock.App.Services;

/// <summary>
/// Owns every window. View models talk to this, never to a Window type, which keeps them testable
/// and keeps window lifetime rules (single main window, one lock screen per monitor, no duplicate
/// PIN prompts) in a single place.
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly ServiceContainer _container;
    private readonly List<LockScreenWindow> _lockScreens = new();

    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;
    private UnlockPickerWindow? _picker;
    private bool _confirmOpen;
    private Views.ConfirmSheetWindow? _confirmWindow;

    /// <summary>What to run once the modal question has really gone. See <see cref="ShowSheet"/>.</summary>
    private Action? _afterSheetCloses;
    private TrayService? _tray;
    private bool _pinPromptOpen;
    private string? _lockScreenAppId;

    public DialogService(ServiceContainer container) => _container = container;

    public void AttachTray(TrayService tray) => _tray = tray;

    // --- main window ---------------------------------------------------------

    public void ShowMain()
    {
        if (_mainWindow is null)
        {
            var viewModel = new MainViewModel(
                _container.Get<IConfigurationService>(),
                _container.Get<ILockManager>(),
                _container.Get<IIconService>(),
                _container.Get<IconImageCache>(),
                _container.Get<IStartupManager>(),
                this,
                _container.Get<ILogger>());

            _mainWindow = new MainWindow { DataContext = viewModel };
            _mainWindow.Closed += (_, _) =>
            {
                viewModel.Dispose();
                _mainWindow = null;
            };
        }

        ShowAndActivate(_mainWindow);
    }

    // --- unlock picker -------------------------------------------------------

    public void ShowUnlockPicker()
    {
        // The shortcut is global: pressing it twice must not stack chooser windows, and it must do
        // nothing at all while a PIN prompt is already up.
        if (_picker is not null)
        {
            _picker.Activate();
            return;
        }

        if (_pinPromptOpen || _lockScreens.Count > 0)
            return;

        // Pressing the wrong shortcut must not trap the user. The confirmation sheet is modal, so
        // while it is up the chooser could not be used even if it appeared - the second shortcut
        // looked broken. Take the question away and ask the new one instead.
        if (DismissSupersededPopups(ShowUnlockPicker))
            return;

        var configuration = _container.Get<IConfigurationService>();
        var lockManager = _container.Get<ILockManager>();
        var icons = _container.Get<IconImageCache>();

        var rows = UnlockPickerViewModel.BuildRows(
            configuration.Apps,
            app => icons.Get(app.Id, app.IconFile, app.ExecutablePath),
            app => lockManager.GetStatus(app.Id).WindowCount);

        var viewModel = new UnlockPickerViewModel(rows);
        var window = new UnlockPickerWindow { DataContext = viewModel };

        viewModel.Cancelled += window.Dismiss;

        viewModel.AppChosen += appId =>
        {
            window.Dismiss();
            var app = configuration.FindById(appId);
            if (app is null)
                return;

            var icon = _container.Get<IIconService>().LoadIcon(app.IconFile);
            if (!RequestPin($"Desbloquear {app.DisplayName}", app.DisplayName, icon))
                return;

            _ = lockManager.UnlockAsync(new[] { appId }, LockReason.UnlockPicker);
        };

        viewModel.UnlockAllChosen += () =>
        {
            window.Dismiss();
            if (!RequestPin("Desbloquear todas las aplicaciones"))
                return;

            _ = lockManager.UnlockAllAsync(LockReason.UnlockPicker);
        };

        _picker = window;
        window.Closed += (_, _) => _picker = null;
        window.Show();
        window.Activate();
    }

    // --- lock whatever is in front -------------------------------------------

    /// <summary>
    /// Locks the foreground application. If it is not on the protected list yet, offers to add it -
    /// and stops there. Adding and locking in one keystroke would hide the window the user was
    /// looking at before they had agreed to anything.
    /// </summary>
    /// <summary>
    /// Unlocks everything, after the PIN.
    ///
    /// Asymmetric with the lock-all shortcut on purpose: locking hides things and needs no
    /// permission, revealing them does. The shortcut only saves the trip through the chooser - it
    /// never saves the PIN.
    /// </summary>
    public void UnlockEverything()
    {
        if (_pinPromptOpen || _lockScreens.Count > 0)
            return;

        if (DismissSupersededPopups(UnlockEverything))
            return;

        var lockManager = _container.Get<ILockManager>();
        var locked = _container.Get<IConfigurationService>().Apps.Count(a => a.IsLocked);

        if (locked == 0)
        {
            ShowSheet(new ConfirmSheetModel
            {
                Title = "Nada bloqueado",
                Message = "No hay ninguna aplicación oculta ahora mismo.",
                ConfirmText = "Entendido",
            });
            return;
        }

        var reason = locked == 1
            ? "Desbloquear la aplicación oculta"
            : $"Desbloquear las {locked} aplicaciones ocultas";

        if (!RequestPin(reason))
            return;

        _ = lockManager.UnlockAllAsync(LockReason.HotKey);
    }

    public void LockForegroundApplication()
    {
        if (_pinPromptOpen || _lockScreens.Count > 0)
            return;

        // Pressing this one twice is a no-op: the question already on screen is the same question.
        if (_confirmOpen)
            return;

        // But the chooser belongs to the other shortcut, so it gives way.
        if (DismissSupersededPopups(LockForegroundApplication))
            return;

        var windows = _container.Get<IWindowEnumerator>();
        var configuration = _container.Get<IConfigurationService>();
        var lockManager = _container.Get<ILockManager>();
        var logger = _container.Get<ILogger>();

        var foreground = windows.GetForegroundWindow();
        if (foreground is null || foreground.ProcessId <= 0)
        {
            logger.Info("Dialogs", "Lock-current: no foreground window.");
            return;
        }

        var path = _container.Get<IProcessMonitor>().GetProcess(foreground.ProcessId)?.ExecutablePath;
        if (string.IsNullOrEmpty(path))
        {
            ShowSheet(new ConfirmSheetModel
            {
                Title = "No se pudo identificar la aplicación",
                Message = "Windows no permite consultar el ejecutable de esa ventana.",
                Detail = "Suele ocurrir con aplicaciones que se ejecutan como administrador.",
                ConfirmText = "Entendido",
            });
            return;
        }

        // Never offer to protect AppLock with AppLock: hiding it would take away the only way back.
        if (string.Equals(System.IO.Path.GetFileName(path), "AppLock.exe", StringComparison.OrdinalIgnoreCase))
            return;

        var existing = configuration.FindByPath(path);
        if (existing is not null)
        {
            if (!existing.ProtectionEnabled)
            {
                ShowSheet(new ConfirmSheetModel
                {
                    Title = existing.DisplayName,
                    Message = "Esta aplicación está en la lista pero con la protección desactivada.",
                    Detail = "Actívela desde la ventana principal para poder bloquearla.",
                    ConfirmText = "Entendido",
                });
                return;
            }

            _ = lockManager.LockAsync(new[] { existing.Id }, LockReason.HotKey);
            return;
        }

        // Not on the list: ask, add if accepted, and deliberately do NOT lock.
        var described = _container.Get<IAppInventoryService>().Describe(path);
        var name = described?.DisplayName ?? System.IO.Path.GetFileNameWithoutExtension(path);
        var iconBytes = _container.Get<IIconService>().ExtractPng(path);

        var confirmed = ShowSheet(new ConfirmSheetModel
        {
            Title = name,
            Message = "Esta aplicación no está en su lista protegida. ¿Desea añadirla?",
            Detail = "Se añadirá sin bloquearse. Podrá bloquearla cuando quiera.",
            ConfirmText = "Añadir a la lista",
            Icon = iconBytes is null ? null : IconImageCache.Decode(iconBytes),
        });

        if (!confirmed)
            return;

        var app = new ProtectedApp
        {
            DisplayName = name,
            ExecutablePath = path,
            FileName = System.IO.Path.GetFileName(path),
            CompanyName = described?.CompanyName,
            ProductName = described?.ProductName,
        };
        app.IconFile = _container.Get<IIconService>().CacheIcon(app.Id, path);
        configuration.AddApp(app);

        logger.Info("Dialogs", $"'{name}' added to the protected list from the shortcut (not locked).");
    }

    /// <summary>
    /// Clears any chooser or question AppLock itself has on screen, so a different shortcut can be
    /// answered instead of being swallowed. Returns true if something was taken down.
    ///
    /// The PIN prompt and the lock screens are deliberately not included: those are mid-transaction
    /// and a stray keypress must not cancel them.
    /// </summary>
    /// <param name="then">
    /// Runs after the dismissal has actually taken effect. It cannot simply be called by the
    /// caller: a shortcut pressed while the question is up arrives inside that question's modal
    /// message loop, and anything posted from there - at any priority - may still be picked up by
    /// that same loop before it notices it should end. So the continuation is handed to
    /// <see cref="ShowSheet"/>, which runs it once ShowDialog has genuinely returned.
    /// </param>
    /// <returns>True if something was taken down, meaning the caller should stand down and let
    /// <paramref name="then"/> do the work.</returns>
    public bool DismissSupersededPopups(Action? then = null)
    {
        var dismissed = false;
        var wasModal = false;

        if (_picker is not null)
        {
            _picker.CloseNow();
            _picker = null;
            dismissed = true;
        }

        if (_confirmWindow is not null)
        {
            _confirmWindow.CancelNow();
            _confirmWindow = null;
            dismissed = true;
            wasModal = true;
        }

        if (!dismissed || then is null)
            return dismissed;

        if (wasModal)
            _afterSheetCloses = then;
        else
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                then, System.Windows.Threading.DispatcherPriority.Background);

        return true;
    }

    private bool ShowSheet(ConfirmSheetModel model)
    {
        _confirmOpen = true;
        try
        {
            var window = new ConfirmSheetWindow { DataContext = model, Owner = ResolveOwner() };
            _confirmWindow = window;
            window.ShowDialog();
            return window.Confirmed;
        }
        finally
        {
            _confirmOpen = false;
            _confirmWindow = null;

            // ShowDialog has returned, so the nested message loop is gone and it is finally safe to
            // put another window on screen.
            var pending = _afterSheetCloses;
            _afterSheetCloses = null;
            if (pending is not null)
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                    pending, System.Windows.Threading.DispatcherPriority.Background);
            }
        }
    }

    // --- PIN -----------------------------------------------------------------

    public bool RequestPin(string reason, string? appName = null, byte[]? appIcon = null)
    {
        // Two prompts at once would let a second one bypass the lockout counter's UI feedback.
        if (_pinPromptOpen)
            return false;

        _pinPromptOpen = true;
        try
        {
            var viewModel = new PinPromptViewModel(_container.Get<IPinService>(), reason, appName,
                appIcon is null ? null : IconImageCache.Decode(appIcon));

            var window = new PinPromptWindow
            {
                DataContext = viewModel,
                Owner = ResolveOwner(),
            };
            viewModel.CloseRequested += result =>
            {
                window.DialogResult = result;
            };

            return window.ShowDialog() == true;
        }
        finally
        {
            _pinPromptOpen = false;
        }
    }

    // --- lock screen ---------------------------------------------------------

    public void ShowLockScreen(string appId, string displayName)
    {
        // One prompt at a time, for ANY app. Previously this only de-duplicated repeat attempts
        // for the same app, so a burst across several apps - or a second attempt arriving just
        // after the user typed the PIN - made them enter it again and again.
        if (_lockScreens.Count > 0)
        {
            _lockScreens[0].Activate();
            return;
        }

        // A modal PIN dialog is already asking for the same thing.
        if (_pinPromptOpen)
            return;

        CloseLockScreens();
        _lockScreenAppId = appId;

        var configuration = _container.Get<IConfigurationService>();
        var app = configuration.FindById(appId);
        var hideIdentity = configuration.Settings.HideAppIdentityOnLockScreen;

        var icon = hideIdentity || app is null
            ? null
            : _container.Get<IconImageCache>().Get(app.Id, app.IconFile, app.ExecutablePath);

        var viewModel = new LockScreenViewModel(
            _container.Get<IPinService>(),
            appId,
            hideIdentity ? null : displayName,
            icon);

        viewModel.Unlocked += async (_, _) =>
        {
            CloseLockScreens();
            await _container.Get<ILockManager>()
                .UnlockAsync(new[] { appId }, LockReason.Manual)
                .ConfigureAwait(true);
            _tray?.Refresh();
        };
        viewModel.Dismissed += (_, _) => CloseLockScreens();

        // One window per monitor: otherwise the user could simply drag focus to another screen.
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var window = new LockScreenWindow(screen.Bounds, screen.Primary)
            {
                DataContext = viewModel,
            };
            _lockScreens.Add(window);
            window.Show();
        }

        var primary = _lockScreens.FirstOrDefault(w => w.IsPrimary) ?? _lockScreens.FirstOrDefault();
        primary?.Activate();
        primary?.FocusPin();
    }

    private void CloseLockScreens()
    {
        foreach (var window in _lockScreens.ToArray())
        {
            try
            {
                window.Close();
            }
            catch (InvalidOperationException)
            {
            }
        }

        _lockScreens.Clear();
        _lockScreenAppId = null;
    }

    // --- settings ------------------------------------------------------------

    public void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            ShowAndActivate(_settingsWindow);
            return;
        }

        if (!RequestPin("Abrir la configuración de AppLock"))
            return;

        var viewModel = new SettingsViewModel(
            _container.Get<IConfigurationService>(),
            _container.Get<IPinService>(),
            _container.Get<IStartupManager>(),
            _container.Get<ILogger>(),
            _container.Get<IAuditLog>(),
            this);

        _settingsWindow = new SettingsWindow
        {
            DataContext = viewModel,
            Owner = ResolveOwner(),
        };
        viewModel.CloseRequested += () => _settingsWindow?.Close();
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;

            // Closing an owned window hands activation back to the owner, in theory. In practice a
            // settings session churns through configuration changes, each of which stirs the
            // topmost overlay, and the main window can end up behind or iconified. Put it back
            // where the user left it - but only if it was on screen to begin with, because
            // settings opened from the tray icon has no window to return to.
            var owner = _mainWindow;
            if (owner is not { IsLoaded: true, IsVisible: true })
                return;

            if (owner.WindowState == WindowState.Minimized)
                owner.WindowState = WindowState.Normal;

            owner.Activate();
        };
        _settingsWindow.Show();
    }

    // --- first run -----------------------------------------------------------

    public bool ShowFirstRunSetup()
    {
        var viewModel = new SetupViewModel(
            _container.Get<IPinService>(),
            _container.Get<IConfigurationService>(),
            _container.Get<IAppInventoryService>(),
            _container.Get<IIconService>(),
            _container.Get<IStartupManager>(),
            _container.Get<IconImageCache>(),
            _container.Get<ILogger>());

        var window = new SetupWindow { DataContext = viewModel };
        viewModel.CloseRequested += result => window.DialogResult = result;

        return window.ShowDialog() == true;
    }

    // --- add applications ----------------------------------------------------

    public void ShowAddApplications()
    {
        var viewModel = new AddAppViewModel(
            _container.Get<IAppInventoryService>(),
            _container.Get<IConfigurationService>(),
            _container.Get<IIconService>(),
            _container.Get<IconImageCache>(),
            this,
            _container.Get<ILogger>());

        var window = new AddAppWindow
        {
            DataContext = viewModel,
            Owner = ResolveOwner(),
        };
        viewModel.CloseRequested += () => window.Close();
        window.ShowDialog();
    }

    public string[]? BrowseForExecutables()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Seleccionar aplicación",
            Filter = "Aplicaciones (*.exe)|*.exe|Todos los archivos (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }

    // --- simple message boxes ------------------------------------------------

    /// <summary>
    /// Asks a yes/no question.
    ///
    /// This used to be MessageBox.Show with the main window as its owner, and it crashed the
    /// application every time it was asked from the tray: with the window closed there is no owner,
    /// MessageBox builds a WindowInteropHelper from it, and that throws
    /// "Value cannot be null. (Parameter 'window')". The exit confirmation is asked from the tray by
    /// definition, so the one dialog guaranteed to hit it was the one on the way out.
    ///
    /// The product's own sheet needs no owner, and it looks like the rest of the product - which is
    /// why it was written in the first place. These two were simply never moved over.
    /// </summary>
    public bool Confirm(string title, string message) =>
        ShowSheet(new ConfirmSheetModel
        {
            Title = title,
            Message = message,
            ConfirmText = "Sí, continuar",
        });

    public void Inform(string title, string message) =>
        ShowSheet(new ConfirmSheetModel
        {
            Title = title,
            Message = message,
            ConfirmText = "Entendido",
            ShowCancel = false,
        });

    // --- helpers -------------------------------------------------------------

    private MainWindow? ResolveOwner()
    {
        var owner = _mainWindow;
        return owner is { IsLoaded: true, IsVisible: true } ? owner : null;
    }

    private static void ShowAndActivate(Window window)
    {
        if (!window.IsVisible)
            window.Show();

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }
}
