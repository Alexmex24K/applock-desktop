using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Threading;
using AppLock.App.Services;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;

namespace AppLock.App.ViewModels;

public sealed class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly IConfigurationService _configuration;
    private readonly ILockManager _lockManager;
    private readonly IIconService _icons;
    private readonly IconImageCache _iconCache;
    private readonly IStartupManager _startup;
    private readonly IDialogService _dialogs;
    private readonly ILogger _logger;
    private readonly DispatcherTimer _refreshTimer;

    private string _searchText = string.Empty;
    private bool _disposed;

    public MainViewModel(
        IConfigurationService configuration,
        ILockManager lockManager,
        IIconService icons,
        IconImageCache iconCache,
        IStartupManager startup,
        IDialogService dialogs,
        ILogger logger)
    {
        _configuration = configuration;
        _lockManager = lockManager;
        _icons = icons;
        _iconCache = iconCache;
        _startup = startup;
        _dialogs = dialogs;
        _logger = logger;

        Apps = new ObservableCollection<AppRowViewModel>();
        AppsView = CollectionViewSource.GetDefaultView(Apps);
        AppsView.Filter = FilterApp;

        AddAppCommand = new RelayCommand(() => _dialogs.ShowAddApplications());
        BrowseCommand = new RelayCommand(AddManually);
        SettingsCommand = new RelayCommand(() => _dialogs.ShowSettings());
        LockAllCommand = new AsyncRelayCommand(() => _lockManager.LockAllAsync(LockReason.Manual),
            () => Apps.Any(a => a.ProtectionEnabled));
        LockSelectedCommand = new AsyncRelayCommand(LockSelectedAsync, () => SelectedCount > 0);
        UnlockAllCommand = new AsyncRelayCommand(UnlockAllAsync, () => Apps.Any(a => a.IsLocked));
        ToggleLockCommand = new AsyncRelayCommand(ToggleLockAsync);
        ToggleProtectionCommand = new RelayCommand(ToggleProtection);
        RemoveAppCommand = new RelayCommand(RemoveApp);
        OpenLocationCommand = new RelayCommand(OpenLocation);
        RefreshCommand = new RelayCommand(Refresh);

        _configuration.Changed += OnConfigurationChanged;
        _lockManager.LockStateChanged += OnLockStateChanged;

        Reload();

        _refreshTimer = new DispatcherTimer { Interval = RefreshInterval };
        _refreshTimer.Tick += (_, _) => Refresh();
        _refreshTimer.Start();
    }

    public ObservableCollection<AppRowViewModel> Apps { get; }

    public ICollectionView AppsView { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
                AppsView.Refresh();
        }
    }

    public int SelectedCount => Apps.Count(a => a.IsSelected);

    public bool HasApps => Apps.Count > 0;

    public string StatusHeadline
    {
        get
        {
            if (Apps.Count == 0)
                return "Sin aplicaciones protegidas";

            var locked = Apps.Count(a => a.IsLocked);
            var enabled = Apps.Count(a => a.ProtectionEnabled);

            return locked > 0
                ? $"Protección activa · {locked} de {enabled} bloqueada(s)"
                : $"Protección activa · {enabled} aplicación(es) vigilada(s)";
        }
    }

    /// <summary>See <see cref="AppRowViewModel.StatusKind"/>: a token, not a brush, so the
    /// colour follows the theme instead of freezing at whatever was current when it was read.</summary>
    public string StatusKind => Apps.Count == 0
        ? "off"
        : Apps.Any(a => a.IsLocked) ? "locked" : "safe";

    public string LockSelectedCaption => SelectedCount > 0
        ? $"Bloquear seleccionadas ({SelectedCount})"
        : "Bloquear seleccionadas";

    public bool StartWithWindows
    {
        get => _startup.IsEnabled;
        set
        {
            if (value)
                _startup.Enable();
            else
                _startup.Disable();

            _configuration.UpdateSettings(s => s.StartWithWindows = value);
            Raise();
        }
    }

    public System.Windows.Input.ICommand AddAppCommand { get; }
    public System.Windows.Input.ICommand BrowseCommand { get; }
    public System.Windows.Input.ICommand SettingsCommand { get; }
    public System.Windows.Input.ICommand LockAllCommand { get; }
    public System.Windows.Input.ICommand LockSelectedCommand { get; }
    public System.Windows.Input.ICommand UnlockAllCommand { get; }
    public System.Windows.Input.ICommand ToggleLockCommand { get; }
    public System.Windows.Input.ICommand ToggleProtectionCommand { get; }
    public System.Windows.Input.ICommand RemoveAppCommand { get; }
    public System.Windows.Input.ICommand OpenLocationCommand { get; }
    public System.Windows.Input.ICommand RefreshCommand { get; }

    // --- data ---------------------------------------------------------------

    private void Reload()
    {
        var configured = _configuration.Apps;
        var statuses = _lockManager.GetStatuses().ToDictionary(s => s.AppId, StringComparer.Ordinal);

        // Remove rows for apps that are gone.
        foreach (var row in Apps.Where(r => configured.All(a => a.Id != r.Id)).ToArray())
        {
            row.SelectionChanged -= OnRowSelectionChanged;
            Apps.Remove(row);
        }

        foreach (var app in configured)
        {
            var existing = Apps.FirstOrDefault(r => string.Equals(r.Id, app.Id, StringComparison.Ordinal));
            var status = statuses.TryGetValue(app.Id, out var s) ? s : null;

            if (existing is null)
            {
                var row = new AppRowViewModel(app, status, _iconCache);
                row.SelectionChanged += OnRowSelectionChanged;
                Apps.Add(row);
            }
            else
            {
                existing.Update(app, status);
            }
        }

        RaiseSummary();
    }

    private void Refresh()
    {
        if (_disposed)
            return;

        var statuses = _lockManager.GetStatuses().ToDictionary(s => s.AppId, StringComparer.Ordinal);
        foreach (var row in Apps)
        {
            var app = _configuration.FindById(row.Id);
            if (app is not null)
                row.Update(app, statuses.TryGetValue(row.Id, out var status) ? status : null);
        }

        RaiseSummary();
    }

    private void RaiseSummary()
    {
        Raise(nameof(StatusHeadline));
        Raise(nameof(StatusKind));
        Raise(nameof(HasApps));
        Raise(nameof(SelectedCount));
        Raise(nameof(LockSelectedCaption));
    }

    private bool FilterApp(object item)
    {
        if (string.IsNullOrWhiteSpace(_searchText))
            return true;

        if (item is not AppRowViewModel row)
            return false;

        return row.DisplayName.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)
               || row.ExecutablePath.Contains(_searchText, StringComparison.OrdinalIgnoreCase);
    }

    // --- commands -----------------------------------------------------------

    private async Task LockSelectedAsync()
    {
        var ids = Apps.Where(a => a.IsSelected && a.ProtectionEnabled).Select(a => a.Id).ToArray();
        if (ids.Length == 0)
            return;

        await _lockManager.LockAsync(ids, LockReason.Manual).ConfigureAwait(true);
    }

    private async Task UnlockAllAsync()
    {
        if (!_dialogs.RequestPin("Desbloquear todas las aplicaciones"))
            return;

        await _lockManager.UnlockAllAsync(LockReason.Manual).ConfigureAwait(true);
    }

    private async Task ToggleLockAsync(object? parameter)
    {
        if (parameter is not AppRowViewModel row)
            return;

        if (row.IsLocked)
        {
            var icon = _icons.LoadIcon(_configuration.FindById(row.Id)?.IconFile);
            if (!_dialogs.RequestPin($"Desbloquear {row.DisplayName}", row.DisplayName, icon))
                return;

            await _lockManager.UnlockAsync(new[] { row.Id }, LockReason.Manual).ConfigureAwait(true);
        }
        else
        {
            await _lockManager.LockAsync(new[] { row.Id }, LockReason.Manual).ConfigureAwait(true);
        }
    }

    private void ToggleProtection(object? parameter)
    {
        if (parameter is not AppRowViewModel row)
            return;

        // Turning protection OFF is a security-relevant action: it needs the PIN.
        if (row.ProtectionEnabled && !_dialogs.RequestPin($"Desactivar la protección de {row.DisplayName}"))
            return;

        _configuration.UpdateApp(row.Id, a => a.ProtectionEnabled = !a.ProtectionEnabled);
    }

    private void RemoveApp(object? parameter)
    {
        if (parameter is not AppRowViewModel row)
            return;

        if (!_dialogs.RequestPin($"Quitar {row.DisplayName} de la lista protegida"))
            return;

        if (row.IsLocked)
        {
            // Removing a locked app without restoring it would strand its windows hidden forever.
            _lockManager.UnlockAsync(new[] { row.Id }, LockReason.Manual).GetAwaiter().GetResult();
        }

        _configuration.RemoveApp(row.Id);
    }

    private void OpenLocation(object? parameter)
    {
        if (parameter is not AppRowViewModel row)
            return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{row.ExecutablePath}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            _logger.Warn("MainVM", "Could not open the file location.", ex);
        }
    }

    private void AddManually()
    {
        var files = _dialogs.BrowseForExecutables();
        if (files is null)
            return;

        foreach (var file in files)
        {
            var app = new ProtectedApp
            {
                DisplayName = System.IO.Path.GetFileNameWithoutExtension(file),
                ExecutablePath = file,
                FileName = System.IO.Path.GetFileName(file),
            };

            try
            {
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
                app.CompanyName = info.CompanyName;
                app.ProductName = info.ProductName;
                if (!string.IsNullOrWhiteSpace(info.ProductName))
                    app.DisplayName = info.ProductName.Trim();
            }
            catch (System.IO.IOException)
            {
            }

            app.IconFile = _icons.CacheIcon(app.Id, file);
            _configuration.AddApp(app);
        }
    }

    // --- events -------------------------------------------------------------

    private void OnRowSelectionChanged(object? sender, EventArgs e)
    {
        Raise(nameof(SelectedCount));
        Raise(nameof(LockSelectedCaption));
    }

    private void OnConfigurationChanged(object? sender, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(Reload);

    private void OnLockStateChanged(object? sender, LockStateChangedEventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _refreshTimer.Stop();
        _configuration.Changed -= OnConfigurationChanged;
        _lockManager.LockStateChanged -= OnLockStateChanged;

        foreach (var row in Apps)
            row.SelectionChanged -= OnRowSelectionChanged;
    }
}
