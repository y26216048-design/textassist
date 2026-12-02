using System;
using System.Collections.Generic;
using System.Linq;

namespace TextAssist.Core;

public static class MissingSpaceRepair
{
	private static readonly HashSet<string> Starters = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"привет", "здравствуйте", "здравствуй", "спасибо", "пожалуйста", "как", "что", "где", "когда", "почему",
		"зачем", "чем", "кто", "я", "ты", "он", "она", "оно", "мы", "вы",
		"они", "это", "сегодня", "завтра", "вчера", "сейчас", "очень", "уже", "ещё", "еще",
		"мне", "тебе", "ему", "нам", "вам", "всем", "сам", "все", "нужно", "можно",
		"надо", "буду", "будет", "хочу", "думаю", "знаю", "потому", "день", "hello", "hi",
		"thank", "thanks", "how", "what", "where", "when", "why", "i", "you", "we",
		"they", "it", "this", "please"
	};

	private static readonly HashSet<string> NegativeVerbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"могу", "можем", "может", "могут", "хочу", "хочешь", "знаю", "знаешь", "знает", "буду",
		"будем", "будут", "успел", "успею", "понимаю"
	};

	private static readonly HashSet<string> SingleWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "я", "в", "с", "к", "у", "о", "a", "i" };

	public static bool HasCommonStart(string source)
	{
		if (!Starters.Any((string x) => source.Length > x.Length + 1 && source.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
		{
			if (source.Length > 4)
			{
				return source.StartsWith("не", StringComparison.OrdinalIgnoreCase);
			}
			return false;
		}
		return true;
	}

	public static string? FindUnique(string source, Func<string, bool> dictionary, bool finalWord = false)
	{
		int length = source.Length;
		if (length < 4 || length > 32 || !source.All(char.IsLetter) || (!source.All(char.IsLower) && (!char.IsUpper(source[0]) || !source.Substring(1).All(char.IsLower))))
		{
			return null;
		}
		string text = source.ToLowerInvariant();
		Dictionary<string, bool> known = new Dictionary<string, bool>(StringComparer.Ordinal);
		bool exhausted = false;
		if (Word(text))
		{
			return null;
		}
		List<string[]> list = new List<string[]>();
		for (int i = 1; i < text.Length; i++)
		{
			if (Word(text.Substring(0, i)) && Word(text.Substring(i)))
			{
				list.Add(new string[2]
				{
					source.Substring(0, i),
					source.Substring(i)
				});
				if (list.Count > 1)
				{
					return null;
				}
			}
		}
		if (list.Count == 1)
		{
			if (exhausted || !Allowed(source, list[0], finalWord))
			{
				return null;
			}
			return string.Join(' ', list[0]);
		}
		for (int j = 1; j < text.Length - 1; j++)
		{
			if (!Word(text.Substring(0, j)))
			{
				continue;
			}
			for (int k = j + 1; k < text.Length; k++)
			{
				length = j;
				if (Word(text.Substring(length, k - length)) && Word(text.Substring(k)))
				{
					string[] array = new string[3]
					{
						source.Substring(0, j),
						null,
						null
					};
					length = j;
					array[1] = source.Substring(length, k - length);
					array[2] = source.Substring(k);
					list.Add(array);
					if (list.Count > 1)
					{
						return null;
					}
				}
			}
		}
		if (list.Count != 1 || exhausted || !Allowed(source, list[0], finalWord))
		{
			return null;
		}
		return string.Join(' ', list[0]);
		bool Word(string word)
		{
			if (word.Length == 1 && !SingleWords.Contains(word))
			{
				return false;
			}
			if (known.TryGetValue(word, out var value))
			{
				return value;
			}
			if (known.Count >= 256)
			{
				exhausted = true;
				return false;
			}
			value = dictionary(word);
			known[word] = value;
			return value;
		}
	}

	private static bool Allowed(string source, string[] words, bool finalWord)
	{
		string text = words[0].ToLowerInvariant();
		if (finalWord && !Starters.Contains(text) && (!(text == "не") || words.Length != 2 || !NegativeVerbs.Contains(words[1])))
		{
			return false;
		}
		if (char.IsUpper(source[0]))
		{
			if (!Starters.Contains(text))
			{
				return false;
			}
			if (text == "я")
			{
				if (words.Length == 3)
				{
					return new string[6] { "тебя", "вас", "это", "сейчас", "завтра", "сегодня" }.Contains(words[1], StringComparer.OrdinalIgnoreCase);
				}
				return false;
			}
			if (text == "i")
			{
				if (words.Length >= 2)
				{
					return new string[7] { "am", "was", "will", "can", "have", "want", "think" }.Contains(words[1], StringComparer.OrdinalIgnoreCase);
				}
				return false;
			}
		}
		return true;
	}
}
