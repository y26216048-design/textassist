using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.CSharp.RuntimeBinder;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class WordAutomaticService : IDisposable
{
	private sealed record Snapshot(int Start, int Caret, string Text, bool SentenceStart, int InputCaret, int ParagraphStart, bool AtParagraphEnd);

	private sealed class WordConnection : IDisposable
	{
		private readonly List<object> _objects = new List<object>();

		private dynamic _window;

		private dynamic _document;

		private readonly nint _hwnd;

		public string BlockReason { get; private set; } = "ожидаем набор в обычном абзаце";

		private dynamic Keep(object value)
		{
			_objects.Add(value);
			return value;
		}

		private WordConnection(nint hwnd)
		{
			_hwnd = hwnd;
		}

		public (nint Window, nint Focus, int X, int Y)? CaretPoint()
		{
			if (NativeMethods.GetForegroundWindow() != _hwnd)
			{
				return null;
			}
			GuiThreadInfo info = new GuiThreadInfo
			{
				Size = Marshal.SizeOf<GuiThreadInfo>()
			};
			if (!GetGUIThreadInfo(0u, ref info))
			{
				return null;
			}
			try
			{
				dynamic val = Keep(_window.Selection);
				dynamic val2 = Keep(val.Range);
				int item = 0;
				int num = 0;
				int num2 = 0;
				int num3 = 0;
				_window.GetPoint(out item, out num, out num2, out num3, val2);
				if (num3 > 0)
				{
					return (_hwnd, info.Focus, item, num + num3);
				}
			}
			catch (Exception ex) when (ex is COMException || ex is RuntimeBinderException)
			{
			}
			if (info.Caret == IntPtr.Zero || info.Bottom <= info.Top)
			{
				return null;
			}
			NativePoint point = new NativePoint
			{
				X = info.Left,
				Y = info.Bottom
			};
			if (!ClientToScreen(info.Caret, ref point))
			{
				return null;
			}
			return (_hwnd, info.Focus, point.X, point.Y);
		}

		public static WordConnection? Open(nint hwnd)
		{
			nint child = IntPtr.Zero;
			EnumChildWindows(hwnd, (nint candidate, nint _) =>
			{
				StringBuilder stringBuilder = new StringBuilder(64);
				GetClassName(candidate, stringBuilder, stringBuilder.Capacity);
				if (stringBuilder.ToString() != "_WwG")
				{
					return true;
				}
				child = candidate;
				return false;
			}, IntPtr.Zero);
			if (child == IntPtr.Zero)
			{
				return null;
			}
			Guid iid = new Guid("00020400-0000-0000-C000-000000000046");
			if (AccessibleObjectFromWindow(child, 4294967280u, ref iid, out object value) != 0 || value == null)
			{
				return null;
			}
			WordConnection wordConnection = new WordConnection(hwnd);
			try
			{
				wordConnection._window = wordConnection.Keep(value);
				wordConnection._document = wordConnection.Keep(wordConnection._window.Document);
				return wordConnection;
			}
			catch
			{
				wordConnection.Dispose();
				throw;
			}
		}

		public Snapshot? Read()
		{
			if (NativeMethods.GetForegroundWindow() != _hwnd)
			{
				return null;
			}
			GuiThreadInfo info = new GuiThreadInfo
			{
				Size = Marshal.SizeOf<GuiThreadInfo>()
			};
			if (!GetGUIThreadInfo(0u, ref info))
			{
				return null;
			}
			nint num = info.Focus;
			bool flag = false;
			for (int i = 0; i < 16; i++)
			{
				if (num == IntPtr.Zero)
				{
					break;
				}
				if (num == _hwnd)
				{
					break;
				}
				StringBuilder stringBuilder = new StringBuilder(64);
				GetClassName(num, stringBuilder, stringBuilder.Capacity);
				if (stringBuilder.ToString() == "_WwG")
				{
					flag = true;
					break;
				}
				num = GetParent(num);
			}
			if (!flag)
			{
				BlockReason = "установите курсор в текст документа";
				return null;
			}
			if ((bool)_document.ReadOnly || (int)_document.ProtectionType != -1)
			{
				BlockReason = "документ защищён от изменения";
				return null;
			}
			if ((bool)_document.TrackRevisions)
			{
				BlockReason = "режим записи исправлений — автоматическая замена пропущена";
				return null;
			}
			dynamic val = Keep(_window.Selection);
			if ((int)val.Type != 1 || (int)val.Start != (int)val.End)
			{
				BlockReason = "снимите выделение и продолжите набор";
				return null;
			}
			dynamic val2 = Keep(val.Range);
			if ((int)val2.StoryType != 1)
			{
				BlockReason = "ожидаем текст в основном документе";
				return null;
			}
			dynamic val3 = Keep(val2.Paragraphs);
			dynamic val4 = Keep(val3.First);
			dynamic val5 = Keep(val4.Range);
			int paragraphStart = val5.Start;
			int num2 = val5.End;
			int num3 = val.Start;
			int num4 = Math.Max(0, num3 - 512);
			dynamic val6 = Keep(_document.Range(num4, num3));
			string text = val6.Text ?? "";
			if (text.Length < 2)
			{
				BlockReason = "ожидаем завершённое слово";
				return null;
			}
			if (text.Length != num3 - num4 || text.IndexOfAny(new char[5] { '\a', '\u0013', '\u0014', '\u0015', '\u0001' }) >= 0)
			{
				BlockReason = "сложный фрагмент пропущен";
				return null;
			}
			string text2 = text;
			int num5 = ((text2[text2.Length - 1] == '\r') ? (text.Length - 2) : (text.Length - 1));
			int num6 = ((num5 >= 0) ? text.LastIndexOf('\r', num5) : (-1));
			bool sentenceStart = true;
			if (num6 < 0 && num4 != 0)
			{
				MatchCollection matchCollection = Regex.Matches(text, "[.!?][ \\t]+");
				if (matchCollection.Count > 0)
				{
					num6 = matchCollection[matchCollection.Count - 1].Index + matchCollection[matchCollection.Count - 1].Length - 1;
				}
				else
				{
					num6 = text.IndexOfAny(new char[2] { ' ', '\t' });
					if (num6 < 0)
					{
						return null;
					}
					sentenceStart = false;
				}
			}
			num4 += num6 + 1;
			text = text.Substring(num6 + 1);
			if (!string.IsNullOrWhiteSpace(text))
			{
				return new Snapshot(num4, num3, text, sentenceStart, num3, paragraphStart, num3 >= num2 - 1);
			}
			return null;
		}

		public bool CanApply(Snapshot snapshot)
		{
			Snapshot snapshot2 = Read();
			if ((object)snapshot2 == null || snapshot2.ParagraphStart != snapshot.ParagraphStart)
			{
				return false;
			}
			if (snapshot2.InputCaret != snapshot.InputCaret)
			{
				return false;
			}
			dynamic val = Keep(_document.Range(snapshot.Start, snapshot.Caret));
			return (string)(val.Text ?? "") == snapshot.Text;
		}

		public bool Apply(Snapshot snapshot, string replacement)
		{
			if (!CanApply(snapshot) || NativeMethods.GetForegroundWindow() != _hwnd)
			{
				return false;
			}
			if (Math.Abs(replacement.Length - snapshot.Text.Length) > 64 || replacement.Length > snapshot.Text.Length * 2)
			{
				return false;
			}
			int i;
			for (i = 0; i < snapshot.Text.Length && i < replacement.Length && snapshot.Text[i] == replacement[i]; i++)
			{
			}
			int j;
			for (j = 0; j < snapshot.Text.Length - i && j < replacement.Length - i; j++)
			{
				string text = snapshot.Text;
				int num = j + 1;
				char c = text[text.Length - num];
				num = j + 1;
				if (c != replacement[replacement.Length - num])
				{
					break;
				}
			}
			dynamic val = Keep(_window.Application);
			dynamic val2 = Keep(val.ActiveDocument);
			if ((!SameComObject(_document, val2)))
			{
				return false;
			}
			dynamic val3 = Keep(_document.Range(snapshot.Start + i, snapshot.Caret - j));
			dynamic val4 = Keep(val3.Fields);
			dynamic val5 = Keep(val3.Tables);
			dynamic val6 = Keep(val3.ContentControls);
			if ((int)val4.Count != 0 || (int)val5.Count != 0 || (int)val6.Count != 0)
			{
				return false;
			}
			dynamic val7 = Keep(val.UndoRecord);
			if (!CanApply(snapshot) || NativeMethods.GetForegroundWindow() != _hwnd)
			{
				return false;
			}
			dynamic val8 = Keep(_window.Selection);
			int num2 = val8.Start;
			if (num2 != snapshot.InputCaret || num2 != (int)val8.End || NativeMethods.AnyInputKeyDown())
			{
				return false;
			}
			_ = (int)val3.Start;
			int num3 = val3.End;
			dynamic val9 = Keep(_document.Content);
			int num4 = val9.End;
			val7.StartCustomRecord("TextAssist: автоисправление");
			try
			{
				if (NativeMethods.GetForegroundWindow() != _hwnd || (int)val8.Start != num2 || (int)val8.End != num2 || NativeMethods.AnyInputKeyDown())
				{
					return false;
				}
				val3.Text = replacement.Substring(i, replacement.Length - i - j);
				int num5 = replacement.Length - snapshot.Text.Length;
				int observed = val8.Start;
				int expected = num2 + num5;
				if (num3 == num2 && observed != expected &&
					(observed == num2 || observed == snapshot.Start + i) &&
					NativeMethods.GetForegroundWindow() == _hwnd && !NativeMethods.AnyInputKeyDown() &&
					observed == (int)val8.End && (int)val9.End == num4 + num5)
				{
					val8.SetRange(num2 + num5, num2 + num5);
				}
				return true;
			}
			finally
			{
				val7.EndCustomRecord();
			}
		}

		private static bool SameComObject(object a, object b)
		{
			nint iUnknownForObject = Marshal.GetIUnknownForObject(a);
			nint iUnknownForObject2 = Marshal.GetIUnknownForObject(b);
			try
			{
				return iUnknownForObject == iUnknownForObject2;
			}
			finally
			{
				Marshal.Release(iUnknownForObject);
				Marshal.Release(iUnknownForObject2);
			}
		}

		public void Dispose()
		{
			for (int num = _objects.Count - 1; num >= 0; num--)
			{
				if (Marshal.IsComObject(_objects[num]))
				{
					Marshal.ReleaseComObject(_objects[num]);
				}
			}
			_objects.Clear();
		}
	}

	private delegate bool EnumWindow(nint hwnd, nint parameter);

	private struct NativePoint
	{
		public int X;

		public int Y;
	}

	private struct GuiThreadInfo
	{
		public int Size;

		public uint Flags;

		public nint Active;

		public nint Focus;

		public nint Capture;

		public nint MenuOwner;

		public nint MoveSize;

		public nint Caret;

		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private readonly ActiveTextService _active;

	private readonly ITextCorrectionService _engine;

	private readonly Func<AssistantSettings> _settings;

	private readonly Func<bool> _paused;

	private readonly Thread _thread;

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private Dispatcher? _dispatcher;

	private DispatcherTimer? _timer;

	private bool _busy;

	private string _inputObserved = "";

	private string _processed = "";

	private string _lastBefore = "";

	private long _refreshRevision;

	private long _processedRevision;

	private long _inputChanged;

	private string _undoBefore = "";

	private int _undoStart;

	private nint _undoEditor;

	private long _suppressUntil;

	private long _retryAfter;

	public long Checks { get; private set; }

	public long Applied { get; private set; }

	public string LastError { get; private set; } = "";

	public string Stage { get; private set; } = "ожидание";

	public string Status { get; private set; } = "Автоисправление ожидает ввода в Word";

	public event Action<string>? StatusChanged;

	public event Action<InlineFeedback>? Feedback;

	public event Action? DismissFeedback;

	public WordAutomaticService(ActiveTextService active, ITextCorrectionService engine, Func<AssistantSettings> settings, Func<bool> paused)
	{
		_active = active;
		_engine = engine;
		_settings = settings;
		_paused = paused;
		_thread = new Thread(Run)
		{
			IsBackground = true,
			Name = "TextAssist.Word.STA"
		};
		_thread.SetApartmentState(ApartmentState.STA);
	}

	public void Start()
	{
		_thread.Start();
	}

	public void Refresh()
	{
		Interlocked.Increment(ref _refreshRevision);
	}

	private void SetStatus(string value)
	{
		if (Status != value)
		{
			Status = value;
			StatusChanged?.Invoke(value);
		}
	}

	private void Run()
	{
		if (CoInitializeEx(IntPtr.Zero, 2u) < 0)
		{
			SetStatus("Word: не удалось подготовить подключение");
			return;
		}
		try
		{
			_dispatcher = Dispatcher.CurrentDispatcher;
			SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_dispatcher));
			_timer = new DispatcherTimer(TimeSpan.FromMilliseconds(160.0), DispatcherPriority.Background, async (object? _, EventArgs _) =>
			{
				await TickAsync();
			}, _dispatcher);
			_timer.Start();
			Dispatcher.Run();
		}
		finally
		{
			CoUninitialize();
		}
	}

	private async Task TickAsync()
	{
		if (_busy || _stop.IsCancellationRequested || Environment.TickCount64 < _retryAfter)
		{
			return;
		}
		_busy = true;
		try
		{
			AssistantSettings config = _settings();
			if (_paused() || !config.WordAutomatic || !config.InlineEnabled)
			{
				DismissFeedback?.Invoke();
				SetStatus("Автоисправление приостановлено");
				return;
			}
			nint hwnd = NativeMethods.GetForegroundWindow();
			NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
			using Process process = Process.GetProcessById((int)pid);
			if (!process.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase))
			{
				_inputObserved = "";
				_processed = "";
				DismissFeedback?.Invoke();
				return;
			}
			Stage = "проверка фокуса";
			if (!(await _active.CanProcessAsync(hwnd, (int)pid)))
			{
				SetStatus("Word: ожидаем доступное текстовое поле");
				return;
			}
			Stage = "подключение";
			using WordConnection connection = WordConnection.Open(hwnd);
			if (connection == null)
			{
				SetStatus("Word: текстовый контекст недоступен");
				return;
			}
			Stage = "чтение";
			Snapshot snapshot = connection.Read();
			if ((object)snapshot == null)
			{
				SetStatus("Word: " + connection.BlockReason);
				return;
			}
			string text = (IntPtr)hwnd + ":" + snapshot.Start + ":" + snapshot.InputCaret + ":" + snapshot.Text;
			if (text != _inputObserved)
			{
				_inputObserved = text;
				_inputChanged = Environment.TickCount64;
				DismissFeedback?.Invoke();
			}
			string text2 = snapshot.Text;
			int num;
			if (!char.IsWhiteSpace(text2[text2.Length - 1]))
			{
				string text3 = snapshot.Text;
				num = (".,;:!?…".Contains(text3[text3.Length - 1]) ? 1 : 0);
			}
			else
			{
				num = 1;
			}
			bool flag = (byte)num != 0;
			if (!flag && Environment.TickCount64 - _inputChanged < 420)
			{
				int num2 = snapshot.Text.Length - 1;
				while (num2 >= 0 && !char.IsWhiteSpace(snapshot.Text[num2]))
				{
					num2--;
				}
				if (num2 < 1 || string.IsNullOrWhiteSpace(snapshot.Text.Substring(0, num2 + 1)))
				{
					return;
				}
				snapshot = snapshot with
				{
					Caret = snapshot.Start + num2 + 1,
					Text = snapshot.Text.Substring(0, num2 + 1)
				};
				flag = true;
			}
			string key = (IntPtr)hwnd + ":" + snapshot.Start + ":" + snapshot.Caret + ":" + snapshot.Text;
			long num3 = Interlocked.Read(in _refreshRevision);
			if ((key == _processed && _processedRevision == num3) || Environment.TickCount64 < _suppressUntil)
			{
				return;
			}
			_processed = key;
			_processedRevision = num3;
			bool flag2 = _undoBefore.Length > 0 && _undoEditor == hwnd && snapshot.Start <= _undoStart && snapshot.Caret >= _undoStart + _undoBefore.Length && snapshot.Text.AsSpan(_undoStart - snapshot.Start, _undoBefore.Length).SequenceEqual(_undoBefore);
			if ((key == _lastBefore) | flag2)
			{
				_undoBefore = "";
				_suppressUntil = Environment.TickCount64 + 3000;
				SetStatus("Word: отменённое исправление пропущено");
				return;
			}
			SetStatus("Word: проверяем завершённые слова…");
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
			timeout.CancelAfter(3500);
			CorrectionMode mode = ((config.Mode == CorrectionMode.Improve) ? CorrectionMode.Punctuation : config.Mode);
			CorrectionRequest request = new CorrectionRequest(snapshot.Text, mode, config.Language, Conservative: true, !flag, snapshot.SentenceStart);
			Stage = "проверка текста";
			CorrectionResult result = await _engine.CorrectAsync(request, timeout.Token);
			Checks++;
			string text4 = snapshot.Text;
			char c = text4[text4.Length - 1];
			if ((c == '\n' || c == '\r') && mode != CorrectionMode.ErrorsOnly)
			{
				(string, Dictionary<string, string>) tuple = ProtectedText.Mask(result.Text);
				result = result with
				{
					Text = ProtectedText.Restore(SentenceFinisher.Complete(tuple.Item1, config.Language, snapshot.SentenceStart), tuple.Item2)
				};
			}
			bool flag3;
			if (result.Text == snapshot.Text)
			{
				SetStatus("Word: автоисправление включено");
				if (config.InlineAutomatic)
				{
					return;
				}
				string suggested = result.Suggestion;
				if (suggested != null)
				{
					flag3 = suggested != snapshot.Text && connection.CanApply(snapshot);
					if (flag3)
					{
						flag3 = await _active.CanProcessAsync(hwnd, (int)pid);
					}
					if (flag3)
					{
						ShowFeedback(connection, snapshot, suggested, applied: false);
					}
				}
				return;
			}
			flag3 = _paused() || !_settings().InlineEnabled || !_settings().WordAutomatic || NativeMethods.GetForegroundWindow() != hwnd;
			if (!flag3)
			{
				flag3 = !(await _active.CanProcessAsync(hwnd, (int)pid));
			}
			if (flag3)
			{
				_processed = "";
				return;
			}
			Stage = "проверка диапазона";
			if (!connection.CanApply(snapshot))
			{
				_processed = "";
				return;
			}
			if (!_settings().InlineAutomatic)
			{
				ShowFeedback(connection, snapshot, result.Text, applied: false);
				return;
			}
			Stage = "применение";
			if (connection.Apply(snapshot, result.Text))
			{
				Applied++;
				LastError = "";
				_lastBefore = key;
				_undoBefore = snapshot.Text;
				_undoStart = snapshot.Start;
				_undoEditor = hwnd;
				Snapshot snapshot2 = connection.Read();
				_inputObserved = (((object)snapshot2 == null) ? "" : ((IntPtr)hwnd + ":" + snapshot2.Start + ":" + snapshot2.InputCaret + ":" + snapshot2.Text));
				_processed = (IntPtr)hwnd + ":" + snapshot.Start + ":" + (snapshot.Caret + result.Text.Length - snapshot.Text.Length) + ":" + result.Text;
				DismissFeedback?.Invoke();
				SetStatus("Word: исправление применено автоматически");
			}
		}
		catch (OperationCanceledException)
		{
			_processed = "";
			_inputChanged = Environment.TickCount64;
			SetStatus("Word: ожидаем готовность словарей или следующую паузу");
		}
		catch (Exception ex2) when ((ex2 is COMException || ex2 is InvalidOperationException || ex2 is ArgumentException || ex2 is RuntimeBinderException) ? true : false)
		{
			_processed = "";
			_retryAfter = Environment.TickCount64 + 700;
			LastError = Stage + ": " + ex2.GetType().Name + " 0x" + ex2.HResult.ToString("X8");
			SetStatus("Word: ожидаем доступный документ");
		}
		finally
		{
			_busy = false;
		}
	}

	private void ShowFeedback(WordConnection connection, Snapshot before, string corrected, bool applied)
	{
		if (!applied && !_settings().InlineAutomatic)
		{
			(nint, nint, int, int)? tuple = connection.CaretPoint();
			if (tuple.HasValue)
			{
				Feedback?.Invoke(new InlineFeedback(tuple.Value.Item1, tuple.Value.Item2, corrected, tuple.Value.Item3, tuple.Value.Item4, applied, before.Text));
			}
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
		_dispatcher?.BeginInvoke((Action)(() =>
		{
			_timer?.Stop();
			_dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
		}));
	}

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ClientToScreen(nint hwnd, ref NativePoint point);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

	[DllImport("user32.dll")]
	private static extern nint GetParent(nint hwnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool EnumChildWindows(nint hwnd, EnumWindow callback, nint parameter);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(nint hwnd, StringBuilder value, int count);

	[DllImport("oleacc.dll")]
	private static extern int AccessibleObjectFromWindow(nint hwnd, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? value);

	[DllImport("ole32.dll")]
	private static extern int CoInitializeEx(nint reserved, uint flags);

	[DllImport("ole32.dll")]
	private static extern void CoUninitialize();
}
