using System;
using System.Collections.Generic;
using System.Linq;
using AppLock.App.ViewModels;
using AppLock.App.Views;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;

namespace AppLock.App.Services;

/// <summary>
/// Owns the corner overlay that lists the currently locked applications.
///
/// This exists to fix a usability failure that turned into a real bug: a concealed window looks
/// exactly like a closed application, so users relaunched it, which produced a fresh PIN prompt and
/// left stray empty windows behind. A permanent, unmissable "these are locked" badge removes the
/// ambiguity at the source.
///
/// The overlay appears only while something is actually locked and disappears the moment nothing is.
/// </summary>
public sealed class LockOverlayService : IDisposable
{
    private const string Category = "Overlay";

    private readonly IConfigurationService _configuration;
    private readonly ILockManager _lockManager;
    private readonly IconImageCache _icons;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger _logger;
    private readonly LockOverlayViewModel _viewModel = new();

    private LockOverlayWindow? _window;
    private bool _disposed;

    public LockOverlayService(
        IConfigurationService configuration,
        ILockManager lockManager,
        IconImageCache icons,
        IUiDispatcher dispatcher,
        ILogger logger)
    {
        _configuration = configuration;
        _lockManager = lockManager;
        _icons = icons;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public void Start()
    {
        if (_disposed)
            return;

        _lockManager.LockStateChanged += OnLockStateChanged;
        _configuration.Changed += OnConfigurationChanged;
        Refresh();
    }

    private void OnLockStateChanged(object? sender, LockStateChangedEventArgs e) => Refresh();

    private void OnConfigurationChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>Recomputes the bubbles and shows or hides the window. Safe from any thread.</summary>
    public void Refresh()
    {
        if (_disposed)
            return;

        _dispatcher.Post(() =>
        {
            try
            {
                RefreshCore();
            }
            catch (Exception ex)
            {
                // A broken indicator must never take the application down with it.
                _logger.Error(Category, "Could not refresh the lock overlay.", ex);
            }
        });
    }

    private void RefreshCore()
    {
        var settings = _configuration.Settings;
        var locked = _configuration.Apps.Where(a => a.IsLocked).ToArray();

        if (!settings.ShowLockOverlay || locked.Length == 0)
        {
            Hide();
            return;
        }

        _viewModel.OverlayOpacity = Math.Clamp(settings.LockOverlayOpacity, 0.15, 1.0);
        _viewModel.BubbleSize = Math.Clamp(settings.LockOverlayBubbleSize, 28, 72);
        var changed = _viewModel.Replace(LockOverlayViewModel.BuildBubbles(
            locked,
            Math.Clamp(settings.LockOverlayMaxBubbles, 1, 12),
            app => _icons.Get(app.Id, app.IconFile, app.ExecutablePath)));

        Show(reassert: changed);
    }

    /// <param name="reassert">
    /// Whether to re-claim the top of the z-order and re-place the window. Doing that on every
    /// refresh made the overlay twitch whenever any unrelated setting was saved, so it is now
    /// reserved for the moments when the overlay's contents actually changed.
    /// </param>
    private void Show(bool reassert)
    {
        var settings = _configuration.Settings;

        if (_window is null)
        {
            // The corner has to be set before the first layout: assigning it afterwards was the
            // whole reason a non-default position appeared to be ignored until something else
            // happened to refresh the overlay.
            _window = new LockOverlayWindow
            {
                DataContext = _viewModel,
                Corner = settings.LockOverlayCorner,
            };

            _window.Closed += (_, _) => _window = null;
            _window.Show();
            _logger.Debug(Category, $"Overlay shown at {settings.LockOverlayCorner}.");
            return;
        }

        if (!_window.IsVisible)
        {
            _window.Show();
            reassert = true;
        }

        _window.Corner = settings.LockOverlayCorner;

        if (!reassert)
        {
            // The corner is cheap to re-apply and has to follow the setting immediately, even when
            // the bubbles themselves have not changed.
            _window.Reposition();
            return;
        }

        // Another topmost window (a lock screen, a full-screen app) may have taken the top slot.
        _window.Topmost = false;
        _window.Topmost = true;
        _window.Reposition();
    }

    private void Hide()
    {
        if (_window is null)
            return;

        _window.Close();
        _window = null;
        _logger.Debug(Category, "Overlay hidden - nothing is locked.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _lockManager.LockStateChanged -= OnLockStateChanged;
        _configuration.Changed -= OnConfigurationChanged;

        _dispatcher.Send(() =>
        {
            _window?.Close();
            _window = null;
        });
    }
}
