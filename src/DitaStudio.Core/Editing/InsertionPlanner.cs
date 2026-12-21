using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Editing;

/// <summary>Решённое место блока; ElementIndex считается среди дочерних элементов.</summary>
public readonly record struct BlockPlacement(DitaNode Parent, int ElementIndex);

public enum ParagraphPlacement
{
    Default,
    InsideListItem
}

public static class InsertionPlanner
{
    private static readonly string[] PreferredTextBlocks = { "p", "li", "step", "dd", "entry" };

    public static BlockPlacement? PlaceBlock(DitaNode anchor, string name, InsertPoint? slot = null,
        ParagraphPlacement paragraphs = ParagraphPlacement.Default) =>
        PlaceNames(anchor, new[] { name }, slot, paragraphs);

    public static BlockPlacement? PlaceBlocks(DitaNode anchor, IReadOnlyList<DitaNode> blocks,
        InsertPoint? slot = null, ParagraphPlacement paragraphs = ParagraphPlacement.Default)
    {
        var names = blocks.Where(b => b.Kind == NodeKind.Element).Select(b => b.Name).ToArray();
        return names.Length == 0 ? null : PlaceNames(anchor, names, slot, paragraphs);
    }

    private static BlockPlacement? PlaceNames(DitaNode anchor, IReadOnlyList<string> names,
        InsertPoint? slot, ParagraphPlacement paragraphs)
    {
        // Явный допустимый слот неприкосновенен: даже абзац внутри li встаёт туда, куда его просили.
        if (slot is { } exact && Accepts(exact.Parent, exact.Index, names))
        {
            return new BlockPlacement(exact.Parent, exact.Index);
        }

        // Абзац как самостоятельный блок не остаётся внутри li, если это обычная вставка без допустимого слота.
        if (paragraphs == ParagraphPlacement.Default && names.Contains("p") &&
            OutermostListForParagraph(anchor) is { } list)
        {
            return After(list, names);
        }

        if (slot is { } rejected)
        {
            // Точный контейнер не принял объект — выходим после него и выше, но якорь не трогаем.
            return After(rejected.Parent, names);
        }

        // Текст прямо в ячейке: блоки идут внутрь неё, как и раньше.
        if (anchor.Name is "entry" or "stentry" &&
            Accepts(anchor, anchor.ElementChildren().Count(), names))
        {
            return new BlockPlacement(anchor, anchor.ElementChildren().Count());
        }

        return After(anchor, names);
    }

    private static BlockPlacement? After(DitaNode from, IReadOnlyList<string> names)
    {
        for (var node = from; node.Parent is { } parent; node = parent)
        {
            var index = EditCommands.ElementIndexOf(parent, node) + 1;
            if (Accepts(parent, index, names))
            {
                return new BlockPlacement(parent, index);
            }
        }

        return null;
    }

    private static bool Accepts(DitaNode parent, int elementIndex, IReadOnlyList<string> names)
    {
        if (DitaCatalog.Default.Get(parent.Name) is not { } def)
        {
            return false;
        }

        var all = DitaCatalog.ChildNames(parent).ToList();
        elementIndex = Math.Clamp(elementIndex, 0, all.Count);
        all.InsertRange(elementIndex, names);
        return def.Automaton.Validate(all, out _, out _);
    }

    /// <summary>
    /// Внешний список (ul/ol), в контексте пункта которого стоит якорь, или null.
    /// Таблица и её ячейки прерывают поиск: абзац в ячейке остаётся в ячейке, даже если таблица внутри li.
    /// Обёртки вроде div внутри li поиск не прерывают — берётся самый внешний список.
    /// </summary>
    private static DitaNode? OutermostListForParagraph(DitaNode anchor)
    {
        DitaNode? list = null;
        foreach (var node in anchor.Ancestors())
        {
            if (DitaCatalog.Default.Get(node.Name) is { Display: DisplayKind.Table })
            {
                break;
            }

            if (node.Name is "ul" or "ol")
            {
                list = node;
            }
        }

        return list;
    }

    public static string? DefaultTextBlock(InsertPoint slot)
    {
        var allowed = DitaCatalog.Default.InsertableAt(slot.Parent, slot.Index)
            .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty)).ToList();
        var preferred = PreferredTextBlocks.FirstOrDefault(n => allowed.Any(d => d.Name == n));
        return preferred ?? allowed.FirstOrDefault(d => d.IsMixed)?.Name ?? allowed.FirstOrDefault()?.Name;
    }

    public static DitaNode? InsertDefaultBlock(InsertPoint slot)
    {
        var allowed = DitaCatalog.Default.InsertableAt(slot.Parent, slot.Index)
            .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty)).ToList();
        var def = PreferredTextBlocks.Select(n => allowed.FirstOrDefault(d => d.Name == n))
                      .FirstOrDefault(d => d is not null)
                  ?? allowed.FirstOrDefault(d => d.IsMixed) ?? allowed.FirstOrDefault();
        return def is null ? null : EditCommands.InsertInto(slot.Parent, def.Name, slot.Index);
    }

    public static DitaNode? InsertBlock(DitaNode anchor, string name, InsertPoint? slot = null,
        ParagraphPlacement paragraphs = ParagraphPlacement.Default)
    {
        var place = PlaceBlock(anchor, name, slot, paragraphs);
        return place is { } p ? EditCommands.InsertInto(p.Parent, name, p.ElementIndex) : null;
    }

    public static IReadOnlyList<DitaNode>? InsertBlocks(DitaNode anchor, IReadOnlyList<DitaNode> blocks,
        InsertPoint? slot = null, ParagraphPlacement paragraphs = ParagraphPlacement.Default)
    {
        var place = PlaceBlocks(anchor, blocks, slot, paragraphs);
        if (place is not { } p)
        {
            return null;
        }

        var at = EditCommands.ChildIndexForElementIndex(p.Parent, p.ElementIndex);
        var inserted = new List<DitaNode>(blocks.Count);
        for (var i = 0; i < blocks.Count; i++)
        {
            p.Parent.Insert(Math.Min(at + i, p.Parent.Children.Count), blocks[i]);
            inserted.Add(blocks[i]);
        }

        return inserted;
    }

    /// <summary>Продолжение li>p — новый li после всего текущего li, с вложенными блоками.</summary>
    public static BlockPlacement? NextListItem(DitaNode paragraph)
    {
        if (paragraph.Name != "p" || paragraph.Parent is not { Name: "li" } item ||
            item.Parent is not { Name: "ul" or "ol" } list)
        {
            return null;
        }

        var index = EditCommands.ElementIndexOf(list, item) + 1;
        if (!DitaCatalog.Default.CanInsert(list, "li", index))
        {
            return null;
        }

        var probe = DitaNode.Element("li");
        return DitaCatalog.Default.CanInsert(probe, "p", 0) ? new BlockPlacement(list, index) : null;
    }
}
