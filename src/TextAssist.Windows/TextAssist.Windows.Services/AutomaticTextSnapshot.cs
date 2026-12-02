using System.Windows.Automation.Text;

namespace TextAssist.Windows.Services;

public sealed record AutomaticTextSnapshot(nint Window, int ProcessId, int[] RuntimeId, string Text, bool SentenceStart, TextPatternRange Range, TextPatternRange Caret);
