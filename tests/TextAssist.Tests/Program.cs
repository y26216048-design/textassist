using System.Diagnostics;
using System.IO;
using System.Text.Json;
using TextAssist.Core;
using TextAssist.Windows.Services;

var results = new List<object>();
int passed = 0, failed = 0;
async Task Test(string name, Func<Task> run)
{
    try { await run(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}
void Equal(string expected, string actual)
{
    if (expected != actual) throw new Exception($"Expected <{expected}>, received <{actual}>");
}
void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
CorrectionRequest Request(string text, TextLanguage lang = TextLanguage.Russian, bool pause = false)
    => new(text, CorrectionMode.ErrorsOnly, lang, Conservative: true, IncompleteWord: pause);
using var spelling = new WindowsLocalCorrectionService();
var rules = new LocalCorrectionService();
var cases = new (string Before, string After)[]
{
    ("Привеи как дела? Что ты делаещ? Как жтзн? Что токое", "Привет как дела? Что ты делаешь? Как жизнь? Что такое"),
    ("Библиатека сегодня открыта", "Библиотека сегодня открыта"),
    ("ты не хочеш ждать", "ты не хочешь ждать"),
    ("ты пишеш письмо", "ты пишешь письмо"),
    ("ты идеш домой", "ты идешь домой"),
    ("ты обясниш задачу", "ты объяснишь задачу"),
    ("ты занимаешся делом", "ты занимаешься делом"),
    ("Приветт", "Привет"),
    ("пожалуста", "пожалуйста"),
    ("спосибо", "спасибо"),
    ("извените", "извините"),
    ("я севодня дома", "я сегодня дома"),
    ("я прийду завтра", "я приду завтра"),
    ("говорить по русски", "говорить по-русски"),
    ("что нибудь", "что-нибудь"),
    ("кое кто пришёл", "кое-кто пришёл"),
    ("по моему мнению", "по моему мнению"),
    ("по русскому языку", "по русскому языку"),
    ("кое с кем", "кое с кем"),
    ("Наверно завтра", "Наверно завтра"),
    ("наверно", "наверно"),
    ("целься", "целься"),
    ("Он занимается", "Он занимается"),
    ("Анна и Николай", "Анна и Николай"),
    ("API HTTP SQL", "API HTTP SQL"),
    ("C:\\спосибо\\пожалуста\\file.txt", "C:\\спосибо\\пожалуста\\file.txt"),
    ("D:/спосибо/превет/data.yaml", "D:/спосибо/превет/data.yaml"),
    ("\\\\server\\спосибо\\пожалуста.txt", "\\\\server\\спосибо\\пожалуста.txt"),
    ("спосибо_пожалуста", "спосибо_пожалуста"),
    ("https://example.com/спосибо/пожалуста", "https://example.com/спосибо/пожалуста"),
    ("спосибо@example.com", "спосибо@example.com"),
    ("`пожалуста спосибо`", "`пожалуста спосибо`"),
    ("```пожалуста спосибо```", "```пожалуста спосибо```"),
    ("спосибо.py", "спосибо.py"),
    ("версия 1.23.2", "версия 1.23.2"),
    ("12:30", "12:30")
};
foreach (var (before, after) in cases)
    await Test($"spelling {before}", async () => Equal(after, (await spelling.CorrectAsync(Request(before), default)).Text));
foreach (var (before, after) in new[]
{
    ("Я севодня проверяю teh adress", "Я сегодня проверяю the address"),
    ("Please recieve this message спосибо", "Please receive this message спасибо"),
    ("Я пишу тебе becuase tomorrow", "Я пишу тебе because tomorrow"),
    ("The message contains a lot of text пожалуста", "The message contains a lot of text пожалуйста")
})
    await Test($"mixed {before}", async () => Equal(after, (await spelling.CorrectAsync(Request(before, TextLanguage.Auto), default)).Text));
foreach (var (before, after) in new[] { ("teh adress", "the address"), ("recieve", "receive"), ("definately", "definitely"), ("seperate", "separate"), ("tomorow", "tomorrow") })
    await Test($"English {before}", async () => Equal(after, (await spelling.CorrectAsync(Request(before, TextLanguage.English), default)).Text));
foreach (string unfinished in new[] { "занимае", "библиоте", "универси" })
    await Test($"unfinished {unfinished}", async () => Equal(unfinished, (await spelling.CorrectAsync(Request(unfinished, pause: true), default)).Text));
await Test("protected offsets and roundtrip", () =>
{
    string source = "превет C:\\превет\\data.json спосибо@example.com `спосибо`";
    var masked = ProtectedText.Mask(source);
    Equal(source, ProtectedText.Restore(masked.Masked, masked.Values));
    Check(ProtectedText.MaskForOffsets(source).Length == source.Length, "Offsets changed");
    return Task.CompletedTask;
});
await Test("punctuation without terminal period while typing", async () =>
    Equal("Я думаю, что завтра", (await rules.CorrectAsync(new("я думаю что завтра", CorrectionMode.Punctuation, TextLanguage.Russian, true), default)).Text));
foreach (string uri in new[] { "file:///C:/mydata/спосибо.txt", "ftp://example.com/пожалуста", "wss://example.org/teh", "custom+app://open/спосибо" })
    await Test($"URI preserved {uri}", async () => Equal(uri, (await rules.CorrectAsync(new(uri, CorrectionMode.Punctuation, TextLanguage.Auto, true), default)).Text));
await Test("language detection ignores long URL", () =>
{
    Check(LocalCorrectionService.Detect("Привет https://example.com/abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz") == TextLanguage.Russian, "URL dominated language detection");
    return Task.CompletedTask;
});
await Test("fast path does not wait for background; repeated context is cached", async () =>
{
    var started = Signal(); var release = Signal(); var ready = Signal(); int calls = 0;
    var fast = new Engine((r, ct) => { calls++; return Task.FromResult(new CorrectionResult(r.Text.Replace("ошбика", "ошибка"), "fast")); });
    using var service = new RealtimeCorrectionService(fast, new Engine(async (r, ct) =>
    { started.TrySetResult(); await release.Task.WaitAsync(ct); return new(r.Text + ".", "background"); }));
    service.Ready += () => ready.TrySetResult();
    Equal("ошибка", (await service.CorrectAsync(Request("ошбика"), default).WaitAsync(TimeSpan.FromSeconds(1))).Text);
    await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await service.CorrectAsync(Request("ошбика"), default);
    Check(calls == 1, "Repeated spelling was not cached");
    release.TrySetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Equal("ошибка.", (await service.CorrectAsync(Request("ошбика"), default)).Text);
});
await Test("superseded background is cancelled and newest context completes", async () =>
{
    var started = Signal(); var cancelled = Signal(); var ready = Signal();
    using var service = new RealtimeCorrectionService(new Engine((r, ct) => Task.FromResult(new CorrectionResult(r.Text, "fast"))),
        new Engine(async (r, ct) =>
        {
            if (r.Text == "старый")
            {
                started.TrySetResult();
                try { await Task.Delay(10000, ct); } catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            }
            return new(r.Text + ".", "grammar");
        }));
    service.Ready += () => ready.TrySetResult();
    await service.CorrectAsync(Request("старый"), default);
    await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await service.CorrectAsync(Request("новый"), default);
    await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await ready.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Equal("новый.", (await service.CorrectAsync(Request("новый"), default)).Text);
});
await Test("invalidation discards result from a provider ignoring cancellation", async () =>
{
    var started = Signal(); var release = Signal(); var fresh = Signal(); int runs = 0;
    using var service = new RealtimeCorrectionService(new Engine((r, ct) => Task.FromResult(new CorrectionResult(r.Text, "fast"))),
        new Engine(async (r, ct) =>
        {
            if (Interlocked.Increment(ref runs) == 1) { started.TrySetResult(); await release.Task; return new("устаревший", "grammar"); }
            fresh.TrySetResult(); return new("актуальный", "grammar");
        }));
    await service.CorrectAsync(Request("текст"), default); await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
    service.Invalidate(); release.TrySetResult(); await fresh.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await WaitUntil(() => !service.HasPending);
    Equal("актуальный", (await service.CorrectAsync(Request("текст"), default)).Text);
});
await Test("transient error retries without another keypress", async () =>
{
    int runs = 0; var ready = Signal();
    using var service = new RealtimeCorrectionService(new Engine((r, ct) => Task.FromResult(new CorrectionResult(r.Text, "fast"))),
        new Engine((r, ct) => Interlocked.Increment(ref runs) == 1 ? throw new IOException("temporary") : Task.FromResult(new CorrectionResult("исправлено", "grammar"))));
    service.Ready += () => ready.TrySetResult();
    await service.CorrectAsync(Request("текст"), default); await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Equal("исправлено", (await service.CorrectAsync(Request("текст"), default)).Text);
    Check(runs == 2, "Unexpected retry count");
});
await Test("pre-cancelled request does not call spelling", async () =>
{
    int calls = 0; var engine = new Engine((r, ct) => { calls++; return Task.FromResult(new CorrectionResult(r.Text, "fake")); });
    using var service = new RealtimeCorrectionService(engine, engine);
    using var stop = new CancellationTokenSource(); stop.Cancel();
    try { await service.CorrectAsync(Request("текст"), stop.Token); throw new Exception("Cancellation was ignored"); }
    catch (OperationCanceledException) { Check(calls == 0, "Spelling called after cancellation"); }
});
await Test("Russian greeting from the reported example", async () =>
{
    var request = new CorrectionRequest("Привет как дела чем зонимаешся", CorrectionMode.Punctuation, TextLanguage.Russian, true);
    Equal("Привет, как дела? Чем занимаешься?", (await spelling.CorrectAsync(request, default)).Text);
});
await Test("Russian greeting from the chat screenshot", async () =>
{
    var request = new CorrectionRequest("привет чем занимашь", CorrectionMode.Punctuation, TextLanguage.Auto, Conservative: true, IncompleteWord: true);
    Equal("Привет, чем занимаешься?", (await spelling.CorrectAsync(request, default)).Text);
    Equal("Привет, чем занимаешься?", (await rules.CorrectAsync(request, default)).Text);
    const string text = "Чем занимашь место?";
    Equal(text, RussianOrthography.CorrectContextualTypos(text));
    const string code = "`чем занимашь`";
    Equal(code, RussianOrthography.CorrectContextualTypos(code));
});
await Test("Russian question from the chat without a terminating keystroke", async () =>
{
    var request = new CorrectionRequest("чем зонимаешся", CorrectionMode.Punctuation, TextLanguage.Auto, Conservative: true, IncompleteWord: true);
    Equal("Чем занимаешься?", (await spelling.CorrectAsync(request, default)).Text);
    Equal("Чем занимаешься по вечерам", (await spelling.CorrectAsync(request with { Text = request.Text + " по вечерам" }, default)).Text);
});
await Test("dictation spacing and punctuation at the caret", () =>
{
    Equal("Привет.", ActiveTextService.FormatDictation("привет", "", ""));
    Equal(" привет ", ActiveTextService.FormatDictation("привет", "Он сказал", "всем."));
    Equal("привет", ActiveTextService.FormatDictation("привет", "Скажи ", "."));
    Equal(" Привет.", ActiveTextService.FormatDictation("привет", "Готово.", ""));
    Equal("привет", ActiveTextService.FormatDictation("привет", "Скажи «", "»"));
    return Task.CompletedTask;
});
await Test("dictation replacement respects selection boundaries", () =>
{
    Equal("Добрый день.", ActiveTextService.FormatDictation("добрый день", "Начало. ", " Конец.", "Черновик."));
    Equal(" мир ", ActiveTextService.FormatDictation("мир", "Скажи", "сейчас.", " это "));
    Equal("мир", ActiveTextService.FormatDictation("мир", "Скажи префикс", "суффикс.", "черновик"));
    return Task.CompletedTask;
});
await Test("streaming dictation formats partial text without an added period", () =>
{
    Equal("Привет", ActiveTextService.FormatDictation("привет", "", "", finished: false));
    Equal("Привет.", ActiveTextService.FormatDictation("привет", "", ""));
    Equal("Как дела", ActiveTextService.FormatDictation("как дела", "Начало. ", " Конец.", "Черновик.", finished: false));
    Equal(" привет ", ActiveTextService.FormatDictation("привет", "Он сказал", "всем.", finished: false));
    return Task.CompletedTask;
});
await Test("Menu key is registrable or owned by running TextAssist", async () =>
{
    var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var thread = new Thread(() =>
    {
        try { using var key = new GlobalHotkeyService(); key.Register("Menu"); Equal("Menu", key.Current); done.TrySetResult(true); }
        catch (InvalidOperationException) { done.TrySetResult(false); }
        catch (Exception ex) { done.TrySetException(ex); }
    });
    thread.SetApartmentState(ApartmentState.STA); thread.Start();
    if (!await done.Task.WaitAsync(TimeSpan.FromSeconds(3)))
    {
        using var timeout = new CancellationTokenSource(3000);
        using var health = await BackgroundHealthService.ReadAsync(timeout.Token);
        Check(health.RootElement.GetProperty("Voice").GetProperty("Hotkey").GetString() == "Menu", "Menu belongs to another application");
    }
});

string engineRoot = Environment.GetEnvironmentVariable("TEXTASSIST_ENGINE_ROOT") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TextAssist", "engine");
if (args.Contains("--integration"))
{
    string voiceRoot = Environment.GetEnvironmentVariable("TEXTASSIST_VOICE_MODEL") ?? Path.Combine(engineRoot, "voice", "vosk-model-small-ru-0.22");
    string voiceSample = Environment.GetEnvironmentVariable("TEXTASSIST_VOICE_SAMPLE");
    if (voiceSample != null)
    {
        using var dictation = new DictationService(voiceRoot);
        await Test("real offline Russian speech recognition", async () =>
        {
            var clock = Stopwatch.StartNew();
            string text = await dictation.TranscribeWaveAsync(voiceSample);
            Console.WriteLine("VOICE " + text);
            results.Add(new { Kind = "voice-smoke", Text = text, Milliseconds = clock.Elapsed.TotalMilliseconds });
            Check(text.Contains("привет") && text.Contains("завтра"), "Known spoken words were not recognized");
        });
        if (args.Contains("--microphone"))
            await Test("microphone opens and stops", async () =>
            {
                try { await dictation.StartAsync(); Check(dictation.IsRecording, "Not recording"); await Task.Delay(200); await dictation.StopAsync(); Check(!dictation.IsRecording, "Microphone still recording"); }
                finally { if (dictation.IsRecording) await dictation.StopAsync(); }
            });
    }
    using var device = new OnDeviceCorrectionService(engineRoot);
    await Test("real ONNX punctuation", async () =>
    {
        await device.WarmupAsync(); Check(device.PunctuationReady, "Model not ready");
        var result = await device.CorrectAsync(new("Я уверен что завтра всё получится если мы будем работать вместе", CorrectionMode.Punctuation, TextLanguage.Russian, true), default);
        Check(result.Text.Contains("уверен, что"), result.Text);
    });
    await Test("fast spelling versus previous spelling + neural pipeline", async () =>
    {
        var previous = new List<double>(); var current = new List<double>();
        for (int i = 0; i < 12; i++)
        {
            var request = new CorrectionRequest($"Я уверен что завтра всё получится если мы будем работать вместе в {i + 1} часов", CorrectionMode.Punctuation, TextLanguage.Russian, true);
            var clock = Stopwatch.StartNew(); await device.CorrectAsync(request, default); previous.Add(clock.Elapsed.TotalMilliseconds);
            clock.Restart(); await device.Spelling.CorrectAsync(request, default); current.Add(clock.Elapsed.TotalMilliseconds);
        }
        double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);
        results.Add(new { Kind = "fast-path-benchmark", BeforeMs = previous, AfterMs = current, BeforeMedianMs = Median(previous), AfterMedianMs = Median(current) });
        Console.WriteLine($"BENCHMARK median before={Median(previous):F1}ms after={Median(current):F1}ms");
        Check(Median(current) < Median(previous), "No fast-path improvement measured");
    });
    using var grammar = new EmbeddedGrammarService(engineRoot);
    await Test("real embedded LanguageTool", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        await grammar.WarmupAsync(timeout.Token);
        var result = await grammar.CorrectAsync(new("Я думаю что завтра всё получится", CorrectionMode.Punctuation, TextLanguage.Russian, true), timeout.Token);
        Check(result.IsComplete, grammar.LastError); Check(result.Text.Contains("думаю, что"), result.Text);
    });
}
string report = args.SkipWhile(x => x != "--report").Skip(1).FirstOrDefault();
if (report != null) File.WriteAllText(report, JsonSerializer.Serialize(new { Passed = passed, Failed = failed, Measurements = results }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"RESULT {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
static async Task WaitUntil(Func<bool> done)
{
    using var timeout = new CancellationTokenSource(3000);
    while (!done()) await Task.Delay(10, timeout.Token);
}
sealed class Engine(Func<CorrectionRequest, CancellationToken, Task<CorrectionResult>> correct) : ITextCorrectionService
{
    public Task<CorrectionResult> CorrectAsync(CorrectionRequest request, CancellationToken ct) => correct(request, ct);
}
