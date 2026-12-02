using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TextAssist.Core;

public static class AutomaticEditPolicy
{
	public static bool Allows(string source, string replacement, string issue)
	{
		IEnumerable<string> first = from m in Regex.Matches(source, "[\\p{L}\\p{N}]+")
			select m.Value;
		IEnumerable<string> second = from m in Regex.Matches(replacement, "[\\p{L}\\p{N}]+")
			select m.Value;
		if (first.SequenceEqual(second, StringComparer.OrdinalIgnoreCase))
		{
			return true;
		}
		if (issue == "misspelling" && source.Length >= 3 && replacement.Length >= 3)
		{
			return TypoHeuristics.IsSupportedRepair(source, replacement);
		}
		return false;
	}
}
