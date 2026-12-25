using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using ClipVault.Models;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
using IDataObject = System.Windows.IDataObject;

namespace ClipVault.Services;

public sealed class ClipboardMonitor : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;

    private readonly VaultStore _store;
    private readonly OcrService _ocr;
    private readonly HwndSource _hwndSource;
    private string _suppressedHash = string.Empty;
    private DateTimeOffset _suppressUntil = DateTimeOffset.MinValue;
    private bool _disposed;

    public bool IsPaused { get; set; }
    public event Action<ClipItem, bool>? ClipCaptured;

    public ClipboardMonitor(VaultStore store, OcrService ocr)
    {
        _store = store;
        _ocr = ocr;
        IsPaused = store.Settings.StartPaused;

        var parameters = new HwndSourceParameters("ClipVaultClipboardListener")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        AddClipboardFormatListener(_hwndSource.Handle);
    }

    public void SuppressHash(string hash, int milliseconds = 900)
    {
        _suppressedHash = hash;
        _suppressUntil = DateTimeOffset.Now.AddMilliseconds(milliseconds);
    }

    public void CopyTextToClipboard(string text, bool asPlainText = true, string? rtfContent = null)
    {
        var hash = SmartDetector.ComputeTextHash(text);
        SuppressHash(hash);

        try
        {
            if (!asPlainText && !string.IsNullOrWhiteSpace(rtfContent))
            {
                var data = new System.Windows.DataObject();
                data.SetData(DataFormats.UnicodeText, text, true);
                data.SetData(DataFormats.Rtf, rtfContent, true);
                Clipboard.SetDataObject(data, true);
            }
            else
            {
                Clipboard.SetText(text, System.Windows.TextDataFormat.UnicodeText);
            }
        }
        catch
        {
            // Clipboard temporarily locked by another process
        }
    }

    public void CopyImageToClipboard(string imagePath)
    {
        if (!File.Exists(imagePath)) return;
        try
        {
            var bytes = File.ReadAllBytes(imagePath);
            SuppressHash(SmartDetector.ComputeSha256Hex(bytes));

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(bytes);
            bitmap.EndInit();
            bitmap.Freeze();
            Clipboard.SetImage(bitmap);
        }
        catch
        {
            // Ignore locked clipboard
        }
    }

    public void CopyFilesToClipboard(IReadOnlyList<string> filePaths)
    {
        var existing = filePaths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0) return;

        var joined = string.Join(Environment.NewLine, existing);
        SuppressHash(SmartDetector.ComputeTextHash("FILES:" + joined));

        try
        {
            var collection = new StringCollection();
            collection.AddRange(existing.ToArray());
            Clipboard.SetFileDropList(collection);
        }
        catch
        {
            // Ignore locked clipboard
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate && !IsPaused)
        {
            handled = true;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(CaptureClipboardWithRetry);
        }
        return IntPtr.Zero;
    }

    private void CaptureClipboardWithRetry()
    {
        if (IsPaused) return;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                CaptureClipboardOnce();
                return;
            }
            catch (COMException)
            {
                Thread.Sleep(35);
            }
            catch
            {
                return;
            }
        }
    }

    private void CaptureClipboardOnce()
    {
        var data = Clipboard.GetDataObject();
        if (data is null) return;

        if (_store.Settings.RespectWindowsPrivacyFlags && IsMarkedPrivate(data))
            return;

        var sourceApp = GetForegroundProcessName();

        // 1. Files
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            var joined = string.Join(Environment.NewLine, files);
            var hash = SmartDetector.ComputeTextHash("FILES:" + joined);
            if (IsSuppressed(hash)) return;

            var (item, isNew) = _store.AddFiles(files, sourceApp);
            ClipCaptured?.Invoke(item, isNew);
            return;
        }

        // 2. Images / Screenshots
        if (data.GetDataPresent(DataFormats.Bitmap))
        {
            var bmp = Clipboard.GetImage();
            if (bmp is not null && bmp.PixelWidth > 0 && bmp.PixelHeight > 0)
            {
                var pngBytes = EncodePng(bmp);
                var hash = SmartDetector.ComputeSha256Hex(pngBytes);
                if (IsSuppressed(hash)) return;

                var (item, isNew) = _store.AddImage(pngBytes, bmp.PixelWidth, bmp.PixelHeight, sourceApp);
                if (isNew && _store.Settings.AutoOcr)
                {
                    _ocr.Enqueue(item);
                }
                ClipCaptured?.Invoke(item, isNew);
                return;
            }
        }

        // 3. Text (+ optional RTF for rich paste toggle)
        if (data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text))
        {
            var text = data.GetData(DataFormats.UnicodeText) as string
                       ?? data.GetData(DataFormats.Text) as string;
            if (string.IsNullOrWhiteSpace(text)) return;

            var hash = SmartDetector.ComputeTextHash(text);
            if (IsSuppressed(hash)) return;

            string? rtf = null;
            if (data.GetDataPresent(DataFormats.Rtf))
            {
                rtf = data.GetData(DataFormats.Rtf) as string;
            }

            var (item, isNew) = _store.AddText(text, sourceApp, rtf);
            ClipCaptured?.Invoke(item, isNew);
        }
    }

    private bool IsSuppressed(string hash) =>
        DateTimeOffset.Now <= _suppressUntil &&
        string.Equals(_suppressedHash, hash, StringComparison.Ordinal);

    private static bool IsMarkedPrivate(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing"))
                return true;

            if (data.GetDataPresent("CanIncludeInClipboardHistory"))
            {
                var raw = data.GetData("CanIncludeInClipboardHistory");
                if (raw is MemoryStream ms && ms.Length >= 4)
                {
                    var bytes = new byte[4];
                    ms.Position = 0;
                    _ = ms.Read(bytes, 0, 4);
                    if (BitConverter.ToInt32(bytes, 0) == 0)
                        return true;
                }
            }
        }
        catch
        {
            // Do not crash on custom clipboard formats
        }
        return false;
    }

    private static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static string GetForegroundProcessName()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return string.Empty;
            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return string.Empty;
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RemoveClipboardFormatListener(_hwndSource.Handle);
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
