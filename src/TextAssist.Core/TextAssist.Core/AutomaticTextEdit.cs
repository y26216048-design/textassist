using System.Linq;

namespace TextAssist.Core;

public sealed record AutomaticTextEdit(int Prefix, string Before, string After, int Suffix)
{
	public static AutomaticTextEdit? Plan(string source, string corrected)
	{
		if (source == corrected || source.Length > 512 || corrected.Length > 768)
		{
			return null;
		}
		int i;
		for (i = 0; i < source.Length && i < corrected.Length && source[i] == corrected[i]; i++)
		{
		}
		if (i > 0 && char.IsHighSurrogate(source[i - 1]))
		{
			i--;
		}
		int j;
		for (j = 0; j < source.Length - i && j < corrected.Length - i; j++)
		{
			int num = j + 1;
			char c = source[source.Length - num];
			num = j + 1;
			if (c != corrected[corrected.Length - num])
			{
				break;
			}
		}
		if (j > 0 && char.IsLowSurrogate(source[source.Length - j]))
		{
			j--;
		}
		if (corrected.Length - i - j == 0)
		{
			if (i > 0)
			{
				i--;
				if (i > 0 && char.IsLowSurrogate(source[i]))
				{
					i--;
				}
			}
			else if (j > 0)
			{
				j--;
				if (j > 0 && char.IsHighSurrogate(source[source.Length - j - 1]))
				{
					j--;
				}
			}
		}
		string text = source.Substring(i, source.Length - i - j);
		string text2 = corrected.Substring(i, corrected.Length - i - j);
		if (text.Any(char.IsControl) || text2.Length == 0 || text2.Any(char.IsControl))
		{
			return null;
		}
		return new AutomaticTextEdit(i, text, text2, j);
	}
}
