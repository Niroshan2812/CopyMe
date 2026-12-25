using System.Text.Json.Serialization;

namespace ClipVault.Models;

public enum ClipKind
{
    Text,
    Image,
    Files
}

public enum ClipCategory
{
    Text,
    Link,
    Code,
    Color,
    Email,
    Image,
    Files
}

public enum OcrStatus
{
    None,
    Pending,
    Done,
    Empty,
    Failed
}

public sealed class ClipItem
{
    public string Id { get; set; } = string.Empty;
    public ClipKind Kind { get; set; } = ClipKind.Text;
    public ClipCategory Category { get; set; } = ClipCategory.Text;
    public string Title { get; set; } = string.Empty;
    public string Preview { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string? RichTextFilePath { get; set; }
    public string OcrText { get; set; } = string.Empty;
    public OcrStatus OcrStatus { get; set; } = OcrStatus.None;
    public string Hash { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset LastCopiedAt { get; set; } = DateTimeOffset.Now;
    public int CopyCount { get; set; } = 1;
    public bool IsPinned { get; set; }
    public bool IsSnippet { get; set; }
    public List<string> Tags { get; set; } = [];
    public string SourceApp { get; set; } = string.Empty;
    public string? DetectedColorHex { get; set; }
    public int CharCount { get; set; }
    public int LineCount { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }

    [JsonIgnore]
    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(Title) ? Title :
        !string.IsNullOrWhiteSpace(Preview) ? Preview :
        Kind == ClipKind.Image ? $"Image {ImageWidth}×{ImageHeight}" :
        Kind == ClipKind.Files ? "Copied Files" :
        "(Empty)";

    [JsonIgnore]
    public string RelativeTime
    {
        get
        {
            var span = DateTimeOffset.Now - LastCopiedAt;
            if (span.TotalSeconds < 45) return "just now";
            if (span.TotalMinutes < 60) return $"{Math.Max(1, (int)span.TotalMinutes)}m ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
            return LastCopiedAt.LocalDateTime.ToString("MMM d, yyyy");
        }
    }

    [JsonIgnore]
    public string CategoryLabel => IsSnippet ? "Snippet" : Category.ToString();

    [JsonIgnore]
    public string FormattedSize => FormatBytes(SizeBytes);

    [JsonIgnore]
    public string MetaLine
    {
        get
        {
            var parts = new List<string>();
            if (Kind == ClipKind.Image && ImageWidth > 0 && ImageHeight > 0)
                parts.Add($"{ImageWidth}×{ImageHeight}");
            else if (Kind == ClipKind.Text)
                parts.Add($"{CharCount:N0} chars");
            else if (Kind == ClipKind.Files)
                parts.Add($"{Math.Max(1, LineCount)} file{(LineCount == 1 ? "" : "s")}");

            if (!string.IsNullOrWhiteSpace(SourceApp))
                parts.Add(SourceApp);

            if (CopyCount > 1)
                parts.Add($"×{CopyCount}");

            parts.Add(RelativeTime);
            return string.Join(" · ", parts);
        }
    }

    [JsonIgnore]
    public string TagsDisplay => Tags.Count == 0 ? string.Empty : string.Join(" ", Tags.Select(t => $"#{t}"));

    [JsonIgnore]
    public bool HasColor => !string.IsNullOrWhiteSpace(DetectedColorHex);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}
