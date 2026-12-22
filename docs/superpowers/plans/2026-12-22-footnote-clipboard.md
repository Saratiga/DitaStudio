# Сноски в буфере обмена — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сноска Word и фрагмент DITA со сноской, скопированные в системный буфер, вставляются в «Автора» как настоящая `fn` с содержимым и участвуют в общей отмене.

**Architecture:** В Core появляются чистый импорт Word-разметки в DITA и самодостаточный HTML-кодек внутреннего выделения. Desktop только получает/записывает несколько форматов системного буфера, передаёт узлы в существующие планировщик вставки и редактор. Никакого глобального `LastCopied` для распознавания сноски не требуется.

**Tech Stack:** .NET 8, C#, Avalonia 11.3.22 clipboard/DataTransfer, xUnit, Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-author-clipboard-dictionary-tables-hints-design.md`, раздел «1. Сноски в буфере обмена».

## Global Constraints

- Поддерживаются сноски Word из HTML-буфера и внутреннее копирование текста DitaStudio; концевые сноски и импорт DOCX-файла не входят в объём.
- Определение Word связывается по якорю. Обычные ссылки не переписываются; обратная ссылка `_ftnref…` удаляется. Повторная ссылка получает копию содержимого `fn`.
- Внешний HTML — недоверенные данные. В DITA попадают только элементы, допустимые существующим каталогом и `HtmlToDita`.
- Внутреннее выделение переносится целиком через системный буфер, включая форматирование и `fn`; плоский текст остаётся читаемым и не содержит XML/скрытого текста сносок.
- Вставка в недопустимую позицию не изменяет документ и историю отмены и не заменяется вставкой текста. Успешная вставка — один шаг отмены, новые `id` уникальны.

---

### Task 1: Импорт сносок Word в Core

**Files:**
- Create: `src/DitaStudio.Core/Editing/FootnoteHtml.cs`
- Test: `tests/DitaStudio.Tests/FootnoteChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Consumes: `HtmlToDita.Convert(string, Func<string,string?>?, HtmlToDitaOptions?)`, `DitaDocument.Parse`.
- Produces: `sealed record FootnoteConversion(IReadOnlyList<DitaNode> Blocks, string? Error, bool HadFootnotes)`; `FootnoteHtml.Convert(string html, Func<string,string?>? imageResolver = null, HtmlToDitaOptions? options = null)` возвращает `FootnoteConversion`.

- [ ] **Step 1: Добавить мягкий раздел и падающий тест Word.**

В `FootnoteChecks.cs`:

```csharp
internal static partial class CoreChecks
{
    private const string WordFootnotes = """
        <html><body>
        <!--StartFragment-->
        <p class=MsoNormal>Первый<sup><a href="#_ftn1" name="_ftnref1">[1]</a></sup> и второй<sup><a href="#_ftn2">[2]</a></sup>.</p>
        <div style='mso-element:footnote-list'>
          <div style='mso-element:footnote' id=ftn1>
            <p class=MsoFootnoteText><a href="#_ftnref1" name="_ftnref1">[1]</a> Сноска <b>один</b>.</p>
          </div>
          <div style='mso-element:footnote' id=ftn2>
            <p class=MsoFootnoteText><a href="#_ftnref2">[2]</a> Сноска два.</p>
          </div>
        </div>
        <!--EndFragment-->
        </body></html>
        """;

    internal static void FootnoteTests()
    {
        Section("Сноски Word и внутренний буфер сносок");
        var converted = FootnoteHtml.Convert(WordFootnotes);
        Check(converted.Error is null && converted.HadFootnotes, "Word-разметка распознана без ошибки");
        var paragraph = converted.Blocks.Single();
        Check(paragraph.Name == "p" && paragraph.Descendants().Count(n => n.Name == "fn") == 2,
            "два определения стали двумя fn в абзаце");
        Check(paragraph.ElementChildren().Count(n => n.Name == "p") == 0,
            "определения сносок не остались отдельными абзацами");
        var firstFn = paragraph.Descendants().First(n => n.Name == "fn");
        Check(firstFn.InnerText.Contains("Сноска один") && !firstFn.InnerText.Contains("[1]"),
            "содержимое сноски перенесено, номер и обратная ссылка убраны");
        Check(firstFn.Descendants().Any(n => n.Name == "b" && n.InnerText == "один"),
            "оформление внутри сноски сохранено");
    }
}
```

Добавьте `using DitaStudio.Core.Model;` и строку
`[Fact] public void FootnoteTests() => Run(CoreChecks.FootnoteTests);` в `CoreTests.cs`.

- [ ] **Step 2: Запустить и убедиться, что тест падает.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FootnoteTests`

Expected: ошибка компиляции: `FootnoteHtml` не найден.

- [ ] **Step 3: Реализовать импорт.**

`FootnoteHtml.Convert` выполняет два прохода. На первом небольшой сканер тегов находит:
- определения с `mso-element:footnote` (или `id="ftnN"` при ссылке на `#_ftnN`) и их границы;
- ссылки `a[href="#_ftnN"]`. Явная ссылка без определения и определение без ссылки — `Error` с понятным русским текстом, `HadFootnotes = true`, `Blocks` пусты.

На втором проходе определения изымаются из исходного потока, а каждая ссылка заменяется уникальным текстовым маркером в диапазоне частного использования (`\uE000` + индекс + `\uE001`). Полученный HTML проходит `HtmlToDita.Convert`. Затем текстовые узлы-маркеры заменяются на `DitaNode.Element("fn")`, в который вложены блоки из `HtmlToDita.Convert(innerHtml)`; если `innerHtml` даёт один `p`, его дети переносятся в `fn` без лишнего абзаца. Внутренние `_ftnref…` удаляются до конвертации. Результирующие блоки проверяются по `DitaValidator` без стилевых правил: ошибка модели возвращается в `Error`, документ не выдаётся как успешный. Плейсхолдеры на границе inline-элементов не теряются: если `HtmlToDita` оставил маркер внутри `b`/`i`, `fn` вставляется на это место, а пустая обёртка без содержимого убирается.

`HtmlToDita` меняется только там, где нужно сохранить текст произвольных символов частного использования; если сканер уже сохраняет маркер, изменений в нём нет. Не используйте `Regex.Replace` для определения границ `div`: вложенные определения и `</div>` внутри вложенных элементов дают неверное изъятие.

- [ ] **Step 4: Расширить проверки импорта и добиться PASS.**

Добавьте в `FootnoteTests` проверки: обратная ссылка не стала `xref`; обычная `<a href="https://example.com">` осталась `xref`; повторный `<a href="#_ftn1">` создаёт вторую `fn` с тем же текстом; ссылка на отсутствующий `_ftn99` даёт непустой `Error`; текст вокруг сносок и пробел между «Первый» и «и второй» сохранены; результат проходит валидатор без ошибок. Запустите:

`dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FootnoteTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/FootnoteHtml.cs tests/DitaStudio.Tests/FootnoteChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: import Word footnotes as DITA footnotes"
```

### Task 2: Внутренний кодек и классификатор

**Files:**
- Create: `src/DitaStudio.Core/Editing/FootnoteClipboard.cs`
- Modify: `src/DitaStudio.Core/Editing/ClipboardClassifier.cs`
- Test: `tests/DitaStudio.Tests/FootnoteChecks.cs`, `tests/DitaStudio.Tests/ClipboardClassifierChecks.cs`

**Interfaces:**
- Produces: `sealed record InlineClipboard(string Html, string PlainText)`; `FootnoteClipboard.Encode(IReadOnlyList<DitaNode> inline, string plainText)`; `FootnoteClipboard.TryDecode(string? html, out IReadOnlyList<DitaNode> nodes, out string? error)`; `FootnoteClipboard.ContainsFootnote(DitaNode node)` и `ContainsFootnote(IEnumerable<DitaNode> nodes)`.
- Изменяет: `ClipboardKind` получает `DitaInline` сразу после `Empty` в приоритете; `ClipboardClassifier.Kind` вызывает `FootnoteClipboard.TryDecode` до `HtmlToDita.LooksLikeHtml`.

- [ ] **Step 1: Написать падающие проверки round-trip и классификации.**

```csharp
var source = DitaDocument.Parse(
    "<concept id=\"c\"><title>Т</title><conbody><p>Текст <b>жирный</b> <fn><p>Сноска <i>курсив</i></p></fn> конец</p></conbody></concept>");
var children = source.Root.FirstElement("conbody")!.FirstElement("p")!.Children.ToList();
Check(FootnoteClipboard.ContainsFootnote(children[2]), "fn найден в выделенных inline-узлах");
var encoded = FootnoteClipboard.Encode(children, "Текст жирный  конец");
Check(!encoded.PlainText.Contains("<fn") && !encoded.PlainText.Contains("base64"),
    "плоский текст читаемый и не содержит служебного XML");
Check(FootnoteClipboard.TryDecode(encoded.Html, out var decoded, out var error) &&
      string.Join("", decoded.Select(XmlSerializer.ToXml)) == string.Join("", children.Select(XmlSerializer.ToXml)),
    "HTML-вариант самодостаточно восстанавливает форматирование и fn");
Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: encoded.Html, Text: encoded.PlainText)) == ClipboardKind.DitaInline,
    "внутреннее выделение распознаётся раньше общего HTML");
Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "<p>обычный</p>")) == ClipboardKind.Html,
    "обычный HTML остаётся Html");
```

Добавьте проверку испорченного маркера: `TryDecode("<div data-ditastudio-inline=\"%%%\">x</div>", ...)` возвращает `false` и непустой `error`. Для внутреннего маркера используйте `<div data-ditastudio-inline="base64-UTF8-фрагмента-DITA">` вокруг экранированного читаемого текста. Фрагмент — конкатенация `XmlSerializer.ToXml` дочерних inline-узлов; декодер разбирает его как детей служебного корня, пропускает только элементы, известные каталогу как inline (включая `fn`), и не исполняет никаких тегов. Base64 декодируется строго UTF-8; ошибки `FormatException`, `DecoderFallbackException`, `XmlException` возвращаются как `error`.

- [ ] **Step 2: Запустить проверки и увидеть отсутствие типа/значения enum.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FootnoteTests|FullyQualifiedName~CoreTests.ClipboardClassifierTests`

Expected: FAIL компиляции.

- [ ] **Step 3: Реализовать кодек и порядок классификатора.**

`Encode` кодирует UTF-8 без BOM в Base64, окружающий видимый текст — через `WebUtility.HtmlEncode`. `TryDecode` ищет только собственный атрибут, разбирает фрагмент через `DitaDocument.Parse($"<dita-studio-inline>{xml}</dita-studio-inline>")`; если в нём есть блочный или неизвестный каталогу элемент, возвращает `false`. `ContainsFootnote` обходит узлы и потомков и ищет `Name == "fn"`.

В `ClipboardClassifier.Kind` первой проверкой после `Empty` поставьте `FootnoteClipboard.TryDecode(payload.Html, out _, out _)`. Убедитесь, что `ClipboardPayload` не нуждается в новом поле и что `Payload.Text` не обязан совпадать с чем-либо: источник истины — HTML-вариант системного буфера.

- [ ] **Step 4: Добиться PASS и зафиксировать задачу.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FootnoteTests|FullyQualifiedName~CoreTests.ClipboardClassifierTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/FootnoteClipboard.cs src/DitaStudio.Core/Editing/ClipboardClassifier.cs tests/DitaStudio.Tests/FootnoteChecks.cs tests/DitaStudio.Tests/ClipboardClassifierChecks.cs
git commit -m "feat: preserve DITA footnotes in internal clipboard HTML"
```

### Task 3: Системный буфер читает и пишет HTML вместе с текстом

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/ClipboardContent.cs`
- Test: `tests/DitaStudio.Desktop.Tests/FootnoteClipboardTests.cs`

**Interfaces:**
- Produces: `Task ClipboardContent.WriteRichAsync(IClipboard clipboard, string text, string html)`; существующий `ReadHtmlAsync(IClipboard)` уже читает HTML из системного буфера и используется без замены.

- [ ] **Step 1: Написать headless-проверку двух форматов.**

```csharp
[AvaloniaFact]
public async Task RichClipboard_KeepsHtmlAndPlainText()
{
    var author = new AuthorView();
    var window = new Window { Width = 500, Height = 300, Content = author };
    window.Show();
    var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
    await ClipboardContent.WriteRichAsync(clipboard, "Текст 1", "<p>Текст <sup>1</sup></p>");
    Assert.Equal("Текст 1", await clipboard.TryGetTextAsync());
    var html = await ClipboardContent.ReadHtmlAsync(clipboard);
    Assert.NotNull(html);
    Assert.Contains("Текст", html);
    window.Close();
}
```

`ClipboardContent` имеет доступ `internal`, а `InternalsVisibleTo` для `DitaStudio.Desktop.Tests` уже настроен в `DitaStudio.Desktop.csproj`; расширять публичный API не нужно.

- [ ] **Step 2: Убедиться, что тест падает.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~RichClipboard_KeepsHtmlAndPlainText`

Expected: отсутствует `WriteRichAsync`.

- [ ] **Step 3: Реализовать запись через `DataTransfer`.**

В Avalonia 11.3.22 используйте `clipboard.SetDataAsync(new DataTransfer { Items = { item } })`, где `item = new DataTransferItem()` содержит `item.SetText(text)` и строковый формат HTML. Для переносимого имени используйте `DataFormat.CreateStringPlatformFormat("text/html")`; на Windows добавьте второй элемент/формат для `"HTML Format"` с CF_HTML-обёрткой (`Version:0.9`, `StartHTML`/`EndHTML`, `StartFragment`/`EndFragment` по байтовым смещениям UTF-8), чтобы Word и другие приложения Windows видели HTML. Если платформа не поддерживает запись формата, сохраните текстовый вариант и не роняйте исключением команду копирования.

Чтение не переписывайте: `ReadHtmlAsync` уже перебирает `HTML Format`, `text/html`, `public.html`. Не кладите HTML в `SetTextAsync`: это сломает плоский текст.

- [ ] **Step 4: Прогнать тест на обеих доступных платформах разработки.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~RichClipboard_KeepsHtmlAndPlainText`

Expected: PASS; после записи оба `TryGetTextAsync` и `ReadHtmlAsync` возвращают ожидаемое.

```pwsh
git add src/DitaStudio.Desktop/Authoring/ClipboardContent.cs tests/DitaStudio.Desktop.Tests/FootnoteClipboardTests.cs
git commit -m "feat: write rich clipboard text and HTML together"
```

### Task 4: Копирование и вставка сноски в «Авторе»

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs` (`OnKeyDownTunnel`, `PastePlainTextAsync`, новый метод вставки inline)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs` (ветка `ClipboardKind.DitaInline` и общий inline-путь)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs` (событие вставки от редактора)
- Test: `tests/DitaStudio.Desktop.Tests/FootnoteClipboardTests.cs`

**Interfaces:**
- Consumes: `InlineContent.CopyNodes(start, length)` (уже используется в сносках), `FootnoteClipboard.Encode/TryDecode`, `ClipboardContent.WriteRichAsync`, `InsertionPlanner.PlaceBlocks`, `BlockClipboard.MakeIdsUnique`, `BlockEditor.InsertFragment`.
- Produces: `BlockEditor.CopyRichSelectionAsync(bool cut)`; `BlockEditor.TryPasteInlineFragment(IReadOnlyList<DitaNode> nodes)`; событие `RichPasteRequested` с узлами для вставки через `AuthorView`, если редактор не может принять фрагмент сам.

- [ ] **Step 1: Написать падающие headless-сценарии.**

Создайте `FootnoteClipboardTests` с помощником `Show(xml)`, возвращающим окно, `AuthorView`, `DitaDocument` и список `BeforeStructuralEdit`. В документе:
```xml
<concept id="c"><title>T</title><conbody><p>До <fn id="f1"><p>Текст сноски</p></fn> после.</p><p>Приёмник.</p></conbody></concept>
```
Проверьте:
1. У редактора первого абзаца выделите диапазон, включающий плашку сноски и соседние слова; вызовите `CopyRichSelectionAsync(false)`; очистите `BlockClipboard.LastCopiedText` и `TableClipboard.LastCopied`; вставьте во второй абзац через `PastePlainTextAsync` (сделайте метод internal) / сочетание Ctrl+V. Второй абзац должен получить `fn` с текстом, а не символ `U+FFFC`/текст «Текст сноски»; `id` не должен совпасть с исходным.
2. Вставка вместо выделения заменяет только выделенные символы, соседний текст остаётся.
3. «Вырезать» отправляет HTML и удаляет исходное выделение; после вставки в другое окно сноска сохраняется.
4. Вставка внутрь `codeph` или другой позиции, где `fn` запрещён по каталогу, возвращает `false`, XML и число отмен не меняются, приходит сообщение.
5. Вставка в редактор ячейки таблицы работает тем же путём.

Для непосредственной вставки Word-варианта в тесте используйте `clipboard.SetDataAsync` с `DataTransferItem`, содержащим текст и `text/html` (не `SetTextAsync`): HTML Word из `Task 1`. После ожидания `Task.Delay(50)` и `Dispatcher.UIThread.RunJobs()` убедитесь, что у абзаца появилась `fn` со второй сноской.

- [ ] **Step 2: Запустить и убедиться, что новые сценарии падают.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~FootnoteClipboardTests`

Expected: сноска теряется либо компиляция не находит новые методы.

- [ ] **Step 3: Реализовать копирование сноски.**

В `OnKeyDownTunnel` в ветке Ctrl обработайте `Key.C`/`Key.X` только если выделение содержит `fn`:
```csharp
if ((e.Key == Key.C || e.Key == Key.X) && !TextArea.Selection.IsEmpty)
{
    var segment = TextArea.Selection.SurroundingSegment;
    var selected = _content.CopyNodes(segment.Offset, segment.Offset + segment.Length);
    if (FootnoteClipboard.ContainsFootnote(selected.ToList()))
    {
        e.Handled = true;
        _ = CopyRichSelectionAsync(e.Key == Key.X);
        return;
    }
}
```
`CopyRichSelectionAsync` собирает `selected`, вызывает `FootnoteClipboard.Encode(selected, Document.GetText(...))`, пишет `ClipboardContent.WriteRichAsync`; для cut после записи заменяет диапазон пустой строкой через `Document.Replace`/выделение, чтобы работала обычная отмена текста. При отсутствии `fn` не вмешивайтесь в штатное копирование AvaloniaEdit. Не используйте `LastCopied` как запасной источник.

- [ ] **Step 4: Реализовать вставку.**

В `PastePlainTextAsync` добавьте `case ClipboardKind.DitaInline`: декодируйте HTML в узлы, вызовите `TryPasteInlineFragment`. Проверьте контент-модель для каждого фразового элемента до изменения. Если выделение есть — удалите его, затем вставьте узлы по порядку через существующий `InsertFragment`; текстовые узлы вставляйте как текст, а `id` уникализируйте `BlockClipboard.MakeIdsUnique(Document, nodes)` перед вставкой. После успеха `CommitFormatting`. Если активный редактор здесь не может принять `fn`, поднимите `RichPasteRequested` в `AuthorView`, где тот же фрагмент проходит `InsertionPlanner`: в текстовый слот создаётся `p` с ведущими inline-узлами, в блочный — абзац в допустимом месте. Вся операция — один снимок `BeforeStructuralEdit`; до него выполняется пробная проверка по каталогу без записи в документ.

В `AuthorView.PastePayloadAsync` добавьте ветку `DitaInline`, использующую тот же помощник. Плоский текст, общий HTML и `LastCopied` не должны становиться запасным путём для уже распознанной сноски. Ошибка декодирования или модели показывает `StatusRequested` и возвращает `false`.

- [ ] **Step 5: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~FootnoteClipboardTests`

Expected: все пять сценариев PASS, число отмен равно одной на успешную вставку.

```pwsh
git add src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs tests/DitaStudio.Desktop.Tests/FootnoteClipboardTests.cs
git commit -m "feat: copy and paste footnotes as real DITA footnotes"
```

### Task 5: Документация и общие ворота

**Files:**
- Modify: `USAGE.md`
- Modify: `samples/DitaStudioGuide`, `samples/DitaStudioBeginnerGuide` в разделе о сносках

- [ ] **Step 1: Описать поведение.**

Добавьте: «Сноска, скопированная из Word или из текста другого документа DitaStudio, вставляется как сноска с тем же текстом и оформлением; номер назначается заново. Если вставка сноски в это место недопустима, редактор сообщит об этом и ничего не изменит. Копирование всей сноски как блока/абзаца также сохраняет её.»

- [ ] **Step 2: Проверить сборку, ядро, интерфейс и примеры.**

Run: `dotnet build DitaStudio.sln -c Debug`

Expected: 0 ошибок.

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FootnoteTests|FullyQualifiedName~CoreTests.ClipboardClassifierTests|FullyQualifiedName~CoreTests.BlockClipboardTests|FullyQualifiedName~CoreTests.HtmlPasteTests`

Expected: PASS.

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~FootnoteClipboardTests|FullyQualifiedName~ClipboardInsertionTests|FullyQualifiedName~TablePasteTests`

Expected: PASS.

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.SampleProjectsTests`

Expected: PASS; при желании выполните ручной сценарий на копии `samples/GuideSample`: копировать из Word абзац с настоящей сноской, вставить в абзац, сохранить, открыть HTML/DOCX и убедиться в наличии сноски.

```pwsh
git add USAGE.md samples/DitaStudioGuide samples/DitaStudioBeginnerGuide
git commit -m "docs: describe clipboard footnotes"
```
