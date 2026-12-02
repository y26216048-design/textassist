using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class WindowsLocalCorrectionService : ITextCorrectionService, IDisposable
{
	[ComImport]
	[Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISpellCheckerFactory
	{
		IEnumString GetSupportedLanguages();

		[return: MarshalAs(UnmanagedType.Bool)]
		bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string tag);

		ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string tag);
	}

	[ComImport]
	[Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISpellChecker
	{
		[return: MarshalAs(UnmanagedType.LPWStr)]
		string GetLanguageTag();

		IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);

		IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
	}

	[ComImport]
	[Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IEnumSpellingError
	{
		[PreserveSig]
		int Next(out ISpellingError? error);
	}

	[ComImport]
	[Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISpellingError
	{
		uint GetStartIndex();

		uint GetLength();

		int GetCorrectiveAction();

		[return: MarshalAs(UnmanagedType.LPWStr)]
		string GetReplacement();
	}

	private readonly LocalCorrectionService _rules = new LocalCorrectionService();

	private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
	private readonly BlockingCollection<Action> _work = new(1);
	private readonly Thread _worker;
	private ISpellCheckerFactory? _factory;
	private readonly Dictionary<string, ISpellChecker> _checkers = new(StringComparer.Ordinal);
	private volatile bool _disposed;

	public WindowsLocalCorrectionService()
	{
		_worker = new Thread(ProcessWork) { IsBackground = true, Name = "TextAssist.Spelling" };
		_worker.SetApartmentState(ApartmentState.MTA);
		_worker.Start();
	}

	private void ProcessWork()
	{
		try { foreach (var action in _work.GetConsumingEnumerable()) action(); }
		finally { ReleaseCheckers(); }
	}

	private void ReleaseCheckers()
	{
		foreach (var checker in _checkers.Values) Marshal.ReleaseComObject(checker);
		_checkers.Clear();
		if (_factory != null) Marshal.ReleaseComObject(_factory);
		_factory = null;
		_dictionaryCache.Clear();
	}

	private ISpellChecker GetChecker(string tag)
	{
		if (!_checkers.TryGetValue(tag, out var checker))
			_checkers[tag] = checker = _factory.CreateSpellChecker(tag);
		return checker;
	}

	private Task<(string Text, bool Available, string? Suggestion)> QueueCheck(CorrectionRequest request, CancellationToken ct)
	{
		var done = new TaskCompletionSource<(string, bool, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
		_work.Add(() =>
		{
			try
			{
				ct.ThrowIfCancellationRequested();
				if (_disposed) throw new ObjectDisposedException(nameof(WindowsLocalCorrectionService));
				done.TrySetResult(SpellCheck(request, ct));
			}
			catch (OperationCanceledException) { done.TrySetCanceled(ct); }
			catch (Exception error) { done.TrySetException(error); }
		}, ct);
		return done.Task;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_work.CompleteAdding();
	}

	private readonly Dictionary<string, (bool Known, long CheckedAt)> _dictionaryCache = new Dictionary<string, (bool, long)>(StringComparer.Ordinal);

	private long _dictionaryProbes;

	private long _dictionaryCacheHits;

	public long DictionaryProbes => Interlocked.Read(in _dictionaryProbes);

	public long DictionaryCacheHits => Interlocked.Read(in _dictionaryCacheHits);

	public async Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken)
	{
		InputPolicy.Validate(request.Text);
		if (request.Language != TextLanguage.English)
		{
			string text = RussianOrthography.CorrectContextualTypos(request.Text);
			if (text != request.Text && text.Length <= InputPolicy.MaxCharacters)
				request = request with { Text = text };
		}
		await _gate.WaitAsync(cancellationToken);
		try
		{
			(string Text, bool Available, string Suggestion) checkedText = await QueueCheck(request, cancellationToken).ConfigureAwait(false);
			CorrectionResult result = await _rules.CorrectAsync(request with
			{
				Text = checkedText.Text
			}, cancellationToken);
			string text = ((checkedText.Suggestion != null) ? (await _rules.CorrectAsync(request with
			{
				Text = checkedText.Suggestion
			}, cancellationToken)).Text : null);
			string text2 = text;
			return new CorrectionResult(result.Text, checkedText.Available ? "Словарь Windows + локальные правила" : "Локальные правила", (checkedText.Available ? "" : "Словарь Windows для этого языка недоступен. ") + "Пунктуация и грамматика проверяются ограниченным набором правил. Для полной проверки и улучшения формулировок подключите ИИ или LanguageTool.", (text2 == result.Text) ? null : text2);
		}
		finally
		{
			_gate.Release();
		}
	}

	private (string Text, bool Available, string? Suggestion) SpellCheck(CorrectionRequest request, CancellationToken ct)
	{
		var first = SpellCheckLanguage(request, ct);
		// Auto must check each script. A majority-language decision alone misses
		// misspellings in the other half of a bilingual message.
		if (request.Language != TextLanguage.Auto ||
			!Regex.IsMatch(first.Text, "[а-яёА-ЯЁ]") || !Regex.IsMatch(first.Text, "[a-zA-Z]"))
			return first;
		var primary = LocalCorrectionService.Detect(first.Text);
		var second = SpellCheckLanguage(request with
		{
			Text = first.Text,
			Language = primary == TextLanguage.Russian ? TextLanguage.English : TextLanguage.Russian
		}, ct);
		return (second.Text, first.Available || second.Available,
			second.Suggestion ?? (second.Text == first.Text ? first.Suggestion : null));
	}

	private (string Text, bool Available, string? Suggestion) SpellCheckLanguage(CorrectionRequest request, CancellationToken ct)
	{
		TextLanguage language = ((request.Language == TextLanguage.Auto) ? LocalCorrectionService.Detect(request.Text) : request.Language);
		string tag = ((language == TextLanguage.Russian) ? "ru-RU" : "en-US");
		ISpellCheckerFactory spellCheckerFactory = null;
		ISpellChecker checker = null;
		IEnumSpellingError enumSpellingError = null;
		try
		{
			spellCheckerFactory = _factory ??= (ISpellCheckerFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"), throwOnError: true));
			if (request.Language == TextLanguage.Auto)
			{
				request = request with
				{
					Text = RepairKeyboardLayout(request, spellCheckerFactory, ct)
				};
				language = LocalCorrectionService.Detect(request.Text);
				tag = ((language == TextLanguage.Russian) ? "ru-RU" : "en-US");
			}
			if (!spellCheckerFactory.IsSupported(tag))
			{
				return (Text: request.Text, Available: false, Suggestion: null);
			}
			checker = GetChecker(tag);
			string text = ProtectedText.MaskForOffsets(request.Text);
			string tokenPattern = language == TextLanguage.Russian ? "[а-яё]+" : "[a-z]+";
			// Avoid repeated out-of-process checks of unchanged, already accepted words.
			text = Regex.Replace(text, "\\b" + tokenPattern + "\\b", match =>
				_dictionaryCache.TryGetValue(tag + ":" + match.Value, out var known) && known.Known && Environment.TickCount64 - known.CheckedAt < 60000
					? new string('\ufffc', match.Length) : match.Value);
			if (!Regex.IsMatch(text, tokenPattern, RegexOptions.IgnoreCase))
				return (request.Text, true, null);
			enumSpellingError = checker.Check(text);
			var errorRanges = new List<(int Start, int Length)>();
			List<(int, int, string)> list = new List<(int, int, string)>();
			(int, int, string)? tuple = null;
			while (true)
			{
				ct.ThrowIfCancellationRequested();
				int num = enumSpellingError.Next(out ISpellingError error);
				if (num < 0)
				{
					Marshal.ThrowExceptionForHR(num);
				}
				if (num != 0 || error == null)
				{
					break;
				}
				try
				{
					int num2;
					int num3;
					checked
					{
						num2 = (int)error.GetStartIndex();
						num3 = (int)error.GetLength();
					}
					if (num3 == 0 || num2 < 0 || num2 + num3 > request.Text.Length)
					{
						continue;
					}
					string word = request.Text.Substring(num2, num3);
					errorRanges.Add((num2, num3));
					bool flag = language == TextLanguage.Russian && RussianVerbSpelling.IsMalformedEnding(word);
					bool flag2 = TypoHeuristics.HasRepeatedLetter(word);
					bool flag3 = MissingSpaceRepair.HasCommonStart(word);
					bool flag4 = IsSentenceInitial(text, num2, request.SentenceStart);
					if ((!word.All(char.IsLower) && (!(flag4 | flag | flag2 | flag3) || !char.IsUpper(word[0]) || !word.Substring(1).All(char.IsLower))) || word.Length < 3 || word.Length > 40 || (language == TextLanguage.Russian && !Regex.IsMatch(word, "^[а-яё]+$", RegexOptions.IgnoreCase)) || (language == TextLanguage.English && !Regex.IsMatch(word, "^[a-z]+$", RegexOptions.IgnoreCase)))
					{
						continue;
					}
					string text2 = null;
					string text3 = null;
					bool flag5 = false;
					bool flag6 = false;
					string[] suggestions = Array.Empty<string>();
					int correctiveAction = error.GetCorrectiveAction();
					bool flag7 = request.IncompleteWord && num2 + num3 == request.Text.Length;
					switch (correctiveAction)
					{
					case 2:
						text2 = error.GetReplacement();
						break;
					case 1:
					{
						IEnumString enumString = checker.Suggest(word);
						try
						{
							if (request.Conservative)
							{
								string[] array = new string[32];
								nint num4 = Marshal.AllocHGlobal(4);
								try
								{
									enumString.Next(array.Length, array, num4);
									string[] array2 = (from x in array.Take(Math.Clamp(Marshal.ReadInt32(num4), 0, array.Length))
										where !string.IsNullOrWhiteSpace(x) && (!char.IsUpper(x[0]) || KnownWord(x.ToLowerInvariant()))
										select x).ToArray();
									suggestions = array2;
									text2 = TypoHeuristics.Choose(word, array2);
									flag5 = TypoHeuristics.HasCompletion(word, array2);
									text3 = array2.FirstOrDefault((string x) => x != null && TypoHeuristics.CanApplyAtPause(word, x));
								}
								finally
								{
									Marshal.FreeHGlobal(num4);
								}
							}
							else
							{
								string[] array3 = new string[1];
								if (enumString.Next(1, array3, IntPtr.Zero) == 0)
								{
									text2 = array3[0];
								}
							}
						}
						finally
						{
							Marshal.ReleaseComObject(enumString);
						}
						break;
					}
					}
					if (request.Conservative & flag)
					{
						text2 = TypoHeuristics.Choose(word, RussianVerbSpelling.Candidates(word).Where(KnownWord));
					}
					bool flag8 = text2 != null && (TypoHeuristics.IsRepeatedLetterDeletion(word, text2) || RussianVerbSpelling.IsReliableCandidate(word, text2));
					bool flag9 = false;
					if (!flag8 && (!request.Conservative | flag3) && (((text2 == null) | flag3) || text2.Contains(' ')))
					{
						string text4 = MissingSpaceRepair.FindUnique(word, KnownWord, request.Conservative | flag7);
						if (text4 != null)
						{
							text2 = text4;
							flag9 = true;
						}
					}
					if (text2 == null && !flag && request.Conservative && language == TextLanguage.Russian)
					{
						RussianFrequencySpelling shared = RussianFrequencySpelling.Shared;
						flag5 |= flag7 && shared.HasCompletion(word);
						text2 = shared.Choose(word, suggestions, KnownWord);
						flag6 = text2 != null;
					}
					if (text2 != null && char.IsUpper(word[0]))
					{
						text2 = char.ToUpperInvariant(text2[0]) + text2.Substring(1);
					}
					if (!string.IsNullOrWhiteSpace(text2) && (flag9 || text2.All(char.IsLetter)) && Math.Abs(text2.Length - word.Length) <= 2 && ((!flag7 | flag8 | flag9) || (!flag5 && (flag6 ? RussianFrequencySpelling.CanApplyAtPause(word, text2) : TypoHeuristics.CanApplyAtPause(word, text2)))) && ((!request.Conservative | flag9 | flag6) || TypoHeuristics.IsSupportedRepair(word, text2)))
					{
						list.Add((num2, num3, text2));
					}
					else if (text3 != null && !(flag7 & flag5))
					{
						if (char.IsUpper(word[0]))
						{
							text3 = char.ToUpperInvariant(text3[0]) + text3.Substring(1);
						}
						tuple = (num2, num3, text3);
					}
				}
				finally
				{
					Marshal.ReleaseComObject(error);
				}
			}
			foreach (Match token in Regex.Matches(text, "\\b" + tokenPattern + "\\b"))
			{
				if (!errorRanges.Any(error => error.Start < token.Index + token.Length && token.Index < error.Start + error.Length))
				{
					if (_dictionaryCache.Count >= 2048) _dictionaryCache.Clear();
					_dictionaryCache[tag + ":" + token.Value] = (true, Environment.TickCount64);
				}
			}
			return (Text: TextCorrectionService.ApplyReplacements(request.Text, list), Available: true, Suggestion: (!tuple.HasValue) ? null : TextCorrectionService.ApplyReplacements(replacements: list.Append(tuple.GetValueOrDefault()), text: request.Text));
		}
		catch (Exception ex) when (ex is COMException || ex is TypeLoadException)
		{
			ReleaseCheckers();
			return (Text: request.Text, Available: false, Suggestion: null);
		}
		finally
		{
			if (enumSpellingError != null)
			{
				Marshal.ReleaseComObject(enumSpellingError);
			}
		}
		bool KnownWord(string value)
		{
			ct.ThrowIfCancellationRequested();
			string key = tag + ":" + value.ToLowerInvariant();
			long tickCount = Environment.TickCount64;
			if (_dictionaryCache.TryGetValue(key, out (bool, long) value2) && tickCount - value2.Item2 < 60000)
			{
				Interlocked.Increment(ref _dictionaryCacheHits);
				return value2.Item1;
			}
			string text5 = ((language == TextLanguage.English && value == "i") ? "I" : value);
			IEnumSpellingError enumSpellingError2 = null;
			ISpellingError error2 = null;
			try
			{
				enumSpellingError2 = checker.Check(text5);
				Interlocked.Increment(ref _dictionaryProbes);
				int num5 = enumSpellingError2.Next(out error2);
				if (num5 < 0)
				{
					Marshal.ThrowExceptionForHR(num5);
				}
				bool flag10 = num5 != 0;
				if (_dictionaryCache.Count >= 2048)
				{
					_dictionaryCache.Clear();
				}
				_dictionaryCache[key] = (flag10, tickCount);
				return flag10;
			}
			finally
			{
				if (error2 != null)
				{
					Marshal.ReleaseComObject(error2);
				}
				if (enumSpellingError2 != null)
				{
					Marshal.ReleaseComObject(enumSpellingError2);
				}
			}
		}
	}

	private string RepairKeyboardLayout(CorrectionRequest request, ISpellCheckerFactory factory, CancellationToken ct)
	{
		if (!factory.IsSupported("ru-RU") || !factory.IsSupported("en-US"))
		{
			return request.Text;
		}
		ISpellChecker spellChecker = null;
		ISpellChecker spellChecker2 = null;
		try
		{
			spellChecker = GetChecker("ru-RU");
			spellChecker2 = GetChecker("en-US");
			string input = ProtectedText.MaskForOffsets(request.Text);
			List<(int, int, string)> list = new List<(int, int, string)>();
			foreach (Match item in Regex.Matches(input, "(?<![\\p{L}\\p{N}_'’])(?:[a-zA-Z]{3,40}|[а-яёА-ЯЁ]{4,40})(?![\\p{L}\\p{N}_'’])"))
			{
				ct.ThrowIfCancellationRequested();
				if (request.IncompleteWord && item.Index + item.Length == request.Text.Length)
				{
					continue;
				}
				string value = item.Value;
				if (!value.All(char.IsLower) && (!char.IsUpper(value[0]) || !value.Substring(1).All(char.IsLower)))
				{
					continue;
				}
				bool flag = value[0] <= 'z';
				if ((flag && !value.Any((char c) => "aeiouyAEIOUY".Contains(c))) || !Known(flag ? spellChecker2 : spellChecker, value, flag ? "en-US" : "ru-RU"))
				{
					string source = (flag ? "qwertyuiop[]asdfghjkl;'zxcvbnm,.`" : "йцукенгшщзхъфывапролджэячсмитьбюё");
					string target = (flag ? "йцукенгшщзхъфывапролджэячсмитьбюё" : "qwertyuiop[]asdfghjkl;'zxcvbnm,.`");
					string text = new string(value.Select((char c) =>
					{
						int index = source.IndexOf(char.ToLowerInvariant(c));
						char c2 = target[index];
						return (!char.IsUpper(c)) ? c2 : char.ToUpperInvariant(c2);
					}).ToArray());
					if (text.All(char.IsLetter) && (!flag || RussianFrequencySpelling.Shared.IsCommonWord(text)) && Known(flag ? spellChecker : spellChecker2, text, flag ? "ru-RU" : "en-US"))
					{
						list.Add((item.Index, item.Length, text));
					}
				}
			}
			return TextCorrectionService.ApplyReplacements(request.Text, list);
		}
		finally
		{
			// Cached COM interfaces stay on the spelling worker until disposal.
		}
		bool Known(ISpellChecker checker, string word, string dictionaryTag)
		{
			string key = dictionaryTag + ":" + word.ToLowerInvariant();
			long tickCount = Environment.TickCount64;
			if (_dictionaryCache.TryGetValue(key, out (bool, long) value2) && tickCount - value2.Item2 < 60000)
			{
				Interlocked.Increment(ref _dictionaryCacheHits);
				return value2.Item1;
			}
			IEnumSpellingError enumSpellingError = null;
			ISpellingError error = null;
			try
			{
				enumSpellingError = checker.Check(word.ToLowerInvariant());
				Interlocked.Increment(ref _dictionaryProbes);
				int num = enumSpellingError.Next(out error);
				if (num < 0)
				{
					Marshal.ThrowExceptionForHR(num);
				}
				bool flag2 = num != 0;
				if (_dictionaryCache.Count >= 2048)
				{
					_dictionaryCache.Clear();
				}
				_dictionaryCache[key] = (flag2, tickCount);
				return flag2;
			}
			finally
			{
				if (error != null)
				{
					Marshal.ReleaseComObject(error);
				}
				if (enumSpellingError != null)
				{
					Marshal.ReleaseComObject(enumSpellingError);
				}
			}
		}
	}

	private static bool IsSentenceInitial(string text, int start, bool sentenceStart)
	{
		int num = start - 1;
		while (num >= 0 && (char.IsWhiteSpace(text[num]) || "\"«»“”'([{".Contains(text[num])))
		{
			char c = text[num];
			if (c == '\n' || c == '\r')
			{
				return true;
			}
			num--;
		}
		if (num >= 0)
		{
			return ".!?…".Contains(text[num]);
		}
		return sentenceStart;
	}
}
