using System;
using System.Drawing;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;
using WinForms = System.Windows.Forms;

namespace AppLock.App.Services;

/// <summary>
/// System-tray presence. AppLock lives here: the main window is just a viewer that can be closed
/// at any time without stopping protection.
///
/// NotifyIcon comes from WindowsForms because WPF has no tray API; pulling in a third-party package
/// for this in a security product is not a trade worth making.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly IConfigurationService _configuration;
    private readonly ILockManager _lockManager;
    private readonly IDialogService _dialogs;
    private readonly IPinService _pin;
    private readonly ILogger _logger;

    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ToolStripMenuItem _statusItem;
    private readonly WinForms.ToolStripMenuItem _lockAllItem;
    private readonly WinForms.ToolStripMenuItem _unlockAllItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;

    private Icon? _baseIcon;
    private Icon? _lockedIcon;
    private Icon? _unlockedIcon;
    private bool _disposed;

    /// <summary>Raised when the user picks Exit and the exit policy allowed it.</summary>
    public event EventHandler? ExitRequested;

    public TrayService(
        IConfigurationService configuration,
        ILockManager lockManager,
        IDialogService dialogs,
        IPinService pin,
        ILogger logger)
    {
        _configuration = configuration;
        _lockManager = lockManager;
        _dialogs = dialogs;
        _pin = pin;
        _logger = logger;

        LoadIcons();

        var menu = new WinForms.ContextMenuStrip
        {
            ShowImageMargin = false,
            RenderMode = WinForms.ToolStripRenderMode.System,
        };

        var openItem = new WinForms.ToolStripMenuItem("Abrir AppLock", null, (_, _) => _dialogs.ShowMain())
        {
            Font = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold),
        };
        _lockAllItem = new WinForms.ToolStripMenuItem("Bloquear todo", null, OnLockAll);
        _unlockAllItem = new WinForms.ToolStripMenuItem("Desbloquear todo...", null, OnUnlockAll);
        _statusItem = new WinForms.ToolStripMenuItem("Estado: sin aplicaciones") { Enabled = false };
        var settingsItem = new WinForms.ToolStripMenuItem("Configuración...", null, (_, _) => _dialogs.ShowSettings());
        _exitItem = new WinForms.ToolStripMenuItem("Salir", null, OnExit);

        menu.Items.Add(openItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_lockAllItem);
        menu.Items.Add(_unlockAllItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_statusItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _unlockedIcon ?? _baseIcon,
            Text = "AppLock",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _notifyIcon.DoubleClick += (_, _) => _dialogs.ShowMain();

        _lockManager.LockStateChanged += (_, _) => Refresh();
        _configuration.Changed += (_, _) => Refresh();

        Refresh();
    }

    /// <summary>Rebuilds the icon, tooltip and menu state from the current lock status.</summary>
    public void Refresh()
    {
        if (_disposed)
            return;

        try
        {
            var apps = _configuration.Apps;
            var locked = 0;
            var protectedCount = 0;
            foreach (var app in apps)
            {
                if (app.ProtectionEnabled)
                    protectedCount++;
                if (app.IsLocked)
                    locked++;
            }

            var status = protectedCount == 0
                ? "Sin aplicaciones protegidas"
                : locked > 0
                    ? $"{locked} bloqueada(s) de {protectedCount}"
                    : $"{protectedCount} protegida(s), ninguna bloqueada";

            _statusItem.Text = $"Estado: {status}";
            _notifyIcon.Text = Truncate($"AppLock - {status}", 63);
            _notifyIcon.Icon = locked > 0 ? _lockedIcon ?? _baseIcon : _unlockedIcon ?? _baseIcon;

            _lockAllItem.Enabled = protectedCount > 0;
            _unlockAllItem.Enabled = locked > 0;
            _exitItem.Visible = _configuration.Settings.ExitProtection != ExitProtectionMode.AlwaysOn;
        }
        catch (ObjectDisposedException)
        {
            // The tray icon went away during shutdown.
        }
    }

    public void Notify(string title, string message)
    {
        if (_disposed || !_configuration.Settings.ShowTrayNotifications)
            return;

        try
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = message;
            _notifyIcon.BalloonTipIcon = WinForms.ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(3000);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async void OnLockAll(object? sender, EventArgs e)
    {
        await _lockManager.LockAllAsync(LockReason.Manual).ConfigureAwait(true);
        Notify("AppLock", "Aplicaciones protegidas bloqueadas.");
    }

    private async void OnUnlockAll(object? sender, EventArgs e)
    {
        if (!_dialogs.RequestPin("Desbloquear todas las aplicaciones"))
            return;

        await _lockManager.UnlockAllAsync(LockReason.Manual).ConfigureAwait(true);
        Notify("AppLock", "Todas las aplicaciones han sido desbloqueadas.");
    }

    private void OnExit(object? sender, EventArgs e)
    {
        var mode = _configuration.Settings.ExitProtection;

        switch (mode)
        {
            case ExitProtectionMode.AlwaysOn:
                _dialogs.Inform("AppLock",
                    "La protección está configurada como \"siempre activa\". "
                    + "Cambie esta opción en Configuración > Seguridad para poder salir.");
                return;

            case ExitProtectionMode.RequirePin when !_pin.IsConfigured:
                break;

            case ExitProtectionMode.RequirePin:
                if (!_dialogs.RequestPin("Cerrar AppLock y detener la supervisión"))
                    return;
                break;
        }

        if (_lockManager.AnyLocked && !_dialogs.Confirm("Cerrar AppLock",
                "Hay aplicaciones bloqueadas. Si cierra AppLock seguirán ocultas hasta que "
                + "vuelva a abrirlo e introduzca el PIN.\n\n¿Desea cerrar de todos modos?"))
        {
            return;
        }

        _logger.Info("Tray", "Exit requested by the user.");
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private void LoadIcons()
    {
        try
        {
            var stream = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/applock.ico", UriKind.Absolute))?.Stream;

            if (stream is null)
                return;

            using (stream)
                _baseIcon = new Icon(stream, new Size(32, 32));

            // Greyscale like the rest of the interface: bright means "locked, look at me",
            // muted means "protected but open".
            _lockedIcon = WithStatusDot(_baseIcon, Color.FromArgb(255, 0xED, 0xED, 0xED));
            _unlockedIcon = WithStatusDot(_baseIcon, Color.FromArgb(255, 0x9C, 0xA3, 0xAF));
        }
        catch (Exception ex) when (ex is System.IO.IOException or ArgumentException)
        {
            _logger.Warn("Tray", "Could not load the tray icon; falling back to the default.", ex);
        }
    }

    /// <summary>
    /// Paints a small coloured dot in the corner so the tray tells the protection state at a glance
    /// without needing three separate icon files.
    /// </summary>
    private static Icon? WithStatusDot(Icon? source, Color color)
    {
        if (source is null)
            return null;

        try
        {
            using var bitmap = source.ToBitmap();
            using var graphics = Graphics.FromImage(bitmap);
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            var diameter = Math.Max(8, bitmap.Width / 2.6f);
            var x = bitmap.Width - diameter - 1;
            var y = bitmap.Height - diameter - 1;

            using var ring = new SolidBrush(Color.FromArgb(255, 0x11, 0x18, 0x27));
            graphics.FillEllipse(ring, x - 1.5f, y - 1.5f, diameter + 3, diameter + 3);
            using var brush = new SolidBrush(color);
            graphics.FillEllipse(brush, x, y, diameter, diameter);

            var handle = bitmap.GetHicon();
            try
            {
                // Clone so the icon survives DestroyIcon on the temporary handle.
                using var temporary = Icon.FromHandle(handle);
                return (Icon)temporary.Clone();
            }
            finally
            {
                NativeIcon.DestroyIcon(handle);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            return source;
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _lockedIcon?.Dispose();
        _unlockedIcon?.Dispose();
        _baseIcon?.Dispose();
    }
}

internal static class NativeIcon
{
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);
}
