namespace TextAssist.Core;

public sealed record InlineSuggestion(string Original, string Replacement, long Revision);
