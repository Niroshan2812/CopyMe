using System.Diagnostics;
using System.IO;
using System.Windows;
using ClipVault.Models;
using ClipVault.Services;
using Forms = System.Windows.Forms;

namespace ClipVault.Dialogs;

public partial class SettingsDialog : Window
{
    private readonly VaultStore _store;
    public bool SettingsChanged { get; private set; }
    public bool HotkeyChanged { get; private set; }

    public SettingsDialog(VaultStore store)
    {
        InitializeComponent();
        _store = store;

        var stats = store.GetStats();
        StatsText.Text =
            $"{stats.TotalItems:N0} items · {stats.PinnedCount} pinned · {stats.SnippetCount} snippets · " +
            $"{stats.ImageCount} images · {ClipItem.FormatBytes(stats.TotalBytes)} stored on disk";

        VaultPathBox.Text = store.VaultDirectory;
        AutoPasteCheck.IsChecked = store.Settings.AutoPasteOnEnter;
        AutoOcrCheck.IsChecked = store.Settings.AutoOcr;
        PrivacyCheck.IsChecked = store.Settings.RespectWindowsPrivacyFlags;
        StartupCheck.IsChecked = StartupService.IsEnabled();

        foreach (System.Windows.Controls.ComboBoxItem item in HotkeyCombo.Items)
        {
            if (string.Equals(item.Content?.ToString(), store.Settings.HotkeyPreset, StringComparison.OrdinalIgnoreCase))
            {
                HotkeyCombo.SelectedItem = item;
                break;
            }
        }
        if (HotkeyCombo.SelectedIndex < 0) HotkeyCombo.SelectedIndex = 0;
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Choose a folder to store your ClipVault history",
            SelectedPath = VaultPathBox.Text,
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            VaultPathBox.Text = dialog.SelectedPath;
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = VaultPathBox.Text;
        if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void ArchiveUnpinned_Click(object sender, RoutedEventArgs e)
    {
        var confirm = System.Windows.MessageBox.Show(this,
            "Move all unpinned, non-snippet items into the vault's archive folder?\n\nNothing is deleted—you can open the archive folder anytime.",
            "Archive Unpinned Items", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var (count, path) = _store.ArchiveUnpinned();
        System.Windows.MessageBox.Show(this,
            count == 0 ? "No unpinned items to archive." : $"Archived {count:N0} items to:\n{path}",
            "ClipVault", MessageBoxButton.OK, MessageBoxImage.Information);
        RefreshStats();
    }

    private void ClearUnpinned_Click(object sender, RoutedEventArgs e)
    {
        var confirm = System.Windows.MessageBox.Show(this,
            "Permanently delete all unpinned, non-snippet items?\n\nPinned items and snippets will be kept safe.",
            "Clear Unpinned Items", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var count = _store.ClearUnpinned();
        System.Windows.MessageBox.Show(this,
            count == 0 ? "No unpinned items to delete." : $"Deleted {count:N0} unpinned items.",
            "ClipVault", MessageBoxButton.OK, MessageBoxImage.Information);
        RefreshStats();
    }

    private void RefreshStats()
    {
        var stats = _store.GetStats();
        StatsText.Text =
            $"{stats.TotalItems:N0} items · {stats.PinnedCount} pinned · {stats.SnippetCount} snippets · " +
            $"{stats.ImageCount} images · {ClipItem.FormatBytes(stats.TotalBytes)} stored on disk";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var newHotkey = (HotkeyCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString()
                        ?? "Ctrl+Shift+V";
        HotkeyChanged = !string.Equals(newHotkey, _store.Settings.HotkeyPreset, StringComparison.OrdinalIgnoreCase);

        _store.Settings.HotkeyPreset = newHotkey;
        _store.Settings.AutoPasteOnEnter = AutoPasteCheck.IsChecked == true;
        _store.Settings.AutoOcr = AutoOcrCheck.IsChecked == true;
        _store.Settings.RespectWindowsPrivacyFlags = PrivacyCheck.IsChecked == true;
        _store.Settings.RunOnStartup = StartupCheck.IsChecked == true;

        _ = StartupService.SetEnabled(_store.Settings.RunOnStartup);

        var targetDir = VaultPathBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(targetDir) &&
            !string.Equals(Path.GetFullPath(targetDir), _store.VaultDirectory, StringComparison.OrdinalIgnoreCase))
        {
            _store.ChangeVaultDirectory(targetDir, moveExisting: MoveFilesCheck.IsChecked == true);
        }
        else
        {
            _store.SaveSettings();
        }

        SettingsChanged = true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void StopExit_Click(object sender, RoutedEventArgs e)
    {
        var confirm = System.Windows.MessageBox.Show(this,
            "Stop ClipVault completely?\n\nBackground clipboard capture will stop until you launch ClipVault again.",
            "Stop ClipVault", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        DialogResult = false;
        (System.Windows.Application.Current as App)?.ExitCleanly();
    }
}
