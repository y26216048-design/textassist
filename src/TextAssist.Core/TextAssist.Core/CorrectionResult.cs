namespace TextAssist.Core;

public sealed record CorrectionResult(string Text, string Engine, string Notice = "", string? Suggestion = null, bool IsComplete = true);
