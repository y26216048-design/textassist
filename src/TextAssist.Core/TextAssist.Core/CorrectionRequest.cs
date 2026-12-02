namespace TextAssist.Core;

public sealed record CorrectionRequest(string Text, CorrectionMode Mode, TextLanguage Language, bool Conservative = false, bool IncompleteWord = false, bool SentenceStart = true);
