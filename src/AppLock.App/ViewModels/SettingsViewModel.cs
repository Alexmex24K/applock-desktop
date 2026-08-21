using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Input;
using AppLock.App.Services;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;
using AppLock.Core.Security;

namespace AppLock.App.ViewModels;

/// <summary>
/// Settings screen. Every setter writes through to the configuration service immediately, so there
/// is no "unsaved changes" state to get wrong and no way to lose a security-relevant choice.
/// </summary>
public sealed class SettingsViewModel : ViewModelBase
{
    private readonly IConfigurationService _configuration;
    private readonly IPinService _pin;
    private readonly IStartupManager _startup;
    private readonly ILogger _logger;
    private readonly IAuditLog _audit;
    private readonly IDialogService _dialogs;

    private string _currentPin = string.Empty;
    private string _newPin = string.Empty;
    private string _confirmPin = string.Empty;
    private string? _pinMessage;
    private bool _pinMessageIsError;

    public SettingsViewModel(
        IConfigurationService configuration,
        IPinService pin,
        IStartupManager startup,
        ILogger logger,
        IAuditLog audit,
        IDialogService dialogs)
    {
        _configuration = configuration;
        _pin = pin;
        _startup = startup;
        _logger = logger;
        _audit = audit;
        _dialogs = dialogs;

        ChangePinCommand = new RelayCommand(ChangePin);
        OpenLogsCommand = new RelayCommand(OpenLogs);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke());
    }

    public event Action? CloseRequested;

    // --- General ---------------------------------------------------------------

    public bool StartWithWindows
    {
        get => _startup.IsEnabled;
        set
        {
            if (value)
                _startup.Enable();
            else
                _startup.Disable();

            Update(s => s.StartWithWindows = value);
            Raise();
        }
    }

    public bool StartMinimized
    {
        get => _configuration.Settings.StartMinimized;
        set { Update(s => s.StartMinimized = value); Raise(); }
    }

    public IReadOnlyList<ThemeOption> ThemeOptions { get; } = new[]
    {
        new ThemeOption(AppTheme.Dark, "Oscuro", "Grises pizarra. El brillo indica lo que reclama atención."),
        new ThemeOption(AppTheme.Light, "Claro", "Tonos papel cálidos, con tinta pizarra para el texto."),
        new ThemeOption(AppTheme.System, "Seguir a Windows", "Usa la preferencia de tema de aplicaciones del sistema."),
    };

    public ThemeOption SelectedTheme
    {
        get
        {
            var current = _configuration.Settings.Theme;
            foreach (var option in ThemeOptions)
            {
                if (option.Theme == current)
                    return option;
            }

            return ThemeOptions[0];
        }
        set
        {
            if (value is null)
                return;
            Update(s => s.Theme = value.Theme);
            Raise();
        }
    }

    /// <summary>Locks whatever application currently has the foreground.</summary>
    public HotKeyDefinition? LockCurrentHotKey
    {
        get => _configuration.Settings.LockCurrentHotKey;
        set
        {
            Update(s => s.LockCurrentHotKey = value?.IsValid == true ? value : new HotKeyDefinition());
            Raise();
        }
    }

    public ICommand ResetLockHotKeyCommand => _resetLockHotKey ??= new RelayCommand(() =>
        LockCurrentHotKey = HotKeyDefinition.DefaultLockCurrent());

    private ICommand? _resetLockHotKey;

    // --- On-screen indicator -----------------------------------------------------

    /// <summary>Bubble diameter. Anything under about 30 px stops being readable at a glance.</summary>
    public double OverlayBubbleSize
    {
        get => _configuration.Settings.LockOverlayBubbleSize;
        set
        {
            Update(s => s.LockOverlayBubbleSize = (int)Math.Round(value));
            Raise(nameof(OverlayBubbleSizeText));
        }
    }

    public string OverlayBubbleSizeText =>
        $"{_configuration.Settings.LockOverlayBubbleSize} px";

    /// <summary>How many bubbles show before the rest collapse into a "+N" counter.</summary>
    public double OverlayMaxBubbles
    {
        get => _configuration.Settings.LockOverlayMaxBubbles;
        set
        {
            Update(s => s.LockOverlayMaxBubbles = (int)Math.Round(value));
            Raise(nameof(OverlayMaxBubblesText));
        }
    }

    public string OverlayMaxBubblesText
    {
        get
        {
            var count = _configuration.Settings.LockOverlayMaxBubbles;
            return count == 1 ? "1 burbuja, luego el contador" : $"{count} burbujas, luego el contador";
        }
    }

    /// <summary>0.15 to 1. Below that the badge stops being visible on a busy desktop.</summary>
    public double OverlayOpacity
    {
        get => _configuration.Settings.LockOverlayOpacity;
        set
        {
            Update(s => s.LockOverlayOpacity = Math.Clamp(value, 0.15, 1.0));
            Raise(nameof(OverlayOpacityText));
        }
    }

    public string OverlayOpacityText =>
        $"{Math.Round(_configuration.Settings.LockOverlayOpacity * 100)} % opaco";

    public IReadOnlyList<string> OverlayCornerNames { get; } = new[]
    {
        "Arriba a la izquierda",
        "Arriba a la derecha",
        "Abajo a la izquierda",
        "Abajo a la derecha",
    };

    public int OverlayCornerIndex
    {
        get => (int)_configuration.Settings.LockOverlayCorner;
        set => Update(s => s.LockOverlayCorner = (OverlayCorner)Math.Clamp(value, 0, 3));
    }

    public ICommand ResetOverlayCommand => _resetOverlay ??= new RelayCommand(() =>
    {
        Update(s =>
        {
            s.LockOverlayBubbleSize = 44;
            s.LockOverlayMaxBubbles = 5;
            s.LockOverlayOpacity = 0.5;
            s.LockOverlayCorner = OverlayCorner.TopLeft;
        });

        Raise(nameof(OverlayBubbleSize));
        Raise(nameof(OverlayBubbleSizeText));
        Raise(nameof(OverlayMaxBubbles));
        Raise(nameof(OverlayMaxBubblesText));
        Raise(nameof(OverlayOpacity));
        Raise(nameof(OverlayOpacityText));
        Raise(nameof(OverlayCornerIndex));
    });

    private ICommand? _resetOverlay;

    public HotKeyDefinition? LockAllHotKey
    {
        get => _configuration.Settings.LockAllHotKey;
        set
        {
            Update(s => s.LockAllHotKey = value?.IsValid == true ? value : new HotKeyDefinition());
            Raise(nameof(LockAllHotKey));
        }
    }

    public ICommand ResetLockAllHotKeyCommand => _resetLockAllHotKey ??= new RelayCommand(() =>
        LockAllHotKey = HotKeyDefinition.DefaultLockAll());

    private ICommand? _resetLockAllHotKey;

    public HotKeyDefinition? UnlockAllHotKey
    {
        get => _configuration.Settings.UnlockAllHotKey;
        set
        {
            Update(s => s.UnlockAllHotKey = value?.IsValid == true ? value : new HotKeyDefinition());
            Raise(nameof(UnlockAllHotKey));
        }
    }

    public ICommand ResetUnlockAllHotKeyCommand => _resetUnlockAllHotKey ??= new RelayCommand(() =>
        UnlockAllHotKey = HotKeyDefinition.DefaultUnlockAll());

    private ICommand? _resetUnlockAllHotKey;

    public bool LockAllOnSessionEnd
    {
        get => _configuration.Settings.LockAllOnSessionEnd;
        set { Update(s => s.LockAllOnSessionEnd = value); Raise(); }
    }

    public bool BlockNewWindowsWhileLocked
    {
        get => _configuration.Settings.BlockNewWindowsWhileLocked;
        set { Update(s => s.BlockNewWindowsWhileLocked = value); Raise(); }
    }

    public bool ShowTrayNotifications
    {
        get => _configuration.Settings.ShowTrayNotifications;
        set { Update(s => s.ShowTrayNotifications = value); Raise(); }
    }

    // --- Automatic locking -------------------------------------------------------

    public bool LockAllOnStartup
    {
        get => _configuration.Settings.LockAllOnStartup;
        set { Update(s => s.LockAllOnStartup = value); Raise(); }
    }

    public bool ReLockOnRelaunch
    {
        get => _configuration.Settings.ReLockOnRelaunch;
        set { Update(s => s.ReLockOnRelaunch = value); Raise(); }
    }

    public bool LockOnAppLaunch
    {
        get => _configuration.Settings.LockOnAppLaunch;
        set { Update(s => s.LockOnAppLaunch = value); Raise(); }
    }

    public bool LockOnSessionLock
    {
        get => _configuration.Settings.LockOnSessionLock;
        set { Update(s => s.LockOnSessionLock = value); Raise(); }
    }

    public bool LockOnResume
    {
        get => _configuration.Settings.LockOnResume;
        set { Update(s => s.LockOnResume = value); Raise(); }
    }

    public bool AutoLockOnIdle
    {
        get => _configuration.Settings.AutoLockOnIdle;
        set { Update(s => s.AutoLockOnIdle = value); Raise(); }
    }

    public int IdleMinutes
    {
        get => _configuration.Settings.IdleMinutes;
        set { Update(s => s.IdleMinutes = Math.Clamp(value, 1, 600)); Raise(); }
    }

    // --- Lock screen ---------------------------------------------------------------

    public bool ShowLockScreenOnAttempt
    {
        get => _configuration.Settings.ShowLockScreenOnAttempt;
        set { Update(s => s.ShowLockScreenOnAttempt = value); Raise(); }
    }

    public bool HideAppIdentityOnLockScreen
    {
        get => _configuration.Settings.HideAppIdentityOnLockScreen;
        set { Update(s => s.HideAppIdentityOnLockScreen = value); Raise(); }
    }

    public bool ShowLockOverlay
    {
        get => _configuration.Settings.ShowLockOverlay;
        set { Update(s => s.ShowLockOverlay = value); Raise(); }
    }

    /// <summary>
    /// The global shortcut that opens the unlock chooser. Assigning null or an incomplete
    /// combination clears it, which simply means "no shortcut".
    /// </summary>
    public HotKeyDefinition? UnlockHotKey
    {
        get => _configuration.Settings.UnlockHotKey;
        set
        {
            Update(s => s.UnlockHotKey = value?.IsValid == true ? value : new HotKeyDefinition());
            Raise();
            Raise(nameof(UnlockHotKeyDescription));
        }
    }

    public string UnlockHotKeyDescription =>
        AppLock.Core.SystemIntegration.HotKeyFormatter.Describe(_configuration.Settings.UnlockHotKey);

    public ICommand ResetHotKeyCommand => _resetHotKey ??= new RelayCommand(() =>
        UnlockHotKey = HotKeyDefinition.DefaultUnlockPicker());

    private ICommand? _resetHotKey;

    public bool DiscardWindowsOpenedWhileLocked
    {
        get => _configuration.Settings.DiscardWindowsOpenedWhileLocked;
        set { Update(s => s.DiscardWindowsOpenedWhileLocked = value); Raise(); }
    }

    // --- Security -------------------------------------------------------------------

    public IReadOnlyList<ExitOption> ExitOptions { get; } = new[]
    {
        new ExitOption(ExitProtectionMode.Free, "Se puede cerrar libremente",
            "Cualquiera puede cerrar AppLock desde la bandeja."),
        new ExitOption(ExitProtectionMode.RequirePin, "Requiere PIN (recomendado)",
            "Cerrar AppLock pide el PIN. Es el ajuste adecuado para el caso de uso descrito."),
        new ExitOption(ExitProtectionMode.AlwaysOn, "Siempre activo",
            "La opción Salir se oculta. Sólo se puede terminar el proceso desde el sistema."),
    };

    public ExitOption SelectedExitOption
    {
        get
        {
            var current = _configuration.Settings.ExitProtection;
            foreach (var option in ExitOptions)
            {
                if (option.Mode == current)
                    return option;
            }

            return ExitOptions[1];
        }
        set
        {
            if (value is null)
                return;
            Update(s => s.ExitProtection = value.Mode);
            Raise();
        }
    }

    public bool GuardianEnabled
    {
        get => _configuration.Settings.GuardianEnabled;
        set { Update(s => s.GuardianEnabled = value); Raise(); }
    }

    public int MaxAttemptsBeforeLockout
    {
        get => _configuration.Settings.MaxAttemptsBeforeLockout;
        set { Update(s => s.MaxAttemptsBeforeLockout = Math.Clamp(value, 3, 10)); Raise(); }
    }

    // --- Advanced -----------------------------------------------------------------------

    public IReadOnlyList<StrategyOption> StrategyOptions { get; } = new[]
    {
        new StrategyOption(ConcealmentStrategy.Auto, "Automática (recomendada)",
            "Cloak + ocultar + verificar, con repliegue fuera de pantalla si la app se resiste."),
        new StrategyOption(ConcealmentStrategy.Hide, "Sólo ocultar",
            "ShowWindow(SW_HIDE) exclusivamente. Útil para depurar apps problemáticas."),
        new StrategyOption(ConcealmentStrategy.Cloak, "Sólo cloak DWM",
            "La app no se entera, pero la ventana invisible sigue absorbiendo los clics."),
        new StrategyOption(ConcealmentStrategy.OffScreen, "Fuera de pantalla",
            "Último recurso para aplicaciones que ignoran las demás técnicas."),
    };

    public StrategyOption SelectedStrategy
    {
        get
        {
            var current = _configuration.Settings.ConcealmentStrategy;
            foreach (var option in StrategyOptions)
            {
                if (option.Strategy == current)
                    return option;
            }

            return StrategyOptions[0];
        }
        set
        {
            if (value is null)
                return;
            Update(s => s.ConcealmentStrategy = value.Strategy);
            Raise();
        }
    }

    public bool DisableWindowInput
    {
        get => _configuration.Settings.DisableWindowInput;
        set { Update(s => s.DisableWindowInput = value); Raise(); }
    }

    public bool VerboseLogging
    {
        get => _configuration.Settings.VerboseLogging;
        set { Update(s => s.VerboseLogging = value); Raise(); }
    }

    // --- PIN change ---------------------------------------------------------------------

    public string CurrentPin
    {
        get => _currentPin;
        set => Set(ref _currentPin, value);
    }

    public string NewPin
    {
        get => _newPin;
        set => Set(ref _newPin, value);
    }

    public string ConfirmPin
    {
        get => _confirmPin;
        set => Set(ref _confirmPin, value);
    }

    public string? PinMessage
    {
        get => _pinMessage;
        private set
        {
            Set(ref _pinMessage, value);
            Raise(nameof(HasPinMessage));
        }
    }

    public bool HasPinMessage => !string.IsNullOrEmpty(_pinMessage);

    public bool PinMessageIsError
    {
        get => _pinMessageIsError;
        private set => Set(ref _pinMessageIsError, value);
    }

    public ICommand ChangePinCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand CloseCommand { get; }

    private void ChangePin()
    {
        if (!PinPolicy.IsWellFormed(NewPin))
        {
            SetPinMessage("El PIN nuevo debe tener exactamente 4 dígitos.", isError: true);
            return;
        }

        if (!string.Equals(NewPin, ConfirmPin, StringComparison.Ordinal))
        {
            SetPinMessage("La confirmación no coincide.", isError: true);
            return;
        }

        var result = _pin.ChangePin(CurrentPin, NewPin);

        if (!result.Success)
        {
            SetPinMessage(result.IsLockedOut
                ? $"Demasiados intentos. Espere {result.LockoutRemaining:mm\\:ss}."
                : "El PIN actual no es correcto.", isError: true);
            return;
        }

        CurrentPin = string.Empty;
        NewPin = string.Empty;
        ConfirmPin = string.Empty;

        SetPinMessage(PinPolicy.IsWeak(NewPin)
            ? "PIN actualizado. Aviso: es un PIN fácil de adivinar."
            : "PIN actualizado correctamente.", isError: false);
    }

    private void SetPinMessage(string message, bool isError)
    {
        PinMessageIsError = isError;
        PinMessage = message;
    }

    private void OpenLogs()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _logger.LogDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            _dialogs.Inform("AppLock", "No se pudo abrir la carpeta de registros.");
        }
    }

    private void Update(Action<AppSettings> mutate, [System.Runtime.CompilerServices.CallerMemberName] string? setting = null)
    {
        _configuration.UpdateSettings(mutate);
        // Requirement 19: configuration changes are auditable. Values are not recorded, only which
        // setting moved, so the audit trail never leaks anything sensitive.
        _audit.Record(AuditEventType.SettingsChanged, setting);
    }
}

public sealed record ThemeOption(AppTheme Theme, string Title, string Description);

public sealed record ExitOption(ExitProtectionMode Mode, string Title, string Description);

public sealed record StrategyOption(ConcealmentStrategy Strategy, string Title, string Description);
