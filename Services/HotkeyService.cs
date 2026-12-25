using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ClipVault.Services;

public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x9001;

    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkV = 0x56;
    private const uint VkB = 0x42;

    private readonly HwndSource _hwndSource;
    private bool _registered;

    public string ActiveHotkeyLabel { get; private set; } = string.Empty;
    public event Action? HotkeyPressed;

    public HotkeyService()
    {
        var parameters = new HwndSourceParameters("ClipVaultHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public bool Register(string preferredPreset)
    {
        Unregister();

        var candidates = new List<(string Label, uint Modifiers, uint Key)>
        {
            ParsePreset(preferredPreset),
            ("Ctrl+Shift+V", ModControl | ModShift | ModNoRepeat, VkV),
            ("Ctrl+Alt+V", ModControl | ModAlt | ModNoRepeat, VkV),
            ("Alt+V", ModAlt | ModNoRepeat, VkV),
            ("Ctrl+Shift+B", ModControl | ModShift | ModNoRepeat, VkB)
        };

        foreach (var candidate in candidates.DistinctBy(c => c.Label))
        {
            if (RegisterHotKey(_hwndSource.Handle, HotkeyId, candidate.Modifiers, candidate.Key))
            {
                _registered = true;
                ActiveHotkeyLabel = candidate.Label;
                return true;
            }
        }

        ActiveHotkeyLabel = "None";
        return false;
    }

    private static (string Label, uint Modifiers, uint Key) ParsePreset(string preset) => preset switch
    {
        "Ctrl+Alt+V" => ("Ctrl+Alt+V", ModControl | ModAlt | ModNoRepeat, VkV),
        "Alt+V" => ("Alt+V", ModAlt | ModNoRepeat, VkV),
        "Ctrl+Shift+B" => ("Ctrl+Shift+B", ModControl | ModShift | ModNoRepeat, VkB),
        _ => ("Ctrl+Shift+V", ModControl | ModShift | ModNoRepeat, VkV)
    };

    public void Unregister()
    {
        if (!_registered) return;
        UnregisterHotKey(_hwndSource.Handle, HotkeyId);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
