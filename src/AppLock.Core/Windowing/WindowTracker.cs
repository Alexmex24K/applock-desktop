using System;
using System.Collections.Generic;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;

namespace AppLock.Core.Windowing;

/// <summary>
/// The watchdog. Listens to the system-wide accessibility event stream so a protected window that
/// reappears is re-hidden within tens of milliseconds instead of at the next poll tick.
///
/// Design notes:
///  - WINEVENT_OUTOFCONTEXT means no DLL injection. We never load code into Chrome or any other
///    process, which keeps us out of anti-malware heuristics and away from Chromium's sandbox.
///  - The hook callback runs on our dedicated pump thread and must return fast: it filters and
///    forwards, and every subscriber is expected to be non-blocking.
///  - WINEVENT_SKIPOWNPROCESS keeps our own lock screen from feeding the loop.
///  - The delegate is held in a field. If it were collected the hook would fire into freed memory.
/// </summary>
public sealed class WindowTracker : IWindowTracker
{
    private const string Category = "WindowTracker";

    private static readonly (uint Min, uint Max, WindowEventKind Kind)[] HookedEvents =
    {
        (NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, WindowEventKind.Foreground),
        (NativeMethods.EVENT_SYSTEM_MINIMIZEEND, NativeMethods.EVENT_SYSTEM_MINIMIZEEND, WindowEventKind.MinimizeEnd),
        (NativeMethods.EVENT_OBJECT_CREATE, NativeMethods.EVENT_OBJECT_CREATE, WindowEventKind.Created),
        (NativeMethods.EVENT_OBJECT_SHOW, NativeMethods.EVENT_OBJECT_SHOW, WindowEventKind.Shown),
        (NativeMethods.EVENT_OBJECT_UNCLOAKED, NativeMethods.EVENT_OBJECT_UNCLOAKED, WindowEventKind.Uncloaked),
    };

    private readonly ILogger _logger;
    private readonly List<IntPtr> _hooks = new();
    private readonly object _gate = new();

    // Held so the GC cannot collect the callback while Windows still has the pointer.
    private NativeMethods.WinEventProc? _callback;
    private MessageLoopThread? _pump;
    private bool _disposed;

    public WindowTracker(ILogger logger) => _logger = logger;

    public event EventHandler<WindowEventArgs>? WindowEvent;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
                return _pump is { IsRunning: true } && _hooks.Count > 0;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _pump is not null)
                return;

            _callback = OnWinEvent;
            _pump = new MessageLoopThread("AppLock.WinEventPump");
            _pump.Started += RegisterHooks;
            _pump.Stopping += UnregisterHooks;
            _pump.Start();

            if (_hooks.Count == 0)
                _logger.Error(Category, "No WinEvent hook could be installed; re-concealment will be poll-only.");
            else
                _logger.Info(Category, $"Installed {_hooks.Count} WinEvent hooks.");
        }
    }

    public void Stop()
    {
        MessageLoopThread? pump;
        lock (_gate)
        {
            pump = _pump;
            _pump = null;
        }

        pump?.Dispose();
    }

    private void RegisterHooks()
    {
        foreach (var (min, max, _) in HookedEvents)
        {
            var hook = NativeMethods.SetWinEventHook(min, max, IntPtr.Zero, _callback!, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            if (hook != IntPtr.Zero)
                _hooks.Add(hook);
            else
                _logger.Warn(Category, $"SetWinEventHook failed for event range 0x{min:X}-0x{max:X}.");
        }
    }

    private void UnregisterHooks()
    {
        foreach (var hook in _hooks)
            NativeMethods.UnhookWinEvent(hook);

        _hooks.Clear();
        _callback = null;
    }

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        // The event stream is extremely chatty: caret moves, menu items, list rows. Only whole
        // top-level windows are relevant, and filtering here keeps the pump responsive.
        if (idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF)
            return;

        if (hwnd == IntPtr.Zero)
            return;

        var kind = MapKind(eventType);
        if (kind is not { } eventKind)
            return;

        var handler = WindowEvent;
        if (handler is null)
            return;

        try
        {
            handler(this, new WindowEventArgs { Handle = hwnd, Kind = eventKind });
        }
        catch (Exception ex)
        {
            // An exception escaping into unmanaged code would take the process down.
            _logger.Error(Category, "Subscriber threw inside the WinEvent callback.", ex);
        }
    }

    private static WindowEventKind? MapKind(uint eventType) => eventType switch
    {
        NativeMethods.EVENT_SYSTEM_FOREGROUND => WindowEventKind.Foreground,
        NativeMethods.EVENT_SYSTEM_MINIMIZEEND => WindowEventKind.MinimizeEnd,
        NativeMethods.EVENT_OBJECT_CREATE => WindowEventKind.Created,
        NativeMethods.EVENT_OBJECT_SHOW => WindowEventKind.Shown,
        NativeMethods.EVENT_OBJECT_UNCLOAKED => WindowEventKind.Uncloaked,
        _ => null,
    };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        Stop();
    }
}
