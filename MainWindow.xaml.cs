using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipVault.Dialogs;
using ClipVault.Models;
using ClipVault.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using RadioButton = System.Windows.Controls.RadioButton;

namespace ClipVault;

public partial class MainWindow : Window
{
    private readonly VaultStore _store;
    private readonly ClipboardMonitor _monitor;
    private readonly OcrService _ocr;
    private readonly HotkeyService _hotkey;

    private string _activeFilter = "All";
    private ClipItem? _selectedItem;
    private IntPtr _previousForegroundWindow = IntPtr.Zero;
    private bool _suppressDeactivateHide;
    private bool _suppressTagSelectionChanged;
    private System.Windows.Threading.DispatcherTimer? _statusTimer;

    public event Action? StateRefreshed;

    public MainWindow(VaultStore store, ClipboardMonitor monitor, OcrService ocr, HotkeyService hotkey)
    {
        InitializeComponent();
        _store = store;
        _monitor = monitor;
        _ocr = ocr;
        _hotkey = hotkey;

        _store.Changed += () => Dispatcher.BeginInvoke(RefreshListAndStats);
        RefreshPauseUi();
        RefreshTagDropdown();
        RefreshListAndStats();
    }

    public void TogglePopup()
    {
        if (IsVisible && IsActive)
            HidePopup();
        else
            ShowPopup();
    }

    public void ShowPopup()
    {
        if (!IsVisible)
        {
            _previousForegroundWindow = AutoPasteService.CaptureForegroundWindow();
            Show();
        }
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        Topmost = true;
        RefreshListAndStats();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    public void HidePopup()
    {
        Hide();
    }

    public void TogglePause()
    {
        _monitor.IsPaused = !_monitor.IsPaused;
        RefreshPauseUi();
        SetStatus(_monitor.IsPaused ? "Capture paused — nothing will be recorded." : "Capture resumed.");
        StateRefreshed?.Invoke();
    }

    public void OpenNewSnippetDialog()
    {
        ShowPopup();
        _suppressDeactivateHide = true;
        try
        {
            var dlg = new SnippetDialog("New Reusable Snippet") { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                var item = _store.AddSnippet(dlg.ResultTitle, dlg.ResultContent, dlg.ResultTags);
                SelectItemById(item.Id);
                SetStatus("Saved reusable snippet.");
            }
        }
        finally
        {
            _suppressDeactivateHide = false;
        }
    }

    public void OpenSettingsDialog()
    {
        ShowPopup();
        _suppressDeactivateHide = true;
        try
        {
            var dlg = new SettingsDialog(_store) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                if (dlg.HotkeyChanged)
                {
                    _hotkey.Register(_store.Settings.HotkeyPreset);
                }
                RefreshPauseUi();
                RefreshListAndStats();
                SetStatus("Settings saved.");
                StateRefreshed?.Invoke();
            }
        }
        finally
        {
            _suppressDeactivateHide = false;
        }
    }

    private void RefreshPauseUi()
    {
        PauseButton.Content = _monitor.IsPaused ? "Resume" : "Pause";
        PausedBadge.Visibility = _monitor.IsPaused ? Visibility.Visible : Visibility.Collapsed;
        HotkeyHintText.Text = $"Hotkey: {_hotkey.ActiveHotkeyLabel}";
        PrimaryPasteButton.Content = _store.Settings.AutoPasteOnEnter ? "Paste Now (Enter)" : "Copy Now (Enter)";
    }

    private void RefreshTagDropdown()
    {
        _suppressTagSelectionChanged = true;
        try
        {
            var prev = TagFilterCombo.SelectedItem as string;
            TagFilterCombo.Items.Clear();
            TagFilterCombo.Items.Add("All tags");
            foreach (var tag in _store.GetAllTags())
                TagFilterCombo.Items.Add(tag);

            if (prev is not null && TagFilterCombo.Items.Contains(prev))
                TagFilterCombo.SelectedItem = prev;
            else
                TagFilterCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressTagSelectionChanged = false;
        }
    }

    private void RefreshListAndStats()
    {
        var stats = _store.GetStats();
        StatsBadgeText.Text = $"{stats.TotalItems:N0} items · {ClipItem.FormatBytes(stats.TotalBytes)}";

        RefreshTagDropdown();

        var tagFilter = TagFilterCombo.SelectedItem as string;
        var search = SearchBox.Text.Trim();
        var previousId = _selectedItem?.Id;

        var results = _store.Query(_activeFilter, tagFilter, search);
        ClipsList.ItemsSource = results;
        EmptyStatePanel.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (results.Count == 0)
        {
            _selectedItem = null;
            ShowInspector(null);
            return;
        }

        var match = previousId is not null ? results.FirstOrDefault(i => i.Id == previousId) : null;
        ClipsList.SelectedItem = match ?? results[0];
    }

    private void SelectItemById(string id)
    {
        if (ClipsList.ItemsSource is IEnumerable<ClipItem> list)
        {
            var match = list.FirstOrDefault(i => i.Id == id);
            if (match is not null)
            {
                ClipsList.SelectedItem = match;
                ClipsList.ScrollIntoView(match);
            }
        }
    }

    private void ShowInspector(ClipItem? item)
    {
        if (item is null)
        {
            NoSelectionPanel.Visibility = Visibility.Visible;
            InspectorPanel.Visibility = Visibility.Collapsed;
            return;
        }

        NoSelectionPanel.Visibility = Visibility.Collapsed;
        InspectorPanel.Visibility = Visibility.Visible;

        // Category badge
        DetailCategoryText.Text = item.CategoryLabel;
        var badgeHex = item.IsSnippet ? "#312E81" : item.Category switch
        {
            ClipCategory.Link => "#0C4A6E",
            ClipCategory.Code => "#3B0764",
            ClipCategory.Color => "#831843",
            ClipCategory.Email => "#064E3B",
            ClipCategory.Image => "#78350F",
            ClipCategory.Files => "#7C2D12",
            _ => "#1E293B"
        };
        var fgHex = item.IsSnippet ? "#C7D2FE" : item.Category switch
        {
            ClipCategory.Link => "#7DD3FC",
            ClipCategory.Code => "#D8B4FE",
            ClipCategory.Color => "#F9A8D4",
            ClipCategory.Email => "#6EE7B7",
            ClipCategory.Image => "#FCD34D",
            ClipCategory.Files => "#FDBA74",
            _ => "#CBD5E1"
        };
        DetailCategoryBadge.Background = BrushFromHex(badgeHex);
        DetailCategoryText.Foreground = BrushFromHex(fgHex);
        DetailMetaText.Text = $"{item.MetaLine} · {item.FormattedSize}";

        PinToggleButton.Content = item.IsPinned ? "Unpin" : "Pin";
        SnippetToggleButton.Content = item.IsSnippet ? "Unsnippet" : "Make Snippet";
        DetailTitleBox.Text = item.Title;
        DetailTagsBox.Text = string.Join(", ", item.Tags);

        // Reset sub-panels
        TextPreviewContainer.Visibility = Visibility.Collapsed;
        ImagePreviewContainer.Visibility = Visibility.Collapsed;
        FilesPreviewContainer.Visibility = Visibility.Collapsed;
        ColorSwatchCard.Visibility = Visibility.Collapsed;
        SmartActionBanner.Visibility = Visibility.Collapsed;
        TransformPanel.Visibility = Visibility.Collapsed;
        CopyRichButton.Visibility = Visibility.Collapsed;
        EditItemButton.IsEnabled = item.Kind == ClipKind.Text;

        if (item.Kind == ClipKind.Text)
        {
            TextPreviewContainer.Visibility = Visibility.Visible;
            TransformPanel.Visibility = Visibility.Visible;

            var fullText = _store.ReadFullText(item);
            FullTextBox.Text = fullText;
            FullTextBox.FontFamily = item.Category == ClipCategory.Code
                ? new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Courier New")
                : new System.Windows.Media.FontFamily("Segoe UI");

            if (!string.IsNullOrEmpty(item.RichTextFilePath))
                CopyRichButton.Visibility = Visibility.Visible;

            if (item.Category == ClipCategory.Color && !string.IsNullOrWhiteSpace(item.DetectedColorHex))
            {
                ColorSwatchCard.Visibility = Visibility.Visible;
                ColorSwatchBox.Background = BrushFromHex(item.DetectedColorHex);
                ColorHexText.Text = item.DetectedColorHex;
                ColorRgbText.Text = SmartDetector.HexToRgbString(item.DetectedColorHex) ?? string.Empty;
            }
            else if (item.Category is ClipCategory.Link or ClipCategory.Email)
            {
                SmartActionBanner.Visibility = Visibility.Visible;
                OpenLinkButton.Content = item.Category == ClipCategory.Email ? "Compose Email" : "Open Link in Browser";
            }
        }
        else if (item.Kind == ClipKind.Image)
        {
            ImagePreviewContainer.Visibility = Visibility.Visible;
            LoadFullImage(item);

            OcrStatusText.Text = item.OcrStatus switch
            {
                OcrStatus.Pending => "OCR Text (extracting offline…)",
                OcrStatus.Done => "OCR Text (searchable offline)",
                OcrStatus.Empty => "OCR Text (no text detected in image)",
                OcrStatus.Failed => "OCR Text (failed — click Re-run OCR)",
                _ => "OCR Text (click Re-run OCR to extract)"
            };
            OcrTextBox.Text = item.OcrText;
            CopyOcrButton.IsEnabled = !string.IsNullOrWhiteSpace(item.OcrText);
        }
        else if (item.Kind == ClipKind.Files)
        {
            FilesPreviewContainer.Visibility = Visibility.Visible;
            FilesTextBox.Text = _store.ReadFullText(item);
        }
    }

    private void LoadFullImage(ClipItem item)
    {
        var fullPath = _store.ResolveFullPath(item.FilePath);
        if (!File.Exists(fullPath))
        {
            FullImagePreview.Source = null;
            return;
        }
        try
        {
            var bytes = File.ReadAllBytes(fullPath);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            FullImagePreview.Source = bmp;
        }
        catch
        {
            FullImagePreview.Source = null;
        }
    }

    private void ApplyItemToClipboard(ClipItem item, bool forcePlainText, bool useRichFormat, bool allowAutoPaste)
    {
        if (item.Kind == ClipKind.Text)
        {
            var text = _store.ReadFullText(item);
            var rtf = (!forcePlainText && useRichFormat) ? _store.ReadRichText(item) : null;
            _monitor.CopyTextToClipboard(text, asPlainText: forcePlainText || rtf is null, rtfContent: rtf);
        }
        else if (item.Kind == ClipKind.Image)
        {
            _monitor.CopyImageToClipboard(_store.ResolveFullPath(item.FilePath));
        }
        else if (item.Kind == ClipKind.Files)
        {
            var list = _store.ReadFullText(item)
                .Replace("\r\n", "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _monitor.CopyFilesToClipboard(list);
        }

        _store.BumpLastCopied(item.Id);

        if (allowAutoPaste && _store.Settings.AutoPasteOnEnter && _previousForegroundWindow != IntPtr.Zero)
        {
            HidePopup();
            AutoPasteService.RestoreAndPaste(_previousForegroundWindow);
        }
        else
        {
            SetStatus(forcePlainText ? "Copied as plain text." : "Copied to clipboard.");
        }
    }

    private void SetStatus(string message)
    {
        StatusText.Text = message;
        _statusTimer?.Stop();
        _statusTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3.5)
        };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusText.Text = _monitor.IsPaused
                ? "Capture is paused — click Resume to continue saving."
                : "Ready — capturing everything you copy.";
        };
        _statusTimer.Start();
    }

    private static Brush BrushFromHex(string hex)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch
        {
            return Brushes.SlateGray;
        }
    }

    // ---------------- Event Handlers ----------------

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (!_suppressDeactivateHide && IsVisible)
        {
            HidePopup();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HidePopup();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control && _selectedItem is not null)
        {
            _store.TogglePin(_selectedItem.Id);
            SetStatus(_selectedItem.IsPinned ? "Unpinned clip." : "Pinned clip.");
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete && _selectedItem is not null && !DetailTitleBox.IsFocused && !DetailTagsBox.IsFocused && !SearchBox.IsFocused)
        {
            DeleteSelectedItem();
            e.Handled = true;
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RefreshListAndStats();
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (ClipsList.Items.Count == 0) return;

        if (e.Key == Key.Down)
        {
            var next = Math.Min(ClipsList.Items.Count - 1, ClipsList.SelectedIndex + 1);
            ClipsList.SelectedIndex = next;
            ClipsList.ScrollIntoView(ClipsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            var prev = Math.Max(0, ClipsList.SelectedIndex - 1);
            ClipsList.SelectedIndex = prev;
            ClipsList.ScrollIntoView(ClipsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _selectedItem is not null)
        {
            var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            ApplyItemToClipboard(_selectedItem, forcePlainText: shift, useRichFormat: ctrl, allowAutoPaste: !shift);
            e.Handled = true;
        }
    }

    private void TagFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTagSelectionChanged) return;
        RefreshListAndStats();
    }

    private void FilterPill_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
        {
            _activeFilter = tag;
            if (IsLoaded)
                RefreshListAndStats();
        }
    }

    private void ClipsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedItem = ClipsList.SelectedItem as ClipItem;
        ShowInspector(_selectedItem);
    }

    private void ClipsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_selectedItem is not null)
            ApplyItemToClipboard(_selectedItem, forcePlainText: false, useRichFormat: false, allowAutoPaste: true);
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e) => TogglePause();
    private void NewSnippet_Click(object sender, RoutedEventArgs e) => OpenNewSnippetDialog();
    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettingsDialog();
    private void Hide_Click(object sender, RoutedEventArgs e) => HidePopup();

    private void PinToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        _store.TogglePin(_selectedItem.Id);
    }

    private void SnippetToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        _store.ToggleSnippet(_selectedItem.Id);
    }

    private void EditItem_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _selectedItem.Kind != ClipKind.Text) return;
        _suppressDeactivateHide = true;
        try
        {
            var dlg = new SnippetDialog(
                dialogTitle: "Edit Clip / Snippet",
                initialTitle: _selectedItem.Title,
                initialContent: _store.ReadFullText(_selectedItem),
                initialTags: _selectedItem.Tags,
                isSnippet: _selectedItem.IsSnippet)
            {
                Owner = this
            };

            if (dlg.ShowDialog() == true)
            {
                _store.UpdateSnippetOrMetadata(
                    _selectedItem.Id,
                    dlg.ResultTitle,
                    isPinned: _selectedItem.IsPinned || dlg.ResultIsSnippet,
                    isSnippet: dlg.ResultIsSnippet,
                    dlg.ResultTags,
                    updatedText: dlg.ResultContent);
                SetStatus("Updated clip.");
            }
        }
        finally
        {
            _suppressDeactivateHide = false;
        }
    }

    private void DeleteItem_Click(object sender, RoutedEventArgs e) => DeleteSelectedItem();

    private void DeleteSelectedItem()
    {
        if (_selectedItem is null) return;
        var id = _selectedItem.Id;
        _store.DeleteItem(id);
        SetStatus("Deleted clip.");
    }

    private void MetaBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SaveMeta();
            e.Handled = true;
        }
    }

    private void SaveMeta_Click(object sender, RoutedEventArgs e) => SaveMeta();

    private void SaveMeta()
    {
        if (_selectedItem is null) return;
        var tags = DetailTagsBox.Text
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _store.UpdateTitle(_selectedItem.Id, DetailTitleBox.Text);
        _store.SetTags(_selectedItem.Id, tags);
        SetStatus("Saved title & tags.");
    }

    private void CopyHex_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem?.DetectedColorHex is not string hex) return;
        _monitor.CopyTextToClipboard(hex, asPlainText: true);
        SetStatus($"Copied {hex}");
    }

    private void CopyRgb_Click(object sender, RoutedEventArgs e)
    {
        var rgb = SmartDetector.HexToRgbString(_selectedItem?.DetectedColorHex);
        if (rgb is null) return;
        _monitor.CopyTextToClipboard(rgb, asPlainText: true);
        SetStatus($"Copied {rgb}");
    }

    private void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        var target = _store.ReadFullText(_selectedItem).Trim();
        if (_selectedItem.Category == ClipCategory.Email)
            target = target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? target : "mailto:" + target;
        else if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                 !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                 !target.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            target = "https://" + target;

        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch { }
    }

    private void OpenImageFile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        var path = _store.ResolveFullPath(_selectedItem.FilePath);
        if (File.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void RunOcr_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _selectedItem.Kind != ClipKind.Image) return;
        _ocr.Enqueue(_selectedItem);
        SetStatus("Running offline Windows OCR…");
    }

    private void CopyOcr_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedItem?.OcrText)) return;
        _monitor.CopyTextToClipboard(_selectedItem.OcrText, asPlainText: true);
        SetStatus("Copied OCR text.");
    }

    private void RevealFile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        var first = _store.ReadFullText(_selectedItem)
            .Replace("\r\n", "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{first}\"") { UseShellExecute = true });
        }
    }

    private void Transform_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _selectedItem.Kind != ClipKind.Text) return;
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string action) return;

        var original = _store.ReadFullText(_selectedItem);
        var transformed = SmartDetector.Transform(original, action);
        FullTextBox.Text = transformed;
        _monitor.CopyTextToClipboard(transformed, asPlainText: true);
        SetStatus($"Applied '{btn.Content}' and copied to clipboard.");
    }

    private void CopyRich_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        ApplyItemToClipboard(_selectedItem, forcePlainText: false, useRichFormat: true, allowAutoPaste: false);
    }

    private void CopyPlain_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        ApplyItemToClipboard(_selectedItem, forcePlainText: true, useRichFormat: false, allowAutoPaste: false);
    }

    private void PasteNow_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        ApplyItemToClipboard(_selectedItem, forcePlainText: false, useRichFormat: false, allowAutoPaste: true);
    }

    private void QuickArchive_Click(object sender, RoutedEventArgs e)
    {
        _suppressDeactivateHide = true;
        try
        {
            var confirm = System.Windows.MessageBox.Show(this,
                "Archive all unpinned, non-snippet items into your Vault's archive folder?\n\nPinned items and snippets remain active.",
                "Archive Unpinned Items", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            var (count, path) = _store.ArchiveUnpinned();
            SetStatus(count == 0 ? "Nothing unpinned to archive." : $"Archived {count:N0} items to archive folder.");
        }
        finally
        {
            _suppressDeactivateHide = false;
        }
    }

    private void OpenVaultFolder_Click(object sender, RoutedEventArgs e)
    {
        (System.Windows.Application.Current as App)?.OpenVaultFolder();
    }
}
