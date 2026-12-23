using System.Globalization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Editing;

/// <summary>
/// Операции редактирования структуры документа. Каждая проверяет контент-модель
/// каталога, поэтому редактор не позволяет получить невалидный DITA.
/// </summary>
public static class EditCommands
{
    private static DitaCatalog Catalog => DitaCatalog.Default;

    /// <summary>Вставляет новый элемент внутрь родителя после указанного узла.</summary>
    public static DitaNode? InsertAfter(DitaNode reference, string elementName)
    {
        var parent = reference.Parent;
        if (parent is null)
        {
            return null;
        }

        var elementIndex = ElementIndexOf(parent, reference) + 1;
        return InsertInto(parent, elementName, elementIndex);
    }

    public static DitaNode? InsertBefore(DitaNode reference, string elementName)
    {
        var parent = reference.Parent;
        if (parent is null)
        {
            return null;
        }

        var elementIndex = ElementIndexOf(parent, reference);
        return InsertInto(parent, elementName, elementIndex);
    }

    /// <summary>Вставляет элемент в конец родителя.</summary>
    public static DitaNode? Append(DitaNode parent, string elementName)
    {
        // Именно в конец, после текста: при нуле элементов-детей индекс «после последнего» дал бы начало (перед текстом ячейки).
        if (!Catalog.CanInsert(parent, elementName, DitaCatalog.ChildNames(parent).Count))
        {
            return null;
        }

        var node = Catalog.CreateElement(elementName);
        parent.Insert(parent.Children.Count, node);
        return node;
    }

    public static DitaNode? InsertInto(DitaNode parent, string elementName, int elementIndex)
    {
        if (!Catalog.CanInsert(parent, elementName, elementIndex))
        {
            return null;
        }

        var node = Catalog.CreateElement(elementName);
        var childIndex = ChildIndexForElementIndex(parent, elementIndex);
        parent.Insert(childIndex, node);
        return node;
    }

    /// <summary>Оборачивает диапазон детей в новый элемент (например, абзацы в note).</summary>
    public static DitaNode? Wrap(DitaNode parent, int firstChildIndex, int lastChildIndex, string elementName)
    {
        if (firstChildIndex < 0 || lastChildIndex >= parent.Children.Count || firstChildIndex > lastChildIndex)
        {
            return null;
        }

        var wrapper = Catalog.CreateElement(elementName);
        foreach (var child in wrapper.Children.ToList())
        {
            wrapper.Remove(child);
        }

        var moved = new List<DitaNode>();
        for (var i = firstChildIndex; i <= lastChildIndex; i++)
        {
            moved.Add(parent.Children[i]);
        }

        var insertAt = firstChildIndex;
        foreach (var node in moved)
        {
            parent.Remove(node);
            wrapper.Add(node);
        }

        parent.Insert(insertAt, wrapper);
        return wrapper;
    }

    /// <summary>Снимает элемент, перенося его детей на место самого элемента.</summary>
    public static bool Unwrap(DitaNode node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        var index = parent.IndexOf(node);
        var children = node.Children.ToList();
        parent.Remove(node);
        for (var i = 0; i < children.Count; i++)
        {
            parent.Insert(index + i, children[i]);
        }

        return true;
    }

    public static bool Delete(DitaNode node)
    {
        if (node.Parent is null)
        {
            return false;
        }

        node.RemoveSelf();
        return true;
    }

    public static bool MoveUp(DitaNode node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        var previous = PreviousElement(node);
        if (previous is null)
        {
            return false;
        }

        var targetIndex = parent.IndexOf(previous);
        parent.Remove(node);
        parent.Insert(targetIndex, node);
        return true;
    }

    public static bool MoveDown(DitaNode node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return false;
        }

        var next = NextElement(node);
        if (next is null)
        {
            return false;
        }

        var targetIndex = parent.IndexOf(next);
        parent.Remove(node);
        parent.Insert(targetIndex, node);
        return true;
    }

    /// <summary>Меняет имя элемента, сохраняя содержимое и допустимые атрибуты.</summary>
    public static bool ChangeElementName(DitaNode node, string newName)
    {
        var def = Catalog.Get(newName);
        if (def is null || node.Parent is null)
        {
            return false;
        }

        node.Name = newName;

        foreach (var attr in node.Attributes.ToList())
        {
            if (!def.Attributes.ContainsKey(attr.Name))
            {
                node.RemoveAttribute(attr.Name);
            }
        }

        return true;
    }

    /// <summary>Оборачивает часть текстового узла во фразовый элемент (b, i, uicontrol...).</summary>
    public static DitaNode? WrapTextRange(DitaNode textNode, int start, int length, string elementName)
    {
        if (textNode.Kind != NodeKind.Text || textNode.Parent is null || length <= 0)
        {
            return null;
        }

        var text = textNode.Value;
        if (start < 0 || start + length > text.Length)
        {
            return null;
        }

        var parent = textNode.Parent;
        var index = parent.IndexOf(textNode);
        var before = text[..start];
        var middle = text.Substring(start, length);
        var after = text[(start + length)..];

        parent.Remove(textNode);

        var insertAt = index;
        if (before.Length > 0)
        {
            parent.Insert(insertAt++, DitaNode.Text(before));
        }

        var wrapper = DitaNode.Element(elementName);
        wrapper.Add(DitaNode.Text(middle));
        parent.Insert(insertAt++, wrapper);

        if (after.Length > 0)
        {
            parent.Insert(insertAt, DitaNode.Text(after));
        }

        return wrapper;
    }

    /// <summary>Разделяет блок на два по позиции в тексте (Enter в режиме «Автор»).</summary>
    public static DitaNode? SplitBlock(DitaNode block, int caretOffset)
    {
        var parent = block.Parent;
        if (parent is null)
        {
            return null;
        }

        if (InsertionPlanner.NextListItem(block) is { } next)
        {
            var caret = Math.Clamp(caretOffset, 0, block.InnerText.Length);
            var restText = block.InnerText[caret..];
            block.SetText(block.InnerText[..caret]);
            var tailParagraph = DitaNode.Element("p");
            tailParagraph.SetText(restText);
            var newItem = DitaNode.Element("li");
            newItem.Add(tailParagraph);
            next.Parent.Insert(EditCommands.ChildIndexForElementIndex(next.Parent, next.ElementIndex), newItem);
            return tailParagraph;
        }

        var elementIndex = ElementIndexOf(parent, block) + 1;
        if (!Catalog.CanInsert(parent, block.Name, elementIndex))
        {
            return null;
        }

        var text = block.InnerText;
        caretOffset = Math.Clamp(caretOffset, 0, text.Length);

        var tail = text[caretOffset..];
        block.SetText(text[..caretOffset]);

        var newBlock = DitaNode.Element(block.Name);
        foreach (var attr in block.Attributes)
        {
            if (attr.Name != "id")
            {
                newBlock.SetAttribute(attr.Name, attr.Value);
            }
        }

        newBlock.SetText(tail);
        parent.Insert(parent.IndexOf(block) + 1, newBlock);
        return newBlock;
    }

    /// <summary>Объединяет блок с предыдущим соседом того же типа (Backspace в начале блока).</summary>
    public static DitaNode? MergeWithPrevious(DitaNode block)
    {
        var previous = PreviousElement(block);
        if (previous is null || previous.Name != block.Name)
        {
            return null;
        }

        foreach (var child in block.Children.ToList())
        {
            block.Remove(child);
            previous.Add(child);
        }

        block.RemoveSelf();
        return previous;
    }

    /// <summary>Добавляет или снимает один класс вывода (outputclass) — например, для управления
    /// разрывами страниц при печати. Возвращает true, если токен теперь присутствует.</summary>
    public static bool ToggleOutputClassToken(DitaNode node, string token)
    {
        var current = node.GetAttribute("outputclass") ?? string.Empty;
        var tokens = current.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var hadToken = tokens.Remove(token);
        if (!hadToken)
        {
            tokens.Add(token);
        }

        if (tokens.Count == 0)
        {
            node.RemoveAttribute("outputclass");
        }
        else
        {
            node.SetAttribute("outputclass", string.Join(' ', tokens));
        }

        return !hadToken;
    }

    // --------------------------------------------------------- таблицы (CALS)

    /// <summary>Объединяет ячейку CALS-таблицы со следующей в той же строке (colspan).</summary>
    public static DitaNode? MergeTableCellRight(DitaNode entry)
    {
        if (entry.Name != "entry" || entry.Parent is not { Name: "row" } row)
        {
            return null;
        }

        var next = NextElement(entry);
        if (next is null || next.Name != "entry")
        {
            return null;
        }

        var tgroup = FindAncestor(entry, "tgroup");
        if (tgroup is null)
        {
            return null;
        }

        var colNames = EnsureColumnNames(tgroup);
        var spans = ColumnSpans(row, colNames);
        var ownSpan = spans.FirstOrDefault(s => ReferenceEquals(s.Entry, entry));
        var nextSpan = spans.FirstOrDefault(s => ReferenceEquals(s.Entry, next));
        if (ownSpan.Entry is null || nextSpan.Entry is null)
        {
            return null;
        }

        entry.SetAttribute("namest", ownSpan.Start);
        entry.SetAttribute("nameend", nextSpan.End);

        MergeEntryContent(entry, next);
        next.RemoveSelf();
        return entry;
    }

    /// <summary>Объединяет ячейку CALS-таблицы с той же колонкой в следующей строке (rowspan).</summary>
    public static DitaNode? MergeTableCellDown(DitaNode entry)
    {
        if (entry.Name != "entry" || entry.Parent is not { Name: "row" } row || row.Parent is null)
        {
            return null;
        }

        var rows = row.Parent.ElementChildren().Where(r => r.Name == "row").ToList();
        var rowIndex = rows.FindIndex(r => ReferenceEquals(r, row));
        if (rowIndex < 0 || rowIndex + 1 >= rows.Count)
        {
            return null;
        }

        var tgroup = FindAncestor(entry, "tgroup");
        if (tgroup is null)
        {
            return null;
        }

        var colNames = EnsureColumnNames(tgroup);
        var ownSpan = ColumnSpans(row, colNames).FirstOrDefault(s => ReferenceEquals(s.Entry, entry));
        if (ownSpan.Entry is null)
        {
            return null;
        }

        var nextRow = rows[rowIndex + 1];
        var target = ColumnSpans(nextRow, colNames).FirstOrDefault(s => s.Start == ownSpan.Start);
        if (target.Entry is null)
        {
            return null;
        }

        // Строка обязана содержать хотя бы одну ячейку — не опустошаем её целиком.
        if (nextRow.ElementChildren().Count(e => e.Name == "entry") <= 1)
        {
            return null;
        }

        var addedRows = int.TryParse(target.Entry.GetAttribute("morerows"), out var targetMore) ? targetMore : 0;
        var ownRows = int.TryParse(entry.GetAttribute("morerows"), out var ownMore) ? ownMore : 0;
        entry.SetAttribute("morerows", (ownRows + 1 + addedRows).ToString());

        MergeEntryContent(entry, target.Entry);
        target.Entry.RemoveSelf();
        return entry;
    }

    /// <summary>Переносит содержимое одной ячейки в другую, разделяя пробелом, если обе непусты.</summary>
    internal static void MergeEntryContent(DitaNode target, DitaNode source)
    {
        var hasContent = target.Children.Any(c => c.Kind != NodeKind.Text || !string.IsNullOrWhiteSpace(c.Value));
        if (hasContent && source.Children.Count > 0)
        {
            target.Add(DitaNode.Text(" "));
        }

        foreach (var child in source.Children.ToList())
        {
            source.Remove(child);
            target.Add(child);
        }
    }

    private static DitaNode? FindAncestor(DitaNode node, string name)
    {
        var current = node.Parent;
        while (current is not null)
        {
            if (current.Name == name)
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// Список имён колонок tgroup по порядку; создаёт недостающие <c>colspec</c> (когда их нет совсем или
    /// только часть) с уникальными именами, не конфликтующими с уже занятыми, и заполняет пустые <c>colname</c>.
    /// Число колонок — как у сетки: максимум из <c>@cols</c>, числа <c>colspec</c> и фактических ячеек строки.
    /// </summary>
    internal static List<string> EnsureColumnNames(DitaNode tgroup)
    {
        var names = CalsBorders.ColumnNames(tgroup);
        var colspecs = tgroup.ElementChildren().Where(e => e.Name == "colspec").ToList();
        for (var i = 0; i < colspecs.Count && i < names.Count; i++)
        {
            if (string.IsNullOrEmpty(colspecs[i].GetAttribute("colname")))
            {
                colspecs[i].SetAttribute("colname", names[i]);
            }
        }

        if (colspecs.Count < names.Count)
        {
            // Недостающие colspec дописываются после уже существующих (после title, перед thead/tbody).
            var anchor = colspecs.Count > 0
                ? colspecs[^1]
                : tgroup.ElementChildren().LastOrDefault(e => e.Name == "title");
            var at = anchor is null ? 0 : tgroup.IndexOf(anchor) + 1;
            for (var i = colspecs.Count; i < names.Count; i++)
            {
                var colspec = DitaNode.Element("colspec");
                colspec.SetAttribute("colname", names[i]);
                colspec.SetAttribute("colnum", (i + 1).ToString(CultureInfo.InvariantCulture));
                tgroup.Insert(at++, colspec);
                colspecs.Add(colspec);
            }
        }

        return colspecs.Select(c => c.GetAttribute("colname")!).ToList();
    }

    /// <summary>Для каждой ячейки строки — её начальная и конечная колонка (с учётом уже стоящих spans).</summary>
    private static List<(DitaNode Entry, string Start, string End)> ColumnSpans(DitaNode row, List<string> colNames)
    {
        var result = new List<(DitaNode, string, string)>();
        var cursor = 0;
        foreach (var entry in row.ElementChildren().Where(e => e.Name == "entry"))
        {
            string start, end;
            var namest = entry.GetAttribute("namest");
            var nameend = entry.GetAttribute("nameend");
            if (!string.IsNullOrEmpty(namest) && !string.IsNullOrEmpty(nameend))
            {
                start = namest!;
                end = nameend!;
                var endIndex = colNames.IndexOf(nameend!);
                cursor = endIndex >= 0 ? endIndex + 1 : cursor + 1;
            }
            else
            {
                var name = cursor < colNames.Count ? colNames[cursor] : $"c{cursor + 1}";
                start = end = name;
                cursor++;
            }

            result.Add((entry, start, end));
        }

        return result;
    }

    /// <summary>Уникальный идентификатор для элемента внутри документа.</summary>
    public static string GenerateId(DitaDocument document, string prefix)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in document.Root.DescendantsAndSelf())
        {
            var id = node.GetAttribute("id");
            if (!string.IsNullOrEmpty(id))
            {
                used.Add(id!);
            }
        }

        var counter = 1;
        string candidate;
        do
        {
            candidate = $"{prefix}_{counter++}";
        }
        while (used.Contains(candidate));

        return candidate;
    }

    // ------------------------------------------------------------- служебное

    public static DitaNode? PreviousElement(DitaNode node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return null;
        }

        DitaNode? previous = null;
        foreach (var child in parent.ElementChildren())
        {
            if (ReferenceEquals(child, node))
            {
                return previous;
            }

            previous = child;
        }

        return null;
    }

    public static DitaNode? NextElement(DitaNode node)
    {
        var parent = node.Parent;
        if (parent is null)
        {
            return null;
        }

        var found = false;
        foreach (var child in parent.ElementChildren())
        {
            if (found)
            {
                return child;
            }

            if (ReferenceEquals(child, node))
            {
                found = true;
            }
        }

        return null;
    }

    public static int ElementIndexOf(DitaNode parent, DitaNode child)
    {
        var index = 0;
        foreach (var candidate in parent.ElementChildren())
        {
            if (ReferenceEquals(candidate, child))
            {
                return index;
            }

            index++;
        }

        return -1;
    }

    public static int ChildIndexForElementIndex(DitaNode parent, int elementIndex)
    {
        if (elementIndex <= 0)
        {
            return 0;
        }

        var seen = 0;
        for (var i = 0; i < parent.Children.Count; i++)
        {
            if (parent.Children[i].Kind != NodeKind.Element)
            {
                continue;
            }

            seen++;
            if (seen == elementIndex)
            {
                return i + 1;
            }
        }

        return parent.Children.Count;
    }
}
