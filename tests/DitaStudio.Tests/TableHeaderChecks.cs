using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Core.Validation;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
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
            var calsPlan = TableHeaderOperations.Plan(calsGrid, calsGrid.WholeRow(calsGrid.CellOf(newCals)!.Row));
            Check(calsPlan is not null, "публикация CALS: план для выбранной строки есть");

            var simpleTable = document.Root.Descendants().Single(n => n.Name == "simpletable");
            var simpleGrid = TableCellGrid.Of(simpleTable)!;
            var newSimple = simpleTable.Descendants().Single(n => n.Name == "stentry" && n.InnerText == "NEW_SIMPLE");
            var simplePlan = TableHeaderOperations.Plan(simpleGrid, simpleGrid.WholeRow(simpleGrid.CellOf(newSimple)!.Row));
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
            var rowIndex = orderGrid.CellOf(firstCell)!.Row;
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
        Check(ApplyTableHeader(grid, grid.WholeRow(grid.CellOf(b1)!.Row)) && ErrorCount(headed) == 0,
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

        Section("Шапка таблицы: посторонние ошибки документа не прячут команду");
        var unrelated = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<p><unknownElement>Ошибка в соседнем абзаце</unknownElement></p>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row><entry>A1</entry><entry>A2</entry></row><row><entry>B1</entry><entry>B2</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var unrelatedTable = unrelated.Root.Descendants().Single(n => n.Name == "table");
        var unrelatedGrid = CellGrid.Of(unrelatedTable.Descendants().Single(n => n.Name == "tgroup"))!;
        Check(ErrorCount(unrelated) > 0, "до операции в документе есть ошибка вне таблицы");
        Check(ApplyTableHeader(unrelatedGrid, unrelatedGrid.WholeRow(1)) && ErrorCount(unrelated) > 0,
            "команда доступна при посторонней ошибке; сама ошибка остаётся, новая не появляется");

        var duplicateIds = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
            "<thead><row id=\"dup\"><entry>H1</entry><entry>H2</entry></row></thead><tbody>" +
            "<row id=\"chosen\" product=\"Альфа\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"other\"><entry>B1</entry><entry>B2</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var duplicateTable = duplicateIds.Root.Descendants().Single(n => n.Name == "table");
        var duplicateGrid = CellGrid.Of(duplicateTable.Descendants().Single(n => n.Name == "tgroup"))!;
        var duplicateChosen = duplicateTable.Descendants().Single(n => n.GetAttribute("id") == "chosen");
        duplicateChosen.SetAttribute("id", "dup");
        Check(ErrorCount(duplicateIds) > 0, "дублирующиеся id строк уже дают ошибку до операции");
        Check(TableHeaderOperations.Plan(duplicateGrid,
                duplicateGrid.WholeRow(duplicateGrid.CellOf(duplicateChosen.FirstElement("entry")!)!.Row)) is not null,
            "старая ошибка дублирующегося id не прячет шапку: после переноса она на другой строке, но новых ошибок нет");

        // Обратная сторона сравнения: ошибка, которую создаёт сам перенос, по-прежнему отклоняет план.
        var builtinHead = DitaCatalog.Builtin.Get("sthead")!;
        var strictHead = new ElementDef("sthead", builtinHead.ClassAttr, builtinHead.Display,
            "(stentry stentry stentry)", builtinHead.Attributes, builtinHead.Description);
        DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { strictHead }));
        try
        {
            var strictDoc = DitaDocument.Parse(
                "<concept id=\"c\"><title>Т</title><conbody><simpletable>" +
                "<strow><stentry>A</stentry><stentry>B</stentry></strow>" +
                "<strow><stentry>C</stentry><stentry>D</stentry></strow>" +
                "</simpletable></conbody></concept>");
            var strictTable = strictDoc.Root.Descendants().Single(n => n.Name == "simpletable");
            var strictGrid = TableCellGrid.Of(strictTable)!;
            var strictBefore = strictDoc.ToXmlString();
            Check(ErrorCount(strictDoc) == 0, "исходный документ со строгим sthead допустим без шапки");
            Check(TableHeaderOperations.Plan(strictGrid, strictGrid.WholeRow(0)) is null &&
                  strictDoc.ToXmlString() == strictBefore,
                "новая ошибка от самого переноса (sthead не той длины) отклоняет план без изменения документа");
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }
}
