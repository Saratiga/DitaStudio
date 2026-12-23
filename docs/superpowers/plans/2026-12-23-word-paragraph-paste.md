# Вставка абзаца Word в «Авторе» — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сделать вставку абзаца из Word в «Авторе» предсказуемой: зафиксировать реальный CF_HTML проблемного абзаца и воспроизвести разделение падающим тестом, убрать подтверждённые дефекты пустого стилизованного абзаца и двойного пробела после `<br>`, а затем доказать и исправить в минимальном слое причину реального разделения одного абзаца на несколько.

**Architecture:** Сначала фиксируется фактический HTML Word и красный тест полной цепочки `ClipboardClassifier` → `HtmlToDita` → `AuthorView.PasteHtml`. Затем независимо исправляется критерий видимого содержимого абзаца и схлопывание пробела от `<br>` в `HtmlToDita`. После этого диагностический эксперимент по слоям (классификация буфера, граница блока в `HtmlToDita`, `PasteHtmlAtCaret`, `BlockEditor.InsertFragment`, выбор пути вставки в `AuthorView`) определяет доказанную причину; меняется только тот слой, который её создал. Никакого «склеивания любых соседних `<p>`», нового классификатора или нового приоритета форматов буфера без доказанной причины не вводится.

**Tech Stack:** .NET 8, C# 12, xUnit и мягкие проверки `CoreChecks`, Avalonia 11.3 + Avalonia.Headless.XUnit, HTML-буфер Word 16 (`HTML Format` / CF_HTML), существующие `HtmlToDita`, `ClipboardClassifier`, `AuthorView.PasteHtml`.

**Spec:** `docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md`, разделы «Цели и границы», «3. Вставка абзаца из Word» (включая «Диагностический шлюз», «Подтверждённое исправление пустых стилизованных абзацев» и «Проверка»), «Общая проверка и документация».

## Global Constraints

- План относится только к разделу 3 спецификации. Шапка таблицы, отступ первой строки 1,5 пт и переназначение блоков не входят в объём и не должны меняться.
- Исходное состояние — `HEAD` `085005a`; номера строк ниже — ориентиры. Публичная сигнатура `AuthorView.PasteHtml(string html)` остаётся прежней; новые публичные API и новые контракты плагинов не нужны.
- Причина пользовательского разделения абзаца не известна до Task 1. Нельзя придумывать её, менять приоритеты форматов буфера, «склеивать всё подряд» или объявлять пункт 3 исправленным без красного теста на настоящем CF_HTML и без повторного прохождения исходного сценария пользователя.
- Синтетический HTML не заменяет реальный буфер. Минимальный синтетический тест для неизвестной причины добавляется только после локализации причины на фактическом фрагменте (Task 4).
- Тест Task 1 обязан быть красным до исправления. Если получить реальный CF_HTML проблемного абзаца и воспроизвести разделение падающим тестом нельзя, пункт 3 не считается завершённым: Tasks 4–5 останавливаются, а в отчёте фиксируется «не воспроизведено». Task 2 и Task 3 можно выполнять до шлюза: это отдельные подтверждённые дефекты (Task 3 использует уже введённый в Task 2 набор `FormattingWrappers`).
- Один визуальный абзац Word — один блок DITA при вставке в текст. Мягкий перенос внутри абзаца не создаёт новый абзац. Несколько настоящих абзацев Word при вставке в отмеченную точку между блоками остаются разными абзацами. Список Word при курсоре в тексте сохраняет действующее преобразование в текст, таблица по-прежнему разделяет абзац в позиции курсора.
- Отказ и неприменимость команды не меняют XML, флаг изменений и историю отмены. Вставка — существующий один шаг отмены; новых операций Undo не добавляется.
- Ядро не знает об Avalonia. Проверки ядра добавляются через `Check(...)`/`Note(...)` в `partial class CoreChecks` и регистрируются `[Fact]` в `CoreTests.cs`; интерфейсные — через `[AvaloniaFact]` в `tests/DitaStudio.Desktop.Tests`. Существующие тесты не ослабляются и не переписываются под новый результат.
- Каждая задача заканчивается отдельным коммитом только перечисленных в ней файлов. Task 1 коммитит намеренно красный воспроизводящий тест; его красный прогон фиксируется в отчёте, а зелёным он становится после Task 2/3 или Task 4. Полные ворота запускаются только после Task 4 и Task 5.
- Временное диагностическое логирование удаляется до коммита; в коммит попадают только фикстуры, тесты, доказанное минимальное исправление и документация.

## Карта файлов

| Файл | Ответственность |
|---|---|
| `tests/Fixtures/word-paragraph-cfhtml.html`, `.txt` | настоящий CF_HTML проблемного абзаца и его плоский текст из того же буфера |
| `tests/Fixtures/word-two-paragraphs-cfhtml.html`, `.txt` | настоящий CF_HTML двух следующих друг за другом абзацев Word для регрессии «настоящие абзацы не склеиваются» |
| `tests/DitaStudio.Tests/WordParagraphChecks.cs` | проверки ядра: реальный буфер, пустой стилизованный абзац, пробел `<br>`, два настоящих абзаца |
| `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs` | headless-проверки полной цепочки: классификатор, `HtmlToDita`, `AuthorView.PasteHtml`/`PastePayloadAsync` |
| `src/DitaStudio.Core/Editing/HtmlToDita.cs` | критерий видимого содержимого, нормализация пробела, возможная доказанная граница блока |
| `src/DitaStudio.Core/Editing/ClipboardClassifier.cs`, `src/DitaStudio.Desktop/Authoring/ClipboardContent.cs` | только если доказано, что фактический CF_HTML не доходит до HTML-разбора |
| `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`, `AuthorView.Building.cs`, `AuthorView.InsertPoint.cs` | только если доказано, что лишний абзац создаёт выбор пути вставки или `PasteHtmlAtCaret` |
| `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`, `src/DitaStudio.Presentation/Authoring/InlineContent.cs`, `BlockOperations.cs` | только если доказано, что абзац разделяет вставка фрагмента в `BlockEditor` |
| `.gitattributes` | запрет нормализации переводов строк в CF_HTML-фикстурах |
| `README.md`, `USAGE.md`, два пользовательских руководства | описание поведения после доказанного исправления |

---

### Task 1: Диагностический шлюз — реальный CF_HTML абзаца и падающее воспроизведение

**Files:**
- Create: `.gitattributes` (если его ещё нет; иначе Modify)
- Create: `tests/Fixtures/word-paragraph-cfhtml.html`
- Create: `tests/Fixtures/word-paragraph-cfhtml.txt`
- Create: `tests/DitaStudio.Tests/WordParagraphChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`
- Create: `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs`

**Interfaces:**
- Consumes: `ClipboardContent.ReadPayloadAsync(IClipboard) -> Task<ClipboardPayload>`; `ClipboardClassifier.Kind(ClipboardPayload) -> ClipboardKind`; `new ClipboardPayload(Html: html, Text: plain)`; `HtmlToDita.Convert(string, Func<string,string?>?, HtmlToDitaOptions?) -> IReadOnlyList<DitaNode>`; `HtmlToDitaOptions(bool FlattenLists = false)`; `AuthorView.PasteHtml(string) -> bool`; `AuthorView.EditorFor(DitaNode) -> BlockEditor?`; `BlockEditor.FocusEditor(int)`; `BlockEditor.PastePlainTextAsync() -> Task<bool>`; `AuthorView.CurrentNode`, `AuthorView.CurrentInsertPoint`.
- Produces: фикстуры `tests/Fixtures/word-paragraph-cfhtml.html` и `.txt`; методы `CoreChecks.WordRealParagraphFixtureTests()` и тест `RealWordParagraph_AtCaret_StaysOneParagraph`; помощники `WordFixture(name)`/`Compact(value)`. Никаких изменений в `src` этот task не делает.

- [ ] **Step 1: Получить настоящий CF_HTML именно проблемного абзаца.** Попросить пользователя скопировать в Word именно тот абзац и тем же способом, каким он его копировал при дефекте; если пользовательского буфера нет — воспроизвести абзац в Word 16 с теми же свойствами и скопировать. Скопировать надо один абзац; перед копированием выделить его полностью (или тот же фрагмент, что выделял пользователь). Сразу после `Ctrl+C` выполнить:

```powershell
function Save-WordClipboard([string]$name) {
    $script = Join-Path $env:TEMP "capture-$name.ps1"
    @'
Add-Type -AssemblyName System.Windows.Forms
$html = [System.Windows.Forms.Clipboard]::GetDataObject().GetData('HTML Format', $false)
if ($null -eq $html) { throw 'HTML Format is missing: copy the paragraph in Word again' }
$text = [System.Windows.Forms.Clipboard]::GetText()
$out = 'C:\WibeProjects\DitaStudio\tests\Fixtures'
[IO.Directory]::CreateDirectory($out) | Out-Null
[IO.File]::WriteAllText((Join-Path $out '__NAME__.html'), [string]$html, [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $out '__NAME__.txt'), [string]$text, [Text.UTF8Encoding]::new($false))
'@.Replace('__NAME__', $name) | Set-Content -Encoding utf8BOM $script
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File $script
}
Save-WordClipboard 'word-paragraph-cfhtml'
```

`HTML Format` захватывается скриптом через Windows Forms в STA-потоке (`powershell.exe -STA`) без преобразования и без пересборки разметки. Записать в комментарий к тесту фактические данные: версию Word (Файл → Учётная запись → О программе Word), ОС, откуда буфер (действия пользователя или воспроизведение в Word), способ выделения и копирования, какое ожидаемое видимое число абзацев, где стоял курсор перед вставкой (внутри существующего текста, на чёрте между блоками или выделен блок). Если пользовательский буфер отличается от обычного абзаца Word 16 (например, содержит разрывы, таблицу, картинку или сноску), это тоже записать. Если пользователь не может дать буфер, а воспроизведение в Word не даёт дефекта, не подменять вход синтетическим HTML.

- [ ] **Step 2: Зафиксировать фикстуры как есть и запретить git менять им переводы строк.** Проверить, что это действительно CF_HTML:

```powershell
Get-Content tests\Fixtures\word-paragraph-cfhtml.html -TotalCount 6
```

Ожидается начало `Version:0.9`, далее `StartHTML:`, `EndHTML:`, `StartFragment:`, `EndFragment:`; внутри HTML должны быть `<!--StartFragment-->` и `<!--EndFragment-->`. Если заголовка нет — скопировать абзац в Word заново и повторить Step 1. Создать (или дополнить) `.gitattributes` строкой:

```text
tests/Fixtures/word-*-cfhtml.* -text
```

Шаблон намеренно покрывает и `word-paragraph-cfhtml.*`, и будущую `word-two-paragraphs-cfhtml.*`. Проверить `git check-attr text -- tests/Fixtures/word-paragraph-cfhtml.html`: `text: unset`. Содержимое `.html` и `.txt` не редактировать; это улика, а не тестовый пример. Плоский `.txt` получен из того же буфера одним вызовом, что и `.html`.

- [ ] **Step 3: Написать падающую проверку ядра.** Создать `tests/DitaStudio.Tests/WordParagraphChecks.cs`:

```csharp
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;

namespace DitaStudio.Tests;

// Вставка абзаца из Word: реальный CF_HTML, пустые стилизованные абзацы, пробел от <br>.
internal static partial class CoreChecks
{
    internal static void WordRealParagraphFixtureTests()
    {
        Section("Word: реальный CF_HTML проблемного абзаца");
        var html = File.ReadAllText(WordFixture("word-paragraph-cfhtml.html"));
        var plain = File.ReadAllText(WordFixture("word-paragraph-cfhtml.txt"));
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: html, Text: plain)) == ClipboardKind.Html,
            "фактический CF_HTML Word классифицируется как Html, а не Text");
        var blocks = HtmlToDita.Convert(html, options: new HtmlToDitaOptions(FlattenLists: true));
        Note("Блоки фактического CF_HTML: " + string.Join(" | ",
            blocks.Select(b => b.Name + ":" + XmlSerializer.ToXml(b))));
        Check(blocks.Count == 1 && blocks[0].Name == "p",
            "один визуальный абзац Word — один блок p: " + string.Join(", ", blocks.Select(b => b.Name)));
        Check(blocks.Count > 0 && Compact(blocks[0].InnerText) == Compact(plain),
            "границы текста фактического абзаца сохранены: " +
            (blocks.Count > 0 ? Compact(blocks[0].InnerText) : "<нет блока>"));
    }

    private static string WordFixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DitaStudio.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "Fixtures", name);
            }
        }
        throw new DirectoryNotFoundException("Не найден корень репозитория выше " + AppContext.BaseDirectory);
    }

    private static string Compact(string value) => new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` рядом с `HtmlPasteTests` добавить:

```csharp
[Fact] public void WordRealParagraphFixtureTests() => Run(CoreChecks.WordRealParagraphFixtureTests);
```

`Compact` не сравнивает пробельные разделители: он фиксирует именно границы видимого текста, не допуская ни пропажи, ни добавления букв. Если в фактическом абзаце есть сноска или картинка, сравнение `Compact` делается по текстовым прогонам вне служебных `fn`/`image`, но проверка числа блоков и их типа не ослабляется.

- [ ] **Step 4: Написать падающую headless-проверку полной цепочки.** Создать `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs`:

```csharp
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Authoring;
using Xunit;
using Xunit.Abstractions;

namespace DitaStudio.Desktop.Tests;

/// <summary>Вставка абзаца из Word: реальный CF_HTML из диагностического шлюза не должен порождать лишние абзацы.</summary>
public sealed class WordParagraphPasteTests : IDisposable
{
    private readonly string _root;
    private readonly ITestOutputHelper _output;

    public WordParagraphPasteTests(ITestOutputHelper output)
    {
        _output = output;
        _root = Path.Combine(Path.GetTempPath(), "DitaStudioWordParagraph", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "topic.dita"), "<concept id=\"t\"><title>Т</title><conbody/></concept>");
        File.WriteAllText(Path.Combine(_root, "map.ditamap"), "<map><title>К</title><topicref href=\"topic.dita\"/></map>");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // временные файлы удалятся системой
        }
    }

    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml, string projectRoot)
    {
        var document = DitaDocument.Parse(xml);
        document.FilePath = Path.Combine(projectRoot, "topic.dita");
        var author = new AuthorView { Project = new DitaProject(projectRoot) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 600, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    /// <summary>Кладёт настоящий CF_HTML в буфер теми же форматами, что и Word: на Windows это «HTML Format»
    /// и text/html, на остальных платформах — text/html. Возвращает то, что прочитает Ctrl+V.</summary>
    private static async Task<ClipboardPayload> PutRawWordHtmlOnClipboard(Window window, string html, string text)
    {
        var clipboard = TopLevel.GetTopLevel(window)!.Clipboard!;
        var item = new DataTransferItem();
        item.SetText(text);
        item.Set(DataFormat.CreateBytesPlatformFormat("text/html"), Encoding.UTF8.GetBytes(html));
        if (OperatingSystem.IsWindows())
        {
            item.Set(DataFormat.CreateBytesPlatformFormat("HTML Format"), Encoding.UTF8.GetBytes(html));
        }

        var transfer = new DataTransfer();
        transfer.Add(item);
        await clipboard.SetDataAsync(transfer);
        Dispatcher.UIThread.RunJobs();
        return await ClipboardContent.ReadPayloadAsync(clipboard);
    }

    [AvaloniaFact]
    public async Task RealWordParagraph_AtCaret_StaysOneParagraph()
    {
        var html = File.ReadAllText(Fixture("word-paragraph-cfhtml.html"));
        var plain = File.ReadAllText(Fixture("word-paragraph-cfhtml.txt"));
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Начало.Конец.</p></conbody></concept>", _root);
        var body = document.Root.FirstElement("conbody")!;
        var p = body.FirstElement("p")!;
        var editor = author.EditorFor(p)!;
        editor.FocusEditor("Начало.".Length);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(p, author.CurrentNode);
        Assert.Null(author.CurrentInsertPoint);
        _output.WriteLine(Probe(html, plain));

        // Тот же путь, что Ctrl+V: буфер → ClipboardContent.ReadPayloadAsync → классификатор →
        // BlockEditor.PastePlainTextAsync → HtmlPasteRequested → AuthorView.PasteHtml → HtmlToDita.
        var payload = await PutRawWordHtmlOnClipboard(window, html, plain);
        Assert.Equal(html, payload.Html);
        Assert.NotNull(payload.Text);
        Assert.Equal(ClipboardKind.Html, ClipboardClassifier.Kind(payload));
        Assert.True(await editor.PastePlainTextAsync(), Probe(html, plain));
        author.FlushPendingEdits();
        _output.WriteLine("После вставки: " +
            string.Join(" | ", body.ElementChildren().Select(n => n.Name + ":" + n.InnerText)));

        Assert.Equal(new[] { "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.StartsWith("Начало.", p.InnerText);
        Assert.EndsWith("Конец.", p.InnerText);
        var inserted = p.InnerText["Начало.".Length..^"Конец.".Length];
        Assert.Equal(Compact(plain), Compact(inserted));
        window.Close();
    }

    private static string Probe(string html, string plain)
    {
        var payload = new ClipboardPayload(Html: html, Text: plain);
        var blocks = HtmlToDita.Convert(html, options: new HtmlToDitaOptions(FlattenLists: true));
        return $"kind={ClipboardClassifier.Kind(payload)}; len={html.Length}; " +
               $"startFragment={html.Contains("<!--StartFragment-->", StringComparison.OrdinalIgnoreCase)}; " +
               $"blocks={blocks.Count} [{string.Join(", ", blocks.Select(b => b.Name))}]; " +
               string.Join(" | ", blocks.Select(XmlSerializer.ToXml));
    }

    private static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DitaStudio.sln")))
            {
                return Path.Combine(dir.FullName, "tests", "Fixtures", name);
            }
        }
        throw new DirectoryNotFoundException("Не найден корень репозитория выше " + AppContext.BaseDirectory);
    }

    private static string Compact(string value) => new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
}
```

Тест проходит тот же путь, что `Ctrl+V`: раскладывает фактический CF_HTML в системный буфер (в тестовом headless-буфере), читает его через `ClipboardContent.ReadPayloadAsync`, классифицирует `ClipboardClassifier.Kind` и вызывает `BlockEditor.PastePlainTextAsync`. Дальше штатно срабатывают `HtmlPasteRequested` → `AuthorView.PasteHtml` → `HtmlToDita` при курсоре внутри существующего `p`; `CurrentInsertPoint` при этом должен быть `null`. `Show` задаёт `Project` и `FilePath` через временный проект, как `PasteFromWordTests.Show`, поэтому CF_HTML с картинкой сохраняет её до проверки абзацев.

- [ ] **Step 5: Убедиться, что воспроизведение красное; иначе остановить приёмку пункта 3.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordRealParagraphFixtureTests" --logger "console;verbosity=detailed"`

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RealWordParagraph_AtCaret_StaysOneParagraph" --logger "console;verbosity=detailed"`

Expected: хотя бы Desktop-тест **FAIL**, в сообщении видны фактическое число `p` и границы текста (например, `blocks=2 [p, p]` или несколько элементов `body.ElementChildren()`); Core-тест может упасть раньше на `blocks.Count == 1` — тогда `Note` печатает XML блоков. Если Desktop-тест падает раньше на `Assert.Equal(html, payload.Html)` или на `Kind` — это отдельный дефект чтения/выбора формата (H3): зафиксировать его и после устранения добиться падения именно на числе/границах абзацев. Если оба теста PASS или падение произошло на подготовке (`CurrentNode`, `CurrentInsertPoint`, отсутствие файла), это **не воспроизведение** пользовательского разделения: проверить, что скопирован действительно проблемный буфер и что сценарий FocusEditor/вставки соответствует действиям пользователя; при недоступности такого буфера зафиксировать «не воспроизведено», не считать пункт 3 исправленным и не начинать Task 4. Падение только на `Compact` при одном `p` — это не разделение на несколько абзацев; такой результат тоже не закрывает шлюз и исследуется в Task 4 как отдельный дефект границ текста.

- [ ] **Step 6: Закоммитить диагностический шлюз (красный тест).**

```powershell
git add .gitattributes tests/Fixtures/word-paragraph-cfhtml.html tests/Fixtures/word-paragraph-cfhtml.txt tests/DitaStudio.Tests/WordParagraphChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs
git commit -m "test: reproduce word paragraph split from real cf_html"
```

---

### Task 2: Подтверждённый дефект — пустой стилизованный абзац Word

**Files:**
- Modify: `src/DitaStudio.Core/Editing/HtmlToDita.cs`
- Modify: `tests/DitaStudio.Tests/WordParagraphChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs`

**Interfaces:**
- Consumes: `HtmlToDita.Convert`, `WordStyleRules.Parse`, `HtmlToDitaOptions(FlattenLists: true)`, `AuthorView.PasteHtml`, `ClipboardClassifier.Kind`.
- Produces: private `HtmlToDita.HasVisibleContent(DitaNode) -> bool` и `FormattingWrappers`; этим же критерием пользуются `FlushBlock`, `FlushParagraph` и проверка пустого пункта mso-list. Публичные сигнатуры не меняются. Пустым считается узел без видимого текста и без значимого элемента, даже если вокруг `&nbsp;` осталась обёртка `ph`/`b`/`i`/`u`/`sup`/`sub`/`line-through`. Узлы с настоящим текстом, `xref`, `image`, `fn` и прочими структурными элементами сохраняются.

- [ ] **Step 1: Добавить падающие проверки пустого стилизованного абзаца.** В конец `WordParagraphChecks.cs` (перед закрывающей скобкой класса) добавить `WordEmptyParagraphTests`, `DescribeBlocks`:

```csharp
internal static void WordEmptyParagraphTests()
{
    Section("Word HTML → DITA: пустой стилизованный абзац");

    var styled = HtmlToDita.Convert("""
        <style>
        <!--
         p.MsoNormal, li.MsoNormal, div.MsoNormal
            {font-size:11.0pt;font-family:"Calibri",sans-serif;color:#123456;}
        -->
        </style>
        <!--StartFragment--><p class=MsoNormal><o:p>&nbsp;</o:p></p><!--EndFragment-->
        """);
    Check(styled.Count == 0,
        "пустой абзац Word с унаследованными размером и цветом отброшен: " + DescribeBlocks(styled));

    var emphasis = HtmlToDita.Convert("<p style='font-weight:bold;font-style:italic'>&nbsp;</p>");
    Check(emphasis.Count == 0,
        "пустой абзац с font-weight/font-style отброшен: " + DescribeBlocks(emphasis));

    var text = HtmlToDita.Convert("<p style='font-size:14pt;color:#123456'>Настоящий текст</p>");
    Check(text.Count == 1 && text[0].InnerText == "Настоящий текст" &&
          text[0].Descendants().Any(n => n.Name == "ph"),
        "абзац с реальным текстом и тем же оформлением сохранён");

    var image = HtmlToDita.Convert(
        "<p style='font-size:14pt;color:#123456'><img src='x.png' alt='Схема'></p>", _ => "images/risunok.png");
    Check(image.Count == 1 && image[0].Descendants().Any(n => n.Name == "image"),
        "абзац с одним изображением сохранён, хотя текста и других детей нет");

    var link = HtmlToDita.Convert(
        "<p style='font-size:14pt;color:#123456'><a href='https://example.test'>ссылка</a></p>")[0];
    Check(link.Descendants().Any(n => n.Name == "xref" && n.InnerText == "ссылка"),
        "абзац со ссылкой сохранён");

    var list = HtmlToDita.Convert(
        "<ul><li style='font-size:14pt;color:#123456'>&nbsp;</li><li>Текст</li></ul>",
        options: new HtmlToDitaOptions(FlattenLists: true));
    Check(list.Count == 1 && list[0].Name == "p" && list[0].InnerText == "Текст",
        "пустой стилизованный пункт списка не становится абзацем: " + DescribeBlocks(list));
}

private static string DescribeBlocks(IReadOnlyList<DitaNode> blocks) =>
    string.Join(" | ", blocks.Select(b => b.Name + ":" + XmlSerializer.ToXml(b)));
```

В `CoreTests.cs` рядом с `WordRealParagraphFixtureTests` добавить:

```csharp
[Fact] public void WordEmptyParagraphTests() => Run(CoreChecks.WordEmptyParagraphTests);
```

В `WordParagraphPasteTests.cs` добавить headless-проверку, что пустой стилизованный абзац не добавляет ни `ph`, ни лишнего пробела при вставке в текст:

```csharp
[AvaloniaFact]
public void EmptyStyledWordParagraph_AtCaret_AddsNoTextOrWrapper()
{
    var (window, author, document) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>", _root);
    var p = document.Root.Descendants().First(n => n.Name == "p");
    author.EditorFor(p)!.FocusEditor("Начало.".Length);
    Dispatcher.UIThread.RunJobs();

    var html = """
        <style>
        <!--
         p.MsoNormal, li.MsoNormal, div.MsoNormal
            {font-size:11.0pt;font-family:"Calibri",sans-serif;color:#123456;}
        -->
        </style>
        <!--StartFragment--><p class=MsoNormal>Первый абзац.</p><p class=MsoNormal><o:p>&nbsp;</o:p></p><!--EndFragment-->
        """;
    Assert.True(author.PasteHtml(html));
    author.FlushPendingEdits();

    Assert.Equal("Начало.Первый абзац.", p.InnerText);
    var ph = p.Descendants().Where(n => n.Name == "ph").ToList();
    Assert.Contains(ph, n => n.InnerText == "Первый абзац.");
    Assert.DoesNotContain(ph, n => string.IsNullOrWhiteSpace(n.InnerText.Replace("\u00A0", string.Empty)));
    window.Close();
}
```

- [ ] **Step 2: Убедиться, что проверки красные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordEmptyParagraphTests"`

Expected: FAIL; в списке непройденных есть сообщение про пустой абзац с `p:<...ph...>&nbsp;...`, а реальный текст/картинка/ссылка проходят. Падение должно быть именно у пустых абзацев.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~EmptyStyledWordParagraph_AtCaret_AddsNoTextOrWrapper"`

Expected: FAIL: `Assert.Equal` показывает, что `p.InnerText` заканчивается пробелом и `\u00A0`, а `Assert.DoesNotContain` находит лишний `ph`, в котором только `\u00A0`.

- [ ] **Step 3: Ввести единый критерий видимого содержимого в `HtmlToDita`.** Сразу после `FlushParagraph` (около строк 133–147) добавить:

```csharp
    /// <summary>Фразовые обёртки не делают пустой абзац непустым: Word может повесить размер, цвет
    /// и начертание на &amp;nbsp;.</summary>
    private static readonly HashSet<string> FormattingWrappers = new(StringComparer.Ordinal)
    {
        "b", "i", "u", "line-through", "sup", "sub", "ph"
    };

    /// <summary>Есть ли видимое содержимое: непустой текст или значимый элемент (ссылка, изображение,
    /// сноска, таблица, вложенный блок). Пробельные символы и одни только фразовые обёртки вокруг них
    /// содержимым не считаются.</summary>
    private static bool HasVisibleContent(DitaNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Kind == NodeKind.Text)
            {
                if (child.Value.Replace("\u00A0", string.Empty).Trim().Length > 0)
                {
                    return true;
                }
            }
            else if (FormattingWrappers.Contains(child.Name))
            {
                if (HasVisibleContent(child))
                {
                    return true;
                }
            }
            else
            {
                return true;
            }
        }

        return false;
    }
```

Заменить условие в `FlushParagraph`:

```csharp
        pending = false;
        if (HasVisibleContent(paragraph))
        {
            output.Add(paragraph);
        }
```

Заменить условие в `FlushBlock` (около строк 638–643):

```csharp
            if (HasVisibleContent(block))
            {
                _msoLists.Clear(); // настоящий блок закрывает список: следующий пункт начнёт новый
                return;
            }
```

Заменить проверку пустого пункта в `AppendMsoItem` (около строк 703–706):

```csharp
            if (!HasVisibleContent(item))
            {
                return; // пустой пункт не нужен
            }
```

Удалённые строки: `var text = block.InnerText.Replace("\u00A0", string.Empty).Trim();` и прежние условия `block.ElementChildren().Any() || text.Length > 0`, `paragraph.ElementChildren().Any() || ...`, `!item.ElementChildren().Any() && ...`. Никаких изменений в `WrapRun`, `AddText` и `PasteHtml` этот task не требует.

- [ ] **Step 4: Убедиться, что проверки зелёные, и не затронут соседний разбор.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordEmptyParagraphTests"`

Expected: PASS; пустые варианты, включая `font-weight`/`font-style`, дают 0 блоков; текст, картинка, `xref` и список сохранены.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~EmptyStyledWordParagraph_AtCaret_AddsNoTextOrWrapper"`

Expected: PASS: `p.InnerText == "Начало.Первый абзац."`; реальный стилизованный текст сохраняет свой `ph` с «Первый абзац.», а `ph` из одних пробелов/`\u00A0` нет.

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~HtmlPasteTests|FullyQualifiedName~HtmlPasteFlattenTests|FullyQualifiedName~WordStyleRulesTests|FullyQualifiedName~WordInlineFormattingTests|FullyQualifiedName~WordTableFormattingTests|FullyQualifiedName~LeadingFormatTransferTests"`

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PasteFromWordTests|FullyQualifiedName~WordFormattingPasteTests"`

Expected: PASS; существующие `HtmlPasteChecks`, `WordFormattingChecks`, `WordFormattingPasteTests`, `PasteFromWordTests` не изменились.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RealWordParagraph_AtCaret_StaysOneParagraph"`

Expected: зафиксировать результат **до Task 3** — PASS или FAIL — в отчёте и в комментарии к будущему Task 4. PASS здесь означает, что падение теста Task 1 вызвано именно пустым стилизованным абзацем; FAIL — что этот дефект его не объясняет. Без этого промежуточного прогона нельзя в Task 4 приписывать причину Task 2: зелёный тест после Task 3 сам по себе не различает два исправления.

- [ ] **Step 5: Закоммитить исправление.**

```powershell
git add src/DitaStudio.Core/Editing/HtmlToDita.cs tests/DitaStudio.Tests/WordParagraphChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs
git commit -m "fix: drop empty styled word paragraphs"
```

---

### Task 3: Подтверждённый дефект — один пробел от `<br>` и перевода строки

**Files:**
- Modify: `src/DitaStudio.Core/Editing/HtmlToDita.cs`
- Modify: `tests/DitaStudio.Tests/WordParagraphChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs`

**Interfaces:**
- Consumes: `HtmlToDita.Convert`, `HtmlToDitaOptions(FlattenLists: true)`, `AuthorView.PasteHtml`; ранее добавленный `FormattingWrappers` (Task 2).
- Produces: private `HtmlToDita.LastVisibleChar(DitaNode) -> char?`; `AddText` поглощает ведущий пробел следующего куска, если видимый текст абзаца уже кончается пробелом. `Word`-фрагмент `<br>\r\n` даёт ровно один пробел; публичные сигнатуры не меняются.

- [ ] **Step 1: Добавить падающие проверки пробела.** В `WordParagraphChecks.cs` добавить:

```csharp
internal static void WordLineBreakSpacingTests()
{
    Section("Word HTML → DITA: пробел от <br> и перевода строки");

    var plain = HtmlToDita.Convert("<p class=MsoNormal>Первая строка<br>\r\nвторая строка</p>");
    Check(plain.Count == 1 && plain[0].InnerText == "Первая строка вторая строка",
        "один p, внутри один пробел: " + DescribeBlocks(plain));

    var styled = HtmlToDita.Convert(
        "<p class=MsoNormal style='font-size:14pt;color:#123456'>Раз<br>\r\nДва</p>");
    Check(styled.Count == 1 && styled[0].InnerText == "Раз Два",
        "стилизованный абзац: <br> + перевод строки — один пробел: " + DescribeBlocks(styled));

    var single = HtmlToDita.Convert("<p>Раз Два</p>");
    Check(single.Count == 1 && single[0].InnerText == "Раз Два", "обычный один пробел не тронут");

    var explicitBreak = HtmlToDita.Convert("<p>Раз<br>Два</p>");
    Check(explicitBreak.Count == 1 && explicitBreak[0].InnerText == "Раз Два",
        "<br> без перевода строки по-прежнему даёт один пробел");
}
```

В `CoreTests.cs` добавить:

```csharp
[Fact] public void WordLineBreakSpacingTests() => Run(CoreChecks.WordLineBreakSpacingTests);
```

В `WordParagraphPasteTests.cs` добавить проверку, что мягкий перенос не создаёт новый блок и один пробел:

```csharp
[AvaloniaFact]
public void WordSoftLineBreak_AtCaret_KeepsOneSpaceAndOneParagraph()
{
    var (window, author, document) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>", _root);
    var p = document.Root.Descendants().First(n => n.Name == "p");
    author.EditorFor(p)!.FocusEditor("Начало.".Length);
    Dispatcher.UIThread.RunJobs();

    Assert.True(author.PasteHtml("<p class=MsoNormal>Первая строка<br>\r\nвторая строка</p>"));
    author.FlushPendingEdits();

    Assert.Equal("Начало.Первая строка вторая строка", p.InnerText);
    Assert.Equal(new[] { "p" },
        document.Root.FirstElement("conbody")!.ElementChildren().Select(n => n.Name).ToArray());
    window.Close();
}
```

- [ ] **Step 2: Убедиться, что проверки красные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordLineBreakSpacingTests"`

Expected: FAIL для вариантов с `<br>\r\n`: `InnerText` содержит два пробела (`"Первая строка  вторая строка"` / `"Раз  Два"`); проверки без перевода строки уже проходят.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordSoftLineBreak_AtCaret_KeepsOneSpaceAndOneParagraph"`

Expected: FAIL: ожидается `"Начало.Первая строка вторая строка"`, фактически между словами два пробела.

- [ ] **Step 3: Схлопнуть пробел после `<br>` в `AddText`.** В `HtmlToDita.Parser.AddText` после `var value = builder.ToString();` и проверки `if (value.Length == 0) return;` вставить:

```csharp
            // <br> добавляет пробел, а следующий за ним перевод строки HTML превращает ещё в один.
            // Если видимый текст уже кончается пробелом, ведущий пробел куска поглощается:
            // <br>\r\n в Word даёт ровно один пробел.
            if (value[0] == ' ' && _block is { } previous && LastVisibleChar(previous) == ' ')
            {
                value = value[1..];
                if (value.Length == 0)
                {
                    return;
                }
            }
```

После `AppendRun` (перед `AddImage`) добавить:

```csharp
        /// <summary>Последний видимый знак текстовой части узла; null — после текста стоит не текстовый
        /// элемент (ссылка, картинка) или текста нет.</summary>
        private static char? LastVisibleChar(DitaNode node)
        {
            for (var index = node.Children.Count - 1; index >= 0; index--)
            {
                var child = node.Children[index];
                if (child.Kind == NodeKind.Text)
                {
                    if (child.Value.Length > 0)
                    {
                        return child.Value[^1];
                    }
                }
                else if (FormattingWrappers.Contains(child.Name))
                {
                    if (LastVisibleChar(child) is { } last)
                    {
                        return last;
                    }
                }
                else
                {
                    return null;
                }
            }

            return null;
        }
```

`FormattingWrappers` — из Task 2; он объединяет `ph`/`b`/`i`/`u`/`sup`/`sub`/`line-through`, поэтому пробел в конце стилизованного прогона тоже схлопывается. Пробелы не удаляются из настоящего текста: удаляется только второй подряд пробел, когда первый уже завершает текст. Никаких изменений в `WordStyleRules` и `PasteHtmlAtCaret` этот task не требует.

- [ ] **Step 4: Убедиться, что проверки зелёные, и прогнать соседние контракты.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordLineBreakSpacingTests"`

Expected: PASS; все четыре проверки зелёные, `<br>\r\n` даёт один пробел, `<br>` без перевода строки — по-прежнему один.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordSoftLineBreak_AtCaret_KeepsOneSpaceAndOneParagraph"`

Expected: PASS; один `p`, `p.InnerText == "Начало.Первая строка вторая строка"`.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RealWordParagraph_AtCaret_StaysOneParagraph"`

Expected: зафиксировать результат **после Task 3** и сравнить с результатом промежуточного прогона из Task 2 Step 4: PASS после FAIL — причиной был пробел `<br>\r\n`; PASS после PASS — предыдущее исправление уже устранило дефект, это исправление его не сломало; FAIL — ни один из двух подтверждённых дефектов не объясняет разделение. Без зафиксированного промежуточного прогона после Task 2 нельзя делать вывод «причина — Task 3».

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordRealParagraphFixtureTests|FullyQualifiedName~WordEmptyParagraphTests|FullyQualifiedName~HtmlPasteTests|FullyQualifiedName~HtmlPasteFlattenTests|FullyQualifiedName~WordInlineFormattingTests"`

Expected: PASS для существующих проверок; `WordRealParagraphFixtureTests` может оставаться красным по причине, которая ещё не локализована, — это предмет Task 4, а не повод ослаблять его.

- [ ] **Step 5: Закоммитить исправление.**

```powershell
git add src/DitaStudio.Core/Editing/HtmlToDita.cs tests/DitaStudio.Tests/WordParagraphChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs
git commit -m "fix: collapse word line break spacing"
```

---

### Task 4: Диагностика и исправление реального разделения абзаца (шлюз пункта 3)

**Files:**
- Create: `tests/Fixtures/word-two-paragraphs-cfhtml.html`, `tests/Fixtures/word-two-paragraphs-cfhtml.txt`
- Modify: `tests/DitaStudio.Tests/WordParagraphChecks.cs`, `tests/DitaStudio.Tests/CoreTests.cs`, `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs`
- Modify — **только слой, доказанный экспериментом Step 4 и выбранный по таблице Step 6**: `src/DitaStudio.Core/Editing/HtmlToDita.cs`, `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`, `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`, `src/DitaStudio.Presentation/Authoring/InlineContent.cs`, `src/DitaStudio.Presentation/Authoring/BlockOperations.cs`, `src/DitaStudio.Core/Editing/ClipboardClassifier.cs`, `src/DitaStudio.Desktop/Authoring/ClipboardContent.cs`, `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs`, `src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs`
- Modify: `docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md` — записать доказанную причину и минимальное изменение в раздел 3.
- Test — при необходимости точечные регрессии в `tests/DitaStudio.Tests/WordParagraphChecks.cs` и `tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs`.

**Interfaces:**
- Consumes: фикстуры и тесты Task 1; `HtmlToDita.Convert(string, Func<string,string?>?, HtmlToDitaOptions?)`; `ClipboardClassifier.Kind(ClipboardPayload)`; `AuthorView.PasteHtml(string)`; `AuthorView.PlaceInsertPointBefore(DitaNode) -> bool`; `AuthorView.PastePayloadAsync(ClipboardPayload) -> Task<bool>`; `AuthorView.CurrentInsertPoint`; `BlockEditor.FocusEditor(int)`; `DitaNode.Descendants()`.
- Produces: зафиксированная в комментарии теста, в сообщении коммита и в разделе 3 спецификации доказанная причина и минимальное изменение; при необходимости — изменение одного слоя без изменения публичных сигнатур; fixture двух настоящих абзацев; тесты `WordTwoParagraphsFixtureTests` и `RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks`. Если после Task 2/3 исходный падающий тест стал зелёным без новых правок production, этот task только фиксирует причину по промежуточным прогонам, дописывает спецификацию, добавляет регрессии и коммитит их.

- [ ] **Step 1: Зафиксировать реальный буфер с двумя настоящими абзацами Word.** В Word 16 набрать два соседних обычных абзаца с разным текстом (без мягких переносов и без пустых абзацев), выделить оба целиком и скопировать `Ctrl+C`; сразу выполнить:

```powershell
function Save-WordClipboard([string]$name) {
    $script = Join-Path $env:TEMP "capture-$name.ps1"
    @'
Add-Type -AssemblyName System.Windows.Forms
$html = [System.Windows.Forms.Clipboard]::GetDataObject().GetData('HTML Format', $false)
if ($null -eq $html) { throw 'HTML Format is missing: copy the two paragraphs in Word again' }
$text = [System.Windows.Forms.Clipboard]::GetText()
$out = 'C:\WibeProjects\DitaStudio\tests\Fixtures'
[IO.Directory]::CreateDirectory($out) | Out-Null
[IO.File]::WriteAllText((Join-Path $out '__NAME__.html'), [string]$html, [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $out '__NAME__.txt'), [string]$text, [Text.UTF8Encoding]::new($false))
'@.Replace('__NAME__', $name) | Set-Content -Encoding utf8BOM $script
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File $script
}
Save-WordClipboard 'word-two-paragraphs-cfhtml'
```

Проверить `Get-Content tests\Fixtures\word-two-paragraphs-cfhtml.html -TotalCount 3` (`Version:0.9`) и что `.txt` содержит две непустые строки после замены `\r\n`/`\r` на `\n`. Эта фикстура — защита от «склеить все соседние `<p>`»; она не заменяет фикстуру Task 1.

- [ ] **Step 2: Добавить регрессию «два настоящих абзаца остаются двумя».** В `WordParagraphChecks.cs` добавить:

```csharp
internal static void WordTwoParagraphsFixtureTests()
{
    Section("Word: два настоящих абзаца — два блока");
    var html = File.ReadAllText(WordFixture("word-two-paragraphs-cfhtml.html"));
    var text = File.ReadAllText(WordFixture("word-two-paragraphs-cfhtml.txt"));
    var expected = text.Replace("\r\n", "\n").Replace('\r', '\n')
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(Compact)
        .ToArray();
    Check(expected.Length == 2, "в фикстуре два настоящих абзаца: " + expected.Length);
    var blocks = HtmlToDita.Convert(html, options: new HtmlToDitaOptions(FlattenLists: true));
    Check(blocks.Count == 2 && blocks.All(b => b.Name == "p"),
        "два настоящих абзаца Word дают два p: " + DescribeBlocks(blocks));
    Check(blocks.Count == 2 && blocks.Select(b => Compact(b.InnerText)).SequenceEqual(expected),
        "границы двух абзацев сохранены: " + string.Join(" | ", blocks.Select(b => Compact(b.InnerText))));
}
```

В `CoreTests.cs` добавить:

```csharp
[Fact] public void WordTwoParagraphsFixtureTests() => Run(CoreChecks.WordTwoParagraphsFixtureTests);
```

В `WordParagraphPasteTests.cs` добавить:

```csharp
[AvaloniaFact]
public async Task RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks()
{
    var html = File.ReadAllText(Fixture("word-two-paragraphs-cfhtml.html"));
    var plain = File.ReadAllText(Fixture("word-two-paragraphs-cfhtml.txt"));
    var expected = plain.Replace("\r\n", "\n").Replace('\r', '\n')
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(Compact)
        .ToArray();
    Assert.Equal(2, expected.Length);

    var (window, author, document) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>", _root);
    var body = document.Root.FirstElement("conbody")!;
    Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().ElementAt(1)));
    Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Html: html, Text: plain)));
    author.FlushPendingEdits();

    Assert.Equal(new[] { "p", "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
    Assert.Equal(expected, body.ElementChildren().Skip(1).Take(2).Select(n => Compact(n.InnerText)).ToArray());
    Assert.Equal("Второй.", body.ElementChildren().Last().InnerText);
    window.Close();
}
```

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordTwoParagraphsFixtureTests"`

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks"`

Expected: PASS до любой правки Task 4; это регрессионный замок против «любого слияния `<p>`». Если один из тестов уже красный, зафиксировать фактическое число абзацев в `Note` и считать это ещё одним доказанным симптомом; не ослаблять ожидание «два».

- [ ] **Step 3: Зафиксировать момент, когда тест Task 1 стал зелёным, только по промежуточным прогонам.** Нужны оба результата: из Task 2 Step 4 (прогон `RealWordParagraph_AtCaret_StaysOneParagraph` после исправления пустого абзаца и **до** Task 3) и из Task 3 Step 4 (тот же тест после исправления пробела). Если хотя бы один промежуточный прогон не был зафиксирован, его результат нельзя восстановить по одному только зелёному тесту после Task 3; в этом случае вернуться к коммиту Task 2 в отдельном чистом worktree/`git stash`-проверке и получить именно промежуточный результат, не меняя выводы задним числом. Затем выполнить оба теста Task 1 в текущем состоянии:

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordRealParagraphFixtureTests"`

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RealWordParagraph_AtCaret_StaysOneParagraph"`

Если Desktop-тест был красным до Task 2, стал зелёным на коммите Task 2 (`fix: drop empty styled word paragraphs`) и остался зелёным после Task 3 — причина в пустом стилизованном абзаце. Если он был красным после Task 2 и стал зелёным после Task 3 (`fix: collapse word line break spacing`) — причина в пробеле `<br>\r\n`. Если он был зелёным уже после Task 2, вывод «причина — Task 3» запрещён. Записать в комментарий над `RealWordParagraph_AtCaret_StaysOneParagraph`: какой коммит и какой именно дефект устранён, оба промежуточных результата и _фактическое_ сообщение красного прогона (число `p`, границы текста). После этого новых правок production не требуется: перейти к Step 7. Если Desktop-тест всё ещё красный — продолжить Step 4; причина не в этих двух дефектах или действует вместе с ними.

- [ ] **Step 4: Прогнать пробу по слоям.** Проверяемые гипотезы: **H1** — граница лишнего блока создаётся в `HtmlToDita` (`Parser.OpenTag`/`StartBlock`/`Fragment`/flatten); **H2** — `PasteHtmlAtCaret` относит часть абзаца в `rest` или делит его `BlockOperations.SplitBlock`; **H3** — формат буфера не доходит до HTML-разбора (`ClipboardContent`/`ClipboardClassifier`); **H4** — `BlockEditor`/`InlineContent.InsertFragment` вставляет перевод строки в однострочный документ; **H5** — `AuthorView` выбрал не тот путь вставки (`CurrentInsertPoint`/`_activeEditor`/`editor is null` при курсоре в тексте). В `WordParagraphPasteTests.cs` уже есть `Probe(html, plain)` и `_output.WriteLine`; в `WordParagraphChecks.cs` уже есть `Note`. Запустить с подробным выводом:

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordRealParagraphFixtureTests" --logger "console;verbosity=detailed"`

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RealWordParagraph_AtCaret_StaysOneParagraph" --logger "console;verbosity=detailed"`

Прочитать: `kind` (должен быть `Html`; иначе слой классификации), `blocks` и `block.Name` из `Probe`, `Note` с XML блоков, `body.ElementChildren` после вставки. Если этих данных недостаточно или нужно увидеть, где именно открылся новый блок, временно добавить замеры в перечисленные ниже места и после прогона удалить их; файл замера — `%TEMP%\ditastudio-word-paste.log`:

1. `src/DitaStudio.Core/Editing/HtmlToDita.cs`, `Parser.OpenTag`, ветка `if (BlockTags.Contains(name) || name is "ul" or "ol" or "li" or "table" ...) { ... }` (около строк 384–388), перед `FlushBlock()`:

```csharp
System.IO.File.AppendAllText(
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ditastudio-word-paste.log"),
    $"[HtmlToDita] <{name}> attrs={attributes}; closing={(_block is null ? "-" : _block.Name + "[" + _block.InnerText + "]")}{Environment.NewLine}");
```

2. `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`, в `PasteHtml`, сразу после вычисления `var editor = ...` (около строки 56):

```csharp
System.IO.File.AppendAllText(
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ditastudio-word-paste.log"),
    $"[PasteHtml] editor={(editor is null ? "null" : editor.Node.Name)} active={_activeEditor is not null} current={CurrentNode?.Name} same={_activeEditor is not null && ReferenceEquals(_activeEditor.Node, CurrentNode)} ordered={_activeEditor is not null && _order.Contains(_activeEditor)} insertPoint={CurrentInsertPoint is not null}{Environment.NewLine}");
```

3. Там же, в `PasteHtmlAtCaret`, сразу после строк `var leading = blocks.TakeWhile(...)` и `var rest = blocks.Skip(...)` (около строк 195–196):

```csharp
System.IO.File.AppendAllText(
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ditastudio-word-paste.log"),
    $"[PasteHtmlAtCaret] blocks={string.Join(",", blocks.Select(b => b.Name))} leading={leading.Count} rest={rest.Count} caret={editor.CaretOffset} head={editor.Node.Name}{Environment.NewLine}");
```

4. `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`, в `PastePlainTextAsync` после получения `payload` (около строки 1094): заменить `switch (ClipboardClassifier.Kind(payload))` на `var kind = ClipboardClassifier.Kind(payload);` и записать `kind`, длины `Html`/`Text` перед `switch (kind)`:

```csharp
var kind = ClipboardClassifier.Kind(payload);
System.IO.File.AppendAllText(
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ditastudio-word-paste.log"),
    $"[BlockEditor] kind={kind} htmlLength={payload.Html?.Length ?? 0} textLength={payload.Text?.Length ?? 0}{Environment.NewLine}");
switch (kind)
```

5. `src/DitaStudio.Desktop/Authoring/ClipboardContent.cs`, `ReadHtmlAsync`, перед `return html;` в цикле форматов (около строки 37–40):

```csharp
System.IO.File.AppendAllText(
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ditastudio-word-paste.log"),
    $"[ClipboardContent] format={format} length={html.Length} head={html[..Math.Min(80, html.Length)].Replace("\r", "\\r").Replace("\n", "\\n")}{Environment.NewLine}");
```

Повторить проблемный тест, затем прочитать `Get-Content (Join-Path $env:TEMP 'ditastudio-word-paste.log') -Tail 120`. Временные записи удалить полностью до коммита (`git diff` не должен содержать ни одной строки `ditastudio-word-paste.log`).

- [ ] **Step 5: Локализовать причину на реальном фрагменте, затем при необходимости добавить минимальный синтетический тест.** Сначала убедиться, что реальный тест Task 1 красный до правки (зелёным он станет только после правки в следующем шаге). Только после этого получить из фактического `.html` уменьшенный фрагмент: взять содержимое между `<!--StartFragment-->`/`<!--EndFragment-->`, последовательно убирать `<style>`, служебные комментарии, неизвестные Word-теги и атрибуты по одному; после каждого удаления запускать только тест Task 1. Последнее удаление, после которого тест перестаёт падать, и есть триггер; сохранить оставшийся минимальный HTML как отдельную проверку `HtmlToDita`/`PasteHtml` **только для доказанного слоя** и убедиться, что она красная до правки в Step 6. Нельзя в этом шаге подменять реальную фикстуру или ослаблять `Assert` числа абзацев.

- [ ] **Step 6: Выбрать слой по доказанному наблюдению и внести минимальную правку.** Использовать таблицу; менять можно **только** выбранную строку, а не сразу несколько слоёв.

| Наблюдение на фактическом CF_HTML | Доказанный слой | Файлы-кандидаты для правки | Минимальная правка | Обязательные проверки |
|---|---|---|---|---|
| `ClipboardClassifier.Kind(payload) != ClipboardKind.Html` (например, `Text`) | чтение/классификация формата буфера | `ClipboardContent.cs` (`ReadHtmlAsync`, `ReadPayloadAsync`, `AsText`), `ClipboardClassifier.Kind`, `HtmlToDita.LooksLikeHtml` | Признать фактический CF_HTML HTML-ом в том самом месте, где он ошибочно не признан. Не менять порядок HTML → картинка → текст и не трогать `PasteHtml` | `ClipboardClassifierTests`; новый тест на фактический CF_HTML = `Html`; полная цепочка Task 1 |
| `Kind == Html`, но `HtmlToDita.Convert(...)` возвращает больше одного блока для одного визуального абзаца (или единственный блок не `p`) | граница блока в HTML-разборе | `HtmlToDita.cs`: `Fragment`, `Parser.OpenTag` и проверка `BlockTags`/`InlineTags`, `StartBlock`, `FlushBlock`, `FlattenInto`/`FlattenList`; `WordStyleRules.cs` не менять, если он не порождает блоки | Устранить одну ложную границу: не начинать новый блок для доказанной служебной обёртки Word либо исправить срез `Fragment`. Нельзя реализовывать как «склеить соседние `<p>`» и нельзя менять границы настоящих `<p>` | Task 1 Core+Desktop; `WordTwoParagraphsFixtureTests` = 2; `RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks` = 2 p; все `HtmlPaste*`, `Word*Formatting*` |
| `Convert` даёт ровно один `p`, но после `PasteHtml` при курсоре в тексте `body.ElementChildren()` содержит больше одного блока или текущий `p` разделён; в журнале `leading`/`rest` видно `rest > 0` | путь `PasteHtmlAtCaret`/`SplitBlock` | `AuthorView.Paste.cs` (`PasteHtmlAtCaret`, `CanPasteHtmlAtCaret`, `PlaceAfterSplit`), `BlockOperations.SplitBlock`, `InlineContent.InsertFragment` | Исправить одно условие, которое ошибочно относит абзац в `rest` или разрешает разрез. Настоящие таблицы и прочие структурные блоки по-прежнему вставляются после разделения текущего блока | Task 1 Desktop; существующий `PasteHtml_FromWord_TableAtCaretSplitsParagraphAtCursor`; вставка списка в текст; `RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks` |
| `Convert` даёт один `p`, в журнале `rest == 0`, но после `PasteHtml`/`InsertFragment` редактор показывает несколько абзацев или в `editor.Text` есть `\n`, `\r`, `\u2028`, `\u2029` | разделение при вставке фрагмента в `BlockEditor` | `BlockEditor.cs` (`InsertFragment`, `PastePlainTextAsync`), `InlineContent.cs` (`InsertFragment`, `AppendChild`, `Replace`), `HtmlToDita.AddText` (если перевод строки проходит оттуда) | Не допускать перевод строки в однострочный `Document`: нормализовать его до `InsertFragment`/`AppendChild` или в `AddText`; текст и `TextDocument` не должны получать лишних пробелов | Task 1 Desktop; Task 3 `WordLineBreakSpacingTests` и `WordSoftLineBreak_AtCaret_KeepsOneSpaceAndOneParagraph`; `editor.Text` одного `p`; `WordFormattingPasteTests` |
| Тест воспроизводится только через `CurrentInsertPoint`/`PastePayloadAsync`, либо в журнале `editor=null`, `same=false` при видимом курсоре в тексте | выбор пути вставки/активный редактор | `AuthorView.Paste.cs` (условие `editor`), `AuthorView.Building.cs` (`editor.Focused`, назначение `_activeEditor`), `AuthorView.InsertPoint.cs` (`PasteAtInsertPointAsync`, `ClearInsertPoint`), `BlockEditor.PastePlainTextAsync` (диспетчеризация) | Восстановить фактический активный редактор/передачу `HtmlPasteRequested`; не подменять блочную вставку слиянием. Если пользователь действительно выделил блок или стоял на чёрте между блоками, вставка **разных настоящих** абзацев отдельными блоками — штатное поведение, а не дефект | Повторить ровно действия пользователя; `ClipboardInsertionTests`; `RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks`; `PasteFromWordTests` |

Если ни одна строка не подтверждается, зафиксировать в отчёте, какие слои исключены и какие данные нужны от пользователя; не менять код наугад и не считать пункт 3 завершённым.

- [ ] **Step 7: Записать доказанную причину и минимальное изменение в спецификацию.** В `docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md`, в разделе `### 3. Вставка абзаца из Word`, заменить абзац, начинающийся словами «После шага 3 в спецификации фиксируется уже доказанная причина…», на фактические результаты диагностики. Записать три обязательных факта, взятых только из зафиксированных прогонов и журнала:

1. **Доказанная причина:** версия Word, имя фикстуры, что показал красный прогон (фактическое число блоков и границы текста) и какое именно исправление — Task 2, Task 3 или правка этого task — сделало тест зелёным по промежуточному прогону.
2. **Минимальное изменение:** конкретный файл, метод, условие и изменение до/после; если это исправление Task 2 или Task 3 — сослаться на его коммит, а не придумывать новое.
3. **Регрессии:** реальный один абзац при курсоре в тексте, два настоящих абзаца в точке между блоками, мягкий перенос внутри абзаца, список и таблица при курсоре.

Старую гипотезу с перечислением возможных причин удалить, а не оставлять рядом с доказанной; если диагностика не дошла до доказанной причины, этот шаг не выполняется и пункт 3 не считается закрытым.

- [ ] **Step 8: Обязательные регрессии и коммит.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordRealParagraphFixtureTests|FullyQualifiedName~WordTwoParagraphsFixtureTests|FullyQualifiedName~WordEmptyParagraphTests|FullyQualifiedName~WordLineBreakSpacingTests|FullyQualifiedName~HtmlPasteTests|FullyQualifiedName~HtmlPasteFlattenTests|FullyQualifiedName~WordStyleRulesTests|FullyQualifiedName~WordInlineFormattingTests|FullyQualifiedName~WordTableFormattingTests|FullyQualifiedName~LeadingFormatTransferTests|FullyQualifiedName~ClipboardClassifierTests"`

Expected: PASS. В частности: реальный один абзац → один `p`; реальные два абзаца → два `p`; мягкий перенос остаётся внутри одного `p`; пустой стилизованный абзац отброшен; `HtmlPaste*`, `Word*Formatting*`, `ClipboardClassifierTests` зелёные.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordParagraphPasteTests|FullyQualifiedName~PasteFromWordTests|FullyQualifiedName~WordFormattingPasteTests|FullyQualifiedName~FootnoteClipboardTests|FullyQualifiedName~ClipboardInsertionTests"`

Expected: PASS. Обязательно остаются зелёными: `PasteHtml_FromWord_FlattensListAndKeepsMergedTableAtCaret`, `PasteHtml_FromWord_InsertsTextAndFlattenedListAtCaret_NotNewBlocks`, `PasteHtml_FromWord_TableAtCaretSplitsParagraphAtCursor`, все `FootnoteClipboardTests` и `ClipboardInsertionTests`.

```powershell
git add tests/Fixtures/word-two-paragraphs-cfhtml.html tests/Fixtures/word-two-paragraphs-cfhtml.txt tests/DitaStudio.Tests/WordParagraphChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordParagraphPasteTests.cs docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md
# добавить в git add ровно один доказанный файл production-слоя из Step 6, если правка была
git commit -m "fix: establish cause of word paragraph split"
```

После коммита попросить пользователя повторить исходное действие с тем же абзацем Word в «Авторе» и убедиться, что он остался одним абзацем, без лишнего пробела/пустого блока. Автоматический тест на реальной фикстуре обязателен, но ручное повторение исходного сценария его не заменяет.

---

### Task 5: Документация и общие ворота

**Files:**
- Modify: `README.md`
- Modify: `USAGE.md`
- Modify: `samples/DitaStudioGuide/tasks/edit-content.dita`
- Modify: `samples/DitaStudioGuide/concepts/author-mode.dita`
- Modify: `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`

**Interfaces:**
- Consumes: доказанное поведение Task 4: один абзац Word остаётся одним, мягкий перенос даёт один пробел, пустой стилизованный абзац не создаёт блок, несколько настоящих абзацев в точке между блоками остаются разными абзацами.
- Produces: согласованные пользовательские описания без новых обещаний и без новых снимков интерфейса (новых пунктов меню нет). Документация не утверждает поведение, если шлюз Task 4 не закрыт.

- [ ] **Step 1: Обновить `README.md`.** В абзаце «Вставка из Word» после слов о списках Word добавить:

> Один абзац Word, вставленный в текст, не делится на несколько абзацев: мягкий перенос внутри него даёт один пробел, а пустой абзац без видимого текста не создаёт блок. Настоящие несколько абзацев Word, вставленные в отмеченную точку между блоками, остаются разными абзацами.

- [ ] **Step 2: Обновить `USAGE.md`.** После абзаца «При вставке в текущий абзац оформление вставленного текста остаётся на нём; …» в разделе «Вставка из Word и картинок из буфера» добавить:

> **Один абзац Word остаётся одним абзацем.** При вставке в текст абзац Word не разрывается на несколько абзацев: мягкий перенос (`<br>`) внутри него становится одним пробелом и не создаёт границу абзаца. Пустой абзац Word — в том числе с унаследованными размером, цветом и начертанием — не создаёт пустой блок и лишний пробел. Несколько настоящих абзацев Word при вставке в отмеченную точку между блоками по-прежнему остаются отдельными абзацами.

- [ ] **Step 3: Обновить оба руководства.** В `samples/DitaStudioGuide/tasks/edit-content.dita`, в абзаце про списки Word (после «сразу после своего пункта»), добавить предложение:

> Один абзац Word при вставке в текст остаётся одним абзацем: мягкий перенос внутри него становится одним пробелом, а пустой абзац Word не создаёт пустого блока.

В `samples/DitaStudioGuide/concepts/author-mode.dita`, в абзаце про вставку из Word (после слов о списках и сохранении оформления), добавить:

> Один абзац Word при вставке в текст не разрывается: мягкий перенос внутри него остаётся одним пробелом, а пустой абзац Word не создаёт пустого блока.

В `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`, в абзаце про вставку из Word, после слов о сохранении жирного/курсива/цвета, добавить:

> Один абзац Word при вставке в текст остаётся одним абзацем; мягкий перенос внутри него становится одним пробелом, а пустые абзацы Word не создают блоков.

Угловые скобки в DITA-исходниках не писать буквально: если нужен `<br>`, использовать `<codeph>&lt;br&gt;</codeph>`.

- [ ] **Step 4: Прогнать полные ворота после всех задач.**

Run: `dotnet build DitaStudio.sln -c Debug`

Expected: 0 ошибок.

Run: `dotnet test tests\DitaStudio.Tests`

Expected: все разделы PASS, включая новые `WordRealParagraphFixtureTests`, `WordEmptyParagraphTests`, `WordLineBreakSpacingTests`, `WordTwoParagraphsFixtureTests` и прежние `HtmlPaste*`, `Word*Formatting*`, `ClipboardClassifierTests`.

Run: `dotnet test tests\DitaStudio.Desktop.Tests`

Expected: все headless-тесты PASS, включая `WordParagraphPasteTests`, `PasteFromWordTests`, `WordFormattingPasteTests`, `FootnoteClipboardTests`, `ClipboardInsertionTests`.

Вручную (на настоящем Word 16, не вместо автоматических тестов) выполнить исходный сценарий пользователя: скопировать тот же абзац, поставить курсор внутрь существующего абзаца и вставить `Ctrl+V`; убедиться в одном абзаце, одном пробеле на месте мягкого переноса и отсутствии пустого блока. Скопировать два настоящих абзаца Word, поставить чёрту между блоками и вставить `Ctrl+V`; убедиться, что получилось два абзаца. Вставить список Word при курсоре в тексте — убедиться, что он стал текстом в текущем абзаце. Вставить таблицу при курсоре в тексте — убедиться, что абзац по-прежнему делится штатным образом.

- [ ] **Step 5: Закоммитить документацию.**

```powershell
git add README.md USAGE.md samples/DitaStudioGuide/tasks/edit-content.dita samples/DitaStudioGuide/concepts/author-mode.dita samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita
git commit -m "docs: describe word paragraph paste"
```

## Self-review перед исполнением

- Покрытие спецификации: реальный CF_HTML и падающее воспроизведение — Task 1; подтверждённый дефект пустого стилизованного абзаца с `font-size`/`color`/`font-weight`/`font-style` и сохранением текста/картинки/ссылки — Task 2; нормализация `<br>\r\n` и мягкого переноса — Task 3; локализация причины реального разделения, гипотезы по слоям, парные применения `PasteHtmlAtCaret`, проверка двух настоящих абзацев, запрет слияния любых `<p>` и запись доказанной причины с минимальным изменением в раздел 3 спецификации — Task 4; документация и общие ворота — Task 5. RTF, приоритеты форматов без доказанной причины и изменения шапки/отступа/переназначения в план не входят.
- Все имена-потребители объявлены до использования: `WordFixture`, `Compact`, `WordEmptyParagraphTests`, `DescribeBlocks`, `WordLineBreakSpacingTests`, `LastVisibleChar`, `WordTwoParagraphsFixtureTests`, `RealWordTwoParagraphs_AtInsertSlot_StayTwoBlocks`, `Probe`. `HasVisibleContent` и `FormattingWrappers` определены в Task 2 и используются в Task 3; `LastVisibleChar` использует `FormattingWrappers` после его появления.
- Публичные сигнатуры `HtmlToDita.Convert`, `ClipboardClassifier.Kind`, `AuthorView.PasteHtml`, `AuthorView.PastePayloadAsync` не меняются. Task 4 меняет только один доказанный production-слой; кандидаты перечислены с точными местами и критериями выбора.
- Desktop-тесты Task 1–4 используют `Show(xml, _root)` с временным `DitaProject` и `document.FilePath`, а настоящий тест Task 1 проходит через `ClipboardContent.ReadPayloadAsync` → `ClipboardClassifier.Kind` → `BlockEditor.PastePlainTextAsync` → `HtmlPasteRequested` → `AuthorView.PasteHtml` → `HtmlToDita`. Причину Task 2 или Task 3 разрешено называть только по промежуточным прогонам после Task 2 и после Task 3; в Task 4 минимальный красный тест фиксируется до правки, а доказанная причина записывается в спецификацию.
- Проверки Task 1 фиксируют настоящий CF_HTML и обязаны быть красными до исправления; синтетические проверки подтверждённых дефектов — Tasks 2–3; минимальный синтетический тест для неизвестной причины добавляется только в Task 4 после локализации. Полный прогон и сборка выполняются в Task 5 после последнего изменения документации и кода.
