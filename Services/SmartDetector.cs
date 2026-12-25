using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClipVault.Models;

namespace ClipVault.Services;

public static partial class SmartDetector
{
    public static (ClipCategory Category, string? ColorHex) Detect(string rawText)
    {
        var trimmed = rawText.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return (ClipCategory.Text, null);

        var isSingleLine = !trimmed.Contains('\n') && !trimmed.Contains('\r');

        if (isSingleLine)
        {
            // URL
            if (trimmed.Length <= 2048 && UrlRegex().IsMatch(trimmed))
                return (ClipCategory.Link, null);

            // Email
            if (trimmed.Length <= 254 && EmailRegex().IsMatch(trimmed))
                return (ClipCategory.Email, null);

            // Color (Hex / RGB / RGBA)
            var colorHex = TryNormalizeColor(trimmed);
            if (colorHex is not null)
                return (ClipCategory.Color, colorHex);
        }

        // JSON check
        if ((trimmed.StartsWith('{') && trimmed.EndsWith('}')) ||
            (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
        {
            try
            {
                using var _ = JsonDocument.Parse(trimmed);
                return (ClipCategory.Code, null);
            }
            catch
            {
                // Fall through to heuristic code check
            }
        }

        // Code / markup / SQL / CLI heuristic
        if (LooksLikeCode(trimmed))
            return (ClipCategory.Code, null);

        return (ClipCategory.Text, null);
    }

    public static string? TryNormalizeColor(string input)
    {
        var s = input.Trim();

        var hexMatch = HexColorRegex().Match(s);
        if (hexMatch.Success)
        {
            var hex = hexMatch.Groups[1].Value.ToUpperInvariant();
            if (hex.Length == 3)
                return $"#{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
            if (hex.Length is 6 or 8)
                return $"#{hex}";
        }

        var rgbMatch = RgbColorRegex().Match(s);
        if (rgbMatch.Success)
        {
            if (int.TryParse(rgbMatch.Groups[1].Value, out var r) &&
                int.TryParse(rgbMatch.Groups[2].Value, out var g) &&
                int.TryParse(rgbMatch.Groups[3].Value, out var b) &&
                r is >= 0 and <= 255 && g is >= 0 and <= 255 && b is >= 0 and <= 255)
            {
                return $"#{r:X2}{g:X2}{b:X2}";
            }
        }

        return null;
    }

    public static string? HexToRgbString(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 8)
            clean = clean[2..]; // strip alpha for rgb display
        if (clean.Length != 6) return null;

        if (byte.TryParse(clean[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return $"rgb({r}, {g}, {b})";
        }
        return null;
    }

    private static bool LooksLikeCode(string text)
    {
        var lines = text.Split('\n');
        var score = 0;

        if (XmlHtmlRegex().IsMatch(text)) score += 2;
        if (SqlRegex().IsMatch(text)) score += 2;
        if (CodeKeywordRegex().IsMatch(text)) score += 2;
        if (Regex.IsMatch(text, @"(=>|->|::|===|!==|&&|\|\|)")) score += 2;

        var structuralChars = text.Count(c => c is '{' or '}' or ';' or '[' or ']');
        if (structuralChars >= 3) score += 2;
        else if (structuralChars >= 2 && lines.Length > 1) score += 1;

        var indentedLines = lines.Count(l => l.StartsWith("    ") || l.StartsWith('\t'));
        if (lines.Length >= 3 && indentedLines >= 2) score += 2;

        if (lines.Length == 1 && Regex.IsMatch(text, @"^(git|npm|npx|pnpm|dotnet|python|pip|docker|curl|cd|ls|dir|kubectl)\s+\S+", RegexOptions.IgnoreCase))
            score += 2;

        return score >= 3;
    }

    public static string BuildPreview(string text, int maxChars = 320)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var normalized = WhitespaceRegex().Replace(text.Trim(), " ");
        if (normalized.Length <= maxChars) return normalized;
        return normalized[..maxChars].TrimEnd() + "…";
    }

    public static string ComputeTextHash(string text) =>
        ComputeSha256Hex(Encoding.UTF8.GetBytes(text));

    public static string ComputeSha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes));

    public static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var count = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') count++;
        }
        return count;
    }

    public static string Transform(string text, string action) => action switch
    {
        "trim" => string.Join(Environment.NewLine,
            text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim())).Trim(),
        "upper" => text.ToUpperInvariant(),
        "lower" => text.ToLowerInvariant(),
        "title" => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.ToLower(CultureInfo.CurrentCulture)),
        "singleline" => WhitespaceRegex().Replace(text.Trim(), " "),
        "dedupe" => string.Join(Environment.NewLine,
            text.Replace("\r\n", "\n").Split('\n').Distinct(StringComparer.Ordinal)),
        "sort" => string.Join(Environment.NewLine,
            text.Replace("\r\n", "\n").Split('\n').OrderBy(l => l, StringComparer.OrdinalIgnoreCase)),
        "prettyjson" => TryFormatJson(text, indented: true),
        "minifyjson" => TryFormatJson(text, indented: false),
        _ => text
    };

    private static string TryFormatJson(string text, bool indented)
    {
        try
        {
            using var doc = JsonDocument.Parse(text.Trim());
            return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions
            {
                WriteIndented = indented
            });
        }
        catch
        {
            return text;
        }
    }

    [GeneratedRegex(@"^(https?://|ftp://|www\.)\S+$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})(?:\s*,\s*[\d.]+)?\s*\)$", RegexOptions.IgnoreCase)]
    private static partial Regex RgbColorRegex();

    [GeneratedRegex(@"^\s*(<(!DOCTYPE|html|div|span|svg|xml|script|style|head|body|Window|Grid|Button)[\s>]|<\?xml)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex XmlHtmlRegex();

    [GeneratedRegex(@"\b(SELECT\s+.+\s+FROM|INSERT\s+INTO|UPDATE\s+\w+\s+SET|DELETE\s+FROM|CREATE\s+TABLE|ALTER\s+TABLE)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SqlRegex();

    [GeneratedRegex(@"\b(function|const|let|var|return|class|public|private|static|async|await|import|from|export|def|elif|namespace|using|interface|struct|void|try|catch)\b")]
    private static partial Regex CodeKeywordRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
