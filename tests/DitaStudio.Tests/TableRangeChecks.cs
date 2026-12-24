using System.Globalization;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

// Д10: сетка CALS-таблицы, диапазон ячеек и действия над ним (строки, столбцы, объединение, очистка, выравнивание).
internal static partial class CoreChecks
{
    private static DitaDocument GridTopic(int bodyRows = 3, int columns = 4)
    {
        var colspecs = string.Concat(Enumerable.Range(1, columns).Select(c => $"<colspec colname=\"c{c}\" colnum=\"{c}\"/>"));
        string Row(int r) => "<row>" + string.Concat(Enumerable.Range(1, columns).Select(c => $"<entry>r{r}c{c}</entry>")) + "</row>";
        return DitaDocument.Parse($"<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"{columns}\">{colspecs}" +
                                  $"<thead>{Row(0)}</thead><tbody>{string.Concat(Enumerable.Range(1, bodyRows).Select(Row))}</tbody></tgroup></table></conbody></concept>");
    }

    private static string CellText(CellGrid grid, int row, int column) => grid.At(row, column)?.Entry.InnerText ?? "—";

    private static int ErrorCount(DitaDocument document) =>
        new DitaValidator { CheckStyleRules = false }.Validate(document).Count(i => i.Severity == IssueSeverity.Error);

    private static double StarWeight(string? width) =>
        double.TryParse((width ?? string.Empty).TrimEnd('*'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    private static double[] CalsWidthPercents(DitaNode table) =>
        table.Descendants().Where(n => n.Name == "colspec").Select(n => StarWeight(n.GetAttribute("colwidth"))).ToArray();

    private static double[] SimpleWidthPercents(DitaNode table) =>
        (table.GetAttribute("relcolwidth") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(StarWeight).ToArray();

    internal static void TableRangeTests()
    {
        Section("Выделение ячеек таблицы: сетка и действия над диапазоном");

        // Сетка: 4 строки (шапка + 3) × 4 столбца.
        var document = GridTopic();
        var tgroup = document.Root.DescendantsAndSelf().First(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        Check(grid.Rows == 4 && grid.Columns == 4 && grid.Cells.Count == 16 && CellText(grid, 2, 2) == "r2c3", "сетка: 4 строки × 4 столбца, 16 ячеек, ячейка (2;2) — r2c3");
        Check(CellGrid.Of(grid.At(1, 1)!.Entry)!.Cells.Count == 16 && CellGrid.Of(tgroup.Parent!)!.Cells.Count == 16, "сетку можно получить от ячейки, tgroup и таблицы");
        var range = grid.RangeBetween(grid.At(2, 2)!.Entry, grid.At(1, 1)!.Entry)!.Value;
        Check(range == new CellRange(1, 2, 1, 2) && grid.CellsIn(range).Count == 4 && range.Rows == 2 && range.Columns == 2, "прямоугольник между двумя ячейками (в любом порядке) — 2×2, четыре ячейки");
        Check(grid.WholeRow(1) == new CellRange(1, 1, 0, 3) && grid.WholeColumn(2) == new CellRange(0, 3, 2, 2) && grid.WholeTable == new CellRange(0, 3, 0, 3), "строка, столбец и вся таблица");

        // Объединение 2×2 в теле: содержимое в левой верхней, остальные ячейки ушли, документ допустим.
        Check(TableRanges.CanMerge(tgroup, range), "объединение 2×2 возможно");
        var merged = TableRanges.Merge(tgroup, range)!;
        var after = CellGrid.Of(tgroup)!;
        Check(merged.GetAttribute("namest") == "c2" && merged.GetAttribute("nameend") == "c3" && merged.GetAttribute("morerows") == "1", "объединённая ячейка: namest/nameend и morerows");
        Check(after.At(2, 2) is { } cell && ReferenceEquals(cell.Entry, merged) && cell.RowSpan == 2 && cell.ColSpan == 2, "на сетке ячейка занимает 2×2");
        Check(merged.InnerText.Contains("r1c2") && merged.InnerText.Contains("r2c3") && after.Cells.Count == 13, "содержимое всех четырёх ячеек собрано в одной; ячеек стало 13");
        Check(ErrorCount(document) == 0, "документ после объединения допустим");

        // Прямоугольник, задевающий объединённую ячейку, расширяется до неё целиком.
        var grown = after.RangeBetween(after.At(1, 0)!.Entry, after.At(1, 1)!.Entry)!.Value; // (1;0)–(1;1): вторая — объединённая
        Check(grown == new CellRange(1, 2, 0, 2), $"выделение, задевшее объединённую ячейку, расширяется до неё целиком ({grown})");

        // Нельзя: одна ячейка, через границу шапки и тела, опустошив строку.
        var fresh = GridTopic();
        var fg = fresh.Root.DescendantsAndSelf().First(n => n.Name == "tgroup");
        var fgrid = CellGrid.Of(fg)!;
        Check(!TableRanges.CanMerge(fg, new CellRange(1, 1, 1, 1)), "одну ячейку не объединить");
        Check(!TableRanges.CanMerge(fg, new CellRange(0, 1, 0, 1)) && TableRanges.Merge(fg, new CellRange(0, 1, 0, 1)) is null, "через границу шапки и тела нельзя (morerows не переходит секцию)");
        Check(!TableRanges.CanMerge(fg, new CellRange(1, 2, 0, 3)), "две строки целиком нельзя: у строки CALS должна остаться хотя бы одна ячейка");
        Check(TableRanges.CanMerge(fg, new CellRange(1, 1, 0, 3)) && TableRanges.Merge(fg, new CellRange(1, 1, 0, 3)) is { } wholeRow &&
              wholeRow.GetAttribute("namest") == "c1" && wholeRow.GetAttribute("nameend") == "c4" && wholeRow.GetAttribute("morerows") is null && ErrorCount(fresh) == 0,
            "строку целиком можно объединить в одну ячейку на всю ширину");

        // Строки: вставка выше и ниже (столько, сколько выделено), удаление.
        var d2 = GridTopic();
        var g2 = d2.Root.DescendantsAndSelf().First(n => n.Name == "tgroup");
        Check(TableRanges.InsertRows(g2, new CellRange(1, 2, 0, 3), above: true) == 2 && CellGrid.Of(g2)!.Rows == 6 && CellText(CellGrid.Of(g2)!, 3, 0) == "r1c1",
            "две выделенные строки → две новые строки выше, прежние сдвинулись");
        Check(TableRanges.InsertRows(g2, new CellRange(3, 3, 0, 3), above: false) == 1 && CellGrid.Of(g2)!.Rows == 7, "одна строка ниже — одна новая");
        Check(TableRanges.DeleteRows(g2, new CellRange(1, 2, 0, 3)) == 2 && CellGrid.Of(g2)!.Rows == 5 && ErrorCount(d2) == 0, "удаление двух строк, документ допустим");

        // Столбцы.
        var d3 = GridTopic();
        var g3 = d3.Root.DescendantsAndSelf().First(n => n.Name == "tgroup");
        Check(TableRanges.InsertColumns(g3, new CellRange(0, 3, 1, 2), left: false) == 2 && CellGrid.Of(g3)!.Columns == 6 && CellText(CellGrid.Of(g3)!, 1, 5) == "r1c4",
            "два выделенных столбца → два новых справа");
        Check(TableRanges.DeleteColumns(g3, new CellRange(0, 3, 1, 2)) == 2 && CellGrid.Of(g3)!.Columns == 4 && CellText(CellGrid.Of(g3)!, 1, 1) is "" or "—" or { Length: >= 0 } &&
              ErrorCount(d3) == 0, "удаление двух столбцов, документ допустим");

        // Очистка и выравнивание.
        var d4 = GridTopic();
        var g4 = CellGrid.Of(d4.Root.DescendantsAndSelf().First(n => n.Name == "tgroup"))!;
        var entries = g4.CellsIn(new CellRange(1, 2, 0, 1)).Select(c => c.Entry).ToList();
        TableRanges.SetAlign(entries, "center");
        Check(entries.All(e => e.GetAttribute("align") == "center"), "выравнивание по центру у всех выделенных ячеек");
        TableRanges.SetAlign(entries, null);
        Check(entries.All(e => e.GetAttribute("align") is null), "снятие выравнивания");
        TableRanges.Clear(entries);
        Check(entries.All(e => e.Children.Count == 0) && g4.Cells.Count == 16 && ErrorCount(d4) == 0, "очистка: содержимое ушло, ячейки на месте");

        // Simpletable (и специализации): общая сетка выделения — как у CALS, но без объединений.
        var simple = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable>" +
            "<sthead><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
            "<strow><stentry>A</stentry><stentry>B</stentry></strow>" +
            "<strow><stentry>C</stentry><stentry>D</stentry></strow>" +
            "</simpletable></conbody></concept>");
        var stable = simple.Root.Descendants().Single(n => n.Name == "simpletable");
        var sgrid = TableCellGrid.Of(stable)!;
        Check(sgrid.Rows == 3 && sgrid.Columns == 2, "simpletable имеет сетку 3×2");
        Check(sgrid.Cells.Count == 6 && ReferenceEquals(sgrid.Table, stable), "simpletable: шесть ячеек, Table — сам элемент");
        Check(sgrid.At(0, 0)?.Entry.InnerText == "H1" && sgrid.At(2, 1)?.Entry.InnerText == "D",
            "заголовок и тело simpletable занимают свои места");
        Check(sgrid.At(0, 0) is { RowNode.Name: "sthead" } && sgrid.At(1, 0) is { RowNode.Name: "strow" },
            "строка шапки — sthead, строки тела — strow");
        Check(sgrid.CellsIn(new CellRange(1, 1, 0, 1)).Count == 2 &&
              sgrid.CellsIn(new CellRange(1, 1, 0, 1)).Select(c => c.Entry.InnerText).SequenceEqual(new[] { "A", "B" }),
            "диапазон simpletable — две ячейки тела по порядку");
        Check(sgrid.WholeColumn(1) == new CellRange(0, 2, 1, 1) && sgrid.WholeRow(0) == new CellRange(0, 0, 0, 1),
            "целый столбец и строка simpletable считаются как у CALS");
        Check(sgrid.RangeBetween(sgrid.At(0, 0)!.Entry, sgrid.At(2, 1)!.Entry) == new CellRange(0, 2, 0, 1) &&
              sgrid.Expand(new CellRange(1, 1, 0, 0)) == new CellRange(1, 1, 0, 0),
            "RangeBetween по координатам ячеек; Expand возвращает тот же диапазон");
        Check(TableCellGrid.Of(sgrid.At(1, 0)!.Entry) is { } byCell && byCell.Rows == 3 && byCell.Columns == 2,
            "сетку simpletable можно получить от ячейки");
        Check(TableCellGrid.Of(simple.Root.FirstElement("title")!) is null, "не-таблица не даёт сетку");

        // properties: специализация simpletable — ячейки proptype/propvalue/propdesc.
        var props = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><properties>" +
            "<prophead><proptypehd>Тип</proptypehd><propvaluehd>Значение</propvaluehd><propdeschd>Описание</propdeschd></prophead>" +
            "<property><proptype>alpha</proptype><propvalue>1</propvalue><propdesc>первый</propdesc></property>" +
            "</properties></conbody></concept>");
        var ptable = props.Root.Descendants().Single(n => n.Name == "properties");
        var pgrid = TableCellGrid.Of(ptable)!;
        Check(pgrid.Rows == 2 && pgrid.Columns == 3 && pgrid.At(1, 2)?.Entry.InnerText == "первый",
            "properties: шапка и строка, ячейка (1;2) — «первый»");

        // Вложенная CALS-таблица внутри ячейки simpletable: фабрика отдаёт ближайшую таблицу, а не внешнюю простую.
        var nested = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable>" +
            "<strow><stentry>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row><entry>x1</entry><entry>x2</entry></row>" +
            "<row><entry>x3</entry><entry>x4</entry></row>" +
            "</tbody></tgroup></table>" +
            "</stentry><stentry>outer</stentry></strow>" +
            "</simpletable></conbody></concept>");
        var nSimple = nested.Root.Descendants().Single(n => n.Name == "simpletable");
        var nTable = nested.Root.Descendants().Single(n => n.Name == "table");
        var nEntry = nested.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "x4");
        var innerGrid = TableCellGrid.Of(nEntry);
        Check(innerGrid is CellGrid && ReferenceEquals(innerGrid.Table, nTable),
            "вложенная CALS внутри simpletable: фабрика даёт CALS-сетку ближайшей таблицы");
        Check(innerGrid is { Rows: 2, Columns: 2 } && ReferenceEquals(innerGrid.At(1, 1)?.Entry, nEntry) &&
              innerGrid.CellOf(nEntry) is { Row: 1, Col: 1 },
            "сетка вложенной CALS-таблицы 2×2, ячейка x4 — (1;1)");
        var outerCell = nTable.Parent;
        while (outerCell is not null && outerCell.Name != "stentry")
        {
            outerCell = outerCell.Parent;
        }
        var outerGrid = TableCellGrid.Of(outerCell!);
        Check(TableCellGrid.Of(nTable) is { } fromTable && ReferenceEquals(fromTable.Table, nTable) &&
              TableCellGrid.Of(nEntry.Parent!) is { } fromRow && ReferenceEquals(fromRow.Table, nTable),
            "вложенная CALS-сетка находится от самой таблицы и от строки");
        Check(outerGrid is SimpleCellGrid && ReferenceEquals(outerGrid.Table, nSimple) && outerGrid.Rows == 1 && outerGrid.Columns == 2,
            "внешняя simpletable по-прежнему даёт свою простую сетку 1×2");
        Check(innerGrid is not null && outerGrid is not null && !ReferenceEquals(innerGrid.Table, outerGrid.Table),
            "у вложенной CALS и внешней simpletable разные таблицы-владельцы");

        // Обратная вложенность: simpletable внутри ячейки CALS — ближайшая простая таблица, а не внешняя CALS.
        var reverse = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row><entry>" +
            "<simpletable><strow><stentry>s1</stentry><stentry>s2</stentry></strow></simpletable>" +
            "</entry></row></tbody></tgroup></table></conbody></concept>");
        var outerTable = reverse.Root.Descendants().Single(n => n.Name == "table");
        var innerSimple = reverse.Root.Descendants().Single(n => n.Name == "simpletable");
        var innerSimpleEntry = innerSimple.Descendants().Single(n => n.Name == "stentry" && n.InnerText == "s2");
        var nearestSimple = TableCellGrid.Of(innerSimpleEntry);
        Check(nearestSimple is SimpleCellGrid && ReferenceEquals(nearestSimple.Table, innerSimple) && nearestSimple.Columns == 2,
            "simpletable внутри CALS: фабрика отдаёт ближайшую простую таблицу");
        var outerCals = TableCellGrid.Of(outerTable);
        Check(outerCals is CellGrid && ReferenceEquals(outerCals.Table, outerTable) && outerCals.Rows == 1 && outerCals.Columns == 1,
            "внешняя CALS-таблица по-прежнему даёт свою CALS-сетку");
        Check(CellGrid.Of(innerSimple) is null && CellGrid.Of(innerSimpleEntry) is null,
            "CellGrid.Of не переходит от simpletable к внешней CALS-таблице");
        Check(CellGrid.Of(outerTable) is { } outerByCals && ReferenceEquals(outerByCals.Table, outerTable),
            "CellGrid.Of от внешней CALS-таблицы по-прежнему даёт её сетку");

        // Равные доли выделенных колонок (CALS): выделены средние колонки 1..2 (по 0), их сумма 30 % + 20 % = 50 %,
        // значит обе получают по 25 %, крайние невыделенные сохраняют прежние 10 % и 40 %.
        var equalDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table frame=\"topbot\" outputclass=\"tbl\"><tgroup cols=\"4\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
            "<colspec colname=\"c3\" colwidth=\"2*\"/><colspec colname=\"c4\" colwidth=\"4*\"/>" +
            "<tbody><row outputclass=\"row-height-12mm\"><entry align=\"center\" outputclass=\"cell-a\" product=\"p1\">a</entry>" +
            "<entry>b</entry><entry>c</entry><entry>d</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var equalTable = equalDoc.Root.Descendants().Single(n => n.Name == "table");
        Check(TableColumnLayoutOperations.CanEqualize(equalTable, new CellRange(0, 0, 1, 2)),
            "две соседние колонки CALS можно выровнять");
        Check(!TableColumnLayoutOperations.CanEqualize(equalTable, new CellRange(0, 0, 1, 1)),
            "одну колонку CALS выровнять нельзя");
        Check(TableColumnLayoutOperations.Equalize(equalTable, new CellRange(0, 0, 1, 2)),
            "операция выравнивания CALS сообщила об изменении");
        var equalWidths = equalTable.Descendants().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colwidth")!).ToArray();
        Check(equalWidths[0] == "10*" && equalWidths[3] == "40*",
            "крайние невыделенные доли CALS сохранили прежние 10 % и 40 %");
        Check(Math.Abs(StarWeight(equalWidths[1]) - 25) < 0.01 && Math.Abs(StarWeight(equalWidths[2]) - 25) < 0.01 &&
              StarWeight(equalWidths[1]) + StarWeight(equalWidths[2]) > 49.99,
            $"выделенные колонки CALS получили равные доли внутри прежней суммы 50 %: {string.Join(" ", equalWidths)}");
        Check(equalDoc.Root.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText).SequenceEqual(new[] { "a", "b", "c", "d" }),
            "выравнивание CALS не тронуло текст ячеек");
        var equalRow = equalTable.Descendants().First(n => n.Name == "row");
        var equalFirstEntry = equalTable.Descendants().First(n => n.Name == "entry");
        Check(equalTable.GetAttribute("frame") == "topbot" && equalTable.GetAttribute("outputclass") == "tbl" &&
              equalRow.GetAttribute("outputclass") == "row-height-12mm" && equalFirstEntry.GetAttribute("align") == "center" &&
              equalFirstEntry.GetAttribute("outputclass") == "cell-a" && equalFirstEntry.GetAttribute("product") == "p1",
            "выравнивание CALS не тронуло границы таблицы, высоту строки, оформление и product ячеек");
        Check(ErrorCount(equalDoc) == 0, "документ CALS после выравнивания допустим");

        // Одна колонка: false и ни одного изменения XML.
        var oneColumnDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
            "<colspec colname=\"c3\" colwidth=\"2*\"/><colspec colname=\"c4\" colwidth=\"4*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var oneColumnTable = oneColumnDoc.Root.Descendants().Single(n => n.Name == "table");
        var oneColumnBefore = oneColumnDoc.ToXmlString();
        Check(!TableColumnLayoutOperations.CanEqualize(oneColumnTable, new CellRange(0, 0, 2, 2)) &&
              !TableColumnLayoutOperations.Equalize(oneColumnTable, new CellRange(0, 0, 2, 2)) &&
              oneColumnDoc.ToXmlString() == oneColumnBefore,
            "одна колонка: CanEqualize=false, Equalize=false, XML не изменился");
        Check(!TableColumnLayoutOperations.Equalize(oneColumnTable, new CellRange(0, 0, 3, 2)) &&
              oneColumnDoc.ToXmlString() == oneColumnBefore,
            "пустой диапазон колонок: Equalize=false, XML не изменился");

        // CALS без colspec: раскладка становится равными долями всех колонок, colspec создаются с уникальными именами.
        var noSpecDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\"><tbody>" +
            "<row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var noSpecTable = noSpecDoc.Root.Descendants().Single(n => n.Name == "table");
        Check(TableColumnLayoutOperations.CanEqualize(noSpecTable, new CellRange(0, 0, 1, 2)),
            "CALS без colspec: две колонки можно выровнять");
        Check(TableColumnLayoutOperations.Equalize(noSpecTable, new CellRange(0, 0, 1, 2)),
            "CALS без colspec: операция сообщила об изменении");
        var createdSpecs = noSpecTable.Descendants().Where(n => n.Name == "colspec").ToList();
        var createdNames = createdSpecs.Select(n => n.GetAttribute("colname")).ToArray();
        Check(createdSpecs.Count == 4 && createdNames.All(n => !string.IsNullOrEmpty(n)) && createdNames.Distinct().Count() == 4,
            $"CALS без colspec: созданы четыре colspec с уникальными именами ({string.Join(",", createdNames)})");
        Check(createdSpecs.All(n => Math.Abs(StarWeight(n.GetAttribute("colwidth")) - 25) < 0.01),
            $"CALS без colspec: исходные равные доли всех колонок записаны как 25 %: {string.Join(" ", createdSpecs.Select(n => n.GetAttribute("colwidth")))}");
        Check(noSpecDoc.Root.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText).SequenceEqual(new[] { "a", "b", "c", "d" }),
            "CALS без colspec: текст ячеек не потерян");
        Check(ErrorCount(noSpecDoc) == 0, "документ с созданными colspec допустим");

        // CALS без colspec и выделением одной колонки: colspec не создаются, XML не меняется.
        var untouchedDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\"><tbody>" +
            "<row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var untouchedTable = untouchedDoc.Root.Descendants().Single(n => n.Name == "table");
        var untouchedBefore = untouchedDoc.ToXmlString();
        Check(!TableColumnLayoutOperations.CanEqualize(untouchedTable, new CellRange(0, 0, 1, 1)) &&
              !TableColumnLayoutOperations.Equalize(untouchedTable, new CellRange(0, 0, 1, 1)) &&
              untouchedDoc.ToXmlString() == untouchedBefore && !untouchedTable.Descendants().Any(n => n.Name == "colspec"),
            "CALS без colspec и одна колонка: false, colspec не созданы, XML не изменился");

        // simpletable relcolwidth="1* 3* 4*": выделены колонки 0..1 (12,5 % + 37,5 % = 50 %) → по 25 %, третья остаётся 50 %.
        var simpleWidthsDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable relcolwidth=\"1* 3* 4*\">" +
            "<sthead><stentry>H1</stentry><stentry>H2</stentry><stentry>H3</stentry></sthead>" +
            "<strow><stentry>a</stentry><stentry>b</stentry><stentry>c</stentry></strow>" +
            "<strow><stentry>d</stentry><stentry>e</stentry><stentry>f</stentry></strow>" +
            "</simpletable></conbody></concept>");
        var simpleWidthsTable = simpleWidthsDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        Check(TableColumnLayoutOperations.CanEqualize(simpleWidthsTable, new CellRange(0, 0, 0, 1)),
            "simpletable: две колонки можно выровнять");
        Check(!TableColumnLayoutOperations.CanEqualize(simpleWidthsTable, new CellRange(0, 0, 1, 1)),
            "simpletable: одну колонку выровнять нельзя");
        Check(TableColumnLayoutOperations.Equalize(simpleWidthsTable, new CellRange(0, 0, 0, 1)),
            "simpletable: операция сообщила об изменении");
        var simpleTokens = (simpleWidthsTable.GetAttribute("relcolwidth") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Check(simpleTokens.Length == 3 && Math.Abs(StarWeight(simpleTokens[0]) - 25) < 0.01 &&
              Math.Abs(StarWeight(simpleTokens[1]) - 25) < 0.01 && Math.Abs(StarWeight(simpleTokens[2]) - 50) < 0.01,
            $"simpletable: выделенные колонки стали равными 25 %, невыделенная осталась 50 %: {string.Join(" ", simpleTokens)}");
        Check(simpleWidthsDoc.Root.Descendants().Where(n => n.Name == "stentry").Select(n => n.InnerText)
                  .SequenceEqual(new[] { "H1", "H2", "H3", "a", "b", "c", "d", "e", "f" }),
            "simpletable: текст ячеек не потерян");
        Check(ErrorCount(simpleWidthsDoc) == 0, "документ simpletable после выравнивания допустим");

        // simpletable без relcolwidth: база — равные доли. Выделение колонок 1..2 оставляет колонку 0 нетронутой.
        var bareSimpleDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable>" +
            "<strow><stentry>a</stentry><stentry>b</stentry><stentry>c</stentry></strow>" +
            "</simpletable></conbody></concept>");
        var bareSimpleTable = bareSimpleDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        Check(TableColumnLayoutOperations.Equalize(bareSimpleTable, new CellRange(0, 0, 1, 2)) &&
              Math.Abs(StarWeight(bareSimpleTable.GetAttribute("relcolwidth")?.Split(' ')[0]) - 100d / 3) < 0.01 &&
              Math.Abs(StarWeight(bareSimpleTable.GetAttribute("relcolwidth")?.Split(' ')[1]) - 100d / 3) < 0.01 &&
              Math.Abs(StarWeight(bareSimpleTable.GetAttribute("relcolwidth")?.Split(' ')[2]) - 100d / 3) < 0.01,
            $"simpletable без relcolwidth: исходные равные доли всех колонок и после выравнивания: {bareSimpleTable.GetAttribute("relcolwidth")}");

        // Объединённая ячейка на две колонки: остаётся на месте, ширины выделенных колонок меняются, документ допустим.
        var mergedWidthDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
            "<colspec colname=\"c3\" colwidth=\"2*\"/><colspec colname=\"c4\" colwidth=\"4*\"/>" +
            "<tbody><row><entry>a</entry><entry namest=\"c2\" nameend=\"c3\">bc</entry><entry>d</entry></row>" +
            "<row><entry>x</entry><entry>y</entry><entry>z</entry><entry>w</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var mergedWidthTable = mergedWidthDoc.Root.Descendants().Single(n => n.Name == "table");
        var mergedBefore = mergedWidthDoc.Root.Descendants().Single(n => n.Name == "entry" && n.GetAttribute("namest") == "c2");
        Check(TableColumnLayoutOperations.CanEqualize(mergedWidthTable, new CellRange(0, 0, 1, 2)),
            "объединённая ячейка: выделение двух колонок можно выровнять");
        Check(TableColumnLayoutOperations.Equalize(mergedWidthTable, new CellRange(0, 0, 1, 2)),
            "объединённая ячейка: операция сообщила об изменении");
        var mergedWidths = mergedWidthTable.Descendants().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colwidth")!).ToArray();
        Check(Math.Abs(StarWeight(mergedWidths[1]) - 25) < 0.01 && Math.Abs(StarWeight(mergedWidths[2]) - 25) < 0.01 &&
              mergedWidths[0] == "10*" && mergedWidths[3] == "40*",
            $"объединённая ячейка: ширины колонок равны внутри выделения: {string.Join(" ", mergedWidths)}");
        Check(ReferenceEquals(mergedBefore, mergedWidthTable.Descendants().Single(n => n.Name == "entry" && n.GetAttribute("namest") == "c2")) &&
              mergedBefore.GetAttribute("nameend") == "c3" && mergedBefore.InnerText == "bc" &&
              TableCellGrid.Of(mergedWidthTable) is { } mergedGrid && mergedGrid.CellOf(mergedBefore) is { ColSpan: 2 },
            "объединённая ячейка осталась на месте и по-прежнему занимает две колонки");
        Check(mergedWidthTable.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText)
                  .SequenceEqual(new[] { "a", "bc", "d", "x", "y", "z", "w" }),
            "объединённая ячейка: текст и порядок ячеек не изменились");
        Check(ErrorCount(mergedWidthDoc) == 0, "документ с объединённой ячейкой после выравнивания допустим");
        Check(TableColumnLayoutOperations.CanEqualize(mergedWidthTable, new CellRange(0, 0, 1, 1)),
            "объединённая ячейка на две колонки: выделение одной ячейки раскрывается до двух колонок и допускает выравнивание");

        // CALS с неполным списком colspec: tgroup cols=4 и четыре ячейки в строках, а colspec только два,
        // причём их имена c3/c4 уже заняты — недостающим колонкам нужны безопасные уникальные имена.
        var partialDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\">" +
            "<colspec colname=\"c3\" colnum=\"1\" colwidth=\"1*\"/><colspec colname=\"c4\" colnum=\"2\" colwidth=\"3*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row>" +
            "<row><entry>e</entry><entry>f</entry><entry>g</entry><entry>h</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var partialTable = partialDoc.Root.Descendants().Single(n => n.Name == "table");
        var partialGrid = TableCellGrid.Of(partialTable);
        Check(partialGrid is { Rows: 2, Columns: 4 } && partialGrid.Cells.Count == 8 &&
              partialGrid.At(0, 2)?.Entry.InnerText == "c" && partialGrid.At(1, 3)?.Entry.InnerText == "h",
            $"CALS с двумя colspec из четырёх: сетка видит все четыре колонки и ячейки 3–4 ({partialGrid?.Columns} колонок, {partialGrid?.Cells.Count} ячеек)");
        Check(TableColumnLayoutOperations.CanEqualize(partialTable, new CellRange(0, 0, 2, 3)),
            "CALS с неполным списком colspec: колонки 2..3 (без colspec) можно выровнять");
        Check(TableColumnLayoutOperations.Equalize(partialTable, new CellRange(0, 0, 2, 3)),
            "CALS с неполным списком colspec: операция сообщила об изменении");
        var partialSpecs = partialTable.Descendants().Where(n => n.Name == "colspec").ToList();
        var partialNames = partialSpecs.Select(n => n.GetAttribute("colname")).ToArray();
        Check(partialSpecs.Count == 4 && partialNames.All(n => !string.IsNullOrEmpty(n)) && partialNames.Distinct().Count() == 4 &&
              partialNames[0] == "c3" && partialNames[1] == "c4",
            $"CALS с неполным списком colspec: дописаны colspec с уникальными именами без конфликта с c3/c4 ({string.Join(",", partialNames)})");
        var partialPercents = partialSpecs.Select(n => StarWeight(n.GetAttribute("colwidth"))).ToArray();
        Check(partialPercents.Length == 4 && Math.Abs(partialPercents.Sum() - 100) < 0.01 &&
              Math.Abs(partialPercents[0] - 100d / 6) < 0.01 && Math.Abs(partialPercents[1] - 50) < 0.01 &&
              Math.Abs(partialPercents[2] - partialPercents[3]) < 0.01 && Math.Abs(partialPercents[2] - 100d / 6) < 0.01,
            $"CALS с неполным списком colspec: недостающие веса как 1*, невыделенные 1/6 и 1/2 сохранены, выделенные 2..3 равны: {string.Join(" ", partialSpecs.Select(n => n.GetAttribute("colwidth")))}");
        Check(partialTable.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText)
                  .SequenceEqual(new[] { "a", "b", "c", "d", "e", "f", "g", "h" }),
            "CALS с неполным списком colspec: текст всех восьми ячеек сохранён");
        Check(ErrorCount(partialDoc) == 0, "CALS с дописанными colspec допустим");
        var partialGridAfter = TableCellGrid.Of(partialTable);
        Check(partialGridAfter is { Columns: 4 } && partialGridAfter.Cells.Count == 8 &&
              partialGridAfter.At(1, 3)?.Entry.InnerText == "h",
            "CALS с дописанными colspec: сетка по-прежнему видит четыре колонки и восемь ячеек");

        // То же без @cols: ожидаемое число колонок берётся из фактических ячеек строк (четыре entry).
        var noColsDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup>" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var noColsTable = noColsDoc.Root.Descendants().Single(n => n.Name == "table");
        var noColsGrid = TableCellGrid.Of(noColsTable);
        Check(noColsGrid is { Columns: 4 } && noColsGrid.At(0, 3)?.Entry.InnerText == "d",
            $"CALS без @cols и с двумя colspec: сетка достраивает число колонок по строкам ({noColsGrid?.Columns})");
        Check(TableColumnLayoutOperations.Equalize(noColsTable, new CellRange(0, 0, 0, 1)) &&
              noColsTable.Descendants().Count(n => n.Name == "colspec") == 4 &&
              noColsTable.Descendants().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colname")).Distinct().Count() == 4,
            "CALS без @cols и с двумя colspec: после выравнивания четыре colspec с уникальными именами");

        // Крошечные доли (1* 1* 500*): сериализатор не должен поднимать их до 1 % и ломать сумму/пропорции.
        const string tinyCalsXml =
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"1*\"/>" +
            "<colspec colname=\"c3\" colwidth=\"500*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>";
        var tinyEqualDoc = DitaDocument.Parse(tinyCalsXml);
        var tinyEqualTable = tinyEqualDoc.Root.Descendants().Single(n => n.Name == "table");
        Check(TableColumnLayoutOperations.Equalize(tinyEqualTable, new CellRange(0, 0, 0, 1)),
            "крошечные доли 1* 1* 500*: выравнивание уже равных колонок 0..1 сообщило об успехе");
        var tinyEqualPercents = CalsWidthPercents(tinyEqualTable);
        Check(tinyEqualPercents.Length == 3 && Math.Abs(tinyEqualPercents.Sum() - 100) < 0.01,
            $"крошечные доли: сумма ширин после сериализации ≈ 100 % ({tinyEqualPercents.Sum().ToString("0.####", CultureInfo.InvariantCulture)})");
        Check(tinyEqualPercents[0] < 1 && Math.Abs(tinyEqualPercents[0] - tinyEqualPercents[1]) < 1e-9,
            $"крошечные равные колонки не подняты до 1 % и остались равны ({tinyEqualPercents[0].ToString(CultureInfo.InvariantCulture)})");
        var tinyEqualFractions = tinyEqualPercents.Select(w => w / tinyEqualPercents.Sum()).ToArray();
        Check(Math.Abs(tinyEqualFractions[0] - 1d / 502) < 1e-5 && Math.Abs(tinyEqualFractions[1] - 1d / 502) < 1e-5 &&
              Math.Abs(tinyEqualFractions[2] - 500d / 502) < 1e-5,
            "уже равные крошечные колонки 0..1 сохранили прежние доли 1:1:500");
        Check(ErrorCount(tinyEqualDoc) == 0, "документ с крошечными долями после выравнивания допустим");

        var tinyUnequalDoc = DitaDocument.Parse(tinyCalsXml);
        var tinyUnequalTable = tinyUnequalDoc.Root.Descendants().Single(n => n.Name == "table");
        Check(TableColumnLayoutOperations.Equalize(tinyUnequalTable, new CellRange(0, 0, 1, 2)),
            "крошечные доли: выравнивание колонок 1 и 2 сообщило об успехе");
        var tinyUnequalPercents = CalsWidthPercents(tinyUnequalTable);
        Check(Math.Abs(tinyUnequalPercents.Sum() - 100) < 0.01 &&
              Math.Abs(tinyUnequalPercents[1] - tinyUnequalPercents[2]) < 0.01 &&
              Math.Abs(tinyUnequalPercents[0] - 1d / 502 * 100) < 0.01,
            $"крошечные доли: выделенные 1 и 2 стали равны (~49,9 %), невыделенная сохранила ~0,199 %, сумма ≈100 %: {string.Join(" ", tinyUnequalPercents.Select(w => w.ToString("0.####", CultureInfo.InvariantCulture)))}");

        const string tinySimpleXml =
            "<concept id=\"c\"><title>T</title><conbody><simpletable relcolwidth=\"1* 1* 500*\">" +
            "<strow><stentry>a</stentry><stentry>b</stentry><stentry>c</stentry></strow>" +
            "</simpletable></conbody></concept>";
        var tinySimpleEqualDoc = DitaDocument.Parse(tinySimpleXml);
        var tinySimpleEqualTable = tinySimpleEqualDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        Check(TableColumnLayoutOperations.Equalize(tinySimpleEqualTable, new CellRange(0, 0, 0, 1)),
            "simpletable с крошечными долями 1* 1* 500*: выравнивание уже равных колонок сообщило об успехе");
        var tinySimpleEqualPercents = SimpleWidthPercents(tinySimpleEqualTable);
        Check(tinySimpleEqualPercents.Length == 3 && Math.Abs(tinySimpleEqualPercents.Sum() - 100) < 0.01 &&
              tinySimpleEqualPercents[0] < 1 && Math.Abs(tinySimpleEqualPercents[0] - tinySimpleEqualPercents[1]) < 1e-9 &&
              Math.Abs(tinySimpleEqualPercents[0] / tinySimpleEqualPercents.Sum() - 1d / 502) < 1e-5 &&
              Math.Abs(tinySimpleEqualPercents[2] / tinySimpleEqualPercents.Sum() - 500d / 502) < 1e-5,
            $"simpletable: уже равные крошечные колонки сохранили доли 1:1:500, сумма ≈100 %: {tinySimpleEqualTable.GetAttribute("relcolwidth")}");

        var tinySimpleUnequalDoc = DitaDocument.Parse(tinySimpleXml);
        var tinySimpleUnequalTable = tinySimpleUnequalDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        Check(TableColumnLayoutOperations.Equalize(tinySimpleUnequalTable, new CellRange(0, 0, 1, 2)),
            "simpletable с крошечными долями: выравнивание колонок 1 и 2 сообщило об успехе");
        var tinySimpleUnequalPercents = SimpleWidthPercents(tinySimpleUnequalTable);
        Check(Math.Abs(tinySimpleUnequalPercents.Sum() - 100) < 0.01 &&
              Math.Abs(tinySimpleUnequalPercents[1] - tinySimpleUnequalPercents[2]) < 0.01 &&
              Math.Abs(tinySimpleUnequalPercents[0] - 1d / 502 * 100) < 0.01,
            $"simpletable: выделенные 1 и 2 стали равны (~49,9 %), невыделенная ~0,199 %, сумма ≈100 %: {tinySimpleUnequalTable.GetAttribute("relcolwidth")}");

        // Прямая запись долей (масштабирование и ресайз): без нижнего порога 1 % и с суммой ≈100 %.
        var tinyDirect = DitaDocument.Parse("<tgroup cols=\"3\"><tbody><row><entry>a</entry><entry>b</entry><entry>c</entry></row></tbody></tgroup>").Root;
        TableLayout.SetCalsWidths(tinyDirect, new[] { 1d, 1d, 500d });
        var tinyDirectPercents = CalsWidthPercents(tinyDirect);
        Check(tinyDirectPercents.Length == 3 && Math.Abs(tinyDirectPercents.Sum() - 100) < 0.01 &&
              tinyDirectPercents[0] < 1 && Math.Abs(tinyDirectPercents[0] - tinyDirectPercents[1]) < 1e-9 &&
              Math.Abs(tinyDirectPercents[0] - 0.1992) < 0.001,
            $"writers: SetCalsWidths сохраняет крошечные доли без порога 1 % и сумму ≈100 % ({string.Join(" ", tinyDirectPercents.Select(w => w.ToString("0.####", CultureInfo.InvariantCulture)))})");

        // Экстремально крошечная положительная доля не превращается в 0* (иначе вес читался бы как 1*).
        var extremeTiny = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable>" +
            "<strow><stentry>a</stentry><stentry>b</stentry></strow></simpletable></conbody></concept>").Root
            .Descendants().Single(n => n.Name == "simpletable");
        TableLayout.SetSimpleWidths(extremeTiny, new[] { 1d, 1e18 });
        var extremeTokens = SimpleWidthPercents(extremeTiny);
        Check(extremeTokens.Length == 2 && extremeTokens[0] > 0 && extremeTokens[1] > 99.9 &&
              Math.Abs(extremeTokens.Sum() - 100) < 0.01,
            $"положительная крошечная доля не становится нулём: {extremeTiny.GetAttribute("relcolwidth")}");

        // Рваный relcolwidth: лишние токены → равная база всех колонок; недостающие токены → как 1*.
        var longRaggedDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable relcolwidth=\"1* 3* 4*\">" +
            "<strow><stentry>a</stentry><stentry>b</stentry></strow></simpletable></conbody></concept>");
        var longRaggedTable = longRaggedDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        Check(TableColumnLayoutOperations.Equalize(longRaggedTable, new CellRange(0, 0, 0, 1)),
            "simpletable с лишними токенами relcolwidth: выравнивание сообщило об успехе");
        var longRaggedPercents = SimpleWidthPercents(longRaggedTable);
        Check(longRaggedPercents.Length == 2 && Math.Abs(longRaggedPercents.Sum() - 100) < 0.01 &&
              Math.Abs(longRaggedPercents[0] - 50) < 0.01 && Math.Abs(longRaggedPercents[1] - 50) < 0.01,
            $"simpletable с лишними токенами relcolwidth: база — равные доли всех колонок: {longRaggedTable.GetAttribute("relcolwidth")}");

        var shortRaggedDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable relcolwidth=\"1* 3*\">" +
            "<strow><stentry>a</stentry><stentry>b</stentry><stentry>c</stentry></strow></simpletable></conbody></concept>");
        var shortRaggedTable = shortRaggedDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        Check(TableColumnLayoutOperations.Equalize(shortRaggedTable, new CellRange(0, 0, 0, 1)),
            "simpletable с недостающими токенами relcolwidth: выравнивание сообщило об успехе");
        var shortRaggedPercents = SimpleWidthPercents(shortRaggedTable);
        Check(shortRaggedPercents.Length == 3 && Math.Abs(shortRaggedPercents.Sum() - 100) < 0.01 &&
              Math.Abs(shortRaggedPercents[0] - 40) < 0.01 && Math.Abs(shortRaggedPercents[1] - 40) < 0.01 &&
              Math.Abs(shortRaggedPercents[2] - 20) < 0.01,
            $"simpletable с недостающими токенами relcolwidth (недостающие как 1*): {shortRaggedTable.GetAttribute("relcolwidth")}");

        TableProductAssignmentChecks();
    }

    // Назначение продукта выделенным строкам и ячейкам: цели, снятие product с потомков и фильтрация.
    private static void TableProductAssignmentChecks()
    {
        // Полная строка CALS — одна цель-row; вложенные product снимаются; вторая строка не тронута.
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row product=\"Бета\"><entry product=\"Гамма\">a<b product=\"Дельта\">b</b></entry><entry>c</entry><entry>d</entry></row>" +
            "<row><entry>e</entry><entry>f</entry><entry>g</entry></row></tbody></tgroup></table></conbody></concept>");
        var table = document.Root.Descendants().Single(n => n.Name == "table");
        var grid = TableCellGrid.Of(table)!;
        Check(TableProductAssignment.Targets(table, grid.WholeRow(0)).SequenceEqual(new[] { grid.At(0, 0)!.RowNode }),
            "пометка продуктом: полная строка — одна цель-row");
        Check(TableProductAssignment.Assign(table, grid.WholeRow(0), "Альфа") == 1,
            "пометка продуктом: назначена одна цель");
        var row = table.Descendants().First(n => n.Name == "row");
        Check(row.GetAttribute("product") == "Альфа" && row.Descendants().All(n => n.GetAttribute("product") is null),
            "пометка продуктом: строка принадлежит только Альфе, у вложенных product снят");
        Check(row.Descendants().Single(n => n.Name == "b").GetAttribute("product") is null && row.GetAttribute("audience") is null,
            "пометка продуктом: остальные атрибуты не получили новых значений");
        var second = grid.WholeRow(1);
        Check(TableProductAssignment.Targets(table, second)[0].Name == "row" && row.GetAttribute("product") == "Альфа",
            "пометка продуктом: вторая строка не затронута");
        var secondRow = table.Descendants().Where(n => n.Name == "row").Last();
        Check(secondRow.GetAttribute("product") is null && secondRow.Descendants().All(n => n.GetAttribute("product") is null),
            "пометка продуктом: вторая строка без product");
        Check(ErrorCount(document) == 0, "пометка продуктом: документ после назначения строке допустим");

        // Частичное выделение в строке — две цели-entry, а не row.
        var partialDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row audience=\"expert\"><entry>a</entry><entry product=\"Своя\">b</entry><entry product=\"Соседняя\">c</entry></row>" +
            "<row product=\"Другая\"><entry>d</entry><entry>e</entry><entry>f</entry></row></tbody></tgroup></table></conbody></concept>");
        var ptable = partialDoc.Root.Descendants().Single(n => n.Name == "table");
        var pgrid = TableCellGrid.Of(ptable)!;
        var partialTargets = TableProductAssignment.Targets(ptable, new CellRange(0, 0, 0, 1));
        Check(partialTargets.Count == 2 && partialTargets.All(n => n.Name == "entry") &&
              partialTargets.Select(n => n.InnerText).SequenceEqual(new[] { "a", "b" }),
            "пометка продуктом: две ячейки в строке — две цели-entry, не row");
        Check(TableProductAssignment.Assign(ptable, new CellRange(0, 0, 0, 1), "Альфа") == 2,
            "пометка продуктом: частичное выделение назначило две цели");
        var prows = ptable.Descendants().Where(n => n.Name == "row").ToList();
        var pentries = prows[0].ElementChildren().ToList();
        Check(prows[0].GetAttribute("product") is null && prows[0].GetAttribute("audience") == "expert",
            "пометка продуктом: строка при частичном выделении не получает product, audience остался");
        Check(pentries[0].GetAttribute("product") == "Альфа" && pentries[1].GetAttribute("product") == "Альфа" &&
              pentries[2].GetAttribute("product") == "Соседняя",
            "пометка продуктом: выделенные ячейки получили Альфу, невыделенная сохранила прежний product");
        Check(prows[1].GetAttribute("product") == "Другая",
            "пометка продуктом: другая строка со своим product не тронута");
        Check(ErrorCount(partialDoc) == 0, "пометка продуктом: документ после частичного выделения допустим");

        // Весь столбец — цели-ячейки этого столбца, строки product не получают.
        var columnDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row><entry>a</entry><entry>b</entry><entry>c</entry></row>" +
            "<row><entry>d</entry><entry>e</entry><entry>f</entry></row></tbody></tgroup></table></conbody></concept>");
        var ctable = columnDoc.Root.Descendants().Single(n => n.Name == "table");
        var cgrid = TableCellGrid.Of(ctable)!;
        var columnTargets = TableProductAssignment.Targets(ctable, cgrid.WholeColumn(1));
        Check(columnTargets.Count == 2 && columnTargets.Select(n => n.InnerText).SequenceEqual(new[] { "b", "e" }) &&
              columnTargets.All(n => n.Name == "entry"),
            "пометка продуктом: весь столбец — цели-ячейки этого столбца");
        Check(TableProductAssignment.Assign(ctable, cgrid.WholeColumn(1), "Альфа") == 2,
            "пометка продуктом: столбец назначил две ячейки");
        Check(ctable.Descendants().Where(n => n.Name == "row").All(n => n.GetAttribute("product") is null),
            "пометка продуктом: строки столбца не получили product");
        Check(ctable.Descendants().Where(n => n.Name == "entry").Select(n => n.GetAttribute("product"))
                  .SequenceEqual(new[] { null, "Альфа", null, null, "Альфа", null }),
            "пометка продуктом: product только у ячеек выделенного столбца");
        Check(ErrorCount(columnDoc) == 0, "пометка продуктом: документ после выделения столбца допустим");

        // Одиночная объединённая ячейка на всю ширину строки — всё равно цель-entry; объединение, атрибуты и текст сохраняются.
        var mergedDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row><entry namest=\"c1\" nameend=\"c3\" product=\"Внутри\">a<ph product=\"Ещё\">x</ph></entry></row>" +
            "<row><entry>d</entry><entry>e</entry><entry>f</entry></row></tbody></tgroup></table></conbody></concept>");
        var mtable = mergedDoc.Root.Descendants().Single(n => n.Name == "table");
        var mgrid = TableCellGrid.Of(mtable)!;
        var mergedCell = mgrid.At(0, 0)!.Entry;
        Check(TableProductAssignment.Targets(mtable, new CellRange(0, 0, 0, 0)).SequenceEqual(new[] { mergedCell }),
            "пометка продуктом: одиночная объединённая ячейка на всю строку — цель-ячейка");
        Check(TableProductAssignment.Targets(mtable, new CellRange(0, 0, 0, 0), wholeRow: true)
                  .SequenceEqual(new[] { mgrid.At(0, 0)!.RowNode }),
            "пометка продуктом: явная команда «Выделить строку» даёт цель-row даже для одной объединённой ячейки");
        Check(TableProductAssignment.Assign(mtable, new CellRange(0, 0, 0, 0), "Альфа") == 1,
            "пометка продуктом: объединённая ячейка назначила одну цель");
        var mergedRow = mtable.Descendants().First(n => n.Name == "row");
        var mergedEntry = mergedRow.ElementChildren().Single(n => n.Name == "entry");
        Check(mergedEntry.GetAttribute("product") == "Альфа" && mergedRow.GetAttribute("product") is null &&
              mergedEntry.GetAttribute("namest") == "c1" && mergedEntry.GetAttribute("nameend") == "c3" &&
              mergedEntry.Descendants().Single(n => n.Name == "ph").GetAttribute("product") is null &&
              mergedEntry.InnerText == "ax",
            "пометка продуктом: одиночная объединённая ячейка осталась целой, product на ней, с потомков снят, текст сохранён");
        Check(mgrid.Expand(new CellRange(0, 0, 0, 0)) == new CellRange(0, 0, 0, 2) && ErrorCount(mergedDoc) == 0,
            "пометка продуктом: объединённая ячейка по-прежнему занимает три колонки, документ допустим");

        var oneColDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"1\">" +
            "<colspec colname=\"c1\"/><tbody><row><entry>one</entry></row></tbody></tgroup></table></conbody></concept>");
        var oneColTable = oneColDoc.Root.Descendants().Single(n => n.Name == "table");
        var oneColGrid = TableCellGrid.Of(oneColTable)!;
        var oneColEntry = oneColGrid.At(0, 0)!.Entry;
        Check(TableProductAssignment.Targets(oneColTable, new CellRange(0, 0, 0, 0)).SequenceEqual(new[] { oneColEntry }) &&
              TableProductAssignment.Assign(oneColTable, new CellRange(0, 0, 0, 0), "Альфа") == 1 &&
              oneColEntry.GetAttribute("product") == "Альфа" &&
              oneColDoc.Root.Descendants().Single(n => n.Name == "row").GetAttribute("product") is null,
            "пометка продуктом: одиночная ячейка одноколоночной таблицы получает product сама, не строка");

        var mixedRowsDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row><entry namest=\"c1\" nameend=\"c3\">wide</entry></row>" +
            "<row><entry>a</entry><entry>b</entry><entry>c</entry></row></tbody></tgroup></table></conbody></concept>");
        var mixedTable = mixedRowsDoc.Root.Descendants().Single(n => n.Name == "table");
        var mixedGrid = TableCellGrid.Of(mixedTable)!;
        var mixedRows = mixedTable.Descendants().Where(n => n.Name == "row").ToList();
        var mixedTargets = TableProductAssignment.Targets(mixedTable, new CellRange(0, 1, 0, 2));
        Check(mixedTargets.Count == 2 &&
              ReferenceEquals(mixedTargets[0], mixedRows[0].ElementChildren().Single()) &&
              ReferenceEquals(mixedTargets[1], mixedRows[1]),
            "пометка продуктом: в общем full-width выделении строка с одной объединённой ячейкой — entry, соседняя многоколоночная — row");

        // Вертикальный morerows: выделение расширяется на обе строки, обе получают product — без пустой строки при фильтрации.
        var rowspanDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row><entry morerows=\"1\">a</entry><entry>b</entry><entry>c</entry></row>" +
            "<row><entry>d</entry><entry>e</entry></row></tbody></tgroup></table></conbody></concept>");
        var rtable = rowspanDoc.Root.Descendants().Single(n => n.Name == "table");
        var rgrid = TableCellGrid.Of(rtable)!;
        var rtargets = TableProductAssignment.Targets(rtable, rgrid.WholeRow(0));
        var rrows = rtable.Descendants().Where(n => n.Name == "row").ToList();
        Check(rtargets.Count == 2 && rtargets.All(n => n.Name == "row") &&
              ReferenceEquals(rtargets[0], rrows[0]) && ReferenceEquals(rtargets[1], rrows[1]),
            $"пометка продуктом: morerows — цели обе строки, а не отдельные ячейки ({string.Join(",", rtargets.Select(n => n.Name + ":" + n.InnerText))})");
        Check(TableProductAssignment.Assign(rtable, rgrid.WholeRow(0), "Альфа") == 2,
            "пометка продуктом: morerows — назначены обе строки");
        var rspan = rrows[0].ElementChildren().First();
        Check(rrows[0].GetAttribute("product") == "Альфа" && rspan.GetAttribute("product") is null &&
              rrows[1].GetAttribute("product") == "Альфа" &&
              rrows[1].ElementChildren().All(n => n.GetAttribute("product") is null) &&
              rspan.GetAttribute("morerows") == "1" && ErrorCount(rowspanDoc) == 0,
            "пометка продуктом: morerows — product на обеих строках, вложенные сняты, документ допустим");
        Check(!PublishFilter.IsIncluded(rrows[0], Only("Бета")) &&
              !PublishFilter.IsIncluded(rrows[1], Only("Бета")),
            "пометка продуктом: morerows — при исключении продукта скрываются обе строки, пустой строки не остаётся");

        // Все условные атрибуты, outputclass, id, href и содержимое сохраняются.
        var attrsDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table id=\"tbl1\" outputclass=\"framed\" product=\"Таблица\"><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row audience=\"expert\" platform=\"linux\" props=\"p1\" otherprops=\"o1\" deliveryTarget=\"html\" outputclass=\"row-cls\" id=\"r1\" product=\"Старый\">" +
            "<entry audience=\"expert\" platform=\"linux\" props=\"p1\" otherprops=\"o1\" deliveryTarget=\"html\" outputclass=\"cell-cls\" id=\"e1\">" +
            "<xref href=\"other.dita#x\" product=\"Ссылка\">ссылка</xref> текст</entry><entry>c</entry></row>" +
            "<row product=\"Чужая\"><entry>e</entry><entry>f</entry></row></tbody></tgroup></table></conbody></concept>");
        var atable = attrsDoc.Root.Descendants().Single(n => n.Name == "table");
        var agrid = TableCellGrid.Of(atable)!;
        Check(TableProductAssignment.Assign(atable, agrid.WholeRow(0), "Альфа") == 1,
            "пометка продуктом: строка с атрибутами назначила одну цель");
        var arow = agrid.At(0, 0)!.RowNode;
        var acell = agrid.At(0, 0)!.Entry;
        var axref = acell.Descendants().Single(n => n.Name == "xref");
        Check(arow.GetAttribute("product") == "Альфа" && arow.GetAttribute("audience") == "expert" &&
              arow.GetAttribute("platform") == "linux" && arow.GetAttribute("props") == "p1" &&
              arow.GetAttribute("otherprops") == "o1" && arow.GetAttribute("deliveryTarget") == "html" &&
              arow.GetAttribute("outputclass") == "row-cls" && arow.GetAttribute("id") == "r1",
            "пометка продуктом: условные атрибуты, outputclass и id строки сохранены");
        Check(acell.GetAttribute("product") is null && acell.GetAttribute("audience") == "expert" &&
              acell.GetAttribute("platform") == "linux" && acell.GetAttribute("props") == "p1" &&
              acell.GetAttribute("otherprops") == "o1" && acell.GetAttribute("deliveryTarget") == "html" &&
              acell.GetAttribute("outputclass") == "cell-cls" && acell.GetAttribute("id") == "e1" &&
              acell.InnerText == "ссылка текст" && axref.GetAttribute("href") == "other.dita#x" &&
              axref.GetAttribute("product") is null,
            "пометка продуктом: у ячейки и ссылки сохранились атрибуты, href и содержимое");
        Check(atable.GetAttribute("id") == "tbl1" && atable.GetAttribute("outputclass") == "framed" &&
              atable.GetAttribute("product") == "Таблица",
            "пометка продуктом: атрибуты самой таблицы не тронуты");
        Check(atable.Descendants().Where(n => n.Name == "row").Last().GetAttribute("product") == "Чужая",
            "пометка продуктом: невыделенная строка сохранила свой product");
        Check(ErrorCount(attrsDoc) == 0, "пометка продуктом: документ с сохранёнными атрибутами допустим");

        // Simpletable: шапка — цели-ячейки, тело — цель-строка strow; properties и choicetable — property/chrow.
        var simpleDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><simpletable>" +
            "<sthead product=\"Шапка\"><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
            "<strow product=\"Старый\"><stentry product=\"Внутри\">A</stentry><stentry>B</stentry></strow>" +
            "<strow><stentry>C</stentry><stentry>D</stentry></strow>" +
            "</simpletable></conbody></concept>");
        var stable = simpleDoc.Root.Descendants().Single(n => n.Name == "simpletable");
        var sgrid = TableCellGrid.Of(stable)!;
        var headerTargets = TableProductAssignment.Targets(stable, sgrid.WholeRow(0));
        Check(headerTargets.Count == 2 && headerTargets.All(n => n.Name == "stentry") &&
              headerTargets.Select(n => n.InnerText).SequenceEqual(new[] { "H1", "H2" }) &&
              headerTargets[0].Parent!.Name == "sthead",
            "пометка продуктом: шапка simpletable — цели-ячейки, не sthead");
        var strowTargets = TableProductAssignment.Targets(stable, sgrid.WholeRow(1));
        Check(strowTargets.Count == 1 && strowTargets[0].Name == "strow" && strowTargets[0].GetAttribute("product") == "Старый",
            "пометка продуктом: строка тела simpletable — цель-строка strow");
        Check(TableProductAssignment.Assign(stable, sgrid.WholeRow(1), "Альфа") == 1 &&
              strowTargets[0].GetAttribute("product") == "Альфа" &&
              strowTargets[0].Descendants().All(n => n.GetAttribute("product") is null) &&
              stable.Descendants().Where(n => n.Name == "strow").Last().GetAttribute("product") is null,
            "пометка продуктом: strow получил Альфу, вложенный product снят, вторая строка не тронута");
        Check(TableProductAssignment.Assign(stable, sgrid.WholeRow(0), "Альфа") == 2 &&
              stable.Descendants().Where(n => n.Name == "stentry").Take(2).All(n => n.GetAttribute("product") == "Альфа") &&
              stable.Descendants().Single(n => n.Name == "sthead").GetAttribute("product") == "Шапка" &&
              stable.Descendants().Where(n => n.Name == "stentry").Skip(2).All(n => n.GetAttribute("product") is null),
            "пометка продуктом: ячейки шапки simpletable получили Альфу, sthead и тело не тронуты");
        Check(ErrorCount(simpleDoc) == 0, "пометка продуктом: документ simpletable после назначения допустим");

        var propsDoc = DitaDocument.Parse(
            "<reference id=\"c\"><title>T</title><refbody><properties>" +
            "<prophead><proptypehd>Тип</proptypehd><propvaluehd>Значение</propvaluehd><propdeschd>Описание</propdeschd></prophead>" +
            "<property><proptype>alpha</proptype><propvalue>1</propvalue><propdesc>первый</propdesc></property>" +
            "</properties></refbody></reference>");
        var propTable = propsDoc.Root.Descendants().Single(n => n.Name == "properties");
        var propGrid = TableCellGrid.Of(propTable)!;
        var propTargets = TableProductAssignment.Targets(propTable, propGrid.WholeRow(1));
        Check(propTargets.Count == 1 && propTargets[0].Name == "property" &&
              TableProductAssignment.Assign(propTable, propGrid.WholeRow(1), "Альфа") == 1 &&
              propTargets[0].GetAttribute("product") == "Альфа" &&
              propsDoc.Root.Descendants().Single(n => n.Name == "prophead").GetAttribute("product") is null,
            "пометка продуктом: строка properties — цель property");
        Check(TableProductAssignment.Targets(propTable, propGrid.WholeRow(0)).All(n => n.Name.Contains("hd")) &&
              ErrorCount(propsDoc) == 0,
            "пометка продуктом: шапка properties — цели-ячейки, документ допустим");

        var choiceDoc = DitaDocument.Parse(
            "<task id=\"c\"><title>T</title><taskbody><steps><step><cmd>Выберите</cmd><choicetable>" +
            "<chhead><choptionhd>Вариант</choptionhd><chdeschd>Описание</chdeschd></chhead>" +
            "<chrow><choption>1</choption><chdesc>Первый</chdesc></chrow>" +
            "</choicetable></step></steps></taskbody></task>");
        var choiceTable = choiceDoc.Root.Descendants().Single(n => n.Name == "choicetable");
        var choiceGrid = TableCellGrid.Of(choiceTable)!;
        var choiceTargets = TableProductAssignment.Targets(choiceTable, choiceGrid.WholeRow(1));
        Check(choiceTargets.Count == 1 && choiceTargets[0].Name == "chrow" &&
              TableProductAssignment.Assign(choiceTable, choiceGrid.WholeRow(1), "Альфа") == 1 &&
              choiceTargets[0].GetAttribute("product") == "Альфа" &&
              choiceDoc.Root.Descendants().Single(n => n.Name == "chhead").GetAttribute("product") is null &&
              TableProductAssignment.Targets(choiceTable, choiceGrid.WholeRow(0)).All(n => n.Name is "choptionhd" or "chdeschd") &&
              ErrorCount(choiceDoc) == 0,
            "пометка продуктом: строка choicetable — цель chrow, шапка — ячейки, документ допустим");

        // Добавление/снятие одного продукта не заменяет остальные значения; добавление полной строке снова снимает вложенные.
        var setDoc = DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row><entry product=\"Внутри\">a</entry><entry>b</entry></row>" +
            "<row product=\"Бета Альфа\"><entry product=\"Внутри2\">c</entry><entry>d</entry></row>" +
            "<row product=\"Гамма\"><entry>e</entry><entry>f</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var setTable = setDoc.Root.Descendants().Single(n => n.Name == "table");
        var setGrid = TableCellGrid.Of(setTable)!;
        setTable.Descendants().First(n => n.Name == "row").SetAttribute("product", "Бета");
        var setTargets = TableProductAssignment.Targets(setTable, new CellRange(0, 1, 0, 1));
        Check(setTargets.Count == 2 && setTargets.All(n => n.Name == "row") &&
              TableProductAssignment.HasProduct(setTargets[0], "Бета") &&
              !TableProductAssignment.HasProduct(setTargets[0], "Альфа") &&
              TableProductAssignment.HasProduct(setTargets[1], "Альфа"),
            "продукты строк: значения читаются по пробелам, без подстрок");
        Check(TableProductAssignment.SetProduct(setTargets, "Альфа", present: true) == 2,
            "добавление продукта меняет строку без него и снимает вложенный product у строки, где он уже был");
        var setRows = setTable.Descendants().Where(n => n.Name == "row").ToList();
        Check(setRows[0].GetAttribute("product") == "Бета Альфа" &&
              setRows[1].GetAttribute("product") == "Бета Альфа" &&
              setRows[0].ElementChildren().Concat(setRows[1].ElementChildren()).All(n => n.GetAttribute("product") is null),
            "добавление Альфы сохранило Бету у обеих строк и очистило вложенные product");
        Check(setRows[2].GetAttribute("product") == "Гамма",
            "добавление продукта не трогает невыделенную строку");
        Check(TableProductAssignment.SetProduct(setTargets, "Бета", present: false) == 2 &&
              setRows[0].GetAttribute("product") == "Альфа" && setRows[1].GetAttribute("product") == "Альфа",
            "снятие Беты сохраняет Альфу у обеих строк");
        Check(TableProductAssignment.SetProduct(setTargets, "Альфа", present: false) == 2 &&
              setRows[0].GetAttribute("product") is null && setRows[1].GetAttribute("product") is null,
            "снятие последнего продукта убирает атрибут product");
        Check(TableProductAssignment.SetProduct(setTargets, "Альфа", present: false) == 0,
            "повторное снятие отсутствующего продукта ничего не меняет");

        // Пустое имя продукта отклоняется и не меняет документ.
        var blankBefore = document.ToXmlString();
        var blankRejected = false;
        try
        {
            TableProductAssignment.Assign(table, new CellRange(0, 0, 0, 2), " ");
        }
        catch (ArgumentException)
        {
            blankRejected = true;
        }

        Check(blankRejected && document.ToXmlString() == blankBefore,
            "пометка продуктом: пустое имя отклонено ArgumentException, документ не изменён");

        // Фильтрация существующим PublishFilter: строка видна целиком для своего продукта и исключается целиком для другого.
        PublishOptions Only(string product)
        {
            var options = new PublishOptions();
            options.ExcludeUnlistedConditions.Add("product");
            options.IncludeConditions["product"] = new HashSet<string> { product };
            return options;
        }

        bool Visible(DitaNode node, PublishOptions options) =>
            PublishFilter.IsIncluded(node, options) && (node.Parent is null || Visible(node.Parent, options));

        var alphaOptions = Only("Альфа");
        var betaOptions = Only("Бета");
        var firstRow = table.Descendants().First(n => n.Name == "row");
        var firstEntries = firstRow.ElementChildren().Where(n => n.Name == "entry").ToList();
        Check(PublishFilter.IsIncluded(firstRow, alphaOptions) && firstEntries.Count == 3 &&
              firstEntries.All(e => PublishFilter.IsIncluded(e, alphaOptions) && Visible(e, alphaOptions)),
            "пометка продуктом: для Альфы строка и все три её ячейки видны");
        Check(!PublishFilter.IsIncluded(firstRow, betaOptions) && firstEntries.All(e => !Visible(e, betaOptions)) &&
              firstEntries.All(e => e.GetAttribute("product") is null),
            "пометка продуктом: для Беты строка исключена целиком, у ячеек нет собственного product");
        Check(Visible(secondRow, alphaOptions) && Visible(secondRow, betaOptions),
            "пометка продуктом: невыделенная строка без product видна при обоих продуктах");

        // Simpletable: строка тела и ячейки шапки фильтруются каждый на своём уровне.
        var srow = stable.Descendants().First(n => n.Name == "strow");
        var sheadEntries = stable.Descendants().Where(n => n.Name == "stentry").Take(2).ToList();
        var simpleAlpha = Only("Альфа");
        var simpleBeta = Only("Бета");
        Check(Visible(srow, simpleAlpha) && srow.Descendants().Where(n => n.Name == "stentry").All(e => Visible(e, simpleAlpha)) &&
              !PublishFilter.IsIncluded(srow, simpleBeta) && srow.Descendants().Where(n => n.Name == "stentry").All(e => !Visible(e, simpleBeta)),
            "пометка продуктом: строка simpletable видна целиком для Альфы и исключена целиком для Беты");
        Check(sheadEntries.All(e => PublishFilter.IsIncluded(e, simpleAlpha) && !PublishFilter.IsIncluded(e, simpleBeta)),
            "пометка продуктом: ячейки шапки simpletable фильтруются по своему product");
    }

    internal static void ValignTests()
    {
        Section("TableRanges.SetValign / TextFormatting.ValignOf");

        var entry = DitaNode.Element("entry");
        entry.SetAttribute("valign", "top");
        TableRanges.SetValign(new[] { entry }, "middle");
        Check(entry.GetAttribute("valign") == "middle", "SetValign middle записывает @valign=middle");
        Check(TextFormatting.ValignOf(entry) == "middle", "ValignOf читает middle");

        TableRanges.SetValign(new[] { entry }, null);
        Check(entry.GetAttribute("valign") is null, "SetValign null снимает атрибут");
        Check(TextFormatting.ValignOf(entry) is null, "ValignOf без атрибута — null");

        TableRanges.SetValign(new[] { entry }, "top");
        Check(entry.GetAttribute("valign") is null, "SetValign top — атрибут снимается (значение по умолчанию)");
        Check(TextFormatting.ValignOf(entry) is null, "top — как по умолчанию");
    }
}
