# Вставка у курсора-черты, списки и пути изображений — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Дать всем командам вставки и Ctrl+V единый точный адрес места вставки, общий разбор буфера и правило выхода абзаца из списка, а также сделать пути изображений едиными для «Автора», HTML, DOCX, проверки и `conref`.

**Architecture:** Чистая логика выбора места и разбора буфера живёт в `DitaStudio.Core.Editing`; Presentation и Desktop только читают модель, вызывают планировщик и делают одну структурную правку. `AuthorView.InsertPoint` переезжает в ядро как общий адрес `Parent/Index`, которым пользуются `IAuthorSurface`, `AuthorSurfaceBase`, команды и `Ctrl+V`. Пути изображений сводятся к `ImagePaths`: запись нового файла и вычисление `href` относительно документа, совместимое чтение старого пути от корня проекта и пересчёт при раскрытии `conref`.

**Tech Stack:** .NET 8, C# 12, Avalonia 11.3, xUnit, мягкие проверки `CoreChecks`, Avalonia.Headless.XUnit, `DitaCatalog`/`ModelAutomaton`, `AtomicFile`.

**Spec:** `docs/superpowers/specs/2026-12-21-authoring-pages-footnotes-keys-design.md` (разделы «Цели и границы», «Архитектура», 1–2, «Проверка» и «Риски и меры» в части этого плана).

## Global Constraints

- Исходная точка — ветка `master`, HEAD `fb3492f`; не трогать чужие незакоммиченные файлы и `.agents/worktrees`.
- Не менять каталог элементов: `li > p` остаётся допустимым; меняется только место, выбираемое по умолчанию. Существующие валидные документы читаются без миграции.
- Точный слот вставки неприкосновенен: если в нём объект недопустим, искать место у предков, но не подменять вставкой внутрь абзаца-якоря или в конец чужого пункта; при отсутствии места документ не менять и показывать сообщение.
- Одна операция вставки — один шаг отмены. До первой мутации проверить контент-модель; при отказе не оставлять изменений.
- Любая запись пользовательского файла идёт через `AtomicFile`; `DitaDocument.Save` не обходить.
- Интерфейс, комментарии и пользовательские сообщения — на русском; новые ключи `Loc` добавлять и в `Strings.resx`, и в `Strings.ru.resx`.
- Тесты ядра — мягкие `Check(...)` в `internal static partial class CoreChecks`, один новый раздел регистрируется `[Fact]` в `CoreTests`; тесты Desktop — `[AvaloniaFact]`/`[AvaloniaTheory]` и настоящие события headless-окна. Не заменять их пустыми проверками.
- Не реализовывать форматирование Word, живую пагинацию, модальные сноски и удаление/нормализацию ключей: это другие планы. В этом плане допустимо не менять поведение HTML→DITA, кроме перечисленного ниже.
- Все команды выполнять из `C:\WibeProjects\DitaStudio`; фильтр xUnit указывать по полному имени класса/метода.

---

### Task 1: Чистый адрес вставки и общий планировщик

**Files:**
- Create: `src/DitaStudio.Core/Editing/InsertPoint.cs`
- Create: `src/DitaStudio.Core/Editing/InsertionPlanner.cs`
- Test: `tests/DitaStudio.Tests/InsertionPlannerChecks.cs`
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (после `CatalogTests`, до разделов вставки)

**Interfaces:**
- Consumes: `DitaNode`, `DitaCatalog.Default.InsertableAt/CanInsert/CreateElement/ChildNames`, `EditCommands.InsertInto/ElementIndexOf/ChildIndexForElementIndex`, `ElementDef.Automaton.Validate`.
- Produces:
```csharp
namespace DitaStudio.Core.Editing;

public sealed record InsertPoint(DitaNode Anchor, DitaNode Parent, int Index, bool Before = false);
public readonly record struct BlockPlacement(DitaNode Parent, int ElementIndex);
public enum ParagraphPlacement { Default, InsideListItem }

public static class InsertionPlanner
{
    public static BlockPlacement? PlaceBlock(DitaNode anchor, string name, InsertPoint? slot = null,
        ParagraphPlacement paragraphs = ParagraphPlacement.Default);
    public static BlockPlacement? PlaceBlocks(DitaNode anchor, IReadOnlyList<DitaNode> blocks,
        InsertPoint? slot = null, ParagraphPlacement paragraphs = ParagraphPlacement.Default);
    public static string? DefaultTextBlock(InsertPoint slot);
    public static DitaNode? InsertBlock(DitaNode anchor, string name, InsertPoint? slot = null,
        ParagraphPlacement paragraphs = ParagraphPlacement.Default);
    public static IReadOnlyList<DitaNode>? InsertBlocks(DitaNode anchor, IReadOnlyList<DitaNode> blocks,
        InsertPoint? slot = null, ParagraphPlacement paragraphs = ParagraphPlacement.Default);
    public static DitaNode? InsertDefaultBlock(InsertPoint slot);
    public static BlockPlacement? NextListItem(DitaNode paragraph);
}
```
- Все `Index` у `InsertPoint`/`BlockPlacement` — среди дочерних **элементов**, как у `EditCommands.InsertInto`. `BlockInsertion.Index` из `BlockClipboard` остаётся индексом среди всех детей; преобразование выполняет Task 3.

- [ ] **Step 1: Написать падающий раздел проверок ядра.**

`tests/DitaStudio.Tests/InsertionPlannerChecks.cs`:

```csharp
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void InsertionPlannerTests()
    {
        Section("Точная позиция вставки и правило абзаца после списка");

        var document = DitaDocument.Parse("""
            <concept id="c"><title>Т</title><conbody>
              <p>Первый.</p><p>Второй.</p>
              <ul><li><p>Вложенный абзац.</p></li><li>Соседний.</li></ul>
            </conbody></concept>
            """);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var ul = body.FirstElement("ul")!;
        var item = ul.ElementChildren().First();
        var nested = item.FirstElement("p")!;

        var before = InsertionPlanner.PlaceBlock(first, "note", new InsertPoint(first, body, 0, Before: true));
        Check(before is { ElementIndex: 0 } && ReferenceEquals(before.Value.Parent, body),
            "перед первым блоком сохраняется точный индекс 0");
        Check(InsertionPlanner.InsertBlock(first, "note", new InsertPoint(first, body, 0, Before: true))?.Parent == body,
            "InsertBlock вставляет note точно перед якорем");

        var afterList = InsertionPlanner.PlaceBlock(item, "table");
        Check(afterList is { } table && ReferenceEquals(table.Parent, body) &&
              table.ElementIndex == EditCommands.ElementIndexOf(body, ul) + 1,
            "таблица после li встаёт после всего ul, а не внутрь списка");

        var escaped = InsertionPlanner.InsertBlock(nested, "p");
        Check(escaped?.Parent == body && ReferenceEquals(escaped, body.ElementChildren().Last()),
            "обычный абзац из li>p уходит после внешнего списка");

        var explicitP = InsertionPlanner.InsertBlock(item, "p",
            new InsertPoint(item, item, 0, Before: true), ParagraphPlacement.InsideListItem);
        Check(explicitP?.Parent == item,
            "только явное размещение InsideListItem создаёт второй p внутри li");

        var emptyListSlot = new InsertPoint(body, ul, 1);
        Check(InsertionPlanner.DefaultTextBlock(emptyListSlot) == "li",
            "в слот списка без текстового блока выбирается допустимый li, а не p");
        var firstOfList = InsertionPlanner.InsertDefaultBlock(emptyListSlot);
        Check(firstOfList?.Name == "li" && firstOfList.Parent == ul &&
              ReferenceEquals(ul.ElementChildren().ElementAt(emptyListSlot.Index), firstOfList),
            "InsertDefaultBlock создаёт выбранный li точно в слоте");

        Check(InsertionPlanner.NextListItem(nested) is { } next &&
              ReferenceEquals(next.Parent, ul) && next.ElementIndex == EditCommands.ElementIndexOf(ul, item) + 1,
            "NextListItem указывает следующий li того же уровня сразу после текущего li");
        Check(InsertionPlanner.NextListItem(item) is null, "у li без вложенного p продолжения списка нет");

        var impossible = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><p>Текст.</p></conbody></concept>");
        Check(InsertionPlanner.PlaceBlock(impossible.Root.FirstElement("conbody")!.FirstElement("p")!, "li") is null,
            "недопустимый блок не подменяется вставкой в чужой абзац или контейнер");
    }
}
```

В `CoreTests.cs` добавить:

```csharp
[Fact] public void InsertionPlannerTests() => Run(CoreChecks.InsertionPlannerTests);
```

- [ ] **Step 2: Убедиться, что тест красный.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.InsertionPlannerTests"`
Expected: FAIL компиляции: `CS0246` для `InsertPoint`/`InsertionPlanner`/`ParagraphPlacement`.

- [ ] **Step 3: Создать минимальный планировщик.**

`InsertPoint.cs`:

```csharp
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Editing;

/// <summary>Место между блоками: вставить в Parent на ElementIndex перед/после Anchor.</summary>
public sealed record InsertPoint(DitaNode Anchor, DitaNode Parent, int Index, bool Before = false);
```

`InsertionPlanner.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Editing;

/// <summary>Решённое место блока; ElementIndex считается среди дочерних элементов.</summary>
public readonly record struct BlockPlacement(DitaNode Parent, int ElementIndex);

public enum ParagraphPlacement
{
    Default,
    InsideListItem
}

public static class InsertionPlanner
{
    private static readonly string[] PreferredTextBlocks = { "p", "li", "step", "dd", "entry" };

    public static BlockPlacement? PlaceBlock(DitaNode anchor, string name, InsertPoint? slot = null,
        ParagraphPlacement paragraphs = ParagraphPlacement.Default) =>
        PlaceNames(anchor, new[] { name }, slot, paragraphs);

    public static BlockPlacement? PlaceBlocks(DitaNode anchor, IReadOnlyList<DitaNode> blocks,
        InsertPoint? slot = null, ParagraphPlacement paragraphs = ParagraphPlacement.Default)
    {
        var names = blocks.Where(b => b.Kind == NodeKind.Element).Select(b => b.Name).ToArray();
        return names.Length == 0 ? null : PlaceNames(anchor, names, slot, paragraphs);
    }

    private static BlockPlacement? PlaceNames(DitaNode anchor, IReadOnlyList<string> names,
        InsertPoint? slot, ParagraphPlacement paragraphs)
    {
        // Абзац как самостоятельный блок не остаётся внутри li, если это обычная вставка.
        if (paragraphs == ParagraphPlacement.Default && names.Contains("p") &&
            OutermostListForParagraph(anchor) is { } list)
        {
            return After(list, names);
        }

        if (slot is { } exact)
        {
            if (Accepts(exact.Parent, exact.Index, names))
            {
                return new BlockPlacement(exact.Parent, exact.Index);
            }

            // Точный контейнер не принял объект — выходим после него и выше, но якорь не трогаем.
            return After(exact.Parent, names);
        }

        // Текст прямо в ячейке: блоки идут внутрь неё, как и раньше.
        if (anchor.Name is "entry" or "stentry" &&
            Accepts(anchor, anchor.ElementChildren().Count(), names))
        {
            return new BlockPlacement(anchor, anchor.ElementChildren().Count());
        }

        return After(anchor, names);
    }

    private static BlockPlacement? After(DitaNode from, IReadOnlyList<string> names)
    {
        for (var node = from; node.Parent is { } parent; node = parent)
        {
            var index = EditCommands.ElementIndexOf(parent, node) + 1;
            if (Accepts(parent, index, names))
            {
                return new BlockPlacement(parent, index);
            }
        }

        return null;
    }

    private static bool Accepts(DitaNode parent, int elementIndex, IReadOnlyList<string> names)
    {
        if (DitaCatalog.Default.Get(parent.Name) is not { } def)
        {
            return false;
        }

        var all = DitaCatalog.ChildNames(parent).ToList();
        elementIndex = Math.Clamp(elementIndex, 0, all.Count);
        all.InsertRange(elementIndex, names);
        return def.Automaton.Validate(all, out _, out _);
    }

    private static DitaNode? OutermostListForParagraph(DitaNode anchor)
    {
        var li = anchor.Name == "li" ? anchor : anchor.Ancestors().FirstOrDefault(n => n.Name == "li");
        if (li?.Parent is not { Name: "ul" or "ol" } list)
        {
            return null;
        }

        while (list.Parent is { Name: "li" } owner && owner.Parent is { Name: "ul" or "ol" } outer)
        {
            list = outer;
        }

        return list;
    }

    public static string? DefaultTextBlock(InsertPoint slot)
    {
        var allowed = DitaCatalog.Default.InsertableAt(slot.Parent, slot.Index)
            .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty)).ToList();
        var preferred = PreferredTextBlocks.FirstOrDefault(n => allowed.Any(d => d.Name == n));
        return preferred ?? allowed.FirstOrDefault(d => d.IsMixed)?.Name ?? allowed.FirstOrDefault()?.Name;
    }

    public static DitaNode? InsertDefaultBlock(InsertPoint slot)
    {
        var allowed = DitaCatalog.Default.InsertableAt(slot.Parent, slot.Index)
            .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty)).ToList();
        var def = PreferredTextBlocks.Select(n => allowed.FirstOrDefault(d => d.Name == n))
                      .FirstOrDefault(d => d is not null)
                  ?? allowed.FirstOrDefault(d => d.IsMixed) ?? allowed.FirstOrDefault();
        return def is null ? null : EditCommands.InsertInto(slot.Parent, def.Name, slot.Index);
    }

    public static DitaNode? InsertBlock(DitaNode anchor, string name, InsertPoint? slot = null,
        ParagraphPlacement paragraphs = ParagraphPlacement.Default)
    {
        var place = PlaceBlock(anchor, name, slot, paragraphs);
        return place is { } p ? EditCommands.InsertInto(p.Parent, name, p.ElementIndex) : null;
    }

    public static IReadOnlyList<DitaNode>? InsertBlocks(DitaNode anchor, IReadOnlyList<DitaNode> blocks,
        InsertPoint? slot = null, ParagraphPlacement paragraphs = ParagraphPlacement.Default)
    {
        var place = PlaceBlocks(anchor, blocks, slot, paragraphs);
        if (place is not { } p)
        {
            return null;
        }

        var at = EditCommands.ChildIndexForElementIndex(p.Parent, p.ElementIndex);
        var inserted = new List<DitaNode>(blocks.Count);
        for (var i = 0; i < blocks.Count; i++)
        {
            p.Parent.Insert(Math.Min(at + i, p.Parent.Children.Count), blocks[i]);
            inserted.Add(blocks[i]);
        }

        return inserted;
    }

    /// <summary>Продолжение li>p — новый li после всего текущего li, с вложенными блоками.</summary>
    public static BlockPlacement? NextListItem(DitaNode paragraph)
    {
        if (paragraph.Name != "p" || paragraph.Parent is not { Name: "li" } item ||
            item.Parent is not { Name: "ul" or "ol" } list)
        {
            return null;
        }

        var index = EditCommands.ElementIndexOf(list, item) + 1;
        if (!DitaCatalog.Default.CanInsert(list, "li", index))
        {
            return null;
        }

        var probe = DitaNode.Element("li");
        return DitaCatalog.Default.CanInsert(probe, "p", 0) ? new BlockPlacement(list, index) : null;
    }
}
```

- [ ] **Step 4: Прогнать раздел и убедиться в PASS.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.InsertionPlannerTests"`
Expected: PASS; затем `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName~BlockClipboardTests"` — прежние проверки буфера проходят.

- [ ] **Step 5: Закоммитить фундамент планировщика.**

```pwsh
git add src/DitaStudio.Core/Editing/InsertPoint.cs src/DitaStudio.Core/Editing/InsertionPlanner.cs tests/DitaStudio.Tests/InsertionPlannerChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: add pure insertion planner and exact insert point"
```

---

### Task 2: Точный слот для блока, ссылки, ключа, изображения, рисунка и таблицы

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs` (удалить вложенный `record InsertPoint`, оставить использование `Core.Editing.InsertPoint`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs` (`AuthorViewSurface`: `CurrentInsertPoint`, `InsertInlineNode`, сброс черты после правки)
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs` (`IAuthorSurface` и `IDocumentView`)
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Tables.cs` (`InsertTable` только через `Author.InsertBlock`)
- Test: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`, `tests/DitaStudio.Desktop.Tests/RemarksTests.cs` (тип `InsertPoint` теперь из `Core.Editing`)
- Test: `tests/DitaStudio.Desktop.Tests/AuthorInsertSlotTests.cs`

**Interfaces:**
- Consumes: `InsertPoint`, `BlockPlacement`, `ParagraphPlacement`, `InsertionPlanner` из Task 1.
- Produces в `IAuthorSurface` и `AuthorSurfaceBase`:
```csharp
InsertPoint? CurrentInsertPoint => null;
bool InsertBlock(DitaNode block) => false;
bool InsertBlocks(IReadOnlyList<DitaNode> blocks) => false;
bool InsertElementAt(DitaNode parent, int elementIndex, string name, bool allowInsideListItem = false) => false;
protected bool TryInsertInlineAtInsertPoint(DitaNode node); // AuthorSurfaceBase
public InsertPoint? CurrentInsertPoint => Author.CurrentInsertPoint; // IDocumentView
```
- `AuthorView.InsertPoint` больше не существует как вложенный тип; `using DitaStudio.Core.Editing` уже есть в файлах, где он нужен.

- [ ] **Step 1: Добавить headless-тесты точного слота и командного API.**

`tests/DitaStudio.Desktop.Tests/AuthorInsertSlotTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class AuthorInsertSlotTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    [AvaloniaFact]
    public void Commands_BeforeAndAfter_InsertBlockAndInlineAtExactSlot_OneUndo()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);

        Assert.True(author.PlaceInsertPointBefore(second));
        var table = TableNodeBuilder.Build(new TableResult(1, 1, false, string.Empty));
        Assert.True(author.Surface.InsertBlock(table));
        Assert.Equal(new[] { "p", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(table, body.ElementChildren().ElementAt(1));
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);

        // Ссылка, ключ и картинка без текстового курсора получают p ровно в слоте.
        Assert.True(author.PlaceInsertPointAfter(table));
        var xref = DitaNode.Element("xref");
        xref.SetAttribute("href", "#c/target");
        Assert.True(author.Surface.InsertInlineNode(xref));
        var wrapper = body.ElementChildren().ElementAt(2);
        Assert.Equal("p", wrapper.Name);
        Assert.Same(xref, wrapper.ElementChildren().Single());
        Assert.Equal("p", body.ElementChildren().ElementAt(3).Name);

        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().First()));
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-name");
        Assert.True(author.Surface.InsertInlineNode(keyword));
        Assert.Same(keyword, body.ElementChildren().First().ElementChildren().Single());
        window.Close();
    }

    [AvaloniaFact]
    public void InlineObject_InListSlot_GetsAllowedListItem_NotParagraphAnchor()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li>Один.</li><li>Два.</li></ul></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ul = body.FirstElement("ul")!;
        var first = ul.ElementChildren().First();
        Assert.True(author.PlaceInsertPointAfter(first));

        var image = DitaNode.Element("image");
        image.SetAttribute("href", "../Рисунки/x.png");
        Assert.True(author.Surface.InsertUnnumberedImage(image));

        var inserted = ul.ElementChildren().ElementAt(1);
        Assert.Equal("li", inserted.Name);
        Assert.Same(image, inserted.ElementChildren().Single());
        Assert.Same(first, ul.ElementChildren().First()); // чужой пункт не дополнен
        window.Close();
    }

    [AvaloniaFact]
    public void TableCommand_AtBeforeSlot_DoesNotInsertAfterAnchor()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><note><p>В заметке.</p></note><p>После.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var after = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(after));

        var table = TableNodeBuilder.Build(new TableResult(2, 2, false, string.Empty));
        Assert.True(author.Surface.InsertBlock(table)); // так делает InsertViewModel.InsertTable
        Assert.Same(table, body.ElementChildren().ElementAt(1));
        Assert.Equal(new[] { "note", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public void Command_AtCellInsertPoint_StaysInsideEntry_NotAfterTable()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"1\"><tbody>" +
            "<row><entry><p>В ячейке.</p></entry></row></tbody></tgroup></table></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var table = body.FirstElement("table")!;
        var entry = table.Descendants().First(n => n.Name == "entry");
        var inside = entry.FirstElement("p")!;
        Assert.True(author.PlaceInsertPointBefore(inside));
        Assert.True(author.Surface.InsertElement("ul"));
        Assert.Equal("ul", entry.ElementChildren().First().Name);
        Assert.Same(inside, entry.ElementChildren().Last());
        Assert.Single(body.ElementChildren());
        Assert.Same(table, body.ElementChildren().Single());
        window.Close();
    }
}
```

Здесь `author.Surface` — это `IAuthorSurface`; у `AuthorView` прямого метода `InsertBlock` нет. В тесте используем именно интерфейс, который вызывают ViewModel'и. В `AuthorViewTests.cs` и `RemarksTests.cs` заменить `Assert.IsType<AuthorView.InsertPoint>` на `Assert.IsType<InsertPoint>`; других ручных изменений в старых проверках нет.

- [ ] **Step 2: Убедиться, что тесты красные.**

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~AuthorInsertSlotTests"`
Expected: FAIL компиляции: у `IAuthorSurface` нет `InsertBlock`, `CurrentInsertPoint`/`InsertPoint` неоднозначен.

- [ ] **Step 3: Ввести слот в интерфейсы и базовый класс.**

В `IAuthorSurface` (`IDocumentView.cs`) добавить:

```csharp
InsertPoint? CurrentInsertPoint => null;
bool InsertBlock(DitaNode block) => false;
bool InsertBlocks(IReadOnlyList<DitaNode> blocks) => false;
bool InsertElementAt(DitaNode parent, int elementIndex, string name, bool allowInsideListItem = false) => false;
```

В `IDocumentView` добавить свойство с реализацией по умолчанию:

```csharp
InsertPoint? CurrentInsertPoint => Author.CurrentInsertPoint;
```

В `AuthorSurfaceBase` добавить `public virtual InsertPoint? CurrentInsertPoint => null;`, убрать `InsertSlotOverride()` и переписать входные точки:

```csharp
public bool InsertElement(string name)
{
    if (Document is null || CurrentNode is null)
    {
        return false;
    }

    if (CurrentInsertPoint is null && TryInsertInline(CurrentNode, name))
    {
        return true;
    }

    var place = InsertionPlanner.PlaceBlock(CurrentNode, name, CurrentInsertPoint);
    if (place is not { } p)
    {
        return false;
    }

    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Author_Insert0", name));
    var created = EditCommands.InsertInto(p.Parent, name, p.ElementIndex);
    if (created is null)
    {
        return false;
    }

    Changed(FirstEditable(created), created.Parent);
    return true;
}

public bool InsertElementAt(DitaNode parent, int elementIndex, string name, bool allowInsideListItem = false)
{
    if (Document is null || CurrentNode is null)
    {
        return false;
    }

    var slot = new InsertPoint(CurrentNode, parent, elementIndex);
    var place = InsertionPlanner.PlaceBlock(CurrentNode, name, slot,
        allowInsideListItem ? ParagraphPlacement.InsideListItem : ParagraphPlacement.Default);
    if (place is not { } p)
    {
        return false;
    }

    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Author_Insert0", name));
    var created = EditCommands.InsertInto(p.Parent, name, p.ElementIndex);
    if (created is null)
    {
        return false;
    }

    Changed(FirstEditable(created), created.Parent);
    return true;
}

public bool InsertBlock(DitaNode block)
{
    if (Document is null || CurrentNode is null)
    {
        return false;
    }

    if (InsertionPlanner.PlaceBlocks(CurrentNode, new[] { block }, CurrentInsertPoint) is null)
    {
        return false;
    }

    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Author_Insert0", block.Name));
    var inserted = InsertionPlanner.InsertBlocks(CurrentNode, new[] { block }, CurrentInsertPoint);
    if (inserted is null)
    {
        return false;
    }

    Changed(FirstEditable(block), block.Parent);
    return true;
}

public bool InsertBlocks(IReadOnlyList<DitaNode> blocks)
{
    if (Document is null || CurrentNode is null || blocks.Count == 0)
    {
        return false;
    }

    if (InsertionPlanner.PlaceBlocks(CurrentNode, blocks, CurrentInsertPoint) is null)
    {
        return false;
    }

    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Msg_PasteBlocks0", blocks.Count));
    if (InsertionPlanner.InsertBlocks(CurrentNode, blocks, CurrentInsertPoint) is null)
    {
        return false;
    }

    Changed(FirstEditable(blocks[0]), blocks[0].Parent);
    return true;
}
```

Для фразовых команд (`xref`, `keyword`, `image`) добавить в `AuthorSurfaceBase`:

```csharp
protected bool TryInsertInlineAtInsertPoint(DitaNode node)
{
    if (Document is null || CurrentNode is null || CurrentInsertPoint is not { } point ||
        InsertionPlanner.DefaultTextBlock(point) is not { } name)
    {
        return false;
    }

    var probe = DitaNode.Element(name);
    if (!DitaCatalog.Default.CanInsert(probe, node.Name, probe.ElementChildren().Count()))
    {
        return false;
    }

    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Author_Insert0", node.Name));
    var block = InsertionPlanner.InsertDefaultBlock(point);
    if (block is null)
    {
        return false;
    }

    block.Add(node);
    Changed(FirstEditable(block), block.Parent);
    return true;
}
```

В `InsertFigure` заменить `CanPlaceBlock`/`PlaceBlock` на `InsertionPlanner.PlaceBlock(CurrentNode, "fig", CurrentInsertPoint)` и `InsertionPlanner.InsertBlock(CurrentNode, "fig", CurrentInsertPoint)`. В `InsertUnnumberedImage` новый блок выбирать так:

```csharp
if (CurrentInsertPoint is null && FormattingAtCursor() is not null && InsertInlineNode(image))
{
    return true;
}

FlushPendingEdits();
BeforeStructuralEdit(Loc.T("Author_Insert0", "image"));
var created = CurrentInsertPoint is { } point
    ? InsertionPlanner.InsertDefaultBlock(point)
    : InsertionPlanner.InsertBlock(CurrentNode, "p");
if (created is null)
{
    return false;
}

if (!DitaCatalog.Default.CanInsert(created, "image", created.ElementChildren().Count()))
{
    created.RemoveSelf();
    return false;
}

created.Add(image);
Changed(created, created.Parent);
return true;
```

`CanPlaceBlock` после этого удалить. В `InsertViewModel.Tables.cs` убрать ручной `PushUndo`/`node.Parent`/`CanInsert`/`parent.Insert`/`Rebuild`; после `var table = TableNodeBuilder.Build(options);`:

```csharp
if (!pane.Author.InsertBlock(table))
{
    _shell.StatusText = Loc.T("Msg_ATableCannotBeInsertedHere");
    return;
}

_docs.RefreshAllTabTitles();
_hooks.RefreshOutline?.Invoke();
```

- [ ] **Step 4: Подключить адаптер AuthorView и сброс черты.**

В `AuthorView.cs` у `AuthorViewSurface` заменить `InsertSlotOverride` на:

```csharp
public override InsertPoint? CurrentInsertPoint => _view.CurrentInsertPoint;
```

В его `AfterStructuralEdit` первой строкой добавить `_view.ClearInsertPoint();`. В `InsertInlineNode` перед проверкой редактора:

```csharp
if (_view.ActiveEditorFor(CurrentNode) is null && TryInsertInlineAtInsertPoint(node))
{
    return true;
}
```

После `Changed` фокус окажется в блоке. `AuthorView.InsertPoint.cs` больше не объявляет `record`; его `PlaceInsertPoint*`, `TypeAtInsertPoint`, `InsertPointKey` продолжают использовать `InsertPoint` из `DitaStudio.Core.Editing`. В `ShowSuggestions`/`InsertAtSlot` пока ничего не менять — меню будет переведено в Task 3.

- [ ] **Step 5: Прогнать headless-проверки слота и старые проверки авторского редактора.**

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~AuthorInsertSlotTests"`
Expected: PASS (4 теста).

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~AuthorViewTests|FullyQualifiedName~RemarksTests|FullyQualifiedName~ImagePlacementTests"`
Expected: PASS; прежние `Images_ShownAsPictures...`, `Figure_Insert...`, вставка после/перед чертой не сломаны.

- [ ] **Step 6: Закоммитить слот во всех командах.**

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.Tables.cs tests/DitaStudio.Desktop.Tests/AuthorInsertSlotTests.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs tests/DitaStudio.Desktop.Tests/RemarksTests.cs
git commit -m "feat: route author insert commands through the exact insert slot"
```

---

### Task 3: Одно правило абзаца и списка для SplitBlock, BlockClipboard, меню и HTML у курсора

**Files:**
- Modify: `src/DitaStudio.Core/Editing/BlockClipboard.cs` (`FindInsertion` → `InsertionPlanner.PlaceBlocks`)
- Modify: `src/DitaStudio.Core/Editing/EditCommands.cs` (`SplitBlock`: `li > p` → следующий `li`)
- Modify: `src/DitaStudio.Presentation/Authoring/BlockOperations.cs` (`SplitBlock`: тот же переход через `NextListItem`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Editing.cs` (`InsertAfterBlock`, `ShowSuggestions`, `InsertAtSlot`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs` (`PasteHtmlAtCaret`: использовать вернувшийся `created` и его родителя)
- Test: `tests/DitaStudio.Desktop.Tests/ListParagraphTests.cs`
- Test: `tests/DitaStudio.Tests/BlockClipboardChecks.cs` (добавить проверку `li > p`)

**Interfaces:**
- Consumes: `InsertionPlanner.NextListItem`, `PlaceBlock`, `PlaceBlocks`, `BlockPlacement`, `ParagraphPlacement`.
- Produces: поведение `BlockOperations.SplitBlock`/`EditCommands.SplitBlock` для `li > p`, вызов `IAuthorSurface.InsertElementAt(..., allowInsideListItem: true)` только из явных меню.

- [ ] **Step 1: Добавить проверки, что старый путь создаёт второй `p`, а обычный Enter — новый `li`.**

В `BlockClipboardChecks.cs` после проверки `up` добавить:

```csharp
var nestedParagraph = DitaDocument.Parse(
    "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один.</p></li><li><p>Два.</p></li></ul></conbody></concept>")
    .Root.FirstElement("conbody")!.FirstElement("ul")!.FirstElement("li")!.FirstElement("p")!;
var second = BlockClipboard.Parse("<p>Ещё.</p>")!;
var afterList = BlockClipboard.FindInsertion(nestedParagraph, second);
Check(afterList is not null && afterList.Parent.Name == "conbody" &&
      afterList.Index == afterList.Parent.IndexOf(afterList.Parent.FirstElement("ul")!) + 1,
    "обычная вставка абзаца из li>p встаёт после внешнего списка");
```

`tests/DitaStudio.Desktop.Tests/ListParagraphTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class ListParagraphTests
{
    private const string Xml =
        "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один ХВОСТ</p>" +
        "<ul><li>Вложенный.</li></ul></li><li><p>Два.</p></li></ul></conbody></concept>";

    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml = Xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    [AvaloniaFact]
    public void Enter_InListItemParagraph_CreatesNextListItem_AfterWholeItem_WithTail()
    {
        var (window, author, document, undo) = Show();
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var head = ul.FirstElement("li")!.FirstElement("p")!;
        var editor = author.EditorFor(head)!;
        editor.FocusEditor("Один ".Length);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal("Один ", items[0].FirstElement("p")!.InnerText);
        Assert.Contains(items[0].ElementChildren(), n => n.Name == "ul"); // вложенный список остался в первом li
        Assert.Equal("ХВОСТ", items[1].FirstElement("p")!.InnerText);
        Assert.Equal("Два.", items[2].FirstElement("p")!.InnerText);
        Assert.Single(undo);

        Assert.Single(items[0].ElementChildren().Where(n => n.Name == "p"));
        window.Close();
    }

    [AvaloniaFact]
    public void ExplicitInsertElementAt_AllowsSecondParagraph_OnlyWhenMenuRequested()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один.</p></li></ul></conbody></concept>");
        var author = new AuthorView { Project = null };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var li = document.Root.Descendants().First(n => n.Name == "li");
        Assert.True(author.PlaceInsertPointAfter(li.FirstElement("p")!));
        Assert.True(author.Surface.InsertElementAt(li, 1, "p", allowInsideListItem: true));
        Assert.Equal(2, li.ElementChildren().Count(n => n.Name == "p"));
        window.Close();
    }
}
```

- [ ] **Step 2: Убедиться в красном результате.**

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~ListParagraphTests"`
Expected: FAIL: после Enter в `ul` остаётся 2 `li`, а не 3; явная вставка пока не создаёт второй `p` через `InsertElementAt` (метод из Task 2 есть, но меню его не использует).

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName~CoreTests.BlockClipboardTests"`
Expected: FAIL новой проверки: старый `FindInsertion` видит `p` допустимым прямо в `li`.

- [ ] **Step 3: Перевести `SplitBlock` и `BlockClipboard` на общий помощник.**

В `BlockClipboard.FindInsertion` заменить тело на адаптер, сохранив старую семантику индекса среди всех детей:

```csharp
public static BlockInsertion? FindInsertion(DitaNode after, IReadOnlyList<DitaNode> blocks)
{
    var place = InsertionPlanner.PlaceBlocks(after, blocks);
    return place is { } p
        ? new BlockInsertion(p.Parent, EditCommands.ChildIndexForElementIndex(p.Parent, p.ElementIndex))
        : null;
}
```

`BlockOperations.SplitBlock(InlineContent segment, int offset)` в начале после `var block = segment.Node;` сделать специальную ветку до общей проверки:

```csharp
if (InsertionPlanner.NextListItem(block) is { } next)
{
    var tail = DitaNode.Element("p");
    if (!segment.SplitInto(offset, tail))
    {
        return null;
    }

    var newItem = DitaNode.Element("li");
    newItem.Add(tail);
    next.Parent.Insert(EditCommands.ChildIndexForElementIndex(next.Parent, next.ElementIndex), newItem);
    return tail;
}
```

Здесь `offset` уже длина участка; при `offset >= segment.Length` `SplitInto` переносит хвост пустым, поэтому в конце абзаца получается пустой `li > p`. Вложенные списки после `p` остаются у старого `li`: создаётся соседний `li` после всего текущего.

В `EditCommands.SplitBlock` (низкоуровневый путь без фразовых плашек) в начале после проверки `parent` добавить аналогичную ветку:

```csharp
if (InsertionPlanner.NextListItem(block) is { } next)
{
    var caret = Math.Clamp(caretOffset, 0, block.InnerText.Length);
    var tail = block.InnerText[caret..];
    block.SetText(block.InnerText[..caret]);
    var tailParagraph = DitaNode.Element("p");
    tailParagraph.SetText(tail);
    var newItem = DitaNode.Element("li");
    newItem.Add(tailParagraph);
    next.Parent.Insert(EditCommands.ChildIndexForElementIndex(next.Parent, next.ElementIndex), newItem);
    return tailParagraph;
}
```

Этот путь используется только ядром/старыми проверками, но правило у него то же самое.

- [ ] **Step 4: Убирать `p` инлайн-подсказки из `li` и проводить меню через `InsertElementAt`.**

В `AuthorView.Editing.cs`:

```csharp
private void InsertAfterBlock(DitaNode anchor, string element)
{
    BeforeStructuralEdit?.Invoke(this, Loc.T("Author_Insert0", element));
    if (InsertionPlanner.InsertBlock(anchor, element) is not { } created)
    {
        return;
    }

    Modified();
    var focus = created.DescendantsAndSelf().FirstOrDefault(n => n.Kind == NodeKind.Element &&
        DitaCatalog.Default.Get(n.Name) is { IsMixed: true }) ?? created;
    RefreshChildren(anchor.Parent!, Array.Empty<DitaNode>(), focus);
}
```

В `ShowSuggestions` перед циклом предложений вычислить `var paragraphPlace = InsertionPlanner.PlaceBlock(node, "p");`. Внутри цикла после `var slotIndex = EditCommands.ElementIndexOf(parent, anchor) + 1;` пропускать `def.Name == "p"`, если `paragraphPlace` не совпадает с `(parent, slotIndex)` — иначе ниже добавится один корректный пункт. В конце, где раньше искали предка для «Абзаца», заменить ручной обход на:

```csharp
if (!items.Any(i => i.Element == "p") && paragraphPlace is { } place)
{
    var def = catalog.Get("p");
    var anchorNode = place.ElementIndex > 0
        ? place.Parent.ElementChildren().ElementAt(place.ElementIndex - 1)
        : place.Parent;
    var where = ReferenceEquals(anchorNode, node) ? string.Empty : Loc.T("Author_After0", anchorNode.Name);
    var item = new ElementSuggestion("p", $"{Describe("p")}  <p>{where}",
        Loc.T("Author_01Content2", "p", def?.Description ?? string.Empty, def?.ModelText ?? string.Empty));
    items.Add(item);
    slots[item] = place;
}
```

Здесь `slots` — словарь `Dictionary<ElementSuggestion, BlockPlacement>` для пунктов, предлагаемых после/выше; `insideCell` остаётся отдельным словарём. В колбэке `ElementSuggestions` для пунктов из `slots` вызывать `Surface.InsertElementAt(place.Parent, place.ElementIndex, chosen.Element, allowInsideListItem: chosen.Element == "p")`, для `insideCell` — прежний `InsertIntoCell`. `anchors` больше не нужен для блочных пунктов; для пункта «как обычно» по-прежнему `SplitNow(editor, editor.Content.Length)`.

`InsertAtSlot` (меню `Enter`/`Ctrl+Enter`/двойного щелчка) заменить на:

```csharp
private void InsertAtSlot(InsertSlot slot, string element)
{
    // Явный выбор из меню — единственное место, где разрешён второй p внутри li.
    Surface.InsertElementAt(slot.Parent, slot.Index, element, allowInsideListItem: true);
}
```

После этого старые `InsertAfterBlock`-вызовы из `ShowSuggestions` нужно заменить на `slots`/`InsertElementAt`, иначе явный выбор снова потеряет правило. Проверьте поиском, что в `ShowSuggestions` не осталось `anchors[item] = ...`.

- [ ] **Step 5: Исправить HTML-вставку после разделения и прогнать тесты.**

В `PasteHtmlAtCaret` после `var created = BlockOperations.SplitBlock(head, caret);` больше нельзя считать `parent = head.Parent!`: при `li > p` новый абзац уже в новом `li`. Заменить блок

```csharp
var parent = head.Parent!;
if (BlockOperations.SplitBlock(head, caret) is null)
{
    return false;
}
var index = head.IndexInParent + 1;
Surface.InsertBlocks(parent, index, rest, pushUndo: false);
RefreshChildren(parent, new[] { head }, head);
```

на:

```csharp
var createdBlock = BlockOperations.SplitBlock(head, caret);
if (createdBlock is null)
{
    return false;
}

if (rest.Count > 0)
{
    var insertion = InsertionPlanner.PlaceBlocks(createdBlock, rest);
    if (insertion is null)
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
        return false;
    }

    Surface.InsertBlocks(insertion.Parent,
        EditCommands.ChildIndexForElementIndex(insertion.Parent, insertion.ElementIndex),
        rest, pushUndo: false);
}

RefreshChildren(createdBlock.Parent!, new[] { head }, createdBlock);
```

Предварительную проверку `rest` до `SplitBlock` заменить на проверку после получения `createdBlock`: для обычного абзаца и `li > p` место после нового блока ищется тем же `InsertionPlanner.PlaceBlocks`. Если `rest.Count > 0`, сначала разделить блок в исходной позиции курсора, затем проверить место для `rest`, и только после успешной проверки вставлять ведущие `p` в `head` (в редакторе это тот же `editor`, курсор остаётся в конце вставленного текста). При отказе до вставки ведущего текста выполнить `BlockOperations.UndoSplit(head, createdBlock)` и вернуть `false` — документ останется прежним. `UndoSplit` добавляется в `BlockOperations`:

```csharp
public static void UndoSplit(DitaNode head, DitaNode tail)
{
    foreach (var child in tail.Children.ToList())
    {
        tail.Remove(child);
        head.Add(child);
    }

    if (tail.Parent is { Name: "li" } newItem &&
        head.Parent is { Name: "li" } oldItem &&
        !ReferenceEquals(newItem, oldItem) &&
        ReferenceEquals(newItem.Parent, oldItem.Parent))
    {
        newItem.RemoveSelf();
    }
    else
    {
        tail.RemoveSelf();
    }
}
```

`BeforeStructuralEdit` остаётся один на всю операцию. Для ветки `li > p` тест: в `ListParagraphTests` добавить

```csharp
[AvaloniaFact]
public void HtmlTable_AtCaretInListItem_StaysAfterOuterList_AndTailIsNextListItem()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>До ХВОСТ</p></li></ul></conbody></concept>");
    var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
    var p = ul.FirstElement("li")!.FirstElement("p")!;
    author.EditorFor(p)!.FocusEditor(3);
    Dispatcher.UIThread.RunJobs();
    Assert.True(author.PasteHtml("Да<table><tr><td>A</td></tr></table>"));
    author.FlushPendingEdits();
    var body = document.Root.FirstElement("conbody")!;
    Assert.Equal(new[] { "ul", "table" }, body.ElementChildren().Select(n => n.Name).ToArray());
    var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
    Assert.Equal(2, items.Count);
    Assert.Equal("До Да", items[0].FirstElement("p")!.InnerText.Trim());
    Assert.Equal("ХВОСТ", items[1].FirstElement("p")!.InnerText.Trim());
    window.Close();
}
```

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~ListParagraphTests|FullyQualifiedName~PasteFromWordTests|FullyQualifiedName~ListEditingTests"`
Expected: PASS; `EnterSuggestions_AlwaysOfferParagraph_InListItem` по-прежнему предлагает абзац после `<ul>`, а не внутри `li`.

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName~CoreTests.BlockClipboardTests|FullyQualifiedName~CoreTests.EditingTests"`
Expected: PASS.

- [ ] **Step 6: Закоммитить правило списка.**

```pwsh
git add src/DitaStudio.Core/Editing/BlockClipboard.cs src/DitaStudio.Core/Editing/EditCommands.cs src/DitaStudio.Presentation/Authoring/BlockOperations.cs src/DitaStudio.Desktop/Authoring/AuthorView.Editing.cs src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs tests/DitaStudio.Desktop.Tests/ListParagraphTests.cs tests/DitaStudio.Tests/BlockClipboardChecks.cs
git commit -m "fix: keep paragraph insertion outside lists and continue li>p with next li"
```

---

### Task 4: Один классификатор буфера и Ctrl+V в точном слоте

**Files:**
- Create: `src/DitaStudio.Core/Editing/ClipboardClassifier.cs`
- Test: `tests/DitaStudio.Tests/ClipboardClassifierChecks.cs`
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (новый `[Fact] ClipboardClassifierTests`)
- Modify: `src/DitaStudio.Desktop/Authoring/ClipboardContent.cs` (`ReadPayloadAsync`)
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs` (`PastePlainTextAsync` — только классификатор)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs` (`PasteAtInsertPointAsync` → `PastePayloadAsync`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs` (`PasteHtmlAtInsertPoint`, `PasteDitaBlocks`, `PasteAsTable` через слот)
- Test: `tests/DitaStudio.Desktop.Tests/ClipboardInsertionTests.cs`

**Interfaces:**
- Consumes: `HtmlToDita.LooksLikeHtml/Convert`, `TableClipboard.LooksLikeTabular`, `BlockClipboard.Parse`, `IAuthorSurface.InsertBlocks(IReadOnlyList<DitaNode>)`, `IAuthorSurface.InsertUnnumberedImage`, `IAuthorView.PasteImage`.
- Produces:
```csharp
public sealed record ClipboardPayload(
    string? Html = null,
    byte[]? Image = null,
    string ImageExtension = ".png",
    bool HasImage = false,
    string? Text = null,
    string? OwnBlocks = null,
    string? OwnTable = null);

public enum ClipboardKind { Empty, Html, Image, DitaBlocks, Table, Text }
public static class ClipboardClassifier
{
    public static ClipboardKind Kind(ClipboardPayload payload);
}
```
и публичный шов для проверок `public Task<bool> AuthorView.PastePayloadAsync(ClipboardPayload payload)`.

- [ ] **Step 1: Написать проверки приоритетов классификатора и вставки у черты.**

`tests/DitaStudio.Tests/ClipboardClassifierChecks.cs`:

```csharp
using DitaStudio.Core.Editing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void ClipboardClassifierTests()
    {
        Section("Общий классификатор содержимого буфера");

        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "<table><tr><td>A</td></tr></table>")) == ClipboardKind.Html,
            "валидный HTML имеет приоритет над текстом");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "просто текст", Text: "просто текст")) == ClipboardKind.Text,
            "строка без HTML-разметки не считается HTML");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "<p>x</p>", Image: new byte[] { 1 })) == ClipboardKind.Html,
            "HTML важнее картинки, как было у редактора");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Image: new byte[] { 1 }, Text: "OBJ")) == ClipboardKind.Image,
            "картинка важнее текста OBJ");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(HasImage: true, Text: "OBJ")) == ClipboardKind.Image,
            "нечитаемая картинка тоже подавляет текстовый вид буфера");

        var blocks = "<note><p>Из буфера.</p></note>";
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: blocks, OwnBlocks: blocks)) == ClipboardKind.DitaBlocks,
            "собственные блоки DITA распознаются только по совпадению LastCopiedText");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: blocks)) == ClipboardKind.Text,
            "чужой XML-текст не считается блоками, которые копировал Автор");
        var rows = "A\tB\r\nC\tD";
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: rows)) == ClipboardKind.Table, "TSV — таблица");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: "Обычный текст.")) == ClipboardKind.Text, "остальное — текст");
        Check(ClipboardClassifier.Kind(new ClipboardPayload()) == ClipboardKind.Empty, "пустой буфер — Empty");
    }
}
```

В `CoreTests.cs`:

```csharp
[Fact] public void ClipboardClassifierTests() => Run(CoreChecks.ClipboardClassifierTests);
```

`tests/DitaStudio.Desktop.Tests/ClipboardInsertionTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class ClipboardInsertionTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    [AvaloniaFact]
    public async Task HtmlTableAndLink_AtBeforeSlot_ReplaceTheSamePlace()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);

        Assert.True(author.PlaceInsertPointBefore(second));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: "<table><tr><td>A</td></tr></table>")));
        Assert.Equal("table", body.ElementChildren().ElementAt(1).Name);
        Assert.Equal("Второй.", body.ElementChildren().ElementAt(2).InnerText);
        Assert.Single(undo);

        Assert.True(author.PlaceInsertPointBefore(second));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: "<p><a href=\"https://example.com\">Сайт</a></p>")));
        var linkParagraph = body.ElementChildren().ElementAt(2);
        Assert.Equal("p", linkParagraph.Name);
        var xref = Assert.Single(linkParagraph.Descendants().Where(n => n.Name == "xref"));
        Assert.Equal("https://example.com", xref.GetAttribute("href"));
        Assert.Equal(2, undo.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Tsv_DitaBlocks_PlainText_AtAfterSlot_UseTheSameClassifierOrder()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();

        Assert.True(author.PlaceInsertPointAfter(first));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: "A\tB\r\nC\tD")));
        Assert.Equal("table", body.ElementChildren().ElementAt(1).Name);
        Assert.Single(undo);

        var blocks = "<note><p>Заметка.</p></note>";
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: blocks, OwnBlocks: blocks)));
        Assert.Equal("note", body.ElementChildren().ElementAt(1).Name);
        Assert.Equal(2, undo.Count);

        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().Last()));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: "Новый текст.")));
        var wrapper = body.ElementChildren().ElementAt(body.ElementChildren().Count() - 2);
        Assert.Equal("p", wrapper.Name);
        Assert.Equal("Новый текст.", wrapper.InnerText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlV_AtInsertPoint_ReadsTheSystemClipboardAndInsertsABlock()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("A\tB\r\nC\tD");
        window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        for (var i = 0; i < 40 && !body.ElementChildren().Any(n => n.Name == "table"); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal("table", body.ElementChildren().ElementAt(1).Name);
        Assert.Equal(new[] { "p", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task OtherEditorFormats_DoNotFallBackToRawText_AtInsertSlot()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        Assert.False(await author.PastePayloadAsync(new ClipboardPayload(HasImage: true, Text: "OBJ")));
        Assert.Single(body.ElementChildren());
        Assert.NotNull(author.CurrentInsertPoint); // отказ не потребляет черту
        window.Close();
    }
}
```

В `BlockEditor` отдельный тест не нужен: прежние `PasteFromWordTests` и `TablePasteTests` покрывают путь редактора, а классификатор проверяется отдельно.

- [ ] **Step 2: Красный прогон.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.ClipboardClassifierTests"`
Expected: FAIL компиляции `ClipboardPayload`/`ClipboardClassifier` не найдены.

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~ClipboardInsertionTests"`
Expected: FAIL: `PastePayloadAsync` отсутствует.

- [ ] **Step 3: Добавить классификатор в ядро и чтение одного payload в Desktop.**

`ClipboardClassifier.cs`:

```csharp
namespace DitaStudio.Core.Editing;

public sealed record ClipboardPayload(
    string? Html = null,
    byte[]? Image = null,
    string ImageExtension = ".png",
    bool HasImage = false,
    string? Text = null,
    string? OwnBlocks = null,
    string? OwnTable = null);

public enum ClipboardKind { Empty, Html, Image, DitaBlocks, Table, Text }

public static class ClipboardClassifier
{
    public static ClipboardKind Kind(ClipboardPayload payload)
    {
        if (!string.IsNullOrWhiteSpace(payload.Html) && HtmlToDita.LooksLikeHtml(payload.Html))
        {
            return ClipboardKind.Html;
        }

        if (payload.Image is { Length: > 0 } || payload.HasImage)
        {
            return ClipboardKind.Image;
        }

        if (string.IsNullOrEmpty(payload.Text))
        {
            return ClipboardKind.Empty;
        }

        if (payload.OwnBlocks == payload.Text && BlockClipboard.Parse(payload.Text) is not null)
        {
            return ClipboardKind.DitaBlocks;
        }

        if (TableClipboard.LooksTabular(payload.Text) || payload.OwnTable == payload.Text)
        {
            return ClipboardKind.Table;
        }

        return ClipboardKind.Text;
    }
}
```

В `ClipboardContent.cs` добавить:

```csharp
public static async Task<ClipboardPayload> ReadPayloadAsync(IClipboard clipboard)
{
    var html = await ReadHtmlAsync(clipboard);
    var picture = await ReadImageAsync(clipboard);
    var hasImage = picture is not null || await HasImageAsync(clipboard);
    var text = await clipboard.TryGetTextAsync();
    return new ClipboardPayload(
        Html: html,
        Image: picture?.Bytes,
        ImageExtension: picture?.Extension ?? ".png",
        HasImage: hasImage,
        Text: text,
        OwnBlocks: BlockClipboard.LastCopiedText,
        OwnTable: TableClipboard.LastCopied?.Text);
}
```

- [ ] **Step 4: Перевести BlockEditor на классификатор без изменения обработчиков форматов.**

В `BlockEditor.PastePlainTextAsync` после получения `clipboard` собрать payload:

```csharp
var payload = clipboard is not null
    ? await ClipboardContent.ReadPayloadAsync(clipboard)
    : new ClipboardPayload(
        Text: DitaStudio.Core.Editing.BlockClipboard.LastCopiedText,
        OwnBlocks: DitaStudio.Core.Editing.BlockClipboard.LastCopiedText);

switch (DitaStudio.Core.Editing.ClipboardClassifier.Kind(payload))
{
    case DitaStudio.Core.Editing.ClipboardKind.Html:
        var htmlRequest = new HtmlPasteEventArgs(payload.Html!);
        PasteHtmlRequested?.Invoke(this, htmlRequest);
        return;
    case DitaStudio.Core.Editing.ClipboardKind.Image:
        if (payload.Image is not { Length: > 0 } bytes)
        {
            return; // HasImage без читаемых байтов: текст «OBJ» вставлять нельзя
        }

        var imageRequest = new ImagePasteEventArgs(bytes, payload.ImageExtension);
        PasteImageRequested?.Invoke(this, imageRequest);
        return;
    case DitaStudio.Core.Editing.ClipboardKind.DitaBlocks:
        BlocksPasteRequested?.Invoke(this, EventArgs.Empty);
        return;
    case DitaStudio.Core.Editing.ClipboardKind.Table:
        var tableRequest = new TablePasteEventArgs(payload.Text!);
        TablePasteRequested?.Invoke(this, tableRequest);
        if (!tableRequest.Handled)
        {
            goto case DitaStudio.Core.Editing.ClipboardKind.Text;
        }

        return;
    case DitaStudio.Core.Editing.ClipboardKind.Text:
        var clean = payload.Text!.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
            .Replace(InlineContent.ChipChar.ToString(), string.Empty);
        TextArea.Selection.ReplaceSelectionWithText(clean);
        return;
    default:
        return;
}
```

Если `TablePasteRequested` вернул `Handled=false`, старый код просто не возвращался и продолжал чистку текста; `goto case` сохраняет это. `ImageRequest`/HTML раньше продолжали путь при `Handled=false` (например, для необработанной картинки затем подавлялся текст), — новый `return` сохраняет наблюдаемое поведение: необработанный формат не должен превращаться в текст. Если конкретный старый обработчик ожидал продолжение, оставьте `if (request.Handled) return;` и только затем переход к `Text`; для Image без байтов всегда `return`.

- [ ] **Step 5: Вставить payload у точной черты.**

В `AuthorView.InsertPoint.cs` заменить `PasteAtInsertPointAsync`:

```csharp
private async Task PasteAtInsertPointAsync()
{
    if (_insertPoint is not { } point)
    {
        return;
    }

    var clipboard = SystemClipboard;
    var payload = clipboard is not null
        ? await ClipboardContent.ReadPayloadAsync(clipboard)
        : new ClipboardPayload(
            Text = BlockClipboard.LastCopiedText,
            OwnBlocks = BlockClipboard.LastCopiedText);

    if (!Equals(_insertPoint, point))
    {
        return; // черта сдвинулась, пока читали системный буфер
    }

    await PastePayloadAsync(payload);
}
```

В `AuthorView.Paste.cs` добавить:

```csharp
public async Task<bool> PastePayloadAsync(ClipboardPayload payload)
{
    if (Document is null || CurrentInsertPoint is not { } point)
    {
        return false;
    }

    switch (ClipboardClassifier.Kind(payload))
    {
        case ClipboardKind.Html:
            return PasteHtmlAtInsertPoint(payload.Html!);
        case ClipboardKind.Image:
            return payload.Image is { Length: > 0 } image &&
                   PasteImage(image, payload.ImageExtension);
        case ClipboardKind.DitaBlocks:
            return PasteDitaBlocksAtInsertPoint(payload.Text!);
        case ClipboardKind.Table:
            return PasteTableAtInsertPoint(payload.Text!);
        case ClipboardKind.Text:
            return TypeAtInsertPoint(string.Join(" ",
                payload.Text!.Replace(InlineContent.ChipChar.ToString(), string.Empty)
                    .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)).Trim());
        default:
            return false;
    }
}
```

`PasteHtmlAtInsertPoint(string html)` получает блоки так же, как `PasteHtml`: `HtmlToDita.Convert(html, SaveImageSource, new HtmlToDitaOptions(FlattenLists: true))`; проверяет пустой результат, вызывает `BlockClipboard.MakeIdsUnique(Document!, blocks)` и `Surface.InsertBlocks(blocks)` (новый метод Task 2 уже читает `CurrentInsertPoint`), затем `SelectSpan` и сообщение `Author_BlocksPasted0`. `PasteDitaBlocksAtInsertPoint` использует `BlockClipboard.Parse(text)`, `MakeIdsUnique`, `Surface.InsertBlocks(blocks)`. `PasteTableAtInsertPoint`: `Surface.PasteAsTable(text)` (в `AuthorSurfaceBase.Cells.cs` `PasteAsTable` должен вызывать `InsertionPlanner.PlaceBlocks(CurrentNode,new[]{table}, CurrentInsertPoint)` и `Surface.InsertBlocks`/`InsertBlocks` через точный слот, а не старый `BlockClipboard.FindInsertion`). `TypeAtInsertPoint` уже создаёт допустимый блок и очищает черту. `PasteImage` берёт `Document.FilePath` и `ImagePaths` в Task 6; до неё тест с data-URI картинки может писать старым способом — Task 6 заменит его.

Конкретные обработчики для этого switch:

```csharp
private bool PasteHtmlAtInsertPoint(string html)
{
    var blocks = HtmlToDita.Convert(html, SaveImageSource, new HtmlToDitaOptions(FlattenLists: true));
    if (blocks.Count == 0)
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
        return false;
    }

    var place = InsertionPlanner.PlaceBlocks(CurrentNode!, blocks, CurrentInsertPoint);
    if (place is null)
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
        return false;
    }

    BlockClipboard.MakeIdsUnique(Document!, blocks);
    ClearOutline();
    if (!Surface.InsertBlocks(blocks))
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
        return false;
    }

    var childIndex = EditCommands.ChildIndexForElementIndex(place.Value.Parent, place.Value.ElementIndex);
    SelectSpan(new BlockSpan(place.Value.Parent, childIndex, childIndex + blocks.Count - 1), focus: true);
    StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count));
    return true;
}

private bool PasteDitaBlocksAtInsertPoint(string text)
{
    if (BlockClipboard.Parse(text) is not { } blocks)
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
        return false;
    }

    var place = InsertionPlanner.PlaceBlocks(CurrentNode!, blocks, CurrentInsertPoint);
    if (place is null)
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
        return false;
    }

    var renamed = BlockClipboard.MakeIdsUnique(Document!, blocks);
    ClearOutline();
    if (!Surface.InsertBlocks(blocks))
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
        return false;
    }

    var childIndex = EditCommands.ChildIndexForElementIndex(place.Value.Parent, place.Value.ElementIndex);
    SelectSpan(new BlockSpan(place.Value.Parent, childIndex, childIndex + blocks.Count - 1), focus: true);
    StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count) +
        (renamed > 0 ? Loc.T("Author_DuplicateIdsReplaced0", renamed) : "."));
    return true;
}

private bool PasteTableAtInsertPoint(string text)
{
    if (!Surface.PasteAsTable(text))
    {
        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
        return false;
    }

    return true;
}
```

`TypeAtInsertPoint` уже создаёт допустимый блок и очищает черту. `PasteImage` берёт `Document.FilePath` и `ImagePaths` в Task 6; до неё тест с data-URI картинки может писать старым способом — Task 6 заменит его.

Для `PasteAsTable` заменить:

```csharp
if (BlockClipboard.FindInsertion(CurrentNode, new[] { table }) is not { } place)
{
    return false;
}

TableClipboard.Paste(table, 0, 0, rows);
return InsertBlocks(place.Parent, place.Index, new[] { table });
```

на:

```csharp
TableClipboard.Paste(table, 0, 0, rows);
return InsertBlocks(new[] { table }); // AuthorSurfaceBase.InsertBlocks(IReadOnlyList<DitaNode>) из Task 2
```

- [ ] **Step 6: Прогнать классификатор, вставку у черты и регрессию редактора.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.ClipboardClassifierTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.TableClipboardTests"`
Expected: PASS.

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~ClipboardInsertionTests|FullyQualifiedName~PasteFromWordTests|FullyQualifiedName~TablePasteTests"`
Expected: PASS. Существующий `PasteFromWordTests.PasteImage_...` обновите в Task 6: документу нужен `FilePath` в корне проекта, иначе новая политика намеренно откажет в записи.

- [ ] **Step 7: Закоммитить единый разбор буфера.**

```pwsh
git add src/DitaStudio.Core/Editing/ClipboardClassifier.cs src/DitaStudio.Desktop/Authoring/ClipboardContent.cs src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.InsertPoint.cs src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs tests/DitaStudio.Tests/ClipboardClassifierChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/ClipboardInsertionTests.cs
git commit -m "feat: classify clipboard once and paste at the exact insert slot"
```

---

### Task 5: Ядро политики путей изображений и пересчёт `href` при `conref`

**Files:**
- Create: `src/DitaStudio.Core/Project/ImagePaths.cs`
- Modify: `src/DitaStudio.Core/Project/RefResolver.cs` (`ExpandConrefs`/`ExpandIn` + `ResolveConrefTarget`)
- Test: `tests/DitaStudio.Tests/ImagePathChecks.cs`
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (`ImagePathsTests`)

**Interfaces:**
- Consumes: `RefResolver.MakeRelative/ResolvePath/IsExternal`, `AtomicFile.Write`, `DitaProject.TryGetDocument/RootPath`, `XmlSerializer`.
- Produces:
```csharp
namespace DitaStudio.Core.Project;

public static class ImagePaths
{
    public const string FolderName = "Рисунки";
    public static string? SaveClipboardImage(string projectRoot, string? documentPath, byte[] bytes, string extension);
    public static string? Resolve(string? documentPath, string? projectRoot, string href);
    public static string Rebase(string href, string fromDocumentPath, string toDocumentPath, string projectRoot);
}
```

- [ ] **Step 1: Написать проверки путей и `conref`.**

`tests/DitaStudio.Tests/ImagePathChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void ImagePathsTests()
    {
        Section("Пути изображений: запись, чтение старого пути и conref");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioImagePaths", Guid.NewGuid().ToString("N"));
        var concepts = Path.Combine(root, "concepts");
        var reuse = Path.Combine(root, "reuse");
        Directory.CreateDirectory(concepts);
        Directory.CreateDirectory(reuse);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var doc = Path.Combine(concepts, "topic.dita");
        File.WriteAllText(doc, "<concept id=\"t\"><title>T</title><conbody/></concept>");

        try
        {
            var href = ImagePaths.SaveClipboardImage(root, doc, png, ".png");
            Check(href is not null && href.StartsWith("../Рисунки/risunok-") && href.EndsWith(".png"),
                "новый файл в корне/Рисунки получает href относительно документа: " + href);
            var full = ImagePaths.Resolve(doc, root, href!);
            Check(full is not null && File.Exists(full) && File.ReadAllBytes(full).SequenceEqual(png),
                "записанный файл находится по полученному href");

            Check(ImagePaths.SaveClipboardImage(root, null, png, ".png") is null,
                "без FilePath документа картинка не записывается и не даёт неразрешимую ссылку");

            var old = Path.Combine(root, "old.png");
            File.WriteAllBytes(old, png);
            var compactDoc = Path.Combine(concepts, "old-topic.dita");
            File.WriteAllText(compactDoc, "<concept id=\"o\"><title>O</title><conbody/></concept>");
            Check(ImagePaths.Resolve(compactDoc, root, "old.png") == old,
                "старый путь от корня проекта находится, если от документа файла нет");
            Check(ImagePaths.Resolve(compactDoc, root, "нет-такого.png") is { } missing && !File.Exists(missing),
                "без файла и без fallback возвращается штатный отсутствующий путь, а не null");
            Check(ImagePaths.Resolve(compactDoc, root, "https://example.com/a.png") is null &&
                  ImagePaths.Resolve(compactDoc, root, "data:image/png;base64,AAAA") is null,
                "URL и data: не подменяются путём проекта");

            var outside = Path.Combine(Directory.GetParent(root)!.FullName, "outside-" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(outside, png);
            try
            {
                var escapeDoc = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "a")).FullName, "b.dita");
                var escaped = ImagePaths.Resolve(escapeDoc, root, "../" + Path.GetFileName(outside));
                Check(escaped is null || !Path.GetFullPath(escaped).Equals(Path.GetFullPath(outside), StringComparison.OrdinalIgnoreCase),
                    "fallback не выходит за корень проекта к чужому файлу");
            }
            finally
            {
                File.Delete(outside);
            }

            var source = Path.Combine(reuse, "source.dita");
            File.WriteAllText(source, "<concept id=\"s\"><title>S</title><conbody/></concept>");
            var deepDir = Directory.CreateDirectory(Path.Combine(concepts, "deep")).FullName;
            var deepDoc = Path.Combine(deepDir, "topic.dita");
            File.WriteAllText(deepDoc, "<concept id=\"d\"><title>D</title><conbody/></concept>");
            var toTarget = ImagePaths.Rebase("../Рисунки/a.png", source, deepDoc, root);
            Check(toTarget == "../../Рисунки/a.png",
                "Rebase пересчитывает путь из reuse/source.dita в concepts/deep/topic.dita: " + toTarget);

            File.WriteAllBytes(Path.Combine(root, ImagePaths.FolderName, "from-source.png"), png);
            File.WriteAllText(source,
                "<concept id=\"s\"><title>S</title><conbody><p><image id=\"image\" href=\"../Рисунки/from-source.png\"/></p></conbody></concept>");
            File.WriteAllText(deepDoc,
                "<concept id=\"d\"><title>D</title><conbody><p><image conref=\"../../reuse/source.dita#s/image\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "guide.ditamap"),
                "<map><title>K</title><topicref href=\"concepts/deep/topic.dita\"/><topicref href=\"reuse/source.dita\"/></map>");

            var project = new DitaProject(root);
            project.Scan();
            var document = project.GetDocument(deepDoc);
            var expanded = RefResolver.ExpandConrefs(project, document);
            var image = expanded.Root.Descendants().First(n => n.Name == "image");
            Check(image.GetAttribute("href") == "../../Рисунки/from-source.png",
                "href картинки из conref пересчитан относительно документа-получателя: " + image.GetAttribute("href"));
            Check(document.Root.Descendants().First(n => n.Name == "image").GetAttribute("href") is null,
                "исходный документ и его узлы не изменены");
            var again = RefResolver.ExpandConrefs(project, expanded);
            Check(again.Root.Descendants().First(n => n.Name == "image").GetAttribute("href") == image.GetAttribute("href"),
                "повторное раскрытие уже раскрытого документа не пересчитывает путь дважды");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
```

`Check` и `DitaProject` доступны через `using` в `CoreChecks.cs`; добавьте в `CoreTests.cs`:

```csharp
[Fact] public void ImagePathsTests() => Run(CoreChecks.ImagePathsTests);
```

- [ ] **Step 2: Убедиться в FAIL.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.ImagePathsTests"`
Expected: FAIL компиляции: `ImagePaths` не найден.

- [ ] **Step 3: Реализовать `ImagePaths`.**

`ImagePaths.cs`:

```csharp
using System.Globalization;
using DitaStudio.Core.IO;

namespace DitaStudio.Core.Project;

public static class ImagePaths
{
    public const string FolderName = "Рисунки";

    public static string? SaveClipboardImage(string projectRoot, string? documentPath, byte[] bytes, string extension)
    {
        if (string.IsNullOrWhiteSpace(projectRoot) || string.IsNullOrWhiteSpace(documentPath) || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var folder = Path.Combine(projectRoot, FolderName);
            Directory.CreateDirectory(folder);
            var ext = string.IsNullOrWhiteSpace(extension) ? ".png" : extension;
            if (!ext.StartsWith('.'))
            {
                ext = "." + ext;
            }

            ext = ext.ToLowerInvariant();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var name = "risunok-" + stamp + ext;
            for (var attempt = 1; File.Exists(Path.Combine(folder, name)); attempt++)
            {
                name = "risunok-" + stamp + "-" + attempt.ToString(CultureInfo.InvariantCulture) + ext;
            }

            var full = Path.Combine(folder, name);
            AtomicFile.Write(full, stream => stream.Write(bytes, 0, bytes.Length));
            return RefResolver.MakeRelative(documentPath, full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Сначала штатный путь от документа; затем — старый путь от корня проекта, только если файл там есть.</summary>
    public static string? Resolve(string? documentPath, string? projectRoot, string href)
    {
        if (string.IsNullOrWhiteSpace(href) || RefResolver.IsExternal(href) ||
            href.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Path.IsPathRooted(href))
        {
            return File.Exists(href) ? Path.GetFullPath(href) : null;
        }

        if (UiPathRoot(href))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return null;
        }

        var normal = RefResolver.ResolvePath(documentPath, href);
        if (normal is not null && File.Exists(normal))
        {
            return normal;
        }

        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            var file = href.Split('#')[0];
            try
            {
                var fromRoot = Path.GetFullPath(Path.Combine(projectRoot, Uri.UnescapeDataString(file)));
                if (Inside(projectRoot, fromRoot) && File.Exists(fromRoot))
                {
                    return fromRoot;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Некорректный относительный путь — остаётся штатный путь от документа.
            }
        }

        return normal;
    }

    public static string Rebase(string href, string fromDocumentPath, string toDocumentPath, string projectRoot)
    {
        if (string.IsNullOrWhiteSpace(href) || RefResolver.IsExternal(href) ||
            href.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(href))
        {
            return href;
        }

        var source = Resolve(fromDocumentPath, projectRoot, href);
        return source is null ? href : RefResolver.MakeRelative(toDocumentPath, source);
    }

    private static bool UiPathRoot(string href)
    {
        // file:///… и прочие абсолютные URI не участвуют в fallback.
        return Uri.TryCreate(href, UriKind.Absolute, out var uri) && !uri.IsFile;
    }

    private static bool Inside(string root, string path)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }
}
```

`UiPathRoot` намеренно возвращает `true` для `http`, `mailto`, `data`, но `RefResolver.IsExternal`/явная проверка уже отсекли их; `file://` — `IsFile`, для него можно вернуть `null` до основного пути. Если `Uri.TryCreate` на Windows принимает `C:/x` как absolute non-file? Проверка `Path.IsPathRooted` идёт раньше. Для `file://` добавьте ранний `return null` в `Resolve`, `Path.IsPathRooted("file:///…")` на Windows истинно и вернёт только существующий local path, как раньше; это не fallback.

- [ ] **Step 4: Пересчитывать картинки при `ExpandConrefs` без двойного пересчёта.**

В `RefResolver.cs` ввести `ResolveConrefTarget(project, sourceDoc, node, out DitaDocument? targetDoc)` (возвращает узел; для `conref` берёт `project.TryGetDocument(reference.Path)`, для `conkeyref` — `keyDef.ResolvedPath`; для локального `#` — `sourceDoc`). `ResolveConref` оставить тонкой обёрткой над ним.

`ExpandIn` получает документ-получатель:

```csharp
private static void ExpandIn(DitaProject project, DitaDocument sourceDoc, DitaNode node,
    DitaDocument recipient, int depth)
{
    // ... обход child ...
    if (child.HasAttribute("conref") || child.HasAttribute("conkeyref"))
    {
        var target = ResolveConrefTarget(project, sourceDoc, child, out var targetDoc);
        if (target is not null && targetDoc?.FilePath is { } from)
        {
            var replacement = target.CloneDeep();
            replacement.RemoveAttribute("id");
            // ... локальные атрибуты, как раньше ...
            RebaseImages(replacement, from, recipient.FilePath, project.RootPath);
            child.ReplaceWith(replacement);
            ExpandIn(project, targetDoc, replacement, recipient, depth + 1);
            continue;
        }
    }

    ExpandIn(project, sourceDoc, child, recipient, depth);
}

private static void RebaseImages(DitaNode replacement, string from, string? to, string root)
{
    if (to is null || Path.GetFullPath(from).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    foreach (var image in replacement.DescendantsAndSelf().Where(n => n.Name == "image"))
    {
        if (image.GetAttribute("href") is { Length: > 0 } href)
        {
            image.SetAttribute("href", ImagePaths.Rebase(href, from, to, root));
        }
    }
}
```

В верхнем вызове `ExpandConrefs` передать `recipient: clone`. Важно: `RebaseImages` вызывается **до** рекурсивного `ExpandIn` — картинки вложенного `conref` появятся уже после и будут пересчитаны один раз от своего `targetDoc`. Вложенный вызов получает `sourceDoc = targetDoc`, чтобы относительные ссылки внутри него считались от документа-источника. Не менять `conref` исходного `document` (работаем только с `clone`).

- [ ] **Step 5: Прогнать проверки и убедиться в PASS.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.ImagePathsTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.RefResolverTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.RefactorTests"`
Expected: PASS; существующий `ExpandConrefs` сохраняет подстановку, id и локальные атрибуты.

- [ ] **Step 6: Закоммитить ядро путей.**

```pwsh
git add src/DitaStudio.Core/Project/ImagePaths.cs src/DitaStudio.Core/Project/RefResolver.cs tests/DitaStudio.Tests/ImagePathChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "fix: resolve image paths from document and rebase them on conref"
```

---

### Task 6: Подключить общий резолвер к «Автору», HTML, DOCX и проверке

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs` (`SaveImageBytes`, сообщение, `SaveImageSource`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.SpecialBlocks.cs` (`TryLoadImage`)
- Modify: `src/DitaStudio.Core/Publishing/HtmlRenderer.Constructs.cs` (`RenderImage`)
- Modify: `src/DitaStudio.Docx/DocxRenderer.Inline.cs` (`RenderImage`)
- Modify: `src/DitaStudio.Core/Project/RefResolver.cs` (`CheckHref` для `image/@href`)
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`, `Strings.ru.resx` (понятное сообщение о сохранении документа)
- Test: `tests/DitaStudio.Tests/ImageConsumersChecks.cs`
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (`ImageConsumersTests`)
- Test: `tests/DitaStudio.Desktop.Tests/AuthorImagePathTests.cs`
- Test: `tests/DitaStudio.Desktop.Tests/PasteFromWordTests.cs` (дать документу `FilePath`, чтобы проверять успешную вставку)

**Interfaces:**
- Consumes: `ImagePaths.SaveClipboardImage/Resolve`, `AuthorView.Document.FilePath`, `DitaProject.RootPath`, `_document.FilePath` в рендерерах.
- Produces: один способ найти картинку во всех потребителях; `Author_ImageFolderIsNotAvailable` теперь сообщает о необходимости сохранить документ.

- [ ] **Step 1: Написать проверки потребителей путей.**

`tests/DitaStudio.Tests/ImageConsumersChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void ImageConsumersTests()
    {
        Section("Единый резолвер картинок в HTML, DOCX и проверке");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioImageConsumers", Guid.NewGuid().ToString("N"));
        var concepts = Path.Combine(root, "concepts");
        var pictures = Path.Combine(root, "Рисунки");
        Directory.CreateDirectory(concepts);
        Directory.CreateDirectory(pictures);
        try
        {
            File.WriteAllBytes(Path.Combine(pictures, "pic.png"), BuildMinimalPng(20, 10));
            var docPath = Path.Combine(concepts, "topic.dita");
            File.WriteAllText(docPath,
                "<concept id=\"t\"><title>T</title><conbody><p><image href=\"Рисунки/pic.png\" alt=\"Схема\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "guide.ditamap"), "<map><title>K</title><topicref href=\"concepts/topic.dita\"/></map>");
            var project = new DitaProject(root);
            project.Scan();
            var document = project.GetDocument(docPath);

            var html = new HtmlRenderer(project, new RenderOptions
            {
                MarkMissingImages = true,
                ImageSource = absolute => absolute.Replace('\\', '/')
            }).RenderTopic(document, document.Root);
            Check(!html.Contains("Картинка не найдена") && html.Contains("pic.png"),
                "HTML находит старую ссылку от корня проекта и не рисует «Картинка не найдена»");

            var issues = RefResolver.ValidateReferences(project, document);
            Check(!issues.Any(i => i.Message.Contains("pic.png", StringComparison.OrdinalIgnoreCase)),
                "проверка ссылок не считает старую root-относительную картинку отсутствующей: " +
                string.Join("; ", issues.Select(i => i.Message)));

            var outFile = Path.Combine(root, "out.docx");
            var result = new DocxPublisher(project).Publish(Path.Combine(root, "guide.ditamap"),
                new PublishOptions { Language = "ru" }, outFile);
            Check(result.Warnings.Count == 0, "DOCX публикует старую картинку без предупреждения: " + string.Join("; ", result.Warnings));
            using (var word = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(outFile, false))
            {
                var drawings = word.MainDocumentPart!.Document.Body!
                    .Descendants<DocumentFormat.OpenXml.Drawing.Wordprocessing.Inline>().ToList();
                Check(drawings.Count == 1, "картинка встроена в DOCX через общий резолвер");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
```

`BuildMinimalPng` — существующий приватный helper `DocxChecks.cs` в том же partial-классе. В `CoreTests.cs`:

```csharp
[Fact] public void ImageConsumersTests() => Run(CoreChecks.ImageConsumersTests);
```

`tests/DitaStudio.Desktop.Tests/AuthorImagePathTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class AuthorImagePathTests : IDisposable
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioAuthorImages", Guid.NewGuid().ToString("N"));
    private readonly string _doc;
    private readonly string _concepts;

    public AuthorImagePathTests()
    {
        _concepts = Directory.CreateDirectory(Path.Combine(_root, "concepts")).FullName;
        _doc = Path.Combine(_concepts, "topic.dita");
        File.WriteAllText(_doc, "<concept id=\"t\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        Directory.CreateDirectory(Path.Combine(_root, "Рисунки"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [AvaloniaFact]
    public async Task PasteImage_IntoNestedTopic_WritesRootImages_RelativeToDocument()
    {
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));

        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Image: Png, HasImage: true)));
        var img = document.Root.Descendants().First(n => n.Name == "image");
        var href = img.GetAttribute("href")!;
        Assert.StartsWith("../Рисунки/", href);
        Assert.True(File.Exists(ImagePaths.Resolve(_doc, _root, href)), href);
        var html = new DitaStudio.Core.Publishing.HtmlRenderer(new DitaProject(_root),
            new DitaStudio.Core.Publishing.RenderOptions { MarkMissingImages = true }).RenderTopic(document, document.Root);
        Assert.DoesNotContain("Картинка не найдена", html);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HtmlImage_AtInsertPoint_UsesTheSameDocumentRelativePath()
    {
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().First()));
        var data = Convert.ToBase64String(Png);
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: $"<p><img src=\"data:image/png;base64,{data}\" alt=\"Схема\"></p>")));
        var image = document.Root.Descendants().First(n => n.Name == "image");
        var href = image.GetAttribute("href")!;
        Assert.StartsWith("../Рисунки/", href);
        Assert.True(File.Exists(ImagePaths.Resolve(_doc, _root, href)), href);
        window.Close();
    }

    [AvaloniaFact]
    public void OldRootRelativeImage_IsStillShownInAuthor()
    {
        Directory.CreateDirectory(_concepts);
        File.WriteAllBytes(Path.Combine(_root, "Рисунки", "old.png"), Png);
        File.WriteAllText(_doc, "<concept id=\"t\"><title>Т</title><conbody><p>До <image href=\"Рисунки/old.png\"/> после.</p></conbody></concept>");
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task PasteImage_WithoutSavedDocument_DoesNotWriteAndExplainsIt()
    {
        var document = DitaDocument.Parse("<concept id=\"t\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var author = new AuthorView { Project = new DitaProject(_root) };
        var messages = new List<string>();
        author.StatusRequested += (_, text) => messages.Add(text);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.PlaceInsertPointAfter(document.Root.Descendants().First(n => n.Name == "p")));
        Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Image: Png, HasImage: true)));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "Рисунки")));
        Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "image");
        Assert.Contains(messages, m => m.Contains("сохраните документ", StringComparison.OrdinalIgnoreCase));
        window.Close();
    }
}
```

В `PasteFromWordTests.Show` после `var document = DitaDocument.Parse(xml)` установить `document.FilePath = Path.Combine(projectRoot, "topic.dita");` (файл уже создан в конструкторе) — это отражает реальный документ и делает старую проверку совместимой с новой политикой. `PasteImage` для документа без пути теперь возвращает `false` и пишет сообщение.

- [ ] **Step 2: Красный прогон.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.ImageConsumersTests"`
Expected: FAIL: HTML/проверка/DOCX не находят `concepts/Рисунки/pic.png`.

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~AuthorImagePathTests"`
Expected: FAIL: `PastePayloadAsync` пишет старый href и/или картинка не отображается.

- [ ] **Step 3: Заставить «Автора» писать и читать через `ImagePaths`.**

В `AuthorView.Paste.cs` добавить `using DitaStudio.Core.Project;` и заменить `SaveImageBytes` на вызов:

```csharp
private string? SaveImageBytes(byte[] bytes, string extension) =>
    Project is null ? null : ImagePaths.SaveClipboardImage(Project.RootPath, Document?.FilePath, bytes, extension);
```

В `PasteImage` при `null` выдавать сообщение `Author_ImageFolderIsNotAvailable`. Заменить текст ключа в обоих `.resx`: русский — `Сначала сохраните документ: без пути к нему картинку нельзя записать в «Рисунки».`, английский — `Save the document first: without its path the picture cannot be written to the Images folder.`. Публикация картинок из HTML (`SaveImageSource`) уже использует `SaveImageBytes`; не дублировать вычисление пути.

В `AuthorView.SpecialBlocks.TryLoadImage`:

```csharp
var path = ImagePaths.Resolve(Document?.FilePath, Project?.RootPath, href!);
if (path is null || !File.Exists(path))
{
    return null;
}
```

Добавьте `using DitaStudio.Core.Project;` уже есть в файле; `Project` объявлен в `AuthorView` (иначе использовать `Document.FilePath` и `Project?.RootPath`, как в `Paste.cs`).

- [ ] **Step 4: Один резолвер в публикации и проверке.**

В `HtmlRenderer.Constructs.RenderImage` заменить `RefResolver.ResolvePath(_document.FilePath, href!)` на:

```csharp
var abs = ImagePaths.Resolve(_document.FilePath, _project.RootPath, href!);
```

В `DocxRenderer.Inline.RenderImage` — на:

```csharp
var absolute = ImagePaths.Resolve(_document.FilePath, _project.RootPath, href!);
```

В `RefResolver.CheckHref` до общего `Parse` добавить:

```csharp
if (node.Name == "image" && attribute == "href")
{
    var resolved = ImagePaths.Resolve(document.FilePath, project.RootPath, href!);
    if (resolved is null || !File.Exists(resolved))
    {
        issues.Add(new ValidationIssue(
            IssueSeverity.Error,
            Loc.T("Core_TheFileForTheReference0", attribute, href, resolved ?? href),
            node,
            baseFile));
    }

    return;
}
```

`DocxLayout.ResolveImage(projectRoot, relative)` оставить как есть: это путь ресурса **от корня проекта** для титула/колонтитулов, а не `image/@href` документа. Не заменять его на `ImagePaths.Resolve`, иначе сломаются настройки макета.

- [ ] **Step 5: Прогнать интеграционные и все затронутые проверки.**

Run: `dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj --filter "FullyQualifiedName=DitaStudio.Tests.CoreTests.ImageConsumersTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.ImagePathsTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.DocxTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.DocxRendererMiscTests|FullyQualifiedName=DitaStudio.Tests.CoreTests.HtmlRendererMiscTests"`
Expected: PASS.

Run: `dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj --filter "FullyQualifiedName~AuthorImagePathTests|FullyQualifiedName~PasteFromWordTests|FullyQualifiedName~ImagePlacementTests"`
Expected: PASS.

- [ ] **Step 6: Закоммитить подключение резолвера.**

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs src/DitaStudio.Desktop/Authoring/AuthorView.SpecialBlocks.cs src/DitaStudio.Core/Publishing/HtmlRenderer.Constructs.cs src/DitaStudio.Docx/DocxRenderer.Inline.cs src/DitaStudio.Core/Project/RefResolver.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Tests/ImageConsumersChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/AuthorImagePathTests.cs tests/DitaStudio.Desktop.Tests/PasteFromWordTests.cs
git commit -m "fix: use one document-relative image resolver in author, HTML, DOCX and validation"
```

---

### Task 7: Документация и финальные ворота

**Files:**
- Modify: `USAGE.md`
- Modify: `README.md`
- Modify: `samples/DitaStudioGuide/tasks/edit-content.dita`
- Modify: `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`
- Modify: `samples/DitaStudioBeginnerGuide/tasks/lesson-concept.dita`
- Modify: `samples/DitaStudioBeginnerGuide/troubleshooting/cannot-insert.dita`

**Interfaces:**
- Consumes: поведение Task 2–6.
- Produces: пользовательское описание точной черты, Ctrl+V, выхода абзаца из списка и относительных путей картинок; пересобранные проверки руководств.

- [ ] **Step 1: Обновить `USAGE.md` в трёх местах.**

В разделе «Режим „Автор“» в пункте про Enter дополнить описание:

> `Enter` в абзаце внутри пункта списка (`li > p`) продолжает список: создаёт следующий `li` того же уровня, переносит туда хвост абзаца и вставляет его после всего текущего пункта с вложенными списками. Чтобы получить второй `p` внутри того же `li`, выберите абзац в явном меню после блока.

В пункте про черту заменить перечисление возможностей на:

> У черты `Ctrl+V` разбирает буфер так же, как редактор: HTML-таблица, ссылка и картинка становятся `table`/`xref`/`image`, TSV — таблицей, а скопированные в «Авторе» DITA-блоки — блоками DITA. «Таблица», «Ссылка», «Внешняя ссылка», «Ключ», «Изображение», «Рисунок» и «Абзац» ставят объект точно перед/после отмеченного блока. Если сразу там нельзя, место ищется выше по предкам (таблица после пункта списка — после всего списка), а если места нет — сообщение и документ не меняется. После вставки черта снимается.

В разделе «Вставка из Word и картинок из буфера» после строки про «Рисунки» добавить:

> `href` записывается относительно текущего документа (например, `../Рисунки/risunok-….png` для топика в `concepts`). Пока документ не сохранён и его путь неизвестен, картинка не записывается: редактор просит сохранить документ. Старые файлы, чьи ссылки считались от корня проекта, по-прежнему находятся: если от документа файла нет, проверяется такой путь в корне проекта.

- [ ] **Step 2: Обновить `README.md` в абзаце «Вставка из Word».**

После предложения о вставке в текущий абзац добавить текст:

> В точке между блоками Ctrl+V и все команды вставки используют именно отмеченный слот: HTML-таблица остаётся таблицей, TSV — таблицей, ссылка и картинка — `xref`/`image`, а DITA-блоки встают и перед блоком. Абзац, явно вставленный из пункта списка, выходит после всего списка; Enter в `li > p` создаёт следующий пункт того же уровня. Новые картинки сохраняются в «Рисунки» в корне проекта, а ссылка на них считается от документа.

- [ ] **Step 3: Обновить руководства DITA.**

В `samples/DitaStudioGuide/tasks/edit-content.dita` в шаге про вставку из Word после абзаца про `<filepath>Рисунки</filepath>` добавить:

```xml
<p>Новая картинка сохраняется в папку <filepath>Рисунки</filepath> в корне проекта, а
<parmname>href</parmname> записывается относительно файла топика (например,
<codeph>../Рисунки/risunok-20261221-120000.png</codeph>). Если топик ещё не сохранён,
редактор просит сначала сохранить его. Старые ссылки от корня проекта продолжают
открываться: файл ищется сначала от топика, затем в корне проекта.</p>
<p>В списке <shortcut>Enter</shortcut> в абзаце <codeph>li &gt; p</codeph> создаёт следующий
<codeph>li</codeph> и переносит хвост туда; второй абзац в том же пункте можно получить только
явным выбором «Абзац» в меню вставки. Обычная команда «Абзац» после пункта ставит абзац после
всего списка.</p>
```

В `samples/DitaStudioGuide/tasks/insert-elements.dita` в шаге про изображение добавить после фразы про относительный `href`:

```xml
<p>Для вложенного топика путь начинается с <codeph>../</codeph>: от корня проекта картинка
лежит в <filepath>Рисунки</filepath>, а <parmname>href</parmname> считается от каталога самого
топика. Без сохранённого пути документа вставка из буфера не создаёт неразрешимую ссылку.</p>
```

В `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita` заменить последнее предложение про картинку на:

> Картинка без нумерации встаёт в строку у курсора или отдельным абзацем после него; в папке «Рисунки» она сохраняется один раз, а путь к ней в топике записывается относительно этого топика. Без сохранённого документа редактор попросит сначала сохранить его.

В `samples/DitaStudioBeginnerGuide/tasks/lesson-concept.dita` заменить строку про конец списка на:

> Чтобы закончить список, в конце последнего пункта нажмите `Enter` и выберите «Абзац» «после списка»; если абзац уже внутри пункта (`li > p`), обычный `Enter` создаст следующий пункт того же уровня, а не второй абзац в том же пункте.

В `samples/DitaStudioBeginnerGuide/troubleshooting/cannot-insert.dita` в причине заменить пример на:

> Например, абзац нельзя вставить между пунктами списка обычной командой — он встанет после всего списка; таблица не вставляется внутрь команды шага. Если нужен именно второй абзац внутри пункта, выберите «Абзац» в явном меню после блока.

После правок DITA запустить `SampleProjectsTests`; он проверяет отсутствие ошибок/предупреждений валидации и сборку руководств.

- [ ] **Step 4: Обязательные общие ворота перед коммитом.**

Run:
```pwsh
dotnet build DitaStudio.sln -c Debug
dotnet test tests\DitaStudio.Tests\DitaStudio.Tests.csproj
dotnet test tests\DitaStudio.Desktop.Tests\DitaStudio.Desktop.Tests.csproj
```
Expected: сборка без ошибок; все тесты зелёные. Если упал `SampleProjectsTests` или снимок/руководство, исправить текст/пересобрать предусмотренными тестовыми флагами, а не ослаблять проверки. Ручной сценарий на копии `samples/GuideSample`: вложенный топик (`concepts/...`), поставить черту перед/после абзаца и списка, вставить таблицу, ссылку, ключ, картинку из буфера, TSV и скопированные блоки; проверить «Автор», HTML-предпросмотр, DOCX и проверку ссылок; Enter в `li > p` и «Вставка → Абзац» из того же пункта. Ожидается один шаг отмены на вставку, отсутствие «Картинка не найдена» и валидный XML.

- [ ] **Step 5: Закоммитить документацию.**

```pwsh
git add USAGE.md README.md samples/DitaStudioGuide/tasks/edit-content.dita samples/DitaStudioGuide/tasks/insert-elements.dita samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita samples/DitaStudioBeginnerGuide/tasks/lesson-concept.dita samples/DitaStudioBeginnerGuide/troubleshooting/cannot-insert.dita
git commit -m "docs: describe exact insertion, list continuation and image paths"
```
