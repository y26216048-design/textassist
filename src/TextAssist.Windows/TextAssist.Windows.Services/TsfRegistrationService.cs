using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TextAssist.Windows.Services;

public static class TsfRegistrationService
{
	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int Setup();

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate nint Stage();

	public static bool ModuleAvailable => File.Exists(Path.Combine(AppContext.BaseDirectory, "TextAssist.Tsf.dll"));

	public static bool SystemModuleInstalled
	{
		get
		{
			using RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("Software\\TextAssist\\SystemModule");
			object obj = registryKey?.GetValue("Installed");
			return obj is int && (int)obj == 1 && registryKey.GetValue("ModulePath") is string text && text.StartsWith(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TextAssist.System") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(text);
		}
	}

	public static Task InstallSystemAsync()
	{
		return RunSystemAsync(install: true);
	}

	public static Task UninstallSystemAsync()
	{
		return RunSystemAsync(install: false);
	}

	private static async Task RunSystemAsync(bool install)
	{
		string text = Path.Combine(AppContext.BaseDirectory, "TextAssist.SystemModule.exe");
		if (!File.Exists(text))
		{
			throw new InvalidOperationException("Системный установщик отсутствует. Установите полный пакет TextAssist.");
		}
		using Process process = Process.Start(new ProcessStartInfo(text, install ? "--install" : "--uninstall")
		{
			UseShellExecute = true,
			Verb = "runas"
		}) ?? throw new InvalidOperationException("Windows не запустила настройку модуля.");
		await process.WaitForExitAsync();
		if (process.ExitCode != 0 || SystemModuleInstalled != install)
		{
			throw new InvalidOperationException("Настройка системного модуля не завершена. Автоисправление Word доступно без него.");
		}
	}

	public static void Install()
	{
		Invoke("TextAssistInstall");
	}

	public static void Activate()
	{
		Invoke("TextAssistActivate");
	}

	public static void Uninstall()
	{
		Invoke("TextAssistUninstall");
	}

	public static void SelfTest()
	{
		Invoke("TextAssistSelfTest");
	}

	private static void Invoke(string export)
	{
		if (!ModuleAvailable)
		{
			throw new InvalidOperationException("Не найден TextAssist.Tsf.dll рядом с приложением. Используйте полный portable-пакет.");
		}
		nint handle = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "TextAssist.Tsf.dll"));
		try
		{
			int num = Marshal.GetDelegateForFunctionPointer<Setup>(NativeLibrary.GetExport(handle, export))();
			if (num != 0)
			{
				string value = "";
				if (NativeLibrary.TryGetExport(handle, "TextAssistSetupStage", out var address))
				{
					value = Marshal.PtrToStringUni(Marshal.GetDelegateForFunctionPointer<Stage>(address)()) ?? "";
				}
				throw new InvalidOperationException($"{value}: TSF 0x{num:X8} ({export}).");
			}
		}
		finally
		{
			NativeLibrary.Free(handle);
		}
	}
}
