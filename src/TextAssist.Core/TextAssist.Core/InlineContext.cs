namespace TextAssist.Core;

public sealed record InlineContext(string Text, long Revision, TextLanguage Language, CorrectionMode Mode = CorrectionMode.Punctuation, bool SentenceStart = true);
