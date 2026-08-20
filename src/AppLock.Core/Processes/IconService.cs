using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Interop;

namespace AppLock.Core.Processes;

/// <summary>
/// Extracts executable icons as PNG bytes and caches them on disk.
///
/// PNG bytes rather than an Icon/ImageSource keeps Core free of any UI framework: the WPF layer
/// turns the bytes into a BitmapImage. Extraction prefers the shell's 48x48 image list, which gives
/// a far crisper result than ExtractAssociatedIcon's 32x32, and falls back down a ladder.
/// </summary>
public sealed class IconService : IIconService
{
    private const string Category = "Icons";

    private readonly ILogger _logger;
    private readonly IStateStore _store;

    public IconService(ILogger logger, IStateStore store)
    {
        _logger = logger;
        _store = store;
    }

    public string? CacheIcon(string appId, string executablePath)
    {
        var png = ExtractPng(executablePath);
        if (png is null)
            return null;

        try
        {
            Directory.CreateDirectory(_store.IconDirectory);
            var fileName = appId + ".png";
            File.WriteAllBytes(Path.Combine(_store.IconDirectory, fileName), png);
            return fileName;
        }
        catch (IOException ex)
        {
            _logger.Warn(Category, $"Could not cache icon for '{executablePath}'.", ex);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Warn(Category, $"Access denied caching icon for '{executablePath}'.", ex);
            return null;
        }
    }

    public byte[]? LoadIcon(string? iconFile)
    {
        if (string.IsNullOrEmpty(iconFile))
            return null;

        try
        {
            var path = Path.Combine(_store.IconDirectory, iconFile);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public byte[]? ExtractPng(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return null;

        var handle = TryGetShellIcon(executablePath, ShellInterop.SHIL_EXTRALARGE)
                     ?? TryGetShellIcon(executablePath, ShellInterop.SHIL_LARGE)
                     ?? TryGetBasicIcon(executablePath);

        if (handle is not { } hIcon || hIcon == IntPtr.Zero)
            return null;

        try
        {
            using var icon = Icon.FromHandle(hIcon);
            using var bitmap = icon.ToBitmap();
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
        catch (ArgumentException ex)
        {
            _logger.Debug(Category, $"Icon conversion failed for '{executablePath}': {ex.Message}");
            return null;
        }
        catch (ExternalException ex)
        {
            _logger.Debug(Category, $"GDI+ refused the icon for '{executablePath}': {ex.Message}");
            return null;
        }
        finally
        {
            ShellInterop.DestroyIcon(hIcon);
        }
    }

    /// <summary>Pulls the icon out of the shell's system image list at the requested size class.</summary>
    private static IntPtr? TryGetShellIcon(string path, int sizeClass)
    {
        try
        {
            var info = default(ShellInterop.SHFILEINFO);
            var result = ShellInterop.SHGetFileInfo(path, 0, ref info,
                (uint)Marshal.SizeOf(info),
                ShellInterop.SHGFI_SYSICONINDEX);

            if (result == IntPtr.Zero)
                return null;

            var iid = typeof(ShellInterop.IImageList).GUID;
            if (ShellInterop.SHGetImageList(sizeClass, ref iid, out var imageList) != 0 || imageList is null)
                return null;

            try
            {
                return imageList.GetIcon(info.iIcon, ShellInterop.ILD_TRANSPARENT, out var hIcon) == 0
                    ? hIcon
                    : null;
            }
            finally
            {
                Marshal.FinalReleaseComObject(imageList);
            }
        }
        catch (COMException)
        {
            return null;
        }
        catch (MarshalDirectiveException)
        {
            return null;
        }
    }

    private static IntPtr? TryGetBasicIcon(string path)
    {
        var info = default(ShellInterop.SHFILEINFO);
        var result = ShellInterop.SHGetFileInfo(path, 0, ref info,
            (uint)Marshal.SizeOf(info),
            ShellInterop.SHGFI_ICON | ShellInterop.SHGFI_LARGEICON);

        return result == IntPtr.Zero || info.hIcon == IntPtr.Zero ? null : info.hIcon;
    }
}
