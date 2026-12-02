using System.Text.RegularExpressions;

namespace TextAssist.Core;

public static class SentenceFinisher
{
	public static string Complete(string text, TextLanguage language, bool capitalize = true)
	{
		return Regex.Replace(text, "[^\\r\\n]+", (Match match) =>
		{
			string value = match.Value;
			string text2 = value.TrimEnd(' ', '\t');
			string text3 = value.Substring(text2.Length);
			int num = text2.Length - text2.TrimStart(' ', '\t').Length;
			if (num >= text2.Length)
			{
				return value;
			}
			if (capitalize && char.IsLetter(text2[num]))
			{
				text2 = text2.Substring(0, num) + char.ToUpperInvariant(text2[num]) + text2.Substring(num + 1);
			}
			string text4 = text2;
			char c = text4[text4.Length - 1];
			bool flag;
			switch (c)
			{
			case '!':
			case '-':
			case '.':
			case ':':
			case ';':
			case '?':
			case '—':
			case '…':
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag || text2.Contains('=') || text2.Contains('{') || text2.Contains('}'))
			{
				return text2 + text3;
			}
			flag = !char.IsLetterOrDigit(c);
			if (flag)
			{
				bool flag2;
				switch (c)
				{
				case '"':
				case ')':
				case ']':
				case '»':
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = !flag2;
			}
			if (flag)
			{
				return text2 + text3;
			}
			TextLanguage textLanguage = ((language == TextLanguage.Auto) ? LocalCorrectionService.Detect(text2) : language);
			MatchCollection matchCollection = Regex.Matches(text2, "[.!?…][ \\t]+");
			string text5;
			if (matchCollection.Count != 0)
			{
				text5 = text2.Substring(matchCollection[matchCollection.Count - 1].Index + matchCollection[matchCollection.Count - 1].Length);
			}
			else
			{
				text5 = text2;
			}
			string text6 = text5;
			bool flag3 = textLanguage == TextLanguage.Russian && Regex.IsMatch(text6.TrimStart(), "^(как дела\\b|чем (ты )?занимаешься\\b|где ты\\b|как тебя зовут\\b|который час\\b|почему\\b|зачем\\b|сколько\\b|куда\\b|откуда\\b)", RegexOptions.IgnoreCase);
			return text2 + (flag3 ? "?" : ".") + text3;
		});
	}
}
