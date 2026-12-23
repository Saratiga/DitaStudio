# Отступ первой строки 1,5 пт в «Авторе» — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** В «Авторе» абзацы и заголовки документа получают настоящий отступ первой строки 1,5 пт одной командой без диалога, новые `p`/`title` наследуют значение из XML во всех путях создания, а в редакторе отступ и его влияние на перенос видны при неизменном тексте и XML. Для document line длиннее 3000 символов, где AvaloniaEdit не запускает генераторы элементов, явно применяется запасной сдвиг всего блока на те же 2 DIP.

**Architecture:** `ParagraphFormatting` владеет токеном `first-line-*`, массовой операцией и выводом наследуемого значения из существующего DOM. Все точки появления `p`/`title` в «Авторе» вызывают один помощник после подключения узла к документу и до `Changed`, поэтому значение входит в тот же шаг Undo. `BlockEditor` для обычных строк показывает отступ не текстом, а нулевым по документной длине `DrawableTextRun` перед текстом и чипами; для строк длиннее лимита AvaloniaEdit он включает запасной `Padding.Left` всего блока. Команда Presentation только берёт снимок отмены и обновляет представление.

**Tech Stack:** .NET 8, C# 12, Avalonia 11.3.22, Avalonia.AvaloniaEdit 11.4.1, xUnit, Avalonia.Headless.XUnit, OpenXML SDK.

**Spec:** `docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md`, раздел 2 «Отступ первой строки 1,5 пт».

## Global Constraints

- Значение — **1,5 пт** (`first-line-1_5`): HTML/PDF получают `text-indent: 1.5pt`, DOCX — `w:firstLine` 30 twips. Это отступ, а не цвет; другие параметры абзаца, отрицательный и RTL-отступ не входят в задачу.
- В `@outputclass` меняется только группа `first-line-*`: прежнее значение заменяется, отсутствующее добавляется, остальные токены и все прочие атрибуты сохраняются. Уже ровно заданное значение не перезаписывается.
- Отдельной настройки проекта, файла `.ditastudio-*` или значения по умолчанию на диске нет. Наследование выводится только из существующих `p`/`title` документа; открытие и переоткрытие файла ничего не меняет.
- Команда — отдельный пункт подменю «Оформление» с текстом **«Первая строка 1,5 пт для всех абзацев и заголовков»**, без диалога. Она обходит все `p`/`title` документа, включая вложенные в примечания, списки, ячейки, таблицы и подписи.
- Если менять нечего, команда не меняет XML, `IsDirty`, историю Undo и не перестраивает документ. При наличии изменений это один шаг Undo с описанием **«Отступ первой строки для всех абзацев и заголовков»**.
- Новый `p`/`title` получает значение в той же операции и том же шаге Undo, что и создание. Существующие элементы при открытии, наборе текста и создании соседних блоков не переформатируются.
- В «Авторе» отступ — только визуальный элемент нулевой документной длины с шириной `pt × 96 / 72` DIP (для 1,5 пт — 2 DIP). Он стоит перед текстом и чипами, действует только на первую строку и её перенос, не попадает в `TextDocument`, XML, буфер, поиск, орфографию как символ или экспорт. **Оговорка для длинных абзацев:** AvaloniaEdit не вызывает `VisualLineElementGenerators` для document line длиннее `VisualLine.LENGTH_LIMIT` (3000 символов). Для такого `p`/`title` с токеном используется запасной путь — весь блок сдвигается на те же 2 DIP через `Padding.Left` (включая строки переноса), а генератор получает ширину 0. Для строк длиной до 3000 символов включительно действует обычное правило «только первая строка»; это единственное документированное исключение, публикации оно не затрагивает.
- Единый помощник для новых элементов — `ParagraphFormatting.WithDocumentDefault(document, newNode, anchor)`; пакетный вариант для поддерева/нескольких корней — `WithDocumentDefaults`. Новый обход только через сырой `DitaCatalog.CreateElement` без последующего вызова помощника считается дефектом.
- Все изменяющие документ операции идут после предпроверки и до `BeforeStructuralEdit` ничего не меняют. При отказе XML, флаг изменений и история отмены не тронуты.
- Пользовательские строки добавляются в оба файла `src/DitaStudio.Core/Resources/Strings.resx` и `Strings.ru.resx`; интерфейс и комментарии — на русском.

---

### Task 1: Чистая операция массового отступа и контракт `first-line-*`

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/ParagraphFormatting.cs`
- Create: `tests/DitaStudio.Tests/FirstLineChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Consumes: `ParagraphFormatting.FirstLinePrefix`, `FirstLineOf(DitaNode)`, `MakeToken(string,double)`, `ClassCss(string)`; `TextFormatting.SetToken(DitaNode,string,string?)`, `TextFormatting.CustomClassCss(string)`.
- Produces:
  - `public const double ParagraphFormatting.FirstLine15Pt = 1.5;`
  - `public const string ParagraphFormatting.FirstLine15Token = "first-line-1_5";`
  - `public static IReadOnlyList<DitaNode> ParagraphFormatting.FirstLineTargets(DitaDocument document, double points);`
  - `public static bool ParagraphFormatting.ApplyFirstLineToAll(DitaDocument document, double points);`
  - `private static string? ParagraphFormatting.FirstLineTokenOf(DitaNode node);`
  - `private static bool ParagraphFormatting.HasOnlyFirstLine(DitaNode node, string token);`

**Семантика:** `FirstLineTargets` возвращает только элементы `p` и `title` в порядке документа, у которых группа `first-line-*` отсутствует, содержит другое значение или содержит несколько токенов этой группы. `ApplyFirstLineToAll` заменяет всю группу одним нужным токеном через `TextFormatting.SetToken`, не трогает `DitaDocument.IsDirty` и историю (это делает оболочка) и возвращает `false`, если целей нет. `points` меньше нуля, `NaN` и бесконечность запрещены `ArgumentOutOfRangeException`.

- [ ] **Step 1: Написать падающие проверки токена, массовой операции и идемпотентности.**

Создайте `FirstLineChecks.cs` и добавьте в `CoreTests` строку `[Fact] public void FirstLineFormattingTests() => Run(CoreChecks.FirstLineFormattingTests);` рядом с `ParagraphFormattingTests`.

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void FirstLineFormattingTests()
    {
        Section("Первая строка: first-line-1_5 для всех p/title");
        var document = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="keep first-line-12">Тема</title>
              <shortdesc outputclass="first-line-12">Лид</shortdesc>
              <conbody>
                <p id="p1" product="A" outputclass="keep first-line-0_5 tail">Один.</p>
                <note><p>Два.</p></note>
                <ul><li><p outputclass="first-line-2">Три.</p></li></ul>
                <table>
                  <title outputclass="first-line-3">Таблица</title>
                  <tgroup cols="1"><colspec colname="c1"/><tbody><row><entry><p>Четыре.</p></entry></row></tbody></tgroup>
                </table>
                <fig><title>Рисунок</title><image href="a.png"/></fig>
                <p outputclass="first-line-x">Пятый.</p>
                <p outputclass="first-line-1_5">Уже с нужным.</p>
              </conbody>
            </concept>
            """);
        var root = document.Root;
        var p1 = root.Descendants().Single(n => n.GetAttribute("id") == "p1");
        var shortdesc = root.FirstElement("shortdesc")!;
        var all = root.DescendantsAndSelf().Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title")).ToList();
        var targets = ParagraphFormatting.FirstLineTargets(document, ParagraphFormatting.FirstLine15Pt);

        Check(ParagraphFormatting.MakeToken(ParagraphFormatting.FirstLinePrefix, 1.5) == "first-line-1_5" &&
              ParagraphFormatting.FirstLine15Token == "first-line-1_5",
            "1,5 пт кодируется токеном first-line-1_5");
        Check(ParagraphFormatting.ClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt" &&
              TextFormatting.CustomClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt",
            "токен даёт text-indent: 1.5pt общим путём HTML/PDF");
        Check(targets.Count == 8 && targets.All(n => n.Name is "p" or "title") &&
              targets.All(n => !ReferenceEquals(n, shortdesc)) && targets.Contains(p1),
            "цели — все p/title, кроме уже имеющего ровно first-line-1_5; shortdesc не входит");
        Check(shortdesc.GetAttribute("outputclass") == "first-line-12", "shortdesc с first-line-* не является целью");
        Check(document.IsDirty == false, "чистая операция сама не поднимает флаг изменений");

        Check(ParagraphFormatting.ApplyFirstLineToAll(document, ParagraphFormatting.FirstLine15Pt),
            "первый вызов сообщает об изменении");
        Check(all.All(n => ParagraphFormatting.FirstLineOf(n) == 1.5),
            "все p и title, включая вложенные и корневой title, получили 1,5");
        Check(shortdesc.GetAttribute("outputclass") == "first-line-12", "shortdesc не переформатирован");
        var classes = p1.GetAttribute("outputclass")!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Check(classes.Contains("keep") && classes.Contains("tail") &&
              classes.Count(t => t.StartsWith("first-line-", StringComparison.Ordinal)) == 1 &&
              ParagraphFormatting.FirstLineOf(p1) == 1.5,
            "прежний first-line-* заменён, прочие токены сохранены");
        Check(p1.GetAttribute("id") == "p1" && p1.GetAttribute("product") == "A",
            "чужие атрибуты не тронуты");
        Check(!document.IsDirty, "ApplyFirstLineToAll не меняет IsDirty — это работа команды");
        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error).ToList();
        Check(errors.Count == 0, "после замены токенов документ валиден: " + string.Join("; ", errors.Select(e => e.Message)));

        var afterFirst = XmlSerializer.ToXml(root);
        Check(ParagraphFormatting.FirstLineTargets(document, ParagraphFormatting.FirstLine15Pt).Count == 0,
            "после операции целей больше нет");
        Check(!ParagraphFormatting.ApplyFirstLineToAll(document, ParagraphFormatting.FirstLine15Pt) &&
              XmlSerializer.ToXml(root) == afterFirst && !document.IsDirty,
            "повтор ничего не меняет: XML, флаг и история не тронуты");
    }
}
```

`targets.Count == 8` считается по девяти `p`/`title`: корневой `title`, `p#p1`, `p` в `note`, `p` в `li`, `title` таблицы, `p` в `entry`, `title` рисунка, Invalid-`first-line-x` и уже верный последний абзац; целью являются первые восемь без последнего. Проверка `targets.Contains(p1)` фиксирует, что `p#p1` с прежним значением входит в цели.

- [ ] **Step 2: Убедиться, что проверки падают.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FirstLineFormattingTests`

Expected: FAIL компиляции — `FirstLine15Pt`, `FirstLine15Token`, `FirstLineTargets` и `ApplyFirstLineToAll` ещё не существуют.

- [ ] **Step 3: Реализовать токен и массовую операцию в `ParagraphFormatting`.**

Добавьте константы рядом с `FirstLinePrefix` и методы после `FirstLineOf`:
```csharp
public const double FirstLine15Pt = 1.5;
public const string FirstLine15Token = "first-line-1_5";

private static IEnumerable<string> OutputTokens(DitaNode node) =>
    (node.GetAttribute("outputclass") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

private static string? FirstLineTokenOf(DitaNode node) =>
    FirstLineOf(node) is { } value ? MakeToken(FirstLinePrefix, value) : null;

private static bool HasOnlyFirstLine(DitaNode node, string token)
{
    var own = OutputTokens(node).Where(t => t.StartsWith(FirstLinePrefix, StringComparison.Ordinal)).ToList();
    return own.Count == 1 && own[0] == token;
}

private static string FirstLineTokenFor(double points)
{
    if (points < 0 || double.IsNaN(points) || double.IsInfinity(points))
    {
        throw new ArgumentOutOfRangeException(nameof(points), points, "Отступ первой строки должен быть неотрицательным.");
    }

    return MakeToken(FirstLinePrefix, points);
}

public static IReadOnlyList<DitaNode> FirstLineTargets(DitaDocument document, double points)
{
    var token = FirstLineTokenFor(points);
    return document.Root.DescendantsAndSelf()
        .Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title") &&
                    !HasOnlyFirstLine(n, token))
        .ToList();
}

public static bool ApplyFirstLineToAll(DitaDocument document, double points)
{
    var token = FirstLineTokenFor(points);
    var targets = FirstLineTargets(document, points);
    foreach (var node in targets)
    {
        TextFormatting.SetToken(node, FirstLinePrefix, token);
    }

    return targets.Count > 0;
}
```

`HasOnlyFirstLine` требует ровно один токен группы: дубликаты `first-line-*` будут нормализованы до одного. Если `first-line-1_5` уже единственный, `ApplyFirstLineToAll` его не трогает и порядок остальных токенов сохраняется. Не вызывайте `TextFormatting.SetToken` для узла, который уже прошёл `HasOnlyFirstLine`: `SetToken` переносит токен в конец и без проверки дал бы ложное изменение.

- [ ] **Step 4: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FirstLineFormattingTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Publishing/ParagraphFormatting.cs tests/DitaStudio.Tests/FirstLineChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: add document-wide first-line indent formatting"
```

---

### Task 2: Единое наследование для новых `p`/`title` во всех путях создания

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/ParagraphFormatting.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/BlockOperations.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs` (`PasteCells`)
- Modify: `src/DitaStudio.Presentation/ViewModels/TableNodeBuilder.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Tables.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Editing.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`
- Test: `tests/DitaStudio.Tests/FirstLineChecks.cs`, `CoreTests.cs`
- Create: `tests/DitaStudio.Desktop.Tests/FirstLineIndentTests.cs` (helper'ы `Show`/`Settle`/`Focus` появятся здесь и используются задачами 3–4)

**Interfaces:**
- Consumes: `ParagraphFormatting.FirstLineTokenOf`, `HasOnlyFirstLine`, `FirstLine15Pt`; `DitaNode.Parent/Children/DescendantsAndSelf`, `DitaCatalog.CreateElement`, `EditCommands.InsertInto/Append`, `InsertionPlanner.InsertBlock(s)`; `AuthorView.BeforeStructuralEdit/Modified`; `DitaNode`-пути из таблицы аудита ниже.
- Produces:
  - `public static bool ParagraphFormatting.WithDocumentDefault(DitaDocument document, DitaNode newNode, DitaNode? anchor = null);`
  - `public static int ParagraphFormatting.WithDocumentDefaults(DitaDocument document, IReadOnlyList<DitaNode> newRoots, DitaNode? anchor = null);`
  - `public static bool ParagraphFormatting.ApplyDocumentDefaultToRetagged(DitaDocument document, DitaNode node);` — интеграция с Task 3 плана `docs/superpowers/plans/2026-12-23-block-retag.md`: `node` уже переназначен в `p`/`title`; учитываются только остальные `p`/`title` документа, без якоря и без «соседнего» поиска.
  - `public static DitaNode? BlockOperations.SplitBlock(DitaNode block, int offset, DitaDocument? document = null);`
  - `public static DitaNode? BlockOperations.SplitBlock(InlineContent segment, int offset, DitaDocument? document = null);`
  - `public static DitaNode TableNodeBuilder.Build(TableResult options, DitaDocument? document = null, DitaNode? anchor = null);`

`ApplyDocumentDefaultToRetagged` возвращает `true`, только если токен `node` изменён. Он смотрит на `p`/`title`, кроме самого `node`: если их нет, если их значения `first-line-*` различаются (включая отсутствие у части) или если единственное общее значение — отсутствие токена, `node` не меняется вообще, даже если у него уже есть прежний `first-line-*`. Если же все остальные имеют одно и то же непустое значение, оно ставится/заменяет текущую группу у `node`. Признак «уже ровно этот токен» возвращает `false` без переписывания.

**Правило наследования.** Помощник вызывается **после подключения нового узла/поддерева к окончательному родителю** (тогда известен порядок документа для запасного поиска) и **до `Changed`/`Modified`** (тот же снимок Undo). Он исключает из опроса все переданные новые корни и их потомков. Существующие элементы, которые не являются новыми корнями, не меняются никогда. Если новых целей нет или у документа нет `p`/`title`, возвращается 0/false.

1. Снимок существующих `p`/`title` — все такие элементы документа вне новых поддеревьев. Если их значения `first-line-*` (включая отсутствие значения) **все одинаковы**, это значение получают все новые цели; если одинакового нет — значение не задано.
2. Если значения разные, берётся значение явного `anchor`, если он сам существующий `p`/`title` (не исключён). Значение `null` у якоря означает «не задавать»: новый чистый элемент остаётся без токена, уже имеющийся допустимый токен не перезаписывается.
3. Без пригодного якоря — ближайший существующий `p`/`title` **до** позиции нового элемента в порядке документа, а при отсутствии предшествующего — ближайший **после**. Если позиции нет (узел ещё не в документе, например заголовок только строится), запасной поиск невозможен: применяется только одинаковое значение или явный якорь.
4. Если итоговый токен найден, он нормализует группу `first-line-*` через `TextFormatting.SetToken`; если не найден — узел не меняется. Уже содержащий этот единственный токен узел не переписывается.

**Аудит всех production-путей появления `p`/`title`:**

| Где появляется элемент | Что делает план |
|---|---|
| `EditCommands.Append/InsertInto/InsertAfter/InsertBefore/Wrap` → `DitaCatalog.CreateElement` | Низкоуровневые фабрики не знают документ. Все их production-вызовы, способные создать `p`/`title` или обязательный `title` (например `fig`), перечислены ниже и вызывают помощник после вставки. `DitaCatalog.CreateElement` и `ParagraphFormatting` не связывать с UI/документом. |
| `BlockOperations.SplitBlock`: `NextListItem` создаёт `tail`-`p`; обычная ветка создаёт новый блок того же имени, в том числе `p`/`title` | Обе ветки после `Insert` вызывают `WithDocumentDefault` с `document`; якорь — старый `block` (если это `p`/`title`). Оба production-вызова передают `Document`. |
| `AuthorView.Editing.SplitCell`: `EditCommands.Append(cell,"p")`; и перенос содержимого ячейки в новые `head`/`tail`-`p` | Для `appended` — одиночный помощник; для `head` и `tail` — `WithDocumentDefaults(Document, new[]{head,tail})`, чтобы второй не исказил снимок первого. |
| `AuthorView.Editing.InsertAfterBlock` (подсказка после блока) и `InsertIntoCell` | После создания — `WithDocumentDefaults(Document, new[]{created}, CurrentNode/якорь меню)`. Это покрывает и созданные каталогом обязательные `title`. |
| `AuthorSurfaceBase.InsertElement`, `InsertElementAt`, `InsertBlock`, `InsertBlocks(IReadOnlyList)`, `TryInsertInlineAtInsertPoint`, `TryInsertNestedBlockAtInsertPoint`, `InsertUnnumberedImage` | После успешной вставки — `InheritFirstLine(...)`; для поддерева берётся пакетный вариант, для одиночного `p` можно одиночный. Якорь — `CurrentNode`, если он `p`/`title`. |
| `AuthorSurfaceBase.InsertBlocks(parent,index,blocks,...)` | Общий путь всей блочной вставки из буфера и Word/HTML: после вставки всех блоков — пакетный помощник с `CurrentNode`-якорем. Он покрывает `PasteHtmlAtCaret` (остальные блоки), `PasteInlineAtInsertPoint` (созданный `p`), `PasteHtmlAtInsertPoint`, `PasteDitaBlocksAtInsertPoint`, `AuthorView.Selection.PasteBlocksAsync`, `AuthorView.CellSelection`. |
| `AuthorView.Paste.PasteHtmlAtCaret` | Создание хвоста идёт через `BlockOperations.SplitBlock(head, caret, Document)`, новые блоки — через `Surface.InsertBlocks`; отдельных копий вызова помощника здесь нет. `PlaceAfterSplit` и `InlinePasteFits` — временные пробы, их `p`/`title` не форматируются. |
| `AuthorView.Paste.PasteInlineAtInsertPoint` и `PasteInline` | Первый создаёт `p` и вставляет через `Surface.InsertBlocks`; второй только меняет inline-содержимое существующего блока — новых `p`/`title` нет. |
| `AuthorView.InsertPoint.TypeAtInsertPoint` | Перед `ClearInsertPoint` запомнить `anchor = CurrentNode`, после `EditCommands.InsertInto` вызвать `WithDocumentDefaults(Document, new[]{created}, anchor)`: ввод текста в точке может создать `p` и обязательные дочерние `title`. |
| `AuthorSurfaceBase.FillFigure` | Метод становится экземплярным и получает `anchor`; после обеспечения `title` и текста вызывает `WithDocumentDefault(Document, title, anchor)`. `InsertFigure` уже вставил `figure` до вызова; `WrapImageAsFigure` должен вставить `figure` в родителя **до** `FillFigure`. |
| `AuthorSurfaceBase.SetCaptionName` и `ToggleCaption` | Помощник вызывается только в ветке создания нового `title` (после `Insert`/текста); существующий `title` при переименовании не переформатируется. |
| `TableNodeBuilder.Build` | Необязательные `document` и `anchor`: после `table.Add(title)` вызвать одиночный помощник. Если таблица ещё не вставлена и значения неоднородны без явного `p`/`title`-якоря, окончательно значение применит общий `InsertBlock` после вставки. `InsertViewModel.Tables` передаёт `pane.Document` и текущий `node`. |
| `AuthorSurfaceBase.WrapBlocks` | После `EditCommands.Wrap` одиночный помощник только для самого нового `wrapper`, если он `p`/`title`. Не применять пакетный вариант: внутри обёртки могут быть старые `p`/`title`, которые переформатировать нельзя. |
| `AuthorSurfaceBase.Cells.PasteCells` → `TableClipboard.Paste` | `Fill` клонирует содержимое, в том числе `p`/`title`, в уже существующие ячейки в обход `InsertBlocks`. После успешной вставки собрать уникальные `Entry` из прямоугольника вставленной области и вызвать `WithDocumentDefaults(Document, entries)`; `PasteAsTableRows` уже проходит через `InsertBlocks`. |
| `AuthorView.Footnotes` | Черновики и пробы (`draft`, `probeDraft`, клоны) не подключены к документу и не форматируются. Итоговая сноска добавляется как `fn` с фразовым содержимым; если когда-либо появится блочный `p` внутри финального `fn`, вызывать помощник на него в `CommitFootnote*` до `Changed`. |
| `HtmlToDita`, `BlockClipboard.Parse`, `InlineContent` | Только строят отсоединённые деревья; `p`/`title` получают значение в момент вставки через `InsertBlocks`/`InsertBlock`. Сырые `DitaNode.Element("p")` в `PlaceAfterSplit`/`PlaceAfterSplit`-пробах и `DitaNode.Element("li"/...)` не являются финальным элементом документа и не форматируются. |

Не добавляйте вызов в `DitaCatalog.CreateElement`, `EditCommands.InsertInto` или `BlockClipboard.Parse`: там нет `DitaDocument`; попытка найти корень по `Parent` не работает до вставки. Контрольный признак аудита — каждый production-вызов `DitaCatalog.CreateElement`, `EditCommands.InsertInto/Append/Wrap`, `InsertionPlanner.InsertBlock(s)` и `CloneDeep` в путях «Автора» либо проходит через перечисленные выше обёртки, либо создаёт только временный узел/фразовое содержимое.

- [ ] **Step 1: Добавить ядровые проверки наследования.**

В `FirstLineChecks.cs` добавьте метод `FirstLineInheritanceTests` и строку `[Fact] public void FirstLineInheritanceTests() => Run(CoreChecks.FirstLineInheritanceTests);` в `CoreTests`.

```csharp
internal static void FirstLineInheritanceTests()
{
    Section("Первая строка: наследование новыми p/title");
    var uniform = DitaDocument.Parse("""
        <concept id="c">
          <title outputclass="first-line-1_5">Тема</title>
          <conbody><p outputclass="first-line-1_5">Один.</p><p outputclass="first-line-1_5">Два.</p></conbody>
        </concept>
        """);
    var uniformBody = uniform.Root.FirstElement("conbody")!;
    var attached = DitaNode.Element("p");
    uniformBody.Add(attached);
    Check(ParagraphFormatting.WithDocumentDefault(uniform, attached, anchor: null) &&
          ParagraphFormatting.FirstLineOf(attached) == 1.5,
        "при едином значении новый p получает его и без якоря");
    var detached = DitaNode.Element("p");
    Check(ParagraphFormatting.WithDocumentDefault(uniform, detached, anchor: null) &&
          ParagraphFormatting.FirstLineOf(detached) == 1.5,
        "единое значение не требует позиции узла в документе");
    var batch1 = DitaNode.Element("p");
    var batch2 = DitaNode.Element("p");
    uniformBody.Add(batch1);
    uniformBody.Add(batch2);
    Check(ParagraphFormatting.WithDocumentDefaults(uniform, new[] { batch1, batch2 }) == 2 &&
          ParagraphFormatting.FirstLineOf(batch1) == 1.5 && ParagraphFormatting.FirstLineOf(batch2) == 1.5,
        "пакет видит снимок старых элементов и не портит вывод первым новым");

    var mixed = DitaDocument.Parse("""
        <concept id="c">
          <title outputclass="first-line-12">Тема</title>
          <conbody>
            <p id="p1" outputclass="first-line-1_5">Один.</p>
            <p id="plain">Без значения.</p>
            <p id="p2" outputclass="first-line-6">Два.</p>
          </conbody>
        </concept>
        """);
    var body = mixed.Root.FirstElement("conbody")!;
    var p1 = mixed.Root.Descendants().Single(n => n.GetAttribute("id") == "p1");
    var plain = mixed.Root.Descendants().Single(n => n.GetAttribute("id") == "plain");
    var p2 = mixed.Root.Descendants().Single(n => n.GetAttribute("id") == "p2");
    var anchored = DitaNode.Element("p");
    body.Insert(body.IndexOf(plain), anchored);
    Check(ParagraphFormatting.WithDocumentDefault(mixed, anchored, p1) &&
          ParagraphFormatting.FirstLineOf(anchored) == 1.5,
        "при разнородных значениях новый p берёт значение якоря p1");
    var atPlain = DitaNode.Element("p");
    body.Add(atPlain);
    Check(!ParagraphFormatting.WithDocumentDefault(mixed, atPlain, plain) &&
          ParagraphFormatting.FirstLineOf(atPlain) is null,
        "якорь без first-line-* не даёт новому элементу отступ");
    var atP2 = DitaNode.Element("p");
    body.Add(atP2);
    Check(ParagraphFormatting.WithDocumentDefault(mixed, atP2, p2) &&
          ParagraphFormatting.FirstLineOf(atP2) == 6,
        "явный якорь важнее соседей с другим значением");
    Check(ParagraphFormatting.FirstLineOf(plain) is null && ParagraphFormatting.FirstLineOf(p1) == 1.5,
        "создание нового элемента не переформатирует существующие");

    var fallbackBefore = DitaDocument.Parse("""
        <concept id="c">
          <conbody>
            <p outputclass="first-line-9">До.</p>
            <p outputclass="first-line-6">После.</p>
          </conbody>
        </concept>
        """);
    var fallbackBody = fallbackBefore.Root.FirstElement("conbody")!;
    var last = DitaNode.Element("p");
    fallbackBody.Add(last);
    Check(ParagraphFormatting.WithDocumentDefault(fallbackBefore, last) &&
          ParagraphFormatting.FirstLineOf(last) == 6,
        "без якоря берётся ближайший существующий p перед позицией");
    var first = DitaNode.Element("p");
    fallbackBody.Insert(0, first);
    Check(ParagraphFormatting.WithDocumentDefault(fallbackBefore, first) &&
          ParagraphFormatting.FirstLineOf(first) == 9,
        "если ближайший p перед позицией отсутствует, берётся ближайший p после неё");

    var noHidden = DitaDocument.Parse(
        "<concept id=\"c\"><title>Тема</title><conbody><p>Текст.</p></conbody></concept>");
    ParagraphFormatting.ApplyFirstLineToAll(noHidden, ParagraphFormatting.FirstLine15Pt);
    foreach (var node in noHidden.Root.DescendantsAndSelf().Where(n => n.Name is "p" or "title"))
    {
        TextFormatting.SetToken(node, ParagraphFormatting.FirstLinePrefix, null);
    }
    var afterReset = DitaNode.Element("p");
    noHidden.Root.FirstElement("conbody")!.Add(afterReset);
    Check(!ParagraphFormatting.WithDocumentDefault(noHidden, afterReset) &&
          ParagraphFormatting.FirstLineOf(afterReset) is null,
        "после снятия токенов со всех p/title новый элемент не наследует отменённое значение");

    var noOld = DitaDocument.Parse("<concept id=\"c\"><conbody/></concept>");
    var only = DitaNode.Element("p");
    noOld.Root.FirstElement("conbody")!.Add(only);
    Check(!ParagraphFormatting.WithDocumentDefault(noOld, only) &&
          ParagraphFormatting.FirstLineOf(only) is null,
        "документ без старых p/title не падает и не назначает значение");

    var retagUniform = DitaDocument.Parse("""
        <concept id="c">
          <title outputclass="first-line-1_5">Тема</title>
          <conbody><p id="node" outputclass="keep first-line-3_0">Текст.</p></conbody>
        </concept>
        """);
    var uniformNode = retagUniform.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
    Check(ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagUniform, uniformNode) &&
          ParagraphFormatting.FirstLineOf(uniformNode) == 1.5,
        "retag: единое непустое значение остальных p/title заменяет прежний 3_0");

    var retagMixed = DitaDocument.Parse("""
        <concept id="c">
          <title outputclass="first-line-1_5">Тема</title>
          <conbody>
            <p id="node" outputclass="first-line-3_0">Был note.</p>
            <p outputclass="first-line-12">Сосед.</p>
          </conbody>
        </concept>
        """);
    var mixedNode = retagMixed.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
    Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagMixed, mixedNode) &&
          ParagraphFormatting.FirstLineOf(mixedNode) == 3,
        "retag: при разнородных остальных p/title прежний first-line-* сохраняется");

    var retagMixedWithoutToken = DitaDocument.Parse("""
        <concept id="c">
          <title outputclass="first-line-1_5">Тема</title>
          <conbody>
            <p id="node">Был note.</p>
            <p outputclass="first-line-12">Сосед.</p>
          </conbody>
        </concept>
        """);
    var withoutToken = retagMixedWithoutToken.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
    Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagMixedWithoutToken, withoutToken) &&
          ParagraphFormatting.FirstLineOf(withoutToken) is null,
        "retag: при разнородных остальных p/title элемент без токена не получает отступ");

    var retagAlone = DitaDocument.Parse("<p outputclass=\"first-line-3_0\">Единственный.</p>");
    Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagAlone, retagAlone.Root) &&
          ParagraphFormatting.FirstLineOf(retagAlone.Root) == 3,
        "retag: без других p/title уже имеющийся first-line-* сохраняется");

    var retagUniformlyEmpty = DitaDocument.Parse("""
        <concept id="c">
          <title>Тема без отступа</title>
          <conbody><p id="node" outputclass="first-line-3_0">Текст.</p></conbody>
        </concept>
        """);
    var keptNode = retagUniformlyEmpty.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
    Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagUniformlyEmpty, keptNode) &&
          ParagraphFormatting.FirstLineOf(keptNode) == 3,
        "retag: отсутствие токена у всех остальных не снимает уже имеющийся first-line-*");
}
```

`fallbackBefore` намеренно без корневого `title`, а его старые `p` имеют разные значения 9 и 6: одинакового значения нет, поэтому работает запасной поиск. У `last` перед позицией есть ближайший старый `p` с 6; у `first`, вставленного в начало `conbody`, предшествующего `p`/`title` нет, поэтому он получает значение ближайшего старого `p` после позиции — 9. `noHidden` моделирует Undo без UI: токены сняты со всех старых элементов, скрытого состояния нет.

- [ ] **Step 2: Убедиться, что ядровые проверки падают до реализации.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.FirstLineInheritanceTests`

Expected: FAIL компиляции — `WithDocumentDefault`, `WithDocumentDefaults` и `ApplyDocumentDefaultToRetagged` отсутствуют.

- [ ] **Step 3: Реализовать наследование в `ParagraphFormatting`.**

```csharp
public static bool WithDocumentDefault(DitaDocument document, DitaNode newNode, DitaNode? anchor = null)
{
    if (newNode.Kind != NodeKind.Element || newNode.Name is not ("p" or "title"))
    {
        return false;
    }

    return WithDocumentDefaults(document, new[] { newNode }, anchor, includeSubtree: false) > 0;
}

public static int WithDocumentDefaults(DitaDocument document, IReadOnlyList<DitaNode> newRoots,
    DitaNode? anchor = null) =>
    WithDocumentDefaults(document, newRoots, anchor, includeSubtree: true);

private static int WithDocumentDefaults(DitaDocument document, IReadOnlyList<DitaNode> newRoots,
    DitaNode? anchor, bool includeSubtree)
{
    var roots = newRoots.Where(n => n is not null).Distinct(ReferenceEqualityComparer.Instance).ToList();
    if (roots.Count == 0)
    {
        return 0;
    }

    var newNodes = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);
    var targets = new List<DitaNode>();
    var seen = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);
    foreach (var root in roots)
    {
        foreach (var node in includeSubtree ? root.DescendantsAndSelf() : new[] { root })
        {
            newNodes.Add(node);
            if (node.Kind == NodeKind.Element && (node.Name == "p" || node.Name == "title") && seen.Add(node))
            {
                targets.Add(node);
            }
        }
    }

    if (targets.Count == 0)
    {
        return 0;
    }

    var old = document.Root.DescendantsAndSelf()
        .Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title") &&
                    !newNodes.Contains(n))
        .ToList();
    var oldTokens = old.Select(FirstLineTokenOf).ToList();
    var uniform = oldTokens.Count > 0 && oldTokens.Skip(1).All(t => string.Equals(t, oldTokens[0], StringComparison.Ordinal));
    var explicitAnchor = anchor is not null && anchor.Kind == NodeKind.Element &&
                         (anchor.Name == "p" || anchor.Name == "title") && !newNodes.Contains(anchor) ? anchor : null;
    Dictionary<DitaNode, int>? positions = null;
    if (!uniform)
    {
        positions = new Dictionary<DitaNode, int>(ReferenceEqualityComparer.Instance);
        var index = 0;
        foreach (var node in document.Root.DescendantsAndSelf())
        {
            positions[node] = index++;
        }
    }

    var changed = 0;
    foreach (var target in targets)
    {
        string? token;
        if (uniform)
        {
            token = oldTokens[0];
        }
        else if (explicitAnchor is not null)
        {
            token = FirstLineTokenOf(explicitAnchor);
        }
        else if (positions is not null && positions.TryGetValue(target, out var position))
        {
            DitaNode? before = null;
            DitaNode? after = null;
            foreach (var candidate in old)
            {
                if (!positions.TryGetValue(candidate, out var candidatePosition))
                {
                    continue;
                }

                if (candidatePosition < position)
                {
                    before = candidate;
                }
                else if (candidatePosition > position)
                {
                    after = candidate;
                    break;
                }
            }

            token = (before ?? after) is { } neighbor ? FirstLineTokenOf(neighbor) : null;
        }
        else
        {
            token = null;
        }

        if (token is null || HasOnlyFirstLine(target, token))
        {
            continue;
        }

        if (TextFormatting.SetToken(target, FirstLinePrefix, token))
        {
            changed++;
        }
    }

    return changed;
}

public static bool ApplyDocumentDefaultToRetagged(DitaDocument document, DitaNode node)
{
    if (node.Kind != NodeKind.Element || node.Name is not ("p" or "title"))
    {
        return false;
    }

    var others = document.Root.DescendantsAndSelf()
        .Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title") &&
                    !ReferenceEquals(n, node))
        .ToList();
    if (others.Count == 0)
    {
        return false;
    }

    var tokens = others.Select(FirstLineTokenOf).ToList();
    var token = tokens[0];
    if (token is null || tokens.Skip(1).Any(t => !string.Equals(t, token, StringComparison.Ordinal)))
    {
        return false;
    }

    return !HasOnlyFirstLine(node, token) &&
           TextFormatting.SetToken(node, FirstLinePrefix, token);
}
```

Важно: `newNodes` наполняется только потомками новых корней (и самими корнями), а не предками. Иначе старый якорь-`p` родитель оказался бы исключён. `old` и его токены фиксируются один раз до записи; пакет из двух `p` получает один и тот же вывод. Явный якорь, который сам является новым узлом или не `p`/`title`, игнорируется. Если `anchor` — старый `p` без значения, `token is null` оставляет цель как есть, в том числе уже имеющийся допустимый токен клона. В запасном поиске, когда `old` пуст, оба `before` и `after` равны `null`; выражение `(before ?? after) is { } neighbor` обязательно — безусловный `FirstLineTokenOf(after!)` с `null` даёт `NullReferenceException` или ложный токен, вместо этого `token` остаётся `null`.

`ApplyDocumentDefaultToRetagged` — отдельный контракт для переназначения: он не использует ни `anchor`, ни ближайших соседей и не применяет пустое значение. Поэтому `p`/`title` с прежним `first-line-3_0`, ставший `p` после retag, при неоднородном окружении сохраняет `3_0`; при однородном окружении `first-line-1_5` — заменяет. Меняется только `node`; остальные элементы не трогаются.

- [ ] **Step 4: Прогнать ядровые проверки и зафиксировать зелёный результат.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.FirstLineFormattingTests|FullyQualifiedName~CoreTests.FirstLineInheritanceTests"`

Expected: PASS.

- [ ] **Step 5: Написать headless-проверки обязательных путей создания.**

Создайте `FirstLineIndentTests.cs`. `Show` принимает полный XML топика, вешает счётчик описаний снимков Undo и показывает `AuthorView` в обычном headless-окне; `Settle` нужен после `KeyPress`/фокуса, `Focus` повторяет реальный путь `FocusEditor` и проверяет `CurrentNode`.

```csharp
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class FirstLineIndentTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 640, Height = 480, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
    }

    private static BlockEditor Focus(Window window, AuthorView author, DitaNode node, int offset = 0)
    {
        var editor = author.EditorFor(node)!;
        editor.FocusEditor(offset);
        Settle();
        Assert.Same(node, author.CurrentNode);
        return editor;
    }

    [AvaloniaFact]
    public void EnterInBody_NewParagraphInheritsCurrentBlocksValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-6\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-12\">Первый абзац.</p>" +
            "<p outputclass=\"first-line-1_5\">Второй абзац.</p>" +
            "</conbody></concept>");
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var first = paragraphs[0];
        var second = paragraphs[1];
        Focus(window, author, first, "Первый".Length);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle();
        var created = author.CurrentNode!;
        Assert.Equal("p", created.Name);
        Assert.NotSame(first, created);
        Assert.NotSame(second, created);
        Assert.Same(created, first.NextSibling);
        Assert.Same(second, created.NextSibling);
        Assert.Equal(12, ParagraphFormatting.FirstLineOf(created)!.Value);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(second)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void EnterInDirectCellText_MakesBothParagraphsInherit()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<table><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry>Первый абзац.</entry></row></tbody></tgroup></table></conbody></concept>");
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        Focus(window, author, entry, 3);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle();
        var paragraphs = entry.ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.Equal(2, paragraphs.Count);
        Assert.All(paragraphs, p => Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(p)!.Value));
        Assert.Equal("Первый абзац.", entry.InnerText);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertedParagraphAndTermAtInsertPoint_InheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.Surface.InsertElement("p"));
        Settle();
        var paletteParagraph = author.CurrentNode!;
        Assert.NotSame(p, paletteParagraph);
        Assert.Equal("p", paletteParagraph.Name);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(paletteParagraph)!.Value);

        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        Assert.True(author.Surface.InsertElement("term"));
        Settle();
        var phraseBlock = document.Root.Descendants().FirstOrDefault(n =>
            n.Name == "p" && n.DescendantsAndSelf().Any(d => d.Name == "term"));
        Assert.NotNull(phraseBlock);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(phraseBlock!)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void PasteHtmlAtInsertPoint_NewBlocksInheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        Assert.True(author.PasteHtml("<p>Вставка из Word.</p>"));
        Settle();
        var pasted = document.Root.Descendants().Single(n => n.Name == "p" && n.InnerText == "Вставка из Word.");
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(pasted)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void PasteHtmlWithTable_SplitAtCaret_GivesTailParagraphInheritedValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">До ХВОСТ</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var head = body.FirstElement("p")!;
        Focus(window, author, head, 3);
        Assert.True(author.PasteHtml("Да<table><tr><td>A</td></tr></table>"));
        author.FlushPendingEdits();
        Dispatcher.UIThread.RunJobs();
        var children = body.ElementChildren().ToList();
        Assert.Equal(new[] { "p", "table", "p" }, children.Select(n => n.Name).ToArray());
        Assert.Equal("До Да", children[0].InnerText.Trim());
        Assert.Equal("ХВОСТ", children[2].InnerText.Trim());
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(children[2])!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void NewTableAndCaptionTitles_InheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Перед таблицей.</p>" +
            "<table id=\"with-caption\"><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry>Ячейка.</entry></row></tbody></tgroup></table></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        var table = TableNodeBuilder.Build(new TableResult(1, 1, false, "Новая таблица"), document, p);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(table.FirstElement("title")!)!.Value);
        Assert.True(author.Surface.InsertBlock(table));
        Settle();
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(table.FirstElement("title")!)!.Value);

        var existing = document.Root.Descendants().First(n => n.Name == "table" && n.GetAttribute("id") == "with-caption");
        var cell = existing.Descendants().First(n => n.Name == "entry");
        Focus(window, author, cell, 0);
        Assert.True(author.Surface.SetCaptionName("Подпись"));
        Settle();
        var oldTitle = existing.FirstElement("title")!;
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(oldTitle)!.Value);
        Focus(window, author, cell, 0);
        Assert.False(author.Surface.ToggleCaption());
        Settle();
        Assert.Null(existing.FirstElement("title"));
        Focus(window, author, cell, 0);
        Assert.True(author.Surface.ToggleCaption());
        Settle();
        var recreated = existing.FirstElement("title")!;
        Assert.NotSame(oldTitle, recreated);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(recreated)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void FillFigure_BothInsertionRoutesWriteInheritedTitle()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Текст <image href=\"pic.png\"/> и ещё.</p>" +
            "</conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.Surface.WrapImageAsFigure());
        Settle();
        var wrapped = document.Root.Descendants().Single(n => n.Name == "fig");
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(wrapped.FirstElement("title")!)!.Value);

        var second = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, second, 0);
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "other.png");
        var knownFigures = document.Root.Descendants().Where(n => n.Name == "fig").ToHashSet();
        Assert.True(author.Surface.InsertFigure(image));
        Settle();
        var inserted = document.Root.Descendants().Single(n => n.Name == "fig" && !knownFigures.Contains(n));
        Assert.NotSame(wrapped, inserted);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(inserted.FirstElement("title")!)!.Value);
        window.Close();
    }
}
```

Этот набор покрывает Enter в теле, Enter в прямой текстовой ячейке (обе новые `p`), палитру и фразовый `term` в точке вставки, настоящий `PasteHtml` в точку между блоками и **PasteHtml в текст с разделением** (`p` Word + таблица; хвостовой `p` обязан получить значение через `BlockOperations.SplitBlock`), таблицу из `TableNodeBuilder`, `SetCaptionName`, `ToggleCaption`, `InsertFigure` и `WrapImageAsFigure`. Отдельно проверьте вручную/через тот же `Show`, что `PasteDitaBlocksAtInsertPoint`, `PasteInlineAtInsertPoint`, `InsertBlocks`, `InsertElementAt`, `InsertUnnumberedImage` и `TypeAtInsertPoint` дают тот же результат: все они проходят общий `InheritFirstLine`, поэтому достаточно одного шага отладки по каждому методу (например, `author.TypeAtInsertPoint("Текст")` после `author.PlaceInsertPointAfter(p)` и проверка созданного `p`).

- [ ] **Step 6: Убедиться, что headless-проверки падают до подключения путей.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~FirstLineIndentTests`

Expected: FAIL: сначала компиляция на отсутствующей перегрузке `TableNodeBuilder.Build(..., document, p)`; после добавления необязательных параметров и передачи `Document` до подключения остальных вызовов — FAIL на утверждениях о токене, потому что `AuthorView`/`BlockOperations`/`TableNodeBuilder` ещё создают блоки без наследования.

- [ ] **Step 7: Подключить единый помощник во всех точках аудита.**

В `AuthorSurfaceBase` добавьте закрытый помощник и используйте его во всех перечисленных методах **до** `Changed`:
```csharp
private void InheritFirstLine(DitaNode? anchor, params DitaNode[] inserted)
{
    if (Document is null || inserted.Length == 0)
    {
        return;
    }

    ParagraphFormatting.WithDocumentDefaults(Document, inserted,
        anchor is { Name: "p" or "title" } ? anchor : null);
}
```
- `InsertElement`: после успешного `EditCommands.InsertInto` → `InheritFirstLine(CurrentNode, created);`.
- `InsertElementAt`: там же → `InheritFirstLine(CurrentNode, created);`.
- `InsertBlock`: после успешного `InsertionPlanner.InsertBlocks` → `InheritFirstLine(CurrentNode, inserted.ToArray());`. `InsertionPlanner.InsertBlocks` возвращает `IReadOnlyList<DitaNode>`/`null`, а помощник принимает `params DitaNode[]`; передавать сам интерфейс без `ToArray()` нельзя.
- `InsertBlocks(IReadOnlyList<DitaNode>)`: после успешного `InsertionPlanner.InsertBlocks` → `InheritFirstLine(CurrentNode, blocks.ToArray());`.
- `TryInsertInlineAtInsertPoint`: после успешного `TryAddInlineToBlock` → `InheritFirstLine(CurrentNode, block);`.
- `TryInsertNestedBlockAtInsertPoint`: после успешного `TryAddNestedBlock` → `InheritFirstLine(CurrentNode, block);`.
- `InsertUnnumberedImage`: после успешного `TryAddInlineToBlock` → `InheritFirstLine(CurrentNode, created);`.
- `InsertBlocks(DitaNode parent, int index, IReadOnlyList<DitaNode> blocks, bool pushUndo)`: после цикла вставки и до `Changed` → `InheritFirstLine(CurrentNode, blocks.ToArray());`. Это покрывает Word/HTML, свои блоки, фразовый `p` и ячейки.
- `WrapBlocks`: после успешного `EditCommands.Wrap`, только для нового `wrapper`:
```csharp
if (wrapper.Name is "p" or "title")
{
    ParagraphFormatting.WithDocumentDefault(Document, wrapper,
        CurrentNode is { Name: "p" or "title" } ? CurrentNode : null);
}
```
- `InsertFigure`: после `figure` уже вставлен, вызовите `FillFigure(figure, image, CurrentNode);`. `WrapImageAsFigure`: перенесите `parent.Insert(parent.IndexOf(paragraph) + 1, figure);` **до** вызова `FillFigure(figure, image, paragraph);`; после этого удалите прежний `parent.Insert` и оставьте проверку пустого абзаца. `FillFigure` больше не `static`, получает `DitaNode? anchor = null` и после заполнения текста делает:
```csharp
if (Document is not null && title.Name == "title")
{
    ParagraphFormatting.WithDocumentDefault(Document, title,
        anchor is { Name: "p" or "title" } ? anchor : null);
}
```
- `SetCaptionName`: запомните `var createdTitle = title is null;` до создания; после `title.SetText(text)` и до `Changed` при `createdTitle` вызовите `ParagraphFormatting.WithDocumentDefault(Document, title);`. При переименовании существующего `title` вызова нет.
- `ToggleCaption`: после `captioned.Insert(0, title)` и до `Changed` вызовите `ParagraphFormatting.WithDocumentDefault(Document, title);`.
- `PasteCells` в `AuthorSurfaceBase.Cells.cs`: после `var result = TableClipboard.Paste(...)`, если `result.Written > 0`, соберите уникальные `Entry` области `new CellRange(row, row + rows.Count - 1, column, column + columns - 1)` и вызовите `ParagraphFormatting.WithDocumentDefaults(Document!, entries.ToArray())` до `Changed`. `TableClipboard.Paste` гарантирует, что все уникальные ячейки этой области — только что заполненные цели; дубликаты объединённых ячеек исключите `Distinct(ReferenceEqualityComparer.Instance)`.

В `BlockOperations` добавьте `using DitaStudio.Core.Publishing;` и необязательный `DitaDocument? document = null` в обе перегрузки. Новая сигнатура и тело `DitaNode`-перегрузки обязаны **пробрасывать** документ в `InlineContent`-перегрузку, а не отбрасывать его:
```csharp
public static DitaNode? SplitBlock(DitaNode block, int offset, DitaDocument? document = null) =>
    SplitBlock(InlineContent.FromNode(block), offset, document);
```
В `InlineContent`-перегрузке после `var block = segment.Node;` добавьте локальную функцию:
```csharp
DitaNode Finish(DitaNode created)
{
    if (document is not null)
    {
        ParagraphFormatting.WithDocumentDefault(document, created, block);
    }

    return created;
}
```
В ветке `NextListItem` после `next.Parent.Insert(..., newItem)` верните `Finish(tail)`; в обычной ветке после `parent.Insert(... created)` верните `Finish(created)` (в обеих ранней и поздней ветках вставки). В `AuthorView.Editing.SplitNow` передайте `Document` третьим аргументом; в `AuthorView.Paste.PasteHtmlAtCaret` — `BlockOperations.SplitBlock(head, caret, Document)`. Без проброса `document` в expression-bodied `DitaNode`-перегрузке тест `PasteHtmlWithTable_SplitAtCaret_GivesTailParagraphInheritedValue` упадёт: именно его хвостовой `p` создаётся после разделения и должен получить `first-line-1_5`.

В `AuthorView.Editing.SplitCell` после успешного `EditCommands.Append(cell,"p")` вызовите `WithDocumentDefault(Document!, appended)`; после `cell.Add(head); cell.Add(tail);` вызовите `WithDocumentDefaults(Document!, new[] { head, tail })`. В `InsertAfterBlock` после `InsertionPlanner.InsertBlock` вызовите `WithDocumentDefaults(Document!, new[] { created }, anchor)`, где `anchor` — параметр метода (метод сам проверит `p`/`title`). В `InsertIntoCell` после `EditCommands.Append` вызовите `WithDocumentDefaults(Document!, new[] { created }, CurrentNode)`.

В `AuthorView.InsertPoint.cs` добавьте `using DitaStudio.Core.Publishing;`. В `TypeAtInsertPoint` до `ClearInsertPoint()` сохраните `var anchor = CurrentNode;`, после `EditCommands.InsertInto` вызовите `WithDocumentDefaults(Document!, new[] { created }, anchor);`, затем обновите представление. В `PasteInlineAtInsertPoint` дополнительного вызова не нужно: созданный `p` уходит в `Surface.InsertBlocks`, уже подключённый в этом шаге.

В `TableNodeBuilder.Build(TableResult options, DitaDocument? document = null, DitaNode? anchor = null)` после `table.Add(title)` и до `return table` вызовите:
```csharp
if (document is not null)
{
    ParagraphFormatting.WithDocumentDefault(document, title,
        anchor is { Name: "p" or "title" } ? anchor : null);
}
```
В `InsertViewModel.Tables` замените `TableNodeBuilder.Build(options)` на `TableNodeBuilder.Build(options, pane.Document, node)`. Старые вызовы `Build(options)` в тестах остаются валидными и не меняют поведение без документа.

Проверьте отсутствие двойного наследования: `FillFigure` вызывается только для нового рисунка; `InsertFigure`/`WrapImageAsFigure` не вызывают `InheritFirstLine` дополнительно. Если таблица из `TableNodeBuilder` уже получила токен и `InsertBlock` вызвал пакетный помощник, второй вызов видит `HasOnlyFirstLine` и ничего не переписывает.

- [ ] **Step 8: Добиться PASS всех проверок наследования и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.FirstLineInheritanceTests|FullyQualifiedName~CoreTests.FirstLineFormattingTests"`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FirstLineIndentTests|FullyQualifiedName~AuthorViewTests.Enter_SplitsParagraph|FullyQualifiedName~AuthorViewTests.EnterSuggestions_AlwaysOfferParagraph|FullyQualifiedName~CaptionNameTests|FullyQualifiedName~TablePasteTests|FullyQualifiedName~FootnoteClipboardTests"`

Expected: PASS. Проверьте также `dotnet build DitaStudio.sln -c Debug` — не должно быть новых ошибок nullable/неоднозначности `Build`.

```pwsh
git add src/DitaStudio.Core/Publishing/ParagraphFormatting.cs src/DitaStudio.Presentation/Authoring/BlockOperations.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs src/DitaStudio.Presentation/ViewModels/TableNodeBuilder.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.Tables.cs src/DitaStudio.Desktop/Authoring/AuthorView.Editing.cs src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs tests/DitaStudio.Tests/FirstLineChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/FirstLineIndentTests.cs
git commit -m "feat: inherit first-line indent in every new paragraph and title"
```

---

### Task 3: Визуальный отступ первой строки в AvaloniaEdit

**Files:**
- Create: `src/DitaStudio.Desktop/Authoring/FirstLineIndentRenderer.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs` (`ApplyBlockFormat`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs` (заголовок CALS-таблицы создаётся в обход `BuildTextBlockRow`)
- Test: `tests/DitaStudio.Desktop.Tests/FirstLineIndentTests.cs`

**Interfaces:**
- Consumes: `ParagraphFormatting.FirstLineOf(DitaNode)`, `BlockEditor.TextArea.TextView`, `TextView.ElementGenerators`, `VisualLineElementGenerator`, `VisualLineElement`, `DrawableTextRun`, `VisualLine.GetVisualPosition/GetTextLineVisualXPosition/GetVisualColumn`, `TextView.GetPosition`.
- Produces:
  - `public double BlockEditor.FirstLineIndentDip { get; }`
  - `public bool BlockEditor.UsesFallbackFirstLineIndent { get; }`
  - `public void BlockEditor.SetFirstLineIndent(double? points);`
  - внутренние `FirstLineIndentElementGenerator`, `FirstLineIndentElement`, `FirstLineIndentRun`.

Геометрия: ширина строго `points * 96.0 / 72.0`; для 1,5 — 2 DIP. Элемент имеет `VisualLength = 1`, `DocumentLength = 0`; поэтому в визуальных колонках настоящий текст начинается с колонки 1, но все документные смещения/каретка остаются от 0. Элемент **не предлагает собственную позицию каретки**: его `GetNextCaretPosition` возвращает конец визуального элемента (позицию настоящего начала текста), `HandlesLineBorders = true` подавляет неявный fake-stop в колонке 0, `GetVisualColumn(0)` возвращает `VisualColumn + 1`, `GetRelativeOffset` — `RelativeTextOffset`. Так позиция 0 остаётся началом текста, стрелка влево/Backspace/выделение не попадают в отступ. `DrawableTextRun` нулевой высоты ничего не рисует и имеет ширину 2; он участвует в `TextFormatter`, поэтому перенос учитывает 2 DIP только на первой строке, а строки продолжения остаются на левом краю.

**Длинные абзацы — явное исключение.** `VisualLine.ConstructVisualElements` в AvaloniaEdit 11.4.1 при `FirstDocumentLine.Length > VisualLine.LENGTH_LIMIT` (3000) создаёт только `VisualLineText` и не вызывает элемент-генераторы. Поэтому для документа одной строки длиннее 3000 символов нельзя получить «только первую строку» без форка AvaloniaEdit. `BlockEditor.SetFirstLineIndent` запоминает желаемую ширину `_firstLineIndentDip` и при `Document.TextLength > VisualLine.LENGTH_LIMIT` включает `_firstLineIndentFallback`: генератору отдаётся ширина 0, а редактируемому блоку ставится `Padding.Left = dip` (2 DIP для 1,5 пт). Весь блок, включая продолжения переноса, сдвигается на 2 DIP, зато отступ виден, ширина не удваивается, а `Padding` не попадает в модель/публикации. При возврате длины к 3000 и меньше fallback снимается (`Padding.Left=0`), генератор снова получает 2 DIP. Обновление режима вызывается из `SetFirstLineIndent` и из `OnDocumentChanged` при наборе/удалении, поэтому переход через границу 3000 работает без перестройки документа. `FirstLineIndentDip` возвращает желаемую ширину в обоих режимах; `UsesFallbackFirstLineIndent` — только для проверок и диагностики.

- [ ] **Step 1: Написать падающие тесты геометрии, переноса, каретки, выделения, пустого абзаца и чипа.**

Добавьте в `FirstLineIndentTests` следующие проверки (файл и helper'ы уже созданы задачей 2). Для импорта нужны `AvaloniaEdit`, `AvaloniaEdit.Document`, `AvaloniaEdit.Rendering` и `DitaStudio.Core.Publishing`.

```csharp
[AvaloniaFact]
public void Indent_IsTwoDip_OnlyOnFirstLine_AndTextIsUnchanged()
{
    var text = string.Join(' ', Enumerable.Repeat("длинный текст для проверки переноса строк", 10));
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        $"<p outputclass=\"first-line-1_5 align-left\">{text}</p>" +
        $"<p outputclass=\"align-left\">{text}</p>" +
        "</conbody></concept>");
    window.Width = 320;
    Settle();
    var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
    var indented = author.EditorFor(paragraphs[0])!;
    var plain = author.EditorFor(paragraphs[1])!;
    Assert.Equal(2.0, indented.FirstLineIndentDip, 3);
    Assert.Equal(0.0, plain.FirstLineIndentDip, 3);
    var before = XmlSerializer.ToXml(document.Root);

    static (double First, double Next) Geometry(BlockEditor editor)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var line = Assert.Single(view.VisualLines);
        Assert.True(line.TextLines.Count > 1, "длинный абзац должен переноситься");
        var first = line.TextLines[0];
        var next = line.TextLines[1];
        var startColumn = editor.FirstLineIndentDip > 0 ? 1 : 0;
        return (line.GetTextLineVisualXPosition(first, startColumn),
                line.GetTextLineVisualXPosition(next, line.GetTextLineVisualStartColumn(next)));
    }

    var i = Geometry(indented);
    var p = Geometry(plain);
    Assert.InRange(i.First - p.First, 1.95, 2.05);
    Assert.InRange(Math.Abs(i.Next - p.Next), 0.0, 0.05);
    Assert.Equal(text, indented.Text);
    Assert.Equal(text, plain.Text);
    author.FlushPendingEdits();
    Assert.Equal(before, XmlSerializer.ToXml(document.Root));
    window.Close();
}

[AvaloniaFact]
public void CaretSelectionHitTest_AndSpellingGeometry_FollowIndentWithoutText()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        "<p outputclass=\"first-line-1_5\">Слово и ещё слово.</p></conbody></concept>");
    var p = document.Root.Descendants().First(n => n.Name == "p");
    var editor = Focus(window, author, p, 0);
    var view = editor.TextArea.TextView;
    view.EnsureVisualLines();
    var line = Assert.Single(view.VisualLines);
    var first = line.TextLines[0];
    var startX = line.GetTextLineVisualXPosition(first, 1);
    Assert.InRange(startX, 1.95, 2.05);
    Assert.Equal(0, editor.CaretOffset);
    Assert.Equal(1, editor.TextArea.Caret.VisualColumn);
    var caret = editor.TextArea.Caret.CalculateCaretRectangle();
    Assert.InRange(caret.X, startX - 0.05, startX + 0.05);

    var y = view.GetVisualPosition(new TextViewPosition(editor.Document.GetLocation(0)), VisualYPosition.TextMiddle).Y;
    var hit = view.GetPosition(new Point(1, y));
    Assert.NotNull(hit);
    Assert.Equal(0, editor.Document.GetOffset(hit!.Value.Location));
    editor.CaretOffset = editor.Document.GetOffset(hit.Value.Location);
    Assert.Equal(1, editor.TextArea.Caret.VisualColumn);

    editor.Select(0, 5);
    var selection = Assert.Single(editor.SelectionRectangles());
    Assert.InRange(selection.Left, startX - 0.05, startX + 0.05);
    var spelling = BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = 0, Length = 5 }).ToList();
    Assert.NotEmpty(spelling);
    Assert.True(spelling.Min(r => r.Left) >= startX - 1.0, "геометрия орфографии начинается у текста, а не у фиктивного пробела");

    editor.TextArea.ClearSelection();
    editor.CaretOffset = 0;
    Focus(window, author, p, 0);
    var before = p.InnerText;
    window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
    Settle();
    Assert.Equal(before, p.InnerText);
    Assert.Equal(before, editor.Text);
    window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
    Settle();
    var keyboardOwner = author.Editors.FirstOrDefault(e => e.TextArea.IsKeyboardFocusWithin);
    Assert.NotNull(keyboardOwner);
    if (ReferenceEquals(keyboardOwner, editor))
    {
        Assert.Equal(0, editor.CaretOffset);
        Assert.NotEqual(0, editor.TextArea.Caret.VisualColumn);
    }
    window.Close();
}

[AvaloniaFact]
public void EmptyParagraph_DrawsNoIndent_AndGetsItAfterFirstCharacter()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        "<p outputclass=\"first-line-1_5\"></p></conbody></concept>");
    var p = document.Root.Descendants().First(n => n.Name == "p");
    var editor = author.EditorFor(p)!;
    var view = editor.TextArea.TextView;
    Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
    view.EnsureVisualLines();
    Assert.DoesNotContain(view.VisualLines.SelectMany(l => l.Elements), e => e.DocumentLength == 0);
    Focus(window, author, p, 0);
    window.KeyTextInput("Текст");
    Settle();
    view.EnsureVisualLines();
    var line = Assert.Single(view.VisualLines);
    Assert.Equal(0, line.Elements[0].DocumentLength);
    Assert.Equal(1, line.Elements[0].VisualLength);
    window.Close();
}

[AvaloniaFact]
public void ChipAtOffsetZero_IsAfterIndent_AndDoesNotDisplaceIt()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        "<p outputclass=\"first-line-1_5\"><image href=\"pic.png\"/>Начало.</p>" +
        "<p><image href=\"pic.png\"/>Начало.</p></conbody></concept>");
    var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
    var indented = author.EditorFor(paragraphs[0])!;
    var plain = author.EditorFor(paragraphs[1])!;
    var beforeText = indented.Text;
    var iv = indented.TextArea.TextView;
    var pv = plain.TextArea.TextView;
    iv.EnsureVisualLines();
    pv.EnsureVisualLines();
    var il = Assert.Single(iv.VisualLines);
    var pl = Assert.Single(pv.VisualLines);
    Assert.True(il.Elements.Count >= 2);
    Assert.Equal(0, il.Elements[0].DocumentLength);
    Assert.Equal(1, il.Elements[0].VisualLength);
    Assert.Equal(1, il.Elements[1].VisualColumn);
    Assert.True(il.Elements[1].DocumentLength > 0);
    var ix = il.GetVisualPosition(1, VisualYPosition.TextMiddle).X;
    var px = pl.GetVisualPosition(0, VisualYPosition.TextMiddle).X;
    Assert.InRange(ix - px, 1.95, 2.05);
    Assert.Equal(beforeText, indented.Text);
    window.Close();
}

[AvaloniaFact]
public void TableTitleAndCells_WithoutBuildTextBlockRow_ReceiveIndent()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        "<table><title outputclass=\"first-line-1_5\">Таблица</title>" +
        "<tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
        "<entry outputclass=\"first-line-1_5\">Ячейка</entry></row></tbody></tgroup></table>" +
        "<simpletable><strow><stentry outputclass=\"first-line-1_5\">Простая</stentry></strow></simpletable>" +
        "</conbody></concept>");
    var tableTitle = document.Root.Descendants().First(n => n.Name == "table").FirstElement("title")!;
    var entry = document.Root.Descendants().First(n => n.Name == "entry");
    var stentry = document.Root.Descendants().First(n => n.Name == "stentry");
    Assert.Equal(2.0, author.EditorFor(tableTitle)!.FirstLineIndentDip, 3);
    Assert.Equal(2.0, author.EditorFor(entry)!.FirstLineIndentDip, 3);
    Assert.Equal(2.0, author.EditorFor(stentry)!.FirstLineIndentDip, 3);
    window.Close();
}

[AvaloniaFact]
public void ParagraphLongerThanThreeThousand_UsesWholeBlockFallback_InsteadOfLostIndent()
{
    var text = new string('Ж', 3001);
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        $"<p outputclass=\"first-line-1_5 align-left\">{text}</p>" +
        $"<p outputclass=\"align-left\">{text}</p>" +
        "</conbody></concept>");
    window.Width = 320;
    Settle();
    var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
    var indented = author.EditorFor(paragraphs[0])!;
    var plain = author.EditorFor(paragraphs[1])!;
    var iv = indented.TextArea.TextView;
    var pv = plain.TextArea.TextView;
    Assert.True(indented.UsesFallbackFirstLineIndent);
    Assert.False(plain.UsesFallbackFirstLineIndent);
    Assert.Equal(2.0, indented.FirstLineIndentDip, 3);
    Assert.Equal(2.0, indented.Padding.Left, 3);
    Assert.Equal(0.0, plain.Padding.Left, 3);
    iv.EnsureVisualLines();
    pv.EnsureVisualLines();
    var il = Assert.Single(iv.VisualLines);
    var pl = Assert.Single(pv.VisualLines);
    Assert.True(il.TextLines.Count > 1);
    Assert.True(pl.TextLines.Count > 1);
    Assert.DoesNotContain(il.Elements, e => e.DocumentLength == 0);
    var ix = iv.TranslatePoint(new Point(0, 0), window)!.Value.X;
    var px = pv.TranslatePoint(new Point(0, 0), window)!.Value.X;
    Assert.InRange(ix - px, 1.95, 2.05);
    Assert.Equal(text, indented.Text);
    window.Close();
}

[AvaloniaFact]
public void CrossingThreeThousandCharacters_SwitchesFallbackBothWays()
{
    var text = new string('Ж', 2999);
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Тема</title><conbody>" +
        $"<p outputclass=\"first-line-1_5\">{text}</p></conbody></concept>");
    var p = document.Root.Descendants().First(n => n.Name == "p");
    var editor = author.EditorFor(p)!;
    Assert.False(editor.UsesFallbackFirstLineIndent);
    Assert.Equal(0.0, editor.Padding.Left, 3);
    editor.Document.Insert(editor.Document.TextLength, "аб");
    Settle();
    Assert.True(editor.UsesFallbackFirstLineIndent);
    Assert.Equal(2.0, editor.Padding.Left, 3);
    Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
    editor.Document.Remove(editor.Document.TextLength - 2, 2);
    Settle();
    Assert.False(editor.UsesFallbackFirstLineIndent);
    Assert.Equal(0.0, editor.Padding.Left, 3);
    Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
    window.Close();
}
```

В `ChipAtOffsetZero...` `beforeText` содержит `U+FFFC` внутри текста редактора, но не содержит пробелов, добавленных отступом; равенство после раскладки — доказательство, что визуальный элемент не попал в документ.

- [ ] **Step 2: Убедиться, что новые проверки падают.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~FirstLineIndentTests`

Expected: FAIL компиляции на `FirstLineIndentDip`/`SetFirstLineIndent`/`UsesFallbackFirstLineIndent`; после их добавления геометрические проверки без генератора упадут на `i.First - p.First` (0 вместо 2) и на отсутствии элемента нулевой документной длины, а тесты длинного абзаца — на `UsesFallbackFirstLineIndent`/нулевом `Padding.Left`.

- [ ] **Step 3: Добавить визуальный элемент и зарегистрировать его до чипов.**

Создайте `FirstLineIndentRenderer.cs`:
```csharp
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace DitaStudio.Desktop.Authoring;

/// <summary>Невидимый отступ первой строки: визуальная ширина без единого символа документа.</summary>
internal sealed class FirstLineIndentElementGenerator : VisualLineElementGenerator
{
    private double _width;
    public double Width
    {
        get => _width;
        set => _width = Math.Max(0, value);
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        if (_width <= 0 || startOffset != 0)
        {
            return -1;
        }

        var line = CurrentContext.VisualLine.FirstDocumentLine;
        return line.Offset == 0 && line.Length > 0 ? 0 : -1;
    }

    public override VisualLineElement ConstructElement(int offset) => new FirstLineIndentElement(_width);
}

internal sealed class FirstLineIndentElement : VisualLineElement
{
    public FirstLineIndentElement(double width) : base(1, 0)
    {
        Width = width;
    }

    public double Width { get; }

    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
        new FirstLineIndentRun(Width, TextRunProperties);

    public override bool HandlesLineBorders => true;

    public override int GetVisualColumn(int relativeTextOffset) => VisualColumn + VisualLength;

    public override int GetRelativeOffset(int visualColumn) => RelativeTextOffset;

    public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) =>
        VisualColumn + VisualLength;
}

internal sealed class FirstLineIndentRun : DrawableTextRun
{
    private readonly TextRunProperties _properties;
    public FirstLineIndentRun(double width, TextRunProperties properties)
    {
        Width = width;
        _properties = properties;
    }

    public double Width { get; }
    public override int Length => 1;
    public override TextRunProperties Properties => _properties;
    public override Size Size => new(Width, 0);
    public override double Baseline => 0;
    public override void Draw(DrawingContext drawingContext, Point origin)
    {
    }
}
```

В `BlockEditor` объявите поля `private readonly FirstLineIndentElementGenerator _firstLineIndent = new();`, `private double _firstLineIndentDip;`, `private bool _firstLineIndentFallback;`, а в конструкторе вставьте:
```csharp
TextArea.TextView.ElementGenerators.Add(_firstLineIndent);
TextArea.TextView.ElementGenerators.Add(new ChipGenerator(this));
```
Порядок важен: генератор отступа регистрируется **до** `ChipGenerator`, иначе чип в offset 0 встанет перед отступом или перекроет его. Оба элемента тогда участвуют в одной штатной раскладке. Добавьте рядом со свойством `Content`:
```csharp
public double FirstLineIndentDip => _firstLineIndentDip;

public bool UsesFallbackFirstLineIndent => _firstLineIndentFallback;

public void SetFirstLineIndent(double? points)
{
    _firstLineIndentDip = points is { } value && value > 0 ? value * 96.0 / 72.0 : 0.0;
    UpdateFirstLineIndent();
}

private void UpdateFirstLineIndent()
{
    // VisualLine.ConstructVisualElements не запускает генераторы для document line длиннее 3000:
    // без запасного сдвига длинный абзац/заголовок молча потерял бы отступ.
    var fallback = _firstLineIndentDip > 0 && Document.TextLength > VisualLine.LENGTH_LIMIT;
    var generatedWidth = fallback ? 0.0 : _firstLineIndentDip;
    var changed = Math.Abs(_firstLineIndent.Width - generatedWidth) >= 0.0001;
    _firstLineIndent.Width = generatedWidth;
    var padding = fallback ? _firstLineIndentDip : 0.0;
    if (_firstLineIndentFallback != fallback || Math.Abs(Padding.Left - padding) >= 0.0001)
    {
        _firstLineIndentFallback = fallback;
        Padding = new Thickness(padding, Padding.Top, Padding.Right, Padding.Bottom);
        changed = true;
    }

    if (changed)
    {
        TextArea.TextView.Redraw();
    }
}
```
`Redraw()` обязателен после изменения ширины: он пересоздаёт visual lines, меняет колонки/перенос и карту каретки. `SetFirstLineIndent(null/0)` должен снимать и генератор, и fallback-поля смещения при снятии класса и при повторном `ApplyBlockFormat` после вставки. В `OnDocumentChanged`, сразу после `_content.Replace(...)` и до `ContentChanged`, вызовите `if (_firstLineIndentDip > 0) UpdateFirstLineIndent();` — тогда пересечение 3000 символов в обе стороны переключает `Padding.Left`/ширину генератора без перестройки документа. Не добавляйте сдвиг дважды: при fallback `_firstLineIndent.Width` обязан быть 0; при обычном режиме `Padding.Left` — 0 (исходный `Padding` редактора равен нулю). Это и есть уточнённое поведение для длинных абзацев: вместо незаметной потери отступа весь блок сдвигается на 2 DIP.

- [ ] **Step 4: Применить настройку ко всем редакторам, включая CALS-заголовок и ячейки.**

В `AuthorView.ApplyBlockFormat` добавьте первой строкой после входа:
```csharp
editor.SetFirstLineIndent(ParagraphFormatting.FirstLineOf(node));
```
Берите именно `node`, а не `FormatSource`: first-line — абзацное свойство самого `p`/`title`; наследование от контейнеров `note`/`div` сюда не относится. В `AuthorView.Tables.cs` в `BuildCalsTable` после `var titleEditor = CreateEditor(InlineContent.FromNode(title));` добавьте `titleEditor.SetFirstLineIndent(ParagraphFormatting.FirstLineOf(title));` — заголовок CALS строится в обход `BuildTextBlockRow` и без этого отступ не получит. `BuildCell` уже вызывает `ApplyBlockFormat(editor, cellNode)` для прямой текстовой ячейки; ячейка с `<p>` проходит через `BuildTextBlockRow` и тоже получит настройку. `AuthorView.Paste.cs` уже вызывает `ApplyBlockFormat(editor, editor.Node)` после переноса абзацного форматирования из Word, поэтому новый `SetFirstLineIndent` обновит и этот случай.

Проверьте порядок в `BlockEditor` constructor: `ElementGenerators` доступен после создания `TextEditor`; генератор поля создаётся до конструктора. Не добавляйте `InlineObjectElement`/`Control` для отступа — это создало бы лишний элемент в visual tree и сломало бы обход по `VisualLine.Elements`.

- [ ] **Step 5: Добиться PASS геометрии и защитить контракт.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FirstLineIndentTests|FullyQualifiedName~JustificationTests|FullyQualifiedName~TableSelectionTests|FullyQualifiedName~WordFormattingDisplayTests"`

Expected: PASS, включая `ParagraphLongerThanThreeThousand_UsesWholeBlockFallback_InsteadOfLostIndent` и `CrossingThreeThousandCharacters_SwitchesFallbackBothWays`. Для коротких строк проверяется только первая строка; для document line длиннее 3000 оба теста фиксируют документированное исключение — сдвиг всего блока через `Padding.Left` на 2 DIP и снятие генераторного отступа (`DocumentLength == 0` элементов у длинного абзаца нет). Если геометрия каретки расходится, проверьте, что `FirstLineIndentElement.GetNextCaretPosition` не возвращает 0 (фиктивную колонку), а `GetVisualColumn(0)` возвращает `VisualColumn + VisualLength`; не компенсируйте сдвиг установкой `Caret.VisualColumn` в коде команды. Если ширина 2 меняет высоту строки, `DrawableTextRun.Size` должен остаться `(Width, 0)`, `Baseline = 0`; высоту задаёт только текст.

```pwsh
git add src/DitaStudio.Desktop/Authoring/FirstLineIndentRenderer.cs src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs tests/DitaStudio.Desktop.Tests/FirstLineIndentTests.cs
git commit -m "feat: draw first-line indent in the Avalonia author editor"
```

---

### Task 4: Команда в меню «Оформление», Undo и документация

**Files:**
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs`
- Modify: `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/FirstLineIndentTests.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`
- Modify: `README.md`, `USAGE.md`, `samples/DitaStudioGuide/tasks/edit-content.dita`, `samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita`

**Interfaces:**
- Consumes: `ParagraphFormatting.FirstLine15Pt`, `FirstLineTargets`, `ApplyFirstLineToAll`; `AuthorSurfaceBase.BeforeStructuralEdit`, `FlushPendingEdits`, `Changed`; `DocumentView.Undo/PerformUndo`, `MainViewModel.Insert`; `MainWindow.BuildFormatMenu`.
- Produces:
  - `public bool AuthorSurfaceBase.ApplyFirstLineIndentToAll();`
  - `bool IAuthorSurface.ApplyFirstLineIndentToAll() => false;`
  - `private void InsertViewModel.ApplyFirstLineToAll()` с `[RelayCommand]` → `ApplyFirstLineToAllCommand`.

Ресурсы:
```xml
<data name="Menu_FirstLineIndentAll" xml:space="preserve">
  <value>Первая строка 1,5 пт для всех абзацев и заголовков</value>
</data>
<data name="Msg_FirstLineIndentAll" xml:space="preserve">
  <value>Отступ первой строки для всех абзацев и заголовков</value>
</data>
<data name="Msg_FirstLineIndentApplied" xml:space="preserve">
  <value>Первая строка 1,5 пт задана для всех абзацев и заголовков.</value>
</data>
```
В `Strings.resx` те же ключи по-английски: `1.5 pt first-line indent for all paragraphs and titles`, `First-line indent for all paragraphs and titles`, `A 1.5 pt first-line indent is applied to all paragraphs and titles.`.

- [ ] **Step 1: Добавить ресурсы, метод поверхности и команду Presentation.**

В `IAuthorSurface` (рядом с другими командами оформления) добавьте `bool ApplyFirstLineIndentToAll() => false;`. В `AuthorSurfaceBase`:
```csharp
public bool ApplyFirstLineIndentToAll()
{
    if (Document is null)
    {
        return false;
    }

    FlushPendingEdits();
    var targets = ParagraphFormatting.FirstLineTargets(Document, ParagraphFormatting.FirstLine15Pt);
    if (targets.Count == 0)
    {
        return false;
    }

    BeforeStructuralEdit(Loc.T("Msg_FirstLineIndentAll"));
    ParagraphFormatting.ApplyFirstLineToAll(Document, ParagraphFormatting.FirstLine15Pt);
    var focus = CurrentNode is { } node &&
                Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, node)) ? node : null;
    Changed(focus, null, Document.Root);
    return true;
}
```
`FirstLineTargets` вызывается до снимка отмены: при пустом списке нет ни `BeforeStructuralEdit`, ни `IsDirty`, ни перестройки. После успешной записи `Changed(..., parent: null, ...)` даёт `AfterStructuralEdit` полный `Rebuild(focus)`, сохраняя текущий узел в фокусе, если он ещё в документе; все видимые `p`/`title` перечитывают `@outputclass`. Не вызывайте `Rebuild` напрямую до снимка.

В `InsertViewModel.Text.cs` рядом с `ParagraphSettings`:
```csharp
[RelayCommand]
private void ApplyFirstLineToAll()
{
    var author = _docs.Current?.Author;
    if (author is null)
    {
        return;
    }

    if (!author.ApplyFirstLineIndentToAll())
    {
        return;
    }

    _docs.RefreshAllTabTitles();
    _hooks.RefreshAttributePanel?.Invoke();
    _shell.StatusText = Loc.T("Msg_FirstLineIndentApplied");
}
```
В `MainWindow.BuildFormatMenu` в список `ItemsSource` после пункта «Параметры абзаца…» добавьте самостоятельный элемент (не вложенное подменю):
```csharp
new MenuItem
{
    Header = Loc.T("Menu_FirstLineIndentAll"),
    Command = ViewModel.Insert.ApplyFirstLineToAllCommand,
    IsEnabled = ViewModel.Current is not null
},
```
Он выполняет действие сразу, без диалога и без параметра команды. Пункт доступен и вне курсора в абзаце: команда относится ко всему документу, а не к `CurrentNode`.

- [ ] **Step 2: Добавить headless-проверку идемпотентности без снимка.**

В `FirstLineIndentTests`:
```csharp
[AvaloniaFact]
public void ApplyToAll_WhenAlreadyExactlyOnePointFive_DoesNothing()
{
    var (window, author, document, undo) = Show(
        "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
        "<p outputclass=\"first-line-1_5\">Абзац.</p></conbody></concept>");
    document.IsDirty = false;
    var before = XmlSerializer.ToXml(document.Root);
    Assert.False(author.Surface.ApplyFirstLineIndentToAll());
    Assert.Equal(before, XmlSerializer.ToXml(document.Root));
    Assert.False(document.IsDirty);
    Assert.Empty(undo);
    window.Close();
}
```
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~FirstLineIndentTests`
Expected: PASS после реализации Step 1; до неё — FAIL компиляции на `ApplyFirstLineIndentToAll`.

- [ ] **Step 3: Написать headless-проверку настоящего меню и Undo через `MainWindowTests`.**

В `MainWindowTests` добавьте `using DitaStudio.Core.Publishing;` и тест. Он использует существующие `_project`, `OpenAsync`, `pane.PerformUndo`, `pane.Undo.NextUndoDescription` и `Dispatcher.UIThread.RunJobs`; файл создаётся в копии проекта, как в существующих тестах.
```csharp
[AvaloniaFact]
public async Task FirstLineMenu_AppliesAll_UndoesAsOneStep_AndUndoRemovesInheritance()
{
    var (window, vm) = await OpenAsync();
    var path = Path.Combine(_project, "concepts", "first-line.dita");
    File.WriteAllText(path,
        "<concept id=\"fl\"><title outputclass=\"keep first-line-12\">Заголовок</title>" +
        "<shortdesc outputclass=\"first-line-12\">Кратко.</shortdesc><conbody>" +
        "<p id=\"plain\">Первый абзац.</p><p outputclass=\"first-line-3\">Второй абзац.</p>" +
        "<note><p>В примечании.</p></note><ul><li><p>В списке.</p></li></ul>" +
        "<table><title>Таблица</title><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
        "<entry><p>В ячейке.</p></entry></row></tbody></tgroup></table>" +
        "<fig><title>Рисунок</title><image href=\"pic.png\"/></fig>" +
        "</conbody></concept>");
    var pane = (DocumentView)vm.OpenDocument!(path)!;
    Dispatcher.UIThread.RunJobs();
    var document = pane.Document;
    var plain = document.Root.Descendants().Single(n => n.GetAttribute("id") == "plain");
    pane.AuthorEditor.EditorFor(plain)!.FocusEditor(0);
    Dispatcher.UIThread.RunJobs();
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root);
    var beforeUndo = pane.Undo.NextUndoDescription;

    var format = pane.AuthorEditor.EditorFor(plain)!.BuildContextMenu(0).Items.OfType<MenuItem>()
        .Single(i => (string?)i.Header == "Оформление");
    var item = format.ItemsSource!.OfType<MenuItem>()
        .Single(i => (string?)i.Header == "Первая строка 1,5 пт для всех абзацев и заголовков");
    item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();

    Assert.All(document.Root.DescendantsAndSelf().Where(n => n.Name is "p" or "title"),
        n => Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(n)!.Value));
    Assert.Equal("first-line-12", document.Root.Descendants().First(n => n.Name == "shortdesc").GetAttribute("outputclass"));
    Assert.Equal("Отступ первой строки для всех абзацев и заголовков", pane.Undo.NextUndoDescription);
    Assert.True(document.IsDirty);

    pane.PerformUndo();
    Dispatcher.UIThread.RunJobs();
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
    Assert.Equal(beforeUndo, pane.Undo.NextUndoDescription);

    pane.PerformRedo();
    Dispatcher.UIThread.RunJobs();
    Assert.All(document.Root.DescendantsAndSelf().Where(n => n.Name is "p" or "title"),
        n => Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(n)!.Value));
    Assert.True(document.IsDirty);
    pane.PerformUndo();
    Dispatcher.UIThread.RunJobs();
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));

    var restored = document.Root.Descendants().Single(n => n.GetAttribute("id") == "plain");
    pane.AuthorEditor.EditorFor(restored)!.FocusEditor(0);
    Dispatcher.UIThread.RunJobs();
    var known = document.Root.Descendants().Where(n => n.Name == "p").ToHashSet();
    Assert.True(pane.Author.InsertElement("p"));
    Dispatcher.UIThread.RunJobs();
    var added = document.Root.Descendants().Single(n => n.Name == "p" && !known.Contains(n));
    Assert.Null(ParagraphFormatting.FirstLineOf(added));
    pane.PerformUndo();
    Dispatcher.UIThread.RunJobs();
    Assert.DoesNotContain(document.Root.Descendants(), n => ReferenceEquals(n, added));
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
    window.Close();
}
```
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~MainWindowTests.FirstLineMenu_AppliesAll`
Expected: до добавления пункта меню — FAIL `Sequence contains no matching element` на поиске заголовка; после шагов 1 и Step 2 — PASS. После `PerformUndo` проверяется совпадение XML и описания следующего шага, но **не** `IsDirty == false`: текущий `UndoStack.Restore` всегда ставит документу `IsDirty = true`. Не «чините» Undo и не требуйте в тестах ложного флага; запрет на dirty/историю относится к отказу и к идемпотентному вызову до `BeforeStructuralEdit` (он проверяется отдельным тестом выше).

- [ ] **Step 4: Документировать поведение в четырёх местах.**

В `README.md` в списке возможностей «Автора» добавьте пункт:
> **Первая строка 1,5 пт для всех абзацев и заголовков** — отдельный пункт контекстного меню «Оформление», без диалога: ставит `first-line-1_5` всем `p`/`title` документа, включая вложенные, и новые абзацы/заголовки наследуют его из XML. Это типографский отступ, а не цвет; отмена возвращает прежний XML и снимает наследование.

В `USAGE.md` рядом с «Параметры абзаца» опишите: где находится пункт, что он заменяет прежние значения и сохраняет прочие классы, что новый `p`/`title` наследует значение, что после Undo новый блок не получает отменённый отступ, что команда не нужна при простом открытии файла. Там же отметьте ограничение длинных абзацев: при одной document line длиннее 3000 символов «Автор» сдвигает весь блок на 2 DIP (строки продолжения тоже), потому что AvaloniaEdit не вызывает генераторы визуальных элементов для таких строк; публикации это не меняет. В `samples/DitaStudioGuide/tasks/edit-content.dita` и `samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita` добавьте соответствующий пример/примечание в раздел оформления абзаца; явно используйте слова «отступ первой строки», «1,5 пт», «не цвет». Если существующий снимок руководства показывает подменю «Оформление», пересоберите затронутые снимки штатным `DITASTUDIO_GUIDE_SHOTS=1`; не заменяйте текст руководства устаревшим снимком.

- [ ] **Step 5: Прогнать проверки и зафиксировать.**

Run: `dotnet build DitaStudio.sln -c Debug`
Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.FirstLineFormattingTests|FullyQualifiedName~CoreTests.FirstLineInheritanceTests|FullyQualifiedName~CoreTests.ParagraphFormattingTests"`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FirstLineIndentTests|FullyQualifiedName~MainWindowTests.FirstLineMenu_AppliesAll|FullyQualifiedName~LanguageMenuTests|FullyQualifiedName~SampleProjectsTests"`

Expected: PASS. `LanguageMenuTests` подтверждает, что новые русские строки имеют английские пары и не протекают в английское меню; `SampleProjectsTests` — что руководства остаются валидными DITA и собираются.

```pwsh
git add src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs tests/DitaStudio.Desktop.Tests/FirstLineIndentTests.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs README.md USAGE.md samples/DitaStudioGuide/tasks/edit-content.dita samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita
git commit -m "feat: add first-line indent command, undo and documentation"
```

---

### Task 5: Регрессионные проверки экспорта CSS/HTML и DOCX

**Files:**
- Modify: `tests/DitaStudio.Tests/FirstLineChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Consumes: `ParagraphFormatting.ClassCss`, `TextFormatting.CustomClassCss`, `HtmlPublisher.Publish`, `DocxPublisher.Publish`, `PublishOptions`, `WithProject`, `CheckValidDocx`, OpenXML `Paragraph`, `Style`, `Indentation.FirstLine`, `ParagraphProperties.ParagraphStyleId`.
- Produces: `CoreChecks.FirstLinePublishingTests()` и `[Fact] FirstLinePublishingTests`; production-код экспорта не меняется, потому что общий путь классов уже разворачивает `first-line-1_5` в CSS и производный стиль DOCX.

HTML и PDF получают один `text-indent: 1.5pt`: HTML-генератор добавляет объявление в атрибут `style` элемента, а PDF печатает тот же HTML через Chromium и отдельного правила не имеет. DOCX получает `w:ind w:firstLine="30"` в производном стиле `p`/`title`, потому что `DocxStyleSheet.RegisterSizeClass` читает то же `TextFormatting.CustomClassCss`. Проверка должна читать либо прямое свойство абзаца, либо свойство его `pStyle` — не только имя стиля.

- [ ] **Step 1: Добавить интеграционные проверки HTML, PDF-стиля и DOCX.**

```csharp
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;

internal static void FirstLinePublishingTests()
{
    Section("Первая строка 1,5 пт: HTML/PDF-стиль и DOCX");
    Check(ParagraphFormatting.ClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt" &&
          TextFormatting.CustomClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt",
        "общий путь HTML/PDF отдаёт text-indent: 1.5pt для first-line-1_5");

    WithProject(new Dictionary<string, string>
    {
        ["t.dita"] = """
            <concept id="t">
              <title outputclass="first-line-1_5">Заголовок с отступом</title>
              <conbody><p outputclass="first-line-1_5">Абзац с отступом.</p></conbody>
            </concept>
            """,
        ["m.ditamap"] = "<map><title>M</title><topicref href=\"t.dita\"/></map>"
    }, (root, project) =>
    {
        var htmlPath = new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"),
            new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true }).EntryFile;
        var html = File.ReadAllText(htmlPath);
        Check(Regex.Matches(html, "text-indent:\\s*1\\.5pt").Count >= 2,
            "HTML: text-indent: 1.5pt есть у p и title");
        Check(html.Contains("first-line-1_5"), "HTML: класс first-line-1_5 остаётся в разметке");

        var docx = Path.Combine(root, "first-line.docx");
        new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), new PublishOptions { Language = "ru" }, docx);
        CheckValidDocx(docx, "first-line-1_5");
        using var package = WordprocessingDocument.Open(docx, false);
        var styles = package.MainDocumentPart!.StyleDefinitionsPart!.Styles!
            .Elements<Style>().Where(s => s.StyleId?.Value is not null)
            .ToDictionary(s => s.StyleId!.Value!, s => s);
        var body = package.MainDocumentPart.Document.Body!;
        string? FirstLine(Paragraph paragraph)
        {
            var direct = paragraph.ParagraphProperties?.Indentation?.FirstLine?.Value;
            if (direct is not null)
            {
                return direct;
            }

            var id = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
            return id is not null && styles.TryGetValue(id, out var style)
                ? style.StyleParagraphProperties?.Indentation?.FirstLine?.Value
                : null;
        }

        var bodyParagraph = body.Descendants<Paragraph>().First(p => p.InnerText.Contains("Абзац с отступом"));
        var titleParagraph = body.Descendants<Paragraph>().First(p => p.InnerText.Contains("Заголовок с отступом"));
        Check(FirstLine(bodyParagraph) == "30" && FirstLine(titleParagraph) == "30",
            "DOCX: w:firstLine=30 twips у абзаца и заголовка (напрямую или в pStyle)");
    });
}
```

Добавьте в `CoreTests` `[Fact] public void FirstLinePublishingTests() => Run(CoreChecks.FirstLinePublishingTests);`. В существующей проверке `ParagraphFormattingTests` (`FeedbackChecks.cs`) ничего не удаляйте: она остаётся охраной `ClassCss("first-line-12")`. Если HTML-разметка поменяет имя/порядок атрибутов, проверяйте семантическое наличие `text-indent` у элементов с классом, не ослабляйте проверку до глобального `Contains("text-indent")`. Для DOCX проверьте оба уровня — прямое `ParagraphProperties.Indentation` и `StyleParagraphProperties.Indentation`; эталон — 30, не 1,5 и не 3.

- [ ] **Step 2: Запустить интеграционные проверки и полный экспортный регресс.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.FirstLinePublishingTests|FullyQualifiedName~CoreTests.ParagraphFormattingTests|FullyQualifiedName~CoreTests.FormatClassOnAnyElementTests|FullyQualifiedName~CoreTests.DocxStylingTests"`

Expected: PASS без изменений `HtmlRenderer`/`DocxRenderer`/`DocxStyleSheet`: поддержка уже есть в общем пути `ParagraphFormatting.ClassCss` → `TextFormatting.CustomClassCss`. Если новая проверка падает, сначала выясните, теряется ли класс при выводе конкретного `p`/`title` или неверно разрешается `pStyle`; исправляйте общий путь применения классов, а не добавляйте частное условие `if (node.Name == "p")`. Для PDF отдельного кода нет: `text-indent: 1.5pt` из того же HTML проверен строкой выше; при наличии Chromium прогоните прежние `CefPreviewTests` без изменения их настройки.

- [ ] **Step 3: Полные ворота и коммит.**

Run: `dotnet build DitaStudio.sln -c Debug`
Run: `dotnet test tests/DitaStudio.Tests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests`

Expected: все проверки зелёные; `FirstLineFormattingTests`, `FirstLineInheritanceTests`, `FirstLinePublishingTests`, геометрия/каретка и headless-сценарий меню/Undo проходят. Старые `ParagraphFormattingTests`, `JustificationTests`, `TableSelectionTests`, `FormatClassOnAnyElementTests`, `DocxStylingTests`, `SampleProjectsTests` не ослаблены. Ручной сценарий на копии `samples/GuideSample`: применить пункт «Оформление → Первая строка 1,5 пт для всех абзацев и заголовков», увидеть сдвиг начала первых строк у абзацев разных уровней и отсутствие сдвига у строк продолжения; сохранить, переоткрыть, убедиться, что значение осталось и файл не изменился только от открытия; нажать Undo — вернулись прежние `@outputclass`, а новый абзац больше не получает отменённый отступ; опубликовать HTML и DOCX и увидеть `text-indent: 1.5pt`/отступ Word.

```pwsh
git add tests/DitaStudio.Tests/FirstLineChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "test: cover first-line indent in HTML/PDF and DOCX"
```
