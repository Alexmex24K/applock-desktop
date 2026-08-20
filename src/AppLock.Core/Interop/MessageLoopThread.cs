using System;
using System.Threading;

namespace AppLock.Core.Interop;

/// <summary>
/// A dedicated STA thread running a classic GetMessage/DispatchMessage pump.
/// SetWinEventHook only delivers callbacks to a thread that pumps messages, and we deliberately
/// keep that off the WPF UI thread so a slow UI can never delay re-concealment.
/// </summary>
internal sealed class MessageLoopThread : IDisposable
{
    private readonly string _name;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private uint _threadId;
    private volatile bool _disposed;

    /// <summary>Runs once on the loop thread before pumping starts. Register hooks here.</summary>
    public event Action? Started;

    /// <summary>Runs on the loop thread after the pump exits. Unregister hooks here.</summary>
    public event Action? Stopping;

    public MessageLoopThread(string name)
    {
        _name = name;
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = name,
        };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public bool IsRunning => _thread.IsAlive && !_disposed;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _thread.Start();
        // Guard against a hook being registered before the pump exists.
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Marshals an action onto the loop thread by posting it as a message-less callback.</summary>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!IsRunning)
            return;

        // Actions are queued via a synchronization context installed on the loop thread; if the
        // pump is not up yet the action simply runs inline on the caller.
        var context = _context;
        if (context is null)
            action();
        else
            context.Post(_ => action(), null);
    }

    private WindowsMessageSynchronizationContext? _context;

    private void Run()
    {
        _threadId = NativeMethods.GetCurrentThreadId();
        _context = new WindowsMessageSynchronizationContext(_threadId);
        SynchronizationContext.SetSynchronizationContext(_context);

        try
        {
            Started?.Invoke();
        }
        catch (Exception)
        {
            // A failed hook registration must not kill the pump; the caller logs it.
        }

        _ready.Set();

        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WindowsMessageSynchronizationContext.WmRunAction)
            {
                _context.Execute(msg.wParam);
                continue;
            }

            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }

        try
        {
            Stopping?.Invoke();
        }
        catch (Exception)
        {
            // Nothing useful to do while tearing down.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_threadId != 0)
            NativeMethods.PostThreadMessage(_threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);

        if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(3)))
        {
            // The pump is wedged (a hook callback is blocked). The thread is a background thread,
            // so the process can still exit; we just stop waiting.
        }

        _ready.Dispose();
    }

    public override string ToString() => $"MessageLoopThread({_name})";
}

/// <summary>Posts callbacks onto the pump using a private window message plus a handle table.</summary>
internal sealed class WindowsMessageSynchronizationContext : SynchronizationContext
{
    public const uint WmRunAction = 0x0400 + 0x4C4B; // WM_APP-ish, unlikely to collide

    private readonly uint _threadId;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, Action> _pending = new();
    private long _nextId;

    public WindowsMessageSynchronizationContext(uint threadId) => _threadId = threadId;

    public override void Post(SendOrPostCallback d, object? state)
    {
        var id = new IntPtr(Interlocked.Increment(ref _nextId));
        _pending[id] = () => d(state);
        if (!NativeMethods.PostThreadMessage(_threadId, WmRunAction, id, IntPtr.Zero))
            _pending.TryRemove(id, out _);
    }

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public void Execute(IntPtr id)
    {
        if (_pending.TryRemove(id, out var action))
            action();
    }
}
