using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TextAssist.Windows.Services;

public sealed class BackgroundHealthService(Func<object> snapshot, string? pipeName = null) : IDisposable
{
	private readonly CancellationTokenSource _stop = new CancellationTokenSource();

	private readonly string _name = pipeName ?? PipeName;

	private static string PipeName => "TextAssist.Health.v1." + WindowsIdentity.GetCurrent().User.Value;

	public void Start()
	{
		Task.Run((Func<Task?>)ServeAsync);
	}

	private async Task ServeAsync()
	{
		while (!_stop.IsCancellationRequested)
		{
			try
			{
				using NamedPipeServerStream pipe = new NamedPipeServerStream(_name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
				await pipe.WaitForConnectionAsync(_stop.Token);
				using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
				timeout.CancelAfter(2000);
				byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot());
				if (bytes.Length > 32768)
				{
					throw new InvalidOperationException("Health response exceeds its metadata limit.");
				}
				byte[] array = new byte[4];
				BinaryPrimitives.WriteInt32LittleEndian(array, bytes.Length);
				await pipe.WriteAsync(array, timeout.Token);
				await pipe.WriteAsync(bytes, timeout.Token);
				await pipe.FlushAsync(timeout.Token);
			}
			catch (OperationCanceledException)
			{
				if (_stop.IsCancellationRequested)
				{
					break;
				}
			}
			catch (IOException)
			{
				try
				{
					await Task.Delay(150, _stop.Token);
				}
				catch (OperationCanceledException)
				{
					break;
				}
			}
		}
	}

	public static async Task<JsonDocument> ReadAsync(CancellationToken cancellationToken, string? pipeName = null)
	{
		using NamedPipeClientStream pipe = new NamedPipeClientStream(".", pipeName ?? PipeName, PipeDirection.In, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
		await pipe.ConnectAsync(cancellationToken);
		byte[] header = new byte[4];
		await pipe.ReadExactlyAsync(header, cancellationToken);
		int num = BinaryPrimitives.ReadInt32LittleEndian(header);
		if (num < 2 || num > 32768)
		{
			throw new IOException("Invalid health response length.");
		}
		byte[] bytes = new byte[num];
		await pipe.ReadExactlyAsync(bytes, cancellationToken);
		return JsonDocument.Parse(bytes);
	}

	public void Dispose()
	{
		_stop.Cancel();
	}
}
