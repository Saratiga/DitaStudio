using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Core.Editing;

/// <summary>
/// Равные доли выделенных колонок таблицы (CALS и simpletable): сумма весов выделенных колонок
/// сохраняется, каждая получает среднее, невыделенные доли не меняются. Текст, объединения и
/// оформление ячеек не затрагиваются.
/// </summary>
public static class TableColumnLayoutOperations
{
    /// <summary>Можно ли выровнять колонки: диапазон (раскрытый до целых объединённых ячеек) покрывает хотя бы две разные колонки.</summary>
    public static bool CanEqualize(DitaNode table, CellRange expandedRange) =>
        TableCellGrid.Of(table) is { } grid && CanEqualize(grid, expandedRange);

    /// <summary>То же по уже найденной конкретной сетке (у CALS с несколькими tgroup — именно её, а не первой группы table).</summary>
    public static bool CanEqualize(ITableCellGrid grid, CellRange expandedRange) =>
        grid.Columns >= 2 &&
        TryColumns(grid, expandedRange, out var range) && range.Col1 > range.Col0;

    /// <summary>
    /// Выравнивает доли колонок диапазона: каждая выделенная колонка получает среднее от прежней суммы
    /// выделенных, невыделенные доли остаются прежними. CALS пишет <c>colspec/@colwidth</c> (создавая
    /// недостающие colspec), simpletable — <c>@relcolwidth</c>. false — нельзя (одна колонка, не таблица);
    /// модель тогда не меняется.
    /// </summary>
    public static bool Equalize(DitaNode table, CellRange range)
    {
        return TableCellGrid.Of(table) is { } grid && Equalize(grid, range);
    }

    /// <summary>Выравнивает колонки конкретной сетки: у CALS с несколькими tgroup меняются только colspec этой группы.</summary>
    public static bool Equalize(ITableCellGrid grid, CellRange range)
    {
        if (grid.Columns < 2 ||
            !TryColumns(grid, range, out var columns) || columns.Col1 <= columns.Col0)
        {
            return false;
        }

        double[]? fractions = grid switch
        {
            // Недостающие colspec считаются как 1*: невыделенные колонки сохраняют свои доли и при неполном списке.
            CellGrid cals => TableLayout.CalsFractions(cals.Tgroup, grid.Columns),
            _ => TableLayout.SimpleFractions(grid.Table, grid.Columns)
        };
        if (fractions is null || fractions.Length != grid.Columns)
        {
            fractions = Enumerable.Repeat(1d / grid.Columns, grid.Columns).ToArray();
        }

        var weights = (double[])fractions.Clone();
        var count = columns.Col1 - columns.Col0 + 1;
        var sum = 0d;
        for (var i = columns.Col0; i <= columns.Col1; i++)
        {
            sum += weights[i];
        }

        var average = sum / count;
        for (var i = columns.Col0; i <= columns.Col1; i++)
        {
            weights[i] = average;
        }

        var total = weights.Sum();
        if (total > 0 && Math.Abs(total - 1d) > 1e-9)
        {
            for (var i = 0; i < weights.Length; i++)
            {
                weights[i] /= total;
            }
        }

        if (grid is CellGrid tgroup)
        {
            TableLayout.SetCalsWidths(tgroup.Tgroup, weights);
        }
        else
        {
            TableLayout.SetSimpleWidths(grid.Table, weights);
        }

        return true;
    }

    /// <summary>Диапазон, раскрытый до целых ячеек и ограниченный существующими колонками таблицы.</summary>
    private static bool TryColumns(ITableCellGrid grid, CellRange range, out CellRange columns)
    {
        columns = grid.Expand(range);
        var col0 = Math.Max(0, columns.Col0);
        var col1 = Math.Min(grid.Columns - 1, columns.Col1);
        if (col0 > col1)
        {
            return false;
        }

        columns = columns with { Col0 = col0, Col1 = col1 };
        return true;
    }
}
