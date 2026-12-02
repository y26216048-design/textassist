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
		return Enumerable.Range(1, 255).Any((int key) => (GetAsyncKeyState(key) & 0x8000) != 0);
	}

	internal static void ReplaceSelectionWithUnicode(string text, int caretSteps)
	{
		if (text.Length == 0 || text.Any(char.IsControl))
		{
			throw new InvalidOperationException("Недопустимая автоматическая замена.");
		}
		List<INPUT> list = new List<INPUT>((text.Length + caretSteps) * 2);
		foreach (char scan in text)
		{
			list.Add(new INPUT
			{
				Type = 1u,
				Data = new InputUnion
				{
					Keyboard = new KEYBDINPUT
					{
						Scan = scan,
						Flags = 4u
					}
				}
			});
			list.Add(new INPUT
			{
				Type = 1u,
				Data = new InputUnion
				{
					Keyboard = new KEYBDINPUT
					{
						Scan = scan,
						Flags = 6u
					}
				}
			});
		}
		for (int j = 0; j < caretSteps; j++)
		{
			list.Add(Right(up: false));
			list.Add(Right(up: true));
		}
		uint num = SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
		if (num != list.Count)
		{
			if (num > text.Length * 2 && (num & 1) != 0)
			{
				SendInput(1u, new INPUT[1] { Right(up: true) }, Marshal.SizeOf<INPUT>());
			}
			throw new InvalidOperationException("Windows не завершила автоматическую замену.");
		}
		static INPUT Right(bool up)
		{
			return new INPUT
			{
				Type = 1u,
				Data = new InputUnion
				{
					Keyboard = new KEYBDINPUT
					{
						Vk = 39,
						Flags = ((!up) ? 1u : 3u)
					}
				}
			};
		}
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
