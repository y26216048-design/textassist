using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TextAssist.Core;

public sealed class InlineCorrectionService(ITextCorrectionService? engine = null) : IInlineSuggestionSource
{
	private readonly ITextCorrectionService _rules = engine ?? new LocalCorrectionService();

	public async Task<InlineSuggestion?> SuggestAsync(InlineContext context, CancellationToken cancellationToken)
	{
		int length = context.Text.Length;
		if (length >= 2 && length <= 512)
		{
			string text = context.Text;
			if (!char.IsWhiteSpace(text[text.Length - 1]))
			{
				string text2 = context.Text;
				if (!char.IsLetter(text2[text2.Length - 1]))
				{
					string text3 = context.Text;
					if (!".,;:!?…".Contains(text3[text3.Length - 1]))
					{
						goto IL_0096;
					}
				}
			}
			CorrectionMode mode = ((context.Mode == CorrectionMode.Improve) ? CorrectionMode.Punctuation : context.Mode);
			ITextCorrectionService rules = _rules;
			string text4 = context.Text;
			TextLanguage language = context.Language;
			string text5 = context.Text;
			CorrectionResult correctionResult = await rules.CorrectAsync(new CorrectionRequest(text4, mode, language, Conservative: true, char.IsLetter(text5[text5.Length - 1]), context.SentenceStart), cancellationToken);
			string text6 = context.Text;
			char c = text6[text6.Length - 1];
			if ((c == '\n' || c == '\r') && mode != CorrectionMode.ErrorsOnly)
			{
				(string, Dictionary<string, string>) tuple = ProtectedText.Mask(correctionResult.Text);
				correctionResult = correctionResult with
				{
					Text = ProtectedText.Restore(SentenceFinisher.Complete(tuple.Item1, context.Language, context.SentenceStart), tuple.Item2)
				};
			}
			if (correctionResult.Text == context.Text)
			{
				return null;
			}
			return new InlineSuggestion(context.Text, correctionResult.Text, context.Revision);
		}
		goto IL_0096;
		IL_0096:
		return null;
	}
}
