using System.Text.RegularExpressions;

namespace TextAssist.Core;

public sealed record CorrectionPreview(string Before, string After)
{
	public static CorrectionPreview Create(string before, string after)
	{
		int i;
		for (i = 0; i < before.Length && i < after.Length && before[i] == after[i]; i++)
		{
		}
		int j;
		int num;
		for (j = 0; j < before.Length - i && j < after.Length - i; j++)
		{
			num = j + 1;
			char c = before[before.Length - num];
			num = j + 1;
			if (c != after[after.Length - num])
			{
				break;
			}
		}
		int num2 = i;
		while (num2 > 0 && char.IsLetterOrDigit(before[num2 - 1]))
		{
			num2--;
		}
		int k = before.Length - j;
		int l = after.Length - j;
		for (; k < before.Length && char.IsLetterOrDigit(before[k]); k++)
		{
		}
		for (; l < after.Length && char.IsLetterOrDigit(after[l]); l++)
		{
		}
		num = num2;
		string before2 = Compact(before.Substring(num, k - num));
		num = num2;
		return new CorrectionPreview(before2, Compact(after.Substring(num, l - num)));
	}

	private static string Compact(string text)
	{
		text = Regex.Replace(text, "\\s+", " ").Trim();
		if (text.Length <= 42)
		{
			return text;
		}
		int num = text.Length - 41;
		if (char.IsLowSurrogate(text[num]))
		{
			num++;
		}
		int num2 = text.IndexOf(' ', num);
		if (num2 >= 0 && num2 - num < 16)
		{
			num = num2 + 1;
		}
		return "…" + text.Substring(num);
	}
}
