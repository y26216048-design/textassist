using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class EmbeddedGrammarService : ITextCorrectionService, IDisposable
{
	private readonly string _engineRoot;

	private readonly OnDeviceCorrectionService _local;

	private readonly HttpClient _http = new HttpClient(new HttpClientHandler
	{
		AllowAutoRedirect = false
	})
	{
		Timeout = TimeSpan.FromSeconds(40.0),
		MaxResponseContentBufferSize = 1048576L
	};

	private readonly SemaphoreSlim _startGate = new SemaphoreSlim(1, 1);

	private readonly SemaphoreSlim _checkGate = new SemaphoreSlim(1, 1);

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private Process? _process;

	private ChildProcessJob? _job;

	private AssistantSettings? _endpoint;

	public ITextCorrectionService Local => _local;

	public ITextCorrectionService Fast => _local.Spelling;

	public ITextCorrectionService Background => new PrecheckedService(this);

	private sealed class PrecheckedService(EmbeddedGrammarService owner) : ITextCorrectionService
	{
		public Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken ct)
			=> owner.CorrectCoreAsync(request, ct, prechecked: true);
	}

	public object PunctuationHealth => _local.Health;

	public string Status { get; private set; } = "Подготовка встроенной проверки…";

	public string LastError { get; private set; } = "";

	public event Action<string>? StatusChanged;

	public EmbeddedGrammarService(string? root = null)
	{
		_engineRoot = root ?? Path.Combine(AppContext.BaseDirectory, "engine");
		_local = new OnDeviceCorrectionService(_engineRoot);
	}

	private void SetStatus(string text)
	{
		Status = text;
		StatusChanged?.Invoke(text);
	}

	public async Task WarmupAsync(CancellationToken cancellationToken = default(CancellationToken))
	{
		_ = 1;
		try
		{
			await _local.WarmupAsync(cancellationToken);
			SetStatus(_local.PunctuationReady ? "Локальная нейропунктуация готова" : "Модель пунктуации недоступна · готовим грамматические правила");
			await EnsureStartedAsync(cancellationToken);
		}
		catch (Exception ex)
		{
			LastError = ex.Message;
			SetStatus("Базовая проверка готова · расширенный движок недоступен");
		}
	}

	private async Task EnsureStartedAsync(CancellationToken ct)
	{
		using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
		CancellationToken token = linked.Token;
		await _startGate.WaitAsync(token);
		try
		{
			Process process = _process;
			if (process != null && !process.HasExited && _endpoint != null)
			{
				return;
			}
			string text = Path.Combine(_engineRoot, "java", "bin", "java.exe");
			string text2 = Path.Combine(_engineRoot, "languagetool");
			string text3 = Path.Combine(text2, "languagetool-server.jar");
			if (!File.Exists(text) || !File.Exists(text3))
			{
				throw new InvalidOperationException("Встроенный движок не установлен.");
			}
			SetStatus("Готовим словари русского и английского…");
			_job?.Dispose();
			_process?.Dispose();
			_endpoint = null;
			TcpListener tcpListener = new TcpListener(IPAddress.Loopback, 0);
			tcpListener.Start();
			int port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
			tcpListener.Stop();
			ProcessStartInfo processStartInfo = new ProcessStartInfo(text)
			{
				WorkingDirectory = text2,
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			string[] array = new string[9]
			{
				"-Xms64m",
				"-Xmx768m",
				"-Djava.awt.headless=true",
				"-Dfile.encoding=UTF-8",
				"-cp",
				text3,
				"org.languagetool.server.HTTPServer",
				"--port",
				port.ToString(CultureInfo.InvariantCulture)
			};
			foreach (string item in array)
			{
				processStartInfo.ArgumentList.Add(item);
			}
			_process = Process.Start(processStartInfo) ?? throw new InvalidOperationException("Не удалось запустить встроенный движок.");
			try
			{
				_job = new ChildProcessJob(_process);
			}
			catch
			{
				if (!_process.HasExited)
				{
					_process.Kill(entireProcessTree: true);
				}
				throw;
			}
			_ = _process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, _stop.Token);
			_ = _process.StandardError.BaseStream.CopyToAsync(Stream.Null, _stop.Token);
			string url = $"http://127.0.0.1:{port}/v2/";
			bool ready = false;
			for (int attempt = 0; attempt < 150; attempt++)
			{
				token.ThrowIfCancellationRequested();
				if (_process.HasExited)
				{
					throw new InvalidOperationException("Встроенный движок завершился при запуске.");
				}
				try
				{
					using HttpResponseMessage httpResponseMessage = await _http.GetAsync(url + "languages", token);
					if (httpResponseMessage.IsSuccessStatusCode)
					{
						ready = true;
						break;
					}
				}
				catch (HttpRequestException)
				{
				}
				await Task.Delay(200, token);
			}
			if (!ready)
			{
				throw new InvalidOperationException("Встроенный движок не успел подготовиться.");
			}
			AssistantSettings config = new AssistantSettings
			{
				Provider = CorrectionProvider.LanguageTool,
				LanguageToolEndpoint = url + "check",
				AllowNetwork = true
			};
			TextCorrectionService service = new TextCorrectionService(_http, () => config, () => "");
			await service.CorrectAsync(new CorrectionRequest("Текст.", CorrectionMode.Punctuation, TextLanguage.Russian), token);
			await service.CorrectAsync(new CorrectionRequest("Text.", CorrectionMode.Punctuation, TextLanguage.English), token);
			_endpoint = config;
			SetStatus(_local.PunctuationReady ? "Словарь, нейропунктуация и грамматика готовы" : "Словарь и грамматика готовы · нейропунктуация недоступна");
			LastError = "";
		}
		finally
		{
			_startGate.Release();
		}
	}

	public async Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken)
		=> await CorrectCoreAsync(request, cancellationToken, prechecked: false).ConfigureAwait(false);

	private async Task<CorrectionResult> CorrectCoreAsync(CorrectionRequest request, CancellationToken cancellationToken, bool prechecked)
	{
		InputPolicy.Validate(request.Text);
		CorrectionResult basic = prechecked
			? await _local.PunctuateAsync(request, new CorrectionResult(request.Text, "Словарь Windows + локальные правила"), cancellationToken)
			: await _local.CorrectAsync(request, cancellationToken);
		if (request.Conservative && _endpoint == null)
		{
			return basic with
			{
				IsComplete = false
			};
		}
		await _checkGate.WaitAsync(cancellationToken);
		try
		{
			await EnsureStartedAsync(cancellationToken);
			AssistantSettings config = _endpoint;
			TextLanguage language = ((request.Language == TextLanguage.Auto) ? LocalCorrectionService.Detect(request.Text) : request.Language);
			TextCorrectionService client = new TextCorrectionService(_http, () => config, () => "");
			CorrectionResult correctionResult = await client.CorrectAsync(request with
			{
				Text = basic.Text,
				Language = language
			}, cancellationToken);
			if (request.Conservative)
			{
				return correctionResult with
				{
					Engine = "Встроенная проверка",
					Suggestion = ((correctionResult.Text == basic.Text) ? basic.Suggestion : null)
				};
			}
			if (correctionResult.Text != basic.Text)
			{
				correctionResult = await client.CorrectAsync(request with
				{
					Text = correctionResult.Text,
					Language = language
				}, cancellationToken);
			}
			CorrectionResult correctionResult2 = await _local.CorrectAsync(request with
			{
				Text = correctionResult.Text
			}, cancellationToken);
			return new CorrectionResult(correctionResult2.Text, "Встроенная проверка", (request.Mode == CorrectionMode.Improve) ? "Исправлены найденные ошибки и доступные стилистические замечания. Проверьте, что смысл сохранён." : "Орфография, грамматика и пунктуация проверены на вашем компьютере.", correctionResult2.Suggestion ?? ((correctionResult2.Text == basic.Text) ? basic.Suggestion : null));
		}
		catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is InvalidOperationException)
		{
			LastError = ex.Message;
			SetStatus("Базовая проверка готова · расширенный движок недоступен");
			return basic with
			{
				Notice = "Сейчас доступна базовая проверка. Расширенная проверка будет повторена в фоне.",
				IsComplete = false
			};
		}
		finally
		{
			_checkGate.Release();
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
		_job?.Dispose();
		try
		{
			Process process = _process;
			if (process != null && !process.HasExited)
			{
				_process.Kill(entireProcessTree: true);
			}
		}
		catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
		{
		}
		_process?.Dispose();
		_local.Dispose();
		_http.Dispose();
	}
}
