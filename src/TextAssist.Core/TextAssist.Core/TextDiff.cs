namespace TextAssist.Core;

public static class TextDiff
{
	public static (DiffPart[] Before, DiffPart[] After) Compare(string before, string after)
	{
		int i;
		for (i = 0; i < before.Length && i < after.Length && before[i] == after[i]; i++)
		{
		}
		int j;
		for (j = 0; j < before.Length - i && j < after.Length - i; j++)
		{
			int num = j + 1;
			char c = before[before.Length - num];
			num = j + 1;
			if (c != after[after.Length - num])
			{
				break;
			}
		}
		return (Before: Parts(before, i, j), After: Parts(after, i, j));
	}

	private static DiffPart[] Parts(string text, int prefix, int suffix)
	{
		return new DiffPart[3]
		{
			new DiffPart(text.Substring(0, prefix), Changed: false),
			new DiffPart(text.Substring(prefix, text.Length - prefix - suffix), Changed: true),
			new DiffPart(text.Substring(text.Length - suffix), Changed: false)
		};
	}
}
