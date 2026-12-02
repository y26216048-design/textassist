using System;

namespace TextAssist.Windows.Services;

internal sealed class TextAccessBusyException : InvalidOperationException
{
	public TextAccessBusyException()
		: base("Windows ещё отвечает на предыдущий запрос. Подождите.")
	{
	}
}
