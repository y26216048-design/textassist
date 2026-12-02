using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TextAssist.Core;

public sealed class LocalCorrectionService : ITextCorrectionService
{
	private static readonly Dictionary<string, string> Russian = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["превет"] = "привет",
		["приветт"] = "привет",
		["пожалуста"] = "пожалуйста",
		["спосибо"] = "спасибо",
		["сказат"] = "сказать",
		["извените"] = "извините",
		["извеняюсь"] = "извиняюсь",
		["севодня"] = "сегодня",
		["завтро"] = "завтра",
		["вообщем"] = "в общем",
		["будующее"] = "будущее",
		["учавствовать"] = "участвовать",
		["прийдёт"] = "придёт",
		["прийдет"] = "придет",
		["прийду"] = "приду",
		["занимаешся"] = "занимаешься",
		["занимаишся"] = "занимаешься",
		["занимашся"] = "занимаешься",
		["зонимаешся"] = "занимаешься",
		["зонимаешься"] = "занимаешься"
	};

	private static readonly Dictionary<string, string> English = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["teh"] = "the",
		["recieve"] = "receive",
		["definately"] = "definitely",
		["seperate"] = "separate",
		["tomorow"] = "tomorrow",
		["becuase"] = "because",
		["grammer"] = "grammar",
		["adress"] = "address",
		["wierd"] = "weird"
	};

	public Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		InputPolicy.Validate(request.Text);
		TextLanguage textLanguage = ((request.Language == TextLanguage.Auto) ? Detect(request.Text) : request.Language);
		Dictionary<string, string> words = ((textLanguage == TextLanguage.Russian) ? Russian : English);
		(string, Dictionary<string, string>) tuple = ProtectedText.Mask(request.Text);
		string input = Regex.Replace(tuple.Item1, "\\b[\\p{L}]+\\b", (Match m) =>
		{
			var dictionary = request.Language == TextLanguage.Auto
				? (m.Value.Any(c => c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё') ? Russian : English)
				: words;
			return dictionary.TryGetValue(m.Value, out var value) ? MatchCase(m.Value, value) : m.Value;
		});
		string pattern = (request.Conservative ? "\\b(и|в|на|для|что|the|a|an|is|are|to|of|in)([ \\t]+)\\1\\b" : "\\b([\\p{L}]+)([ \\t]+)\\1\\b");
		input = Regex.Replace(input, pattern, "$1", RegexOptions.IgnoreCase);
		if (textLanguage == TextLanguage.Russian || (request.Language == TextLanguage.Auto && Regex.IsMatch(input, "[а-яёА-ЯЁ]")))
		{
			input = RussianOrthography.CorrectContextualTypos(input);
			input = RussianOrthography.Apply(input);
			input = Regex.Replace(input, "\\b(он|она|оно) хочут\\b", "$1 хочет", RegexOptions.IgnoreCase);
			input = Regex.Replace(input, "\\bмы хочет\\b", "мы хотим", RegexOptions.IgnoreCase);
			input = Regex.Replace(input, "\\bвы хочет\\b", "вы хотите", RegexOptions.IgnoreCase);
			input = Regex.Replace(input, "\\bони хочет\\b", "они хотят", RegexOptions.IgnoreCase);
			input = Regex.Replace(input, "\\bесли получиться\\b", (Match m) => MatchCase(m.Value, "если получится"), RegexOptions.IgnoreCase);
			input = Regex.Replace(input, "\\b(мне|тебе|ему|ей|нам|вам|им)([ \\t]+(?:не[ \\t]+)?)нравиться\\b", "$1$2нравится", RegexOptions.IgnoreCase);
		}
		if (textLanguage == TextLanguage.English || (request.Language == TextLanguage.Auto && Regex.IsMatch(input, "[a-zA-Z]")))
		{
			input = Regex.Replace(input, "\\b([Aa]) (apple|orange|egg|idea|answer|error|example|issue|umbrella|hour|honor|image|animal|elephant|office|article)\\b", "$1n $2");
			input = Regex.Replace(input, "\\bi\\b", "I");
		}
		if (request.Mode != CorrectionMode.ErrorsOnly)
		{
			input = Regex.Replace(input, "[ \\t]+([,.;:!?])", "$1");
			input = Regex.Replace(input, "([,;:!?…])(?=\\p{L})", "$1 ");
			input = Regex.Replace(input, "(?<=\\p{L}{2})\\.(?=\\p{Lu}\\p{Ll})", ". ");
			if (textLanguage == TextLanguage.Russian)
			{
				input = Regex.Replace(input, "\\b(думаю|знаю|считаю|вижу|сказал|сказала|понял|понимаю) +(что|чтобы)\\b", "$1, $2", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "(?<=[\\p{L}\\p{N}]) +(если|но|потому что)\\b", ", $1", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "(?<=[\\p{L}]) +наверное +(?=[\\p{L}])", ", наверное, ", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "\\bпривет +как дела\\b", "Привет, как дела", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "\\bкак дела +(?=я\\b)", "как дела? ", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "\\bкак дела +(?=(?:чем|где|не знаю)\\b)", "как дела? ", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, @"\b(привет)[ \t]+(чем(?:[ \t]+ты)?[ \t]+занимаешься)\b", "$1, $2", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "\\bчем (ты )?занимаешься +(?=(?:где|как|не знаю)\\b)", "чем $1занимаешься? ", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "\\bгде ты +(?=не знаю\\b)", "где ты? ", RegexOptions.IgnoreCase);
				if (!request.IncompleteWord)
					input = Regex.Replace(input, "\\bчем( ты)? занимаешься(?=[ \\t]*$)", "чем$1 занимаешься?", RegexOptions.IgnoreCase);
				else if (request.SentenceStart)
					input = Regex.Replace(input, @"^[ \t]*(?:привет,[ \t]+)?чем(?:[ \t]+ты)?[ \t]+занимаешься(?=[ \t]*$)", "$0?", RegexOptions.IgnoreCase);
				input = Regex.Replace(input, "\\bкак дела[ \\t]*$", "как дела?", RegexOptions.IgnoreCase);
			}
			input = Regex.Replace(input, "(^|[.!?][ \\t]+)([\\p{L}])", (Match m) => (request.SentenceStart || m.Groups[1].Value.Length != 0) ? (m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant()) : m.Value);
			if (!request.Conservative)
			{
				input = SentenceFinisher.Complete(input, textLanguage, request.SentenceStart);
			}
		}
		string text = "Локальные правила: ограниченный словарь и простые конструкции. Для полной проверки грамматики подключите LanguageTool или ИИ в настройках.";
		if (request.Mode == CorrectionMode.Improve)
		{
			text += " Улучшение формулировок доступно с ИИ-движком.";
		}
		return Task.FromResult(new CorrectionResult(ProtectedText.Restore(input, tuple.Item2), "Локальные правила", text));
	}

	public static TextLanguage Detect(string text)
	{
		text = ProtectedText.MaskForOffsets(text);
		if (Regex.Matches(text, "[а-яёА-ЯЁ]").Count <= Regex.Matches(text, "[a-zA-Z]").Count)
		{
			return TextLanguage.English;
		}
		return TextLanguage.Russian;
	}

	private static string MatchCase(string source, string target)
	{
		if (!source.All(char.IsUpper))
		{
			if (!char.IsUpper(source[0]))
			{
				return target;
			}
			return char.ToUpperInvariant(target[0]) + target.Substring(1);
		}
		return target.ToUpperInvariant();
	}
}
