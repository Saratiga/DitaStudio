using System.Globalization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Docx.Styling;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Drawing = DocumentFormat.OpenXml.Drawing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Docx;

// DOCX: таблицы CALS и simpletable, объединение ячеек.
public sealed partial class DocxRenderer
{
    private IEnumerable<OpenXmlCompositeElement> RenderTable(DitaNode node)
    {
        var title = node.FirstElement("title");
        if (CaptionRules.HasCaption(title))
        {
            _tableNumber++;
            var hasText = CaptionRules.HasContent(title);
            var captionRuns = new List<OpenXmlElement>();
            if (_options.NumberFiguresAndTables)
            {
                captionRuns.AddRange(CaptionLabel(L.Table, _tableNumber, hasText));
            }

            if (hasText)
            {
                captionRuns.AddRange(RenderInlineRuns(title!));
            }

            var caption = captionRuns.Count > 0 ? Para(DocxStyleCatalog.TableCaption, captionRuns) : null;
            RecordCaption(caption, node, XrefTargetKind.Table, L.Table, _tableNumber, title!);
            if (caption is not null)
            {
                yield return caption;
            }
        }

        var allowSplit = HasOutputClass(node, "page-break-auto");
        var outerLook = _tableLook;
        var outerStyle = _tableStyle;
        _tableLook = Sheet.LookFor(node); // CSS для класса и селекторов этой таблицы (`table.synchro`, `.synchro td`)
        _tableStyle = _options.TableStyleFor?.Invoke(node);
        var outerBorders = _cellBorders;
        _cellBorders = CalsBorders.IsCustom(node) ? CalsBorders.Compute(node) : null;
        foreach (var tgroup in node.ElementChildren().Where(e => e.Name == "tgroup"))
        {
            yield return RenderTgroup(tgroup, allowSplit);
            yield return new W.Paragraph(); // Word требует абзац после таблицы, иначе следующий блок "прилипает"
        }

        _cellBorders = outerBorders;
        _tableLook = outerLook;
        _tableStyle = outerStyle;
    }

    // Границы ячеек таблицы, у которой линии отключены (frame, rowsep, colsep); null — обычная таблица.
    private Dictionary<DitaNode, CellBorders>? _cellBorders;

    /// <summary>Границы ячейки для <c>tcBorders</c>: где линия есть — как в оформлении (внешняя рамка или внутренняя), где нет — nil.</summary>
    private W.TableCellBorders? CellBordersFor(DitaNode entry, int col, int span, int numCols)
    {
        if (_cellBorders is null || !_cellBorders.TryGetValue(entry, out var b))
        {
            return null;
        }

        var look = TableLook;
        var none = new DocxBorder("none", 0, "auto");
        return new W.TableCellBorders(
            DocxPropsWriter.Border(new W.TopBorder(), b.Top ? look.Inner : none),
            DocxPropsWriter.Border(new W.LeftBorder(), b.Left ? look.Inner : none),
            DocxPropsWriter.Border(new W.BottomBorder(), b.Bottom ? look.Inner : none),
            DocxPropsWriter.Border(new W.RightBorder(), b.Right ? look.Inner : none));
    }

    private W.Table RenderTgroup(DitaNode tgroup, bool allowRowSplit)
    {
        var colspecs = tgroup.ElementChildren().Where(e => e.Name == "colspec").ToList();
        var colNames = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < colspecs.Count; i++)
        {
            var name = colspecs[i].GetAttribute("colname");
            if (!string.IsNullOrEmpty(name))
            {
                colNames[name!] = i;
            }
        }

        var numCols = colspecs.Count;
        if (numCols == 0)
        {
            numCols = Math.Max(1, AllRows(tgroup).Select(r => r.ElementChildren().Count(e => e.Name == "entry")).DefaultIfEmpty(1).Max());
        }

        var table = new W.Table();
        table.Append(TableProperties());
        var outerFractions = _columnFractions; // вложенная таблица в ячейке не должна сбить внешнюю
        _columnFractions = TableLayout.CalsFractions(tgroup) is { } fractions && fractions.Length == numCols ? fractions : null;
        table.Append(Grid(numCols));

        var pending = new List<PendingSpan>();

        var thead = tgroup.FirstElement("thead");
        var tbody = tgroup.FirstElement("tbody");
        var headerRows = thead?.ElementChildren().Where(e => e.Name == "row").ToList() ?? new List<DitaNode>();
        var bodyRows = tbody?.ElementChildren().Where(e => e.Name == "row").ToList() ?? new List<DitaNode>();
        var allRows = headerRows.Concat(bodyRows).ToList();
        var includedRows = allRows.Select(Include).ToList(); // Include(row) — ровно один раз на строку
        if (thead is not null)
        {
            for (var i = 0; i < headerRows.Count; i++)
            {
                AppendTableRow(table, headerRows[i], colNames, numCols, pending, includedRows, i, isHeader: true, allowRowSplit);
            }
        }

        if (tbody is not null)
        {
            for (var i = 0; i < bodyRows.Count; i++)
            {
                AppendTableRow(table, bodyRows[i], colNames, numCols, pending, includedRows, headerRows.Count + i, isHeader: false, allowRowSplit);
            }
        }

        _columnFractions = outerFractions;
        return table;
    }

    private static IEnumerable<DitaNode> AllRows(DitaNode tgroup) =>
        tgroup.ElementChildren().Where(e => e.Name is "thead" or "tbody")
            .SelectMany(section => section.ElementChildren().Where(r => r.Name == "row"));

    /// <summary>Вертикальное объединение из morerows: колонки [Start, End], сколько ещё строк покрыть и
    /// можно ли продолжать vMerge (false — после исключённой строки колонки резервируются только плейсхолдерами).</summary>
    private readonly record struct PendingSpan(int Start, int End, int Remaining, bool Merge);

    /// <summary>
    /// Строка CALS в таблицу Word. Исключённая по product строка не выводится, но её геометрия важна:
    /// свои morerows она резервирует колонками-плейсхолдерами для следующих видимых строк, а действующие
    /// span прошлых строк «взрослеют» и перестают продолжать vMerge (разрыв на исключённой строке).
    /// </summary>
    private void AppendTableRow(W.Table table, DitaNode row, Dictionary<string, int> colNames, int numCols,
        List<PendingSpan> pending, IReadOnlyList<bool> includedRows, int rowIndex, bool isHeader, bool allowRowSplit)
    {
        var included = includedRows[rowIndex];
        if (!included)
        {
            PlaceRow(row, colNames, numCols, pending, out var skippedSpans);
            AdvanceSpans(pending, skippedSpans, rowIncluded: false);
            return; // сама строка в документ не выводится
        }

        table.Append(RenderTableRow(row, colNames, numCols, pending, includedRows, rowIndex, isHeader, allowRowSplit));
    }

    /// <summary>Раскладка ячеек строки по колонкам с учётом вертикальных объединений прошлых строк.</summary>
    private static List<(int Col, int Span, DitaNode? Entry, bool Merge)> PlaceRow(
        DitaNode row, Dictionary<string, int> colNames, int numCols, IReadOnlyList<PendingSpan> pending,
        out List<(DitaNode Entry, int Start, int End)> newSpans)
    {
        var placements = new List<(int Col, int Span, DitaNode? Entry, bool Merge)>();
        foreach (var p in pending)
        {
            placements.Add((p.Start, p.End - p.Start + 1, null, p.Merge));
        }

        newSpans = new List<(DitaNode Entry, int Start, int End)>();
        var cursor = 0;
        foreach (var entry in row.ElementChildren().Where(e => e.Name == "entry"))
        {
            int start;
            var namest = entry.GetAttribute("namest");
            if (namest is not null && colNames.TryGetValue(namest, out var s))
            {
                start = s;
            }
            else
            {
                start = NextFreeColumn(cursor, placements, numCols);
            }

            var end = start;
            var nameend = entry.GetAttribute("nameend");
            if (nameend is not null && colNames.TryGetValue(nameend, out var e2))
            {
                end = e2;
            }

            placements.Add((start, end - start + 1, entry, true));
            cursor = end + 1;

            if (int.TryParse(entry.GetAttribute("morerows"), out var more) && more > 0)
            {
                newSpans.Add((entry, start, end));
            }
        }

        placements.Sort((a, b) => a.Col.CompareTo(b.Col));
        return placements;
    }

    /// <summary>
    /// Сдвиг вертикальных объединений на одну строку: покрыть оставшиеся, добавить новые morerows.
    /// В excluded-строке действующие span «взрослеют» (уменьшают Remaining) и теряют Merge — их колонки
    /// дальше резервируются пустыми плейсхолдерами без vMerge. Новые span исключённой строки тоже без Merge.
    /// </summary>
    private static void AdvanceSpans(List<PendingSpan> pending, List<(DitaNode Entry, int Start, int End)> newSpans, bool rowIncluded)
    {
        for (var i = pending.Count - 1; i >= 0; i--)
        {
            var p = pending[i];
            if (p.Remaining <= 1)
            {
                pending.RemoveAt(i);
            }
            else
            {
                pending[i] = p with { Remaining = p.Remaining - 1, Merge = p.Merge && rowIncluded };
            }
        }

        foreach (var (entry, start, end) in newSpans)
        {
            int.TryParse(entry.GetAttribute("morerows"), out var more);
            pending.Add(new PendingSpan(start, end, more, rowIncluded));
        }
    }

    private static int MorerowsOf(DitaNode entry) =>
        int.TryParse(entry.GetAttribute("morerows"), out var more) && more > 0 ? more : 0;

    /// <summary>Действующий vMerge/rowspan исходной ячейки: только до первой исключённой строки (и не дальше morerows).</summary>
    private static int EffectiveRowspan(int rowIndex, int morerows, IReadOnlyList<bool> includedRows)
    {
        var span = 1;
        for (var i = rowIndex + 1; i < includedRows.Count && i <= rowIndex + morerows && includedRows[i]; i++)
        {
            span++;
        }

        return span;
    }

    private W.TableRow RenderTableRow(DitaNode row, Dictionary<string, int> colNames, int numCols,
        List<PendingSpan> pending, IReadOnlyList<bool> includedRows, int rowIndex, bool isHeader, bool allowRowSplit)
    {
        var placements = PlaceRow(row, colNames, numCols, pending, out var newSpans);

        var tr = new W.TableRow();
        if (RowProperties(row, isHeader, cantSplit: !isHeader && !allowRowSplit) is { } rowProperties)
        {
            tr.Append(rowProperties);
        }

        foreach (var placement in placements)
        {
            if (placement.Entry is null)
            {
                tr.Append(placement.Merge
                    ? ContinuationCell(placement.Col, placement.Span)
                    : PlaceholderCell(placement.Col, placement.Span, merge: null));
            }
            else
            {
                // vMerge restart — только если span реально продолжается на следующую включённую строку:
                // исключённая строка-продолжение обрывает объединение (и rowspan в HTML).
                var isOriginSpan = newSpans.Any(sp => ReferenceEquals(sp.Entry, placement.Entry));
                var isSpanStart = isOriginSpan && EffectiveRowspan(rowIndex, MorerowsOf(placement.Entry), includedRows) > 1;
                if (!Include(placement.Entry))
                {
                    // Ячейка исключена по product: пустая ячейка той же геометрии, чтобы gridSpan и
                    // вертикальные объединения соседних (в том числе видимых) ячеек не поехали.
                    tr.Append(PlaceholderCell(placement.Col, placement.Span, isSpanStart ? W.MergedCellValues.Restart : null));
                }
                else
                {
                    tr.Append(RealCell(placement.Entry, placement.Col, placement.Span, isSpanStart, isHeader));
                }
            }
        }

        AdvanceSpans(pending, newSpans, rowIncluded: true);
        return tr;
    }

    private static int NextFreeColumn(int from, List<(int Col, int Span, DitaNode? Entry, bool Merge)> placements, int numCols)
    {
        var col = from;
        while (col < numCols && placements.Any(p => col >= p.Col && col < p.Col + p.Span))
        {
            col++;
        }

        return col;
    }

    private W.TableCell RealCell(DitaNode entry, int col, int span, bool isSpanStart, bool isHeader)
    {
        var props = new W.TableCellProperties();
        if (CellWidth(col, span) is { } width)
        {
            props.Append(width);
        }

        if (span > 1)
        {
            props.Append(new W.GridSpan { Val = span });
        }

        if (isSpanStart)
        {
            props.Append(new W.VerticalMerge { Val = W.MergedCellValues.Restart });
        }

        var cellLook = Sheet.CellLookFor(entry);
        var cellBorders = CellBordersFor(entry, col, span, 0);
        if (cellLook is { Top: not null } or { Left: not null } or { Bottom: not null } or { Right: not null })
        {
            cellBorders = OverlayBorders(cellBorders, cellLook);
        }

        if (cellBorders is not null)
        {
            props.TableCellBorders = cellBorders;
        }

        if (cellLook?.Fill is { } cellFill)
        {
            props.Append(DocxPropsWriter.Shading(cellFill));
        }
        else if (CellShading(isHeader) is { } shading)
        {
            props.Append(shading);
        }

        if (cellLook?.PaddingPt is { } padding)
        {
            // Поля ячейки из CSS (padding у td/th/entry) — внутренние поля ячейки Word, а не отступы абзаца.
            var twips = DocxPropsWriter.Twips(Math.Clamp(padding, 0, 72)).ToString(CultureInfo.InvariantCulture);
            props.Append(new W.TableCellMargin(
                new W.TopMargin { Width = twips, Type = W.TableWidthUnitValues.Dxa },
                new W.LeftMargin { Width = twips, Type = W.TableWidthUnitValues.Dxa },
                new W.BottomMargin { Width = twips, Type = W.TableWidthUnitValues.Dxa },
                new W.RightMargin { Width = twips, Type = W.TableWidthUnitValues.Dxa }));
        }

        var valign = entry.GetAttribute("valign");
        if (valign == "top")
        {
            props.Append(new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Top });
        }
        else if (valign == "bottom")
        {
            props.Append(new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Bottom });
        }
        else if (valign == "middle")
        {
            props.Append(new W.TableCellVerticalAlignment { Val = W.TableVerticalAlignmentValues.Center });
        }

        var blocks = CellBlocks(entry, isHeader);
        if (entry.GetAttribute("align") is { } align)
        {
            var justification = align switch
            {
                "center" => W.JustificationValues.Center,
                "right" => W.JustificationValues.Right,
                "justify" => W.JustificationValues.Both,
                _ => W.JustificationValues.Left
            };
            foreach (var paragraph in blocks.OfType<W.Paragraph>())
            {
                EnsureParagraphProperties(paragraph).Justification = new W.Justification { Val = justification };
            }
        }

        var cell = new W.TableCell(props);
        cell.Append(blocks);
        return cell;
    }

    /// <summary>
    /// Содержимое ячейки таблицы. Только текст и фразовые элементы — один абзац стиля «текст таблицы» (или «заголовок таблицы» в
    /// шапке). Если внутри есть блоки (<c>p</c>, <c>ul</c>, <c>note</c>…), каждый становится своим абзацем или списком, как вне таблицы:
    /// текст, идущий до блока и между блоками, — абзацем стиля ячейки. Раньше всё вливалось в один абзац сплошным текстом. Последним
    /// в ячейке по схеме OOXML всегда стоит абзац.
    /// </summary>
    private List<OpenXmlCompositeElement> CellBlocks(DitaNode cell, bool isHeader)
    {
        var textStyle = isHeader ? DocxStyleCatalog.TableHeading : DocxStyleCatalog.TableText;
        var styleFirstLine = Sheet.Styles.TryGetValue(textStyle, out var textStyleProps) ? textStyleProps.FirstLinePt : null;
        var result = new List<OpenXmlCompositeElement>();
        using (BlockScope(cell))
        {
            if (!cell.ElementChildren().Any(c => Include(c) && !IsInlineElement(c)))
            {
                result.Add(Para(textStyle, RenderInlineRuns(cell)));
                return result;
            }

            result.AddRange(RenderMixedChildren(cell, 5));
        }

        foreach (var paragraph in result.OfType<W.Paragraph>())
        {
            if (paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value == DocxStyleCatalog.BodyText)
            {
                paragraph.ParagraphProperties.ParagraphStyleId.Val = textStyle;
                if (styleFirstLine is not null && paragraph.ParagraphProperties.Indentation is { FirstLine: not null } indentation)
                {
                    indentation.FirstLine = null;
                    if (!indentation.GetAttributes().Any())
                    {
                        indentation.Remove();
                    }
                }
            }
        }

        if (result.Count == 0 || result[^1] is not W.Paragraph)
        {
            result.Add(new W.Paragraph());
        }

        return result;
    }

    private W.TableCell ContinuationCell(int col, int span)
        => PlaceholderCell(col, span, W.MergedCellValues.Continue);

    /// <summary>Пустая ячейка-заполнитель вместо отфильтрованной или продолжающая вертикальное объединение.</summary>
    private W.TableCell PlaceholderCell(int col, int span, W.MergedCellValues? merge)
    {
        var props = new W.TableCellProperties();
        if (CellWidth(col, span) is { } width)
        {
            props.Append(width);
        }

        if (span > 1)
        {
            props.Append(new W.GridSpan { Val = span });
        }

        if (merge is { } state)
        {
            props.Append(new W.VerticalMerge { Val = state });
        }

        return new W.TableCell(props, new W.Paragraph());
    }

    private W.Table RenderSimpleTable(DitaNode node)
    {
        var headNames = node.Name switch
        {
            "properties" => new[] { "proptypehd", "propvaluehd", "propdeschd" },
            "choicetable" => new[] { "choptionhd", "chdeschd" },
            _ => new[] { "stentry" }
        };
        var rowNames = node.Name switch
        {
            "properties" => new[] { "proptype", "propvalue", "propdesc" },
            "choicetable" => new[] { "choption", "chdesc" },
            _ => new[] { "stentry" }
        };

        var rows = node.ElementChildren().Where(e => e.Name is "strow" or "property" or "chrow").ToList();
        var numCols = Math.Max(1, rows.Select(r => r.ElementChildren().Count(c => rowNames.Contains(c.Name))).DefaultIfEmpty(headNames.Length).Max());

        var outerLook = _tableLook;
        var outerStyle = _tableStyle;
        _tableLook = Sheet.LookFor(node);
        _tableStyle = _options.TableStyleFor?.Invoke(node);
        var table = new W.Table();
        table.Append(TableProperties());
        var outerFractions = _columnFractions;
        _columnFractions = TableLayout.SimpleFractions(node, numCols) is { } fractions && fractions.Length == numCols ? fractions : null;
        table.Append(Grid(numCols));

        var head = node.ElementChildren().FirstOrDefault(e => e.Name is "sthead" or "prophead" or "chhead");
        List<string>? headLabels = node.Name switch
        {
            "properties" => new List<string> { L.Type, L.Value, L.Description },
            "choicetable" => new List<string> { L.Options, L.Description },
            _ => null
        };

        if (head is not null)
        {
            var tr = new W.TableRow(RowProperties(head, isHeader: true, cantSplit: false)!);
            var column = 0;
            foreach (var cell in head.ElementChildren().Where(c => headNames.Contains(c.Name)))
            {
                if (!Include(cell))
                {
                    tr.Append(Cell(new OpenXmlCompositeElement[] { new W.Paragraph() }, isHeader: true, column++));
                    continue;
                }

                tr.Append(Cell(CellBlocks(cell, isHeader: true), isHeader: true, column++));
            }

            table.Append(tr);
        }
        else if (headLabels is not null)
        {
            var tr = new W.TableRow(new W.TableRowProperties(new W.TableHeader()));
            var column = 0;
            foreach (var label in headLabels)
            {
                tr.Append(Cell(new OpenXmlElement[] { new W.Run(new W.RunProperties(new W.Bold()), new W.Text(label)) }, isHeader: true, column++));
            }

            table.Append(tr);
        }

        foreach (var row in rows)
        {
            if (!Include(row))
            {
                continue; // строка simpletable исключена целиком
            }

            var tr = new W.TableRow();
            if (RowProperties(row, isHeader: false, cantSplit: false) is { } rowProperties)
            {
                tr.Append(rowProperties);
            }

            var column = 0;
            foreach (var cell in row.ElementChildren().Where(c => rowNames.Contains(c.Name)))
            {
                if (!Include(cell))
                {
                    tr.Append(Cell(new OpenXmlCompositeElement[] { new W.Paragraph() }, isHeader: false, column++));
                    continue;
                }

                tr.Append(Cell(CellBlocks(cell, isHeader: false), isHeader: false, column++));
            }

            table.Append(tr);
        }

        _columnFractions = outerFractions;
        _tableLook = outerLook;
        _tableStyle = outerStyle;
        return table;
    }

    /// <summary>Границы ячейки, заданные CSS для неё самой (`td { border-bottom: … }`), поверх границ таблицы: сторона без правила остаётся прежней.</summary>
    private static W.TableCellBorders OverlayBorders(W.TableCellBorders? current, DocxCellLook? look)
    {
        var borders = current ?? new W.TableCellBorders();
        T? Replace<T>(T? existing, DocxBorder? spec) where T : W.BorderType, new() =>
            spec is null ? existing : DocxPropsWriter.Border(new T(), spec);

        // Порядок сторон в tcBorders строгий: top, start/left, bottom, end/right.
        var top = Replace(borders.TopBorder, look?.Top);
        var left = Replace(borders.LeftBorder, look?.Left);
        var bottom = Replace(borders.BottomBorder, look?.Bottom);
        var right = Replace(borders.RightBorder, look?.Right);
        var result = new W.TableCellBorders();
        if (top is not null) { result.Append(top.CloneNode(true)); }
        if (left is not null) { result.Append(left.CloneNode(true)); }
        if (bottom is not null) { result.Append(bottom.CloneNode(true)); }
        if (right is not null) { result.Append(right.CloneNode(true)); }
        return result;
    }

    // Доли ширины столбцов текущей таблицы (из colwidth / relcolwidth) — null, если не заданы.
    private double[]? _columnFractions;

    /// <summary>Сетка таблицы: при заданных долях — ширины столбцов от типовой ширины текста A4.</summary>
    private W.TableGrid Grid(int columns)
    {
        const double textWidthTwips = 9638; // 170 мм — таблица всё равно растягивается на 100 %
        var grid = new W.TableGrid();
        for (var i = 0; i < columns; i++)
        {
            grid.Append(_columnFractions is { } fractions
                ? new W.GridColumn { Width = ((int)Math.Round(fractions[i] * textWidthTwips)).ToString(CultureInfo.InvariantCulture) }
                : new W.GridColumn());
        }

        return grid;
    }

    /// <summary>Ширина ячейки — доля ширины таблицы (в пятидесятых долях процента, как требует OOXML).</summary>
    private W.TableCellWidth? CellWidth(int col, int span)
    {
        if (_columnFractions is not { } fractions || col < 0 || col >= fractions.Length)
        {
            return null;
        }

        var share = fractions.Skip(col).Take(Math.Max(1, span)).Sum();
        return new W.TableCellWidth { Type = W.TableWidthUnitValues.Pct, Width = ((int)Math.Round(share * 5000)).ToString(CultureInfo.InvariantCulture) };
    }

    /// <summary>Свойства строки в порядке схемы: cantSplit, trHeight (row-height-Nmm), tblHeader.</summary>
    private static W.TableRowProperties? RowProperties(DitaNode? row, bool isHeader, bool cantSplit)
    {
        var children = new List<OpenXmlElement>();
        if (cantSplit)
        {
            children.Add(new W.CantSplit());
        }

        if (row is not null && TableLayout.RowHeightMm(row) is { } mm)
        {
            children.Add(new W.TableRowHeight { Val = (uint)Math.Round(mm * 1440 / 25.4), HeightType = W.HeightRuleValues.AtLeast });
        }

        if (isHeader)
        {
            children.Add(new W.TableHeader());
        }

        return children.Count == 0 ? null : new W.TableRowProperties(children);
    }
}
