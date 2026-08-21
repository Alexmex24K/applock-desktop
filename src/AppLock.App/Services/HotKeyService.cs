using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;
using AppLock.Core.SystemIntegration;

namespace AppLock.App.Services;

/// <summary>
/// The shortcuts AppLock owns. The numeric values double as RegisterHotKey ids, so they must stay
/// distinct and stable.
/// </summary>
public enum HotKeyAction
{
    /// <summary>Open the "which application do you want to unlock?" chooser.</summary>
    UnlockPicker = 0xA110,

    /// <summary>Lock whatever application currently has the foreground.</summary>
    LockCurrent = 0xA111,

    /// <summary>Lock every protected application at once.</summary>
    LockAll = 0xA112,

    /// <summary>Unlock everything at once, after the PIN.</summary>
    UnlockAll = 0xA113,
}

/// <summary>
/// Owns AppLock's system-wide shortcut.
///
/// The registration lives on a dedicated hidden window, not on the main window. The previous
/// version hung the shortcut off MainWindow, so it silently stopped working the moment the user
/// closed that window to the tray - which is precisely when a global shortcut is wanted.
/// </summary>
public sealed class HotKeyService : IDisposable
{
    private const string Category = "HotKey";
    private const int WmHotKey = 0x0312;

    private readonly ILogger _logger;
    private readonly Dictionary<HotKeyAction, HotKeyDefinition> _registered = new();
    private readonly Dictionary<HotKeyAction, string> _errors = new();
    private HwndSource? _source;
    private bool _disposed;
    private bool _suspended;

    /// <summary>
    /// The thread that owns the shortcut window.
    ///
    /// RegisterHotKey only accepts a window handle from the calling thread; from anywhere else it
    /// fails with ERROR_WINDOW_OF_OTHER_THREAD (1408). That is not hypothetical: saving anything to
    /// the configuration raises Changed, the handler re-applies the shortcuts, and it runs on
    /// whichever thread saved - so persisting a concealed window at startup was enough to create
    /// the sink on a worker thread and leave every shortcut in the product unregistered, silently,
    /// with only a line in the log to show for it.
    /// </summary>
    private readonly System.Windows.Threading.Dispatcher _dispatcher;

    public HotKeyService(ILogger logger)
    {
        _logger = logger;
        _dispatcher = System.Windows.Application.Current?.Dispatcher
                      ?? System.Windows.Threading.Dispatcher.CurrentDispatcher;
    }

    /// <summary>Runs on the shortcut window's own thread, whoever is calling.</summary>
    private void OnOwningThread(Action action)
    {
        if (_disposed)
            return;

        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        // Nothing to register once the interface is going away, and asking a dispatcher that is
        // shutting down to run something either throws or waits for a thread that will never get
        // to it. This matters at logoff: locking everything writes to the configuration, which
        // re-applies the shortcuts, on a thread that is not the UI thread, while the UI thread is
        // being torn down.
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            return;

        try
        {
            _dispatcher.Invoke(action, System.Windows.Threading.DispatcherPriority.Send,
                System.Threading.CancellationToken.None, TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            _logger.Warn(Category, "The interface thread did not respond; shortcuts left as they were.");
        }
        catch (System.Threading.Tasks.TaskCanceledException)
        {
            // The dispatcher shut down between the check above and the call. Nothing to do.
        }
    }

    /// <summary>Raised on the UI thread when one of the shortcuts is pressed.</summary>
    public event EventHandler<HotKeyAction>? Pressed;

    /// <summary>Why a shortcut is not registered, or null when it is.</summary>
    public string? ErrorFor(HotKeyAction action) =>
        _errors.TryGetValue(action, out var error) ? error : null;

    public bool IsRegistered(HotKeyAction action) => _registered.ContainsKey(action);

    /// <summary>
    /// Registers <paramref name="hotKey"/>, replacing whatever was registered before. A definition
    /// that Windows rejects - usually because another application already owns the combination -
    /// leaves the service unregistered with <see cref="LastError"/> set, rather than throwing.
    /// </summary>
    public void Apply(HotKeyAction action, HotKeyDefinition? hotKey) =>
        OnOwningThread(() => ApplyCore(action, hotKey));

    private void ApplyCore(HotKeyAction action, HotKeyDefinition? hotKey)
    {
        if (_disposed)
            return;

        EnsureWindow();
        if (!_suspended)
            Unregister(action);
        else
            _registered.Remove(action);

        _errors.Remove(action);

        if (hotKey is null || !hotKey.IsValid)
        {
            _logger.Info(Category, $"{action}: no shortcut configured.");
            return;
        }

        // While a capture field is listening, the shortcuts are deliberately not held. Registering
        // here would take the combination straight back off the user mid-keystroke, and then
        // ResumeAll would try to register it a second time, get ERROR_HOTKEY_ALREADY_REGISTERED,
        // and throw the shortcut away - which is exactly how a newly configured shortcut ended up
        // not working at all. Remember it; ResumeAll will claim it on the way out.
        if (_suspended)
        {
            _registered[action] = hotKey.Clone();
            _logger.Info(Category,
                $"{action}: {HotKeyFormatter.Describe(hotKey)} stored; registration deferred until "
                + "the capture field releases the keyboard.");
            return;
        }

        var handle = _source?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            _errors[action] = "No se pudo crear la ventana receptora del atajo.";
            _logger.Error(Category, _errors[action]);
            return;
        }

        if (RegisterHotKey(handle, (int)action, hotKey.ToModifierFlags(), hotKey.VirtualKey))
        {
            _registered[action] = hotKey.Clone();
            _logger.Info(Category, $"{action}: registered {HotKeyFormatter.Describe(hotKey)}.");
            return;
        }

        var error = Marshal.GetLastWin32Error();
        _errors[action] = error == 1409 // ERROR_HOTKEY_ALREADY_REGISTERED
            ? "Esa combinación ya la usa otra aplicación."
            : $"Windows rechazó la combinación (error {error}).";
        _logger.Warn(Category,
            $"{action}: could not register {HotKeyFormatter.Describe(hotKey)}: {_errors[action]}");
    }

    /// <summary>
    /// Hands the shortcuts back to Windows while the user is recording a new one.
    ///
    /// Without this the settings field is unusable in the one case that matters: a registered
    /// shortcut is consumed by RegisterHotKey before any window sees it, so pressing the very
    /// combination AppLock already owns did nothing to the field - it just fired the shortcut. The
    /// same applied to any combination another application had claimed.
    /// </summary>
    public void SuspendAll() => OnOwningThread(SuspendCore);

    private void SuspendCore()
    {
        if (_disposed || _suspended)
            return;

        _suspended = true;

        var handle = _source?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
            return;

        foreach (var action in _registered.Keys)
            UnregisterHotKey(handle, (int)action);

        _logger.Info(Category, $"Suspended {_registered.Count} shortcut(s) while capturing.");
    }

    /// <summary>Re-registers everything <see cref="SuspendAll"/> released.</summary>
    public void ResumeAll() => OnOwningThread(ResumeCore);

    private void ResumeCore()
    {
        if (_disposed || !_suspended)
            return;

        _suspended = false;

        var handle = _source?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
            return;

        // Copied first: a failed re-registration rewrites _registered through Apply.
        var restore = new List<KeyValuePair<HotKeyAction, HotKeyDefinition>>(_registered);
        foreach (var (action, hotKey) in restore)
        {
            if (!RegisterHotKey(handle, (int)action, hotKey.ToModifierFlags(), hotKey.VirtualKey))
            {
                // Someone claimed it while we were not holding it. Report it rather than pretend.
                _registered.Remove(action);
                _errors[action] = "Esa combinación ya la usa otra aplicación.";
                _logger.Warn(Category,
                    $"{action}: could not be restored after capture; another application took it.");
            }
        }

        _logger.Info(Category, "Shortcuts restored after capturing.");
    }

    /// <summary>True while the shortcuts are handed back for recording.</summary>
    public bool IsSuspended => _suspended;

    private void EnsureWindow()
    {
        if (_source is not null)
            return;

        // A plain hidden top-level window. Message-only windows (HWND_MESSAGE) do not reliably
        // receive WM_HOTKEY, so this one is real but never shown, never in Alt+Tab.
        var parameters = new HwndSourceParameters("AppLock.HotKeySink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0,          // not WS_VISIBLE
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotKey)
            return IntPtr.Zero;

        var action = (HotKeyAction)wParam.ToInt32();
        if (!Enum.IsDefined(action))
            return IntPtr.Zero;

        handled = true;

        try
        {
            Pressed?.Invoke(this, action);
        }
        catch (Exception ex)
        {
            // This runs inside a window procedure; an escaping exception would take the app down.
            _logger.Error(Category, "A hot-key subscriber threw.", ex);
        }

        return IntPtr.Zero;
    }

    private void Unregister(HotKeyAction action)
    {
        if (!_registered.Remove(action) || _source is null)
            return;

        UnregisterHotKey(_source.Handle, (int)action);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        foreach (var action in new List<HotKeyAction>(_registered.Keys))
            Unregister(action);

        if (_source is null)
            return;

        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
