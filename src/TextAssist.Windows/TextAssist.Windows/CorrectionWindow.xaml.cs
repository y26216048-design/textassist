using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using TextAssist.Core;
using TextAssist.Windows.Services;

namespace TextAssist.Windows;

public partial class CorrectionWindow : Window, IComponentConnector
{
	private readonly ITextCorrectionService _service;

	private readonly Func<string, Task> _apply;

	private CancellationTokenSource? _request;

	private bool _ready;

	private bool _closed;

	private bool _applying;

	public CorrectionWindow(string original, CorrectionMode mode, TextLanguage language, ITextCorrectionService service, Func<string, Task> apply, string source)
	{
		_service = service;
		_apply = apply;
		InitializeComponent();
		WindowAppearance.Apply(this);
		Original.Text = original;
		Source.Text = source;
		Mode.SelectedIndex = (int)mode;
		LanguageChoice.SelectedIndex = (int)language;
		Mode.SelectionChanged += OptionsChanged;
		LanguageChoice.SelectionChanged += OptionsChanged;
		Loaded += async (object _, RoutedEventArgs _) =>
		{
			await RunCheckAsync();
		};
		Closing += (object? _, CancelEventArgs e) =>
		{
			if (_applying)
			{
				e.Cancel = true;
			}
			else
			{
				_closed = true;
				_request?.Cancel();
			}
		};
		Closed += (object? _, EventArgs _) =>
		{
			_request?.Dispose();
		};
		PreviewKeyDown += (object _, KeyEventArgs e) =>
		{
			if (e.Key == Key.Escape && !_applying)
			{
				Close();
				e.Handled = true;
			}
		};
	}

	private void OptionsChanged(object sender, SelectionChangedEventArgs e)
	{
		_request?.Cancel();
		_ready = false;
		ApplyButton.IsEnabled = false;
		DiffButton.IsEnabled = false;
		DiffPanel.Visibility = Visibility.Collapsed;
		DiffButton.Content = "Показать изменения";
		Status.Text = "Режим изменён. Нажмите «Проверить».";
	}

	private async void Check(object sender, RoutedEventArgs e)
	{
		await RunCheckAsync();
	}

	private async Task RunCheckAsync()
	{
		if (_request != null && !CheckButton.IsEnabled)
		{
			return;
		}
		_request?.Dispose();
		_request = new CancellationTokenSource();
		CancellationToken token = _request.Token;
		_ready = false;
		ApplyButton.IsEnabled = false;
		DiffButton.IsEnabled = false;
		CheckButton.IsEnabled = false;
		Mode.IsEnabled = false;
		LanguageChoice.IsEnabled = false;
		Result.IsReadOnly = true;
		Status.Text = "Проверяем выделенный текст…";
		try
		{
			CorrectionResult correctionResult = await _service.CorrectAsync(new CorrectionRequest(Original.Text, (CorrectionMode)Mode.SelectedIndex, (TextLanguage)LanguageChoice.SelectedIndex), token);
			if (!_closed && !token.IsCancellationRequested)
			{
				Result.Text = correctionResult.Text;
				_ready = true;
				Status.Text = correctionResult.Engine + " · " + ((correctionResult.Text == Original.Text) ? "Исправлений не найдено. " : "") + correctionResult.Notice;
				RefreshButtons();
			}
		}
		catch (Exception error)
		{
			if (!_closed)
			{
				Status.Text = App.Friendly(error);
			}
		}
		finally
		{
			if (!_closed)
			{
				CheckButton.IsEnabled = true;
				Mode.IsEnabled = true;
				LanguageChoice.IsEnabled = true;
				Result.IsReadOnly = false;
			}
		}
	}

	private void ResultEdited(object sender, TextChangedEventArgs e)
	{
		if (ApplyButton != null)
		{
			RefreshButtons();
		}
	}

	private void RefreshButtons()
	{
		ApplyButton.IsEnabled = _ready && !string.IsNullOrWhiteSpace(Result.Text) && Result.Text != Original.Text;
		DiffButton.IsEnabled = _ready;
	}

	private async void Apply(object sender, RoutedEventArgs e)
	{
		if (!_ready || _applying)
		{
			return;
		}
		_applying = true;
		ApplyButton.IsEnabled = false;
		CheckButton.IsEnabled = false;
		DiffButton.IsEnabled = false;
		Hide();
		try
		{
			await _apply(Result.Text);
			_applying = false;
			Close();
		}
		catch (Exception error)
		{
			_applying = false;
			Show();
			Activate();
			Status.Text = App.Friendly(error);
			ApplyButton.IsEnabled = false;
			CheckButton.IsEnabled = true;
			DiffButton.IsEnabled = true;
		}
	}

	private void Cancel(object sender, RoutedEventArgs e)
	{
		if (!_applying)
		{
			Close();
		}
	}

	private void ToggleDiff(object sender, RoutedEventArgs e)
	{
		if (DiffPanel.Visibility == Visibility.Visible)
		{
			DiffPanel.Visibility = Visibility.Collapsed;
			DiffButton.Content = "Показать изменения";
			return;
		}
		(DiffPart[], DiffPart[]) tuple = TextDiff.Compare(Original.Text, Result.Text);
		FillDiff(DiffBefore, tuple.Item1, Color.FromRgb(byte.MaxValue, 222, 226), strike: true);
		FillDiff(DiffAfter, tuple.Item2, Color.FromRgb(211, 244, 226), strike: false);
		DiffPanel.Visibility = Visibility.Visible;
		DiffButton.Content = "Вернуться к тексту";
	}

	private static void FillDiff(TextBlock block, IEnumerable<DiffPart> parts, Color color, bool strike)
	{
		block.Inlines.Clear();
		foreach (DiffPart part in parts)
		{
			Run run = new Run(part.Text);
			if (part.Changed)
			{
				run.Background = new SolidColorBrush(color);
				if (strike)
				{
					run.TextDecorations = TextDecorations.Strikethrough;
				}
			}
			block.Inlines.Add(run);
		}
	}
}
