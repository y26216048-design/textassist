using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TextAssist.Core;
using TextAssist.Windows.Services;

namespace TextAssist.Windows;

public partial class App : System.Windows.Application
{
	private Mutex? _mutex;

	private EventWaitHandle? _activate;

	private RegisteredWaitHandle? _wait;

	private EventWaitHandle? _exitRequest;

	private RegisteredWaitHandle? _exitWait;

	private EventWaitHandle? _tsfReady;

	private RegisteredWaitHandle? _tsfReadyWait;

	private NotifyIcon? _tray;

	private GlobalHotkeyService? _hotkey;
	private MenuKeyService? _voiceHotkey;
	private GlobalHotkeyService? _voiceFallback;
	private DictationService? _dictation;
	private ActiveTextService.DictationTarget? _dictationTarget;
	private DictationIndicator? _dictationIndicator;
	private int _dictationInsertions;
	private string _sentDictation = "";
	private string? _queuedDictation;
	private string? _latestDictation;
	private bool _dictationNeedsCaret;
	private int _dictationWrittenWords;
	private int _dictationSkippedWords;
	private string _dictationNotice = "";
	private Task _dictationWrite = Task.CompletedTask;
	private readonly CancellationTokenSource _voiceStop = new();
	private DispatcherTimer? _dictationFocus;
	private bool AutomaticPaused => _paused || _openingVoice || _dictation?.IsRecording == true;
	private bool _openingVoice;
	private CancellationTokenSource? _voiceStartup;
	private readonly LocalCorrectionService _dictationRules = new();
	private string _voiceError = "";

	private readonly HttpClient _http = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false
	})
	{
		Timeout = TimeSpan.FromSeconds(35.0),
		MaxResponseContentBufferSize = 1048576L
	};

	private SettingsStore _store;

	private ActiveTextService _activeText;

	private ITextCorrectionService _correction;

	private MainWindow? _main;

	private InlineHintWindow? _hint;

	private CorrectionWindow? _popup;

	private InlineBrokerService? _inline;

	private EmbeddedGrammarService? _grammar;

	private RealtimeCorrectionService? _realtime;

	private WordAutomaticService? _word;

	private DesktopAutomaticService? _desktop;

	private BackgroundHealthService? _health;

	private string _automaticStatus = "Подготавливаем автоисправление…";

	private bool _tsfSetupStarted;

	private readonly HashSet<ushort> _tsfLanguages = new HashSet<ushort>();

	private DispatcherTimer? _tsfLanguageTimer;

	private bool _busy;

	private bool _paused;

	private string _startupNotice = "";

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
		if (Enumerable.Contains(e.Args, "--health-report"))
		{
			_ = WriteHealthReportAsync(e.Args);
			return;
		}
		if (Enumerable.Contains(e.Args, "--tsf-diagnostic"))
		{
			int num = Array.IndexOf(e.Args, "--report");
			try
			{
				if (!TsfRegistrationService.SystemModuleInstalled)
				{
					TsfRegistrationService.Install();
				}
				TsfRegistrationService.Activate();
				if (num >= 0)
				{
					File.WriteAllText(e.Args[num + 1], "{\"Success\":true}");
				}
				Shutdown(0);
				return;
			}
			catch (Exception ex)
			{
				if (num >= 0)
				{
					File.WriteAllText(e.Args[num + 1], JsonSerializer.Serialize(new
					{
						Success = false,
						Error = ex.Message
					}));
				}
				Shutdown(1);
				return;
			}
		}
		if (Enumerable.Contains(e.Args, "--self-test"))
		{
			_ = VerifyPackageAsync(e.Args);
			return;
		}
		_mutex = new Mutex(initiallyOwned: true, "Local\\TextAssist.Mvp.Singleton", out var createdNew);
		_activate = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, "Local\\TextAssist.Mvp.Activate");
		if (!createdNew)
		{
			if (Enumerable.Contains(e.Args, "--settings"))
			{
				_activate.Set();
			}
			Shutdown();
			return;
		}
		_exitRequest = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, "Local\\TextAssist.Mvp.Exit");
		_exitWait = ThreadPool.RegisterWaitForSingleObject(_exitRequest, (object? _, bool _) =>
		{
			Dispatcher.BeginInvoke((Action)(() =>
			{
				Shutdown();
			}));
		}, null, -1, executeOnlyOnce: false);
		_tsfReady = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, "Local\\TextAssist.Mvp.TsfReady");
		_tsfReadyWait = ThreadPool.RegisterWaitForSingleObject(_tsfReady, (object? _, bool _) =>
		{
			Dispatcher.BeginInvoke((Action)(() =>
			{
				_tsfLanguages.Clear();
				_tsfSetupStarted = false;
				PrepareTsf();
			}));
		}, null, -1, executeOnlyOnce: false);
		_wait = ThreadPool.RegisterWaitForSingleObject(_activate, (object? _, bool _) =>
		{
			Dispatcher.BeginInvoke(ShowMain);
		}, null, -1, executeOnlyOnce: false);
		DispatcherUnhandledException += HandleUiError;
		_store = new SettingsStore();
		_activeText = new ActiveTextService(new ClipboardService(), () => _store.Settings);
		_grammar = new EmbeddedGrammarService();
		_dictation = new DictationService(Path.Combine(AppContext.BaseDirectory, "engine", "voice", "vosk-model-small-ru-0.22"));
		_dictation.TextChanged += (confirmed, partial) => Dispatcher.BeginInvoke(() =>
			QueueDictationText(confirmed.Length == 0 ? partial : (partial.Length == 0 ? confirmed : confirmed + " " + partial)));
		_dictationFocus = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
		_dictationFocus.Tick += async (_, _) =>
		{
			if (!_dictation.IsRecording || _openingVoice || _dictationTarget == null)
				return;
			if (_dictation.RecognitionStopped)
			{
				_voiceError = _dictation.LastError.Length == 0 ? "Микрофон отключился." : _dictation.LastError;
				await HandleVoiceAsync();
			}
			else if (_dictationTarget.Window != NativeMethods.GetForegroundWindow())
			{
				_voiceError = "Окно ввода сменилось.";
				await HandleVoiceAsync();
			}
			else if (_dictationNotice.Length != 0 && _dictationWrite.IsCompleted && _latestDictation is { } latest)
				QueueDictationText(latest);
		};
		_voiceHotkey = new MenuKeyService();
		_voiceFallback = new GlobalHotkeyService();
		_voiceHotkey.Pressed += async () => await ToggleVoiceAsync();
		_voiceFallback.Pressed += async (_, _) => await ToggleVoiceAsync();
		ConfigureVoiceHotkeys(_store.Settings.VoiceHotkeyEnabled);
		_realtime = new RealtimeCorrectionService(_grammar.Fast, _grammar.Background);
		_realtime.Ready += () =>
		{
			_word?.Refresh();
			_desktop?.Refresh();
		};
		_grammar.StatusChanged += (string status) =>
		{
			Dispatcher.BeginInvoke((Action)(() =>
			{
				_main?.SetEngineStatus(status);
				_realtime.Invalidate();
				_word?.Refresh();
			}));
		};
		_correction = new TextCorrectionService(_http, () => _store.Settings, _store.ReadKey, _grammar);
		_hotkey = new GlobalHotkeyService();
		try
		{
			if (_store.Settings.ManualHotkeyEnabled)
			{
				_hotkey.Register(_store.Settings.Hotkey);
			}
		}
		catch (InvalidOperationException ex2)
		{
			_startupNotice = ex2.Message;
		}
		if (!Enumerable.Contains(e.Args, "--no-startup"))
		{
			try
			{
				StartupService.SetEnabled(_store.Settings.StartWithWindows);
			}
			catch (Exception)
			{
				_startupNotice += " Не удалось настроить автозапуск. Проверьте настройки.";
			}
		}
		CreateTray();
		StartInlineBroker();
		_word = new WordAutomaticService(_activeText, _realtime, () => _store.Settings, () => AutomaticPaused);
		_automaticStatus = _word.Status;
		_word.StatusChanged += (string status) =>
		{
			_automaticStatus = status;
			Dispatcher.BeginInvoke((Action)(() =>
			{
				_main?.SetAutomaticStatus(status);
			}));
		};
		_word.Feedback += (InlineFeedback feedback) =>
		{
			Dispatcher.BeginInvoke((Action)(() =>
			{
				if (!_paused && _store.Settings.InlineEnabled && !_store.Settings.InlineAutomatic && !Dispatcher.HasShutdownStarted)
				{
					if (_hint == null)
					{
						_hint = new InlineHintWindow();
					}
					_hint.Present(feedback);
				}
			}));
		};
		_word.DismissFeedback += () =>
		{
			Dispatcher.BeginInvoke((Action)(() =>
			{
				_hint?.Dismiss();
			}));
		};
		_word.Start();
		_desktop = new DesktopAutomaticService(_activeText, _realtime, () => _store.Settings, () => AutomaticPaused, (nint window) => _inline?.IsHandlingWindow(window) ?? false);
		_desktop.StatusChanged += (string status) =>
		{
			_automaticStatus = status;
			_main?.SetAutomaticStatus(status);
		};
		_desktop.Start();
		_health = new BackgroundHealthService(() => new
		{
			Success = true,
			Version = typeof(App).Assembly.GetName().Version?.ToString(),
			Automatic = new
			{
				_paused = _paused,
				InlineEnabled = _store.Settings.InlineEnabled,
				InlineAutomatic = _store.Settings.InlineAutomatic,
				WordAutomatic = _store.Settings.WordAutomatic,
				Language = _store.Settings.Language.ToString(),
				Mode = _store.Settings.Mode.ToString()
			},
			Word = new { _word.Status, _word.Checks, _word.Applied, _word.Stage, _word.LastError },
			Authorization = _activeText.AuthorizationStatus,
			Desktop = new { _desktop.Status, _desktop.Checks, _desktop.Applied, _desktop.LastError },
			Grammar = new { _grammar.Status, _grammar.LastError },
			Punctuation = _grammar.PunctuationHealth,
			Realtime = _realtime.Health
			, Voice = new { Ready = _dictation.IsReady, Recording = _dictation.IsRecording, Hotkey = _voiceHotkey.Enabled ? "Menu" : "", Insertions = _dictationInsertions, LastError = _voiceError.Length == 0 ? _dictationNotice : _voiceError }
		});
		_health.Start();
		PrepareTsf();
		_tsfLanguageTimer = new DispatcherTimer(TimeSpan.FromSeconds(2.0), DispatcherPriority.Background, (object? _, EventArgs _) =>
		{
			PrepareTsf();
		}, Dispatcher);
		_tsfLanguageTimer.Start();
		if (Enumerable.Contains(e.Args, "--settings"))
		{
			ShowMain(settings: true);
		}
		Task.Run(() => _grammar.WarmupAsync());
		_ = WarmupVoiceAsync();
	}

	private async Task WarmupVoiceAsync()
	{
		try { await _dictation.WarmupAsync(); } catch { /* Dictation reports a missing model on demand. */ }
	}

	private void ConfigureVoiceHotkeys(bool enabled)
	{
		if (!enabled)
		{
			_voiceHotkey?.Dispose();
			_voiceFallback?.Unregister();
			return;
		}
		try { _voiceHotkey?.Enable(); }
		catch (InvalidOperationException ex) { _startupNotice += " " + ex.Message; }
		try { if (_voiceFallback?.Current != "Ctrl+Alt+V") _voiceFallback?.Register("Ctrl+Alt+V"); }
		catch (InvalidOperationException ex) { _startupNotice += " " + ex.Message; }
	}

	private async Task ToggleVoiceAsync()
	{
		if (_voiceStartup is { } startup)
		{
			_dictationIndicator?.Hide();
			startup.Cancel();
			return;
		}
		await HandleVoiceAsync();
	}

	private async Task HandleVoiceAsync()
	{
		if (_openingVoice || _voiceStop.IsCancellationRequested) return;
		_openingVoice = true;
		try
		{
			if (_dictation.IsRecording)
			{
				_dictationIndicator?.Hide();
				_dictationFocus?.Stop();
				_queuedDictation = null;
				string text = await _dictation.StopAsync();
				await _dictationWrite;
				if (_voiceError.Length != 0)
				{
					ShowDictation(_voiceError, 5);
					return;
				}
				if (_dictationNeedsCaret || _dictationNotice.Length != 0)
					return;
				text = AfterDictatedWords(text, _dictationSkippedWords);
				if (string.IsNullOrWhiteSpace(text) && _dictationWrittenWords == 0)
				{
					ShowDictation("Речь не распознана", 4);
					return;
				}
				if (string.IsNullOrWhiteSpace(text))
					return;
				var target = _dictationTarget ?? throw new InvalidOperationException("Место ввода потеряно.");
				var request = DictationCorrectionRequest(target, text, finished: true);
				text = (await _dictationRules.CorrectAsync(request, _voiceStop.Token)).Text;
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_voiceStop.Token);
				timeout.CancelAfter(TimeSpan.FromMilliseconds(550));
				try
				{
					text = (await _grammar.Local.CorrectAsync(request with { Text = text }, timeout.Token).WaitAsync(timeout.Token)).Text;
				}
				catch (OperationCanceledException) when (!_voiceStop.IsCancellationRequested) { }
				try { await WriteDictationTextAsync(target, text, finished: true); }
				catch (Exception error) when (error is ActiveTextService.DictationPositionChangedException or TextAccessBusyException) { }
				return;
			}

			_voiceError = "";
			_dictationNotice = "";
			_sentDictation = "";
			_latestDictation = null;
			_dictationNeedsCaret = false;
			_dictationWrittenWords = 0;
			_dictationSkippedWords = 0;
			using var startup = CancellationTokenSource.CreateLinkedTokenSource(_voiceStop.Token);
			_voiceStartup = startup;
			try
			{
				nint editor = NativeMethods.GetForegroundWindow();
				ShowDictation("Подключаю микрофон…", editor: editor);
				try { _dictationTarget = await _activeText.CaptureInsertionAsync(editor); }
				catch (TextAccessBusyException)
				{
					await Task.Delay(100, startup.Token);
					_dictationTarget = await _activeText.CaptureInsertionAsync(editor);
				}
				await _dictation.StartAsync(startup.Token);
				if (startup.IsCancellationRequested)
				{
					await _dictation.StopAsync();
					return;
				}
				ShowDictation("Слушаю");
				if (_tray != null) _tray.Text = "TextAssist · идёт запись";
				_dictationFocus?.Start();
			}
			catch (OperationCanceledException) when (startup.IsCancellationRequested) { }
			finally { _voiceStartup = null; }
		}
		catch (OperationCanceledException) when (_voiceStop.IsCancellationRequested) { }
		catch (Exception error)
		{
			if (!_voiceStop.IsCancellationRequested)
			{
				if (_voiceError.Length == 0)
					_voiceError = error is InvalidOperationException ? error.Message : "Голосовой ввод прерван.";
				ShowDictation(_voiceError, 5);
			}
		}
		finally
		{
			_openingVoice = false;
			if (!_dictation.IsRecording)
			{
				_dictationTarget = null;
				_dictationFocus?.Stop();
				if (_tray != null && !_voiceStop.IsCancellationRequested)
					_tray.Text = _voiceError.Length != 0 ? "TextAssist · " + _voiceError[..Math.Min(45, _voiceError.Length)] :
						_paused ? "TextAssist · приостановлен" : "TextAssist · автоисправление";
			}
		}
	}

	private void QueueDictationText(string text)
	{
		if (!_dictation.IsRecording || _voiceStartup?.IsCancellationRequested == true ||
		    _voiceStop.IsCancellationRequested || _voiceError.Length != 0 ||
		    _dictationTarget == null || string.IsNullOrWhiteSpace(text))
			return;
		_queuedDictation = text;
		_latestDictation = text;
		if (_dictationWrite.IsCompleted)
			_dictationWrite = ApplyDictationUpdatesAsync();
	}

	private async Task ApplyDictationUpdatesAsync()
	{
		while (_dictation.IsRecording && _queuedDictation is { } transcript && _dictationTarget is { } target)
		{
			_queuedDictation = null;
			try
			{
				if (_dictationNeedsCaret)
				{
					try { target = await _activeText.CaptureInsertionAsync(target.Window, target); }
					catch (Exception error) when (error is InvalidOperationException or System.Windows.Automation.ElementNotAvailableException)
					{
						return;
					}
					if (!_dictation.IsRecording) return;
					_dictationTarget = target;
					_dictationSkippedWords = _dictationWrittenWords;
					_sentDictation = "";
					_dictationNeedsCaret = false;
				}
				string text = AfterDictatedWords(transcript, _dictationSkippedWords);
				if (text.Length == 0)
				{
					SetDictationNotice("");
					continue;
				}
				text = (await _dictationRules.CorrectAsync(DictationCorrectionRequest(target, text, finished: false), _voiceStop.Token)).Text;
				try { await WriteDictationTextAsync(target, text, finished: false); }
				catch (Exception error) when (error is ActiveTextService.DictationPositionChangedException or TextAccessBusyException)
				{
					// Windows may still be delivering the previous batch of keystrokes to the editor.
					await Task.Delay(130, _voiceStop.Token);
					if (!_dictation.IsRecording) return;
					await WriteDictationTextAsync(target, text, finished: false);
				}
				_dictationWrittenWords = transcript.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
				SetDictationNotice("");
			}
			catch (OperationCanceledException) when (_voiceStop.IsCancellationRequested) { return; }
			catch (ActiveTextService.DictationPositionChangedException)
			{
				_dictationNeedsCaret = true;
				SetDictationNotice("Жду курсор");
			}
			catch (TextAccessBusyException)
			{
				SetDictationNotice("Жду редактор");
				return;
			}
			catch (Exception error)
			{
				_voiceError = error is InvalidOperationException ? error.Message : "Голосовой ввод прерван.";
				_queuedDictation = null;
				_ = Dispatcher.BeginInvoke(async () =>
				{
					if (_dictation.IsRecording) await HandleVoiceAsync();
				});
				return;
			}
		}
	}

	private void SetDictationNotice(string notice)
	{
		if (_dictationNotice == notice || !_dictation.IsRecording) return;
		_dictationNotice = notice;
		ShowDictation(notice.Length == 0 ? "Слушаю" : notice);
	}

	private static string AfterDictatedWords(string transcript, int words)
	{
		ReadOnlySpan<char> remaining = transcript.AsSpan().Trim();
		for (int i = 0; i < words; i++)
		{
			int space = remaining.IndexOf(' ');
			if (space < 0) return "";
			remaining = remaining[(space + 1)..].TrimStart();
		}
		return remaining.ToString();
	}

	private static CorrectionRequest DictationCorrectionRequest(ActiveTextService.DictationTarget target, string text, bool finished)
	{
		string left = target.Before.TrimEnd(' ', '\t');
		return new CorrectionRequest(text, CorrectionMode.Punctuation, TextLanguage.Russian,
			Conservative: true, IncompleteWord: !finished, SentenceStart: left.Length == 0 || ".!?…\r\n".Contains(left[^1]));
	}

	private async Task WriteDictationTextAsync(ActiveTextService.DictationTarget target, string text, bool finished)
	{
		string previous = _sentDictation;
		_sentDictation = await _activeText.UpdateDictationAsync(target, previous, text, finished, _voiceStop.Token);
		if (_sentDictation != previous)
			Interlocked.Increment(ref _dictationInsertions);
	}

	private void ShowDictation(string title, int hideAfterSeconds = 0, nint editor = 0)
	{
		_dictationIndicator ??= new DictationIndicator();
		_dictationIndicator.Present(title, hideAfterSeconds, editor != 0 ? editor : _dictationTarget?.Window ?? 0);
	}

	private async Task VerifyPackageAsync(string[] args)
	{
		int num = Array.IndexOf(args, "--self-test-report");
		string report = ((num >= 0 && num + 1 < args.Length) ? args[num + 1] : null);
		try
		{
			TsfRegistrationService.SelfTest();
			WindowsLocalCorrectionService engine = new WindowsLocalCorrectionService();
			CorrectionResult result = await engine.CorrectAsync(new CorrectionRequest("Я думаю что завтра", CorrectionMode.Punctuation, TextLanguage.Russian), CancellationToken.None);
			if (result.Text != "Я думаю, что завтра.")
			{
				throw new InvalidOperationException("Ошибка локального движка.");
			}
			if ((await engine.CorrectAsync(new CorrectionRequest("Привеи как дела? Что ты делаещ? Как жтзн? Что токое", CorrectionMode.ErrorsOnly, TextLanguage.Russian, Conservative: true, IncompleteWord: true), CancellationToken.None)).Text != "Привет как дела? Что ты делаешь? Как жизнь? Что такое")
			{
				throw new InvalidOperationException("Не прошла проверка частотного словаря.");
			}
			using NeuralPunctuationService neural = new NeuralPunctuationService(Path.Combine(AppContext.BaseDirectory, "engine", "punctuation"));
			await neural.WarmupAsync();
			if (!neural.IsReady)
			{
				throw new InvalidOperationException("Не подготовлена модель пунктуации: " + neural.LastError);
			}
			if (!(await neural.CorrectAsync(new CorrectionRequest("Я уверен что завтра всё получится если мы будем работать вместе", CorrectionMode.Punctuation, TextLanguage.Russian, Conservative: true), CancellationToken.None)).Text.Contains("уверен, что", StringComparison.Ordinal))
			{
				throw new InvalidOperationException("Не прошла проверка нейропунктуации.");
			}
			MainWindow mainWindow = new MainWindow(new SettingsStore(Path.Combine(Path.GetTempPath(), "TextAssist.SelfTest." + Guid.NewGuid().ToString("N"))), (AssistantSettings _, string _) =>
			{
			}, engine, "Проверка автономного пакета");
			CorrectionWindow correctionWindow = new CorrectionWindow("Я думаю что завтра", CorrectionMode.Punctuation, TextLanguage.Russian, engine, (string _) => Task.CompletedTask, "Проверка пакета");
			((System.Windows.Controls.TextBox)correctionWindow.FindName("Result")).Text = result.Text;
			if (report != null)
			{
				RenderPreview(mainWindow, Path.ChangeExtension(report, ".main.png"), 820, 760);
				mainWindow.OpenSettings();
				RenderPreview(mainWindow, Path.ChangeExtension(report, ".settings.png"), 820, 760);
				RenderPreview(correctionWindow, Path.ChangeExtension(report, ".correction.png"), 740, 700);
				using (var voiceService = new DictationService(Path.Combine(AppContext.BaseDirectory, "engine", "voice", "vosk-model-small-ru-0.22")))
					await voiceService.WarmupAsync();
				InlineHintWindow inlineHintWindow = new InlineHintWindow();
				inlineHintWindow.SetPreviewText("текущий вариант", "предложение", applied: false);
				RenderPreview(inlineHintWindow, Path.ChangeExtension(report, ".hint.png"), 390, 66);
				inlineHintWindow.Close();
				File.WriteAllText(report, JsonSerializer.Serialize(new
				{
					Success = true,
					NativeModule = true,
					LocalEngine = true,
					FrequencySpelling = true,
					NeuralPunctuation = true,
					WpfViews = true,
					VoiceModel = true,
					Runtime = Environment.Version.ToString()
				}));
			}
			Shutdown(0);
		}
		catch (Exception error)
		{
			if (report != null)
			{
				File.WriteAllText(report, JsonSerializer.Serialize(new
				{
					Success = false,
					Error = Friendly(error)
				}));
			}
			Shutdown(1);
		}
	}

	private async Task WriteHealthReportAsync(string[] args)
	{
		int at = Array.IndexOf(args, "--report");
		if (at < 0 || at + 1 >= args.Length)
		{
			Shutdown(1);
			return;
		}
		try
		{
			using CancellationTokenSource timeout = new CancellationTokenSource(4000);
			using JsonDocument jsonDocument = await BackgroundHealthService.ReadAsync(timeout.Token);
			File.WriteAllText(args[at + 1], jsonDocument.RootElement.GetRawText());
			Shutdown(0);
		}
		catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is JsonException)
		{
			File.WriteAllText(args[at + 1], JsonSerializer.Serialize(new
			{
				Success = false,
				Error = ex.Message
			}));
			Shutdown(1);
		}
	}

	private static void RenderPreview(Window window, string path, int width, int height)
	{
		FrameworkElement frameworkElement = (FrameworkElement)window.Content;
		frameworkElement.Measure(new System.Windows.Size(width, height));
		frameworkElement.Arrange(new Rect(0.0, 0.0, width, height));
		frameworkElement.UpdateLayout();
		RenderTargetBitmap renderTargetBitmap = new RenderTargetBitmap(width, height, 96.0, 96.0, PixelFormats.Pbgra32);
		DrawingVisual drawingVisual = new DrawingVisual();
		using (DrawingContext drawingContext = drawingVisual.RenderOpen())
		{
			drawingContext.DrawRectangle(window.Background, null, new Rect(0.0, 0.0, width, height));
		}
		renderTargetBitmap.Render(drawingVisual);
		renderTargetBitmap.Render(frameworkElement);
		PngBitmapEncoder pngBitmapEncoder = new PngBitmapEncoder();
		pngBitmapEncoder.Frames.Add(BitmapFrame.Create(renderTargetBitmap));
		using FileStream stream = File.Create(path);
		pngBitmapEncoder.Save(stream);
	}

	private void CreateTray()
	{
		using Stream stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;
		using Icon icon = new Icon(stream);
		_tray = new NotifyIcon
		{
			Text = "TextAssist · автоматическое исправление",
			Icon = (Icon)icon.Clone(),
			Visible = true
		};
		ContextMenuStrip contextMenuStrip = new ContextMenuStrip();
		contextMenuStrip.Items.Add("Состояние автоисправления", null, (object? _, EventArgs _) =>
		{
			Dispatcher.Invoke(ShowMain);
		});
		contextMenuStrip.Items.Add("Настройки", null, (object? _, EventArgs _) =>
		{
			Dispatcher.Invoke(() =>
			{
				ShowMain(settings: true);
			});
		});
		ToolStripMenuItem pause = new ToolStripMenuItem("Приостановить")
		{
			CheckOnClick = true
		};
		pause.CheckedChanged += (object? _, EventArgs _) =>
		{
			_paused = pause.Checked;
			_tray.Text = (_paused ? "TextAssist · приостановлен" : "TextAssist · автоисправление Word");
			if (_paused)
			{
				_hint?.Dismiss();
			}
		};
		contextMenuStrip.Items.Add(pause);
		contextMenuStrip.Items.Add(new ToolStripSeparator());
		contextMenuStrip.Items.Add("Выход", null, (object? _, EventArgs _) =>
		{
			Dispatcher.Invoke(Shutdown);
		});
		_tray.ContextMenuStrip = contextMenuStrip;
		_tray.DoubleClick += (object? _, EventArgs _) =>
		{
			Dispatcher.Invoke(ShowMain);
		};
		_hotkey.Pressed += async (object? _, EventArgs _) =>
		{
			await HandleHotkeyAsync();
		};
	}

	private void ShowMain()
	{
		ShowMain(settings: false);
	}

	private void ShowMain(bool settings)
	{
		if (_main == null)
		{
			_main = new MainWindow(_store, SaveSettings, _correction, _startupNotice + " " + _store.LoadNotice);
			_main.SetEngineStatus(_grammar?.Status ?? "Проверка готова");
			_main.SetAutomaticStatus(_automaticStatus);
			_main.Closed += (object? _, EventArgs _) =>
			{
				_main = null;
			};
		}
		_main.Show();
		_main.WindowState = WindowState.Normal;
		_main.Activate();
		if (settings)
		{
			_main.OpenSettings();
		}
	}

	private void SaveSettings(AssistantSettings config, string key)
	{
		InputPolicy.ValidateEndpoint(config.LanguageToolEndpoint);
		InputPolicy.ValidateEndpoint(config.AiEndpoint);
		if (config.ManualHotkeyEnabled)
		{
			if (_hotkey.Current != config.Hotkey)
			{
				_hotkey.Register(config.Hotkey);
			}
		}
		else
		{
			_hotkey.Unregister();
		}
		StartupService.SetEnabled(config.StartWithWindows);
		_store.Save(config, key);
		ConfigureVoiceHotkeys(config.VoiceHotkeyEnabled);
		_realtime?.Invalidate();
		_word?.Refresh();
		StartInlineBroker();
		PrepareTsf();
		_startupNotice = "";
		if (_tray != null)
		{
			_tray.Text = (config.InlineEnabled ? "TextAssist · автоисправление" : "TextAssist · приостановлен");
		}
	}

	private void PrepareTsf()
	{
		if (!_store.Settings.InlineEnabled || _paused || _tsfSetupStarted)
		{
			return;
		}
		if (!TsfRegistrationService.SystemModuleInstalled)
		{
			_startupNotice = "Для других редакторов требуется установка системного модуля Windows. В Word работает прямое подключение.";
			return;
		}
		nint foregroundWindow = NativeMethods.GetForegroundWindow();
		ushort language = (ushort)(((IntPtr)NativeMethods.GetKeyboardLayout(NativeMethods.GetWindowThreadProcessId(foregroundWindow, out var _))).ToInt64() & 0xFFFF);
		if ((language != 1033 && language != 1049) || _tsfLanguages.Contains(language))
		{
			return;
		}
		_tsfSetupStarted = true;
		Thread thread = new Thread(() =>
		{
			if (InitializeCom(IntPtr.Zero, 2u) < 0)
			{
				return;
			}
			try
			{
				TsfRegistrationService.Activate();
				Dispatcher.BeginInvoke((Func<bool>)(() => _tsfLanguages.Add(language)));
			}
			catch (InvalidOperationException ex)
			{
				_startupNotice = "Дополнительный модуль TSF недоступен: " + ex.Message;
				Dispatcher.BeginInvoke((Action)(() =>
				{
					_main?.SetStatus(_startupNotice);
				}));
			}
			finally
			{
				UninitializeCom();
				Dispatcher.BeginInvoke((Func<bool>)(() => _tsfSetupStarted = false));
			}
		});
		thread.IsBackground = true;
		thread.Name = "TextAssist.Tsf.Setup";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	[DllImport("ole32.dll", EntryPoint = "CoInitializeEx")]
	private static extern int InitializeCom(nint reserved, uint flags);

	[DllImport("ole32.dll", EntryPoint = "CoUninitialize")]
	private static extern void UninitializeCom();

	private void StartInlineBroker()
	{
		if (_inline != null || !_store.Settings.InlineEnabled)
		{
			return;
		}
		_inline = new InlineBrokerService(_activeText, () => _store.Settings, () => AutomaticPaused, null, _realtime);
		_inline.StatusChanged += (string status) =>
		{
			_automaticStatus = status;
			Dispatcher.BeginInvoke((Action)(() =>
			{
				_main?.SetAutomaticStatus(status);
			}));
		};
		_inline.Start();
	}

	private async Task HandleHotkeyAsync()
	{
		if (_paused || _busy || _popup != null)
		{
			return;
		}
		_busy = true;
		try
		{
			SelectionSnapshot selection = await _activeText.CaptureAsync();
			_popup = new CorrectionWindow(selection.Text, _store.Settings.Mode, _store.Settings.Language, _correction, async (string value) =>
			{
				await _activeText.ReplaceAsync(selection, value);
			}, selection.ProcessName);
			_popup.Closed += (object? _, EventArgs _) =>
			{
				_popup = null;
			};
			_popup.Show();
			_popup.Activate();
		}
		catch (Exception error)
		{
			_startupNotice = Friendly(error);
			_main?.SetStatus(_startupNotice);
			_tray?.ShowBalloonTip(6000, "TextAssist", Friendly(error), ToolTipIcon.Info);
		}
		finally
		{
			_busy = false;
		}
	}

	internal static string Friendly(Exception error)
	{
		if (!(error is OperationCanceledException))
		{
			if (error is InvalidOperationException)
			{
				return error.Message;
			}
			return "Не удалось выполнить операцию. Повторите выделение; при повторной ошибке перезапустите помощник.";
		}
		return "Запрос отменён или истекло время ожидания. Текст не заменён.";
	}

	private void HandleUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		e.Handled = true;
		System.Windows.MessageBox.Show(Friendly(e.Exception), "TextAssist", MessageBoxButton.OK, MessageBoxImage.Exclamation);
	}

	protected override void OnExit(ExitEventArgs e)
	{
		_wait?.Unregister(null);
		_activate?.Dispose();
		_hotkey?.Dispose();
		_voiceHotkey?.Dispose();
		_voiceFallback?.Dispose();
		_voiceStop.Cancel();
		_dictationFocus?.Stop();
		_dictationIndicator?.Close();
		_dictation?.Dispose();
		_exitWait?.Unregister(null);
		_exitRequest?.Dispose();
		_tsfReadyWait?.Unregister(null);
		_tsfReady?.Dispose();
		_tsfLanguageTimer?.Stop();
		if (_tray != null)
		{
			_tray.Visible = false;
			_tray.Icon?.Dispose();
			_tray.ContextMenuStrip?.Dispose();
			_tray.Dispose();
		}
		_health?.Dispose();
		_desktop?.Dispose();
		_word?.Dispose();
		_hint?.Dismiss();
		_hint?.Close();
		_inline?.Dispose();
		_realtime?.Dispose();
		_grammar?.Dispose();
		_http.Dispose();
		_mutex?.Dispose();
		base.OnExit(e);
	}
}
