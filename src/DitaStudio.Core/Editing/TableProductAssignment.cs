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
    public static IReadOnlyList<DitaNode> Targets(DitaNode table, CellRange range, bool wholeRow = false)
    {
        var result = new List<DitaNode>();
        if (TableCellGrid.Of(table) is not { } grid)
        {
            return result;
        }

        return Targets(grid, range, wholeRow);
    }

    /// <summary>Цели назначения продукта по конкретной сетке (у CALS с несколькими tgroup — именно её, а не первой группы table).</summary>
    public static IReadOnlyList<DitaNode> Targets(ITableCellGrid grid, CellRange range, bool wholeRow = false)
    {
        range = grid.Expand(range);
        var result = new List<DitaNode>();
        // Одиночная ячейка важнее геометрии «во всю ширину»: в одноколоночной таблице или
        // объединённая на всю строку она всё равно остаётся ячейкой. Строкой она становится
        // только по явной команде «Выделить строку» либо когда выделено несколько ячеек всей строки.
        // Проверяем каждую видимую строку отдельно: соседняя многоколоночная строка не должна
        // превращать одиночную full-width ячейку другой строки в цель-row.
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

            if (wholeRow || (wholeWidth && cells.Count > 1))
            {
                // При morerows в одной видимой строке встречаются ячейки разных строк-владельцев.
                // Метить нужно каждую задетую строку, иначе после фильтрации остаётся пустая строка
                // (её объединённая ячейка ушла вместе с верхней строкой, а собственные ячейки — с product).
                foreach (var cell in cells)
                {
                    var owner = cell.RowNode;
                    if (RowElementNames.Contains(owner.Name))
                    {
                        if (seen.Add(owner))
                        {
                            result.Add(owner);
                            rowTargets.Add(owner);
                        }
                    }
                    else if (!rowTargets.Any(row => IsInside(cell.Entry, row)) && seen.Add(cell.Entry))
                    {
                        result.Add(cell.Entry); // ячейки шапки simpletable/properties/choicetable
                    }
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
    public static int Assign(DitaNode table, CellRange range, string product, bool wholeRow = false)
    {
        if (string.IsNullOrWhiteSpace(product))
        {
            throw new ArgumentException("The product name cannot be empty.", nameof(product));
        }

        return TableCellGrid.Of(table) is { } grid ? Assign(grid, range, product, wholeRow) : 0;
    }

    /// <summary>Назначает продукт целям конкретной сетки; у CALS с несколькими tgroup меняется только выбранная группа.</summary>
    public static int Assign(ITableCellGrid grid, CellRange range, string product, bool wholeRow = false)
    {
        if (string.IsNullOrWhiteSpace(product))
        {
            throw new ArgumentException("The product name cannot be empty.", nameof(product));
        }

        var targets = Targets(grid, range, wholeRow);
        foreach (var target in targets)
        {
            target.SetAttribute("product", product);
            RemoveDescendantProducts(target);
        }

        return targets.Count;
    }

    /// <summary>Есть ли продукт среди значений <c>product</c> узла (значения разделены пробелами).</summary>
    public static bool HasProduct(DitaNode node, string product) =>
        HasProduct(node.GetAttribute("product"), product);

    /// <summary>Есть ли продукт среди значений <c>product</c> (значения разделены пробелами).</summary>
    public static bool HasProduct(string? value, string product) =>
        !string.IsNullOrWhiteSpace(product) &&
        (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(product, StringComparer.Ordinal);

    /// <summary>
    /// Изменит ли добавление/снятие продукта цель: отличается наличие токена или у полной строки
    /// при добавлении остались вложенные <c>product</c>, которые нужно снять.
    /// </summary>
    public static bool NeedsChange(DitaNode target, string product, bool present)
    {
        var token = product.Trim();
        if (HasProduct(target, token) != present)
        {
            return true;
        }

        return present && RowElementNames.Contains(target.Name) && HasDescendantProducts(target);
    }

    /// <summary>
    /// Добавляет или снимает один продукт у готовых целей, не заменяя остальные значения <c>product</c>.
    /// При добавлении продукта полной строке вложенные <c>product</c> снимаются — строка снова фильтруется целиком.
    /// Возвращает число изменённых целей; пустое имя продукта — исключение.
    /// </summary>
    /// <exception cref="ArgumentException">Имя продукта пустое или состоит из пробелов.</exception>
    public static int SetProduct(IReadOnlyList<DitaNode> targets, string product, bool present)
    {
        if (string.IsNullOrWhiteSpace(product))
        {
            throw new ArgumentException("The product name cannot be empty.", nameof(product));
        }

        var token = product.Trim();
        var changed = 0;
        foreach (var target in targets.Distinct<DitaNode>(ReferenceEqualityComparer.Instance))
        {
            var tokens = (target.GetAttribute("product") ?? string.Empty)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
            var has = tokens.Contains(token, StringComparer.Ordinal);
            if (has == present)
            {
                // Продукт у строки уже есть, но вложенные product могли остаться от ручной разметки:
                // добавление продукта полной строке всё равно делает её единой целью фильтрации.
                if (present && RowElementNames.Contains(target.Name) && HasDescendantProducts(target))
                {
                    RemoveDescendantProducts(target);
                    changed++;
                }

                continue;
            }

            if (present)
            {
                tokens.Add(token);
            }
            else
            {
                tokens.RemoveAll(value => string.Equals(value, token, StringComparison.Ordinal));
            }

            if (tokens.Count == 0)
            {
                target.RemoveAttribute("product");
            }
            else
            {
                target.SetAttribute("product", string.Join(' ', tokens));
            }

            if (present && RowElementNames.Contains(target.Name))
            {
                RemoveDescendantProducts(target);
            }

            changed++;
        }

        return changed;
    }

    private static void RemoveDescendantProducts(DitaNode target)
    {
        foreach (var descendant in target.Descendants().Where(node => node.Kind == NodeKind.Element))
        {
            descendant.RemoveAttribute("product");
        }
    }

    private static bool HasDescendantProducts(DitaNode target) =>
        target.Descendants().Any(node => node.Kind == NodeKind.Element && node.GetAttribute("product") is not null);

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
