using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class NeuralPunctuationService(string folder) : ITextCorrectionService, IDisposable
{
	private const string ModelHash = "4EE07D486F76CC0BAA781FC23EC320D626E5B968FEE2BA2FDD1F4144F0928E27";

	private const string TokenizerHash = "3F4935F69EC3015A91A948E8E54E59AA61842DD2391BE0714A6DFA673C7FB2FC";

	private const string LabelsHash = "823F9F1CA3748A1C66431225E7195094699F49412F8F6EF0280E3474580491E4";

	private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

	private readonly Dictionary<CorrectionRequest, CorrectionResult> _cache = new Dictionary<CorrectionRequest, CorrectionResult>();

	private readonly Queue<CorrectionRequest> _order = new Queue<CorrectionRequest>();

	private InferenceSession? _session;

	private Dictionary<string, int> _vocabulary = new Dictionary<string, int>();

	private PunctuationMark[] _marks = Array.Empty<PunctuationMark>();

	private bool _lowercase;

	private volatile bool _ready;

	private volatile bool _disposed;

	private long _runs;

	private long _milliseconds;

	public bool IsReady => _ready;

	public string LastError { get; private set; } = "";

	public object Health => new
	{
		Ready = _ready,
		Runs = Interlocked.Read(in _runs),
		LastMilliseconds = Interlocked.Read(in _milliseconds),
		LastError = LastError
	};

	public async Task WarmupAsync(CancellationToken ct = default(CancellationToken))
	{
		if (_disposed)
		{
			return;
		}
		await _gate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			if (_ready || _disposed)
			{
				return;
			}
			await Task.Run(() =>
			{
				Verify("model.int8.onnx", "4EE07D486F76CC0BAA781FC23EC320D626E5B968FEE2BA2FDD1F4144F0928E27");
				Verify("tokenizer.json", "3F4935F69EC3015A91A948E8E54E59AA61842DD2391BE0714A6DFA673C7FB2FC");
				Verify("id2label.json", "823F9F1CA3748A1C66431225E7195094699F49412F8F6EF0280E3474580491E4");
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "tokenizer.json")));
				JsonElement property = jsonDocument.RootElement.GetProperty("model");
				JsonElement property2 = jsonDocument.RootElement.GetProperty("normalizer");
				if (property.GetProperty("type").GetString() != "WordPiece" || property2.GetProperty("strip_accents").GetBoolean())
				{
					throw new InvalidOperationException("Неподдерживаемый токенизатор пунктуации.");
				}
				_lowercase = property2.GetProperty("lowercase").GetBoolean();
				_vocabulary = property.GetProperty("vocab").EnumerateObject().ToDictionary((JsonProperty x) => x.Name, (JsonProperty x) => x.Value.GetInt32(), StringComparer.Ordinal);
				using JsonDocument jsonDocument2 = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "id2label.json")));
				_marks = (from x in jsonDocument2.RootElement.EnumerateObject()
					orderby int.Parse(x.Name)
					select Decode(x.Value.GetString())).ToArray();
				if (_marks.Length != 33 || !_vocabulary.ContainsKey("[CLS]") || !_vocabulary.ContainsKey("[SEP]") || !_vocabulary.ContainsKey("[UNK]"))
				{
					throw new InvalidOperationException("Повреждены данные пунктуации.");
				}
				OrtEnv.Instance().DisableTelemetryEvents();
				using SessionOptions sessionOptions = new SessionOptions
				{
					IntraOpNumThreads = 2,
					InterOpNumThreads = 1,
					GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
				};
				sessionOptions.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
				sessionOptions.AddSessionConfigEntry("session.inter_op.allow_spinning", "0");
				_session = new InferenceSession(Path.Combine(folder, "model.int8.onnx"), sessionOptions);
				Predict(new CorrectionRequest("Сегодня я думаю что завтра всё получится", CorrectionMode.Punctuation, TextLanguage.Russian, Conservative: true), ct);
				_ready = true;
				LastError = "";
			}, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidOperationException || ex is OnnxRuntimeException || ex is DllNotFoundException || ex is BadImageFormatException || ex is TypeInitializationException) ? true : false)
		{
			LastError = ex.Message;
			_session?.Dispose();
			_session = null;
			_ready = false;
		}
		finally
		{
			_gate.Release();
		}
	}

	private void Verify(string name, string expected)
	{
		using FileStream source = File.OpenRead(Path.Combine(folder, name));
		if (Convert.ToHexString(SHA256.HashData(source)) != expected)
		{
			throw new InvalidOperationException("Не совпала контрольная сумма модели: " + name);
		}
	}

	public async Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken)
	{
		if (_disposed || request.Mode == CorrectionMode.ErrorsOnly || request.Text.Length > 512 || ((request.Language == TextLanguage.Auto) ? LocalCorrectionService.Detect(request.Text) : request.Language) != TextLanguage.Russian)
		{
			return new CorrectionResult(request.Text, "Локальная пунктуация");
		}
		if (!_ready)
		{
			if (request.Conservative)
			{
				return new CorrectionResult(request.Text, "Подготовка нейропунктуации", "", null, IsComplete: false);
			}
			await WarmupAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			if (!_ready)
			{
				return new CorrectionResult(request.Text, "Нейропунктуация недоступна", "", null, IsComplete: false);
			}
		}
		await _gate.WaitAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			if (_disposed || _session == null)
			{
				return new CorrectionResult(request.Text, "Нейропунктуация недоступна", "", null, IsComplete: false);
			}
			if (_cache.TryGetValue(request, out CorrectionResult value))
			{
				return value;
			}
			CorrectionResult correctionResult = await Task.Run(() => Predict(request, cancellationToken), cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
			_cache[request] = correctionResult;
			_order.Enqueue(request);
			while (_order.Count > 4)
			{
				_cache.Remove(_order.Dequeue());
			}
			return correctionResult;
		}
		catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested)
		{
			throw new OperationCanceledException(cancellationToken);
		}
		catch (Exception ex2) when (ex2 is OnnxRuntimeException || ex2 is InvalidOperationException)
		{
			LastError = ex2.Message;
			return new CorrectionResult(request.Text, "Нейропунктуация временно недоступна", "", null, IsComplete: false);
		}
		finally
		{
			_gate.Release();
		}
	}

	private CorrectionResult Predict(CorrectionRequest request, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		PunctuationToken[] array = ConservativePunctuation.Tokens(request.Text);
		if (array.Length < 4 || request.Text.IndexOfAny(new char[3] { '=', '{', '}' }) >= 0)
		{
			return new CorrectionResult(request.Text, "Нейропунктуация");
		}
		List<long> list = new List<long> { _vocabulary["[CLS]"] };
		int[] array2 = new int[array.Length];
		for (int i = 0; i < array.Length; i++)
		{
			array2[i] = list.Count;
			string text = (_lowercase ? array[i].Value.ToLowerInvariant() : array[i].Value);
			List<long> list2 = new List<long>();
			int num = 0;
			if (text.Length > 100)
			{
				list2.Add(_vocabulary["[UNK]"]);
				num = text.Length;
			}
			while (num < text.Length)
			{
				int num2 = text.Length;
				int num3 = -1;
				while (num2 > num)
				{
					string text2 = ((num == 0) ? "" : "##");
					int num4 = num;
					string key = text2 + text.Substring(num4, num2 - num4);
					if (_vocabulary.TryGetValue(key, out var value))
					{
						num3 = value;
						break;
					}
					num2--;
				}
				if (num3 < 0)
				{
					list2.Clear();
					list2.Add(_vocabulary["[UNK]"]);
					break;
				}
				list2.Add(num3);
				num = num2;
			}
			list.AddRange(list2);
			if (list.Count > 510)
			{
				return new CorrectionResult(request.Text, "Нейропунктуация: фрагмент превышает лимит");
			}
		}
		list.Add(_vocabulary["[SEP]"]);
		int[] array3 = new int[2] { 1, list.Count };
		NamedOnnxValue[] inputs = new NamedOnnxValue[3]
		{
			NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(list.ToArray(), array3)),
			NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Enumerable.Repeat(1L, list.Count).ToArray(), array3)),
			NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[list.Count], array3))
		};
		RunOptions run = new RunOptions();
		try
		{
			using (ct.Register(() =>
			{
				run.Terminate = true;
			}))
			{
				long timestamp = Stopwatch.GetTimestamp();
				using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> source = _session.Run(inputs, _session.OutputNames, run);
				Tensor<float> tensor = source.First().AsTensor<float>();
				if (tensor.Rank != 3 || tensor.Dimensions[0] != 1 || tensor.Dimensions[1] != list.Count || tensor.Dimensions[2] != _marks.Length)
				{
					throw new InvalidOperationException("Некорректный ответ модели пунктуации.");
				}
				PunctuationPrediction[] array4 = new PunctuationPrediction[array.Length];
				for (int num5 = 0; num5 < array.Length; num5++)
				{
					int num6 = array2[num5];
					float num7 = float.NegativeInfinity;
					for (int num8 = 0; num8 < _marks.Length; num8++)
					{
						num7 = Math.Max(num7, tensor[new int[3] { 0, num6, num8 }]);
					}
					double[] array5 = new double[6];
					double num9 = 0.0;
					for (int num10 = 0; num10 < _marks.Length; num10++)
					{
						double num11 = Math.Exp(tensor[new int[3] { 0, num6, num10 }] - num7);
						array5[(int)_marks[num10]] += num11;
						num9 += num11;
					}
					int num12 = 0;
					for (int num13 = 1; num13 < array5.Length; num13++)
					{
						if (array5[num13] > array5[num12])
						{
							num12 = num13;
						}
					}
					array4[num5] = new PunctuationPrediction(array[num5].Start, array[num5].Length, (PunctuationMark)num12, array5[num12] / num9);
				}
				Interlocked.Increment(ref _runs);
				Interlocked.Exchange(ref _milliseconds, (long)Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds);
				return new CorrectionResult(ConservativePunctuation.Apply(request, array4), "Нейропунктуация · локально");
			}
		}
		finally
		{
			if (run != null)
			{
				((IDisposable)run).Dispose();
			}
		}
	}

	private static PunctuationMark Decode(string label)
	{
		switch (label.Substring(label.LastIndexOf('_') + 1))
		{
		case "COMMA":
			return PunctuationMark.Comma;
		case "PERIOD":
			return PunctuationMark.Period;
		case "QUESTION":
		case "QUESTIONVOSKL":
			return PunctuationMark.Question;
		case "DVOETOCHIE":
			return PunctuationMark.Colon;
		case "PERIODCOMMA":
			return PunctuationMark.Semicolon;
		default:
			return PunctuationMark.None;
		}
	}

	public void Dispose()
	{
		_disposed = true;
		_gate.Wait();
		try
		{
			_ready = false;
			_session?.Dispose();
			_session = null;
			_cache.Clear();
			_order.Clear();
		}
		finally
		{
			_gate.Release();
		}
	}
}
