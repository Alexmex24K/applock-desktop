using System;
using System.Windows.Threading;
using AppLock.Core.Abstractions;
using AppLock.Core.Security;

namespace AppLock.App.ViewModels;

/// <summary>
/// Shared PIN-entry behaviour for the modal prompt and the full-screen lock surface.
///
/// The PIN is verified automatically on the fourth digit: with a fixed 4-digit length there is no
/// information in a confirm button, and removing it removes a step from the most frequent action
/// in the whole product.
/// </summary>
public abstract class PinPadViewModel : ViewModelBase, IDisposable
{
    private readonly IPinService _pin;
    private readonly DispatcherTimer _lockoutTimer;

    private string _entry = string.Empty;
    private string? _errorMessage;
    private TimeSpan _lockoutRemaining;
    private bool _disposed;

    protected PinPadViewModel(IPinService pin)
    {
        _pin = pin;

        _lockoutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lockoutTimer.Tick += (_, _) => UpdateLockout();

        UpdateLockout();
    }

    /// <summary>Raised when the entry should visually shake (wrong PIN).</summary>
    public event EventHandler? ShakeRequested;

    public int PinLength => PinPolicy.PinLength;

    /// <summary>How many dots are filled. Bound by the PIN dots control.</summary>
    public int FilledCount => _entry.Length;

    public string? ErrorMessage
    {
        get => _errorMessage;
        protected set => Set(ref _errorMessage, value);
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    public bool IsLockedOut => _lockoutRemaining > TimeSpan.Zero;

    public string LockoutText => IsLockedOut
        ? $"Demasiados intentos. Espere {_lockoutRemaining:mm\\:ss}"
        : string.Empty;

    public bool CanType => !IsLockedOut;

    // --- input ---------------------------------------------------------------

    public void AppendDigit(char digit)
    {
        if (!char.IsAsciiDigit(digit) || IsLockedOut || _entry.Length >= PinLength)
            return;

        _entry += digit;
        Raise(nameof(FilledCount));

        if (HasError)
        {
            ErrorMessage = null;
            Raise(nameof(HasError));
        }

        if (_entry.Length == PinLength)
            Submit();
    }

    public void Backspace()
    {
        if (_entry.Length == 0)
            return;

        _entry = _entry[..^1];
        Raise(nameof(FilledCount));
    }

    public void ClearEntry()
    {
        if (_entry.Length == 0)
            return;

        _entry = string.Empty;
        Raise(nameof(FilledCount));
    }

    public void Submit()
    {
        if (_entry.Length != PinLength || IsLockedOut)
            return;

        var attempt = _entry;
        ClearEntry();

        var result = _pin.Verify(attempt);

        if (result.Success)
        {
            ErrorMessage = null;
            Raise(nameof(HasError));
            OnPinAccepted();
            return;
        }

        if (result.IsLockedOut)
        {
            UpdateLockout();
            ErrorMessage = null;
        }
        else
        {
            ErrorMessage = result.RemainingAttempts == 1
                ? "PIN incorrecto. Queda 1 intento."
                : $"PIN incorrecto. Quedan {result.RemainingAttempts} intentos.";
        }

        Raise(nameof(HasError));
        ShakeRequested?.Invoke(this, EventArgs.Empty);
        OnPinRejected();
    }

    protected abstract void OnPinAccepted();

    protected virtual void OnPinRejected()
    {
    }

    // --- lockout countdown ----------------------------------------------------

    private void UpdateLockout()
    {
        var remaining = _pin.GetLockoutRemaining();
        var wasLockedOut = IsLockedOut;
        _lockoutRemaining = remaining;

        Raise(nameof(IsLockedOut));
        Raise(nameof(LockoutText));
        Raise(nameof(CanType));

        if (remaining > TimeSpan.Zero)
        {
            if (!_lockoutTimer.IsEnabled)
                _lockoutTimer.Start();
        }
        else if (_lockoutTimer.IsEnabled)
        {
            _lockoutTimer.Stop();
            if (wasLockedOut)
                ErrorMessage = "Puede volver a intentarlo.";
            Raise(nameof(HasError));
        }
    }

    public virtual void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _lockoutTimer.Stop();
        GC.SuppressFinalize(this);
    }
}

/// <summary>Modal "enter your PIN to do X" dialog.</summary>
public sealed class PinPromptViewModel : PinPadViewModel
{
    public PinPromptViewModel(IPinService pin, string reason, string? appName,
        System.Windows.Media.Imaging.BitmapImage? appIcon)
        : base(pin)
    {
        Reason = reason;
        AppName = appName;
        AppIcon = appIcon;

        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(false));
    }

    public event Action<bool>? CloseRequested;

    public string Reason { get; }
    public string? AppName { get; }
    public System.Windows.Media.Imaging.BitmapImage? AppIcon { get; }
    public bool HasAppName => !string.IsNullOrEmpty(AppName);

    public System.Windows.Input.ICommand CancelCommand { get; }

    protected override void OnPinAccepted() => CloseRequested?.Invoke(true);
}

/// <summary>Full-screen surface shown when someone touches a locked application.</summary>
public sealed class LockScreenViewModel : PinPadViewModel
{
    public LockScreenViewModel(IPinService pin, string appId, string? displayName,
        System.Windows.Media.Imaging.BitmapImage? appIcon)
        : base(pin)
    {
        AppId = appId;
        DisplayName = displayName;
        AppIcon = appIcon;

        DismissCommand = new RelayCommand(() => Dismissed?.Invoke(this, EventArgs.Empty));
    }

    public event EventHandler? Unlocked;
    public event EventHandler? Dismissed;

    public string AppId { get; }

    /// <summary>Null when "hide app identity on the lock screen" is enabled.</summary>
    public string? DisplayName { get; }

    public System.Windows.Media.Imaging.BitmapImage? AppIcon { get; }

    public bool ShowsIdentity => !string.IsNullOrEmpty(DisplayName);

    public string Headline => "Aplicación bloqueada";

    public string Subline => ShowsIdentity
        ? "Esta aplicación está protegida por AppLock"
        : "Esta aplicación está protegida";

    public System.Windows.Input.ICommand DismissCommand { get; }

    protected override void OnPinAccepted() => Unlocked?.Invoke(this, EventArgs.Empty);
}
