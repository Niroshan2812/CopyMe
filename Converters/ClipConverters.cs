using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipVault.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace ClipVault.Converters;

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex) is Color c)
                    return new SolidColorBrush(c);
            }
            catch { }
        }
        return Brushes.Transparent;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CategoryBadgeBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is ClipItem item)
        {
            var colorHex = item.IsSnippet ? "#312E81" : item.Category switch
            {
                ClipCategory.Link => "#0C4A6E",
                ClipCategory.Code => "#3B0764",
                ClipCategory.Color => "#831843",
                ClipCategory.Email => "#064E3B",
                ClipCategory.Image => "#78350F",
                ClipCategory.Files => "#7C2D12",
                _ => "#1E293B"
            };
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex));
        }
        return new SolidColorBrush(Color.FromRgb(30, 41, 59));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CategoryForegroundBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is ClipItem item)
        {
            var colorHex = item.IsSnippet ? "#C7D2FE" : item.Category switch
            {
                ClipCategory.Link => "#7DD3FC",
                ClipCategory.Code => "#D8B4FE",
                ClipCategory.Color => "#F9A8D4",
                ClipCategory.Email => "#6EE7B7",
                ClipCategory.Image => "#FCD34D",
                ClipCategory.Files => "#FDBA74",
                _ => "#CBD5E1"
            };
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex));
        }
        return Brushes.LightGray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && !string.IsNullOrWhiteSpace(s) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class IsImageToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ClipKind.Image ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ImageThumbnailConverter : IValueConverter
{
    public static Func<string, string>? PathResolver { get; set; }
    private static readonly Dictionary<string, BitmapImage> Cache = new(StringComparer.OrdinalIgnoreCase);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not ClipItem item || item.Kind != ClipKind.Image || string.IsNullOrWhiteSpace(item.FilePath))
            return null;

        var fullPath = PathResolver?.Invoke(item.FilePath) ?? item.FilePath;
        if (!File.Exists(fullPath)) return null;

        lock (Cache)
        {
            if (Cache.TryGetValue(fullPath, out var cached))
                return cached;

            try
            {
                var bytes = File.ReadAllBytes(fullPath);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 96;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();

                if (Cache.Count > 120) Cache.Clear();
                Cache[fullPath] = bmp;
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
