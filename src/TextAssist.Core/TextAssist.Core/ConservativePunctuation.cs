using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TextAssist.Core;

public static class ConservativePunctuation
{
	public static PunctuationToken[] Tokens(string text)
	{
		return (from x in Regex.Matches(ProtectedText.MaskForOffsets(text), "[\\p{L}\\p{N}][\\p{L}\\p{M}\\p{N}]*")
			select new PunctuationToken(x.Index, x.Length, x.Value)).ToArray();
	}

	public static string Apply(CorrectionRequest request, IReadOnlyList<PunctuationPrediction> predictions)
	{
		if (request.Mode == CorrectionMode.ErrorsOnly || request.Text.IndexOfAny(new char[3] { '=', '{', '}' }) >= 0)
		{
			return request.Text;
		}
		PunctuationToken[] array = Tokens(request.Text);
		if (array.Length != predictions.Count)
		{
			return request.Text;
		}
		for (int i = 0; i < array.Length; i++)
		{
			if (array[i].Start != predictions[i].Start || array[i].Length != predictions[i].Length)
			{
				return request.Text;
			}
		}
		List<(int, int, string)> list = new List<(int, int, string)>();
		bool flag = request.Text.TrimEnd(' ', '\t').EndsWith('\r') || request.Text.TrimEnd(' ', '\t').EndsWith('\n');
		for (int j = 0; j < array.Length; j++)
		{
			PunctuationPrediction punctuationPrediction = predictions[j];
			double num;
			switch (punctuationPrediction.Mark)
			{
			case PunctuationMark.Comma:
				num = 0.8;
				break;
			case PunctuationMark.Question:
				num = 0.88;
				break;
			case PunctuationMark.Period:
				num = 0.93;
				break;
			case PunctuationMark.Colon:
			case PunctuationMark.Semicolon:
				num = 0.94;
				break;
			default:
				num = 2.0;
				break;
			}
			double num2 = num;
			if (!double.IsFinite(punctuationPrediction.Confidence) || punctuationPrediction.Confidence < num2)
			{
				continue;
			}
			int num3 = array[j].Start + array[j].Length;
			bool flag2 = j == array.Length - 1;
			if ((flag2 && request.Conservative && !flag) || (!flag2 && request.Conservative && !flag && j > array.Length - 3))
			{
				continue;
			}
			int num4 = (flag2 ? request.Text.Length : array[j + 1].Start);
			string text = request.Text;
			int num5 = num3;
			string text2 = text.Substring(num5, num4 - num5);
			if (text2.Any((char c) => !char.IsWhiteSpace(c)) || (!flag2 && text2.IndexOfAny(new char[2] { '\r', '\n' }) >= 0))
			{
				continue;
			}
			string text3 = punctuationPrediction.Mark switch
			{
				PunctuationMark.Comma => ",",
				PunctuationMark.Period => ".",
				PunctuationMark.Question => "?",
				PunctuationMark.Colon => ":",
				PunctuationMark.Semicolon => ";",
				_ => "",
			};
			if (text3.Length == 0)
			{
				continue;
			}
			list.Add((num3, 0, text3));
			if (!flag2)
			{
				PunctuationMark mark = punctuationPrediction.Mark;
				if ((mark == PunctuationMark.Period || mark == PunctuationMark.Question) && char.IsLower(request.Text[array[j + 1].Start]))
				{
					list.Add((array[j + 1].Start, 1, char.ToUpperInvariant(request.Text[array[j + 1].Start]).ToString()));
				}
			}
		}
		return TextCorrectionService.ApplyReplacements(request.Text, list);
	}
}
