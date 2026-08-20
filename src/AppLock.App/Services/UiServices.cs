using System;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AppLock.Core.Abstractions;

namespace AppLock.App.Services;

/// <summary>Marshals Core callbacks (window-hook and timer threads) onto the WPF dispatcher.</summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher _dispatcher;

    public WpfUiDispatcher(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public bool IsOnUiThread => _dispatcher.CheckAccess();

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsOnUiThread)
            action();
        else
            _dispatcher.BeginInvoke(action, DispatcherPriority.Normal);
    }

    public void Send(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsOnUiThread)
            action();
        else
            _dispatcher.Invoke(action);
    }
}

/// <summary>
/// Turns the PNG bytes produced by Core into frozen BitmapImages, cached by key.
/// Freezing matters: these are handed to the UI thread from background threads.
/// </summary>
public sealed class IconImageCache
{
    private readonly IIconService _icons;
    private readonly ConcurrentDictionary<string, BitmapImage?> _cache = new(StringComparer.Ordinal);

    public IconImageCache(IIconService icons) => _icons = icons;

    public BitmapImage? Get(string cacheKey, string? iconFile, string? executablePath)
    {
        return _cache.GetOrAdd(cacheKey, _ =>
        {
            var bytes = _icons.LoadIcon(iconFile);
            if (bytes is null && !string.IsNullOrEmpty(executablePath))
                bytes = _icons.ExtractPng(executablePath);

            return bytes is null ? null : Decode(bytes);
        });
    }

    public void Invalidate(string cacheKey) => _cache.TryRemove(cacheKey, out _);

    public static BitmapImage? Decode(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>
/// Everything the view models need from the window layer, behind an interface so they never
/// reference a concrete Window type.
/// </summary>
public interface IDialogService
{
    /// <summary>Asks for the PIN. Returns true only on a correct entry.</summary>
    bool RequestPin(string reason, string? appName = null, byte[]? appIcon = null);

    /// <summary>Full-screen lock surface shown when someone touches a locked app.</summary>
    void ShowLockScreen(string appId, string displayName);

    void ShowMain();

    /// <summary>Opens the "which application do you want to unlock?" chooser.</summary>
    void ShowUnlockPicker();

    /// <summary>Locks the application the user is currently working in.</summary>
    void LockForegroundApplication();
    void ShowSettings();
    bool ShowFirstRunSetup();
    string[]? BrowseForExecutables();
    void ShowAddApplications();
    bool Confirm(string title, string message);
    void Inform(string title, string message);
}

/// <summary>Small helper so windows are always centred on the monitor holding the cursor.</summary>
public static class WindowPlacement
{
    public static void CenterOnActiveScreen(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var area = screen.WorkingArea;

        var source = PresentationSource.FromVisual(window);
        var scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        var scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var widthDip = area.Width / scaleX;
        var heightDip = area.Height / scaleY;

        window.Left = (area.Left / scaleX) + ((widthDip - window.Width) / 2);
        window.Top = (area.Top / scaleY) + ((heightDip - window.Height) / 2);
    }
}
