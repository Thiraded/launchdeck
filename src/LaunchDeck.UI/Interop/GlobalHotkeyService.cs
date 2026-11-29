using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace LaunchDeck.UI.Interop;

/// <summary>
/// Registers a global Windows hotkey on a hidden message-only HWND.
/// </summary>
public sealed partial class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x4C44; // "LD"
    private static readonly nint HwndMessage = new(-3);

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint DefaultModifiers = ModAlt;
    public const uint DefaultVirtualKey = 0x57; // 'W'

    private HwndSource? _hwndSource;
    private bool _registered;
    private bool _disposed;

    public event EventHandler? HotkeyPressed;
    public string? LastError { get; private set; }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint hWnd, int id);

    public bool Start(uint modifiers = DefaultModifiers, uint virtualKey = DefaultVirtualKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Stop();

        var parameters = new HwndSourceParameters("LaunchDeckHotkeyHost")
        {
            ParentWindow = HwndMessage,
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        if (!RegisterHotKey(_hwndSource.Handle, HotkeyId, modifiers, virtualKey))
        {
            int err = Marshal.GetLastPInvokeError();
            LastError = $"RegisterHotKey failed with Win32 error {err}";
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
            return false;
        }

        _registered = true;
        LastError = null;
        return true;
    }

    public void Stop()
    {
        if (_hwndSource is null)
        {
            return;
        }

        if (_registered)
        {
            UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _registered = false;
        }

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
        _hwndSource = null;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        }
        return nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Stop();
    }
}
