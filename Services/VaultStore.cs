using System.IO;
using System.Text;
using System.Text.Json;
using ClipVault.Models;

namespace ClipVault.Services;

public sealed class VaultStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();
    private readonly List<ClipItem> _items = [];
    private readonly Dictionary<string, string> _textCache = new(StringComparer.Ordinal);
    private const int MaxTextCacheEntries = 250;

    public string VaultDirectory { get; private set; }
    public VaultSettings Settings { get; private set; } = new();

    private string SettingsFilePath => Path.Combine(AppContext.BaseDirectory, "clipvault.settings.json");
    private string IndexFilePath => Path.Combine(VaultDirectory, "index.json");
    private string IndexBackupPath => Path.Combine(VaultDirectory, "index.json.bak");

    public event Action? Changed;

    public VaultStore(string? overrideVaultDirectory = null)
    {
        LoadSettings();

        if (!string.IsNullOrWhiteSpace(overrideVaultDirectory))
            VaultDirectory = Path.GetFullPath(overrideVaultDirectory);
        else if (!string.IsNullOrWhiteSpace(Settings.VaultDirectory))
            VaultDirectory = Path.GetFullPath(Settings.VaultDirectory);
        else
            VaultDirectory = ResolveDefaultVaultDirectory();

        Settings.VaultDirectory = VaultDirectory;
        EnsureDirectories();
        LoadIndex();
    }

    private static string ResolveDefaultVaultDirectory()
    {
        // Keep Vault next to executable when writable, otherwise LocalAppData
        var baseDir = AppContext.BaseDirectory;
        var candidate = Path.Combine(baseDir, "Vault");
        // If running from bin\Debug\net9.0-windows, prefer workspace root? No, AppBaseDir\Vault is cleaner and portable.
        try
        {
            Directory.CreateDirectory(candidate);
            var probe = Path.Combine(candidate, ".write_test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return candidate;
        }
        catch
        {
            var local = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClipVault",
                "Vault");
            Directory.CreateDirectory(local);
            return local;
        }
    }

    private void EnsureDirectories()
    {
        Directory.CreateDirectory(VaultDirectory);
        Directory.CreateDirectory(Path.Combine(VaultDirectory, "text"));
        Directory.CreateDirectory(Path.Combine(VaultDirectory, "rich"));
        Directory.CreateDirectory(Path.Combine(VaultDirectory, "images"));
        Directory.CreateDirectory(Path.Combine(VaultDirectory, "files"));
        Directory.CreateDirectory(Path.Combine(VaultDirectory, "archive"));
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                Settings = JsonSerializer.Deserialize<VaultSettings>(json, JsonOptions) ?? new VaultSettings();
            }
        }
        catch
        {
            Settings = new VaultSettings();
        }
    }

    public void SaveSettings()
    {
        lock (_sync)
        {
            AtomicWriteText(SettingsFilePath, JsonSerializer.Serialize(Settings, JsonOptions));
        }
    }

    public void ChangeVaultDirectory(string newDirectory, bool moveExisting = false)
    {
        var fullNew = Path.GetFullPath(newDirectory);
        lock (_sync)
        {
            if (string.Equals(fullNew, VaultDirectory, StringComparison.OrdinalIgnoreCase))
                return;

            var oldDir = VaultDirectory;
            VaultDirectory = fullNew;
            Settings.VaultDirectory = fullNew;
            EnsureDirectories();

            if (moveExisting && Directory.Exists(oldDir))
            {
                CopyDirectory(oldDir, fullNew);
            }

            _textCache.Clear();
            LoadIndexLocked();
            SaveSettings();
        }
        Changed?.Invoke();
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        foreach (var dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(targetDir, rel));
        }

        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            if (!File.Exists(dest))
                File.Copy(file, dest);
        }
    }

    private void LoadIndex()
    {
        lock (_sync)
        {
            LoadIndexLocked();
        }
    }

    private void LoadIndexLocked()
    {
        _items.Clear();
        var candidates = new[] { IndexFilePath, IndexBackupPath };
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<List<ClipItem>>(json, JsonOptions);
                if (loaded is not null)
                {
                    _items.AddRange(loaded);
                    return;
                }
            }
            catch
            {
                // Try backup file
            }
        }
    }

    private void SaveIndexLocked()
    {
        EnsureDirectories();
        var json = JsonSerializer.Serialize(_items, JsonOptions);
        if (File.Exists(IndexFilePath))
        {
            try
            {
                File.Copy(IndexFilePath, IndexBackupPath, overwrite: true);
            }
            catch
            {
                // Non-fatal backup failure
            }
        }
        AtomicWriteText(IndexFilePath, json);
    }

    private static void AtomicWriteText(string path, string content)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, path, overwrite: true);
    }

    public (ClipItem Item, bool IsNew) AddText(string text, string sourceApp, string? rtfContent = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Text cannot be empty.", nameof(text));

        var hash = SmartDetector.ComputeTextHash(text);
        ClipItem result;
        var isNew = false;

        lock (_sync)
        {
            var existing = _items.FirstOrDefault(i => i.Kind == ClipKind.Text && i.Hash == hash);
            if (existing is not null)
            {
                existing.LastCopiedAt = DateTimeOffset.Now;
                existing.CopyCount++;
                if (string.IsNullOrWhiteSpace(existing.SourceApp) && !string.IsNullOrWhiteSpace(sourceApp))
                    existing.SourceApp = sourceApp;

                if (existing.RichTextFilePath is null && !string.IsNullOrWhiteSpace(rtfContent))
                {
                    existing.RichTextFilePath = SaveRichTextLocked(existing.Id, existing.CreatedAt, rtfContent);
                }

                SaveIndexLocked();
                result = existing;
            }
            else
            {
                var now = DateTimeOffset.Now;
                var id = NewId(now);
                var monthFolder = now.ToString("yyyy-MM");
                var relPath = Path.Combine("text", monthFolder, $"{id}.txt");
                var fullPath = Path.Combine(VaultDirectory, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

                var bytes = Encoding.UTF8.GetBytes(text);
                File.WriteAllBytes(fullPath, bytes);

                string? rtfRelPath = null;
                if (!string.IsNullOrWhiteSpace(rtfContent))
                    rtfRelPath = SaveRichTextLocked(id, now, rtfContent);

                var (category, colorHex) = SmartDetector.Detect(text);
                result = new ClipItem
                {
                    Id = id,
                    Kind = ClipKind.Text,
                    Category = category,
                    Preview = SmartDetector.BuildPreview(text, Settings.MaxInlinePreviewChars),
                    FilePath = relPath,
                    RichTextFilePath = rtfRelPath,
                    Hash = hash,
                    SizeBytes = bytes.Length,
                    CreatedAt = now,
                    LastCopiedAt = now,
                    CopyCount = 1,
                    SourceApp = sourceApp,
                    DetectedColorHex = colorHex,
                    CharCount = text.Length,
                    LineCount = SmartDetector.CountLines(text)
                };

                _items.Add(result);
                CacheTextLocked(result.Id, text);
                SaveIndexLocked();
                isNew = true;
            }
        }

        Changed?.Invoke();
        return (result, isNew);
    }

    private string SaveRichTextLocked(string id, DateTimeOffset timestamp, string rtfContent)
    {
        var monthFolder = timestamp.ToString("yyyy-MM");
        var relPath = Path.Combine("rich", monthFolder, $"{id}.rtf");
        var fullPath = Path.Combine(VaultDirectory, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, rtfContent, Encoding.UTF8);
        return relPath;
    }

    public (ClipItem Item, bool IsNew) AddImage(byte[] pngBytes, int width, int height, string sourceApp)
    {
        var hash = SmartDetector.ComputeSha256Hex(pngBytes);
        ClipItem result;
        var isNew = false;

        lock (_sync)
        {
            var existing = _items.FirstOrDefault(i => i.Kind == ClipKind.Image && i.Hash == hash);
            if (existing is not null)
            {
                existing.LastCopiedAt = DateTimeOffset.Now;
                existing.CopyCount++;
                SaveIndexLocked();
                result = existing;
            }
            else
            {
                var now = DateTimeOffset.Now;
                var id = NewId(now);
                var monthFolder = now.ToString("yyyy-MM");
                var relPath = Path.Combine("images", monthFolder, $"{id}.png");
                var fullPath = Path.Combine(VaultDirectory, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllBytes(fullPath, pngBytes);

                result = new ClipItem
                {
                    Id = id,
                    Kind = ClipKind.Image,
                    Category = ClipCategory.Image,
                    Preview = $"Screenshot / Image ({width}×{height})",
                    FilePath = relPath,
                    OcrStatus = Settings.AutoOcr ? OcrStatus.Pending : OcrStatus.None,
                    Hash = hash,
                    SizeBytes = pngBytes.LongLength,
                    CreatedAt = now,
                    LastCopiedAt = now,
                    CopyCount = 1,
                    SourceApp = sourceApp,
                    ImageWidth = width,
                    ImageHeight = height
                };

                _items.Add(result);
                SaveIndexLocked();
                isNew = true;
            }
        }

        Changed?.Invoke();
        return (result, isNew);
    }

    public (ClipItem Item, bool IsNew) AddFiles(IReadOnlyList<string> filePaths, string sourceApp)
    {
        var cleaned = filePaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (cleaned.Count == 0)
            throw new ArgumentException("File list cannot be empty.", nameof(filePaths));

        var joined = string.Join(Environment.NewLine, cleaned);
        var hash = SmartDetector.ComputeTextHash("FILES:" + joined);
        ClipItem result;
        var isNew = false;

        lock (_sync)
        {
            var existing = _items.FirstOrDefault(i => i.Kind == ClipKind.Files && i.Hash == hash);
            if (existing is not null)
            {
                existing.LastCopiedAt = DateTimeOffset.Now;
                existing.CopyCount++;
                SaveIndexLocked();
                result = existing;
            }
            else
            {
                var now = DateTimeOffset.Now;
                var id = NewId(now);
                var monthFolder = now.ToString("yyyy-MM");
                var relPath = Path.Combine("files", monthFolder, $"{id}.txt");
                var fullPath = Path.Combine(VaultDirectory, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

                var bytes = Encoding.UTF8.GetBytes(joined);
                File.WriteAllBytes(fullPath, bytes);

                var firstName = Path.GetFileName(cleaned[0]);
                var preview = cleaned.Count == 1
                    ? $"{firstName} ({cleaned[0]})"
                    : $"{cleaned.Count} files: {string.Join(", ", cleaned.Take(4).Select(Path.GetFileName))}";

                result = new ClipItem
                {
                    Id = id,
                    Kind = ClipKind.Files,
                    Category = ClipCategory.Files,
                    Preview = SmartDetector.BuildPreview(preview, Settings.MaxInlinePreviewChars),
                    FilePath = relPath,
                    Hash = hash,
                    SizeBytes = bytes.Length,
                    CreatedAt = now,
                    LastCopiedAt = now,
                    CopyCount = 1,
                    SourceApp = sourceApp,
                    CharCount = joined.Length,
                    LineCount = cleaned.Count
                };

                _items.Add(result);
                CacheTextLocked(result.Id, joined);
                SaveIndexLocked();
                isNew = true;
            }
        }

        Changed?.Invoke();
        return (result, isNew);
    }

    public ClipItem AddSnippet(string title, string content, IEnumerable<string> tags)
    {
        var (item, _) = AddText(content, "ClipVault");
        lock (_sync)
        {
            item.IsSnippet = true;
            item.IsPinned = true;
            item.Title = title.Trim();
            item.Tags = NormalizeTags(tags);
            SaveIndexLocked();
        }
        Changed?.Invoke();
        return item;
    }

    public void UpdateSnippetOrMetadata(string id, string title, bool isPinned, bool isSnippet, IEnumerable<string> tags, string? updatedText = null)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;

            item.Title = title.Trim();
            item.IsPinned = isPinned;
            item.IsSnippet = isSnippet;
            item.Tags = NormalizeTags(tags);

            if (updatedText is not null && item.Kind == ClipKind.Text)
            {
                var fullPath = ResolveFullPath(item.FilePath);
                var bytes = Encoding.UTF8.GetBytes(updatedText);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllBytes(fullPath, bytes);
                item.Hash = SmartDetector.ComputeTextHash(updatedText);
                item.SizeBytes = bytes.LongLength;
                item.CharCount = updatedText.Length;
                item.LineCount = SmartDetector.CountLines(updatedText);
                item.Preview = SmartDetector.BuildPreview(updatedText, Settings.MaxInlinePreviewChars);
                var (cat, colorHex) = SmartDetector.Detect(updatedText);
                item.Category = cat;
                item.DetectedColorHex = colorHex;
                item.LastCopiedAt = DateTimeOffset.Now;
                CacheTextLocked(item.Id, updatedText);
            }

            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void TogglePin(string id)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.IsPinned = !item.IsPinned;
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void ToggleSnippet(string id)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.IsSnippet = !item.IsSnippet;
            if (item.IsSnippet)
                item.IsPinned = true;
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void SetTags(string id, IEnumerable<string> tags)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.Tags = NormalizeTags(tags);
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void UpdateTitle(string id, string title)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.Title = title.Trim();
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void UpdateOcrResult(string id, string ocrText, OcrStatus status)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.OcrText = ocrText.Trim();
            item.OcrStatus = status;
            if (status == OcrStatus.Done && !string.IsNullOrWhiteSpace(item.OcrText))
            {
                item.Preview = SmartDetector.BuildPreview(item.OcrText, Settings.MaxInlinePreviewChars);
            }
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void MarkOcrPending(string id)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.OcrStatus = OcrStatus.Pending;
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public void BumpLastCopied(string id)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return;
            item.LastCopiedAt = DateTimeOffset.Now;
            item.CopyCount++;
            SaveIndexLocked();
        }
        Changed?.Invoke();
    }

    public bool DeleteItem(string id)
    {
        lock (_sync)
        {
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is null) return false;

            _items.Remove(item);
            _textCache.Remove(id);
            DeleteFileSafe(ResolveFullPath(item.FilePath));
            if (!string.IsNullOrEmpty(item.RichTextFilePath))
                DeleteFileSafe(ResolveFullPath(item.RichTextFilePath));

            SaveIndexLocked();
        }
        Changed?.Invoke();
        return true;
    }

    public (int ArchivedCount, string? ArchiveFilePath) ArchiveUnpinned()
    {
        string? archiveJsonPath = null;
        int count;

        lock (_sync)
        {
            var toArchive = _items.Where(i => !i.IsPinned && !i.IsSnippet).ToList();
            count = toArchive.Count;
            if (count == 0)
                return (0, null);

            var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss");
            var archiveDir = Path.Combine(VaultDirectory, "archive", stamp);
            Directory.CreateDirectory(archiveDir);

            foreach (var item in toArchive)
            {
                var src = ResolveFullPath(item.FilePath);
                if (File.Exists(src))
                {
                    var dest = Path.Combine(archiveDir, item.FilePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Move(src, dest, overwrite: true);
                }

                if (!string.IsNullOrEmpty(item.RichTextFilePath))
                {
                    var rtfSrc = ResolveFullPath(item.RichTextFilePath);
                    if (File.Exists(rtfSrc))
                    {
                        var rtfDest = Path.Combine(archiveDir, item.RichTextFilePath);
                        Directory.CreateDirectory(Path.GetDirectoryName(rtfDest)!);
                        File.Move(rtfSrc, rtfDest, overwrite: true);
                    }
                }

                _items.Remove(item);
                _textCache.Remove(item.Id);
            }

            archiveJsonPath = Path.Combine(archiveDir, "archived_index.json");
            AtomicWriteText(archiveJsonPath, JsonSerializer.Serialize(toArchive, JsonOptions));
            SaveIndexLocked();
        }

        Changed?.Invoke();
        return (count, archiveJsonPath);
    }

    public int ClearUnpinned()
    {
        int count;
        lock (_sync)
        {
            var toDelete = _items.Where(i => !i.IsPinned && !i.IsSnippet).ToList();
            count = toDelete.Count;
            if (count == 0) return 0;

            foreach (var item in toDelete)
            {
                DeleteFileSafe(ResolveFullPath(item.FilePath));
                if (!string.IsNullOrEmpty(item.RichTextFilePath))
                    DeleteFileSafe(ResolveFullPath(item.RichTextFilePath));
                _items.Remove(item);
                _textCache.Remove(item.Id);
            }
            SaveIndexLocked();
        }
        Changed?.Invoke();
        return count;
    }

    public List<ClipItem> Query(string filter, string? tagFilter, string searchQuery)
    {
        List<ClipItem> snapshot;
        lock (_sync)
        {
            snapshot = [.. _items];
        }

        IEnumerable<ClipItem> q = snapshot;

        q = filter switch
        {
            "Pinned" => q.Where(i => i.IsPinned),
            "Snippets" => q.Where(i => i.IsSnippet),
            "Text" => q.Where(i => i.Kind == ClipKind.Text && i.Category == ClipCategory.Text),
            "Links" => q.Where(i => i.Category == ClipCategory.Link),
            "Code" => q.Where(i => i.Category == ClipCategory.Code),
            "Colors" => q.Where(i => i.Category == ClipCategory.Color),
            "Email" => q.Where(i => i.Category == ClipCategory.Email),
            "Images" => q.Where(i => i.Kind == ClipKind.Image),
            "Files" => q.Where(i => i.Kind == ClipKind.Files),
            _ => q
        };

        if (!string.IsNullOrWhiteSpace(tagFilter) && tagFilter != "All tags")
        {
            q = q.Where(i => i.Tags.Contains(tagFilter, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var terms = searchQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            q = q.Where(item => MatchesAllTerms(item, terms));
        }

        return q
            .OrderByDescending(i => i.IsPinned)
            .ThenByDescending(i => i.LastCopiedAt)
            .ToList();
    }

    private bool MatchesAllTerms(ClipItem item, string[] terms)
    {
        string? fullText = null;

        foreach (var term in terms)
        {
            if (item.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Preview.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.OcrText.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.SourceApp.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.CategoryLabel.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Tags.Any(t => t.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (item.DetectedColorHex?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            // Lazy full-text search inside saved .txt / files list
            if (item.Kind is ClipKind.Text or ClipKind.Files)
            {
                fullText ??= ReadFullText(item);
                if (fullText.Contains(term, StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            return false;
        }

        return true;
    }

    public List<string> GetAllTags()
    {
        lock (_sync)
        {
            return _items
                .SelectMany(i => i.Tags)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public VaultStats GetStats()
    {
        lock (_sync)
        {
            return new VaultStats(
                TotalItems: _items.Count,
                PinnedCount: _items.Count(i => i.IsPinned),
                SnippetCount: _items.Count(i => i.IsSnippet),
                ImageCount: _items.Count(i => i.Kind == ClipKind.Image),
                TextCount: _items.Count(i => i.Kind == ClipKind.Text),
                FilesCount: _items.Count(i => i.Kind == ClipKind.Files),
                TotalBytes: _items.Sum(i => i.SizeBytes));
        }
    }

    public string ReadFullText(ClipItem item)
    {
        lock (_sync)
        {
            if (_textCache.TryGetValue(item.Id, out var cached))
                return cached;
        }

        var path = ResolveFullPath(item.FilePath);
        if (!File.Exists(path)) return item.Preview;

        try
        {
            var text = File.ReadAllText(path, Encoding.UTF8);
            lock (_sync)
            {
                CacheTextLocked(item.Id, text);
            }
            return text;
        }
        catch
        {
            return item.Preview;
        }
    }

    public string? ReadRichText(ClipItem item)
    {
        if (string.IsNullOrEmpty(item.RichTextFilePath)) return null;
        var path = ResolveFullPath(item.RichTextFilePath);
        if (!File.Exists(path)) return null;
        try
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }
        catch
        {
            return null;
        }
    }

    public string ResolveFullPath(string relativePath) =>
        Path.IsPathRooted(relativePath)
            ? relativePath
            : Path.Combine(VaultDirectory, relativePath);

    private void CacheTextLocked(string id, string text)
    {
        if (text.Length > 256_000) return; // Don't cache giant files in RAM
        if (_textCache.Count >= MaxTextCacheEntries)
        {
            var firstKey = _textCache.Keys.FirstOrDefault();
            if (firstKey is not null)
                _textCache.Remove(firstKey);
        }
        _textCache[id] = text;
    }

    private static List<string> NormalizeTags(IEnumerable<string> tags) =>
        tags
            .Select(t => t.Trim().TrimStart('#'))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string NewId(DateTimeOffset now) =>
        $"{now:yyyyMMdd_HHmmssfff}_{Guid.NewGuid().ToString("N")[..8]}";

    private static void DeleteFileSafe(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore locked file deletion failure
        }
    }
}
