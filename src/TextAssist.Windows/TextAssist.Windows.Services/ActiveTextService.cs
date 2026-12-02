using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class ActiveTextService(ClipboardService clipboard, Func<AssistantSettings> settings)
{
	private readonly SemaphoreSlim _uiaGate = new SemaphoreSlim(1, 1);

	public string AuthorizationStatus { get; private set; } = "Ожидаем текстовое поле";

	private static bool IsBrowserNavigationField(AutomationElement focus, int processId)
	{
		using var process = Process.GetProcessById(processId);
		if (process.ProcessName is not ("chrome" or "msedge" or "brave" or "browser")) return false;
		return focus.Current.AutomationId is "view_1012" or "addressEditBox" or "urlbar" ||
			focus.Current.ClassName.Contains("Omnibox", StringComparison.OrdinalIgnoreCase);
	}

	private async Task<T> UiaAsync<T>(Func<T> action)
	{
		if (!(await _uiaGate.WaitAsync(0)))
		{
			throw new TextAccessBusyException();
		}
		Task<T> task = Task.Run(() =>
		{
			try
			{
				return action();
			}
			finally
			{
				_uiaGate.Release();
			}
		});
		try
		{
			return await task.WaitAsync(TimeSpan.FromSeconds(3.0));
		}
		catch (TimeoutException)
		{
			throw new InvalidOperationException("Редактор не отвечает на UI Automation. Запрос отменён.");
		}
	}

	private AutomationElement SafeFocus(nint expectedWindow, int? expectedProcess = null, int[]? runtimeId = null)
	{
		if (expectedWindow == IntPtr.Zero || NativeMethods.GetForegroundWindow() != expectedWindow)
		{
			throw new InvalidOperationException("Активное окно изменилось. Выделите текст заново.");
		}
		NativeMethods.GetWindowThreadProcessId(expectedWindow, out var processId);
		if (processId == Environment.ProcessId || (expectedProcess.HasValue && expectedProcess != processId))
		{
			throw new InvalidOperationException("Выберите текст в другом приложении.");
		}
		if (InputPolicy.IsExcluded(Process.GetProcessById((int)processId).ProcessName, settings().ExcludedApps))
		{
			throw new InvalidOperationException("Это приложение находится в списке исключений.");
		}
		AutomationElement automationElement = AutomationElement.FocusedElement ?? throw new InvalidOperationException("Не удалось определить поле ввода.");
		if (automationElement.Current.ProcessId != processId || !automationElement.Current.HasKeyboardFocus || !automationElement.Current.IsEnabled)
		{
			throw new InvalidOperationException("Не удалось подтвердить фокус редактора.");
		}
		if (runtimeId != null && !Enumerable.SequenceEqual(automationElement.GetRuntimeId(), runtimeId))
		{
			throw new InvalidOperationException("Поле ввода изменилось. Выделите текст заново.");
		}
		ControlType controlType = automationElement.Current.ControlType;
		int num;
		if (controlType == ControlType.Custom)
		{
			if (!automationElement.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject) || ((ValuePattern)patternObject).Current.IsReadOnly)
			{
				if (automationElement.TryGetCurrentPattern(TextPattern.Pattern, out var patternObject2))
				{
					object attributeValue = ((TextPattern)patternObject2).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
					num = ((attributeValue is bool && !(bool)attributeValue) ? 1 : 0);
				}
				else
				{
					num = 0;
				}
			}
			else
			{
				num = 1;
			}
		}
		else
		{
			num = 0;
		}
		bool flag = (byte)num != 0;
		if (controlType != ControlType.Edit && controlType != ControlType.Document && !flag)
		{
			throw new InvalidOperationException("Это поле не распознано как текстовый редактор. Чтение заблокировано.");
		}
		AutomationElement automationElement2 = automationElement;
		bool flag2 = false;
		for (int i = 0; i < 32; i++)
		{
			if ((object)automationElement2 == null)
			{
				break;
			}
			object currentPropertyValue = automationElement2.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, ignoreDefaultValue: true);
			if ((currentPropertyValue is bool && (bool)currentPropertyValue) || (i == 0 && (!(currentPropertyValue is bool) || (bool)currentPropertyValue)))
			{
				throw new InvalidOperationException("Парольное или неопределённое поле: обработка запрещена.");
			}
			nint num2 = new IntPtr((uint)automationElement2.Current.NativeWindowHandle);
			if (num2 == expectedWindow)
			{
				flag2 = true;
				break;
			}
			if (num2 != IntPtr.Zero && NativeMethods.IsChild(expectedWindow, num2))
			{
				flag2 = true;
			}
			automationElement2 = TreeWalker.RawViewWalker.GetParent(automationElement2);
		}
		if (!flag2)
		{
			throw new InvalidOperationException("Не удалось подтвердить принадлежность поля активному окну.");
		}
		if (automationElement.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject3) && ((ValuePattern)patternObject3).Current.IsReadOnly)
		{
			throw new InvalidOperationException("Поле доступно только для чтения.");
		}
		if (NativeMethods.GetForegroundWindow() != expectedWindow)
		{
			throw new InvalidOperationException("Фокус изменился во время проверки.");
		}
		return automationElement;
	}

	public async Task<bool> CanProcessAsync(nint window, int processId)
	{
		try
		{
			return await UiaAsync(() =>
			{
				try
				{
					var focus = SafeFocus(window, processId);
					if (IsBrowserNavigationField(focus, processId))
					{
						AuthorizationStatus = "Адресная строка браузера не изменяется автоматически";
						return false;
					}
					AuthorizationStatus = "Доступ к текстовому полю разрешён";
					return true;
				}
				catch (Exception ex2)
				{
					AuthorizationStatus = ((ex2 is InvalidOperationException) ? ex2.Message : "Редактор не ответил на проверку доступности");
					return false;
				}
			});
		}
		catch (InvalidOperationException ex)
		{
			AuthorizationStatus = ex.Message;
			return false;
		}
	}

	private AutomaticTextSnapshot? AutomaticUnavailable(string reason)
	{
		AuthorizationStatus = reason;
		return null;
	}

	public Task<AutomaticTextSnapshot?> CaptureAutomaticAsync(nint window, int processId)
	{
		return UiaAsync(() =>
		{
			AutomationElement automationElement = SafeFocus(window, processId);
			if (IsBrowserNavigationField(automationElement, processId))
				return AutomaticUnavailable("Адресная строка браузера не изменяется автоматически");
			if (!automationElement.TryGetCurrentPattern(TextPattern.Pattern, out var patternObject))
			{
				return AutomaticUnavailable("Поле не предоставляет доступ к тексту через TextPattern");
			}
			TextPatternRange[] selection = ((TextPattern)patternObject).GetSelection();
			if (selection.Length != 1 || selection[0].CompareEndpoints(TextPatternRangeEndpoint.Start, selection[0], TextPatternRangeEndpoint.End) != 0)
			{
				return AutomaticUnavailable("Выделенный текст не изменяется автоматически");
			}
			TextPatternRange textPatternRange = selection[0].Clone();
			TextPatternRange textPatternRange2 = textPatternRange.Clone();
			textPatternRange2.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1);
			string text = textPatternRange2.GetText(2);
			if (text.Length > 0 && (char.IsLetterOrDigit(text[0]) || "'’_-".Contains(text[0])))
			{
				return AutomaticUnavailable("Ожидаем завершение слова");
			}
			TextPatternRange textPatternRange3 = textPatternRange.Clone();
			textPatternRange3.ExpandToEnclosingUnit(TextUnit.Paragraph);
			textPatternRange3.MoveEndpointByRange(TextPatternRangeEndpoint.End, textPatternRange, TextPatternRangeEndpoint.End);
			string text2 = textPatternRange3.GetText(513);
			bool sentenceStart = true;
			if (text2.Length > 512)
			{
				sentenceStart = false;
				textPatternRange3 = textPatternRange.Clone();
				textPatternRange3.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -512);
				text2 = textPatternRange3.GetText(513);
				if (text2.Length > 512)
				{
					return (AutomaticTextSnapshot)null;
				}
				int num = text2.IndexOfAny(new char[4] { ' ', '\t', '\r', '\n' });
				if (num < 0)
				{
					return (AutomaticTextSnapshot)null;
				}
				textPatternRange3.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, num + 1);
				text2 = textPatternRange3.GetText(513);
			}
			int length = text2.Length;
			if (length < 2 || length > 512 || string.IsNullOrWhiteSpace(text2))
			{
				return AutomaticUnavailable("Ожидаем завершение слова");
			}
			object attributeValue = textPatternRange3.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
			if (!(attributeValue is bool) || (bool)attributeValue)
			{
				return AutomaticUnavailable("Редактор не подтвердил возможность изменения текста");
			}
			SafeFocus(window, processId, automationElement.GetRuntimeId());
			AuthorizationStatus = "Обычное текстовое поле доступно для автоисправления";
			return new AutomaticTextSnapshot(window, processId, automationElement.GetRuntimeId(), text2, sentenceStart, textPatternRange3.Clone(), textPatternRange);
		});
	}

	public Task<bool> TryApplyAutomaticAsync(AutomaticTextSnapshot snapshot, string corrected, Func<bool> stillEnabled)
	{
		return UiaAsync(() =>
		{
			var edit = AutomaticTextEdit.Plan(snapshot.Text, corrected);
			if (edit == null || !stillEnabled() || NativeMethods.AnyInputKeyDown())
				return false;

			var focus = SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId);
			if (!focus.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
				return false;
			var textPattern = (TextPattern)pattern;
			var selection = textPattern.GetSelection();
			if (selection.Length != 1 || !SameCaret(selection[0], snapshot.Caret) ||
				snapshot.Range.GetText(513) != snapshot.Text ||
				snapshot.Range.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is not false)
				return false;

			// Replace through the original caret so the edit naturally ends there.
			// Do not replay Right keys through unchanged text after inserting.
			string suffix = snapshot.Text.Substring(edit.Prefix + edit.Before.Length);
			string before = edit.Before + suffix;
			string after = edit.After + suffix;
			if (before.Any(char.IsControl) || before.Length > 160)
				return false;
			var tail = snapshot.Caret.Clone();
			tail.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -before.Length);
			if (tail.GetText(513) != before)
				return false;

			SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId);
			if (!stillEnabled() || NativeMethods.AnyInputKeyDown())
				return false;

			tail.Select();
			bool applied = false;
			try
			{
				if (!WaitForSelection(textPattern, tail, snapshot.Caret))
					return false;
				SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId);
				var confirmed = textPattern.GetSelection();
				if (confirmed.Length != 1 || !SameRange(confirmed[0], tail) ||
					confirmed[0].GetText(513) != before || snapshot.Range.GetText(513) != snapshot.Text ||
					!stillEnabled() || NativeMethods.AnyInputKeyDown())
					return false;
				NativeMethods.InsertUnicode(after);
				applied = true;
				return true;
			}
			finally
			{
				if (!applied && NativeMethods.GetForegroundWindow() == snapshot.Window)
				{
					SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId);
					var current = textPattern.GetSelection();
					if (current.Length == 1 && SameRange(current[0], tail) && current[0].GetText(513) == before)
						snapshot.Caret.Select();
				}
			}
		});
	}

	public sealed record DictationTarget(nint Window, int ProcessId, int[] RuntimeId, TextPatternRange Range,
		TextPatternRange? LeftAnchor, bool HasSelection, string SelectedText, string Before, string After);

	public Task<DictationTarget> CaptureInsertionAsync(nint window, DictationTarget? continuation = null)
	{
		return UiaAsync(() =>
		{
			var focus = SafeFocus(window, continuation?.ProcessId, continuation?.RuntimeId);
			int processId = focus.Current.ProcessId;
			if (IsBrowserNavigationField(focus, processId))
				throw new InvalidOperationException("Поставьте курсор в текстовое поле редактора.");
			var range = ReadWritableRange(focus);
			bool hasSelection = range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) != 0;
			if (continuation != null && hasSelection)
				throw DictationMoved();
			string selectedText = hasSelection ? range.GetText(InputPolicy.MaxCharacters + 1) : "";
			if (hasSelection && (selectedText.Length == 0 || selectedText.Length > InputPolicy.MaxCharacters))
				throw new InvalidOperationException("Выделите обычный текст длиной до 8000 символов.");
			var (before, after) = ReadRangeContext(range);
			var anchor = range.Clone();
			anchor.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
			bool hasAnchor = anchor.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1) == -1;
			// Keep the anchor one character before the edit so insertions cannot move it.
			anchor.MoveEndpointByRange(TextPatternRangeEndpoint.End, anchor, TextPatternRangeEndpoint.Start);
			return new DictationTarget(window, processId, focus.GetRuntimeId(), range.Clone(),
				hasAnchor ? anchor : null, hasSelection, selectedText, before, after);
		});
	}

	public async Task<string> UpdateDictationAsync(DictationTarget target, string previous, string text, bool finished, CancellationToken ct)
	{
		InputPolicy.Validate(text);
		string next = FormatDictation(text, target.Before, target.After,
			target.HasSelection ? target.SelectedText : null, finished);
		if (previous == next)
			return previous;

		await NativeMethods.WaitForModifiersAsync();
		using var update = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var updateToken = update.Token;
		try
		{
			return await UiaAsync(() => ApplyDictationUpdate(target, previous, next, updateToken));
		}
		finally { update.Cancel(); }
	}

	private string ApplyDictationUpdate(DictationTarget target, string previous, string next, CancellationToken ct)
	{
		AutomationElement focus;
		TextPatternRange range;
		try
		{
			ct.ThrowIfCancellationRequested();
			focus = SafeFocus(target.Window, target.ProcessId, target.RuntimeId);
			range = ReadWritableRange(focus);
		}
		catch (Exception error) when (error is InvalidOperationException or ElementNotAvailableException)
		{
			throw DictationMoved();
		}
		var caret = range.Clone();
		var edited = range.Clone();
		if (previous.Length == 0)
		{
			if (!SameRange(range, target.Range) || !ContainsExactly(range, target.SelectedText))
				throw DictationMoved();
		}
		else
		{
			if (range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) != 0 ||
				edited.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -previous.Length) != -previous.Length ||
				!ContainsExactly(edited, previous) || !StartsAtDictationAnchor(focus, edited, target.LeftAnchor))
				throw DictationMoved();
		}
		if (ReadRangeContext(edited) != (target.Before, target.After))
			throw DictationMoved();

		int common = 0;
		while (common < previous.Length && common < next.Length && previous[common] == next[common])
			common++;
		if (common > 0 && char.IsHighSurrogate(previous[common - 1]))
			common--;

		bool selectedTail = false;
		try
		{
			if (previous.Length > common)
			{
				if (edited.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, common) != common ||
					!ContainsExactly(edited, previous[common..]))
					throw DictationMoved();
				ct.ThrowIfCancellationRequested();
				if (NativeMethods.GetForegroundWindow() != target.Window)
					throw DictationMoved();
				edited.Select();
				selectedTail = true;
				var pattern = (TextPattern)focus.GetCurrentPattern(TextPattern.Pattern);
				if (!WaitForSelection(pattern, edited, caret))
					throw DictationMoved();
				range = ReadWritableRange(SafeFocus(target.Window, target.ProcessId, target.RuntimeId));
				if (!SameRange(range, edited) || !ContainsExactly(range, previous[common..]))
					throw DictationMoved();
			}
			ct.ThrowIfCancellationRequested();
			if (NativeMethods.GetForegroundWindow() != target.Window)
				throw DictationMoved();
			if (common == next.Length)
				NativeMethods.DeleteSelection();
			else
				NativeMethods.InsertUnicode(next[common..]);
			return next;
		}
		catch
		{
			if (selectedTail && NativeMethods.GetForegroundWindow() == target.Window)
			{
				try
				{
					var current = ReadWritableRange(SafeFocus(target.Window, target.ProcessId, target.RuntimeId));
					if (SameRange(current, edited) && ContainsExactly(current, previous[common..])) caret.Select();
				}
				catch (Exception error) when (error is InvalidOperationException or ElementNotAvailableException) { }
			}
			throw;
		}
	}

	private static bool ContainsExactly(TextPatternRange range, string text) => range.GetText(text.Length + 1) == text;

	private static bool StartsAtDictationAnchor(AutomationElement focus, TextPatternRange range, TextPatternRange? anchor)
	{
		if (anchor == null)
		{
			var pattern = (TextPattern)focus.GetCurrentPattern(TextPattern.Pattern);
			return range.CompareEndpoints(TextPatternRangeEndpoint.Start, pattern.DocumentRange, TextPatternRangeEndpoint.Start) == 0;
		}
		var start = anchor.Clone();
		return start.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 1) == 1 &&
			range.CompareEndpoints(TextPatternRangeEndpoint.Start, start, TextPatternRangeEndpoint.End) == 0;
	}

	private static DictationPositionChangedException DictationMoved() => new();

	internal sealed class DictationPositionChangedException()
		: InvalidOperationException("Позиция ввода изменилась во время диктовки.");

	public static string FormatDictation(string text, string before, string after, string? selectedText = null, bool finished = true)
	{
		string left = before.TrimEnd(' ', '\t');
		bool startsSentence = left.Length == 0 || ".!?…\r\n".Contains(left[^1]);
		string selection = selectedText?.TrimEnd() ?? "";
		bool closesSentence = after.Length == 0 || after[0] is '\r' or '\n' ||
			(selection.Length > 0 && ".!?…".Contains(selection[^1]));
		text = text.Trim();
		if (finished && closesSentence)
			text = SentenceFinisher.Complete(text, TextLanguage.Russian, startsSentence);
		else if (startsSentence && text.Length != 0)
			text = char.ToUpperInvariant(text[0]) + text[1..];
		if (selectedText != null)
		{
			int leadingSpaces = selectedText.Length - selectedText.TrimStart(' ').Length;
			int trailingSpaces = selection.Length == 0 ? 0 : selectedText.Length - selectedText.TrimEnd(' ').Length;
			return new string(' ', leadingSpaces) + text + new string(' ', trailingSpaces);
		}
		if (before.Length != 0 && !char.IsWhiteSpace(before[^1]) && !"([{«".Contains(before[^1]))
			text = " " + text;
		if (after.Length != 0 && (char.IsLetterOrDigit(after[0]) || after[0] is '«' or '('))
			text += " ";
		return text;
	}

	private static TextPatternRange ReadWritableRange(AutomationElement focus)
	{
		if (!focus.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
			throw new InvalidOperationException("Редактор не предоставляет курсор или выделение.");
		var ranges = ((TextPattern)pattern).GetSelection();
		if (ranges.Length != 1 || ranges[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute) is not false)
			throw new InvalidOperationException("Поставьте курсор в редактируемое поле или выделите один фрагмент.");
		return ranges[0];
	}

	private static (string Before, string After) ReadRangeContext(TextPatternRange range)
	{
		var before = range.Clone();
		var after = range.Clone();
		before.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
		after.MoveEndpointByRange(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End);
		before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -16);
		after.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 16);
		return (before.GetText(64), after.GetText(64));
	}

	private static bool SameCaret(TextPatternRange actual, TextPatternRange expected) =>
		actual.CompareEndpoints(TextPatternRangeEndpoint.Start, actual, TextPatternRangeEndpoint.End) == 0 &&
		SameRange(actual, expected);

	private static bool WaitForSelection(TextPattern pattern, TextPatternRange target, TextPatternRange caret)
	{
		// Chromium-based editors can acknowledge Select before updating the caret and selection.
		for (int attempt = 0; attempt <= 8; attempt++)
		{
			var ranges = pattern.GetSelection();
			if (ranges.Length != 1) return false;
			if (SameRange(ranges[0], target)) return true;
			if (!SameCaret(ranges[0], caret) || attempt == 8) return false;
			Thread.Sleep(20);
		}
		return false;
	}

	private static bool SameRange(TextPatternRange actual, TextPatternRange expected) =>
		actual.CompareEndpoints(TextPatternRangeEndpoint.Start, expected, TextPatternRangeEndpoint.Start) == 0 &&
		actual.CompareEndpoints(TextPatternRangeEndpoint.End, expected, TextPatternRangeEndpoint.End) == 0;

	public async Task<SelectionSnapshot> CaptureAsync()
	{
		nint window = NativeMethods.GetForegroundWindow();
		await NativeMethods.WaitForModifiersAsync();
		SelectionSnapshot initial = await UiaAsync(() =>
		{
			AutomationElement automationElement = SafeFocus(window);
			int processId = automationElement.Current.ProcessId;
			string processName = Process.GetProcessById(processId).ProcessName;
			if (automationElement.TryGetCurrentPattern(TextPattern.Pattern, out var patternObject))
			{
				TextPatternRange[] selection = ((TextPattern)patternObject).GetSelection();
				if (selection.Length != 1)
				{
					throw new InvalidOperationException("Нужно одно непрерывное выделение.");
				}
				string text2 = selection[0].GetText(8001);
				InputPolicy.Validate(text2);
				if (NativeMethods.GetForegroundWindow() != window)
				{
					throw new InvalidOperationException("Фокус изменился.");
				}
				return new SelectionSnapshot(window, processId, processName, automationElement.GetRuntimeId(), text2, ClipboardFallback: false, DateTime.UtcNow, selection[0].Clone());
			}
			if (!automationElement.TryGetCurrentPattern(ValuePattern.Pattern, out var _))
			{
				throw new InvalidOperationException("Редактор не предоставляет безопасный доступ к тексту. Обработка отменена.");
			}
			return new SelectionSnapshot(window, processId, processName, automationElement.GetRuntimeId(), "", ClipboardFallback: true, DateTime.UtcNow, null);
		});
		if (!initial.ClipboardFallback)
		{
			return initial;
		}
		string text = await clipboard.CopySelectionAsync(async () =>
		{
			await UiaAsync(() => SafeFocus(window, initial.ProcessId, initial.RuntimeId));
		}, window);
		InputPolicy.Validate(text);
		return initial with
		{
			Text = text
		};
	}

	public async Task ReplaceAsync(SelectionSnapshot selection, string replacement)
	{
		InputPolicy.Validate(replacement);
		if (DateTime.UtcNow - selection.CreatedUtc > TimeSpan.FromMinutes(3.0))
		{
			throw new InvalidOperationException("Выделение устарело. Выделите текст и проверьте его снова.");
		}
		if (!NativeMethods.SetForegroundWindow(selection.Window))
		{
			throw new InvalidOperationException("Windows не разрешила вернуть фокус редактору. Повторите выделение.");
		}
		await Task.Delay(160);
		await NativeMethods.WaitForModifiersAsync();
		string text = await UiaAsync(() =>
		{
			AutomationElement automationElement = SafeFocus(selection.Window, selection.ProcessId, selection.RuntimeId);
			if (selection.ClipboardFallback)
			{
				return "";
			}
			if (!automationElement.TryGetCurrentPattern(TextPattern.Pattern, out var patternObject))
			{
				throw new InvalidOperationException("Редактор потерял доступ к выделению.");
			}
			TextPatternRange[] selection2 = ((TextPattern)patternObject).GetSelection();
			if (selection2.Length != 1 || selection.Range == null || selection2[0].CompareEndpoints(TextPatternRangeEndpoint.Start, selection.Range, TextPatternRangeEndpoint.Start) != 0 || selection2[0].CompareEndpoints(TextPatternRangeEndpoint.End, selection.Range, TextPatternRangeEndpoint.End) != 0)
			{
				throw new InvalidOperationException("Границы выделения изменились. Замена отменена.");
			}
			return selection2[0].GetText(8001);
		});
		if (selection.ClipboardFallback)
		{
			text = await clipboard.CopySelectionAsync(async () =>
			{
				await UiaAsync(() => SafeFocus(selection.Window, selection.ProcessId, selection.RuntimeId));
			}, selection.Window);
		}
		if (text != selection.Text)
		{
			throw new InvalidOperationException("Выделенный текст изменился. Замена отменена.");
		}
		ClipboardService.Snapshot saved = clipboard.Capture();
		uint own = 0u;
		try
		{
			own = clipboard.WriteText(replacement);
			await UiaAsync(() =>
			{
				SafeFocus(selection.Window, selection.ProcessId, selection.RuntimeId);
				if (!selection.ClipboardFallback && selection.Range?.GetText(8001) != selection.Text)
				{
					throw new InvalidOperationException("Текст изменился перед вставкой.");
				}
				return true;
			});
			if (NativeMethods.GetForegroundWindow() != selection.Window || NativeMethods.GetClipboardSequenceNumber() != own)
			{
				throw new InvalidOperationException("Фокус или буфер обмена изменился перед вставкой.");
			}
			NativeMethods.Chord(86);
			await Task.Delay(650);
		}
		finally
		{
			if (own != 0)
			{
				clipboard.Restore(saved, own);
			}
		}
	}
}
