using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TextAssist.Core;

public static class InputPolicy
{
	public const int MaxCharacters = 8000;

	public static bool IsExcluded(string process, IEnumerable<string> exclusions)
	{
		return exclusions.Any((string x) => string.Equals(Path.GetFileNameWithoutExtension(x.Trim()), Path.GetFileNameWithoutExtension(process), StringComparison.OrdinalIgnoreCase));
	}

	public static void Validate(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException("Сначала выделите текст в редакторе.");
		}
		if (text.Length > 8000)
		{
			throw new InvalidOperationException($"Выделите не более {8000} символов.");
		}
		if (text.Contains('\0'))
		{
			throw new InvalidOperationException("Выделение содержит недопустимые символы.");
		}
	}

	public static Uri ValidateEndpoint(string endpoint)
	{
		if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri result) || !string.IsNullOrEmpty(result.UserInfo) || (result.Scheme != "https" && (!(result.Scheme == "http") || !result.IsLoopback)))
		{
			throw new InvalidOperationException("Адрес сервиса должен использовать HTTPS либо HTTP на localhost.");
		}
		return result;
	}
}
