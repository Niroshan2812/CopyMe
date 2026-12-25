using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Channels;
using ClipVault.Models;

namespace ClipVault.Services;

public sealed class OcrService : IDisposable
{
    private readonly VaultStore _store;
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _worker;
    private readonly string _scriptPath;

    public OcrService(VaultStore store)
    {
        _store = store;
        _scriptPath = EnsureOcrScript();
        _worker = Task.Run(ProcessQueueAsync);
    }

    public void Enqueue(ClipItem item)
    {
        if (item.Kind != ClipKind.Image) return;
        _store.MarkOcrPending(item.Id);
        _queue.Writer.TryWrite(item.Id);
    }

    private static string EnsureOcrScript()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "Scripts", "ocr.ps1");
        if (File.Exists(bundled))
            return bundled;

        var fallback = Path.Combine(AppContext.BaseDirectory, "ocr.ps1");
        if (File.Exists(fallback))
            return fallback;

        return bundled;
    }

    private async Task ProcessQueueAsync()
    {
        try
        {
            await foreach (var id in _queue.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                var item = _store.Query("All", null, string.Empty).FirstOrDefault(i => i.Id == id);
                if (item is null || item.Kind != ClipKind.Image) continue;

                var fullPath = _store.ResolveFullPath(item.FilePath);
                if (!File.Exists(fullPath) || !File.Exists(_scriptPath))
                {
                    _store.UpdateOcrResult(id, string.Empty, OcrStatus.Failed);
                    continue;
                }

                try
                {
                    var text = await RunOcrProcessAsync(fullPath, _cts.Token).ConfigureAwait(false);
                    var status = string.IsNullOrWhiteSpace(text) ? OcrStatus.Empty : OcrStatus.Done;
                    _store.UpdateOcrResult(id, text, status);
                }
                catch
                {
                    _store.UpdateOcrResult(id, string.Empty, OcrStatus.Failed);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    public async Task<string> RunOcrProcessAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(_scriptPath);
        psi.ArgumentList.Add("-ImagePath");
        psi.ArgumentList.Add(imagePath);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start OCR worker.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var output = await stdoutTask.ConfigureAwait(false);
        _ = await stderrTask.ConfigureAwait(false);

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"OCR exited with code {process.ExitCode}");

        return output.Trim();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _queue.Writer.TryComplete();
        try { _worker.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
    }
}
