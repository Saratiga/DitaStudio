using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
using DitaStudio.Core.Validation;

namespace DitaStudio.Core.Editing;

public sealed record TableHeaderPlan(
    DitaNode Row,
    DitaNode Body,
    DitaNode? Header,
    bool Simple,
    IReadOnlyList<KeyValuePair<string, string>> HeaderAttributes);

public static class TableHeaderOperations
{
    public static TableHeaderPlan? Plan(ITableCellGrid grid, CellRange range)
    {
        var plan = Candidate(grid, range);
        if (plan is null)
        {
            return null;
        }

        var scope = grid is CellGrid cals ? cals.Tgroup : grid.Table;
        var copy = DitaDocument.Parse(new DitaDocument(RootOf(scope)).ToXmlString());
        var copiedScope = Locate(scope, copy.Root);
        var copiedGrid = TableCellGrid.Of(copiedScope);
        if (copiedGrid is null || Candidate(copiedGrid, range) is not { } copiedPlan)
        {
            return null;
        }

        var validator = new DitaValidator { CheckStyleRules = false };
        // Документ мог уже содержать посторонние ошибки — они не должны прятать команду шапки.
        // Сравниваем количество ошибок по тексту и имени элемента: при переносе строки старая ошибка
        // (например, дублирующийся id) может перейти на соседнюю строку, но новой ошибкой не становится.
        var before = ErrorCounts(validator.Validate(copy));
        Apply(copiedPlan);
        var after = ErrorCounts(validator.Validate(copy));
        var invalid = after.Any(pair => pair.Value > before.GetValueOrDefault(pair.Key));
        return invalid ? null : plan;
    }

    private static Dictionary<(string Message, string? Element), int> ErrorCounts(
        IEnumerable<ValidationIssue> issues) =>
        issues.Where(issue => issue.Severity == IssueSeverity.Error)
            .GroupBy(issue => (issue.Message, issue.Node?.Name))
            .ToDictionary(group => group.Key, group => group.Count());

    public static void Apply(TableHeaderPlan plan)
    {
        if (plan.Simple)
        {
            ApplySimple(plan);
        }
        else
        {
            ApplyCals(plan);
        }
    }

    private static TableHeaderPlan? Candidate(ITableCellGrid grid, CellRange range)
    {
        if (range.Rows != 1 || grid.Expand(range) != range ||
            range.Col0 != 0 || range.Col1 != grid.Columns - 1)
        {
            return null;
        }

        var cells = grid.CellsIn(range);
        if (cells.Count == 0 || cells.Any(c => c.Row != range.Row0 || c.RowSpan != 1 || HasPositiveMoreRows(c.Entry)))
        {
            return null; // morerows: и начало, и продолжение расширяют диапазон за одну строку
        }

        var row = cells[0].RowNode;
        if (cells.Any(c => !ReferenceEquals(c.RowNode, row)))
        {
            return null;
        }

        if (grid is CellGrid cals)
        {
            if (cals.Table.Name != "table" || row.Name != "row" ||
                row.Parent is not { Name: "tbody" } body || !ReferenceEquals(body.Parent, cals.Tgroup) ||
                row.ElementChildren().Count(e => e.Name == "entry") != cells.Count)
            {
                return null;
            }

            var sections = cals.Tgroup.ElementChildren().Where(e => e.Name is "thead" or "tbody").ToList();
            if (sections.Count(e => e.Name == "thead") > 1 || sections.Count(e => e.Name == "tbody") != 1)
            {
                return null;
            }

            var header = sections.FirstOrDefault(e => e.Name == "thead");
            var bodyRows = body.ElementChildren().Count(e => e.Name == "row");
            var oldHeaderRows = header?.ElementChildren().Count(e => e.Name == "row") ?? 0;
            if (bodyRows - 1 + oldHeaderRows == 0)
            {
                return null;
            }

            return new TableHeaderPlan(row, body, header, false, Array.Empty<KeyValuePair<string, string>>());
        }

        if (grid is SimpleCellGrid simple)
        {
            var table = simple.Table;
            if (table.Name != "simpletable" || row.Name != "strow" || !ReferenceEquals(row.Parent, table) ||
                row.ElementChildren().Count(e => e.Name == "stentry") != cells.Count)
            {
                return null;
            }

            var header = table.ElementChildren().FirstOrDefault(e => e.Name == "sthead");
            var bodyRows = table.ElementChildren().Count(e => e.Name == "strow");
            if (header is null && bodyRows <= 1)
            {
                return null;
            }

            return new TableHeaderPlan(row, table, header, true, HeaderAttributes(row, header));
        }

        return null;
    }

    private static IReadOnlyList<KeyValuePair<string, string>> HeaderAttributes(DitaNode row, DitaNode? header)
    {
        var target = DitaCatalog.Default.Get("sthead");
        if (target is null)
        {
            return Array.Empty<KeyValuePair<string, string>>();
        }

        var result = row.Attributes
            .Where(a => a.Name != "class" && target.Attributes.ContainsKey(a.Name) &&
                        (header is null || !header.HasAttribute(a.Name)))
            .Select(a => new KeyValuePair<string, string>(a.Name, a.Value))
            .ToList();
        if (row.HasAttribute("class") && target.Attributes.ContainsKey("class") &&
            (header is null || !header.HasAttribute("class")))
        {
            result.Add(new KeyValuePair<string, string>("class", target.ClassAttr.Trim()));
        }

        return result;
    }

    // RowSpan сетки ограничен числом оставшихся строк, поэтому положительный morerows последней строки
    // выглядит как RowSpan == 1; переносить такую строку в шапку всё равно нельзя.
    private static bool HasPositiveMoreRows(DitaNode cell) =>
        int.TryParse(cell.GetAttribute("morerows"), out var more) && more > 0;

    private static void ApplyCals(TableHeaderPlan plan)
    {
        var head = plan.Header;
        if (head is null)
        {
            head = DitaNode.Element("thead");
            var tgroup = plan.Body.Parent!;
            tgroup.Insert(tgroup.IndexOf(plan.Body), head); // перед tbody, уже после colspec/spanspec и их специализаций
        }
        else
        {
            var index = 0;
            foreach (var old in head.ElementChildren().Where(e => e.Name == "row").ToList())
            {
                head.Remove(old);
                plan.Body.Insert(index++, old);
            }
        }

        plan.Row.RemoveSelf();
        head.Add(plan.Row);
    }

    private static void ApplySimple(TableHeaderPlan plan)
    {
        var table = plan.Body;
        var head = plan.Header;
        if (head is null)
        {
            head = DitaNode.Element("sthead");
            foreach (var attribute in plan.HeaderAttributes)
            {
                head.SetAttribute(attribute.Key, attribute.Value);
            }

            // Не на место выбранной строки: sthead в модели simpletable всегда идёт перед всеми strow.
            table.Insert(table.IndexOf(table.ElementChildren().First(e => e.Name == "strow")), head);
        }
        else
        {
            foreach (var attribute in plan.HeaderAttributes)
            {
                head.SetAttribute(attribute.Key, attribute.Value); // только отсутствующие у контейнера
            }

            var oldEntries = head.ElementChildren().Where(e => e.Name == "stentry").ToList();
            var newBodyRow = DitaNode.Element("strow");
            table.Insert(table.IndexOf(table.ElementChildren().First(e => e.Name == "strow")), newBodyRow);
            foreach (var entry in oldEntries)
            {
                head.Remove(entry);
                newBodyRow.Add(entry);
            }
        }

        foreach (var entry in plan.Row.ElementChildren().Where(e => e.Name == "stentry").ToList())
        {
            plan.Row.Remove(entry);
            head.Add(entry);
        }

        plan.Row.RemoveSelf();
    }

    private static DitaNode RootOf(DitaNode node)
    {
        while (node.Parent is not null)
        {
            node = node.Parent;
        }

        return node;
    }

    private static DitaNode Locate(DitaNode node, DitaNode root)
    {
        var path = new List<int>();
        for (var current = node; current.Parent is not null; current = current.Parent)
        {
            var index = 0;
            foreach (var sibling in current.Parent.Children)
            {
                if (ReferenceEquals(sibling, current))
                {
                    break;
                }

                if (sibling.Kind == NodeKind.Element)
                {
                    index++;
                }
            }

            path.Add(index);
        }

        path.Reverse();
        var found = root;
        foreach (var index in path)
        {
            found = found.ElementChildren().ElementAt(index);
        }

        return found;
    }
}
