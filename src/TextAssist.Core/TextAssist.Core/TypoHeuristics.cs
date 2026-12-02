using System;
using System.Collections.Generic;
using System.Linq;

namespace TextAssist.Core;

public static class TypoHeuristics
{
	public static bool HasRepeatedLetter(string word)
	{
		if (word.Length >= 4)
		{
			return Enumerable.Range(1, word.Length - 1).Any((int i) => char.ToLowerInvariant(word[i]) == char.ToLowerInvariant(word[i - 1]));
		}
		return false;
	}

	public static bool IsRepeatedLetterDeletion(string source, string target)
	{
		if (source.Length != target.Length + 1)
		{
			return false;
		}
		string text = source.ToLowerInvariant();
		string text2 = target.ToLowerInvariant();
		for (int i = 1; i < text.Length; i++)
		{
			if (text[i] == text[i - 1] && text.Remove(i, 1) == text2)
			{
				return true;
			}
		}
		return false;
	}

	public static string? Choose(string source, IEnumerable<string?> candidates)
	{
		if (source.Length < 3 || !source.All(char.IsLetter))
		{
			return null;
		}
		string word = source.ToLowerInvariant();
		string[] source2 = (from x in candidates
			where !string.IsNullOrWhiteSpace(x) && x.All(char.IsLetter)
			select (x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		string[] array = source2.Where((string x) => RussianVerbSpelling.IsReliableCandidate(word, x)).ToArray();
		if (array.Length == 1)
		{
			return array[0];
		}
		if (array.Length > 1)
		{
			int distance = array.Min((string x) => EditDistance(word, x.ToLowerInvariant()));
			string[] array2 = array.Where((string x) => distance <= 2 && EditDistance(word, x.ToLowerInvariant()) == distance).ToArray();
			if (array2.Length == 1)
			{
				return array2[0];
			}
			return null;
		}
		string[] array3 = source2.Where((string x) => SingleTypo(word, x.ToLowerInvariant())).ToArray();
		if (array3.Length == 1)
		{
			return array3[0];
		}
		string[] array4 = array3.Where((string candidate) => IsRepeatedLetterDeletion(word, candidate)).ToArray();
		if (array4.Length == 1)
		{
			return array4[0];
		}
		if (array3.Length != 0 || word.Length < 7)
		{
			return null;
		}
		string[] array5 = source2.Where((string x) => EditDistance(word, x.ToLowerInvariant()) == 2).ToArray();
		if (array5.Length != 1)
		{
			return null;
		}
		return array5[0];
	}

	public static bool IsSupportedRepair(string source, string target)
	{
		if (source.All(char.IsLetter) && target.All(char.IsLetter))
		{
			if (!RussianVerbSpelling.IsReliableCandidate(source, target))
			{
				return EditDistance(source.ToLowerInvariant(), target.ToLowerInvariant()) <= ((source.Length < 7) ? 1 : 2);
			}
			return true;
		}
		return false;
	}

	public static bool CanApplyAtPause(string source, string target)
	{
		if (!RussianVerbSpelling.IsReliableCandidate(source, target))
		{
			if (IsSupportedRepair(source, target) && !target.StartsWith(source, StringComparison.OrdinalIgnoreCase))
			{
				if (source.StartsWith(target, StringComparison.OrdinalIgnoreCase))
				{
					return IsRepeatedLetterDeletion(source, target);
				}
				return true;
			}
			return false;
		}
		return true;
	}

	public static bool HasCompletion(string source, IEnumerable<string?> candidates)
	{
		return candidates.Any((string x) => x != null && x.Length > source.Length && x.All(char.IsLetter) && x.StartsWith(source, StringComparison.OrdinalIgnoreCase));
	}

	public static int EditDistance(string source, string target)
	{
		if (source.Length > 40 || target.Length > 40 || Math.Abs(source.Length - target.Length) > 2)
		{
			return 3;
		}
		int[,] array = new int[source.Length + 1, target.Length + 1];
		for (int i = 0; i <= source.Length; i++)
		{
			array[i, 0] = i;
		}
		for (int j = 0; j <= target.Length; j++)
		{
			array[0, j] = j;
		}
		for (int k = 1; k <= source.Length; k++)
		{
			for (int l = 1; l <= target.Length; l++)
			{
				array[k, l] = Math.Min(Math.Min(array[k - 1, l] + 1, array[k, l - 1] + 1), array[k - 1, l - 1] + ((source[k - 1] != target[l - 1]) ? 1 : 0));
				if (k > 1 && l > 1 && source[k - 1] == target[l - 2] && source[k - 2] == target[l - 1])
				{
					array[k, l] = Math.Min(array[k, l], array[k - 2, l - 2] + 1);
				}
			}
		}
		return Math.Min(3, array[source.Length, target.Length]);
	}

	public static bool SingleTypo(string source, string target)
	{
		int i;
		for (i = 0; i < source.Length && i < target.Length && source[i] == target[i]; i++)
		{
		}
		if (i == source.Length || i == target.Length)
		{
			return Math.Abs(source.Length - target.Length) <= 1;
		}
		if (source.Length == target.Length)
		{
			if (!(source.Substring(i + 1) == target.Substring(i + 1)))
			{
				if (i + 1 < source.Length && source[i] == target[i + 1] && source[i + 1] == target[i])
				{
					return source.Substring(i + 2) == target.Substring(i + 2);
				}
				return false;
			}
			return true;
		}
		if (source.Length != target.Length + 1)
		{
			if (target.Length == source.Length + 1)
			{
				return source.Substring(i) == target.Substring(i + 1);
			}
			return false;
		}
		return source.Substring(i + 1) == target.Substring(i);
	}
}
