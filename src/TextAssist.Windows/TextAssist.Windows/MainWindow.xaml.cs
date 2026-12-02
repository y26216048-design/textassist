using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Navigation;
using TextAssist.Core;
using TextAssist.Windows.Services;

namespace TextAssist.Windows;

public partial class MainWindow : Window, IComponentConnector
{
	private readonly SettingsStore _store;

	private readonly Action<AssistantSettings, string> _save;

	private readonly ITextCorrectionService _correction;

	private CancellationTokenSource? _manualRequest;

	private bool _closing;

	public MainWindow(SettingsStore store, Action<AssistantSettings, string> save, ITextCorrectionService correction, string notice)
	{
		_store = store;
		_save = save;
		_correction = correction;
		InitializeComponent();
		WindowAppearance.Apply(this);
		AssistantSettings settings = store.Settings;
		Mode.SelectedIndex = (int)settings.Mode;
		LanguageChoice.SelectedIndex = (int)settings.Language;
		LtEndpoint.Text = settings.LanguageToolEndpoint;
		AiEndpoint.Text = settings.AiEndpoint;
		Model.Text = settings.AiModel;
		ApiKey.Password = store.ReadKey();
		Provider.SelectedIndex = (int)settings.Provider;
		Network.IsChecked = settings.AllowNetwork;
		Autostart.IsChecked = settings.StartWithWindows;
		InlineEnabled.IsChecked = settings.InlineEnabled;
		InlineAutomatic.IsChecked = settings.InlineAutomatic;
		WordAuto.IsChecked = settings.WordAutomatic;
		ManualHotkey.IsChecked = settings.ManualHotkeyEnabled;
		VoiceHotkey.IsChecked = settings.VoiceHotkeyEnabled;
		QuickAuto.IsChecked = settings.InlineEnabled && settings.InlineAutomatic;
		Hotkey.SelectedIndex = Array.IndexOf(new string[3] { "Alt+Space", "Ctrl+Alt+Space", "Ctrl+Shift+F9" }, settings.Hotkey);
		Exclusions.Text = string.Join(Environment.NewLine, settings.ExcludedApps);
		ShortcutHint.Text = settings.Hotkey + "  ·  выделить → проверить → применить";
		Info.Text = (string.IsNullOrWhiteSpace(notice) ? "Приложение работает в фоне. Закрытие этого окна оставляет помощник в трее; команда «Выход» завершает работу." : notice.Trim());
		Closed += (object? _, EventArgs _) =>
		{
			_closing = true;
			_manualRequest?.Cancel();
		};
	}

	public void OpenSettings()
	{
		Tabs.SelectedIndex = 2;
	}

	public void SetStatus(string status)
	{
		Info.Text = status;
	}

	public void SetEngineStatus(string status)
	{
		EngineStatus.Text = status;
	}

	public void SetAutomaticStatus(string status)
	{
		AutomaticStatus.Text = status;
	}

	private void ToggleAutomatic(object sender, RoutedEventArgs e)
	{
		InlineEnabled.IsChecked = QuickAuto.IsChecked;
		InlineAutomatic.IsChecked = QuickAuto.IsChecked;
		Save(sender, e);
		AutomaticStatus.Text = ((QuickAuto.IsChecked == true) ? "Автоисправление включено. Откройте Word и печатайте." : "Автоисправление выключено");
	}

	private void ProviderChanged(object sender, SelectionChangedEventArgs e)
	{
		if (LtPanel != null && AiPanel != null)
		{
			LtPanel.Visibility = ((Provider.SelectedIndex != 1) ? Visibility.Collapsed : Visibility.Visible);
			AiPanel.Visibility = ((Provider.SelectedIndex != 2) ? Visibility.Collapsed : Visibility.Visible);
			TextBlock providerInfo = ProviderInfo;
			providerInfo.Text = Provider.SelectedIndex switch
			{
				1 => "Укажите свой сервер LanguageTool. Бесплатный публичный API не предназначен для автоматических запросов; приложение его не использует по умолчанию.",
				2 => "Полная проверка и улучшение формулировок. Нужен работающий API с поддержкой JSON-ответов; стоимость и обработка данных зависят от провайдера.",
				_ => "Входит в установку. Проверяет орфографию, грамматику и пунктуацию прямо на компьютере. Ключ, адрес сервера и подключение к интернету не нужны.",
			};
		}
	}

	private void Save(object sender, RoutedEventArgs e)
	{
		try
		{
			if (Mode.SelectedIndex < 0 || LanguageChoice.SelectedIndex < 0 || Provider.SelectedIndex < 0 || Hotkey.SelectedIndex < 0)
			{
				throw new InvalidOperationException("Выберите режим, язык, движок и горячую клавишу.");
			}
			if (Provider.SelectedIndex == 2 && string.IsNullOrWhiteSpace(Model.Text))
			{
				throw new InvalidOperationException("Укажите модель ИИ.");
			}
			AssistantSettings assistantSettings = new AssistantSettings();
			assistantSettings.Mode = (CorrectionMode)Mode.SelectedIndex;
			assistantSettings.Language = (TextLanguage)LanguageChoice.SelectedIndex;
			assistantSettings.Provider = (CorrectionProvider)Provider.SelectedIndex;
			assistantSettings.LanguageToolEndpoint = LtEndpoint.Text.Trim();
			assistantSettings.AiEndpoint = AiEndpoint.Text.Trim();
			assistantSettings.AiModel = Model.Text.Trim();
			assistantSettings.AllowNetwork = Network.IsChecked == true;
			assistantSettings.StartWithWindows = Autostart.IsChecked == true;
			assistantSettings.InlineEnabled = InlineEnabled.IsChecked == true;
			assistantSettings.InlineAutomatic = InlineAutomatic.IsChecked == true;
			assistantSettings.WordAutomatic = WordAuto.IsChecked == true;
			assistantSettings.ManualHotkeyEnabled = ManualHotkey.IsChecked == true;
			assistantSettings.VoiceHotkeyEnabled = VoiceHotkey.IsChecked == true;
			assistantSettings.DesktopAutomatic = _store.Settings.DesktopAutomatic;
			assistantSettings.Hotkey = ((ComboBoxItem)Hotkey.SelectedItem).Content.ToString();
			assistantSettings.ExcludedApps = Exclusions.Text.Split(new char[2] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			AssistantSettings assistantSettings2 = assistantSettings;
			_save(assistantSettings2, ApiKey.Password);
			SaveStatus.Text = "Настройки сохранены.";
			QuickAuto.IsChecked = assistantSettings2.InlineEnabled && assistantSettings2.InlineAutomatic;
			ShortcutHint.Text = assistantSettings2.Hotkey + "  ·  выделить → проверить → применить";
		}
		catch (Exception error)
		{
			SaveStatus.Text = App.Friendly(error);
		}
	}

	private async void TryCorrection(object sender, RoutedEventArgs e)
	{
		_manualRequest?.Cancel();
		_manualRequest?.Dispose();
		_manualRequest = new CancellationTokenSource();
		CancellationToken token = _manualRequest.Token;
		try
		{
			InputPolicy.Validate(Sample.Text);
			ManualCheck.IsEnabled = false;
			CopyButton.IsEnabled = false;
			ManualStatus.Text = "Проверяем…";
			string original = Sample.Text;
			CorrectionResult correctionResult = await _correction.CorrectAsync(new CorrectionRequest(original, _store.Settings.Mode, _store.Settings.Language), token);
			if (!_closing && !token.IsCancellationRequested && !(Sample.Text != original))
			{
				Output.Text = correctionResult.Text;
				CopyButton.IsEnabled = true;
				ManualStatus.Text = ((correctionResult.Text == original) ? "Ошибок не найдено" : "Готово");
				Info.Text = correctionResult.Engine + " · " + correctionResult.Notice;
			}
		}
		catch (Exception error)
		{
			if (!_closing)
			{
				ManualStatus.Text = App.Friendly(error);
			}
		}
		finally
		{
			if (!_closing)
			{
				ManualCheck.IsEnabled = true;
			}
		}
	}

	private void InputChanged(object sender, TextChangedEventArgs e)
	{
		_manualRequest?.Cancel();
		if (CopyButton != null)
		{
			CopyButton.IsEnabled = false;
		}
	}

	private void PasteInput(object sender, RoutedEventArgs e)
	{
		try
		{
			if (Clipboard.ContainsText())
			{
				Sample.Text = Clipboard.GetText();
			}
			Sample.Focus();
		}
		catch (Exception)
		{
			ManualStatus.Text = "Буфер обмена занят. Попробуйте Ctrl+V в поле текста.";
		}
	}

	private void CopyOutput(object sender, RoutedEventArgs e)
	{
		try
		{
			Clipboard.SetText(Output.Text);
			ManualStatus.Text = "Результат скопирован";
		}
		catch (Exception)
		{
			ManualStatus.Text = "Буфер обмена занят. Попробуйте ещё раз.";
		}
	}

	private void ToTray(object sender, RoutedEventArgs e)
	{
		Close();
	}

	private async void InstallTsf(object sender, RoutedEventArgs e)
	{
		try
		{
			await TsfRegistrationService.InstallSystemAsync();
			TsfStatus.Text = "Системный модуль установлен. Профиль подключается автоматически; совместимость редактора проверяется отдельно.";
		}
		catch (Exception error)
		{
			TsfStatus.Text = App.Friendly(error);
		}
	}

	private void ActivateTsf(object sender, RoutedEventArgs e)
	{
		try
		{
			if (!_store.Settings.InlineEnabled)
			{
				throw new InvalidOperationException("Включите Inline Assistant и сохраните настройки.");
			}
			TsfRegistrationService.Activate();
			TsfStatus.Text = "Windows приняла запрос активации. Проверьте набор в тестовом документе; совместимость этого редактора ещё не подтверждена.";
		}
		catch (Exception error)
		{
			TsfStatus.Text = App.Friendly(error);
		}
	}

	private async void UninstallTsf(object sender, RoutedEventArgs e)
	{
		try
		{
			await TsfRegistrationService.UninstallSystemAsync();
			TsfStatus.Text = "Регистрация TSF удалена. Перезапустите редакторы, чтобы выгрузить DLL. Автоисправление Word остаётся доступным.";
		}
		catch (Exception error)
		{
			TsfStatus.Text = App.Friendly(error);
		}
	}

	private void Navigate(object sender, RequestNavigateEventArgs e)
	{
		Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri)
		{
			UseShellExecute = true
		});
		e.Handled = true;
	}
}
