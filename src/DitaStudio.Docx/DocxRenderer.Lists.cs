using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Docx.Styling;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Drawing = DocumentFormat.OpenXml.Drawing;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Docx;

// DOCX: списки и шаги, нумерация.
public sealed partial class DocxRenderer
{
    private IEnumerable<OpenXmlCompositeElement> RenderList(DitaNode node, int level, int? numId, int ilvl, bool ordered)
    {
        var effectiveNumId = numId ?? AllocateNumbering(ordered, ordered ? null : MarkerFor(node), ordered ? ListNumberings.For(node) : null);
        foreach (var item in node.ElementChildren())
        {
            if (!Include(item))
            {
                continue;
            }

            if (item.Children.Count > 0 && !HasVisibleContent(item))
            {
                continue; // весь текст пункта отфильтрован (product и т. п.) — пустой пункт списка не выводим
            }

            if (item.Name is "li" or "sli" or "choice" or "stepsection" or "step" or "substep")
            {
                var first = true;
                foreach (var block in RenderListItem(item, level, effectiveNumId, ilvl))
                {
                    if (first)
                    {
                        // Пункт — цель перекрёстных ссылок: номер по порядку и закладка в его первом абзаце.
                        RecordListItem(block as W.Paragraph, item);
                        first = false;
                    }

                    yield return block;
                }
            }
        }
    }

    private IEnumerable<OpenXmlCompositeElement> RenderListItem(DitaNode item, int level, int numId, int ilvl) =>
        item.Name is "step" or "substep"
            ? RenderStepListItem(item, level, numId, ilvl)
            : RenderPlainListItem(item, numId, ilvl);

    private IEnumerable<OpenXmlCompositeElement> RenderStepListItem(DitaNode item, int level, int numId, int ilvl)
    {
        using var itemScope = BlockScope(item);
        var cmd = item.FirstElement("cmd");
        var firstParagraph = true;
        foreach (var child in item.Children)
        {
            if (child.Kind != NodeKind.Element || !Include(child))
            {
                continue;
            }

            if (ReferenceEquals(child, cmd))
            {
                using (BlockScope(child))
                {
                    yield return NumberedParagraph(RenderInlineRuns(child), numId, ilvl, DocxStyleCatalog.StepCommand);
                }

                firstParagraph = false;
                continue;
            }

            if (child.Name is "substeps")
            {
                foreach (var block in RenderList(child, level, numId: null, ilvl + 1, ordered: true))
                {
                    yield return block;
                }

                continue;
            }

            foreach (var block in RenderBlock(child, level))
            {
                yield return Indent(block, ilvl + 1);
            }
        }

        if (firstParagraph)
        {
            // <step> без <cmd> — по схеме невозможно, но на случай повреждённого документа
            yield return NumberedParagraph(new List<OpenXmlElement> { new W.Run() }, numId, ilvl);
        }
    }

    // li / sli / choice / stepsection — обычный пункт списка, возможно с вложенными блоками
    private IEnumerable<OpenXmlCompositeElement> RenderPlainListItem(DitaNode item, int numId, int ilvl)
    {
        using var itemScope = BlockScope(item);
        var nested = item.ElementChildren().Where(c => c.Name is "ul" or "ol" or "sl" or "choices").ToList();
        var directRuns = new List<OpenXmlElement>();
        foreach (var child in item.Children)
        {
            if (child.Kind == NodeKind.Text)
            {
                directRuns.Add(new W.Run(new W.Text(CollapseSpaces(child.Value)) { Space = SpaceProcessingModeValues.Preserve }));
                continue;
            }

            if (child.Kind != NodeKind.Element || !Include(child) || nested.Contains(child))
            {
                continue;
            }

            var def = _catalog.Get(child.Name);
            if (def is not null && def.Display is DisplayKind.Inline or DisplayKind.Empty)
            {
                directRuns.AddRange(RenderInlineRunsForNode(child));
            }
        }

        // Пустой абзац пункта нужен, только когда в нём нет блоков: если в пункте один отфильтрованный блок,
        // пустая строка с номером не остаётся.
        var hasBlocks = item.ElementChildren().Any(c => !IsInlineElement(c));
        if (!hasBlocks || HasVisibleRuns(directRuns))
        {
            yield return NumberedParagraph(directRuns, numId, ilvl);
        }

        foreach (var child in item.Children)
        {
            if (child.Kind != NodeKind.Element || !Include(child))
            {
                continue;
            }

            if (nested.Contains(child))
            {
                var ordered = child.Name == "ol";
                foreach (var block in RenderList(child, 0, numId: null, ilvl + 1, ordered))
                {
                    yield return block;
                }

                continue;
            }

            var def = _catalog.Get(child.Name);
            if (def is not null && def.Display is DisplayKind.Inline or DisplayKind.Empty)
            {
                continue;
            }

            foreach (var block in RenderBlock(child, 0))
            {
                yield return Indent(block, ilvl + 1);
            }
        }
    }

    /// <summary>Есть ли в прогонах видимое содержимое (непробельный текст, картинка, сноска) — пустой абзац не нужен.</summary>
    private static bool HasVisibleRuns(IEnumerable<OpenXmlElement> runs)
    {
        foreach (var run in runs)
        {
            if (run is W.Text text)
            {
                if (!string.IsNullOrWhiteSpace(text.Text))
                {
                    return true;
                }

                continue;
            }

            if (run.Descendants().Any(e => e is W.Text t && !string.IsNullOrWhiteSpace(t.Text) || e is W.Drawing or W.FootnoteReference))
            {
                return true;
            }
        }

        return false;
    }

    private static OpenXmlCompositeElement Indent(OpenXmlCompositeElement block, int ilvl)
    {
        if (block is W.Paragraph p)
        {
            var left = ((ilvl + 1) * 360).ToString();
            var properties = EnsureParagraphProperties(p);
            // Красная строка по умолчанию уже могла создать прямой w:ind с firstLine — в pPr
            // допускается только один Indentation, поэтому меняем Left у существующего.
            if (properties.Indentation is { } indentation)
            {
                indentation.Left = left;
            }
            else
            {
                properties.Indentation = new W.Indentation { Left = left };
            }
        }

        return block;
    }

    /// <summary>Свой маркер списка по классу (outputclass или имя элемента: sl, choices) из CSS.</summary>
    private DocxListMarker? MarkerFor(DitaNode list)
    {
        var classes = (list.GetAttribute("outputclass") ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Append(list.Name)
            .ToList();
        return Sheet.MarkerForClasses(classes);
    }

    private int AllocateNumbering(bool ordered, DocxListMarker? customMarker = null, ListNumberings.Style? numberStyle = null)
    {
        var abstractId = ordered
            ? numberStyle is null ? DecimalAbstractNumId : CustomOrderedAbstract(numberStyle)
            : customMarker is null ? BulletAbstractNumId
            : CustomBulletAbstract(customMarker);

        var numId = _nextNumId++;
        var instance = new W.NumberingInstance(new W.AbstractNumId { Val = abstractId }) { NumberID = numId };

        // Все нумерованные списки ссылаются на одно abstractNum — без явного сброса Word
        // продолжает счёт с предыдущего списка (шаги второй задачи начинались бы с 8).
        if (ordered)
        {
            for (var level = 0; level < 9; level++)
            {
                instance.Append(new W.LevelOverride(new W.StartOverrideNumberingValue { Val = 1 }) { LevelIndex = level });
            }
        }

        _numberingPart.Numbering!.Append(instance);
        return numId;
    }

    /// <summary>abstractNum со своим маркером на всех уровнях — один на каждый маркер. По схеме
    /// все abstractNum обязаны идти раньше любого num, поэтому вставляется перед первым num.</summary>
    private int CustomBulletAbstract(DocxListMarker marker)
    {
        if (_customBulletAbstracts.TryGetValue(marker, out var existing))
        {
            return existing;
        }

        var id = _nextCustomAbstractId++;
        InsertAbstract(DocxNumbering.Bullet(id, _ => marker, Sheet.BulletColor));
        _customBulletAbstracts[marker] = id;
        return id;
    }

    /// <summary>abstractNum вида нумерации (класс number-… на ol) — один на каждый вид.</summary>
    private int CustomOrderedAbstract(ListNumberings.Style style)
    {
        if (_customNumberAbstracts.TryGetValue(style.Token, out var existing))
        {
            return existing;
        }

        var id = _nextCustomAbstractId++;
        InsertAbstract(DocxNumbering.Ordered(id, style, Sheet.OrderedColor));
        _customNumberAbstracts[style.Token] = id;
        return id;
    }

    // По схеме все abstractNum идут раньше любого num — вставляем перед первым экземпляром нумерации.
    private void InsertAbstract(W.AbstractNum abstractNum)
    {
        var numbering = _numberingPart.Numbering!;
        var firstInstance = numbering.Elements<W.NumberingInstance>().FirstOrDefault();
        if (firstInstance is null)
        {
            numbering.Append(abstractNum);
        }
        else
        {
            numbering.InsertBefore(abstractNum, firstInstance);
        }
    }

    private W.Paragraph NumberedParagraph(List<OpenXmlElement> runs, int numId, int ilvl,
        string style = DocxStyleCatalog.ListItem)
    {
        var paragraph = new W.Paragraph(new W.ParagraphProperties(
            new W.ParagraphStyleId { Val = ParagraphStyle(style) },
            new W.NumberingProperties(
                new W.NumberingLevelReference { Val = ilvl },
                new W.NumberingId { Val = numId })));
        paragraph.Append(runs);
        TrimEdges(paragraph);
        return Track(paragraph);
    }
}
