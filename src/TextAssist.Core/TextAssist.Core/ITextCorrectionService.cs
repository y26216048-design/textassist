using System.Threading;
using System.Threading.Tasks;

namespace TextAssist.Core;

public interface ITextCorrectionService
{
	Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken cancellationToken);
}
