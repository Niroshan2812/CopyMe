using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ClipVault.Services;

public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _startupItem;
    private Icon? _activeIcon;
    private Icon? _pausedIcon;

    public event Action? ShowRequested;
    public event Action? NewSnippetRequested;
    public event Action? PauseToggled;
    public event Action? OpenFolderRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public TrayService(string hotkeyLabel, bool startPaused)
    {
        _activeIcon = CreateBadgeIcon(paused: false);
        _pausedIcon = CreateBadgeIcon(paused: true);

        var menu = new ContextMenuStrip();
        menu.Items.Add($"Open ClipVault ({hotkeyLabel})", null, (_, _) => ShowRequested?.Invoke());
        menu.Items.Add("New Snippet…", null, (_, _) => NewSnippetRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());

        _pauseItem = new ToolStripMenuItem("Pause Capture")
        {
            Checked = startPaused
        };
        _pauseItem.Click += (_, _) => PauseToggled?.Invoke();
        menu.Items.Add(_pauseItem);

        menu.Items.Add("Open Vault Folder", null, (_, _) => OpenFolderRequested?.Invoke());
        menu.Items.Add("Settings…", null, (_, _) => SettingsRequested?.Invoke());

        _startupItem = new ToolStripMenuItem("Start with Windows")
        {
            Checked = StartupService.IsEnabled()
        };
        _startupItem.Click += (_, _) =>
        {
            var next = !_startupItem.Checked;
            if (StartupService.SetEnabled(next))
                _startupItem.Checked = next;
        };
        menu.Items.Add(_startupItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit ClipVault", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new NotifyIcon
        {
            Icon = startPaused ? _pausedIcon : _activeIcon,
            Text = $"ClipVault ({hotkeyLabel})",
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ShowRequested?.Invoke();
        };
    }

    public void UpdateState(bool isPaused, string hotkeyLabel)
    {
        _pauseItem.Checked = isPaused;
        _startupItem.Checked = StartupService.IsEnabled();
        _notifyIcon.Icon = isPaused ? _pausedIcon : _activeIcon;
        var suffix = isPaused ? " [Paused]" : string.Empty;
        var text = $"ClipVault ({hotkeyLabel}){suffix}";
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void ShowBalloon(string title, string message)
    {
        _notifyIcon.ShowBalloonTip(2500, title, message, ToolTipIcon.Info);
    }

    private static Icon CreateBadgeIcon(bool paused)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Rounded indigo badge
        var bgColor = paused ? Color.FromArgb(100, 116, 139) : Color.FromArgb(99, 102, 241);
        using (var path = CreateRoundedRect(new Rectangle(2, 2, 28, 28), 7))
        using (var brush = new SolidBrush(bgColor))
        {
            g.FillPath(brush, path);
        }

        // Clipboard outline
        using (var pen = new Pen(Color.White, 2.2f))
        {
            g.DrawRectangle(pen, 9, 9, 14, 15);
            g.DrawLine(pen, 12, 14, 20, 14);
            g.DrawLine(pen, 12, 18, 18, 18);
        }

        // Clipboard top clip
        using (var clipBrush = new SolidBrush(Color.White))
        {
            g.FillRectangle(clipBrush, 12, 6, 8, 4);
        }

        if (paused)
        {
            using var pauseBrush = new SolidBrush(Color.FromArgb(245, 158, 11));
            g.FillEllipse(pauseBrush, 19, 19, 11, 11);
            using var barBrush = new SolidBrush(Color.White);
            g.FillRectangle(barBrush, 22, 22, 2, 5);
            g.FillRectangle(barBrush, 25, 22, 2, 5);
        }

        return Icon.FromHandle(bmp.GetHicon());
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _activeIcon?.Dispose();
        _pausedIcon?.Dispose();
    }
}
