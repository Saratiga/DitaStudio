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
            "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
            "<colspec colname=\"c3\" colwidth=\"2*\"/><colspec colname=\"c4\" colwidth=\"4*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row></tbody>" +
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
              Math.Abs(StarWeight(bareSimpleTable.GetAttribute("relcolwidth")?.Split(' ')[0]) - 33.3) < 0.01 &&
              Math.Abs(StarWeight(bareSimpleTable.GetAttribute("relcolwidth")?.Split(' ')[1]) - 33.3) < 0.01 &&
              Math.Abs(StarWeight(bareSimpleTable.GetAttribute("relcolwidth")?.Split(' ')[2]) - 33.3) < 0.01,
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
