using System;
using System.Collections.Generic;
using System.Linq;

namespace TextAssist.Core;

public static class RussianVerbSpelling
{
	public static bool IsMalformedEnding(string word)
	{
		if (word.Length < 4 || !word.All((char c) =>
		{
			switch (c)
			{
			case 'Ё':
			case 'А':
			case 'Б':
			case 'В':
			case 'Г':
			case 'Д':
			case 'Е':
			case 'Ж':
			case 'З':
			case 'И':
			case 'Й':
			case 'К':
			case 'Л':
			case 'М':
			case 'Н':
			case 'О':
			case 'П':
			case 'Р':
			case 'С':
			case 'Т':
			case 'У':
			case 'Ф':
			case 'Х':
			case 'Ц':
			case 'Ч':
			case 'Ш':
			case 'Щ':
			case 'Ъ':
			case 'Ы':
			case 'Ь':
			case 'Э':
			case 'Ю':
			case 'Я':
			case 'а':
			case 'б':
			case 'в':
			case 'г':
			case 'д':
			case 'е':
			case 'ж':
			case 'з':
			case 'и':
			case 'й':
			case 'к':
			case 'л':
			case 'м':
			case 'н':
			case 'о':
			case 'п':
			case 'р':
			case 'с':
			case 'т':
			case 'у':
			case 'ф':
			case 'х':
			case 'ц':
			case 'ч':
			case 'ш':
			case 'щ':
			case 'ъ':
			case 'ы':
			case 'ь':
			case 'э':
			case 'ю':
			case 'я':
			case 'ё':
				return true;
			default:
				return false;
			}
		}))
		{
			return false;
		}
		string value = word.ToLowerInvariant();
		if ((value.Length < 6 || !value.EndsWith("лься", StringComparison.Ordinal)) && !value.EndsWith("шся", StringComparison.Ordinal))
		{
			return new string[6] { "еш", "иш", "ёш", "ещ", "ищ", "ёщ" }.Any((string x) => value.EndsWith(x, StringComparison.Ordinal));
		}
		return true;
	}

	public static IEnumerable<string> Candidates(string source)
	{
		if (!IsMalformedEnding(source))
		{
			yield break;
		}
		string text = source.ToLowerInvariant();
		if (text.EndsWith("лься", StringComparison.Ordinal))
		{
			yield return text.Remove(text.Length - 3, 1);
			yield break;
		}
		string[] array = new string[10] { "ешся", "ишся", "ёшся", "шся", "еш", "иш", "ёш", "ещ", "ищ", "ёщ" };
		foreach (string text2 in array)
		{
			if (!text.EndsWith(text2, StringComparison.Ordinal))
			{
				continue;
			}
			string text3 = text;
			int length = text2.Length;
			string stem = text3.Substring(0, text3.Length - length);
			if (stem.Length < 2)
			{
				break;
			}
			string[] array2 = ((!text2.EndsWith("ся", StringComparison.Ordinal)) ? new string[3] { "ешь", "ишь", "ёшь" } : new string[3] { "ешься", "ишься", "ёшься" });
			foreach (string ending in array2)
			{
				yield return stem + ending;
				for (int k = 1; k < stem.Length; k++)
				{
					char[] array3 = new char[2] { 'ъ', 'ь' };
					foreach (char c in array3)
					{
						if ("еёюя".Contains(stem[k]) && !"аеёиоуыэюяьъ".Contains(stem[k - 1]))
						{
							yield return stem.Insert(k, c.ToString()) + ending;
						}
					}
				}
			}
			break;
		}
	}

	public static bool IsReliableCandidate(string source, string target)
	{
		if (!IsMalformedEnding(source))
		{
			return false;
		}
		string word = source.ToLowerInvariant();
		string text = target.ToLowerInvariant();
		if (word.EndsWith("лься", StringComparison.Ordinal))
		{
			return text == word.Remove(word.Length - 3, 1);
		}
		string[] array = new string[6] { "ешься", "ишься", "ёшься", "ешь", "ишь", "ёшь" };
		foreach (string text2 in array)
		{
			if (!text.EndsWith(text2, StringComparison.Ordinal))
			{
				continue;
			}
			string text3 = text;
			int length = text2.Length;
			string stem = text3.Substring(0, text3.Length - length);
			if (stem.Length < 2)
			{
				continue;
			}
			string text4 = ((!text2.EndsWith("ся", StringComparison.Ordinal)) ? new string[6] { "еш", "иш", "ёш", "ещ", "ищ", "ёщ" } : new string[4] { "шся", "ешся", "ишся", "ёшся" }).FirstOrDefault((string suffix) =>
			{
				if (word.EndsWith(suffix, StringComparison.Ordinal))
				{
					string text5 = word;
					int length2 = suffix.Length;
					return SameStem(text5.Substring(0, text5.Length - length2), stem);
				}
				return false;
			});
			if (text4 == null)
			{
				continue;
			}
			if (text2.EndsWith("ся", StringComparison.Ordinal))
			{
				switch (text4)
				{
				case "шся":
				case "ешся":
				case "ишся":
				case "ёшся":
					return true;
				default:
					return false;
				}
			}
			switch (text4)
			{
			case "еш":
			case "иш":
			case "ёш":
			case "ещ":
			case "ищ":
			case "ёщ":
				return true;
			default:
				return false;
			}
		}
		return false;
	}

	private static bool SameStem(string source, string target)
	{
		if (!(source == target))
		{
			if (target.Length == source.Length + 1)
			{
				return Enumerable.Range(0, target.Length).Any((int i) =>
				{
					char c = target[i];
					return (c == 'ъ' || c == 'ь') && target.Remove(i, 1) == source;
				});
			}
			return false;
		}
		return true;
	}
}
