using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenTime;

/// <summary>
/// Asynchronous, bounded icon loader supporting disk PNG cache, Win32 executables,
/// and modern UWP/MSIX apps via IShellItemImageFactory on a single dedicated STA worker.
/// Never blocks the UI thread on file or shell I/O.
/// </summary>
internal sealed class AppIconResolver : IDisposable
{
    private const int IconPixels = 32;
    private const int MaxQueueDepth = 64;
    private readonly string _iconDirectory;
    private readonly Action<string, ImageSource?> _onResolved;
    private readonly BlockingCollection<Request> _queue = new(MaxQueueDepth);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);
    private readonly Thread _worker;
    private volatile bool _disposed;

    private sealed record Request(string AppId, string? ExecutablePath, string? Aumid);

    public AppIconResolver(string dataDirectory, Action<string, ImageSource?> onResolved)
    {
        _iconDirectory = Path.Combine(dataDirectory, "icons");
        _onResolved = onResolved;
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "ScreenTime.IconResolver",
            Priority = ThreadPriority.BelowNormal
        };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    public void Enqueue(string appId, string? executablePath, string? aumid)
    {
        if (_disposed || string.IsNullOrWhiteSpace(appId)) return;
        if (!_inFlight.TryAdd(appId, 0)) return;
        try
        {
            if (!_queue.TryAdd(new Request(appId, executablePath, aumid)))
                _inFlight.TryRemove(appId, out _);
        }
        catch (InvalidOperationException)
        {
            _inFlight.TryRemove(appId, out _);
        }
    }

    public void ClearDiskCache()
    {
        if (!Directory.Exists(_iconDirectory)) return;
        foreach (string file in Directory.EnumerateFiles(_iconDirectory, "*.png"))
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void WorkerLoop()
    {
        try
        {
            foreach (var request in _queue.GetConsumingEnumerable())
            {
                if (_disposed) break;
                ImageSource? icon = null;
                try
                {
                    icon = Resolve(request);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("IconResolver", $"Failed to resolve icon for {request.AppId}", ex);
                }
                finally
                {
                    _inFlight.TryRemove(request.AppId, out _);
                }
                if (!_disposed)
                {
                    try { _onResolved(request.AppId, icon); }
                    catch (Exception ex) { AppLogger.Warn("IconResolver", "Icon callback failed", ex); }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("IconResolver", "Worker loop exited unexpectedly", ex);
        }
    }

    private BitmapSource? Resolve(Request request)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.AppId))).Substring(0, 24);
        string cacheFile = Path.Combine(_iconDirectory, key + ".png");

        BitmapSource? source = TryLoadCachedPng(cacheFile);
        if (source != null) return source;

        if (!string.IsNullOrWhiteSpace(request.Aumid))
            source = TryExtractShellAppIcon(request.Aumid);

        if (source == null && !string.IsNullOrWhiteSpace(request.ExecutablePath) && File.Exists(request.ExecutablePath))
            source = TryExtractExecutableIcon(request.ExecutablePath);

        if (source != null) TrySaveCachedPng(cacheFile, source);
        return source;
    }

    private static BitmapSource? TryLoadCachedPng(string file)
    {
        if (!File.Exists(file)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = IconPixels;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static BitmapSource? TryExtractExecutableIcon(string path)
    {
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(IconPixels, IconPixels));
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    private static BitmapSource? TryExtractShellAppIcon(string aumid)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(@"shell:AppsFolder\" + aumid, IntPtr.Zero, ref iid, out factory);
            if (hr != 0 || factory == null) return null;
            // SIIGBF_BIGGERSIZEOK (0x01) | SIIGBF_ICONONLY (0x04)
            hr = factory.GetImage(new NativeSize { Width = IconPixels, Height = IconPixels }, 0x05, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                hr = factory.GetImage(new NativeSize { Width = IconPixels, Height = IconPixels }, 0x01, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero) return null;
            }
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(IconPixels, IconPixels));
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or NotSupportedException)
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    private void TrySaveCachedPng(string cacheFile, BitmapSource source)
    {
        try
        {
            Directory.CreateDirectory(_iconDirectory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var memory = new MemoryStream();
            encoder.Save(memory);
            AtomicFile.WriteAllBytes(cacheFile, memory.ToArray(), writeThrough: false, maxAttempts: 2);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        try { _worker.Join(TimeSpan.FromSeconds(1)); } catch { }
        _queue.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width; public int Height; }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory? ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
