using System;
using System.Windows;
using System.Windows.Interop;

namespace TextAssist.Windows.Services;

public static class WindowAppearance
{
	public static void Apply(Window window)
	{
		window.SourceInitialized += (object? _, EventArgs _) =>
		{
			nint handle = new WindowInteropHelper(window).Handle;
			int value = 2;
			NativeMethods.DwmSetWindowAttribute(handle, 33, ref value, 4);
		};
	}
}
