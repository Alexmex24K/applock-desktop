using System;
using System.Windows.Media.Imaging;
using AppLock.App.Services;
using AppLock.Core.Models;

namespace AppLock.App.ViewModels;

/// <summary>One row of the protected-applications list.</summary>
public sealed class AppRowViewModel : ViewModelBase
{
    private readonly IconImageCache _iconCache;

    private bool _isSelected;
    private bool _isLocked;
    private bool _protectionEnabled;
    private bool _isRunning;
    private int _windowCount;
    private int _processCount;
    private bool _requiresElevation;
    private bool _concealmentDegraded;
    private AppResolutionState _resolution;
    private string _displayName = string.Empty;
    private string _executablePath = string.Empty;

    public AppRowViewModel(ProtectedApp app, AppLockStatus? status, IconImageCache iconCache)
    {
        _iconCache = iconCache;
        Id = app.Id;
        Update(app, status);
    }

    public event EventHandler? SelectionChanged;

    public string Id { get; }

    public string DisplayName
    {
        get => _displayName;
        private set => Set(ref _displayName, value);
    }

    public string ExecutablePath
    {
        get => _executablePath;
        private set => Set(ref _executablePath, value);
    }

    public BitmapImage? Icon { get; private set; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
                SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsLocked
    {
        get => _isLocked;
        private set
        {
            if (Set(ref _isLocked, value))
                RaiseDerived();
        }
    }

    public bool ProtectionEnabled
    {
        get => _protectionEnabled;
        private set
        {
            if (Set(ref _protectionEnabled, value))
                RaiseDerived();
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (Set(ref _isRunning, value))
                RaiseDerived();
        }
    }

    public bool RequiresElevation
    {
        get => _requiresElevation;
        private set
        {
            if (Set(ref _requiresElevation, value))
                Raise(nameof(WarningText));
        }
    }

    public bool ConcealmentDegraded
    {
        get => _concealmentDegraded;
        private set
        {
            if (Set(ref _concealmentDegraded, value))
                Raise(nameof(WarningText));
        }
    }

    public AppResolutionState Resolution
    {
        get => _resolution;
        private set
        {
            if (Set(ref _resolution, value))
                Raise(nameof(WarningText));
        }
    }

    // --- derived presentation ------------------------------------------------

    public string StatusText
    {
        get
        {
            if (!ProtectionEnabled)
                return "No protegida";
            return IsLocked ? "Bloqueada" : "Protegida";
        }
    }

    /// <summary>
    /// Which state this row is in, as a token the view maps to a colour.
    ///
    /// It used to hand the view a Brush resolved from the resource dictionary. That silently broke
    /// theming: switching theme replaces the brush objects, and a brush already handed out stays
    /// the old theme's until something happens to re-raise the property. Naming the state and
    /// letting XAML pick the brush with DynamicResource keeps the colour live.
    /// </summary>
    public string StatusKind => !ProtectionEnabled ? "off" : IsLocked ? "locked" : "safe";

    /// <summary>Segoe MDL2 Assets glyphs: Lock / Unlock / Blocked.</summary>
    public string StatusGlyph => IsLocked ? "" : ProtectionEnabled ? "" : "";

    public string RuntimeText
    {
        get
        {
            if (!IsRunning)
            {
                // Locked and closed is not the same as closed. Saying only "not running" invites
                // the reading that the lock is doing nothing, when in fact it is the reason the
                // application will refuse to open.
                return IsLocked ? "Cerrada · no se puede abrir sin el PIN" : "No se está ejecutando";
            }

            var windows = _windowCount == 1 ? "1 ventana" : $"{_windowCount} ventanas";
            var processes = _processCount == 1 ? "1 proceso" : $"{_processCount} procesos";
            return $"{windows} · {processes}";
        }
    }

    public string ActionCaption => IsLocked ? "Desbloquear" : "Bloquear";

    /// <summary>
    /// Whether the lock button does anything. Protection on is the only requirement.
    ///
    /// It used to demand that the application be running, and at the time that was reasonable:
    /// locking only concealed windows, so locking something with no windows achieved nothing and
    /// offering it would have been a lie. That stopped being true once a locked application could
    /// no longer be opened at all - now locking a closed one is the most useful case there is.
    /// "Keep this shut until I enter my PIN" is a thing people want, and the button was greyed out
    /// for exactly that.
    /// </summary>
    public bool CanToggleLock => ProtectionEnabled;

    public string ProtectionCaption => ProtectionEnabled ? "Desactivar protección" : "Activar protección";

    /// <summary>Inline warning shown in amber under the row, or null when everything is fine.</summary>
    public string? WarningText
    {
        get
        {
            if (RequiresElevation)
                return "Se ejecuta con privilegios elevados: inicie AppLock como administrador para gestionarla.";
            if (ConcealmentDegraded)
                return "Esta aplicación resistió la ocultación estándar; se aplicó el método alternativo.";
            return Resolution switch
            {
                AppResolutionState.Unresolved => "No se encuentra el ejecutable configurado.",
                AppResolutionState.MovedButMatched => "El ejecutable cambió de ubicación; se emparejó por metadatos.",
                _ => null,
            };
        }
    }

    public bool HasWarning => WarningText is not null;

    public void Update(ProtectedApp app, AppLockStatus? status)
    {
        ArgumentNullException.ThrowIfNull(app);

        DisplayName = app.DisplayName;
        ExecutablePath = app.ExecutablePath;
        ProtectionEnabled = app.ProtectionEnabled;
        IsLocked = app.IsLocked;

        if (Icon is null)
        {
            Icon = _iconCache.Get(app.Id, app.IconFile, app.ExecutablePath);
            Raise(nameof(Icon));
        }

        // Theme-dependent brushes are resolved on read, so they are re-announced every refresh:
        // after a theme switch the row would otherwise keep painting the previous palette.
        Raise(nameof(StatusKind));

        if (status is null)
            return;

        IsRunning = status.IsRunning;
        RequiresElevation = status.RequiresElevation;
        ConcealmentDegraded = status.ConcealmentDegraded;
        Resolution = status.Resolution;

        if (_windowCount != status.WindowCount || _processCount != status.ProcessCount)
        {
            _windowCount = status.WindowCount;
            _processCount = status.ProcessCount;
            Raise(nameof(RuntimeText));
        }
    }

    private void RaiseDerived()
    {
        Raise(nameof(StatusText));
        Raise(nameof(StatusKind));
        Raise(nameof(StatusGlyph));
        Raise(nameof(ActionCaption));
        Raise(nameof(CanToggleLock));
        Raise(nameof(ProtectionCaption));
        Raise(nameof(RuntimeText));
        Raise(nameof(WarningText));
        Raise(nameof(HasWarning));
    }

}
