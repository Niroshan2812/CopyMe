namespace ClipVault.Models;

public sealed class VaultSettings
{
    public string VaultDirectory { get; set; } = string.Empty;
    public string HotkeyPreset { get; set; } = "Ctrl+Shift+V";
    public bool StartPaused { get; set; }
    public bool AutoOcr { get; set; } = true;
    public bool AutoPasteOnEnter { get; set; } = true;
    public bool RespectWindowsPrivacyFlags { get; set; } = true;
    public bool RunOnStartup { get; set; }
    public bool ShowTrayBalloonOnStart { get; set; } = true;
    public int MaxInlinePreviewChars { get; set; } = 320;
}

public sealed record VaultStats(
    int TotalItems,
    int PinnedCount,
    int SnippetCount,
    int ImageCount,
    int TextCount,
    int FilesCount,
    long TotalBytes);
