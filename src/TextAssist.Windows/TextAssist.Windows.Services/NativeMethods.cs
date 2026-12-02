// These fields are initialized by Win32 marshalling or default-zero native structures.
#pragma warning disable CS0649
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace TextAssist.Windows.Services;

internal static class NativeMethods
{
	internal const int AppsKey = 0x5D;

	internal struct INPUT
	{
		internal uint Type;

		internal InputUnion Data;
	}

	[StructLayout(LayoutKind.Explicit)]
	internal struct InputUnion
	{
		[FieldOffset(0)]
		internal KEYBDINPUT Keyboard;

		[FieldOffset(0)]
		internal MOUSEINPUT Mouse;
	}

	internal struct KEYBDINPUT
	{
		internal ushort Vk;

		internal ushort Scan;

		internal uint Flags;

		internal uint Time;

		internal nuint Extra;
	}

	internal struct MOUSEINPUT
	{
		internal int X;

		internal int Y;

		internal uint MouseData;

		internal uint Flags;

		internal uint Time;

		internal nuint Extra;
	}

	[DllImport("user32.dll")]
	internal static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool IsChild(nint parent, nint child);

	[DllImport("user32.dll")]
	internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll")]
	internal static extern nint GetKeyboardLayout(uint threadId);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool SetForegroundWindow(nint hwnd);

	[DllImport("user32.dll")]
	internal static extern short GetAsyncKeyState(int key);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool UnregisterHotKey(nint hwnd, int id);

	[DllImport("user32.dll")]
	internal static extern uint GetClipboardSequenceNumber();

	[DllImport("user32.dll", SetLastError = true)]
	internal static extern uint SendInput(uint count, INPUT[] inputs, int size);

	[DllImport("dwmapi.dll")]
	internal static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

	internal static void Chord(ushort key)
	{
		INPUT[] inputs = new INPUT[4]
		{
			Make(17, up: false),
			Make(key, up: false),
			Make(key, up: true),
			Make(17, up: true)
		};
		if (SendInput(4u, inputs, Marshal.SizeOf<INPUT>()) != 4)
		{
			throw new InvalidOperationException("Windows заблокировала ввод. Запускайте редактор и помощник с одинаковыми обычными правами.");
		}
		static INPUT Make(ushort vk, bool up)
		{
			return new INPUT
			{
				Type = 1u,
				Data = new InputUnion
				{
					Keyboard = new KEYBDINPUT
					{
						Vk = vk,
						Flags = (up ? 2u : 0u)
					}
				}
			};
		}
	}

	internal static bool AnyInputKeyDown()
	{
		// Ignore shortcut-only keys, whose state can remain pressed when another hook consumes them.
		return Enumerable.Range(1, 255).Any(key => IsEditingKey(key) && (GetAsyncKeyState(key) & 0x8000) != 0);
	}

	private static bool IsEditingKey(int key) => key is
		>= 0x01 and <= 0x06 or 0x08 or 0x09 or 0x0C or 0x0D or >= 0x10 and <= 0x12 or 0x1B or
		>= 0x20 and <= 0x28 or 0x2D or 0x2E or >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5C or
		>= 0x60 and <= 0x6F or >= 0xA0 and <= 0xA5 or >= 0xBA and <= 0xC0 or
		>= 0xDB and <= 0xE2 or 0xE5 or 0xE7;

	internal static void InsertUnicode(string text)
	{
		if (text.Length == 0 || text.Any(char.IsControl))
			throw new InvalidOperationException("Недопустимый текст для вставки.");

		INPUT[] inputs = new INPUT[text.Length * 2];
		for (int i = 0; i < text.Length; i++)
		{
			inputs[i * 2] = UnicodeKey(text[i], 4u);
			inputs[i * 2 + 1] = UnicodeKey(text[i], 6u);
		}
		int size = Marshal.SizeOf<INPUT>();
		uint sent = SendInput((uint)inputs.Length, inputs, size);
		if (sent == inputs.Length) return;
		if ((sent & 1) != 0)
			SendInput(1, new[] { inputs[sent] }, size);
		throw new InvalidOperationException("Windows не завершила вставку текста.");

		static INPUT UnicodeKey(char scan, uint flags) => new()
		{
			Type = 1u,
			Data = new InputUnion { Keyboard = new KEYBDINPUT { Scan = scan, Flags = flags } }
		};
	}

	internal static void DeleteSelection()
	{
		const ushort DeleteKey = 0x2E;
		INPUT[] inputs =
		[
			new() { Type = 1u, Data = new InputUnion { Keyboard = new KEYBDINPUT { Vk = DeleteKey } } },
			new() { Type = 1u, Data = new InputUnion { Keyboard = new KEYBDINPUT { Vk = DeleteKey, Flags = 2u } } }
		];
		int size = Marshal.SizeOf<INPUT>();
		uint sent = SendInput((uint)inputs.Length, inputs, size);
		if (sent == 1) SendInput(1, [inputs[1]], size);
		if (sent != inputs.Length) throw new InvalidOperationException("Windows не завершила правку текста.");
	}

	internal static async Task WaitForModifiersAsync()
	{
		for (int i = 0; i < 80; i++)
		{
			if (new int[6] { 16, 17, 18, 32, 91, 92 }.All((int k) => (GetAsyncKeyState(k) & 0x8000) == 0))
			{
				return;
			}
			await Task.Delay(20);
		}
		throw new InvalidOperationException("Отпустите клавиши и повторите попытку.");
	}
}
