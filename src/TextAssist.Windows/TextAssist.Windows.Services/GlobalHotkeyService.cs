using System;
using System.Windows.Interop;

namespace TextAssist.Windows.Services;

public sealed class GlobalHotkeyService : IDisposable
{
	private readonly HwndSource _source;

	private int _id = 901;

	public string Current { get; private set; } = "";

	public event EventHandler? Pressed;

	public GlobalHotkeyService()
	{
		_source = new HwndSource(new HwndSourceParameters("TextAssist.Hotkey")
		{
			Width = 0,
			Height = 0,
			WindowStyle = 0
		});
		_source.AddHook(Hook);
	}

	public void Register(string shortcut)
	{
		(uint, uint) tuple = shortcut switch
		{
			"Alt+Space" => (1u, 32u),
			"Ctrl+Alt+Space" => (3u, 32u),
			"Ctrl+Shift+F9" => (6u, 120u),
			"Menu" => (0u, 0x5Du),
			"Ctrl+Alt+V" => (3u, 0x56u),
			_ => throw new InvalidOperationException("Неизвестное сочетание клавиш."),
		};
		uint item = tuple.Item1;
		uint item2 = tuple.Item2;
		int id = _id + 1;
		if (!NativeMethods.RegisterHotKey(_source.Handle, id, item | 0x4000, item2))
		{
			throw new InvalidOperationException(shortcut + " уже занято. Выберите другое сочетание в настройках.");
		}
		NativeMethods.UnregisterHotKey(_source.Handle, _id);
		_id = id;
		Current = shortcut;
	}

	private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg == 786 && ((IntPtr)wParam).ToInt32() == _id)
		{
			handled = true;
			Pressed?.Invoke(this, EventArgs.Empty);
		}
		return IntPtr.Zero;
	}

	public void Unregister()
	{
		NativeMethods.UnregisterHotKey(_source.Handle, _id);
		Current = "";
	}

	public void Dispose()
	{
		NativeMethods.UnregisterHotKey(_source.Handle, _id);
		_source.Dispose();
	}
}
