using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TextAssist.Core;

public sealed class AssistantSettings
{
	public CorrectionMode Mode { get; set; } = CorrectionMode.Punctuation;

	public TextLanguage Language { get; set; }

	public CorrectionProvider Provider { get; set; }

	public bool StartWithWindows { get; set; } = true;

	public string Hotkey { get; set; } = "Alt+Space";

	public bool ManualHotkeyEnabled { get; set; }

	public bool VoiceHotkeyEnabled { get; set; } = true;

	public string LanguageToolEndpoint { get; set; } = "http://localhost:8081/v2/check";

	public string AiEndpoint { get; set; } = "https://api.openai.com/v1/chat/completions";

	public string AiModel { get; set; } = "gpt-4.1-mini";

	public bool AllowNetwork { get; set; }

	public bool InlineEnabled { get; set; } = true;

	public bool InlineAutomatic { get; set; } = true;

	public bool WordAutomatic { get; set; } = true;

	public bool DesktopAutomatic { get; set; } = true;

	public List<string> ExcludedApps { get; set; }

	public AssistantSettings()
	{
		int num = 10;
		List<string> list = new List<string>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<string> span = CollectionsMarshal.AsSpan(list);
		span[0] = "1Password";
		span[1] = "KeePass";
		span[2] = "KeePassXC";
		span[3] = "Bitwarden";
		span[4] = "CredentialUIBroker";
		span[5] = "WindowsTerminal";
		span[6] = "cmd";
		span[7] = "powershell";
		span[8] = "pwsh";
		span[9] = "mstsc";
		ExcludedApps = list;
	}
}
