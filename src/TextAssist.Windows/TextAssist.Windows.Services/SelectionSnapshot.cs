using System;
using System.Windows.Automation.Text;

namespace TextAssist.Windows.Services;

public sealed record SelectionSnapshot(nint Window, int ProcessId, string ProcessName, int[] RuntimeId, string Text, bool ClipboardFallback, DateTime CreatedUtc, TextPatternRange? Range);
