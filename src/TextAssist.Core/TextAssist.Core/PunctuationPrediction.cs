namespace TextAssist.Core;

public sealed record PunctuationPrediction(int Start, int Length, PunctuationMark Mark, double Confidence);
