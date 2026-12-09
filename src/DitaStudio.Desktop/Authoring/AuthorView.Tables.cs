using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Authoring;

// Таблицы в режиме «Автор»: сетка CALS (с объединёнными ячейками) и simpletable — как в WPF-версии.
public sealed partial class AuthorView
{
    private Control BuildCalsTable(DitaNode node)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };

        if (node.FirstElement("title") is { } title)
        {
            var titleEditor = CreateEditor(InlineContent.FromNode(title));
            titleEditor.FontWeight = FontWeight.SemiBold;
            titleEditor.Margin = new Thickness(0, 0, 0, 4);
            stack.Children.Add(WithTitleBadge(title, titleEditor)); // слева — «Таблица N.»
        }

        // Границы ячеек (frame, rowsep, colsep) — если таблица оформлена не по умолчанию.
        _authorCellBorders = CalsBorders.IsCustom(node) ? CalsBorders.Compute(node) : null;
        foreach (var tgroup in node.ElementChildren().Where(e => e.Name == "tgroup"))
        {
            var rows = new List<DitaNode>();
            if (tgroup.FirstElement("thead") is { } head)
            {
                rows.AddRange(head.ElementChildren().Where(r => r.Name == "row"));
            }

            var headerCount = rows.Count;
            if (tgroup.FirstElement("tbody") is { } body)
            {
                rows.AddRange(body.ElementChildren().Where(r => r.Name == "row"));
            }

            stack.Children.Add(BuildCalsGrid(tgroup, rows, headerCount));
        }

        // Прозрачный фон: щелчок по полям над и под таблицей попадает в рамку и выделяет таблицу целиком.
        var border = new Border { Child = stack, Background = Brushes.Transparent };
        AttachSelection(border, node);
        return border;
    }

    /// <summary>Сетка CALS-таблицы с учётом объединённых ячеек (namest/nameend, morerows).
    /// Колонка ячейки берётся из colspec (если он есть), иначе — из позиции по порядку.</summary>
    private Control BuildCalsGrid(DitaNode tgroup, List<DitaNode> rows, int headerCount)
    {
        var colNames = ReadColumnNames(tgroup, rows);
        var columns = colNames.Count;

        var grid = new Grid();
        var fractions = TableLayout.CalsFractions(tgroup) is { } f && f.Length == columns ? f : null;
        for (var c = 0; c < columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(fractions?[c] * 100 ?? 1, GridUnitType.Star));
        }

        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(RowDefinitionFor(rows[r]));
        }

        // occupied[r, c] — колонка занята объединением ячейки из более ранней строки (rowspan).
        var occupied = new bool[rows.Count, Math.Max(columns, 1)];
        for (var r = 0; r < rows.Count; r++)
        {
            PlaceCalsRowCells(grid, rows, r, columns, headerCount, colNames, occupied);
        }

        TableResizeHandles.Attach(grid,
            weights => ResizeTable(Loc.T("Author_ColumnWidth"), () => TableLayout.SetCalsWidths(tgroup, weights)),
            (row, height) => ResizeTable(Loc.T("Author_RowHeight"), () => TableLayout.SetRowHeight(rows[row], ToMm(height))));
        return grid;
    }

    /// <summary>Строка сетки: высота по содержимому, но не меньше заданной классом row-height-Nmm.</summary>
    private static RowDefinition RowDefinitionFor(DitaNode row) => new(GridLength.Auto)
    {
        MinHeight = TableLayout.RowHeightMm(row) is { } mm ? mm * 96 / 25.4 : 0
    };

    private static double? ToMm(double? pixels) => pixels is { } px && px > 0 ? px * 25.4 / 96 : null;

    /// <summary>Ширина столбцов или высота строки, заданные мышью: в модель, с точкой отмены.</summary>
    private void ResizeTable(string description, Action change)
    {
        BeforeStructuralEdit?.Invoke(this, description);
        change();
        Modified();
    }

    private void PlaceCalsRowCells(Grid grid, List<DitaNode> rows, int r, int columns, int headerCount, List<string> colNames, bool[,] occupied)
    {
        var isHeader = r < headerCount;
        var cursor = 0;

        foreach (var entry in rows[r].ElementChildren().Where(e => e.Name == "entry"))
        {
            while (cursor < columns && occupied[r, cursor])
            {
                cursor++;
            }

            var colSpan = 1;
            var namest = entry.GetAttribute("namest");
            var nameend = entry.GetAttribute("nameend");
            if (!string.IsNullOrEmpty(namest) && !string.IsNullOrEmpty(nameend))
            {
                var startIdx = colNames.IndexOf(namest!);
                var endIdx = colNames.IndexOf(nameend!);
                if (startIdx >= 0 && endIdx >= startIdx)
                {
                    colSpan = endIdx - startIdx + 1;
                }
            }

            var rowSpan = int.TryParse(entry.GetAttribute("morerows"), out var more) && more > 0 ? more + 1 : 1;

            var cell = BuildCell(entry, isHeader, cursor == 0, r == 0);
            Grid.SetRow(cell, r);
            Grid.SetColumn(cell, Math.Min(cursor, Math.Max(columns - 1, 0)));
            Grid.SetColumnSpan(cell, Math.Max(1, Math.Min(colSpan, columns - cursor)));
            Grid.SetRowSpan(cell, Math.Max(1, Math.Min(rowSpan, rows.Count - r)));
            grid.Children.Add(cell);

            for (var rr = r; rr < Math.Min(r + rowSpan, rows.Count); rr++)
            {
                for (var cc = cursor; cc < Math.Min(cursor + colSpan, columns); cc++)
                {
                    occupied[rr, cc] = true;
                }
            }

            cursor += colSpan;
        }
    }

    private Dictionary<DitaNode, CellBorders>? _authorCellBorders;

    private Border BuildCell(DitaNode? cellNode, bool isHeader, bool firstColumn, bool firstRow)
    {
        // Без ячейки-модели (пустое место сетки) и у обычных таблиц — прежняя рамка; у «своих» — линии по frame/rowsep/colsep.
        var thickness = new Thickness(firstColumn ? 1 : 0, firstRow ? 1 : 0, 1, 1);
        if (cellNode is not null && _authorCellBorders is not null && _authorCellBorders.TryGetValue(cellNode, out var cellBorders))
        {
            thickness = new Thickness(cellBorders.Left ? 1 : 0, cellBorders.Top ? 1 : 0, cellBorders.Right ? 1 : 0, cellBorders.Bottom ? 1 : 0);
        }

        var border = new Border
        {
            BorderThickness = thickness,
            Padding = new Thickness(7, 5, 7, 5),
            Background = Brushes.Transparent
        };
        Themed(border, Border.BorderBrushProperty, "Line");
        if (isHeader)
        {
            Themed(border, Border.BackgroundProperty, "SurfaceAlt");
        }

        if (cellNode is null)
        {
            border.Child = new TextBlock();
            return border;
        }

        if (IsLoneImageCell(cellNode))
        {
            var image = cellNode.Children.First(c => c is { Kind: NodeKind.Element, Name: "image" });
            var stack = new StackPanel();
            stack.Children.Add(BuildTextBlockRow(cellNode, InlineContent.Segment(cellNode, null, image)));
            stack.Children.Add(BuildImageBlock(image));
            stack.Children.Add(BuildTextBlockRow(cellNode, InlineContent.Segment(cellNode, image, null)));
            stack.VerticalAlignment = ValignOf(cellNode);
            border.Child = stack;
            AttachSelection(border, cellNode);
            return border;
        }

        if (InlineContent.HasStructuralChildren(cellNode))
        {
            // Ячейка из абзацев или со списком — вложенные блоки как в тексте топика.
            var container = BuildContainer(cellNode, 0, headerText: null, backgroundKey: null);
            container.VerticalAlignment = ValignOf(cellNode);
            border.Child = container;
            AttachSelection(border, cellNode);
            return border;
        }

        var editor = CreateEditor(InlineContent.FromNode(cellNode));
        editor.FontWeight = isHeader ? FontWeight.SemiBold : FontWeight.Normal;
        ApplyBlockFormat(editor, cellNode);
        // Серая (цветная у правок) пометка — и у ячейки: продукт, правка track changes, помеченные слова внутри.
        var content = AttributeNotesEnabled && AttributeNote(cellNode) is { } note
            ? WithAttributeNote(note, editor, NoteStatus(cellNode))
            : editor;
        content.VerticalAlignment = ValignOf(cellNode);
        border.Child = content;
        AttachSelection(border, cellNode);
        return border;
    }

    /// <summary>Вертикальное выравнивание содержимого ячейки CALS: @valign → Avalonia; по умолчанию — верх.</summary>
    private static VerticalAlignment ValignOf(DitaNode cellNode) => cellNode.GetAttribute("valign") switch
    {
        "middle" => VerticalAlignment.Center,
        "bottom" => VerticalAlignment.Bottom,
        _ => VerticalAlignment.Top
    };

    /// <summary>Содержимое ячейки — ровно одна картинка в строке (без значащего текста): нужны пустые строки над/под ней.
    /// Пробельные текстовые узлы красивого форматирования XML не считаются.</summary>
    private static bool IsLoneImageCell(DitaNode cellNode)
    {
        var children = cellNode.Children
            .Where(c => c.Kind != NodeKind.Text || !string.IsNullOrWhiteSpace(c.Value))
            .ToList();
        return children.Count == 1 && children[0] is { Kind: NodeKind.Element, Name: "image" };
    }

    /// <summary>Имена колонок из colspec; если их нет — "c1".."cN" по числу колонок в строках.
    /// Ничего не меняет в документе — только читает.</summary>
    private static List<string> ReadColumnNames(DitaNode tgroup, List<DitaNode> rows)
    {
        var colspecs = tgroup.ElementChildren().Where(e => e.Name == "colspec").ToList();
        if (colspecs.Count > 0)
        {
            return colspecs.Select((spec, i) => spec.GetAttribute("colname") is { Length: > 0 } name ? name : $"c{i + 1}").ToList();
        }

        var count = int.TryParse(tgroup.GetAttribute("cols"), out var cols) && cols > 0
            ? cols
            : rows.Count == 0 ? 1 : rows.Max(r => r.ElementChildren().Count(c => c.Name == "entry"));

        return Enumerable.Range(1, Math.Max(count, 1)).Select(i => $"c{i}").ToList();
    }

    private Control BuildSimpleTable(DitaNode node)
    {
        var headNames = node.Name switch
        {
            "properties" => new[] { "proptypehd", "propvaluehd", "propdeschd" },
            "choicetable" => new[] { "choptionhd", "chdeschd" },
            _ => new[] { "stentry" }
        };
        var cellNames = node.Name switch
        {
            "properties" => new[] { "proptype", "propvalue", "propdesc" },
            "choicetable" => new[] { "choption", "chdesc" },
            _ => new[] { "stentry" }
        };

        var rows = new List<DitaNode>();
        if (node.ElementChildren().FirstOrDefault(e => e.Name is "sthead" or "prophead" or "chhead") is { } head)
        {
            rows.Add(head);
        }

        var headerCount = rows.Count;
        rows.AddRange(node.ElementChildren().Where(e => e.Name is "strow" or "property" or "chrow"));

        var allNames = headNames.Concat(cellNames).ToArray();
        var columns = rows.Count == 0 ? 1 : rows.Max(r => r.ElementChildren().Count(c => allNames.Contains(c.Name)));

        var grid = new Grid();
        var fractions = TableLayout.SimpleFractions(node, columns) is { } f && f.Length == columns ? f : null;
        for (var c = 0; c < columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(fractions?[c] * 100 ?? 1, GridUnitType.Star));
        }

        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(RowDefinitionFor(rows[r]));
            var cells = rows[r].ElementChildren().Where(c => allNames.Contains(c.Name)).ToList();
            for (var c = 0; c < columns; c++)
            {
                var cell = BuildCell(c < cells.Count ? cells[c] : null, r < headerCount, c == 0, r == 0);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        TableResizeHandles.Attach(grid,
            weights => ResizeTable(Loc.T("Author_ColumnWidth"), () => TableLayout.SetSimpleWidths(node, weights)),
            (row, height) => ResizeTable(Loc.T("Author_RowHeight"), () => TableLayout.SetRowHeight(rows[row], ToMm(height))));

        var border = new Border { Child = grid, Margin = new Thickness(0, 10, 0, 10) };
        AttachSelection(border, node);
        return border;
    }
}
