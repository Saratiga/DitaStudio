using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Editing;

public sealed class BlockRetagPlan
{
    internal BlockRetagPlan(BlockSpan span, ElementDef target, ElementDef? item, IReadOnlyList<DitaNode> blocks)
    {
        Span = span;
        Target = target;
        Item = item;
        Blocks = blocks;
    }

    public BlockSpan Span { get; }
    public ElementDef Target { get; }
    public IReadOnlyList<DitaNode> Blocks { get; }
    internal ElementDef? Item { get; }
    internal bool IsGroupedList => Item is not null;
}

public static class BlockRetag
{
    public static IReadOnlyList<ElementDef> Candidates(BlockSpan span)
    {
        var result = new List<ElementDef>();
        foreach (var def in DitaCatalog.Default.Elements.Values)
        {
            if (IsBlock(def) && Prepare(span, def.Name) is not null)
            {
                result.Add(def);
            }
        }

        return result.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
    }

    public static BlockRetagPlan? Prepare(BlockSpan span, string targetName)
    {
        if (!TryElements(span, out var elements))
        {
            return null;
        }

        var catalog = DitaCatalog.Default;
        if (catalog.Get(targetName) is not { } target || !IsBlock(target))
        {
            return null;
        }

        if (elements.All(n => n.Name == targetName) || HasReference(elements))
        {
            return null;
        }

        if (target.Name is "ul" or "ol" && elements.All(n => n.Name == "p"))
        {
            return PrepareList(span, elements, target);
        }

        if (!ParentAccepts(span, elements, target, grouped: false) ||
            elements.Any(n => !AcceptsContent(n, target) ||
                              !HasRequiredAttributes(n, target) ||
                              !AttributesValid(n, target)))
        {
            return null;
        }

        return new BlockRetagPlan(span, target, null, elements);
    }

    private static BlockRetagPlan? PrepareList(BlockSpan span, IReadOnlyList<DitaNode> paragraphs, ElementDef target)
    {
        var catalog = DitaCatalog.Default;
        if (target.Attributes.Values.Any(a => a.Required) || catalog.Get("li") is not { } item || !IsBlock(item))
        {
            return null;
        }

        if (!ParentAccepts(span, paragraphs, target, grouped: true) ||
            !target.Automaton.Validate(Enumerable.Repeat(item.Name, paragraphs.Count).ToList(), out _, out _))
        {
            return null;
        }

        if (paragraphs.Any(p => !AcceptsContent(p, item) ||
                                !HasRequiredAttributes(p, item) ||
                                !AttributesValid(p, item)))
        {
            return null;
        }

        return new BlockRetagPlan(span, target, item, paragraphs);
    }

    public static IReadOnlyList<DitaNode> Apply(DitaDocument document, BlockRetagPlan plan)
    {
        if (plan.Item is not null)
        {
            return ApplyList(plan);
        }

        foreach (var node in plan.Blocks)
        {
            var oldName = node.Name;
            if (node.GetAttribute("class") is not null)
            {
                node.SetAttribute("class", plan.Target.ClassAttr);
            }

            EditCommands.ChangeElementName(node, plan.Target.Name);

            if (IsParagraph(oldName) && !IsParagraph(plan.Target.Name))
            {
                TextFormatting.SetToken(node, ParagraphFormatting.FirstLinePrefix, null);
            }

            if (IsParagraph(plan.Target.Name))
            {
                // Специальный helper для уже существующего узла: он не принимает anchor и
                // меняет node только при едином непустом значении у остальных p/title.
                ParagraphFormatting.ApplyDocumentDefaultToRetagged(document, node);
            }
        }

        return plan.Blocks;
    }

    private static IReadOnlyList<DitaNode> ApplyList(BlockRetagPlan plan)
    {
        var parent = plan.Span.Parent;
        var itemDef = plan.Item!;
        var list = DitaNode.Element(plan.Target.Name);

        // ChangeElementName требует, чтобы у меняемого узла был родитель, поэтому имя меняем до переноса.
        foreach (var paragraph in plan.Blocks)
        {
            if (paragraph.GetAttribute("class") is not null)
            {
                paragraph.SetAttribute("class", itemDef.ClassAttr);
            }

            EditCommands.ChangeElementName(paragraph, itemDef.Name);
            TextFormatting.SetToken(paragraph, ParagraphFormatting.FirstLinePrefix, null);
        }

        var at = plan.Span.First;
        var children = plan.Span.Nodes.ToList(); // здесь уже li, но между ними могли быть пробельные текстовые узлы
        foreach (var child in children)
        {
            parent.Remove(child);
        }

        parent.Insert(at, list);
        foreach (var child in children)
        {
            list.Add(child);
        }

        return new[] { list };
    }

    private static bool IsParagraph(string name) => name is "p" or "title";

    internal static bool IsBlock(ElementDef def) =>
        def.Display is DisplayKind.Block or DisplayKind.Container;

    private static bool TryElements(BlockSpan span, out List<DitaNode> elements)
    {
        elements = new List<DitaNode>();
        var parent = span.Parent;
        if (span.First < 0 || span.Last >= parent.Children.Count || span.First > span.Last)
        {
            return false;
        }

        foreach (var child in span.Nodes)
        {
            if (child.Kind == NodeKind.Element)
            {
                if (DitaCatalog.Default.Get(child.Name) is not { } sourceDef || !IsBlock(sourceDef))
                {
                    return false; // менять тип можно только у исходников Block/Container
                }

                elements.Add(child);
            }
            else if (child.Kind != NodeKind.Text || !string.IsNullOrWhiteSpace(child.Value))
            {
                return false; // комментарий, PI или значимый текст не переназначаются
            }
        }

        return elements.Count > 0;
    }

    private static bool HasReference(IEnumerable<DitaNode> nodes) =>
        nodes.Any(n => n.GetAttribute("conref") is not null || n.GetAttribute("conkeyref") is not null);

    private static bool AcceptsContent(DitaNode source, ElementDef target)
    {
        var children = source.ElementChildren().Select(n => n.Name).ToList();
        if (!target.Automaton.Validate(children, out _, out _))
        {
            return false;
        }

        var hasText = source.Children.Any(c => c.Kind == NodeKind.Text && !string.IsNullOrWhiteSpace(c.Value));
        return !hasText || target.Automaton.AllowsText;
    }

    private static bool HasRequiredAttributes(DitaNode source, ElementDef target)
    {
        foreach (var attr in target.Attributes.Values.Where(a => a.Required))
        {
            if (source.GetAttribute(attr.Name) is null)
            {
                return false; // class тоже должен быть явно в исходнике, если он required у цели
            }
        }

        return true;
    }

    private static bool AttributesValid(DitaNode source, ElementDef target)
    {
        foreach (var attr in source.Attributes)
        {
            if (attr.Name == "class" || !target.Attributes.TryGetValue(attr.Name, out var def) ||
                def.Type != AttrType.Enumeration || def.Values.Count == 0)
            {
                continue;
            }

            if (!def.Values.Contains(attr.Value, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ParentAccepts(BlockSpan span, IReadOnlyList<DitaNode> elements, ElementDef target, bool grouped)
    {
        if (DitaCatalog.Default.Get(span.Parent.Name) is not { } parentDef)
        {
            return false;
        }

        var names = DitaCatalog.ChildNames(span.Parent);
        var before = span.Parent.Children.Take(span.First).Count(n => n.Kind == NodeKind.Element);
        var replacement = grouped ? new[] { target.Name } : elements.Select(_ => target.Name);
        var result = names.Take(before).Concat(replacement).Concat(names.Skip(before + elements.Count)).ToList();
        return parentDef.Automaton.Validate(result, out _, out _);
    }
}
