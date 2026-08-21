using System;
using System.Threading;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;

namespace AppLock.Core.SystemIntegration;

/// <summary>
/// Fires once when the machine has been idle (no keyboard or mouse) for longer than the threshold.
/// GetLastInputInfo is session-wide and costs nothing, so a 15-second tick is plenty.
/// The event is edge-triggered: it will not fire again until the user comes back.
/// </summary>
public sealed class IdleMonitor : IIdleMonitor
{
    private const string Category = "Idle";
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);

    private readonly ILogger _logger;
    private Timer? _timer;
    private bool _alreadyFired;
    private bool _disposed;

    public IdleMonitor(ILogger logger) => _logger = logger;

    public event EventHandler? IdleThresholdReached;

    public TimeSpan Threshold { get; set; } = TimeSpan.FromMinutes(10);

    public bool Enabled { get; set; }

    public void Start()
    {
        if (_disposed || _timer is not null)
            return;

        _timer = new Timer(_ => Tick(), null, TickInterval, TickInterval);
        _logger.Info(Category, "Idle monitor started.");
    }

    public TimeSpan GetIdleTime()
    {
        var info = new NativeMethods.LASTINPUTINFO
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.LASTINPUTINFO>(),
        };

        if (!NativeMethods.GetLastInputInfo(ref info))
            return TimeSpan.Zero;

        // Both values are 32-bit millisecond tick counts that wrap every ~49.7 days; unchecked
        // subtraction gives the correct delta across the wrap.
        var elapsed = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsed);
    }

    private void Tick()
    {
        if (_disposed)
            return;

        try
        {
            if (!Enabled)
            {
                _alreadyFired = false;
                return;
            }

            var idle = GetIdleTime();

            if (idle < Threshold)
            {
                _alreadyFired = false;
                return;
            }

            if (_alreadyFired)
                return;

            _alreadyFired = true;
            _logger.Info(Category, $"Idle for {idle.TotalMinutes:F1} min; threshold reached.");
            IdleThresholdReached?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.Error(Category, "Idle tick failed.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
    }
}

/// <summary>
/// Bridges Windows session and power notifications: lock the protected apps when the user locks
/// the workstation, and re-impose concealment after resuming from sleep (window state can drift
/// across a suspend, and DWM is re-initialised).
/// </summary>
public sealed class SessionMonitor : ISessionMonitor
{
    private const string Category = "Session";

    private readonly ILogger _logger;
    private bool _subscribed;
    private bool _disposed;

    public SessionMonitor(ILogger logger) => _logger = logger;

    public event EventHandler? SessionLocked;
    public event EventHandler? SystemResumed;
    public event EventHandler? SessionEnding;
    public event EventHandler? SystemSuspending;

    public void Start()
    {
        if (_disposed || _subscribed)
            return;

        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
        _subscribed = true;
        _logger.Info(Category, "Session monitor started.");
    }

    private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        // Logging off arrives here as well as through SessionEnding, and which of the two comes
        // first is not guaranteed. Both are wired; locking twice costs nothing, missing it does.
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLogoff)
        {
            _logger.Info(Category, "Session event: SessionLogoff.");
            SafeRaise(SessionEnding);
            return;
        }

        if (e.Reason is not (Microsoft.Win32.SessionSwitchReason.SessionLock
            or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect
            or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect))
        {
            return;
        }

        _logger.Info(Category, $"Session event: {e.Reason}.");
        SafeRaise(SessionLocked);
    }

    /// <summary>
    /// Logging off, shutting down or restarting. Raised before Windows starts closing things, which
    /// is the only moment left to write down that everything should come back locked.
    /// </summary>
    private void OnSessionEnding(object sender, Microsoft.Win32.SessionEndingEventArgs e)
    {
        _logger.Info(Category, $"Session ending: {e.Reason}.");
        SafeRaise(SessionEnding);
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        // Sleep and hibernate both arrive as Suspend; Windows does not distinguish them here, and
        // for this purpose there is no difference - the machine is being left unattended.
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
        {
            _logger.Info(Category, "Power event: Suspend.");
            SafeRaise(SystemSuspending);
            return;
        }

        if (e.Mode != Microsoft.Win32.PowerModes.Resume)
            return;

        _logger.Info(Category, "System resumed from sleep.");
        SafeRaise(SystemResumed);
    }

    private void SafeRaise(EventHandler? handler)
    {
        try
        {
            handler?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.Error(Category, "A system-event subscriber threw.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (!_subscribed)
            return;

        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _subscribed = false;
    }
}
