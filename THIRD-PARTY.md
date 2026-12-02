# Сторонние компоненты

## Дополнения 0.6.0

- Vosk 0.3.38, Alpha Cephei Inc, Apache-2.0: https://github.com/alphacep/vosk-api. Пакет NuGet включает нативные библиотеки распознавания. Лицензия сохранена в `licenses/VOSK-APACHE-2.0.txt`.
- Русская модель vosk-model-small-ru-0.22, Alpha Cephei, Apache-2.0: https://alphacephei.com/vosk/models. Исходный архив не изменялся, SHA-256 закреплён в `prepare-voice.ps1`. Модель загружается отдельно от репозитория.
- NAudio 2.2.1, Mark Heath, MIT: https://github.com/naudio/NAudio. Лицензия: `licenses/NAUDIO-LICENSE.txt`.
- Нативные зависимости GCC из официального NuGet-пакета Vosk сохраняются без изменений; GCC Runtime Library Exception 3.1: https://www.gnu.org/licenses/gcc-exception-3.1.html. Исходники: https://gcc.gnu.org/.

Ниже — сведения из поставки, на основе которой восстановлен проект. Текущие версии .NET/ONNX Runtime определяются `TextAssist.csproj` и результатом `dotnet publish`. Веса пунктуации не переобучались. Исправлены повреждённые внешние файлы атрибуции wordfreq; оригинальный встроенный частотный ресурс с полной атрибуцией сохранён без изменений.

В 0.4.1 добавлен русский частотный словарь wordfreq 3.1.1, автор Robyn Speer: https://github.com/rspeer/wordfreq. Код проекта — Apache-2.0; данные и производный ресурс — CC BY-SA 4.0. Поднабор содержит 125 935 русских слов длиной 3–40 с частотой Zipf не ниже 2.5; частоты не изменены. Атрибуция и лицензия включены внутрь JSON-ресурса, а также поставляются в `licenses/wordfreq/`. Полное уведомление сохраняет указание на Google Books Ngrams, Leeds Internet Corpus, Wikipedia, ParaCrawl, OpenSubtitles и свободно доступные SUBTLEX-данные Marc Brysbaert et al. Производный ресурс распространяется на тех же условиях CC BY-SA 4.0. C#-часть реализует ограниченный поиск частот русских токенов; полный многоязычный токенизатор wordfreq не переносился. Данные поставляются локально, исходный текст пользователя не отправляется авторам словаря.

Пакет TextAssist 0.4 содержит следующие компоненты. LanguageTool запускается отдельным процессом без изменения исходников; ONNX Runtime и модель пунктуации работают в основном процессе. Веса модели преобразованы в INT8 для локального CPU, без дополнительного обучения.

- Microsoft .NET Runtime и Windows Desktop Runtime 8.0.31 x64. Лицензии и уведомления из официальных runtime NuGet-пакетов включены в `licenses/`. Исходники: https://github.com/dotnet/runtime и https://github.com/dotnet/wpf.
- LanguageTool 6.6, официальный архив https://languagetool.org/download/LanguageTool-6.6.zip. Соответствующие исходники: https://github.com/languagetool-org/languagetool/tree/v6.6; архив исходников: https://github.com/languagetool-org/languagetool/archive/refs/tags/v6.6.zip. Оригинальные `COPYING.txt`, `META-INF`, `third-party-licenses` и лицензии зависимостей сохранены в `engine/languagetool/`. Основная лицензия LanguageTool — LGPL; отдельные словари и зависимости имеют собственные условия. При изменении движка соблюдайте соответствующие условия распространения.
- Eclipse Temurin JRE 17.0.20.1+1, HotSpot x64 Windows. Официальный дистрибутив: https://github.com/adoptium/temurin17-binaries/releases/tag/jdk-17.0.20.1%2B1. Исходники соответствующего OpenJDK: https://github.com/adoptium/jdk17u/tree/jdk-17.0.20.1%2B1. Оригинальные лицензии и уведомления находятся в `engine/java/legal/`, `NOTICE`, `LICENSE` и файлах дистрибутива. Основная лицензия OpenJDK — GPLv2 с Classpath Exception; см. включённые файлы.
- RussianPunctuationResearch RUPunct_big: https://huggingface.co/RUPunct/RUPunct_big. Исходный ONNX-экспорт и токенизатор: https://huggingface.co/IcPlus/rupunct-onnx/tree/16ffd26e0470a2fda10532205d517dee7771e262. В карточках обоих репозиториев указана MIT. Лицензия, карточка модели, параметры преобразования и контрольные суммы поставляются в `engine/punctuation/`. Динамическое INT8-преобразование выполнено ONNX Runtime 1.23.2, `QInt8`, `per_channel=False`, `MatMulConstBOnly=True`.
- Microsoft ONNX Runtime 1.23.2 (официальный NuGet `Microsoft.ML.OnnxRuntime`), MIT: https://github.com/microsoft/onnxruntime/tree/v1.23.2. Лицензия и уведомления зависимостей: `engine/punctuation/ONNXRUNTIME-LICENSE.txt`, `ONNXRUNTIME-NOTICES.txt`.
- Microsoft Visual C++ runtime 14.51.36247.0 x64: app-local `msvcp140.dll`, `msvcp140_1.dll`, `vcruntime140.dll`, `vcruntime140_1.dll`, с действительными цифровыми подписями Microsoft. Это проприетарные распространяемые библиотеки Microsoft, не компоненты под MIT. Условия распространения: https://learn.microsoft.com/cpp/windows/redistributing-visual-cpp-files.

Хеши загружаемых компонентов закреплены в `prepare-engine.ps1`. Windows Spell Checker и Text Services Framework являются системными компонентами Windows и не копируются в пакет.

TextAssist не связан с Яндексом, Microsoft, LanguageTool или Eclipse. Облачные ИИ-сервисы и оплаченный доступ к ним в установку не входят.
