using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace TextAssist.Core;

public sealed class RussianFrequencySpelling
{
	public sealed record Candidate(string Word, double Frequency, int Edits, double Score);

	private static readonly Lazy<RussianFrequencySpelling> Instance = new Lazy<RussianFrequencySpelling>(Load);

	private const string Alphabet = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";

	private readonly Dictionary<string, double> _frequency;

	private readonly string[] _sorted;

	private static readonly Dictionary<char, (double X, double Y)> Keys = BuildKeys();

	public static RussianFrequencySpelling Shared => Instance.Value;

	private RussianFrequencySpelling(Dictionary<string, double> frequency)
	{
		_frequency = frequency;
		_sorted = frequency.Keys.Order(StringComparer.Ordinal).ToArray();
	}

	private static RussianFrequencySpelling Load()
	{
		using Stream stream = typeof(RussianFrequencySpelling).Assembly.GetManifestResourceStream("TextAssist.RussianFrequency.json.gz") ?? throw new InvalidOperationException("Не найден частотный словарь.");
		using GZipStream utf8Json = new GZipStream(stream, CompressionMode.Decompress);
		using JsonDocument jsonDocument = JsonDocument.Parse(utf8Json);
		if (jsonDocument.RootElement.GetProperty("format").GetString() != "TextAssist.RussianFrequency" || jsonDocument.RootElement.GetProperty("version").GetInt32() != 1)
		{
			throw new InvalidOperationException("Некорректный частотный словарь.");
		}
		return new RussianFrequencySpelling(jsonDocument.RootElement.GetProperty("words").EnumerateObject().ToDictionary((JsonProperty p) => p.Name, (JsonProperty p) => (double)p.Value.GetInt32() / 100.0, StringComparer.Ordinal));
	}

	public bool IsCommonWord(string word)
	{
		if (_frequency.TryGetValue(word.ToLowerInvariant(), out var value))
		{
			return value >= 3.6;
		}
		return false;
	}

	public bool HasCompletion(string source)
	{
		string value = source.ToLowerInvariant();
		int num = Array.BinarySearch(_sorted, value, StringComparer.Ordinal);
		num = ((num < 0) ? (~num) : (num + 1));
		if (num < _sorted.Length)
		{
			return _sorted[num].StartsWith(value, StringComparison.Ordinal);
		}
		return false;
	}

	public IReadOnlyList<Candidate> Rank(string source, IEnumerable<string?> suggestions)
	{
		string word = source.ToLowerInvariant();
		int length = word.Length;
		if (length < 3 || length > 40 || !word.All("абвгдеёжзийклмнопрстуфхцчшщъыьэюя".Contains))
		{
			return Array.Empty<Candidate>();
		}
		HashSet<string> found = new HashSet<string>(StringComparer.Ordinal);
		foreach (string suggestion in suggestions)
		{
			if (suggestion != null)
			{
				Add(suggestion.ToLowerInvariant());
			}
		}
		for (int i = 0; i <= word.Length; i++)
		{
			string text = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
			for (length = 0; length < text.Length; length++)
			{
				char c = text[length];
				Add(word.Insert(i, c.ToString()));
				if (i < word.Length && c != word[i])
				{
					Add(word.Substring(0, i) + c + word.Substring(i + 1));
				}
			}
			if (i < word.Length)
			{
				Add(word.Remove(i, 1));
			}
			if (i + 1 < word.Length)
			{
				Add(word.Substring(0, i) + word[i + 1] + word[i] + word.Substring(i + 2));
			}
		}
		return (from x in found
			select (Word: x, Edits: TypoHeuristics.EditDistance(word, x)) into x
			where x.Edits <= ((word.Length < 4) ? 1 : 2)
			select new Candidate(x.Word, _frequency[x.Word], x.Edits, _frequency[x.Word] - 1.5 * KeyboardDistance(word, x.Word) - 0.3 * (double)(x.Edits - 1)) into x
			orderby x.Score descending
			select x).ThenBy((Candidate x) => x.Word, StringComparer.Ordinal).Take(16).ToArray();
		void Add(string value)
		{
			if (value != word && _frequency.ContainsKey(value))
			{
				found.Add(value);
			}
		}
	}

	public string? Choose(string source, IEnumerable<string?> suggestions, Func<string, bool> dictionaryAccepts)
	{
		Candidate[] array = (from x in Rank(source, suggestions)
			where dictionaryAccepts(x.Word)
			select x).ToArray();
		if (array.Length == 0)
		{
			return null;
		}
		Candidate candidate = array[0];
		if (candidate.Word.StartsWith(source, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		double num;
		if (source.Length <= 3)
		{
			num = 4.8;
		}
		else
		{
			num = ((candidate.Edits == 2) ? 4.2 : 3.6);
		}
		double num2;
		if (source.Length <= 3)
		{
			num2 = 1.35;
		}
		else
		{
			num2 = ((candidate.Edits == 2) ? 0.85 : 0.8);
		}
		if (candidate.Frequency < num || (array.Length > 1 && candidate.Score - array[1].Score < num2))
		{
			return null;
		}
		if (_frequency.TryGetValue(source.ToLowerInvariant(), out var value) && candidate.Frequency - value < 0.8)
		{
			return null;
		}
		return candidate.Word;
	}

	public static bool CanApplyAtPause(string source, string target)
	{
		if (!target.StartsWith(source, StringComparison.OrdinalIgnoreCase))
		{
			if (source.StartsWith(target, StringComparison.OrdinalIgnoreCase))
			{
				return TypoHeuristics.IsRepeatedLetterDeletion(source, target);
			}
			return true;
		}
		return false;
	}

	private static Dictionary<char, (double, double)> BuildKeys()
	{
		Dictionary<char, (double, double)> dictionary = new Dictionary<char, (double, double)>();
		string[] array = new string[3] { "йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю" };
		for (int i = 0; i < array.Length; i++)
		{
			for (int j = 0; j < array[i].Length; j++)
			{
				dictionary[array[i][j]] = ((double)j + i switch
				{
					1 => 0.25,
					0 => 0.0,
					_ => 0.75,
				}, i);
			}
		}
		dictionary['ё'] = (-1.0, 0.0);
		return dictionary;
	}

	private static double KeyboardDistance(string source, string target)
	{
		double[,] array = new double[source.Length + 1, target.Length + 1];
		for (int i = 1; i <= source.Length; i++)
		{
			array[i, 0] = array[i - 1, 0] + 1.0;
		}
		for (int j = 1; j <= target.Length; j++)
		{
			array[0, j] = array[0, j - 1] + Insert(target[j - 1]);
		}
		for (int k = 1; k <= source.Length; k++)
		{
			for (int l = 1; l <= target.Length; l++)
			{
				array[k, l] = Math.Min(Math.Min(array[k - 1, l] + 1.0, array[k, l - 1] + Insert(target[l - 1])), array[k - 1, l - 1] + Replace(source[k - 1], target[l - 1]));
				if (k > 1 && l > 1 && source[k - 1] == target[l - 2] && source[k - 2] == target[l - 1])
				{
					array[k, l] = Math.Min(array[k, l], array[k - 2, l - 2] + 0.65);
				}
			}
		}
		return array[source.Length, target.Length];
		static double Insert(char c)
		{
			if (c != 'ъ' && c != 'ь')
			{
				return 1.0;
			}
			return 0.35;
		}
		static double Replace(char a, char b)
		{
			if (a == b)
			{
				return 0.0;
			}
			if ((a == 'е' || a == 'ё') && (b == 'е' || b == 'ё'))
			{
				return 0.35;
			}
			(double, double) tuple = Keys[a];
			(double, double) tuple2 = Keys[b];
			if (!(Math.Sqrt(Math.Pow(tuple.Item1 - tuple2.Item1, 2.0) + Math.Pow(tuple.Item2 - tuple2.Item2, 2.0)) <= 1.3))
			{
				return 1.2;
			}
			return 0.55;
		}
	}
}
