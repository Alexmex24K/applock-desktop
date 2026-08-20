using System;
using System.Collections.Generic;
using System.Linq;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;

namespace AppLock.Core.Configuration;

/// <summary>
/// In-memory owner of the application state, with write-through persistence.
///
/// Every mutation goes through a small, explicit API rather than exposing the object graph, which
/// keeps two guarantees: nothing changes without being saved, and nothing changes without raising
/// <see cref="Changed"/> so the UI, the tray icon and the lock manager stay in sync.
/// </summary>
public sealed class ConfigurationService : IConfigurationService
{
    private const string Category = "Config";

    private readonly IStateStore _store;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private AppLockState _state;

    public ConfigurationService(IStateStore store, ILogger logger)
    {
        _store = store;
        _logger = logger;
        _state = store.Load();
        _logger.VerboseEnabled = _state.Settings.VerboseLogging;
    }

    public event EventHandler? Changed;

    public AppSettings Settings
    {
        get
        {
            lock (_gate)
                return _state.Settings;
        }
    }

    public IReadOnlyList<ProtectedApp> Apps
    {
        get
        {
            lock (_gate)
                return _state.Apps.ToArray();
        }
    }

    public ProtectedApp? FindById(string appId)
    {
        if (string.IsNullOrEmpty(appId))
            return null;

        lock (_gate)
            return _state.Apps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.Ordinal));
    }

    public ProtectedApp? FindByPath(string executablePath)
    {
        var canonical = AppIdentity.Canonicalize(executablePath);
        if (canonical.Length == 0)
            return null;

        lock (_gate)
            return _state.Apps.FirstOrDefault(a => a.Identity.MatchesPath(canonical));
    }

    public void AddApp(ProtectedApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        lock (_gate)
        {
            if (_state.Apps.Any(a => a.Identity.MatchesPath(app.ExecutablePath)))
            {
                _logger.Info(Category, $"'{app.DisplayName}' is already protected; ignoring duplicate.");
                return;
            }

            _state.Apps.Add(app);
            SaveUnlocked();
        }

        RaiseChanged();
    }

    public void RemoveApp(string appId)
    {
        lock (_gate)
        {
            var index = _state.Apps.FindIndex(a => string.Equals(a.Id, appId, StringComparison.Ordinal));
            if (index < 0)
                return;

            _state.Apps.RemoveAt(index);
            SaveUnlocked();
        }

        RaiseChanged();
    }

    public void UpdateApp(string appId, Action<ProtectedApp> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_gate)
        {
            var app = _state.Apps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.Ordinal));
            if (app is null)
                return;

            mutate(app);
            SaveUnlocked();
        }

        RaiseChanged();
    }

    public void UpdateSettings(Action<AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_gate)
        {
            mutate(_state.Settings);
            _logger.VerboseEnabled = _state.Settings.VerboseLogging;
            SaveUnlocked();
        }

        RaiseChanged();
    }

    public PinVault? GetPinVault()
    {
        lock (_gate)
            return _state.Pin;
    }

    public void SetPinVault(PinVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);

        lock (_gate)
        {
            _state.Pin = vault;
            SaveUnlocked();
        }
        // Deliberately does not raise Changed: PIN material is not UI state and the vault is
        // rewritten on every failed attempt, which would spam the UI.
    }

    public void Save()
    {
        lock (_gate)
            SaveUnlocked();
    }

    /// <summary>Discards the in-memory copy and re-reads from disk. Used by the recovery path.</summary>
    public void Reload()
    {
        lock (_gate)
            _state = _store.Load();

        RaiseChanged();
    }

    private void SaveUnlocked()
    {
        try
        {
            _store.Save(_state);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Already logged by the store. Keep running on the in-memory copy rather than crash:
            // losing the ability to persist must not release existing locks.
            _logger.Error(Category, "Configuration kept in memory only; persistence failed.");
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
