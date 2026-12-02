using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class InlineBrokerService(ActiveTextService activeText, Func<AssistantSettings> settings, Func<bool> paused, string? pipeName = null, ITextCorrectionService? engine = null) : IDisposable
{
	public const uint Magic = 827867476u;

	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly InlineCorrectionService _correction = new InlineCorrectionService(engine ?? new WindowsLocalCorrectionService());

	private readonly SemaphoreSlim _clients = new SemaphoreSlim(4, 4);

	private long _recentWindow;

	private long _recentActivity;

	private readonly string _pipeName = pipeName ?? PipeName;

	public static string PipeName => "TextAssist.Inline.v1." + WindowsIdentity.GetCurrent().User.Value;

	public event Action<string>? StatusChanged;

	public bool IsHandlingWindow(nint window)
	{
		if (Interlocked.Read(in _recentWindow) == ((IntPtr)window).ToInt64())
		{
			return Environment.TickCount64 - Interlocked.Read(in _recentActivity) < 2500;
		}
		return false;
	}

	public void Start()
	{
		Task.Run((Func<Task?>)AcceptLoopAsync);
	}

	private async Task AcceptLoopAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			NamedPipeServerStream pipe = null;
			try
			{
				await _clients.WaitAsync(_stop.Token);
				pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
				await pipe.WaitForConnectionAsync(_stop.Token);
				_ = HandleAndCloseAsync(pipe);
				pipe = null;
			}
			catch (OperationCanceledException)
			{
				pipe?.Dispose();
				break;
			}
			catch (IOException)
			{
				pipe?.Dispose();
				_clients.Release();
				await Task.Delay(300, _stop.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
	}

	private async Task HandleAndCloseAsync(NamedPipeServerStream pipe)
	{
		using (pipe)
		{
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
			timeout.CancelAfter(3500);
			try
			{
				CancellationToken ct = timeout.Token;
				byte[] header = new byte[32];
				await pipe.ReadExactlyAsync(header, ct);
				using BinaryReader reader = new BinaryReader(new MemoryStream(header));
				if (reader.ReadUInt32() != 827867476)
				{
					return;
				}
				uint kind = reader.ReadUInt32();
				uint pid = reader.ReadUInt32();
				nint hwnd = new IntPtr(reader.ReadInt64());
				long revision = reader.ReadInt64();
				uint chars = reader.ReadUInt32();
				bool flag = kind - 1 <= 3;
				if (!flag || chars > 512 || ((kind == 1 || kind == 4) && chars != 0) || !GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var processId) || pid != processId)
				{
					return;
				}
				AssistantSettings config = settings();
				bool handledByWord = false;
				if (config.WordAutomatic)
				{
					using Process process = Process.GetProcessById((int)pid);
					handledByWord = process.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase);
				}
				flag = !handledByWord && !paused() && config.InlineEnabled;
				if (flag)
				{
					flag = await activeText.CanProcessAsync(hwnd, checked((int)pid));
				}
				bool allowed = flag;
				if (allowed)
				{
					StatusChanged?.Invoke(kind switch
					{
						4u => "TSF: редактор не предоставил безопасный контекст ввода",
						1u => "TSF: доступ разрешён, ожидаем текстовый контекст",
						_ => "TSF: проверяем текст у курсора",
					});
				}
				else if (!handledByWord)
				{
					StatusChanged?.Invoke("TSF: " + ((paused() || !config.InlineEnabled) ? "проверка приостановлена" : activeText.AuthorizationStatus));
				}
				byte[] bytes = new byte[chars * 2];
				if (bytes.Length != 0)
				{
					await pipe.ReadExactlyAsync(bytes, ct);
				}
				string result = "";
				if (allowed && (kind == 2 || kind == 3))
				{
					Interlocked.Exchange(ref _recentWindow, ((IntPtr)hwnd).ToInt64());
					Interlocked.Exchange(ref _recentActivity, Environment.TickCount64);
					string text = Encoding.Unicode.GetString(bytes);
					result = (await _correction.SuggestAsync(new InlineContext(text, revision, config.Language, config.Mode, kind == 2), ct))?.Replacement ?? "";
					StatusChanged?.Invoke((result.Length > 0) ? "TSF: исправление передано редактору" : "TSF: ожидаем завершение слова или грамматическую проверку");
					allowed = await activeText.CanProcessAsync(hwnd, checked((int)pid));
				}
				if (!allowed)
				{
					result = "";
				}
				using MemoryStream response = new MemoryStream();
				using (BinaryWriter binaryWriter = new BinaryWriter(response, Encoding.Unicode, leaveOpen: true))
				{
					binaryWriter.Write(827867476u);
					bool flag2 = engine is RealtimeCorrectionService realtimeCorrectionService && realtimeCorrectionService.HasPending;
					binaryWriter.Write(allowed ? ((uint)(((!config.InlineAutomatic) ? 1 : 3) | (flag2 ? 4 : 0))) : 0u);
					binaryWriter.Write(revision);
					binaryWriter.Write((uint)result.Length);
					binaryWriter.Write(Encoding.Unicode.GetBytes(result));
				}
				await pipe.WriteAsync(response.ToArray(), ct);
				await pipe.FlushAsync(ct);
			}
			catch (Exception ex) when ((ex is IOException || ex is OperationCanceledException || ex is InvalidOperationException || ex is OverflowException || ex is ArgumentException) ? true : false)
			{
			}
			finally
			{
				_clients.Release();
			}
		}
	}

	public void Dispose()
	{
		_stop.Cancel();
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetNamedPipeClientProcessId(nint pipe, out uint processId);
}
