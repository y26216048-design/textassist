using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace TextAssist.Windows.Services;

// Menu opens the native context menu on key-up in some editors.
// Consume both events for VK_APPS only. All other keys pass through.
internal sealed class MenuKeyService : IDisposable
{
    private const int AppsKey = 0x5D;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly KeyboardProc _callback;
    private nint _hook;
    private bool _down;

    public MenuKeyService() => _callback = OnKeyboard;
    public bool Enabled => _hook != 0;
    public event Action? Pressed;

    public void Enable()
    {
        if (Enabled) return;
        _hook = SetWindowsHookEx(13, _callback, GetModuleHandle(null), 0);
        if (_hook == 0) throw new InvalidOperationException("Не удалось назначить клавишу меню.", new Win32Exception());
    }

    private nint OnKeyboard(int code, nint message, nint data)
    {
        if (code < 0 || Marshal.ReadInt32(data) != AppsKey)
            return CallNextHookEx(_hook, code, message, data);
        if (message == 0x101 || message == 0x105)
        {
            bool wasDown = _down;
            _down = false;
            if (wasDown) _ = _dispatcher.BeginInvoke(() => { if (Enabled) Pressed?.Invoke(); });
        }
        else if (message == 0x100 || message == 0x104)
        {
            _down = true;
        }
        return 1;
    }

    public void Dispose()
    {
        if (!Enabled) return;
        UnhookWindowsHookEx(_hook);
        _hook = 0;
        _down = false;
    }

    private delegate nint KeyboardProc(int code, nint message, nint data);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int type, KeyboardProc callback, nint module, uint thread);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}
