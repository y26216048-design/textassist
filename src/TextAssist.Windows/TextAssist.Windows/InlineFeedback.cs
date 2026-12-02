namespace TextAssist.Windows;

public sealed record InlineFeedback(nint Editor, nint Focus, string Text, int X, int Y, bool Applied, string Original = "");
