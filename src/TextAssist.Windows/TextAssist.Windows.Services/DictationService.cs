using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using NAudio.Wave;
using Vosk;

namespace TextAssist.Windows.Services;

/// <summary>Local streaming Russian dictation. Audio is held in bounded memory only.</summary>
public sealed class DictationService(string modelFolder) : IDisposable
{
    private readonly object _modelGate = new();
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Task<Model>? _model;
    private WaveInEvent? _microphone;
    private Channel<byte[]>? _audio;
    private Task<string>? _recognition;
    private volatile bool _disposed;
    public bool IsRecording { get; private set; }
    public bool IsReady => _model?.IsCompletedSuccessfully == true;
    public string LastError { get; private set; } = "";
    public event Action<string, string>? TextChanged;
    public event Action? RecognitionEnded;

    public Task WarmupAsync(CancellationToken ct = default) => GetModelAsync().WaitAsync(ct);

    private Task<Model> GetModelAsync()
    {
        lock (_modelGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_model == null || _model.IsFaulted)
                _model = Task.Run(() =>
                {
                    if (!File.Exists(Path.Combine(modelFolder, "am", "final.mdl")))
                        throw new InvalidOperationException("Не найдена модель голосового ввода. Запустите prepare-voice.ps1 рядом с проектом.");
                    Vosk.Vosk.SetLogLevel(-1);
                    return new Model(modelFolder);
                });
            return _model;
        }
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _sessionGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRecording) return;
            var model = await GetModelAsync().WaitAsync(ct).ConfigureAwait(false);
            ObjectDisposedException.ThrowIf(_disposed, this);
            ct.ThrowIfCancellationRequested();
            if (WaveIn.DeviceCount == 0) throw new InvalidOperationException("Микрофон не найден. Подключите микрофон и повторите запись.");
            LastError = "";
            var audio = _audio = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(64)
            { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
            var microphone = _microphone = new WaveInEvent
            { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 100, NumberOfBuffers = 3 };
            _recognition = Task.Run(async () =>
            {
                try { return await RecognizeAsync(model, audio.Reader, _lifetime.Token).ConfigureAwait(false); }
                finally { RecognitionEnded?.Invoke(); }
            });
            microphone.DataAvailable += (_, e) =>
            {
                var bytes = new byte[e.BytesRecorded];
                Buffer.BlockCopy(e.Buffer, 0, bytes, 0, bytes.Length);
                if (!audio.Writer.TryWrite(bytes))
                {
                    LastError = "Распознавание не успевает за записью. Завершите фразу и начните новую.";
                    audio.Writer.TryComplete(new IOException(LastError));
                    _ = Task.Run(microphone.StopRecording);
                }
            };
            microphone.RecordingStopped += (_, e) => audio.Writer.TryComplete(e.Exception);
            try { microphone.StartRecording(); IsRecording = true; }
            catch
            {
                audio.Writer.TryComplete(); microphone.Dispose(); _microphone = null;
                throw new InvalidOperationException("Не удалось открыть микрофон. Проверьте подключение и разрешение микрофона для настольных приложений.");
            }
        }
        finally { _sessionGate.Release(); }
    }

    public async Task<string> StopAsync()
    {
        await _sessionGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var microphone = _microphone;
            if (microphone == null) return "";
            IsRecording = false;
            microphone.StopRecording();
            try { return await _recognition.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
            finally { microphone.Dispose(); _microphone = null; _audio?.Writer.TryComplete(); }
        }
        finally { _sessionGate.Release(); }
    }

    private async Task<string> RecognizeAsync(Model model, ChannelReader<byte[]> audio, CancellationToken ct)
    {
        using var recognizer = new VoskRecognizer(model, 16000);
        var text = new StringBuilder();
        string previous = "";
        await foreach (var bytes in audio.ReadAllAsync(ct).ConfigureAwait(false))
        {
            bool complete = recognizer.AcceptWaveform(bytes, bytes.Length);
            string value = ReadText(complete ? recognizer.Result() : recognizer.PartialResult(), complete ? "text" : "partial");
            if (complete && value.Length != 0) { if (text.Length != 0) text.Append(' '); text.Append(value); }
            string partial = complete ? "" : value;
            string current = text + "|" + partial;
            if (current != previous) { previous = current; TextChanged?.Invoke(text.ToString(), partial); }
            if (text.Length + partial.Length > 7800)
            {
                _ = Task.Run(() => _microphone?.StopRecording());
                break;
            }
        }
        string final = ReadText(recognizer.FinalResult(), "text");
        if (final.Length != 0) { if (text.Length != 0) text.Append(' '); text.Append(final); }
        return text.ToString();
    }

    public async Task<string> TranscribeWaveAsync(string wavePath, CancellationToken ct = default)
    {
        var model = await GetModelAsync().WaitAsync(ct).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            using var wave = new WaveFileReader(wavePath);
            if (wave.WaveFormat.SampleRate != 16000 || wave.WaveFormat.Channels != 1 || wave.WaveFormat.BitsPerSample != 16 || wave.WaveFormat.Encoding != WaveFormatEncoding.Pcm)
                throw new InvalidOperationException("Ожидается WAV PCM 16 kHz, 16 bit, mono.");
            using var recognizer = new VoskRecognizer(model, 16000);
            var text = new StringBuilder(); var buffer = new byte[3200]; int count;
            while ((count = wave.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (recognizer.AcceptWaveform(buffer, count)) text.Append(ReadText(recognizer.Result(), "text")).Append(' ');
            }
            return text.Append(ReadText(recognizer.FinalResult(), "text")).ToString().Trim();
        }, ct).ConfigureAwait(false);
    }

    public static string ReadText(string json, string property)
    {
        using var result = JsonDocument.Parse(json);
        return result.RootElement.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    }

    public void Dispose()
    {
        lock (_modelGate)
        {
            if (_disposed) return;
            _disposed = true; _lifetime.Cancel();
            _microphone?.StopRecording(); _microphone?.Dispose(); _audio?.Writer.TryComplete(); IsRecording = false;
            var model = _model; var recognition = _recognition;
            if (model != null) _ = Task.Run(async () =>
            {
                try { if (recognition != null) await recognition.ConfigureAwait(false); } catch { }
                try { (await model.ConfigureAwait(false)).Dispose(); } catch { }
            });
        }
    }
}
