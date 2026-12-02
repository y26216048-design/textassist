using System;
using System.IO;
using Microsoft.Win32;

namespace TextAssist.Windows.Services;

public static class StartupService
{
	public static void SetEnabled(bool enabled)
	{
		using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true);
		if (enabled)
		{
			string text = Environment.ProcessPath ?? throw new InvalidOperationException("Не найден путь к приложению.");
			if (Path.GetFileNameWithoutExtension(text).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidOperationException("Для автозапуска запускайте TextAssist.exe, а не dotnet TextAssist.dll.");
			}
			registryKey.SetValue("TextAssist", "\"" + text + "\" --background");
		}
		else
		{
			registryKey.DeleteValue("TextAssist", throwOnMissingValue: false);
		}
	}
}
