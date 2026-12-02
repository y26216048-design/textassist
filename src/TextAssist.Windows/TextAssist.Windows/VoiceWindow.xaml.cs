using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using TextAssist.Core;
using TextAssist.Windows.Services;

namespace TextAssist.Windows;

public partial class VoiceWindow : Window
{
    private readonly DictationService _dictation;
    private readonly EmbeddedGrammarService _grammar;
    private readonly ActiveTextService _active;
    private readonly SelectionSnapshot? _target;
    private readonly CancellationTokenSource _closed = new();
    private readonly DispatcherTimer _limit;
    private bool _busy, _closing;

    public VoiceWindow(DictationService dictation, EmbeddedGrammarService grammar, ActiveTextService active, SelectionSnapshot? target, bool autoStart = true)
    {
        InitializeComponent();
        _dictation = dictation; _grammar = grammar; _active = active; _target = target;
        _limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
        _limit.Tick += async (_, _) => { _limit.Stop(); if (_dictation.IsRecording) await ToggleAsync(); };
        _dictation.TextChanged += UpdateText;
        Transcript.TextChanged += (_, _) => UpdateButtons();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Loaded += async (_, _) => { if (autoStart) await ToggleAsync(); else { Status.Text = "Голосовой ввод готов. Нажмите «Начать запись»."; Record.Content = "Начать запись"; Transcript.IsReadOnly = false; } };
        Closed += (_, _) =>
        {
            _closing = true; _closed.Cancel(); _limit.Stop(); _dictation.TextChanged -= UpdateText;
            if (_dictation.IsRecording) _ = StopAfterCloseAsync();
        };
    }

    private async Task StopAfterCloseAsync() { try { await _dictation.StopAsync(); } catch { } }
    private void UpdateText(string final, string partial)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing || !_dictation.IsRecording) return;
            Transcript.Text = (final + " " + partial).Trim(); Transcript.ScrollToEnd();
        });
    }
    private void UpdateButtons()
    {
        bool ready = !_busy && !_dictation.IsRecording && !string.IsNullOrWhiteSpace(Transcript.Text);
        Copy.IsEnabled = ready; Insert.IsEnabled = ready && _target != null;
        Record.IsEnabled = !_busy;
    }

    public async Task ToggleAsync()
    {
        if (_busy || _closing) return;
        _busy = true; UpdateButtons();
        try
        {
            if (!_dictation.IsRecording)
            {
                Status.Text = "Подготовка микрофона…";
                await _dictation.StartAsync(_closed.Token);
                if (_closing) { await _dictation.StopAsync(); return; }
                Transcript.Text = ""; Transcript.IsReadOnly = true;
                Status.Text = "● Идёт запись. Говорите обычным голосом.";
                Record.Content = "Завершить запись"; _limit.Start();
            }
            else
            {
                _limit.Stop(); Status.Text = "Исправляем текст и пунктуацию…";
                string text = await _dictation.StopAsync();
                if (_closing) return;
                Transcript.IsReadOnly = false; Record.Content = "Начать новую запись";
                if (string.IsNullOrWhiteSpace(text)) { Status.Text = "Речь не распознана. Поднесите микрофон ближе и повторите."; return; }
                Transcript.Text = text;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var request = new CorrectionRequest(text, CorrectionMode.Punctuation, TextLanguage.Russian, Conservative: true);
                string corrected = text;
                try
                {
                    corrected = (await _grammar.Fast.CorrectAsync(request, timeout.Token)).Text;
                    Transcript.Text = corrected;
                    corrected = (await _grammar.Background.CorrectAsync(request with { Text = corrected }, timeout.Token)).Text;
                    Status.Text = _target == null ? "Готово. Текст можно скопировать." : "Готово. Проверьте текст и нажмите «Вставить».";
                }
                catch (OperationCanceledException) when (!_closed.IsCancellationRequested)
                { Status.Text = "Текст готов. Расширенная проверка не успела завершиться."; }
                Transcript.Text = SentenceFinisher.Complete(corrected, TextLanguage.Russian, true);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_closing)
            {
                Status.Text = ex is InvalidOperationException ? ex.Message : "Не удалось завершить запись. Проверьте микрофон и повторите.";
                Transcript.IsReadOnly = false; Record.Content = "Повторить запись";
                try { await _dictation.StopAsync(); } catch { }
            }
        }
        finally { _busy = false; if (!_closing) UpdateButtons(); }
    }

    private async void Record_Click(object sender, RoutedEventArgs e) => await ToggleAsync();
    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { new ClipboardService().WriteText(Transcript.Text); Status.Text = "Текст скопирован."; }
        catch (Exception) { Status.Text = "Буфер обмена занят. Повторите копирование."; }
    }
    private async void Insert_Click(object sender, RoutedEventArgs e)
    {
        if (_target == null || _busy) return;
        _busy = true; UpdateButtons();
        try { await _active.ReplaceAsync(_target, Transcript.Text); Close(); }
        catch (Exception ex) { Status.Text = App.Friendly(ex); Activate(); }
        finally { _busy = false; if (!_closing) UpdateButtons(); }
    }
}
