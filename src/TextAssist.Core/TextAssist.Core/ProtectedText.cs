using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TextAssist.Core;

public static class ProtectedText
{
	private static readonly Regex Pattern = new Regex(
		"```[\\s\\S]*?```|`[^`\\r\\n]*`|\\b[a-z][a-z0-9+.-]*://[^\\s<>]+|" +
		"(?<![\\p{L}\\p{N}])[a-z]:[\\\\/][^\\s<>\\\"|?*]+|\\\\\\\\[^\\s<>\\\"|?*]+|" +
		"[\\w.+-]+@[\\w.-]+\\.[\\p{L}]{2,}|" +
		"\\b[\\p{L}\\p{N}]+(?:_[\\p{L}\\p{N}]+)+\\b|" +
		"\\b[\\w-]+\\.(?:com|org|net|ru|io|exe|dll|cs|json|txt|js|ts|tsx|py|md|yaml|yml|html|css|xml|sql|pdf|docx|xlsx)\\b",
		RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public static string MaskForOffsets(string text)
	{
		return Pattern.Replace(text, (Match m) => new string('￼', m.Length));
	}

	public static (string Masked, Dictionary<string, string> Values) Mask(string text)
	{
		Dictionary<string, string> values = new Dictionary<string, string>();
		return (Masked: Pattern.Replace(text, (Match m) =>
		{
			string text2 = "\ue000" + Guid.NewGuid().ToString("N") + "\ue001";
			values.Add(text2, m.Value);
			return text2;
		}), Values: values);
	}

	public static string Restore(string text, Dictionary<string, string> values)
	{
		foreach (KeyValuePair<string, string> value in values)
		{
			text = text.Replace(value.Key, value.Value, StringComparison.Ordinal);
		}
		return text;
	}
}
