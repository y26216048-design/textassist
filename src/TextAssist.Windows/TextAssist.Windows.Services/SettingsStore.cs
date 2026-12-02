using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class SettingsStore
{
	private readonly string _folder;

	public AssistantSettings Settings { get; private set; } = new AssistantSettings();

	public string LoadNotice { get; private set; } = "";

	public SettingsStore(string? folder = null)
	{
		_folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TextAssist");
		Directory.CreateDirectory(_folder);
		string path = Path.Combine(_folder, "settings.json");
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			AssistantSettings assistantSettings = JsonSerializer.Deserialize<AssistantSettings>(File.ReadAllText(path)) ?? throw new JsonException();
			if (assistantSettings.ExcludedApps == null || !Enum.IsDefined(assistantSettings.Mode) || !Enum.IsDefined(assistantSettings.Language) || !Enum.IsDefined(assistantSettings.Provider))
			{
				throw new JsonException();
			}
			Settings = assistantSettings;
		}
		catch (Exception ex) when (ex is JsonException || ex is IOException)
		{
			LoadNotice = "Настройки повреждены. Использованы безопасные значения по умолчанию; проверьте исключения и автозапуск.";
		}
	}

	public void Save(AssistantSettings settings, string key)
	{
		byte[] array = (string.IsNullOrEmpty(key) ? null : ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser));
		string text = Path.Combine(_folder, "settings.tmp");
		File.WriteAllText(text, JsonSerializer.Serialize(settings, new JsonSerializerOptions
		{
			WriteIndented = true
		}));
		string path = Path.Combine(_folder, "key.dpapi");
		if (array != null)
		{
			File.WriteAllBytes(path, array);
		}
		else if (File.Exists(path))
		{
			File.Delete(path);
		}
		File.Move(text, Path.Combine(_folder, "settings.json"), overwrite: true);
		Settings = settings;
	}

	public string ReadKey()
	{
		string path = Path.Combine(_folder, "key.dpapi");
		if (!File.Exists(path))
		{
			return "";
		}
		try
		{
			return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
		}
		catch (Exception ex) when (ex is CryptographicException || ex is IOException)
		{
			return "";
		}
	}
}
