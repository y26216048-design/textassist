using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class DesktopAutomaticService : IDisposable
{
	private const int CompletedWordDelayMs = 120;

	private const int TypingPauseMs = 420;

	private readonly ActiveTextService _active;

	private readonly ITextCorrectionService _engine;

	private readonly Func<AssistantSettings> _settings;

	private readonly Func<bool> _paused;

	private readonly Func<nint, bool> _handledByTsf;

	private readonly DispatcherTimer _timer;

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private bool _busy;

	private string _observed = "";

	private string _processed = "";

	private string _undoSource = "";

	private long _changed;

	private long _refreshRevision;

	private long _processedRevision;

	private long _retryAfter;

	public long Checks { get; private set; }

	public long Applied { get; private set; }

	public string Status { get; private set; } = "Ожидаем ввод в редакторе";

	public string LastError { get; private set; } = "";

	public event Action<string>? StatusChanged;

	public DesktopAutomaticService(ActiveTextService active, ITextCorrectionService engine, Func<AssistantSettings> settings, Func<bool> paused, Func<nint, bool> handledByTsf)
	{
		_active = active;
		_engine = engine;
		_settings = settings;
		_paused = paused;
		_handledByTsf = handledByTsf;
		_timer = new DispatcherTimer(TimeSpan.FromMilliseconds(120.0), DispatcherPriority.Background, async (object? _, EventArgs _) =>
		{
			await TickAsync();
		}, Dispatcher.CurrentDispatcher);
	}

	public void Start()
	{
		_timer.Start();
	}

	public void Refresh()
	{
		Interlocked.Increment(ref _refreshRevision);
	}

	private bool Enabled()
	{
		if (!_stop.IsCancellationRequested && !_paused() && _settings().DesktopAutomatic && _settings().InlineEnabled)
		{
			return _settings().InlineAutomatic;
		}
		return false;
	}

	private void SetStatus(string status)
	{
		if (!(Status == status))
		{
			Status = status;
			StatusChanged?.Invoke(status);
		}
	}

	private async Task TickAsync()
	{
		if (_busy || !Enabled() || Environment.TickCount64 < _retryAfter || NativeMethods.AnyInputKeyDown())
		{
			return;
		}
		_busy = true;
		try
		{
			AssistantSettings config = _settings();
			nint window = NativeMethods.GetForegroundWindow();
			if (window == IntPtr.Zero)
			{
				return;
			}
			NativeMethods.GetWindowThreadProcessId(window, out var processId);
			if (processId == Environment.ProcessId || _handledByTsf(window))
			{
				return;
			}
			using Process process = Process.GetProcessById((int)processId);
			if (InputPolicy.IsExcluded(process.ProcessName, config.ExcludedApps) || (config.WordAutomatic && process.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase)))
			{
				return;
			}
			AutomaticTextSnapshot snapshot = await _active.CaptureAutomaticAsync(window, (int)processId);
			if ((object)snapshot == null)
			{
				LastError = "";
				SetStatus(_active.AuthorizationStatus);
				return;
			}
			string key = (IntPtr)window + ":" + string.Join(",", snapshot.RuntimeId) + ":" + snapshot.Text;
			if (key != _observed)
			{
				_observed = key;
				_changed = Environment.TickCount64;
				return;
			}
			string text = snapshot.Text;
			int num;
			if (!char.IsWhiteSpace(text[text.Length - 1]))
			{
				string text2 = snapshot.Text;
				num = (".,;:!?…".Contains(text2[text2.Length - 1]) ? 1 : 0);
			}
			else
			{
				num = 1;
			}
			bool flag = (byte)num != 0;
			if (Environment.TickCount64 - _changed < (flag ? 120 : 420))
			{
				return;
			}
			long num2 = Interlocked.Read(in _refreshRevision);
			if (key == _processed && num2 == _processedRevision)
			{
				return;
			}
			_processed = key;
			_processedRevision = num2;
			if (key == _undoSource)
			{
				SetStatus("Отменённое исправление пропущено");
				return;
			}
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
			timeout.CancelAfter(3000);
			CorrectionMode mode = ((config.Mode == CorrectionMode.Improve) ? CorrectionMode.Punctuation : config.Mode);
			CorrectionResult correctionResult = await _engine.CorrectAsync(new CorrectionRequest(snapshot.Text, mode, config.Language, Conservative: true, !flag, snapshot.SentenceStart), timeout.Token);
			Checks++;
			if (correctionResult.Text == snapshot.Text || (object)AutomaticTextEdit.Plan(snapshot.Text, correctionResult.Text) == null)
			{
				LastError = "";
				SetStatus("Автоисправление включено");
				return;
			}
			if (!Enabled() || _handledByTsf(window))
			{
				_processed = "";
				return;
			}
			if (await _active.TryApplyAutomaticAsync(snapshot, correctionResult.Text, () => Enabled() && !_handledByTsf(window)))
			{
				Applied++;
				LastError = "";
				_undoSource = key;
				_processed = "";
				_observed = "";
				SetStatus("Ошибка исправлена автоматически");
			}
			else
			{
				_processed = "";
			}
		}
		catch (OperationCanceledException)
		{
			_processed = "";
		}
		catch (TextAccessBusyException)
		{
			_processed = "";
		}
		catch (Exception ex3) when ((ex3 is InvalidOperationException || ex3 is ElementNotAvailableException || ex3 is COMException || ex3 is ArgumentException || ex3 is UnauthorizedAccessException) ? true : false)
		{
			LastError = ((ex3 is InvalidOperationException) ? ex3.Message : "Поле ввода временно недоступно");
			SetStatus(LastError);
			_processed = "";
			_retryAfter = Environment.TickCount64 + 1500;
		}
		finally
		{
			_busy = false;
		}
	}

	public void Dispose()
	{
		_timer.Stop();
		_stop.Cancel();
	}
}
