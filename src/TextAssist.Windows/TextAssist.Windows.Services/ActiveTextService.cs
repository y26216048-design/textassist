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
			AutomaticTextEdit automaticTextEdit = AutomaticTextEdit.Plan(snapshot.Text, corrected);
			if ((object)automaticTextEdit == null || !stillEnabled() || NativeMethods.AnyInputKeyDown())
			{
				return false;
			}
			if (!SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId).TryGetCurrentPattern(TextPattern.Pattern, out var patternObject))
			{
				return false;
			}
			TextPattern textPattern = (TextPattern)patternObject;
			TextPatternRange[] selection = textPattern.GetSelection();
			if (selection.Length == 1 && selection[0].CompareEndpoints(TextPatternRangeEndpoint.Start, selection[0], TextPatternRangeEndpoint.End) == 0 && selection[0].CompareEndpoints(TextPatternRangeEndpoint.End, snapshot.Caret, TextPatternRangeEndpoint.End) == 0 && !(snapshot.Range.GetText(513) != snapshot.Text))
			{
				object attributeValue = snapshot.Range.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
				if (attributeValue is bool && !(bool)attributeValue)
				{
					TextPatternRange textPatternRange = snapshot.Caret.Clone();
					textPatternRange.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -(automaticTextEdit.Before.Length + automaticTextEdit.Suffix));
					textPatternRange.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, -automaticTextEdit.Suffix);
					if (textPatternRange.GetText(513) != automaticTextEdit.Before)
					{
						return false;
					}
					string text = snapshot.Text.Substring(snapshot.Text.Length - automaticTextEdit.Suffix);
					TextPatternRange textPatternRange2 = textPatternRange.Clone();
					textPatternRange2.MoveEndpointByRange(TextPatternRangeEndpoint.Start, textPatternRange, TextPatternRangeEndpoint.End);
					textPatternRange2.MoveEndpointByRange(TextPatternRangeEndpoint.End, snapshot.Caret, TextPatternRangeEndpoint.End);
					if (textPatternRange2.GetText(513) != text || text.Any((char c) =>
					{
						bool flag2 = c < ' ';
						if (!flag2)
						{
							bool flag3 = c > '~';
							if (flag3)
							{
								bool flag4;
								switch (c)
								{
								case 'Ё':
								case 'А':
								case 'Б':
								case 'В':
								case 'Г':
								case 'Д':
								case 'Е':
								case 'Ж':
								case 'З':
								case 'И':
								case 'Й':
								case 'К':
								case 'Л':
								case 'М':
								case 'Н':
								case 'О':
								case 'П':
								case 'Р':
								case 'С':
								case 'Т':
								case 'У':
								case 'Ф':
								case 'Х':
								case 'Ц':
								case 'Ч':
								case 'Ш':
								case 'Щ':
								case 'Ъ':
								case 'Ы':
								case 'Ь':
								case 'Э':
								case 'Ю':
								case 'Я':
								case 'а':
								case 'б':
								case 'в':
								case 'г':
								case 'д':
								case 'е':
								case 'ж':
								case 'з':
								case 'и':
								case 'й':
								case 'к':
								case 'л':
								case 'м':
								case 'н':
								case 'о':
								case 'п':
								case 'р':
								case 'с':
								case 'т':
								case 'у':
								case 'ф':
								case 'х':
								case 'ц':
								case 'ч':
								case 'ш':
								case 'щ':
								case 'ъ':
								case 'ы':
								case 'ь':
								case 'э':
								case 'ю':
								case 'я':
								case 'ё':
									flag4 = true;
									break;
								default:
									flag4 = false;
									break;
								}
								flag3 = !flag4;
							}
							flag2 = flag3;
						}
						return flag2;
					}))
					{
						return false;
					}
					SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId);
					if (!stillEnabled() || NativeMethods.AnyInputKeyDown())
					{
						return false;
					}
					textPatternRange.Select();
					bool flag = false;
					try
					{
						SafeFocus(snapshot.Window, snapshot.ProcessId, snapshot.RuntimeId);
						TextPatternRange[] selection2 = textPattern.GetSelection();
						if (selection2.Length != 1 || selection2[0].CompareEndpoints(TextPatternRangeEndpoint.Start, textPatternRange, TextPatternRangeEndpoint.Start) != 0 || selection2[0].CompareEndpoints(TextPatternRangeEndpoint.End, textPatternRange, TextPatternRangeEndpoint.End) != 0 || selection2[0].GetText(513) != automaticTextEdit.Before || snapshot.Range.GetText(513) != snapshot.Text || !stillEnabled() || NativeMethods.AnyInputKeyDown())
						{
							return false;
						}
						NativeMethods.ReplaceSelectionWithUnicode(automaticTextEdit.After, automaticTextEdit.Suffix);
						flag = true;
						return true;
					}
					finally
					{
						if (!flag && NativeMethods.GetForegroundWindow() == snapshot.Window)
						{
							TextPatternRange[] selection3 = textPattern.GetSelection();
							if (selection3.Length == 1 && selection3[0].CompareEndpoints(TextPatternRangeEndpoint.Start, textPatternRange, TextPatternRangeEndpoint.Start) == 0 && selection3[0].CompareEndpoints(TextPatternRangeEndpoint.End, textPatternRange, TextPatternRangeEndpoint.End) == 0 && selection3[0].GetText(513) == automaticTextEdit.Before)
							{
								snapshot.Caret.Select();
							}
						}
					}
				}
			}
			return false;
		});
	}

	public Task<SelectionSnapshot> CaptureInsertionAsync()
	{
		nint window = NativeMethods.GetForegroundWindow();
		return UiaAsync(() =>
		{
			var focus = SafeFocus(window);
			if (!focus.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
				throw new InvalidOperationException("В этом поле доступно копирование голосового текста. Для вставки выберите обычный редактор.");
			var ranges = ((TextPattern)pattern).GetSelection();
			if (ranges.Length != 1) throw new InvalidOperationException("Не удалось определить место вставки.");
			string text = ranges[0].GetText(InputPolicy.MaxCharacters + 1);
			if (text.Length > InputPolicy.MaxCharacters) throw new InvalidOperationException("Выделение слишком велико для замены.");
			int processId = focus.Current.ProcessId;
			return new SelectionSnapshot(window, processId, Process.GetProcessById(processId).ProcessName,
				focus.GetRuntimeId(), text, false, DateTime.UtcNow, ranges[0].Clone());
		});
	}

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
