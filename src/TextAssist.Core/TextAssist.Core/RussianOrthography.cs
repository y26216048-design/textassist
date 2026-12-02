using System.Text.RegularExpressions;

namespace TextAssist.Core;

public static class RussianOrthography
{
	public static string CorrectContextualTypos(string text)
	{
		if (!text.Contains("занимашь", System.StringComparison.OrdinalIgnoreCase)) return text;
		var (masked, tokens) = ProtectedText.Mask(text);
		masked = Regex.Replace(masked, @"\b(чем(?:[ \t]+ты)?[ \t]+)(занимашь)(?=[ \t]*(?:[.!?…]|$))",
			match => match.Groups[1].Value + (char.IsUpper(match.Groups[2].Value[0]) ? "Занимаешься" : "занимаешься"),
			RegexOptions.IgnoreCase);
		return ProtectedText.Restore(masked, tokens);
	}

	public static string Apply(string text)
	{
		text = Regex.Replace(text, "\\bпо[ \\t]+(русски|английски|немецки|французски|испански|итальянски|китайски|японски|турецки|человечески|дружески)\\b", (Match m) => m.Value.Substring(0, 2) + "-" + m.Groups[1].Value, RegexOptions.IgnoreCase);
		text = Regex.Replace(text, "\\b(кто|кого|кому|кем|что|чего|чему|чем|где|куда|откуда|когда|как|почему|зачем|какой|какая|какое|какие|сколько)[ \\t]+(нибудь|либо)\\b", "$1-$2", RegexOptions.IgnoreCase);
		text = Regex.Replace(text, "\\bкое[ \\t]+(кто|что|как|где|куда|когда|какой|какая|какое|какие)\\b", (Match m) => m.Value.Substring(0, 3) + "-" + m.Groups[1].Value, RegexOptions.IgnoreCase);
		return text;
	}
}
