using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Localization;

namespace DitaStudio.Presentation.Authoring;

// Действия над выделенными ячейками CALS-таблицы (прямоугольник, выбранный мышью): строки и столбцы по числу выделенного, объединение,
// очистка, выравнивание, границы как в Word. Само выделение (какие ячейки и как подсвечены) хранит оболочка.
public abstract partial class AuthorSurfaceBase
{
    /// <summary>Выделенные ячейки: таблица и прямоугольник (строки и столбцы с 0). Null — ячейки не выделены.</summary>
    public virtual (DitaNode Table, CellRange Range)? CellSelection => null;

    /// <summary>Конкретная сетка текущего выделения; нужна для выбора tgroup CALS.</summary>
    public virtual ITableCellGrid? SelectedCellGrid => null;

    /// <summary>Текущее выделение сделано явной командой «Выделить строку» (важно для одноколоночной таблицы).</summary>
    public virtual bool SelectedCellsAreWholeRow => false;

    public bool HasCellSelection => CellSelection is not null;

    /// <summary>Цели вкладки «Атрибуты» для текущего выделения: строки целиком или выделенные ячейки.</summary>
    public IReadOnlyList<DitaNode> SelectedCellProductTargets =>
        SelectedGridTarget() is { } target
            ? TableProductAssignment.Targets(target.Grid, target.Range, SelectedCellsAreWholeRow)
            : Array.Empty<DitaNode>();

    /// <summary>Выделяет ячейки прямоугольника (null — снимает выделение). Оболочка подсвечивает их; без неё — ничего не делает.</summary>
    protected virtual void ReselectCells(DitaNode table, CellRange? range, bool focus = true, bool notify = true, bool? wholeRow = null)
    {
    }

    /// <summary>Восстановление выбора по конкретной сетке; не подменяет SelectedCells.Table на tgroup.</summary>
    protected virtual void ReselectCells(ITableCellGrid grid, CellRange? range, bool focus = true, bool notify = true, bool? wholeRow = null) =>
        ReselectCells(grid.Table, range, focus, notify, wholeRow);

    /// <summary>Сетка и раскрытый диапазон текущего выделения. Сетка — конкретная (SelectedCellGrid), а не первая tgroup
    /// внешней table; null — выделения нет или сетка не соответствует SelectedCells.Table.</summary>
    private (ITableCellGrid Grid, CellRange Range)? SelectedGridTarget()
    {
        if (CellSelection is not { } selection || SelectedCellGrid is not { } grid ||
            !ReferenceEquals(grid.Table, selection.Table))
        {
            return null;
        }

        return (grid, grid.Expand(selection.Range));
    }

    /// <summary>Ячейки, на которые действует команда: выделенный прямоугольник или (если выделения нет) ячейка под курсором как диапазон из одной ячейки.</summary>
    private (DitaNode Table, DitaNode Tgroup, CellGrid Grid, CellRange Range)? CellTarget()
    {
        if (CellSelection is not null)
        {
            return SelectedGridTarget() is { } selection && selection.Grid is CellGrid selectedGrid
                ? (selectedGrid.Table, selectedGrid.Tgroup, selectedGrid, selection.Range)
                : null;
        }

        if (CurrentNode is { } node && TableCommands.CellOf(node) is { Name: "entry" } cell && cell.Closest("table") is { } table &&
            CellGrid.Of(cell) is { } grid && grid.CellOf(cell) is { } gridCell)
        {
            return (table, grid.Tgroup, grid, new CellRange(gridCell.Row, gridCell.LastRow, gridCell.Col, gridCell.LastCol));
        }

        return null;
    }

    /// <summary>Строки и столбцы по выделенным ячейкам (столько, сколько выделено). Null — выделения нет (работает обычная команда по ячейке под курсором).</summary>
    private bool? EditSelectedCells(TableOperation operation)
    {
        if (Document is null || SelectedGridTarget() is not { } target || target.Grid is not CellGrid grid)
        {
            return null;
        }

        var range = target.Range;
        if (operation == TableOperation.SplitCell)
        {
            return null; // разделяется одна ячейка — обычной командой по ячейке под курсором
        }

        FlushPendingEdits();
        BeforeStructuralEdit(TableCommands.Describe(operation) + (range.Rows > 1 && operation is TableOperation.InsertRowAbove or TableOperation.InsertRowBelow or TableOperation.DeleteRow ||
                                                                  range.Columns > 1 && operation is TableOperation.InsertColumnLeft or TableOperation.InsertColumnRight or TableOperation.DeleteColumn
            ? Loc.T("Msg_Selected")
            : string.Empty));
        var count = operation switch
        {
            TableOperation.InsertRowAbove => TableRanges.InsertRows(grid.Tgroup, range, above: true),
            TableOperation.InsertRowBelow => TableRanges.InsertRows(grid.Tgroup, range, above: false),
            TableOperation.DeleteRow => TableRanges.DeleteRows(grid.Tgroup, range),
            TableOperation.InsertColumnLeft => TableRanges.InsertColumns(grid.Tgroup, range, left: true),
            TableOperation.InsertColumnRight => TableRanges.InsertColumns(grid.Tgroup, range, left: false),
            _ => TableRanges.DeleteColumns(grid.Tgroup, range)
        };
        if (count == 0)
        {
            return false;
        }

        var table = grid.Table;
        var holder = table.Parent;
        var focus = CellGrid.Of(grid.Tgroup)?.Cells.FirstOrDefault()?.Entry ?? table;
        CurrentNode = focus;
        Changed(FirstEditable(focus), holder, table);
        ReselectCells(grid, null); // строки и столбцы сдвинулись — выделение снимается, курсор в таблице
        return true;
    }

    /// <summary>Объединяет выделенные ячейки в одну. Null — выделено меньше двух ячеек (работает обычное «объединить с соседней»); false — нельзя.</summary>
    public bool? MergeSelectedCells()
    {
        if (Document is null || SelectedGridTarget() is not { } target || target.Grid is not CellGrid grid)
        {
            return null;
        }

        var range = target.Range;
        if (grid.CellsIn(range).Count < 2)
        {
            return null;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_MergeSelectedCells"));
        if (TableRanges.Merge(grid.Tgroup, range) is not { } merged)
        {
            return false;
        }

        var table = grid.Table;
        CurrentNode = merged;
        Changed(FirstEditable(merged), table.Parent, table);
        var after = CellGrid.Of(grid.Tgroup);
        ReselectCells(after ?? grid, after?.CellOf(merged) is { } cell ? new CellRange(cell.Row, cell.LastRow, cell.Col, cell.LastCol) : null);
        return true;
    }

    /// <summary>
    /// Копирует выделенные ячейки: возвращает текст для буфера обмена (табуляции и переводы строк, как у Excel); разметка ячеек запоминается
    /// в <see cref="TableClipboard.LastCopied"/>. <paramref name="cut"/> — после копирования ячейки очищаются. Null — ячейки не выделены.
    /// </summary>
    public string? CopySelectedCells(bool cut)
    {
        if (Document is null || SelectedGridTarget() is not { } target || target.Grid is not CellGrid grid)
        {
            return null;
        }

        FlushPendingEdits();
        var copied = TableClipboard.Copy(grid, target.Range);
        TableClipboard.LastCopied = copied;
        if (cut)
        {
            ClearSelectedCells();
        }

        return copied.Text;
    }

    /// <summary>
    /// Вставляет ячейки из текста буфера обмена (этот же редактор, Excel, Word) в таблицу: от левой верхней выделенной ячейки или от ячейки
    /// под курсором (<paramref name="from"/> — узел в ячейке, если курсор не там, где <see cref="CurrentNode"/>). Не хватает строк —
    /// таблица удлиняется. Null — вставлять некуда или в тексте одна ячейка (работает обычная вставка текста).
    /// </summary>
    public CellPasteResult? PasteCells(string? text, DitaNode? from = null)
    {
        var rows = TableClipboard.LastCopied is { } last && last.Text == text ? last.Rows : TableClipboard.Parse(text);
        if (rows is null || Document is null)
        {
            return null;
        }

        CellGrid grid;
        int row, column;
        if (SelectedGridTarget() is { } selection && selection.Grid is CellGrid selected)
        {
            grid = selected;
            (row, column) = (selection.Range.Row0, selection.Range.Col0);
        }
        else if ((from ?? CurrentNode) is { } node && TableCommands.CellOf(node) is { Name: "entry" } cell &&
                 CellGrid.Of(cell) is { } cursorGrid && cursorGrid.CellOf(cell) is { } at)
        {
            grid = cursorGrid;
            (row, column) = (at.Row, at.Col);
        }
        else
        {
            return null;
        }

        var table = grid.Table;
        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_PasteCells"));
        var result = TableClipboard.Paste(grid, row, column, rows);
        var after = CellGrid.Of(grid.Tgroup);
        var columns = Math.Min(rows.Max(r => r.Count), (after?.Columns ?? grid.Columns) - column);
        if (result.Written > 0)
        {
            var pastedGrid = after ?? grid;
            var entries = pastedGrid.CellsIn(new CellRange(row, row + rows.Count - 1, column, column + columns - 1))
                .Select(cell => cell.Entry)
                .Distinct<DitaNode>(ReferenceEqualityComparer.Instance)
                .ToArray();
            ParagraphFormatting.WithDocumentDefaults(Document!, entries);
        }

        var firstCell = after?.At(row, column)?.Entry ?? table;
        CurrentNode = firstCell;
        Changed(FirstEditable(firstCell), table.Parent, table);
        ReselectCells(after ?? grid, after is null ? null : new CellRange(row, row + rows.Count - 1, column, column + Math.Max(columns, 1) - 1));
        return result;
    }

    /// <summary>
    /// Вставляет текст из Excel/Word (табуляции, строки) таблицей после текущего блока — когда курсор не в таблице. Null — в тексте
    /// одна ячейка или таблицу сюда не поставить. Если текст совпадает с последним скопированным «Автором»,
    /// берутся запомненные строки: так сохраняется разметка собственных ячеек (в том числе одной).
    /// </summary>
    public bool PasteAsTable(string? text)
    {
        var rows = TableClipboard.LastCopied is { } last && last.Text == text ? last.Rows : TableClipboard.Parse(text);
        return PasteAsTableRows(rows);
    }

    /// <summary>
    /// Вставляет таблицей готовые строки ячеек: текст из буфера или разметку собственных скопированных ячеек.
    /// При активной черте таблица идёт в точный слот; без черты — прежним правилом (в ячейке после её текста).
    /// </summary>
    public bool PasteAsTableRows(IReadOnlyList<IReadOnlyList<PastedCell>>? rows)
    {
        if (rows is null || rows.Count == 0 || rows.Any(r => r.Count == 0) || Document is null || CurrentNode is null)
        {
            return false;
        }

        var table = ViewModels.TableNodeBuilder.Build(new Services.TableResult(rows.Count, rows.Max(r => r.Count), false, string.Empty));
        if (CurrentInsertPoint is null)
        {
            // Без черты место ищем прежним правилом: в ячейке блок дописывается после её текста,
            // а не перед ним (точный слот при этом неприкосновенен и обрабатывается ниже).
            if (BlockClipboard.FindInsertion(CurrentNode, new[] { table }) is not { } place)
            {
                return false;
            }

            TableClipboard.Paste(table, 0, 0, rows);
            return InsertBlocks(place.Parent, place.Index, new[] { table });
        }

        TableClipboard.Paste(table, 0, 0, rows);
        return InsertBlocks(new[] { table }); // активная черта: таблица ровно в её слоту
    }

    /// <summary>Очищает выделенные ячейки (Delete): содержимое уходит, ячейки остаются. false — ячейки не выделены.</summary>
    public bool ClearSelectedCells()
    {
        if (Document is null || SelectedGridTarget() is not { } target || target.Grid is not CellGrid grid)
        {
            return false;
        }

        var cells = grid.CellsIn(target.Range).Select(c => c.Entry).ToList();
        var table = grid.Table;
        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_ClearCells"));
        TableRanges.Clear(cells);
        Changed(FirstEditable(cells[0]), table.Parent, table);
        ReselectCells(grid, target.Range);
        return true;
    }

    /// <summary>
    /// Границы выделенных ячеек (или ячейки под курсором) как в меню «Границы» Word: выбранные стороны показываются, а если они уже все есть —
    /// убираются. Возвращает: null — курсор не в CALS-таблице; true — применено; false — применено не полностью (край таблицы
    /// ставится только для всей его длины).
    /// </summary>
    public bool? SetCellBorders(BorderEdges edges)
    {
        if (Document is null || CellTarget() is not { } target)
        {
            return null;
        }

        var (table, _, grid, range) = target;
        var show = edges == BorderEdges.None || !CalsBorders.AreVisible(grid, range, edges);
        FlushPendingEdits();
        BeforeStructuralEdit(edges == BorderEdges.All || edges == BorderEdges.None ? Loc.T("Msg_CellBorders") : Loc.T("Msg_BordersOfSelectedCells"));
        var complete = edges == BorderEdges.None
            ? CalsBorders.SetEdges(grid, range, BorderEdges.All, visible: false)
            : CalsBorders.SetEdges(grid, range, edges, show);
        CurrentNode = CurrentNode ?? FirstEditable(table);
        Changed(FirstEditable(table), table.Parent, table);
        ReselectCells(grid, CellSelection is not null ? range : null);
        return complete;
    }

    /// <summary>
    /// Выравнивает ширины выделенных колонок (CALS и simpletable): каждая получает среднее от их прежней суммы,
    /// невыделенные доли не меняются. Одна правка отмены, выделение остаётся на месте. false — выделено меньше
    /// двух колонок или ячейки не выделены; снимок и модель тогда не трогаются.
    /// </summary>
    public bool EqualizeSelectedColumns()
    {
        if (Document is null || SelectedGridTarget() is not { } target ||
            !TableColumnLayoutOperations.CanEqualize(target.Grid, target.Range))
        {
            return false;
        }

        var table = target.Grid.Table;
        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_EqualTableColumns"));
        TableColumnLayoutOperations.Equalize(target.Grid, target.Range);
        Changed(FirstEditable(table), table.Parent, table);
        ReselectCells(target.Grid, target.Range);
        return true;
    }

    /// <summary>
    /// Назначает выбранный продукт выделенным строкам и ячейкам (CALS и simpletable): полная строка получает
    /// product на структурном элементе строки, частичная — на выделенных ячейках; вложенный product снимается.
    /// Одна правка отмены, выделение остаётся на месте. false — пустое имя, нет выделения или целей;
    /// снимок и модель тогда не трогаются.
    /// </summary>
    public bool AssignProductToSelectedCells(string product)
    {
        if (Document is null || SelectedGridTarget() is not { } target || string.IsNullOrWhiteSpace(product))
        {
            return false;
        }

        var table = target.Grid.Table;
        FlushPendingEdits();
        var wholeRow = SelectedCellsAreWholeRow;
        if (TableProductAssignment.Targets(target.Grid, target.Range, wholeRow).Count == 0)
        {
            return false;
        }

        BeforeStructuralEdit(Loc.T("Msg_AssignProductToTableSelection"));
        var count = TableProductAssignment.Assign(target.Grid, target.Range, product.Trim(), wholeRow);
        if (count == 0)
        {
            return false;
        }

        Changed(FirstEditable(table), table.Parent, table);
        ReselectCells(target.Grid, target.Range, wholeRow: wholeRow);
        return true;
    }

    /// <summary>
    /// Добавляет или снимает один продукт у всех целей выделения, не заменяя остальные значения product.
    /// Полная строка при добавлении снова снимает product у потомков; одна операция — один шаг отмены.
    /// </summary>
    public bool SetSelectedCellsProduct(string product, bool present)
    {
        if (Document is null || SelectedGridTarget() is not { } target || string.IsNullOrWhiteSpace(product))
        {
            return false;
        }

        var token = product.Trim();
        var wholeRow = SelectedCellsAreWholeRow;
        var targets = TableProductAssignment.Targets(target.Grid, target.Range, wholeRow);
        if (targets.Count == 0 || targets.All(node => !TableProductAssignment.NeedsChange(node, token, present)))
        {
            return false; // нет целей или у всех уже именно такое состояние — не создаём пустой шаг отмены
        }

        var table = target.Grid.Table;
        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_AssignProductToTableSelection"));
        var count = TableProductAssignment.SetProduct(targets, token, present);
        if (count == 0)
        {
            return false;
        }

        // Выбор из вкладки «Атрибуты»: не забираем фокус у раскрытого списка продуктов
        // и не поднимаем событие смены выделения во время технической перестройки таблицы —
        // иначе popup закрывается после первого флажка.
        WithoutSelectionNotifications(() =>
        {
            Changed(CurrentNode ?? FirstEditable(table), table.Parent, table);
            ReselectCells(target.Grid, target.Range, focus: false, notify: false, wholeRow: wholeRow);
        });
        return true;
    }

    /// <summary>Выделяет строку таблицы, в которой курсор.</summary>
    public bool SelectCurrentRow() => SelectWhole(row: true);

    /// <summary>Выделяет столбец таблицы, в котором курсор.</summary>
    public bool SelectCurrentColumn() => SelectWhole(row: false);

    /// <summary>Переносит выбранную полную строку тела в шапку таблицы (CALS или simpletable) одним шагом Undo.</summary>
    public bool MakeSelectedTableHeader()
    {
        if (Document is null || CellSelection is not { } selected || SelectedCellGrid is not { } grid ||
            !ReferenceEquals(grid.Table, selected.Table))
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

    private bool SelectWhole(bool row)
    {
        if (CurrentNode is not { } node || TableCommands.CellOf(node) is not { } cell ||
            TableCellGrid.Of(cell) is not { } grid || grid.CellOf(cell) is not { } gridCell)
        {
            return false;
        }

        ReselectCells(grid, row ? grid.WholeRow(gridCell.Row) : grid.WholeColumn(gridCell.Col), wholeRow: row);
        return true;
    }

    /// <summary>Выделено больше одной ячейки (CALS или simpletable): фразовое оформление идёт через один
    /// активный редактор/CurrentNode и затронуло бы только первую выбранную ячейку, а выделение,
    /// пересекающее ячейки, не должно становиться форматированием одной ячейки.</summary>
    protected bool IsMultiCellSelection()
    {
        return SelectedGridTarget() is { } target && target.Grid.CellsIn(target.Range).Count > 1;
    }

    /// <summary>Выделено больше одной ячейки simpletable (не CALS): блочное форматирование идёт через один
    /// CurrentNode и затронуло бы только первую выбранную ячейку.</summary>
    protected bool IsMultiCellSimpleSelection() =>
        SelectedGridTarget() is { } target && target.Grid is SimpleCellGrid && IsMultiCellSelection();
}
