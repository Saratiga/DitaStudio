using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Authoring;

// Выделение ячеек CALS-таблицы мышью (прямоугольник, как в Word): подсветка, протяжка от ячейки к ячейке, Shift+щелчок, Delete и меню
// действий. Сами действия (строки, столбцы, объединение, границы…) — в AuthorSurfaceBase.Cells.
public sealed partial class AuthorView
{
    // Подсветка выделенной ячейки: поверх содержимого — полупрозрачная заливка акцентным цветом. Рамка ячейки и её фон не трогаются,
    // поэтому снять подсветку — вернуть содержимое на место.
    private sealed class CellTint
    {
        public required Border Cell { get; init; }

        public required Control Content { get; init; }

        public required Grid Host { get; init; }
    }

    /// <summary>Копирует (или вырезает) выделенные ячейки в системный буфер обмена текстом с табуляциями — так же их понимают Excel и Word.</summary>
    private async Task CopyCellsAsync(bool cut)
    {
        if (Surface.CopySelectedCells(cut) is not { } text)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }

        StatusRequested?.Invoke(this, Loc.T("Author_CellsCopied0", text.Split('\n').Length));
    }

    /// <summary>Ctrl+V при выделенных ячейках: ячейки из буфера ложатся от левой верхней выделенной; блоки DITA — в первую выделенную ячейку.</summary>
    private async Task PasteIntoSelectedCellsAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var text = clipboard is null ? null : await clipboard.TryGetTextAsync();
        text ??= TableClipboard.LastCopied?.Text ?? BlockClipboard.LastCopiedText;
        if (text is null || PasteTabularText(null, text))
        {
            return;
        }

        if (BlockClipboard.Parse(text) is { } blocks && Surface.CellSelection is { } selection &&
            Surface.SelectedCellGrid is CellGrid grid && ReferenceEquals(grid.Table, selection.Table) &&
            grid.At(selection.Range.Row0, selection.Range.Col0) is { } first && BlockClipboard.FindInsertion(first.Entry, blocks) is { } place)
        {
            BlockClipboard.MakeIdsUnique(Document!, blocks);
            Surface.InsertBlocks(place.Parent, place.Index, blocks);
        }
    }

    /// <summary>Вставляет текст с табуляциями таблицей: в ячейки от курсора (внутри таблицы) или новой таблицей после блока. false — это обычный текст.</summary>
    private bool PasteTabularText(DitaNode? from, string text)
    {
        if (Surface.PasteCells(text, from) is { } result)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_CellsPasted0", result.Written) +
                                          (result.AddedRows > 0 ? Loc.T("Author_CellsPastedRowsAdded1", result.AddedRows) : string.Empty) +
                                          (result.SkippedColumns > 0 ? Loc.T("Author_CellsPastedColumnsDropped1", result.SkippedColumns) : string.Empty) + ".");
            return true;
        }

        // Вне таблицы многострочный текст без табуляций остаётся текстом; с табуляциями (Excel, Word) становится таблицей.
        return from is not null && text.Contains('\t') && Surface.PasteAsTable(text);
    }

    private readonly List<CellTint> _tints = new();
    private DitaNode? _cellTable;
    private ITableCellGrid? _selectedCellGrid;
    private CellRange _cellRange;
    private bool _cellDragging;

    /// <summary>Выделенные ячейки: таблица и прямоугольник; null — ячейки не выделены.</summary>
    public (DitaNode Table, CellRange Range)? SelectedCells => _cellTable is { } table ? (table, _cellRange) : null;

    /// <summary>Сетка, по которой построено текущее выделение; сохраняет конкретный tgroup, а не первую группу table.</summary>
    public ITableCellGrid? SelectedCellGrid => _selectedCellGrid;

    /// <summary>Выделенные ячейки (узлы <c>entry</c>/<c>stentry</c>…) по порядку; пусто — не выделены.</summary>
    public IReadOnlyList<DitaNode> SelectedCellEntries =>
        _selectedCellGrid is { } current ? current.CellsIn(_cellRange).Select(c => c.Entry).ToList() : Array.Empty<DitaNode>();

    /// <summary>Выделяет прямоугольник ячеек (расширяется до целых объединённых ячеек). false — нет такой таблицы или ячеек.</summary>
    public bool SelectCellRange(DitaNode node, CellRange range, bool focus = false) =>
        TableCellGrid.Of(node) is { } grid && SelectCellRange(grid, range, focus);

    /// <summary>Выделяет прямоугольник по уже найденной сетке: у CALS с несколькими tgroup это именно нужная группа.</summary>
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
        if (focus)
        {
            Focus();
        }

        SelectionChanged?.Invoke(this, EventArgs.Empty); // панель инструментов и атрибуты обновляются
        return true;
    }

    /// <summary>Снимает выделение ячеек (подсветка уходит, содержимое возвращается на место).</summary>
    public void ClearCellSelection()
    {
        foreach (var tint in _tints)
        {
            tint.Host.Children.Remove(tint.Content);
            tint.Cell.Child = tint.Content;
        }

        _tints.Clear();
        _cellTable = null;
        _selectedCellGrid = null;
        _cellRange = default;
    }

    // Ячейка таблицы (entry, stentry, proptype, choption…), в которой лежит узел; null — узел не в ячейке таблицы.
    private static DitaNode? TableCellOf(DitaNode node) =>
        TableCommands.CellOf(node) is { } cell && TableCellGrid.Of(cell)?.CellOf(cell) is not null ? cell : null;

    // Ячейка сетки, над которой указатель; вне таблицы (если уже тянем по ячейкам) — ближайшая.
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

    private bool IsOverSelectedCell(Point position) =>
        _tints.Any(t => t.Cell.TranslatePoint(new Point(0, 0), this) is { } top && new Rect(top, t.Cell.Bounds.Size).Contains(position));

    // Протяжка и Shift+щелчок: true — это выделение ячеек, событие обработано.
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
                ClearCellSelection(); // указатель вернулся в начальную ячейку — снова выделение текста
            }

            return false;
        }

        _cellDragging = true;
        SelectCellRange(grid, range);
        return true;
    }

    private void MenuStatus(string message) => StatusRequested?.Invoke(this, message);

    private static MenuItem Item(string header, Action click, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => click();
        return item;
    }

    /// <summary>Меню по правой кнопке на выделенных ячейках: строки и столбцы, объединение, очистка, выравнивание, границы.</summary>
    /// <summary>Пункт «Наименование таблицы…» в меню ячеек: окно наименования показывает оболочка.</summary>
    public event EventHandler? CaptionNameRequested;

    public void ShowCellMenu() => AuthorMenus.Open(BuildCellMenu(), this);

    /// <summary>Меню действий над выделенными ячейками (для окна и тестов).</summary>
    public ContextMenu BuildCellMenu()
    {
        var selection = SelectedCells;
        var grid = selection is not null && SelectedCellGrid is { } selectedGrid && ReferenceEquals(selectedGrid.Table, selection.Value.Table)
            ? selectedGrid
            : null;
        var cals = grid as CellGrid;
        var range = grid is not null && selection is { } sel ? grid.Expand(sel.Range) : default;
        var rows = grid is null ? 0 : range.Rows;
        var columns = grid is null ? 0 : range.Columns;
        var canMerge = cals is not null && TableRanges.CanMerge(cals.Tgroup, range);
        var single = cals is not null && grid is not null && grid.CellsIn(range).Count == 1 && grid.CellsIn(range)[0] is { ColSpan: > 1 } or { RowSpan: > 1 };
        // Строки/столбцы диапазоном — только CALS: в simpletable TableCommands работает с первой ячейкой,
        // поэтому при выделении нескольких строк (столбцов) пункт не предлагаем.
        var rowEdit = grid is not null && (cals is not null || range.Rows == 1);
        var columnEdit = grid is not null && (cals is not null || range.Columns == 1);
        // Выравнивание колонок работает в обеих сетках: нужны только минимум две выделенные колонки.
        var canEqualize = grid is not null && TableColumnLayoutOperations.CanEqualize(grid, range);
        var canMakeHeader = grid is not null && TableHeaderOperations.Plan(grid, range) is not null;

        void Edit(TableOperation operation, string done)
        {
            if (Surface.EditCurrentTable(operation))
            {
                MenuStatus(done);
            }
            else
            {
                MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
            }
        }

        var align = new MenuItem
        {
            Header = Loc.T("Author_Align"),
            IsEnabled = cals is not null,
            ItemsSource = TextFormatting.Alignments.Select(a => (Control)Item(a.Label, () =>
            {
                if (cals is null)
                {
                    return;
                }

                if (Surface.SetCurrentBlockFormat(TextFormatting.AlignPrefix, a.Token))
                {
                    MenuStatus(Loc.T("Author_CellAlignment") + a.Label.ToLowerInvariant() + ".");
                }
                else
                {
                    MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
                }
            })).ToList()
        };

        var valign = new MenuItem
        {
            Header = Loc.T("Author_Valign"),
            IsEnabled = cals is not null,
            ItemsSource = TextFormatting.Valigns.Select(v => (Control)Item(v.Label, () =>
            {
                if (cals is null)
                {
                    return;
                }

                if (Surface.SetCellValign(v.Token))
                {
                    MenuStatus(Loc.T("Author_CellVerticalAlignment") + v.Label.ToLowerInvariant() + ".");
                }
                else
                {
                    MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
                }
            })).ToList()
        };

        // Список продуктов читается из проекта в момент открытия меню; без него подменю недоступно с подсказкой о списке продуктов.
        var products = Project?.Products ?? Array.Empty<ProductInfo>();
        var productMenu = new MenuItem
        {
            Header = Loc.T("Author_Product"),
            IsEnabled = products.Count > 0,
            ItemsSource = products.Select(product => (Control)Item(product.Name, () =>
            {
                var count = selection is not null && grid is not null ? TableProductAssignment.Targets(grid, range).Count : 0;
                if (Surface.AssignProductToSelectedCells(product.Name))
                {
                    MenuStatus(Loc.T("Author_ProductAssigned01", product.Name, count));
                }
                else
                {
                    MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
                }
            })).ToList()
        };
        if (products.Count == 0)
        {
            ToolTip.SetTip(productMenu, Loc.T("Attr_ProductListEmpty"));
            ToolTip.SetShowOnDisabled(productMenu, true);
        }

        var items = new List<Control>
        {
            Item(Loc.T("Menu_TableName"), () =>
            {
                if (cals is not null)
                {
                    CaptionNameRequested?.Invoke(this, EventArgs.Empty);
                }
            }, cals is not null),
            new Separator(),
            Item(Loc.T("Menu_InsertRowAbove"), () => Edit(TableOperation.InsertRowAbove, rows > 1 ? Loc.T("Author_RowsInsertedAbove0", rows) : Loc.T("Author_RowInsertedAbove")), rowEdit),
            Item(Loc.T("Menu_InsertRowBelow"), () => Edit(TableOperation.InsertRowBelow, rows > 1 ? Loc.T("Author_RowsInsertedBelow0", rows) : Loc.T("Author_RowInsertedBelow")), rowEdit),
            Item(Loc.T("Menu_InsertColumnLeft"), () => Edit(TableOperation.InsertColumnLeft, columns > 1 ? Loc.T("Author_ColumnsInsertedToTheLeft0", columns) : Loc.T("Author_ColumnInsertedToTheLeft")), columnEdit),
            Item(Loc.T("Menu_InsertColumnRight"), () => Edit(TableOperation.InsertColumnRight, columns > 1 ? Loc.T("Author_ColumnsInsertedToTheRight0", columns) : Loc.T("Author_ColumnInsertedToTheRight")), columnEdit),
            new Separator(),
            Item(rows > 1 ? Loc.T("Author_DeleteRows0", rows) : Loc.T("Menu_DeleteRow"), () => Edit(TableOperation.DeleteRow, Loc.T("Author_RowsDeleted")), rowEdit),
            Item(columns > 1 ? Loc.T("Author_DeleteColumns0", columns) : Loc.T("Menu_DeleteColumn"), () => Edit(TableOperation.DeleteColumn, Loc.T("Author_ColumnsDeleted")), columnEdit),
            new Separator(),
            Item(Loc.T("Author_MergeCells"), () =>
            {
                MenuStatus(Surface.MergeCurrentCellRight() ? Loc.T("Author_CellsMerged") : Loc.T("Author_TheseCellsCannotBeMergedA"));
            }, canMerge),
            Item(Loc.T("Menu_SplitCell"), () => Edit(TableOperation.SplitCell, Loc.T("Author_CellSplit")), single),
            Item(Loc.T("Author_EqualColumnWidths"), () =>
            {
                if (Surface.EqualizeSelectedColumns())
                {
                    MenuStatus(Loc.T("Author_EqualColumnWidthsDone"));
                }
                else
                {
                    MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
                }
            }, canEqualize),
            Item(Loc.T("Author_ClearContents"), () =>
            {
                if (cals is null)
                {
                    return;
                }

                if (Surface.ClearSelectedCells())
                {
                    MenuStatus(Loc.T("Author_CellContentsCleared"));
                }
                else
                {
                    MenuStatus(Loc.T("Author_ThisIsNotPossibleTheTable"));
                }
            }, cals is not null),
            align,
            valign,
            new MenuItem { Header = Loc.T("Menu_Borders"), IsEnabled = cals is not null, ItemsSource = BorderMenuItems((edges, label) => ApplyBorders(edges, label)) },
            productMenu
        };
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
        return new ContextMenu { ItemsSource = items };
    }

    private void ApplyBorders(BorderEdges edges, string label)
    {
        switch (Surface.SetCellBorders(edges))
        {
            case null:
                MenuStatus(Loc.T("Author_BordersTheCursorMustBeIn"));
                break;
            case false:
                MenuStatus(Loc.T("Author_0ATableEdgeIsSet", label));
                break;
            default:
                MenuStatus(Loc.T("Author_0Done", label));
                break;
        }
    }

    /// <summary>Пункты меню «Границы» как в Word: нижняя, верхняя, левая, правая; нет, все, внешние, внутренние; внутренняя горизонтальная и вертикальная.</summary>
    public static List<Control> BorderMenuItems(Action<BorderEdges, string> apply)
    {
        MenuItem Edge(string label, BorderEdges edges) => Item(label, () => apply(edges, label));
        return new List<Control>
        {
            Edge(Loc.T("Author_BottomBorder"), BorderEdges.Bottom),
            Edge(Loc.T("Author_TopBorder"), BorderEdges.Top),
            Edge(Loc.T("Author_LeftBorder"), BorderEdges.Left),
            Edge(Loc.T("Author_RightBorder"), BorderEdges.Right),
            new Separator(),
            Edge(Loc.T("Author_NoBorder"), BorderEdges.None),
            Edge(Loc.T("Menu_AllBorders"), BorderEdges.All),
            Edge(Loc.T("Author_OutsideBorders"), BorderEdges.Outer),
            Edge(Loc.T("Author_InsideBorders"), BorderEdges.Inner),
            new Separator(),
            Edge(Loc.T("Author_InsideHorizontalBorder"), BorderEdges.InnerHorizontal),
            Edge(Loc.T("Author_InsideVerticalBorder"), BorderEdges.InnerVertical)
        };
    }
}
