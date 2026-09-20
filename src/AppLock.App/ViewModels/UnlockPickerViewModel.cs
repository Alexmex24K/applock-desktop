using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using AppLock.Core.Models;

namespace AppLock.App.ViewModels;

/// <summary>One row of the unlock picker.</summary>
public sealed class LockedAppViewModel
{
    public LockedAppViewModel(ProtectedApp app, BitmapImage? icon, int windowCount)
    {
        Id = app.Id;
        DisplayName = app.DisplayName;
        Icon = icon;
        WindowCount = windowCount;
        // Zero is a normal answer now, not an oddity: an application can be locked while closed,
        // and "0 ventanas ocultas" reads like something went wrong rather than like the lock is
        // simply keeping it shut.
        Detail = windowCount switch
        {
            0 => "Cerrada · el PIN la abrirá",
            1 => "1 ventana oculta",
            _ => $"{windowCount} ventanas ocultas",
        };
    }

    public string Id { get; }
    public string DisplayName { get; }
    public string Detail { get; }
    public int WindowCount { get; }
    public BitmapImage? Icon { get; }
    public bool HasIcon => Icon is not null;
}

/// <summary>
/// "Which application do you want to unlock?" - the target of the global shortcut.
///
/// Deliberately a chooser and not an unlock button: the shortcut is global, so it can be pressed by
/// anyone at the keyboard. It reveals nothing and unlocks nothing on its own; picking an entry only
/// leads to the PIN prompt.
/// </summary>
public sealed class UnlockPickerViewModel : ViewModelBase
{
    public UnlockPickerViewModel(IReadOnlyList<LockedAppViewModel> lockedApps)
    {
        ArgumentNullException.ThrowIfNull(lockedApps);

        Apps = new ObservableCollection<LockedAppViewModel>(lockedApps);
        SelectCommand = new RelayCommand(parameter =>
        {
            if (parameter is LockedAppViewModel app)
                AppChosen?.Invoke(app.Id);
        });
        UnlockAllCommand = new RelayCommand(() => UnlockAllChosen?.Invoke(), () => Apps.Count > 1);
        CancelCommand = new RelayCommand(() => Cancelled?.Invoke());

    }

    public event Action<string>? AppChosen;
    public event Action? UnlockAllChosen;
    public event Action? Cancelled;

    public ObservableCollection<LockedAppViewModel> Apps { get; }

    public bool HasApps => Apps.Count > 0;

    public bool CanUnlockAll => Apps.Count > 1;

    public string Title => HasApps ? "Desbloquear aplicación" : "Nada bloqueado";

    public string Subtitle => Apps.Count switch
    {
        0 => "Ninguna aplicación está bloqueada ahora mismo.",
        1 => "Elija para introducir su PIN.",
        _ => $"{Apps.Count} aplicaciones bloqueadas. Elija una para introducir su PIN.",
    };

    public ICommand SelectCommand { get; }
    public ICommand UnlockAllCommand { get; }
    public ICommand CancelCommand { get; }

    /// <summary>Maps the configured apps to rows, newest-locked ordering aside: stable by name.</summary>
    public static IReadOnlyList<LockedAppViewModel> BuildRows(
        IReadOnlyList<ProtectedApp> apps,
        Func<ProtectedApp, BitmapImage?> iconFor,
        Func<ProtectedApp, int> windowCountFor)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(iconFor);
        ArgumentNullException.ThrowIfNull(windowCountFor);

        return apps
            .Where(a => a.IsLocked)
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new LockedAppViewModel(a, iconFor(a), windowCountFor(a)))
            .ToArray();
    }
}
