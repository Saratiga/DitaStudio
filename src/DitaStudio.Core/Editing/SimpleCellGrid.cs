using DitaStudio.Core.Model;

namespace DitaStudio.Core.Editing;

/// <summary>Фабрика сетки таблицы в режиме «Автор»: CALS-сетка либо сетка simpletable — по любой ноде таблицы.</summary>
public static class TableCellGrid
{
    /// <summary>Сетка таблицы, в которой лежит узел; null — узел не в таблице. Побеждает ближайшая таблица-владелец:
    /// CALS внутри simpletable и simpletable внутри CALS разрешаются каждый в свою сетку.</summary>
    public static ITableCellGrid? Of(DitaNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (current.Name == "tgroup")
            {
                return CellGrid.Of(current);
            }

            if (current.Name is "simpletable" or "properties" or "choicetable")
            {
                return SimpleCellGrid.Of(current);
            }

            if (current.ElementChildren().FirstOrDefault(e => e.Name == "tgroup") is { } tgroup)
            {
                // CALS-таблица (в т.ч. специализация) — узел с дочерним tgroup; берём именно его tgroup, а не предка.
                return CellGrid.Of(tgroup);
            }
        }

        return null;
    }
}

/// <summary>
/// Сетка <c>simpletable</c> и её специализаций (<c>properties</c>, <c>choicetable</c>): строки шапки и тела подряд,
/// каждая ячейка занимает ровно одно место (объединений у simpletable нет). По ней ячейки выделяются мышью так же,
/// как по <see cref="CellGrid"/> для CALS.
/// </summary>
public sealed class SimpleCellGrid : ITableCellGrid
{
    private readonly DitaNode?[,] _owner;
    private readonly Dictionary<DitaNode, GridCell> _byEntry = new(ReferenceEqualityComparer.Instance);

    private SimpleCellGrid(DitaNode table, int rows, int columns, DitaNode?[,] owner, IReadOnlyList<GridCell> cells)
    {
        Table = table;
        Rows = rows;
        Columns = columns;
        _owner = owner;
        Cells = cells;
        foreach (var cell in cells)
        {
            _byEntry[cell.Entry] = cell;
        }
    }

    public DitaNode Table { get; }

    public int Rows { get; }

    public int Columns { get; }

    public IReadOnlyList<GridCell> Cells { get; }

    /// <summary>Сетка простой таблицы, в которой лежит узел; null — узел не в simpletable/properties/choicetable.</summary>
    public static SimpleCellGrid? Of(DitaNode node)
    {
        if (SimpleTableOf(node) is not { } table)
        {
            return null;
        }

        // Строки в порядке: заголовок (sthead/prophead/chhead), затем строки тела (strow/property/chrow).
        var rows = new List<DitaNode>();
        if (table.ElementChildren().FirstOrDefault(IsHead) is { } head)
        {
            rows.Add(head);
        }

        rows.AddRange(table.ElementChildren().Where(IsBody));

        // Столбцы — максимум ячеек по строкам; каждая строка хранит свои ячейки по порядку.
        var columns = rows.Count == 0 ? 0 : Math.Max(1, rows.Max(r => r.ElementChildren().Count()));
        var owner = new DitaNode?[rows.Count, columns];
        var cells = new List<GridCell>();
        for (var r = 0; r < rows.Count; r++)
        {
            var rowCells = rows[r].ElementChildren().ToList();
            for (var c = 0; c < rowCells.Count && c < columns; c++)
            {
                owner[r, c] = rowCells[c];
                cells.Add(new GridCell(rowCells[c], rows[r], r, c, 1, 1));
            }
        }

        return new SimpleCellGrid(table, rows.Count, columns, owner, cells);
    }

    private static bool IsHead(DitaNode node) => node.Name is "sthead" or "prophead" or "chhead";

    private static bool IsBody(DitaNode node) => node.Name is "strow" or "property" or "chrow";

    private static DitaNode? SimpleTableOf(DitaNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (current.Name is "simpletable" or "properties" or "choicetable")
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Ячейка, занимающая место (<paramref name="row"/>, <paramref name="column"/>); null — места нет или оно пустое.</summary>
    public GridCell? At(int row, int column) =>
        row >= 0 && row < Rows && column >= 0 && column < Columns && _owner[row, column] is { } entry ? _byEntry[entry] : null;

    /// <summary>Положение ячейки на сетке; null — ячейки нет в этой таблице.</summary>
    public GridCell? CellOf(DitaNode entry) => _byEntry.TryGetValue(entry, out var cell) ? cell : null;

    /// <summary>Прямоугольник между двумя ячейками (в любом порядке); null — одной из ячеек нет.</summary>
    public CellRange? RangeBetween(DitaNode a, DitaNode b)
    {
        if (CellOf(a) is not { } first || CellOf(b) is not { } second)
        {
            return null;
        }

        var range = new CellRange(Math.Min(first.Row, second.Row), Math.Max(first.LastRow, second.LastRow),
            Math.Min(first.Col, second.Col), Math.Max(first.LastCol, second.LastCol));
        return Expand(range);
    }

    /// <summary>У simpletable нет объединений, поэтому прямоугольник не расширяется — только возвращается как есть.</summary>
    public CellRange Expand(CellRange range) => range;

    /// <summary>Ячейки, которых касается прямоугольник, по порядку (строка за строкой), каждая один раз.</summary>
    public IReadOnlyList<GridCell> CellsIn(CellRange range)
    {
        var seen = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);
        var result = new List<GridCell>();
        for (var r = Math.Max(0, range.Row0); r <= Math.Min(Rows - 1, range.Row1); r++)
        {
            for (var c = Math.Max(0, range.Col0); c <= Math.Min(Columns - 1, range.Col1); c++)
            {
                if (_owner[r, c] is { } entry && seen.Add(entry))
                {
                    result.Add(_byEntry[entry]);
                }
            }
        }

        return result;
    }

    public CellRange WholeRow(int row) => Expand(new CellRange(row, row, 0, Columns - 1));

    public CellRange WholeColumn(int column) => Expand(new CellRange(0, Rows - 1, column, column));
}
