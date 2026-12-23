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
            var chosenClass = chosen.GetAttribute("outputclass");
            var rowIndex = grid.CellOf(chosen.FirstElement("entry")!)!.Row;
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
                  chosen.GetAttribute("outputclass") == chosenClass &&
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
            var rowIndex = grid.CellOf(chosen.FirstElement("entry")!)!.Row;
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
        Check(ApplyTableHeader(oneGrid, oneGrid.WholeRow(oneGrid.CellOf(chosenOne.FirstElement("entry")!)!.Row)) &&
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
        Check(ApplyTableHeader(secondGrid, secondGrid.WholeRow(secondGrid.CellOf(secondCell)!.Row)) &&
              new DitaDocument(tgroups[0].CloneDeep()).ToXmlString() == firstBefore &&
              ReferenceEquals(secondRow.Parent?.Parent, tgroups[1]) && secondRow.Parent?.Name == "thead" &&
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
        var pRow = pGrid.CellOf(partial.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "B1"))!.Row;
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

        // Последняя физическая строка: положительный morerows ограничен сеткой до RowSpan==1,
        // но перенос в шапку всё равно недопустим — объединение накрыло бы прежние строки шапки в теле.
        var clamped = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
            "<thead><row id=\"old-head\"><entry>H1</entry><entry>H2</entry></row></thead>" +
            "<tbody><row id=\"keep\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"last-span\"><entry morerows=\"1\">B1</entry><entry>B2</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var cGrid = CellGrid.Of(clamped.Root.Descendants().Single(n => n.Name == "tgroup"))!;
        var cRow = clamped.Root.Descendants().Single(n => n.GetAttribute("id") == "last-span");
        var cCell = cRow.FirstElement("entry")!;
        Check(cGrid.CellOf(cCell) is { RowSpan: 1, Row: 2 },
            "ограниченный сеткой morerows: последняя строка имеет RowSpan==1");
        Rejected(clamped, cGrid, cGrid.WholeRow(cGrid.CellOf(cCell)!.Row),
            "последняя строка с morerows=\"1\" отклоняется, даже если RowSpan ограничен одной строкой");
    }
}
