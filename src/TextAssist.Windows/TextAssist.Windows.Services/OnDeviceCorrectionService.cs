using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TextAssist.Core;

namespace TextAssist.Windows.Services;

public sealed class OnDeviceCorrectionService(string engineRoot) : ITextCorrectionService, IDisposable
{
	private readonly WindowsLocalCorrectionService _spelling = new WindowsLocalCorrectionService();

	private readonly NeuralPunctuationService _punctuation = new NeuralPunctuationService(Path.Combine(engineRoot, "punctuation"));

	public object Health => _punctuation.Health;

	public bool PunctuationReady => _punctuation.IsReady;

	public ITextCorrectionService Spelling => _spelling;

	public Task WarmupAsync(CancellationToken ct = default(CancellationToken))
	{
		return _punctuation.WarmupAsync(ct);
	}

	public async Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken)
	{
		CorrectionResult basic = await _spelling.CorrectAsync(request, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
		return await PunctuateAsync(request, basic, cancellationToken).ConfigureAwait(false);
	}

	public async Task<CorrectionResult> PunctuateAsync(CorrectionRequest request, CorrectionResult basic, CancellationToken cancellationToken)
	{
		CorrectionResult correctionResult = await _punctuation.CorrectAsync(request with
		{
			Text = basic.Text
		}, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
		return basic with
		{
			Text = correctionResult.Text,
			Engine = (_punctuation.IsReady ? "Словарь Windows + нейропунктуация" : basic.Engine),
			Suggestion = ((correctionResult.Text == basic.Text) ? basic.Suggestion : null),
			IsComplete = correctionResult.IsComplete
		};
	}

	public void Dispose()
	{
		_spelling.Dispose();
		_punctuation.Dispose();
	}
}
