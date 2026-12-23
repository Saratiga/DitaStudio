using DitaStudio.Core.Model;

namespace DitaStudio.Core.Editing;

/// <summary>
/// Пометка продуктом выделенных строк и ячеек таблицы (CALS и simpletable/её специализаций).
/// Полная строка получает <c>product</c> на своём структурном элементе, частичная — на выделенных ячейках;
/// у потомков цели вложенный <c>product</c> снимается, чтобы элемент фильтровался целиком, без выпавших ячеек.
/// </summary>
public static class TableProductAssignment
{
    // Элементы строки, которым можно назначить product целиком. sthead/prophead/chhead — контейнеры шапки,
    // а не строки: в шапке simpletable целями остаются ячейки.
    private static readonly string[] RowElementNames = { "row", "strow", "property", "chrow" };

    /// <summary>
    /// Цели назначения продукта для диапазона (с раскрытием объединённых ячеек): структурный элемент строки,
    /// если выделение покрывает все колонки строки, иначе — выделенные ячейки. Строка и её ячейки в целях не смешиваются.
    /// </summary>
    public static IReadOnlyList<DitaNode> Targets(DitaNode table, CellRange range)
    {
        var result = new List<DitaNode>();
        if (TableCellGrid.Of(table) is not { } grid)
        {
            return result;
        }

        return Targets(grid, range);
    }

    /// <summary>Цели назначения продукта по конкретной сетке (у CALS с несколькими tgroup — именно её, а не первой группы table).</summary>
    public static IReadOnlyList<DitaNode> Targets(ITableCellGrid grid, CellRange range)
    {
        range = grid.Expand(range);
        var result = new List<DitaNode>();
        var wholeWidth = grid.Columns > 0 && range.Col0 <= 0 && range.Col1 >= grid.Columns - 1;
        var rowTargets = new List<DitaNode>();
        var seen = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);
        for (var r = Math.Max(0, range.Row0); r <= Math.Min(range.Row1, grid.Rows - 1); r++)
        {
            var cells = grid.CellsIn(new CellRange(r, r, range.Col0, range.Col1));
            if (cells.Count == 0)
            {
                continue;
            }

            var rowNode = cells[0].RowNode;
            if (wholeWidth && RowElementNames.Contains(rowNode.Name) &&
                cells.All(cell => ReferenceEquals(cell.RowNode, rowNode)))
            {
                if (seen.Add(rowNode))
                {
                    result.Add(rowNode);
                    rowTargets.Add(rowNode);
                }

                continue;
            }

            foreach (var cell in cells)
            {
                // Ячейка с morerows, задетым вместе со своей строкой, уже входит в цель-row: не дублируем её отдельной целью.
                if (rowTargets.Any(row => IsInside(cell.Entry, row)))
                {
                    continue;
                }

                if (seen.Add(cell.Entry))
                {
                    result.Add(cell.Entry);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Заменяет <c>product</c> каждой цели выбранным значением и снимает <c>product</c> со всех её потомков.
    /// Возвращает число целей. Остальные атрибуты, идентификаторы, ссылки и содержимое не меняются;
    /// невыделенные строки и ячейки не трогаются.
    /// </summary>
    /// <exception cref="ArgumentException">Имя продукта пустое или состоит из пробелов.</exception>
    public static int Assign(DitaNode table, CellRange range, string product)
    {
        if (string.IsNullOrWhiteSpace(product))
        {
            throw new ArgumentException("The product name cannot be empty.", nameof(product));
        }

        return TableCellGrid.Of(table) is { } grid ? Assign(grid, range, product) : 0;
    }

    /// <summary>Назначает продукт целям конкретной сетки; у CALS с несколькими tgroup меняется только выбранная группа.</summary>
    public static int Assign(ITableCellGrid grid, CellRange range, string product)
    {
        if (string.IsNullOrWhiteSpace(product))
        {
            throw new ArgumentException("The product name cannot be empty.", nameof(product));
        }

        var targets = Targets(grid, range);
        foreach (var target in targets)
        {
            target.SetAttribute("product", product);
            foreach (var descendant in target.Descendants().Where(node => node.Kind == NodeKind.Element))
            {
                descendant.RemoveAttribute("product");
            }
        }

        return targets.Count;
    }

    private static bool IsInside(DitaNode node, DitaNode ancestor)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
