using System.Threading;
using System.Threading.Tasks;

namespace TextAssist.Core;

public interface IInlineSuggestionSource
{
	Task<InlineSuggestion?> SuggestAsync(InlineContext context, CancellationToken cancellationToken);
}
