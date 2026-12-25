using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows;
using ClipVault.Converters;
using ClipVault.Models;
using ClipVault.Services;
using Application = System.Windows.Application;

namespace ClipVault;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private VaultStore? _store;
    private OcrService? _ocr;
    private ClipboardMonitor? _monitor;
    private HotkeyService? _hotkey;
    private TrayService? _tray;
    private MainWindow? _mainWindow;
    private EventWaitHandle? _showSignal;
    private EventWaitHandle? _exitSignal;
    private CancellationTokenSource? _signalCts;

    private const string MutexName = @"Local\ClipVault_SingleInstance_Mutex";
    private const string ShowSignalName = @"Local\ClipVault_ShowPopup_Event";
    private const string ExitSignalName = @"Local\ClipVault_Exit_Event";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            var code = Task.Run(RunSelfTest).GetAwaiter().GetResult();
            Shutdown(code);
            return;
        }

        if (e.Args.Contains("--stop", StringComparer.OrdinalIgnoreCase) ||
            e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var exitEvt = EventWaitHandle.OpenExisting(ExitSignalName);
                exitEvt.Set();
            }
            catch
            {
                // No running instance listening on exit event
            }
            Shutdown(0);
            return;
        }

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // Signal the already-running instance to show its popup
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ShowSignalName);
                existingEvent.Set();
            }
            catch { }
            Shutdown(0);
            return;
        }

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitSignalName);
        _signalCts = new CancellationTokenSource();
        Task.Run(() => WaitForSignals(_signalCts.Token));

        _store = new VaultStore();
        ImageThumbnailConverter.PathResolver = _store.ResolveFullPath;

        _ocr = new OcrService(_store);
        _monitor = new ClipboardMonitor(_store, _ocr);
        _hotkey = new HotkeyService();
        _hotkey.Register(_store.Settings.HotkeyPreset);

        _mainWindow = new MainWindow(_store, _monitor, _ocr, _hotkey);

        _tray = new TrayService(_hotkey.ActiveHotkeyLabel, _monitor.IsPaused);
        _tray.ShowRequested += () => Dispatcher.Invoke(() => _mainWindow.ShowPopup());
        _tray.NewSnippetRequested += () => Dispatcher.Invoke(() => _mainWindow.OpenNewSnippetDialog());
        _tray.PauseToggled += () => Dispatcher.Invoke(() => _mainWindow.TogglePause());
        _tray.OpenFolderRequested += () => Dispatcher.Invoke(OpenVaultFolder);
        _tray.SettingsRequested += () => Dispatcher.Invoke(() => _mainWindow.OpenSettingsDialog());
        _tray.ExitRequested += () => Dispatcher.Invoke(ExitCleanly);

        _hotkey.HotkeyPressed += () => Dispatcher.Invoke(() => _mainWindow.TogglePopup());
        _mainWindow.StateRefreshed += () => _tray.UpdateState(_monitor.IsPaused, _hotkey.ActiveHotkeyLabel);

        var startInTray = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        if (startInTray)
        {
            if (_store.Settings.ShowTrayBalloonOnStart)
            {
                _tray.ShowBalloon("ClipVault is running",
                    $"Press {_hotkey.ActiveHotkeyLabel} anytime to open your unlimited clipboard vault.");
            }
        }
        else
        {
            _mainWindow.ShowPopup();
        }
    }

    private void WaitForSignals(CancellationToken ct)
    {
        try
        {
            if (_showSignal is null || _exitSignal is null) return;
            var handles = new WaitHandle[] { _showSignal, _exitSignal };
            while (!ct.IsCancellationRequested)
            {
                var idx = WaitHandle.WaitAny(handles, 250);
                if (idx == 0)
                {
                    Dispatcher.Invoke(() => _mainWindow?.ShowPopup());
                }
                else if (idx == 1)
                {
                    Dispatcher.Invoke(ExitCleanly);
                    return;
                }
            }
        }
        catch { }
    }

    public void OpenVaultFolder()
    {
        if (_store is null) return;
        try
        {
            Directory.CreateDirectory(_store.VaultDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_store.VaultDirectory}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void ExitCleanly()
    {
        _signalCts?.Cancel();
        _hotkey?.Dispose();
        _monitor?.Dispose();
        _ocr?.Dispose();
        _tray?.Dispose();
        _showSignal?.Dispose();
        _exitSignal?.Dispose();
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _signalCts?.Cancel();
        base.OnExit(e);
    }

    private static int RunSelfTest()
    {
        var tempVault = Path.Combine(Path.GetTempPath(), "ClipVault_SelfTest_" + Guid.NewGuid().ToString("N")[..8]);
        var report = new StringBuilder();
        try
        {
            static void AssertTrue(bool cond, string msg)
            {
                if (!cond) throw new InvalidOperationException("ASSERT FAILED: " + msg);
            }

            var store = new VaultStore(tempVault);
            // 1. Smart detection
            var (catLink, _) = SmartDetector.Detect("https://example.com/docs?a=1");
            AssertTrue(catLink == ClipCategory.Link, "Link detection");

            var (catColor, hex) = SmartDetector.Detect("#3b82f6");
            AssertTrue(catColor == ClipCategory.Color && hex == "#3B82F6", "Hex color detection");

            var (catRgb, rgbHex) = SmartDetector.Detect("rgb(16, 185, 129)");
            AssertTrue(catRgb == ClipCategory.Color && rgbHex == "#10B981", "RGB color detection");

            var (catEmail, _) = SmartDetector.Detect("alex@example.com");
            AssertTrue(catEmail == ClipCategory.Email, "Email detection");

            var (catJson, _) = SmartDetector.Detect("{\"name\":\"ClipVault\",\"unlimited\":true}");
            AssertTrue(catJson == ClipCategory.Code, "JSON code detection");

            // 2. Transforms
            var pretty = SmartDetector.Transform("{\"a\":1,\"b\":2}", "prettyjson");
            AssertTrue(pretty.Contains('\n') && pretty.Contains("\"a\": 1"), "Pretty JSON transform");
            AssertTrue(SmartDetector.Transform("  hello  \n  world  ", "singleline") == "hello world", "Single line transform");
            AssertTrue(SmartDetector.Transform("a\nb\na\nc", "dedupe") == $"a{Environment.NewLine}b{Environment.NewLine}c", "Dedupe transform");

            // 3. Persistence & deduplication
            var (item1, isNew1) = store.AddText("https://example.com/docs?a=1", "chrome");
            var (item1Dup, isNew1Dup) = store.AddText("https://example.com/docs?a=1", "edge");
            AssertTrue(isNew1 && !isNew1Dup && item1.Id == item1Dup.Id && item1Dup.CopyCount == 2, "Deduplication");

            var snippet = store.AddSnippet("Daily Greeting", "Hi team, quick status update!", ["work", "reply"]);
            AssertTrue(snippet.IsSnippet && snippet.IsPinned, "Snippet creation");

            var (_, _) = store.AddFiles([@"C:\Windows\System32\notepad.exe"], "explorer");
            AssertTrue(store.Query("Files", null, "").Count == 1, "Files capture & query");
            AssertTrue(store.Query("Links", null, "").Count == 1, "Links filter");
            AssertTrue(store.Query("All", "work", "status").Count == 1, "Tag + full-text search");

            // 4. Reload persistence from disk
            var reloaded = new VaultStore(tempVault);
            AssertTrue(reloaded.GetStats().TotalItems == 3, "Disk reload persistence");

            // 5. Image + offline Windows OCR test
            using var bmp = new Bitmap(640, 160);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using var font = new Font("Segoe UI", 36, System.Drawing.FontStyle.Bold);
                g.DrawString("CLIPVAULT OCR TEST", font, Brushes.Black, new PointF(20, 45));
            }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            var (imgItem, imgNew) = reloaded.AddImage(ms.ToArray(), 640, 160, "SnippingTool");
            AssertTrue(imgNew, "Image stored");

            using var ocr = new OcrService(reloaded);
            var ocrText = ocr.RunOcrProcessAsync(reloaded.ResolveFullPath(imgItem.FilePath)).GetAwaiter().GetResult();
            reloaded.UpdateOcrResult(imgItem.Id, ocrText, string.IsNullOrWhiteSpace(ocrText) ? OcrStatus.Empty : OcrStatus.Done);
            AssertTrue(ocrText.Contains("CLIPVAULT", StringComparison.OrdinalIgnoreCase), $"OCR text mismatch: '{ocrText}'");
            AssertTrue(reloaded.Query("Images", null, "OCR").Count == 1, "Search inside OCR screenshot text");

            // 6. Archive unpinned keeps pinned/snippets safe
            var (archivedCount, archivePath) = reloaded.ArchiveUnpinned();
            AssertTrue(archivedCount == 3 && File.Exists(archivePath), "Archive unpinned");
            AssertTrue(reloaded.GetStats().TotalItems == 1 && reloaded.GetStats().SnippetCount == 1, "Snippet preserved after archive");

            report.AppendLine("SELF-TEST PASSED");
            report.AppendLine($"OCR Output: {ocrText}");
            report.AppendLine($"Archive Path: {archivePath}");
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest_result.txt"), report.ToString());
            return 0;
        }
        catch (Exception ex)
        {
            report.AppendLine("SELF-TEST FAILED: " + ex);
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest_result.txt"), report.ToString());
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempVault))
                    Directory.Delete(tempVault, recursive: true);
            }
            catch { }
        }
    }
}
