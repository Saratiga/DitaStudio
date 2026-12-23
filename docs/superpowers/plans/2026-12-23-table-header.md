# Шапка таблицы в «Авторе» — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Команда «Шапка таблицы» по правому щелчку на полной строке тела CALS-таблицы или `simpletable` переносит эту строку в шапку, сохраняет прежнюю шапку в начале тела, а отказ не оставляет XML, Undo, dirty-флага или выделения в изменённом состоянии.

**Architecture:** Новая чистая операция `TableHeaderOperations` в Core принимает **конкретную** `ITableCellGrid` и диапазон. `Plan` проверяет выбор, строит результат на XML-копии документа и принимает его только после проверки всех моделей `DitaValidator`; `Apply` переносит те же узлы без повторного разбора и без копирования текста. «Автор» хранит именно ту сетку, по которой построено выделение, чтобы не спутать соседние `tgroup`; Presentation делает предпроверку до `BeforeStructuralEdit`, а Desktop добавляет пункт меню и восстанавливает выделение новой шапки. HTML/DOCX и их стили не меняются: они уже понимают `thead` и `sthead`.

**Tech Stack:** .NET 8, C#, Avalonia 11.3, xUnit, Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md`, раздел «1. „Шапка таблицы“».

## Global Constraints

- Работают только обычные `table` CALS и `simpletable`. Не добавлять команду для `properties`, `choicetable`, не делать удаление шапки, многострочную шапку из нескольких выбранных строк и не использовать `@rowheader`.
- Выделение допустимо только если это все ячейки ровно одной строки тела одной таблицы. Часть строки, несколько строк, столбец, прямоугольник, строка шапки и строка, затронутая `morerows` сверху или снизу, отклоняются. Горизонтальные объединения внутри одной строки сохраняются и допустимы.
- Для CALS менять только `tgroup` выбранной строки; соседние `tgroup`, вложенные CALS/simpletable и остальные строки вне своего `tgroup` не трогать.
- Прежний `thead`/`sthead`, его атрибуты и `id` сохраняются переиспользованием контейнера. Прежние строки/ячейки шапки переносятся в начало тела в прежнем порядке. После операции остаётся непустое тело, а `thead` содержит только выбранную строку.
- Узлы, их атрибуты, порядок ячеек, текст, фразовое оформление, вложенные элементы и идентификаторы сохраняются переносом, а не пересборкой. Дублирующихся `id` не возникать.
- Сначала `Plan` на копии документа; `BeforeStructuralEdit` вызывается только для успешного плана. Успех — ровно один шаг Undo с описанием «Шапка таблицы», после переноса выделена вся новая строка шапки. Отказ не меняет XML, `IsDirty`, `UndoStack` и выделение.
- Проверки ядра пишутся через `Check(...)` в `CoreChecks`; UI — через Avalonia headless. Никаких новых renderer-правил для HTML/DOCX не требуется: тесты доказывают использование существующего вывода `thead`/`sthead` → `th`/`w:tblHeader`.

---

### Task 1: CALS-строка становится единственной строкой `thead`

**Files:**
- Create: `src/DitaStudio.Core/Editing/TableHeaderOperations.cs`
- Create: `tests/DitaStudio.Tests/TableHeaderChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` — `[Fact] public void TableHeaderTests() => Run(CoreChecks.TableHeaderTests);`
- Test: `tests/DitaStudio.Tests/TableHeaderChecks.cs`

**Interfaces:**
- Consumes: `ITableCellGrid`, `CellGrid.Tgroup`, `CellGrid.CellsIn(CellRange)`, `CellGrid.WholeRow(int)`, `CellGrid.Expand(CellRange)`, `DitaNode.Remove/Insert/Add`, `DitaDocument.Parse(string)`, `new DitaDocument(DitaNode)`, `DitaDocument.ToXmlString()`, `new DitaValidator { CheckStyleRules = false }.Validate(DitaDocument)`.
- Produces:
  - `public sealed record TableHeaderPlan(DitaNode Row, DitaNode Body, DitaNode? Header, bool Simple, IReadOnlyList<KeyValuePair<string, string>> HeaderAttributes);`
  - `public static TableHeaderPlan? TableHeaderOperations.Plan(ITableCellGrid grid, CellRange range);`
  - `public static void TableHeaderOperations.Apply(TableHeaderPlan plan);`
  - После Task 1 `Plan` поддерживает только `CellGrid`; неизвестная сетка и simpletable возвращают `null`, пока Task 2 не добавит их.

- [ ] **Step 1: Написать CALS-проверки, включая падение до реализации.**

В `tests/DitaStudio.Tests/TableHeaderChecks.cs` создайте `internal static partial class CoreChecks` с `internal static void TableHeaderTests()`. Используйте колонку `Section(...)`, существующие `Check(string)`, `ErrorCount(DitaDocument)` из `TableRangeChecks.cs` и регистрацию нового `[Fact]` в `CoreTests.cs`.

```csharp
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    private static bool ApplyTableHeader(ITableCellGrid grid, CellRange range)
    {
        var plan = TableHeaderOperations.Plan(grid, range);
        if (plan is null)
        {
            return false;
        }

        TableHeaderOperations.Apply(plan);
        return true;
    }

    internal static void TableHeaderTests()
    {
        Section("Шапка таблицы: CALS");
        const string plain =
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row id=\"r1\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"r2\" outputclass=\"chosen\"><entry id=\"b1\">B1</entry><entry id=\"b2\">B2</entry></row>" +
            "<row id=\"r3\"><entry>C1</entry><entry>C2</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>";
        const string headed =
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
            "<thead id=\"head\" outputclass=\"old-head\">" +
            "<row id=\"h1\"><entry>H1</entry><entry>H2</entry></row>" +
            "<row id=\"h2\"><entry>H3</entry><entry>H4</entry></row></thead><tbody>" +
            "<row id=\"r1\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"r2\" outputclass=\"chosen\"><entry>B1</entry><entry>B2</entry></row>" +
            "<row id=\"r3\"><entry>C1</entry><entry>C2</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>";

        // Без шапки: переносится выбранная, первая/средняя/последняя строка, остальные остаются в теле.
        foreach (var id in new[] { "r1", "r2", "r3" })
        {
            var doc = DitaDocument.Parse(plain);
            var tgroup = doc.Root.Descendants().Single(n => n.Name == "tgroup");
            var grid = CellGrid.Of(tgroup)!;
            var chosen = doc.Root.Descendants().Single(n => n.GetAttribute("id") == id);
            var rowIndex = grid.CellOf(chosen.ElementChildren().Single(e => e.Name == "entry"))!.Value.Row;
            var range = grid.WholeRow(rowIndex);
            var before = doc.ToXmlString();
            var plan = TableHeaderOperations.Plan(grid, range);
            Check(plan is not null && doc.ToXmlString() == before, $"{id}: Plan не меняет XML");

            var undo = new UndoStack();
            undo.Push(doc, "Шапка таблицы");
            TableHeaderOperations.Apply(plan!);
            var head = tgroup.ElementChildren().Single(n => n.Name == "thead");
            var body = tgroup.ElementChildren().Single(n => n.Name == "tbody");
            var expectedCells = new Dictionary<string, string[]>
            {
                ["r1"] = new[] { "A1", "A2" }, ["r2"] = new[] { "B1", "B2" }, ["r3"] = new[] { "C1", "C2" }
            }[id];
            Check(ReferenceEquals(head.ElementChildren().Single(n => n.Name == "row"), chosen) &&
                  chosen.GetAttribute("outputclass") == "chosen" &&
                  chosen.ElementChildren().Select(e => e.InnerText).SequenceEqual(expectedCells),
                $"{id}: выбранный row перенесён без потери текста и атрибутов");
            var left = new[] { "r1", "r2", "r3" }.Where(x => x != id).ToArray();
            Check(body.ElementChildren().Where(n => n.Name == "row")
                    .Select(n => n.GetAttribute("id")).SequenceEqual(left),
                $"{id}: порядок оставшихся строк тела сохранён");
            Check(tgroup.ElementChildren().Select(n => n.Name)
                    .SequenceEqual(new[] { "colspec", "colspec", "thead", "tbody" }) && ErrorCount(doc) == 0,
                $"{id}: новый thead стоит перед tbody, документ валиден");
            Check(undo.NextUndoDescription == "Шапка таблицы" && undo.Undo(doc) && doc.ToXmlString() == before,
                $"{id}: один Undo возвращает исходный XML");
            Check(undo.Redo(doc) && DitaDocument.Parse(doc.ToXmlString()).Root
                    .Descendants().Single(n => n.Name == "thead")
                    .ElementChildren().Single(n => n.Name == "row").GetAttribute("id") == id,
                $"{id}: Redo снова делает строку шапкой");
        }

        // Существующая многострочная шапка: тот же контейнер, её строки идут в начало тела.
        foreach (var id in new[] { "r1", "r2", "r3" })
        {
            var doc = DitaDocument.Parse(headed);
            var tgroup = doc.Root.Descendants().Single(n => n.Name == "tgroup");
            var grid = CellGrid.Of(tgroup)!;
            var oldHead = tgroup.ElementChildren().Single(n => n.Name == "thead");
            var oldRows = oldHead.ElementChildren().Where(n => n.Name == "row").ToList();
            var chosen = doc.Root.Descendants().Single(n => n.GetAttribute("id") == id);
            var rowIndex = grid.CellOf(chosen.ElementChildren().Single(e => e.Name == "entry"))!.Value.Row;
            var range = grid.WholeRow(rowIndex);
            Check(ApplyTableHeader(grid, range), $"{id}: строка при существующей шапке переносится");

            var head = tgroup.ElementChildren().Single(n => n.Name == "thead");
            var body = tgroup.ElementChildren().Single(n => n.Name == "tbody");
            var expected = new[] { "h1", "h2" }.Concat(new[] { "r1", "r2", "r3" }.Where(x => x != id)).ToArray();
            Check(ReferenceEquals(head, oldHead) && head.GetAttribute("id") == "head" &&
                  head.GetAttribute("outputclass") == "old-head" &&
                  ReferenceEquals(head.ElementChildren().Single(n => n.Name == "row"), chosen),
                $"{id}: контейнер thead и его свойства сохранены, в шапке ровно выбранная строка");
            Check(body.ElementChildren().Where(n => n.Name == "row").Select(n => n.GetAttribute("id")).SequenceEqual(expected) &&
                  ReferenceEquals(body.ElementChildren().First(n => n.Name == "row"), oldRows[0]) &&
                  ReferenceEquals(body.ElementChildren().ElementAt(1), oldRows[1]) && ErrorCount(doc) == 0,
                $"{id}: строки прежней шапки перенесены в начало тела в прежнем порядке");
        }

        // Существующая однострочная шапка — такой же успешный путь и тот же контейнер.
        var oneHead = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
            "<thead id=\"only-head\" outputclass=\"head-attrs\"><row id=\"head-row\"><entry>H1</entry><entry>H2</entry></row></thead>" +
            "<tbody><row id=\"body-a\"><entry>A1</entry><entry>A2</entry></row><row id=\"body-b\"><entry>B1</entry><entry>B2</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var oneGroup = oneHead.Root.Descendants().Single(n => n.Name == "tgroup");
        var oneGrid = CellGrid.Of(oneGroup)!;
        var oneHeader = oneGroup.FirstElement("thead")!;
        var oldOnlyRow = oneHeader.FirstElement("row")!;
        var chosenOne = oneHead.Root.Descendants().Single(n => n.GetAttribute("id") == "body-a");
        Check(ApplyTableHeader(oneGrid, oneGrid.WholeRow(oneGrid.CellOf(chosenOne.FirstElement("entry")!)!.Value.Row)) &&
              ReferenceEquals(oneGroup.FirstElement("thead"), oneHeader) &&
              oneHeader.GetAttribute("id") == "only-head" && oneHeader.GetAttribute("outputclass") == "head-attrs" &&
              ReferenceEquals(oneHeader.FirstElement("row"), chosenOne) &&
              ReferenceEquals(oneGroup.FirstElement("tbody")!.FirstElement("row"), oldOnlyRow) && ErrorCount(oneHead) == 0,
            "существующая однострочная шапка: контейнер и его свойства сохранены, прежняя строка стала первой строкой тела");

        // Горизонтальное объединение внутри строки не мешает; уменьшается только число entry.
        var horizontal = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row id=\"wide\"><entry namest=\"c1\" nameend=\"c2\">AB</entry></row>" +
            "<row><entry>C</entry><entry>D</entry></row></tbody></tgroup></table></conbody></concept>");
        var hGrid = CellGrid.Of(horizontal.Root.Descendants().Single(n => n.Name == "tgroup"))!;
        Check(ApplyTableHeader(hGrid, hGrid.WholeRow(0)) &&
              horizontal.Root.Descendants().Single(n => n.Name == "thead").InnerText == "AB" && ErrorCount(horizontal) == 0,
            "горизонтальное объединение допустимо и сохраняется");

        // Второй tgroup: меняется только его строка; первый tgroup побайтно и по ссылкам не тронут.
        var two = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table>" +
            "<tgroup cols=\"1\"><colspec colname=\"a\"/><tbody><row id=\"one\"><entry>ONE</entry></row></tbody></tgroup>" +
            "<tgroup cols=\"1\"><colspec colname=\"b\"/><tbody><row id=\"two\"><entry>TWO</entry></row>" +
            "<row id=\"three\"><entry>THREE</entry></row></tbody></tgroup></table></conbody></concept>");
        var tgroups = two.Root.Descendants().Where(n => n.Name == "tgroup").ToList();
        var firstBefore = new DitaDocument(tgroups[0].CloneDeep()).ToXmlString();
        var secondGrid = CellGrid.Of(tgroups[1])!;
        var secondRow = two.Root.Descendants().Single(n => n.GetAttribute("id") == "two");
        var secondCell = secondRow.ElementChildren().Single(e => e.Name == "entry");
        Check(ApplyTableHeader(secondGrid, secondGrid.WholeRow(secondGrid.CellOf(secondCell)!.Value.Row)) &&
              new DitaDocument(tgroups[0].CloneDeep()).ToXmlString() == firstBefore &&
              ReferenceEquals(secondRow.Parent?.Parent, tgroups[1]) && secondRow.Parent?.Parent?.Name == "thead" &&
              ErrorCount(two) == 0, "меняется только tgroup выбранной строки, соседний tgroup не затронут");

        // Вложенная таблица остаётся тем же поддеревом: перенос строки не пересобирает её ячейки.
        var nested = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"1\"><colspec colname=\"outer\"/>" +
            "<tbody><row id=\"with-nested\"><entry><simpletable id=\"inner\"><sthead><stentry>IN</stentry></sthead>" +
            "<strow><stentry>INNER</stentry></strow></simpletable></entry></row>" +
            "<row><entry>OUTER_BODY</entry></row></tbody></tgroup></table></conbody></concept>");
        var nestedTable = nested.Root.Descendants().Single(n => n.Name == "simpletable");
        var nestedBefore = new DitaDocument(nestedTable.CloneDeep()).ToXmlString();
        var nestedGroup = nested.Root.Descendants().Single(n => n.Name == "tgroup");
        var nestedGrid = CellGrid.Of(nestedGroup)!;
        Check(ApplyTableHeader(nestedGrid, nestedGrid.WholeRow(0)) &&
              new DitaDocument(nestedTable.CloneDeep()).ToXmlString() == nestedBefore &&
              ReferenceEquals(nestedTable.Parent?.Parent?.Parent?.Parent, nestedGroup) && ErrorCount(nested) == 0,
            "перенос строки CALS не меняет вложенную simpletable: она едет вместе с entry как прежнее поддерево");

        void Rejected(DitaDocument doc, ITableCellGrid grid, CellRange range, string label)
        {
            var before = doc.ToXmlString();
            var plan = TableHeaderOperations.Plan(grid, range);
            Check(plan is null && doc.ToXmlString() == before, label);
        }

        var last = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"1\"><colspec colname=\"c1\"/>" +
            "<tbody><row><entry>ONLY</entry></row></tbody></tgroup></table></conbody></concept>");
        var lastGrid = CellGrid.Of(last.Root.Descendants().Single(n => n.Name == "tgroup"))!;
        Rejected(last, lastGrid, lastGrid.WholeRow(0), "единственная строка тела без прежней шапки отклоняется");

        var partial = DitaDocument.Parse(plain);
        var pGrid = CellGrid.Of(partial.Root.Descendants().Single(n => n.Name == "tgroup"))!;
        var pRow = pGrid.CellOf(partial.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "B1"))!.Value.Row;
        Rejected(partial, pGrid, new CellRange(pRow, pRow, 0, 0), "часть строки отклоняется");
        Rejected(partial, pGrid, new CellRange(0, 1, 0, 1), "несколько строк отклоняются");

        var already = DitaDocument.Parse(headed);
        var aGrid = CellGrid.Of(already.Root.Descendants().Single(n => n.Name == "tgroup"))!;
        Rejected(already, aGrid, aGrid.WholeRow(0), "строка, уже находящаяся в шапке, отклоняется");

        var vertical = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row><entry morerows=\"1\">A</entry><entry>B</entry></row>" +
            "<row><entry>C</entry></row><row><entry>D</entry><entry>E</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var vGrid = CellGrid.Of(vertical.Root.Descendants().Single(n => n.Name == "tgroup"))!;
        Rejected(vertical, vGrid, new CellRange(0, 0, 0, 1), "начало morerows через границу строки отклоняется");
        Rejected(vertical, vGrid, new CellRange(1, 1, 0, 1), "продолжение morerows отклоняется");
    }
}
```

- [ ] **Step 2: Запустить тест и увидеть отсутствие операции.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableHeaderTests`
Expected: FAIL сборки: `TableHeaderOperations` и `TableHeaderPlan` не существуют.

- [ ] **Step 3: Реализовать CALS-план, проверку на копии и перенос узлов.**

В `TableHeaderOperations.cs` добавьте модель и публичные методы:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;

namespace DitaStudio.Core.Editing;

public sealed record TableHeaderPlan(
    DitaNode Row,
    DitaNode Body,
    DitaNode? Header,
    bool Simple,
    IReadOnlyList<KeyValuePair<string, string>> HeaderAttributes);

public static class TableHeaderOperations
{
    public static TableHeaderPlan? Plan(ITableCellGrid grid, CellRange range)
    {
        var plan = Candidate(grid, range);
        if (plan is null)
        {
            return null;
        }

        var scope = grid is CellGrid cals ? cals.Tgroup : grid.Table;
        var copy = DitaDocument.Parse(new DitaDocument(RootOf(scope)).ToXmlString());
        var copiedScope = Locate(scope, copy.Root);
        var copiedGrid = TableCellGrid.Of(copiedScope);
        if (copiedGrid is null || Candidate(copiedGrid, range) is not { } copiedPlan)
        {
            return null;
        }

        Apply(copiedPlan);
        var invalid = new DitaValidator { CheckStyleRules = false }.Validate(copy)
            .Any(i => i.Severity == IssueSeverity.Error);
        return invalid ? null : plan;
    }

    public static void Apply(TableHeaderPlan plan)
    {
        if (plan.Simple)
        {
            ApplySimple(plan);
        }
        else
        {
            ApplyCals(plan);
        }
    }

    private static TableHeaderPlan? Candidate(ITableCellGrid grid, CellRange range)
    {
        if (range.Rows != 1 || grid.Expand(range) != range ||
            range.Col0 != 0 || range.Col1 != grid.Columns - 1)
        {
            return null;
        }

        var cells = grid.CellsIn(range);
        if (cells.Count == 0 || cells.Any(c => c.Row != range.Row0 || c.RowSpan != 1))
        {
            return null; // morerows: и начало, и продолжение расширяют диапазон за одну строку
        }

        var row = cells[0].RowNode;
        if (cells.Any(c => !ReferenceEquals(c.RowNode, row)))
        {
            return null;
        }

        if (grid is CellGrid cals)
        {
            if (cals.Table.Name != "table" || row.Name != "row" ||
                row.Parent is not { Name: "tbody" } body || !ReferenceEquals(body.Parent, cals.Tgroup) ||
                row.ElementChildren().Count(e => e.Name == "entry") != cells.Count)
            {
                return null;
            }

            var sections = cals.Tgroup.ElementChildren().Where(e => e.Name is "thead" or "tbody").ToList();
            if (sections.Count(e => e.Name == "thead") > 1 || sections.Count(e => e.Name == "tbody") != 1)
            {
                return null;
            }

            var header = sections.FirstOrDefault(e => e.Name == "thead");
            var bodyRows = body.ElementChildren().Count(e => e.Name == "row");
            var oldHeaderRows = header?.ElementChildren().Count(e => e.Name == "row") ?? 0;
            if (bodyRows - 1 + oldHeaderRows == 0)
            {
                return null;
            }

            return new TableHeaderPlan(row, body, header, false, Array.Empty<KeyValuePair<string, string>>());
        }

        return null; // Task 2 добавит SimpleCellGrid
    }

    private static void ApplyCals(TableHeaderPlan plan)
    {
        var head = plan.Header;
        if (head is null)
        {
            head = DitaNode.Element("thead");
            var tgroup = plan.Body.Parent!;
            tgroup.Insert(tgroup.IndexOf(plan.Body), head); // перед tbody, уже после colspec/spanspec и их специализаций
        }
        else
        {
            var index = 0;
            foreach (var old in head.ElementChildren().Where(e => e.Name == "row").ToList())
            {
                head.Remove(old);
                plan.Body.Insert(index++, old);
            }
        }

        plan.Row.RemoveSelf();
        head.Add(plan.Row);
    }

    private static void ApplySimple(TableHeaderPlan plan) => throw new NotSupportedException();

    private static DitaNode RootOf(DitaNode node)
    {
        while (node.Parent is not null)
        {
            node = node.Parent;
        }

        return node;
    }

    private static DitaNode Locate(DitaNode node, DitaNode root)
    {
        var path = new List<int>();
        for (var current = node; current.Parent is not null; current = current.Parent)
        {
            var index = 0;
            foreach (var sibling in current.Parent.Children)
            {
                if (ReferenceEquals(sibling, current))
                {
                    break;
                }

                if (sibling.Kind == NodeKind.Element)
                {
                    index++;
                }
            }

            path.Add(index);
        }

        path.Reverse();
        var found = root;
        foreach (var index in path)
        {
            found = found.ElementChildren().ElementAt(index);
        }

        return found;
    }
}
```

`Plan` не трогает исходные узлы: `Candidate` только собирает ссылки, а `Apply(copiedPlan)` работает с узлами копии. `Apply` не назначает `@class`, `id` или текст заново: он переносит существующие узлы, поэтому все их дети и атрибуты остаются прежними.

- [ ] **Step 4: Прогнать CALS-проверки и старый табличный раздел.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TableHeaderTests|FullyQualifiedName~CoreTests.TableRangeTests"`
Expected: PASS; прежние проверки выделения, объединений и строк остались зелёными.

- [ ] **Step 5: Зафиксировать задачу.**

```pwsh
git add src/DitaStudio.Core/Editing/TableHeaderOperations.cs tests/DitaStudio.Tests/TableHeaderChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: promote a CALS body row to the table header"
```

---

### Task 2: `simpletable` — новая шапка, атрибуты и возврат старой шапки в тело

**Files:**
- Modify: `src/DitaStudio.Core/Editing/TableHeaderOperations.cs` — ветка `SimpleCellGrid`, `HeaderAttributes`, `ApplySimple`
- Modify: `tests/DitaStudio.Tests/TableHeaderChecks.cs` — `TableHeaderSimpleTests()`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` — `[Fact] public void TableHeaderSimpleTests() => Run(CoreChecks.TableHeaderSimpleTests);`
- Test: `tests/DitaStudio.Tests/TableHeaderChecks.cs`

**Interfaces:**
- Consumes: `SimpleCellGrid.Table`, `SimpleCellGrid.Cells`, `DitaCatalog.Default.Get(string)`, `ElementDef.Attributes`, `ElementDef.ClassAttr`, `TableHeaderOperations.Plan/Apply` из Task 1.
- Produces: `Plan` возвращает план для `SimpleCellGrid` только при `table.Name == "simpletable"`; `Apply` создаёт `sthead` из `strow`, копируя в него допустимые атрибуты, а при существующем `sthead` — только отсутствующие. `HeaderAttributes` не копирует значение `@class` как строковый класс; явный класс нового контейнера заменяется каноническим классом `sthead`.

- [ ] **Step 1: Добавить падающие проверки simpletable и отказов.**

Добавьте в тот же `CoreChecks` отдельный метод `TableHeaderSimpleTests` со следующим телом (helper `ApplyTableHeader` уже есть в файле):

```csharp
internal static void TableHeaderSimpleTests()
{
    Section("Шапка таблицы: simpletable");
    const string noHead =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable id=\"s\"><strow id=\"r1\" product=\"Альфа\" " +
        "outputclass=\"old-row\" class=\"- topic/strow \"><stentry id=\"a\">A</stentry><stentry id=\"b\">B</stentry></strow>" +
        "<strow id=\"r2\"><stentry>C</stentry><stentry>D</stentry></strow>" +
        "<strow id=\"r3\"><stentry>E</stentry><stentry>F</stentry></strow>" +
        "</simpletable></conbody></concept>";
    const string withHead =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable id=\"s\">" +
        "<sthead id=\"old-head\" product=\"Старый\" outputclass=\"head-style\">" +
        "<stentry id=\"h1\">H1</stentry><stentry id=\"h2\">H2</stentry></sthead>" +
        "<strow id=\"r1\"><stentry>A</stentry><stentry>B</stentry></strow>" +
        "<strow id=\"r2\" product=\"Новый\" platform=\"windows\" outputclass=\"chosen\">" +
        "<stentry id=\"b1\">B1</stentry><stentry id=\"b2\">B2</stentry></strow>" +
        "<strow id=\"r3\"><stentry>C</stentry><stentry>D</stentry></strow>" +
        "</simpletable></conbody></concept>";

    var fresh = DitaDocument.Parse(noHead);
    var freshTable = fresh.Root.Descendants().Single(n => n.Name == "simpletable");
    var freshGrid = TableCellGrid.Of(freshTable)!;
    var oldEntries = freshTable.Descendants().Where(n => n.Name == "stentry").Take(2).ToList();
    Check(ApplyTableHeader(freshGrid, freshGrid.WholeRow(0)) && ErrorCount(fresh) == 0,
        "simpletable без шапки: выбранная строка стала шапкой, документ валиден");
    var created = freshTable.ElementChildren().First(n => n.Name == "sthead");
    Check(created.GetAttribute("id") == "r1" && created.GetAttribute("product") == "Альфа" &&
          created.GetAttribute("outputclass") == "old-row" &&
          created.GetAttribute("class") == DitaStudio.Core.Schema.DitaCatalog.Default.Get("sthead")!.ClassAttr.Trim() &&
          created.ElementChildren().Select(n => n.GetAttribute("id")).SequenceEqual(new[] { "a", "b" }) &&
          ReferenceEquals(created.ElementChildren().First(), oldEntries[0]) &&
          freshTable.ElementChildren().Where(n => n.Name == "strow").Count() == 2 &&
          freshTable.ElementChildren().First(n => n.Name == "strow").GetAttribute("id") == "r2",
        "simpletable без шапки: создан sthead с допустимыми атрибутами выбранной строки, её stentry перенесены по порядку, пустого тела нет");

    // Без шапки выбираем среднюю и последнюю строки: новая шапка обязана встать перед ПЕРВЫМ strow,
    // а не на место выбранной строки (иначе получится strow, sthead, strow — невалидный порядок).
    foreach (var id in new[] { "r2", "r3" })
    {
        var middleOrLast = DitaDocument.Parse(noHead);
        var tableOrder = middleOrLast.Root.Descendants().Single(n => n.Name == "simpletable");
        var orderGrid = TableCellGrid.Of(tableOrder)!;
        var chosenRow = tableOrder.ElementChildren().Single(n => n.GetAttribute("id") == id);
        var firstCell = chosenRow.ElementChildren().First();
        var rowIndex = orderGrid.CellOf(firstCell)!.Value.Row;
        Check(ApplyTableHeader(orderGrid, orderGrid.WholeRow(rowIndex)) && ErrorCount(middleOrLast) == 0,
            $"simpletable без шапки, выбрана строка {id}: операция успешна и документ валиден");
        Check(tableOrder.ElementChildren().First().Name == "sthead" &&
              tableOrder.ElementChildren().Select(n => n.Name).SequenceEqual(new[] { "sthead", "strow", "strow" }) &&
              tableOrder.ElementChildren().Where(n => n.Name == "strow").Select(n => n.GetAttribute("id"))
                  .SequenceEqual(new[] { "r1", "r2", "r3" }.Where(x => x != id)),
            $"simpletable без шапки, выбрана строка {id}: sthead стоит перед первым strow, остальные строки сохранили порядок");
    }

    var headed = DitaDocument.Parse(withHead);
    var table = headed.Root.Descendants().Single(n => n.Name == "simpletable");
    var grid = TableCellGrid.Of(table)!;
    var oldHead = table.ElementChildren().Single(n => n.Name == "sthead");
    var h1 = oldHead.ElementChildren().First();
    var h2 = oldHead.ElementChildren().Last();
    var chosen = table.ElementChildren().Single(n => n.GetAttribute("id") == "r2");
    var b1 = chosen.ElementChildren().First();
    Check(ApplyTableHeader(grid, grid.WholeRow(grid.CellOf(b1)!.Value.Row)) && ErrorCount(headed) == 0,
        "simpletable с шапкой: перенос выполнен, документ валиден");
    var bodyRows = table.ElementChildren().Where(n => n.Name == "strow").ToList();
    Check(ReferenceEquals(table.ElementChildren().First(n => n.Name == "sthead"), oldHead) &&
          oldHead.GetAttribute("id") == "old-head" && oldHead.GetAttribute("product") == "Старый" &&
          oldHead.GetAttribute("outputclass") == "head-style" && oldHead.GetAttribute("platform") == "windows" &&
          oldHead.ElementChildren().Select(n => n.GetAttribute("id")).SequenceEqual(new[] { "b1", "b2" }),
        "simpletable: тот же sthead, его id/outputclass/product сохранены; отсутствующий допустимый platform перенесён с выбранной strow");
    Check(bodyRows.Select(n => n.GetAttribute("id")).SequenceEqual(new[] { (string?)null, "r1", "r3" }) &&
          ReferenceEquals(bodyRows[0].ElementChildren().First(), h1) && ReferenceEquals(bodyRows[0].ElementChildren().Last(), h2) &&
          bodyRows[0].Attributes.Count == 0,
        "simpletable: прежние stentry шапки стали первым новым strow без атрибутов старого контейнера");
    Check(table.IndexOf(table.ElementChildren().First(n => n.Name == "sthead")) < table.IndexOf(bodyRows[0]),
        "simpletable: sthead остаётся перед телом");

    var nestedSimple = DitaDocument.Parse(
        "<concept id=\"c\"><title>Т</title><conbody><simpletable><strow><stentry>" +
        "<table id=\"inner-cals\"><tgroup cols=\"1\"><colspec colname=\"i\"/><thead><row><entry>INHEAD</entry></row></thead>" +
        "<tbody><row><entry>INBODY</entry></row></tbody></tgroup></table>" +
        "</stentry></strow><strow><stentry>OUTER</stentry></strow></simpletable></conbody></concept>");
    var innerCals = nestedSimple.Root.Descendants().Single(n => n.Name == "table");
    var innerBefore = new DitaDocument(innerCals.CloneDeep()).ToXmlString();
    var nestedSimpleTable = nestedSimple.Root.Descendants().Single(n => n.Name == "simpletable");
    var nestedSimpleGrid = TableCellGrid.Of(nestedSimpleTable)!;
    Check(ApplyTableHeader(nestedSimpleGrid, nestedSimpleGrid.WholeRow(0)) &&
          new DitaDocument(innerCals.CloneDeep()).ToXmlString() == innerBefore &&
          ReferenceEquals(innerCals.Parent?.Parent?.Parent, nestedSimpleTable) && ErrorCount(nestedSimple) == 0,
        "перенос строки simpletable не меняет вложенную CALS-таблицу: она остаётся внутри перенесённого stentry");

    var soleWithOld = DitaDocument.Parse(
        "<concept id=\"c\"><title>Т</title><conbody><simpletable>" +
        "<sthead><stentry>H</stentry></sthead><strow><stentry>ONLY</stentry></strow></simpletable></conbody></concept>");
    var soleGrid = TableCellGrid.Of(soleWithOld.Root.Descendants().Single(n => n.Name == "simpletable"))!;
    Check(ApplyTableHeader(soleGrid, soleGrid.WholeRow(1)) && soleWithOld.Root.Descendants().Count(n => n.Name == "strow") == 1,
        "simpletable: выбранная единственная строка тела допустима, если прежние stentry шапки образуют новое тело");

    void Rejected(DitaDocument doc, ITableCellGrid g, CellRange range, string label)
    {
        var before = doc.ToXmlString();
        Check(TableHeaderOperations.Plan(g, range) is null && doc.ToXmlString() == before, label);
    }

    var sole = DitaDocument.Parse(
        "<concept id=\"c\"><title>Т</title><conbody><simpletable><strow><stentry>ONLY</stentry></strow></simpletable></conbody></concept>");
    var soleTable = sole.Root.Descendants().Single(n => n.Name == "simpletable");
    var soleNoHead = TableCellGrid.Of(soleTable)!;
    Rejected(sole, soleNoHead, soleNoHead.WholeRow(0), "simpletable: единственная строка тела без шапки отклоняется");

    var props = DitaDocument.Parse(
        "<reference id=\"c\"><title>Т</title><refbody><properties>" +
        "<prophead><proptypehd>Тип</proptypehd><propvaluehd>Значение</propvaluehd><propdeschd>Описание</propdeschd></prophead>" +
        "<property><proptype>alpha</proptype><propvalue>1</propvalue><propdesc>первый</propdesc></property>" +
        "</properties></refbody></reference>");
    var propTable = props.Root.Descendants().Single(n => n.Name == "properties");
    var propGrid = TableCellGrid.Of(propTable)!;
    Rejected(props, propGrid, propGrid.WholeRow(1), "properties: команда отсутствует");

    var choices = DitaDocument.Parse(
        "<task id=\"c\"><title>T</title><taskbody><steps><step><cmd>Выберите</cmd><choicetable>" +
        "<chhead><choptionhd>Вариант</choptionhd><chdeschd>Описание</chdeschd></chhead>" +
        "<chrow><choption>1</choption><chdesc>Первый</chdesc></chrow>" +
        "</choicetable></step></steps></taskbody></task>");
    var choiceTable = choices.Root.Descendants().Single(n => n.Name == "choicetable");
    var choiceGrid = TableCellGrid.Of(choiceTable)!;
    Rejected(choices, choiceGrid, choiceGrid.WholeRow(1), "choicetable: команда отсутствует");
}
```

- [ ] **Step 2: Убедиться, что simpletable пока отклоняется.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableHeaderSimpleTests`
Expected: FAIL на `ApplyTableHeader(...) == false` для `fresh`: сейчас `Candidate` возвращает `null` для любой сетки, кроме `CellGrid`.

- [ ] **Step 3: Добавить simpletable-ветку и перенос без обёрток.**

В `Candidate` замените хвост, начиная с `return null; // Task 2 добавит SimpleCellGrid` и включая закрывающую `}` этого метода, на приведённый блок. Затем замените `ApplySimple` и добавьте `using DitaStudio.Core.Schema;`.

```csharp
if (grid is SimpleCellGrid simple)
{
    var table = simple.Table;
    if (table.Name != "simpletable" || row.Name != "strow" || !ReferenceEquals(row.Parent, table) ||
        row.ElementChildren().Count(e => e.Name == "stentry") != cells.Count)
    {
        return null;
    }

    var header = table.ElementChildren().FirstOrDefault(e => e.Name == "sthead");
    var bodyRows = table.ElementChildren().Count(e => e.Name == "strow");
    if (header is null && bodyRows <= 1)
    {
        return null;
    }

    return new TableHeaderPlan(row, table, header, true, HeaderAttributes(row, header));
}

return null;
}

private static IReadOnlyList<KeyValuePair<string, string>> HeaderAttributes(DitaNode row, DitaNode? header)
{
    var target = DitaCatalog.Default.Get("sthead");
    if (target is null)
    {
        return Array.Empty<KeyValuePair<string, string>>();
    }

    var result = row.Attributes
        .Where(a => a.Name != "class" && target.Attributes.ContainsKey(a.Name) &&
                    (header is null || !header.HasAttribute(a.Name)))
        .Select(a => new KeyValuePair<string, string>(a.Name, a.Value))
        .ToList();
    if (row.HasAttribute("class") && target.Attributes.ContainsKey("class") &&
        (header is null || !header.HasAttribute("class")))
    {
        result.Add(new KeyValuePair<string, string>("class", target.ClassAttr.Trim()));
    }

    return result;
}

private static void ApplySimple(TableHeaderPlan plan)
{
    var table = plan.Body;
    var head = plan.Header;
    if (head is null)
    {
        head = DitaNode.Element("sthead");
        foreach (var attribute in plan.HeaderAttributes)
        {
            head.SetAttribute(attribute.Key, attribute.Value);
        }

        // Не на место выбранной строки: sthead в модели simpletable всегда идёт перед всеми strow.
        table.Insert(table.IndexOf(table.ElementChildren().First(e => e.Name == "strow")), head);
    }
    else
    {
        foreach (var attribute in plan.HeaderAttributes)
        {
            head.SetAttribute(attribute.Key, attribute.Value); // только отсутствующие у контейнера
        }

        var oldEntries = head.ElementChildren().Where(e => e.Name == "stentry").ToList();
        var newBodyRow = DitaNode.Element("strow");
        table.Insert(table.IndexOf(table.ElementChildren().First(e => e.Name == "strow")), newBodyRow);
        foreach (var entry in oldEntries)
        {
            head.Remove(entry);
            newBodyRow.Add(entry);
        }
    }

    foreach (var entry in plan.Row.ElementChildren().Where(e => e.Name == "stentry").ToList())
    {
        plan.Row.Remove(entry);
        head.Add(entry);
    }

    plan.Row.RemoveSelf();
}
```

Порядок важен: для существующей шапки сначала выньте её старые `stentry` в новый `strow` (он вставляется перед первой строкой тела), затем перенесите выбранные `stentry` в освобождённый `sthead`, и только после этого удалите пустую строковую обёртку `strow`. Иначе в шапке окажутся старые ячейки перед новыми. `newBodyRow` создаётся через `DitaNode.Element`, а не `DitaCatalog.CreateElement`, чтобы каталог не добавил фиктивные обязательные ячейки.

- [ ] **Step 4: Прогнать оба новых раздела и validator-соседей.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TableHeaderTests|FullyQualifiedName~CoreTests.TableHeaderSimpleTests|FullyQualifiedName~CoreTests.TableRangeTests"`
Expected: PASS.

- [ ] **Step 5: Зафиксировать задачу.**

```pwsh
git add src/DitaStudio.Core/Editing/TableHeaderOperations.cs tests/DitaStudio.Tests/TableHeaderChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: support table headers for simpletable"
```

---

### Task 3: Команда поверхности, правильная сетка выделения и один Undo

**Files:**
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs`
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Selection.cs` — Shift-щелчок
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs` — свойство `AuthorViewSurface.SelectedCellGrid`
- Modify: `src/DitaStudio.Desktop/Views/DocumentView.cs`
- Create: `tests/DitaStudio.Desktop.Tests/TableHeaderTests.cs`
- Test: `tests/DitaStudio.Desktop.Tests/TableHeaderTests.cs`

**Interfaces:**
- Consumes: `TableHeaderOperations.Plan/Apply`; `ITableCellGrid.Table`, `ITableCellGrid.CellOf`, `ITableCellGrid.CellsIn`, `CellGrid.Tgroup`; `AuthorSurfaceBase.FlushPendingEdits`, `BeforeStructuralEdit(string)`, `Changed(DitaNode?, DitaNode?, params DitaNode[])`, `FirstEditable(DitaNode)`, `ReselectCells(DitaNode, CellRange?)`; `AuthorView.SelectCellRange(DitaNode, CellRange, bool)`; `DocumentView.Undo`.
- Produces:
  - `AuthorSurfaceBase.SelectedCellGrid`: `public virtual ITableCellGrid? SelectedCellGrid => null;`
  - `AuthorSurfaceBase.MakeSelectedTableHeader()`: `public bool MakeSelectedTableHeader();`
  - `IAuthorSurface.MakeSelectedTableHeader()` и `IDocumentView.MakeSelectedTableHeader()` — default-реализация `false`; `DocumentView.MakeSelectedTableHeader()` проксирует `_author.Surface`.
  - `AuthorView.SelectCellRange(ITableCellGrid grid, CellRange range, bool focus = false)`; прежняя перегрузка `SelectCellRange(DitaNode node, ...)` только находит сетку и делегирует ей.
  - `AuthorSurfaceBase.ReselectCells(ITableCellGrid grid, CellRange? range)`; реализация `AuthorViewSurface` обязана вызывать перегрузку `AuthorView.SelectCellRange(grid, ...)`, не передавать `tgroup` как таблицу.
  - Инвариант: `AuthorView.SelectedCells.Table` — всегда настоящая `table`/`simpletable` (`grid.Table`), даже если выбран второй `tgroup`. Конкретная сетка хранится отдельно в `AuthorView.SelectedCellGrid`; `SelectedCellEntries` читает её, а не внешнюю таблицу.

- [ ] **Step 1: Написать падающую headless-проверку прямого вызова команды.**

В новом файле тестов используйте `AvaloniaFact`, `Window`, `Dispatcher.UIThread.RunJobs()`, временный `DitaProject` и `DocumentView`. Реальный ввод мышью проверяет тот же путь, что у пользователя: протяжка от ячейки второй группы и Shift-щелчок не обходят выбор сетки.

```csharp
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class TableHeaderTests
{
    private const string TwoGroups =
        "<concept id=\"c\"><title>Т</title><conbody><table id=\"outer\">" +
        "<tgroup cols=\"1\"><colspec colname=\"a\"/><tbody><row id=\"one\"><entry>ONE</entry></row></tbody></tgroup>" +
        "<tgroup cols=\"2\"><colspec colname=\"b1\"/><colspec colname=\"b2\"/><tbody>" +
        "<row id=\"two\"><entry>TWO_A</entry><entry>TWO_B</entry></row>" +
        "<row id=\"three\"><entry>THREE_A</entry><entry>THREE_B</entry></row></tbody></tgroup></table></conbody></concept>";

    private sealed class NullPdfPrinter : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, bool showHeaderFooter, string? headerText,
            string? footerText) => Task.FromResult<string?>(null);
    }

    private sealed record Session(Window Window, DocumentView View, DitaDocument Document, DitaProject Project,
        string Root, List<string> Descriptions) : IDisposable
    {
        public AuthorView Author => View.AuthorEditor;

        public void Dispose()
        {
            Window.Close();
            View.Dispose();
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    private static Session Show(string xml)
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTableHeader", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var project = new DitaProject(root);
        var document = DitaDocument.Parse(xml);
        var view = new DocumentView(project, document, new NullPdfPrinter());
        var window = new Window { Width = 900, Height = 700, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var descriptions = new List<string>();
        view.AuthorEditor.BeforeStructuralEdit += (_, description) => descriptions.Add(description);
        return new Session(window, view, document, project, root, descriptions);
    }

    private static Point InsideCell(Session s, DitaNode cell)
    {
        var editor = s.Author.EditorFor(cell)!;
        return editor.TranslatePoint(new Point(20, editor.Bounds.Height / 2), s.Window)!.Value;
    }

    private static void DragAcross(Session s, DitaNode from, DitaNode to)
    {
        s.Window.MouseDown(InsideCell(s, from), MouseButton.Left);
        s.Window.MouseMove(InsideCell(s, to), RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(InsideCell(s, to), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void DragFromSecondCalsTgroup_MakesOnlyItsRowHeader_AndUndoesOnce()
    {
        using var s = Show(TwoGroups);
        var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
        var groups = s.Document.Root.Descendants().Where(n => n.Name == "tgroup").ToList();
        var firstBefore = new DitaDocument(groups[0].CloneDeep()).ToXmlString();
        var chosen = s.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "two");
        var from = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_A");
        var to = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_B");
        DragAcross(s, from, to); // настоящий TryDragCells: старт — ячейка второй tgroup

        Assert.Same(table, s.Author.SelectedCells!.Value.Table); // SelectedCells.Table остаётся внешней table
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.MakeSelectedTableHeader());
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new DitaDocument(groups[0].CloneDeep()).ToXmlString(), firstBefore);
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, groups[1].ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().SelectMany(row => row.ElementChildren()).Select(n => n.InnerText));
        Assert.Same(chosen, groups[1].ElementChildren().Single(n => n.Name == "thead")
            .ElementChildren().Single());
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.True(s.Document.IsDirty);
        Assert.Single(s.Descriptions);
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.Descriptions[0]);
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void SelectCurrentRow_AndShiftClick_OnSecondCalsTgroup_KeepOuterTableAndThatGroup()
    {
        using var s = Show(TwoGroups);
        var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
        var groups = s.Document.Root.Descendants().Where(n => n.Name == "tgroup").ToList();
        var twoA = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_A");
        var twoB = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_B");

        s.Author.EditorFor(twoA)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.True(s.Author.Surface.SelectCurrentRow());
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));

        s.Author.ClearCellSelection();
        s.Author.EditorFor(twoA)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var click = InsideCell(s, twoB);
        s.Window.MouseDown(click, MouseButton.Left, RawInputModifiers.Shift);
        s.Window.MouseUp(click, MouseButton.Left, RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.Equal(new[] { "ONE" }, groups[0].ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().Select(n => n.InnerText));
    }
}
```

- [ ] **Step 2: Запустить и увидеть отсутствие контракта/свойства.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableHeaderTests`
Expected: FAIL сборки: `MakeSelectedTableHeader` и `SelectedCellGrid` ещё не объявлены.

- [ ] **Step 3: Сохранить сетку выделения и реализовать поверхность.**

В `AuthorView.CellSelection.cs` добавьте поле и публичное свойство:

```csharp
private ITableCellGrid? _selectedCellGrid;

/// <summary>Сетка, по которой построено текущее выделение; сохраняет конкретный tgroup, а не первую группу table.</summary>
public ITableCellGrid? SelectedCellGrid => _selectedCellGrid;

public IReadOnlyList<DitaNode> SelectedCellEntries =>
    _selectedCellGrid is { } current ? current.CellsIn(_cellRange).Select(c => c.Entry).ToList() : Array.Empty<DitaNode>();
```

Разделите выбор на перегрузку по узлу и перегрузку по уже найденной сетке. Старый вызов по `table` остаётся для существующего кода, но реальные пути с известной ячейкой обязаны идти через сетку:

```csharp
public bool SelectCellRange(DitaNode node, CellRange range, bool focus = false) =>
    TableCellGrid.Of(node) is { } grid && SelectCellRange(grid, range, focus);

public bool SelectCellRange(ITableCellGrid grid, CellRange range, bool focus = false)
{
    range = grid.Expand(range);
    var cells = grid.CellsIn(range);
    var borders = cells.Select(c => (Cell: c, Border: FindBlockBorder(c.Entry))).Where(x => x.Border is not null).ToList();
    if (borders.Count == 0)
    {
        return false;
    }

    ClearCellSelection();
    ClearOutline();
    foreach (var editor in _order)
    {
        editor.TextArea.ClearSelection();
    }

    foreach (var (cell, border) in borders)
    {
        var content = border!.Child;
        if (content is null)
        {
            continue;
        }

        border.Child = null;
        var host = new Grid();
        host.Children.Add(content);
        var overlay = new Border { IsHitTestVisible = false, Opacity = 0.28, Margin = new Thickness(-7, -5) };
        Themed(overlay, Border.BackgroundProperty, "Accent");
        host.Children.Add(overlay);
        border.Child = host;
        _tints.Add(new CellTint { Cell = border, Content = content, Host = host });
    }

    _cellTable = grid.Table; // настоящая table/simpletable, НЕ tgroup
    _selectedCellGrid = grid; // вторая tgroup остаётся адресуемой
    _cellRange = range;
    CurrentNode = cells[0].Entry;
    if (focus) { Focus(); }
    SelectionChanged?.Invoke(this, EventArgs.Empty);
    return true;
}
```

В `ClearCellSelection` после `_cellRange = default;` поставьте `_selectedCellGrid = null;`. Не вычисляйте сетку снова в `SelectedCellEntries`: для второй `tgroup` это дало бы чужие ячейки. В `AuthorViewSurface` (`AuthorView.cs`) добавьте `public override ITableCellGrid? SelectedCellGrid => _view.SelectedCellGrid;`.

Обновите все пути, которые уже знают ячейку или сетку, чтобы они не теряли `tgroup`:

```csharp
// AuthorView.CellSelection.cs
private DitaNode? CellAtPoint(ITableCellGrid grid, Point point, bool nearestIfOutside)
{
    DitaNode? nearest = null;
    var nearestDistance = double.MaxValue;
    foreach (var cell in grid.Cells)
    {
        if (FindBlockBorder(cell.Entry) is not { } border || border.TranslatePoint(new Point(0, 0), this) is not { } topLeft)
        {
            continue;
        }

        var rect = new Rect(topLeft, border.Bounds.Size);
        if (rect.Contains(point))
        {
            return cell.Entry;
        }

        var dx = Math.Max(Math.Max(rect.Left - point.X, 0), point.X - rect.Right);
        var dy = Math.Max(Math.Max(rect.Top - point.Y, 0), point.Y - rect.Bottom);
        var distance = dx * dx + dy * dy;
        if (distance < nearestDistance)
        {
            nearestDistance = distance;
            nearest = cell.Entry;
        }
    }

    return nearestIfOutside ? nearest : null;
}

private bool TryDragCells(PointerEventArgs e, BlockEditor start)
{
    if (TableCellOf(start.Node) is not { } startCell || TableCellGrid.Of(startCell) is not { } grid)
    {
        return false;
    }

    var point = e.GetPosition(this);
    if (CellAtPoint(grid, point, nearestIfOutside: _cellDragging) is not { } target || ReferenceEquals(target, startCell) ||
        grid.RangeBetween(startCell, target) is not { } range)
    {
        if (_cellDragging)
        {
            _cellDragging = false;
            ClearCellSelection();
        }

        return false;
    }

    _cellDragging = true;
    SelectCellRange(grid, range); // НЕ SelectCellRange(grid.Table, range)
    return true;
}
```

В `AuthorView.Selection.cs` Shift-щелчок получает именно `clickedGrid` и проверяет, что якорь принадлежит ей; `SelectCellRange` вызывается с этой сеткой:

```csharp
if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && TableCellOf(editor.Node) is { } clicked &&
    TableCellGrid.Of(clicked) is { } clickedGrid)
{
    var from = _cellTable is not null ? SelectedCellEntries.FirstOrDefault()
        : CurrentNode is { } current ? TableCellOf(current) : null;
    if (from is not null && !ReferenceEquals(from, clicked) && clickedGrid.CellOf(from) is not null &&
        clickedGrid.RangeBetween(from, clicked) is { } cellRange &&
        SelectCellRange(clickedGrid, cellRange, focus: true))
    {
        e.Handled = true;
        return;
    }
}
```

В `AuthorSurfaceBase.Cells.cs` добавьте свойство и команду:

```csharp
/// <summary>Конкретная сетка текущего выделения; нужна для выбора tgroup CALS.</summary>
public virtual ITableCellGrid? SelectedCellGrid => null;

public bool MakeSelectedTableHeader()
{
    if (Document is null || CellSelection is not { } selected || SelectedCellGrid is not { } grid)
    {
        return false;
    }

    var plan = TableHeaderOperations.Plan(grid, selected.Range);
    if (plan is null)
    {
        return false;
    }

    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Msg_MakeTableHeader"));
    TableHeaderOperations.Apply(plan);
    var scope = grid is CellGrid cals ? cals.Tgroup : grid.Table;
    var after = TableCellGrid.Of(scope);
    var focus = after?.At(0, 0)?.Entry ?? after?.Cells.FirstOrDefault()?.Entry ?? selected.Table;
    CurrentNode = focus;
    Changed(FirstEditable(focus), selected.Table.Parent, selected.Table);
    if (after is not null)
    {
        ReselectCells(after, after.WholeRow(0)); // конкретная новая сетка, Table у неё остаётся внешней table
    }

    return true;
}
```

`scope` нужен только чтобы заново получить сетку `after = TableCellGrid.Of(scope)`. Вызывать `ReselectCells(tgroup, ...)` нельзя: это подменит `SelectedCells.Table` на `tgroup`. `after.WholeRow(0)` — новая шапка: и CALS, и simpletable выводят строку шапки первой строкой своей сетки.

В `AuthorSurfaceBase.Cells.cs` добавьте перегрузку выбора по сетке и переведите на неё `SelectWhole` (строку/столбец) и нашу команду:

```csharp
/// <summary>Восстановление выбора по конкретной сетке; не подменяет SelectedCells.Table на tgroup.</summary>
protected virtual void ReselectCells(ITableCellGrid grid, CellRange? range) => ReselectCells(grid.Table, range);

private bool SelectWhole(bool row)
{
    if (CurrentNode is not { } node || TableCommands.CellOf(node) is not { } cell ||
        TableCellGrid.Of(cell) is not { } grid || grid.CellOf(cell) is not { } gridCell)
    {
        return false;
    }

    ReselectCells(grid, row ? grid.WholeRow(gridCell.Row) : grid.WholeColumn(gridCell.Col));
    return true;
}
```

В `AuthorViewSurface` (`AuthorView.cs`) переопределите обе перегрузки; именно перегрузка по сетке вызывает новый API и сохраняет внешнюю `table`:

```csharp
protected override void ReselectCells(DitaNode table, DitaStudio.Core.Editing.CellRange? range)
{
    if (range is null) { _view.ClearCellSelection(); }
    else { _view.SelectCellRange(table, range.Value, focus: true); }
}

protected override void ReselectCells(ITableCellGrid grid, DitaStudio.Core.Editing.CellRange? range)
{
    if (range is null) { _view.ClearCellSelection(); }
    else { _view.SelectCellRange(grid, range.Value, focus: true); }
}
```

Так `TryDragCells`, Shift-щелчок, `SelectCurrentRow/Column` и восстановление после команды работают с одной и той же сеткой. Во всех этих случаях `_cellTable == grid.Table` — настоящая таблица, а не её `tgroup`.

В `IAuthorSurface` (`IDocumentView.cs`) добавьте `bool MakeSelectedTableHeader() => false;`, в `IDocumentView` там же — метод с тем же именем и default `false`. В `DocumentView.cs` добавьте:

```csharp
public bool MakeSelectedTableHeader() => _author.Surface.MakeSelectedTableHeader();
```

Никакого собственного `Document.IsDirty = true`: успешный `Changed` поднимает `DocumentModified`, который уже выставляет dirty в `DocumentView`. Неуспешный `Plan` возвращается до `FlushPendingEdits` и `BeforeStructuralEdit`.

- [ ] **Step 4: Убедиться, что прямой вызов проходит и отмена одна.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableHeaderTests`
Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TableHeaderTests|FullyQualifiedName~CoreTests.TableHeaderSimpleTests"`
Expected: PASS. Протяжка, Shift-щелчок и `SelectCurrentRow` от ячейки второй группы дают `SelectedCells.Table` — внешнюю `table`; после команды диапазон — строка 0 второй группы, ровно одна запись в `Descriptions`, после `PerformUndo()` XML совпадает с исходным.

- [ ] **Step 5: Зафиксировать задачу.**

```pwsh
git add src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs src/DitaStudio.Desktop/Authoring/AuthorView.Selection.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Desktop/Views/DocumentView.cs tests/DitaStudio.Desktop.Tests/TableHeaderTests.cs
git commit -m "feat: make selected table row a header through the author surface"
```

---

### Task 4: Пункт контекстного меню, ресурсы и отказы без следов

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs` — `BuildCellMenu`
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx`
- Modify: `tests/DitaStudio.Desktop.Tests/TableHeaderTests.cs`
- Test: `tests/DitaStudio.Desktop.Tests/TableHeaderTests.cs`

**Interfaces:**
- Consumes: `AuthorSurfaceBase.MakeSelectedTableHeader`, `AuthorSurfaceBase.SelectedCellGrid`, `TableHeaderOperations.Plan`, `Loc.T(string)`, `MenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent))`, `UndoStack.CanUndo`.
- Produces: в `BuildCellMenu` пункт `Loc.T("Author_MakeTableHeader")` добавляется **только** при `Plan(grid, range) is not null`, с `IsEnabled = true`. Ресурсы:
  - `Author_MakeTableHeader`: ru `Шапка таблицы`, en `Make table header`.
  - `Author_TableHeaderMade`: ru `Строка стала шапкой таблицы.`, en `The row is now the table header.`.
  - `Msg_MakeTableHeader`: ru `Шапка таблицы`, en `Make table header`.

- [ ] **Step 1: Дописать проверки меню для допустимого выбора.**

Добавьте в `TableHeaderTests` константу с CALS многострочной шапкой и helper:

```csharp
private static MenuItem? HeaderMenu(ContextMenu menu) =>
    menu.Items.OfType<MenuItem>().SingleOrDefault(item => (string?)item.Header == Loc.T("Author_MakeTableHeader"));

[AvaloniaFact]
public void Menu_OnWholeBodyRow_MakesHeader_SelectsNewHeader_AndUndoesOnce()
{
    using var s = Show(
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
        "<thead id=\"old-head\"><row id=\"h1\"><entry>H1</entry><entry>H2</entry></row>" +
        "<row id=\"h2\"><entry>H3</entry><entry>H4</entry></row></thead><tbody>" +
        "<row id=\"r1\"><entry>A1</entry><entry>A2</entry></row>" +
        "<row id=\"r2\"><entry>B1</entry><entry>B2</entry></row>" +
        "<row id=\"r3\"><entry>C1</entry><entry>C2</entry></row></tbody></tgroup></table></conbody></concept>");
    var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
    var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
    var grid = CellGrid.Of(tgroup)!;
    var chosen = s.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "r2");
    var rowIndex = grid.CellOf(chosen.ElementChildren().Single(e => e.Name == "entry"))!.Value.Row;
    Assert.True(s.Author.SelectCellRange(tgroup, grid.WholeRow(rowIndex)));
    var before = s.Document.ToXmlString();
    var item = HeaderMenu(s.Author.BuildCellMenu());
    Assert.NotNull(item);
    Assert.True(item!.IsEnabled);

    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();

    var head = tgroup.ElementChildren().Single(n => n.Name == "thead");
    var body = tgroup.ElementChildren().Single(n => n.Name == "tbody");
    Assert.Same(chosen, head.ElementChildren().Single());
    Assert.Equal("old-head", head.GetAttribute("id"));
    Assert.Equal(new[] { "h1", "h2", "r1", "r3" }, body.ElementChildren().Select(n => n.GetAttribute("id")));
    Assert.Equal(new[] { "H1", "H2", "H3", "H4", "A1", "A2", "C1", "C2" },
        body.ElementChildren().Select(n => n.InnerText));
    Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells!.Value.Range);
    Assert.Equal(new[] { "B1", "B2" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
    Assert.True(s.Document.IsDirty);
    Assert.Single(s.Descriptions);
    Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.Descriptions[0]);
    Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.View.Undo.NextUndoDescription);

    s.View.PerformUndo();
    Dispatcher.UIThread.RunJobs();
    Assert.Equal(before, s.Document.ToXmlString());
}
```

После переноса старая шапка стала первым `row` тела, поэтому порядок текста в `body` — `H1,H2,H3,H4`, затем оставшиеся тело `A1,A2` и `C1,C2`.

- [ ] **Step 2: Добавить проверки simpletable и отсутствия пункта в недопустимых состояниях.**

```csharp
[AvaloniaFact]
public void Menu_OnSimpletableRow_MakesHeader_AndMovesOldHeaderToBody()
{
    using var s = Show(
        "<concept id=\"c\"><title>Т</title><conbody><simpletable id=\"st\">" +
        "<sthead id=\"head\"><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
        "<strow id=\"r1\"><stentry>A</stentry><stentry>B</stentry></strow>" +
        "<strow id=\"r2\"><stentry>C</stentry><stentry>D</stentry></strow></simpletable></conbody></concept>");
    var table = s.Document.Root.Descendants().Single(n => n.Name == "simpletable");
    var grid = TableCellGrid.Of(table)!;
    var chosen = table.ElementChildren().Single(n => n.GetAttribute("id") == "r2");
    Assert.True(s.Author.SelectCellRange(table, grid.WholeRow(grid.CellOf(chosen.ElementChildren().First())!.Value.Row)));
    var before = s.Document.ToXmlString();
    var item = HeaderMenu(s.Author.BuildCellMenu());
    Assert.NotNull(item);

    item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();

    var head = table.ElementChildren().Single(n => n.Name == "sthead");
    Assert.Equal("head", head.GetAttribute("id"));
    Assert.Equal(new[] { "C", "D" }, head.ElementChildren().Select(n => n.InnerText));
    var body = table.ElementChildren().Where(n => n.Name == "strow").ToList();
    Assert.Equal(new[] { "H1", "H2", "A", "B" },
        body.SelectMany(n => n.ElementChildren()).Select(n => n.InnerText));
    Assert.Equal(new[] { "C", "D" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
    Assert.True(s.Document.IsDirty);
    Assert.Single(s.Descriptions);
    s.View.PerformUndo();
    Dispatcher.UIThread.RunJobs();
    Assert.Equal(before, s.Document.ToXmlString());
}

[AvaloniaFact]
public void InvalidSelections_HaveNoMenuItem_AndDoNotChangeDocUndoOrDirty()
{
    static void AssertRejected(Session s, DitaNode scope, CellRange range)
    {
        Assert.True(s.Author.SelectCellRange(scope, range));
        var selected = s.Author.SelectedCells!.Value;
        var selectedEntries = s.Author.SelectedCellEntries.ToList();
        var before = s.Document.ToXmlString();
        Assert.Null(HeaderMenu(s.Author.BuildCellMenu()));
        Assert.False(s.Author.Surface.MakeSelectedTableHeader());
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
        Assert.False(s.Document.IsDirty);
        Assert.False(s.View.Undo.CanUndo);
        Assert.Empty(s.Descriptions);
        Assert.Same(selected.Table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(selected.Range, s.Author.SelectedCells.Value.Range);
        Assert.Equal(selectedEntries, s.Author.SelectedCellEntries);
    }

    const string cals = "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><thead><row><entry>H1</entry><entry>H2</entry></row></thead><tbody>" +
        "<row><entry>A1</entry><entry>A2</entry></row><row><entry>B1</entry><entry>B2</entry></row></tbody></tgroup></table></conbody></concept>";
    using (var s = Show(cals))
    {
        var tgroup = s.Document.Root.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        AssertRejected(s, tgroup, new CellRange(1, 1, 0, 0)); // часть строки
        AssertRejected(s, tgroup, new CellRange(1, 2, 0, 1)); // две строки
        AssertRejected(s, tgroup, grid.WholeRow(0));          // уже шапка
    }

    using (var s = Show(
        "<concept id=\"c\"><title>Т</title><conbody><simpletable><strow><stentry>ONLY</stentry></strow></simpletable></conbody></concept>"))
    {
        var table = s.Document.Root.Descendants().Single(n => n.Name == "simpletable");
        var grid = TableCellGrid.Of(table)!;
        AssertRejected(s, table, grid.WholeRow(0));           // после операции тело пустое
    }

    using (var s = Show(
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry morerows=\"1\">A</entry><entry>B</entry></row><row><entry>C</entry></row>" +
        "</tbody></tgroup></table></conbody></concept>"))
    {
        var tgroup = s.Document.Root.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        AssertRejected(s, tgroup, new CellRange(0, 0, 0, 1)); // начало вертикального объединения
        AssertRejected(s, tgroup, new CellRange(1, 1, 0, 1)); // продолжение
    }
}
```

- [ ] **Step 3: Запустить проверки меню и увидеть отсутствие пункта.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableHeaderTests`
Expected: FAIL: `HeaderMenu(...)` возвращает `null`; команда поверхности уже проходит, меню ещё не добавлено.

- [ ] **Step 4: Добавить пункт меню и ресурсы.**

В `BuildCellMenu` берите сетку из сохранённого выделения, а не из `TableCellGrid.Of(s.Table)`:

```csharp
var selection = SelectedCells;
var grid = selection is not null ? SelectedCellGrid : null;
var range = grid is not null && selection is { } sel ? grid.Expand(sel.Range) : default;
var canMakeHeader = grid is not null && TableHeaderOperations.Plan(grid, range) is not null;
```

В списке команд, которые идут после строк/столбцов/объединения и до завершающего разделителя выбора строки/столбца, условно добавьте пункт. Не создавайте отключённый пункт: по спецификации при недопустимом выделении его нет.

```csharp
if (canMakeHeader)
{
    items.Add(Item(Loc.T("Author_MakeTableHeader"), () =>
    {
        if (Surface.MakeSelectedTableHeader())
        {
            MenuStatus(Loc.T("Author_TableHeaderMade"));
        }
        else
        {
            MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
        }
    }));
}

items.Add(new Separator());
items.Add(Item(Loc.T("Menu_SelectRow"), () => Surface.SelectCurrentRow()));
items.Add(Item(Loc.T("Menu_SelectColumn"), () => Surface.SelectCurrentColumn()));
items.Add(Item(Loc.T("Author_ClearSelection"), Deselect));
```

Чтобы этот фрагмент оказался перед завершающим разделителем, собирайте начальный `items` до строк/столбцов/`Merge/Split/Equalize/Clear/Align/Valign/Borders/Product`, затем добавьте показанный блок и только потом два последних разделителя и пункты выбора/снятия. `Plan` в `BuildCellMenu` — только предпросмотр без мутации; повторный `Plan` внутри команды после нажатия снова проходит до снимка. `SelectedCellGrid` здесь важен и для CALS с несколькими `tgroup`.

В `Strings.resx`/`Strings.ru.resx` добавьте три ключа из `Interfaces`. Для `Msg_MakeTableHeader` описание совпадает с текстом команды, поэтому запись `Undo.NextUndoDescription` и `Descriptions[0]` в тестах равна `Loc.T("Msg_MakeTableHeader")`.

- [ ] **Step 5: Прогнать меню, поверхность и ресурсы.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "FullyQualifiedName~TableHeaderTests|FullyQualifiedName~TableSelectionTests"`
Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TableHeaderTests|FullyQualifiedName~CoreTests.TableHeaderSimpleTests|FullyQualifiedName~CoreTests.LocalizationTests"`
Expected: PASS. Все тесты класса `TableHeaderTests` зелёные; для недопустимых выделений пункта нет, XML/dirty/Undo не меняются.

- [ ] **Step 6: Зафиксировать задачу.**

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Desktop.Tests/TableHeaderTests.cs
git commit -m "feat: add Make table header to the cell context menu"
```

---

### Task 5: Доказательство результата через существующие HTML- и DOCX-renderers

**Files:**
- Modify: `tests/DitaStudio.Tests/TableHeaderChecks.cs` — `TableHeaderPublicationTests()`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` — `[Fact] public void TableHeaderPublicationTests() => Run(CoreChecks.TableHeaderPublicationTests);`
- Test: `tests/DitaStudio.Tests/TableHeaderChecks.cs`
- Production-файлы renderer-ов не менять.

**Interfaces:**
- Consumes: `CoreChecks.WithProject`, `CheckValidDocx`, `project.GetDocument(string)`, `DitaProject.Scan()`, `new HtmlRenderer(DitaProject).RenderTopic(DitaDocument, DitaNode)`, `new DocxPublisher(project).Publish(string, PublishOptions, string)`, `WordprocessingDocument.Open`, `W.Table`, `W.TableRow`, `W.TableRowProperties`, `W.TableHeader`.
- Produces: регрессионная проверка, что после `TableHeaderOperations` уже существующие генераторы дают `<thead>`/`<th>` в HTML и `w:tblHeader` у первой строки соответствующей таблицы в DOCX; старые заголовочные строки в теле больше не имеют признака заголовка. Новых production API нет.

- [ ] **Step 1: Добавить публикационную проверку (она обязана пройти после реализации операции, поверхности и меню).**

Добавьте в начало `TableHeaderChecks.cs` недостающие `using DitaStudio.Core.Project;`, `using DitaStudio.Core.Publishing;`, `using DitaStudio.Docx;`, `using DocumentFormat.OpenXml.Packaging;` и `using W = DocumentFormat.OpenXml.Wordprocessing;`. В примере ниже имена OpenXML указаны полностью, чтобы не зависеть от псевдонима.

```csharp
internal static void TableHeaderPublicationTests()
{
    Section("Шапка таблицы: HTML и DOCX после операции");
    const string cals = "<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
        "<thead><row><entry>OLD_CALS</entry><entry>H</entry></row></thead><tbody>" +
        "<row><entry>NEW_CALS</entry><entry>N</entry></row><row><entry>BODY_CALS</entry><entry>B</entry></row>" +
        "</tbody></tgroup></table>";
    const string simple = "<simpletable><sthead><stentry>OLD_SIMPLE</stentry><stentry>H2</stentry></sthead>" +
        "<strow><stentry>NEW_SIMPLE</stentry><stentry>N2</stentry></strow>" +
        "<strow><stentry>BODY_SIMPLE</stentry><stentry>B2</stentry></strow></simpletable>";

    WithProject(new Dictionary<string, string>
    {
        ["t.dita"] = "<topic id=\"t\"><title>Тема</title><body>" + cals + simple + "</body></topic>",
        ["m.ditamap"] = "<map><title>М</title><topicref href=\"t.dita\"/></map>"
    }, (root, project) =>
    {
        var topicPath = Path.Combine(root, "t.dita");
        var document = project.GetDocument(topicPath);
        var calsTable = document.Root.Descendants().Single(n => n.Name == "table");
        var calsGrid = CellGrid.Of(calsTable.Descendants().Single(n => n.Name == "tgroup"))!;
        var newCals = calsTable.Descendants().Single(n => n.Name == "entry" && n.InnerText == "NEW_CALS");
        var calsPlan = TableHeaderOperations.Plan(calsGrid, calsGrid.WholeRow(calsGrid.CellOf(newCals)!.Value.Row));
        Check(calsPlan is not null, "публикация CALS: план для выбранной строки есть");

        var simpleTable = document.Root.Descendants().Single(n => n.Name == "simpletable");
        var simpleGrid = TableCellGrid.Of(simpleTable)!;
        var newSimple = simpleTable.Descendants().Single(n => n.Name == "stentry" && n.InnerText == "NEW_SIMPLE");
        var simplePlan = TableHeaderOperations.Plan(simpleGrid, simpleGrid.WholeRow(simpleGrid.CellOf(newSimple)!.Value.Row));
        Check(simplePlan is not null, "публикация simpletable: план для выбранной строки есть");
        TableHeaderOperations.Apply(calsPlan!);
        TableHeaderOperations.Apply(simplePlan!);
        File.WriteAllText(topicPath, document.ToXmlString());

        var disk = new DitaProject(root);
        disk.Scan();
        var loaded = disk.GetDocument(topicPath);
        var html = new HtmlRenderer(disk).RenderTopic(loaded, loaded.Root);
        Check(System.Text.RegularExpressions.Regex.IsMatch(html,
                "<thead[^>]*>\\s*<tr[^>]*>\\s*<th[^>]*>NEW_CALS", System.Text.RegularExpressions.RegexOptions.Singleline) &&
              System.Text.RegularExpressions.Regex.IsMatch(html, "<td[^>]*>OLD_CALS") &&
              System.Text.RegularExpressions.Regex.IsMatch(html, "<td[^>]*>BODY_CALS"),
            "HTML CALS: выбранная строка стала thead/th, прежняя шапка и тело — td");
        Check(System.Text.RegularExpressions.Regex.IsMatch(html,
                "<thead[^>]*>\\s*<tr[^>]*>\\s*<th[^>]*>NEW_SIMPLE", System.Text.RegularExpressions.RegexOptions.Singleline) &&
              System.Text.RegularExpressions.Regex.IsMatch(html, "<td[^>]*>OLD_SIMPLE") &&
              System.Text.RegularExpressions.Regex.IsMatch(html, "<td[^>]*>BODY_SIMPLE"),
            "HTML simpletable: выбранная строка стала sthead/th, прежняя шапка — тело/td");

        var docx = Path.Combine(root, "header.docx");
        new DocxPublisher(disk).Publish(Path.Combine(root, "m.ditamap"),
            new PublishOptions { Language = "ru" }, docx);
        CheckValidDocx(docx, "шапка CALS и simpletable после операции");
        using var file = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(docx, false);
        var tables = file.MainDocumentPart!.Document.Body!.Descendants<DocumentFormat.OpenXml.Wordprocessing.Table>().ToList();
        foreach (var marker in new[] { "NEW_CALS", "NEW_SIMPLE" })
        {
            var table = tables.Single(t => t.InnerText.Contains(marker));
            var rows = table.Elements<DocumentFormat.OpenXml.Wordprocessing.TableRow>().ToList();
            Check(rows[0].InnerText.Contains(marker) &&
                  rows[0].TableRowProperties?.GetFirstChild<DocumentFormat.OpenXml.Wordprocessing.TableHeader>() is not null,
                $"DOCX {marker}: первая строка помечена w:tblHeader");
            var old = marker == "NEW_CALS" ? "OLD_CALS" : "OLD_SIMPLE";
            Check(rows.Skip(1).Any(r => r.InnerText.Contains(old) &&
                      r.TableRowProperties?.GetFirstChild<DocumentFormat.OpenXml.Wordprocessing.TableHeader>() is null),
                $"DOCX {marker}: прежняя шапка стала строкой тела без w:tblHeader");
        }
    });
}
```

- [ ] **Step 2: Запустить и проверить, что это именно регрессия существующих renderer-ов.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableHeaderPublicationTests`
Expected: PASS. Если тест падает, чинить перенос/модель в `TableHeaderOperations`, а не добавлять renderer-правила: `HtmlRenderer.Tables` и `DocxRenderer.Tables` уже различают шапку по `thead`/`sthead`. Слабые проверки на `Contains("NEW_CALS")` заменять нельзя: обязательны позиция или `TableHeader`.

- [ ] **Step 3: Прогнать табличные renderer-проверки.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TableHeaderPublicationTests|FullyQualifiedName~CoreTests.TableProductPublicationTests|FullyQualifiedName~CoreTests.HtmlRendererMiscTests|FullyQualifiedName~CoreTests.TableCssTests"`
Expected: PASS.

- [ ] **Step 4: Зафиксировать задачу.**

```pwsh
git add tests/DitaStudio.Tests/TableHeaderChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "test: verify table headers in HTML and DOCX output"
```

---

### Task 6: Пользовательское описание и финальные ворота только по этому потоку

**Files:**
- Modify: `USAGE.md` — табличные действия «Автора», рядом с описанием меню выделенных ячеек
- Modify: `samples/DitaStudioGuide/tasks/tables.dita`
- Modify: `samples/DitaStudioBeginnerGuide/tasks/lesson-table.dita`
- Test: существующие `CoreTests.SampleProjectsTests`, `CoreTests.LocalizationTests`, `CoreTests.TableHeaderTests`, `CoreTests.TableHeaderSimpleTests`, `CoreTests.TableHeaderPublicationTests`, `TableHeaderTests`

**Interfaces:**
- Consumes: названия команд `Author_MakeTableHeader`/`Msg_MakeTableHeader`, правила выбора и результат готовой операции, поверхности и меню.
- Produces: пользовательский текст без обещаний удаления шапки, `properties`/`choicetable` или `@rowheader`.

- [ ] **Step 1: Дополнить руководство и справочник пользователя.**

В `USAGE.md`, в разделе «Выделение ячеек мышью» после абзаца о меню выделенных ячеек, добавьте:

> **Шапка таблицы.** Выделите мышью всю строку тела CALS-таблицы или `simpletable` (необязательно одну ячейку; допускается горизонтальное объединение внутри строки), откройте меню правой кнопкой → «Шапка таблицы». Выбранная строка станет единственной строкой шапки, а прежние строки/ячейки шапки перейдут в начало тела в прежнем порядке. Свойства и `id` прежней шапки сохраняются, текст и оформление ячеек не пересобираются. Команда доступна только для обычных `table` и `simpletable`, только для полной строки тела; часть строки, несколько строк, строка шапки, вертикально объединённая строка и пустое после операции тело отклоняются без изменения документа. Выделение останется на новой строке шапки; отмена возвращает таблицу одним шагом. HTML/PDF/DOCX выводят её как прежнюю шапку.

В `samples/DitaStudioGuide/tasks/tables.dita` и `samples/DitaStudioBeginnerGuide/tasks/lesson-table.dita` добавьте один шаг/пункт с тем же смыслом: сначала выделить всю строку тела, затем правая кнопка → «Шапка таблицы», прежняя шапка уходит в тело, откат один. Не добавляйте примеры удаления шапки или работы со свойствами/выбором.

- [ ] **Step 2: Прогнать документационные образцы и локализацию.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.SampleProjectsTests|FullyQualifiedName~CoreTests.LocalizationTests"`
Expected: PASS: новые XML-примеры допустимы, ключи перевода присутствуют в обоих языках.

- [ ] **Step 3: Прогнать весь набор проверок этого потока и вручную повторить сценарий на копии демо-проекта.**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TableHeaderTests|FullyQualifiedName~CoreTests.TableHeaderSimpleTests|FullyQualifiedName~CoreTests.TableHeaderPublicationTests"`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableHeaderTests`
Expected: PASS.

В копии проекта `samples\GuideSample` откройте «Автор», создайте CALS-таблицу и `simpletable`, выделите среднюю строку тела, проверьте: пункт есть только на полной строке; после команды выбранная строка видна как шапка, прежняя шапка — в начале тела; выделение стоит на новой шапке; один `Ctrl+Z` возвращает всё; повторный `Ctrl+Y` возвращает результат. Повторите отказ на части строки и на последней строке без прежней шапки: XML в исходнике, dirty-звёздочка и история отмены не меняются. Проверьте HTML-предпросмотр и DOCX для обеих таблиц: новая шапка выделена как шапка. Файлы проекта при ручной проверке не сохраняйте.

- [ ] **Step 4: Зафиксировать документацию.**

```pwsh
git add USAGE.md samples/DitaStudioGuide/tasks/tables.dita samples/DitaStudioBeginnerGuide/tasks/lesson-table.dita
git commit -m "docs: describe making a table row the header"
```
