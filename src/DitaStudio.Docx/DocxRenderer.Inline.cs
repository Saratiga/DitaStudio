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
using DitaStudio.Core.Localization;

namespace DitaStudio.Docx;

// DOCX: фразовые элементы, ссылки, сноски, изображения в тексте.
public sealed partial class DocxRenderer
{
    private List<OpenXmlElement> RenderInlineRuns(DitaNode node)
    {
        var runs = new List<OpenXmlElement>();
        foreach (var child in node.Children)
        {
            runs.AddRange(RenderInlineRunsForNode(child));
        }

        return runs;
    }

    private IEnumerable<OpenXmlElement> RenderInlineRunsForNode(DitaNode node) =>
        node.Kind == NodeKind.Element
            ? WithMarker(node, WithInlineClasses(node, () => RenderInlineRunsForNodeCore(node)))
            : RenderInlineRunsForNodeCore(node);

    /// <summary>Маркер: класс mark-… с цветом из палитры выделения Word (красный, жёлтый, зелёный, синий…) ставится на знаки как
    /// настоящее «выделение текста» — Word допускает его только прямо в прогоне, не в стиле. Вложенный маркер главнее внешнего.</summary>
    private static IEnumerable<OpenXmlElement> WithMarker(DitaNode node, IEnumerable<OpenXmlElement> runs)
    {
        if (TextFormatting.MarkOf(node) is not { } hex || DocxPropsWriter.HighlightFor(hex[1..]) is not { } color)
        {
            return runs;
        }

        var list = runs.ToList();
        // На тёмном выделении (синее…) текст белый, если цвет не задан: Word при «авто» цвете делает так сам, но не каждый просмотрщик.
        var white = TextFormatting.IsDarkColor(hex) && TextFormatting.ColorOf(node) is null;
        foreach (var run in list.SelectMany(e => e is W.Run r ? new[] { r } : e.Descendants<W.Run>()))
        {
            if (run.RunProperties?.Highlight is null)
            {
                var properties = run.RunProperties ??= new W.RunProperties();
                properties.Highlight = new W.Highlight { Val = color };
                if (white && properties.Color is null)
                {
                    properties.Color = new W.Color { Val = "FFFFFF" };
                }
            }
        }

        return list;
    }

    private IEnumerable<OpenXmlElement> RenderInlineRunsForNodeCore(DitaNode node)
    {
        switch (node.Kind)
        {
            case NodeKind.Text:
                yield return new W.Run(new W.Text(CollapseSpaces(node.Value)) { Space = SpaceProcessingModeValues.Preserve });
                yield break;
            case NodeKind.Comment:
            case NodeKind.ProcessingInstruction:
                yield break;
        }

        if (!Include(node))
        {
            yield break;
        }

        switch (node.Name)
        {
            case "b":
                foreach (var r in Styled(node, bold: true)) yield return r;
                yield break;
            case "i":
                foreach (var r in Styled(node, italic: true)) yield return r;
                yield break;
            case "u":
                foreach (var r in Styled(node, underline: true)) yield return r;
                yield break;
            case "sup":
                foreach (var r in Styled(node, vertical: W.VerticalPositionValues.Superscript)) yield return r;
                yield break;
            case "sub":
                foreach (var r in Styled(node, vertical: W.VerticalPositionValues.Subscript)) yield return r;
                yield break;
            case "line-through":
                foreach (var r in Styled(node, strike: true)) yield return r;
                yield break;
            case "codeph":
            case "apiname":
            case "option":
            case "parmname":
            case "synph":
            case "cmdname":
            case "filepath":
            case "msgnum":
            case "msgph":
            case "systemoutput":
            case "userinput":
            case "varname":
            case "coderef":
            case "shortcut":
                foreach (var r in Styled(node, runStyle: DocxStyleCatalog.CodeChar)) yield return r;
                yield break;
            case "uicontrol":
            case "wintitle":
                foreach (var r in Styled(node, runStyle: DocxStyleCatalog.UiControl)) yield return r;
                yield break;
            case "term" when node.Children.Count > 0:
                foreach (var r in Styled(node, runStyle: DocxStyleCatalog.Term)) yield return r;
                yield break;
            case "menucascade":
            {
                var parts = node.ElementChildren().Where(c => c.Name == "uicontrol").ToList();
                for (var i = 0; i < parts.Count; i++)
                {
                    if (i > 0)
                    {
                        yield return new W.Run(new W.Text(" → ") { Space = SpaceProcessingModeValues.Preserve });
                    }

                    foreach (var r in Styled(parts[i], runStyle: DocxStyleCatalog.UiControl))
                    {
                        yield return r;
                    }
                }

                yield break;
            }
            case "q":
                yield return new W.Run(new W.Text("«"));
                foreach (var r in RenderInlineRunsForChildren(node)) yield return r;
                yield return new W.Run(new W.Text("»"));
                yield break;
            case "image":
            case "glossSymbol":
            case "hazardsymbol":
                foreach (var r in RenderImage(node)) yield return r;
                yield break;
            case "xref":
            case "link":
                foreach (var r in RenderXref(node)) yield return r;
                yield break;
            case "fn":
                yield return RenderFootnote(node);
                yield break;
            case "indexterm":
                foreach (var r in IndexFieldRuns(node)) yield return r;
                yield break;
            case "index-see":
            case "index-see-also":
            case "sort-as":
            case "draft-comment" when !_options.ShowDraftComments:
                yield break;
            // "keyword"/"term"/"text" не перечислены явно — совпадают с default
            // (KeyTextFor + рекурсия по детям), отдельная ветка была байт-в-байт
            // дублем default и ничего не меняла.
            default:
            {
                var keyText = KeyTextFor(node);
                if (keyText is not null && node.Children.Count == 0)
                {
                    yield return new W.Run(new W.Text(keyText) { Space = SpaceProcessingModeValues.Preserve });
                    yield break;
                }

                foreach (var r in RenderInlineRunsForChildren(node)) yield return r;
                yield break;
            }
        }
    }

    private IEnumerable<OpenXmlElement> RenderInlineRunsForChildren(DitaNode node)
    {
        foreach (var child in node.Children)
        {
            foreach (var r in RenderInlineRunsForNode(child))
            {
                yield return r;
            }
        }
    }

    private IEnumerable<OpenXmlElement> Styled(DitaNode node, bool bold = false, bool italic = false,
        bool underline = false, bool strike = false, string? runStyle = null,
        W.VerticalPositionValues? vertical = null)
    {
        foreach (var child in node.Children)
        {
            if (child.Kind == NodeKind.Text)
            {
                // порядок элементов rPr задан схемой OOXML
                var props = new List<OpenXmlElement>();
                if (runStyle is not null) props.Add(new W.RunStyle { Val = runStyle });
                if (bold) props.Add(new W.Bold());
                if (italic) props.Add(new W.Italic());
                if (strike) props.Add(new W.Strike());
                if (underline) props.Add(new W.Underline { Val = W.UnderlineValues.Single });
                if (vertical is not null) props.Add(new W.VerticalTextAlignment { Val = vertical.Value });

                yield return props.Count > 0
                    ? new W.Run(new W.RunProperties(props.ToArray()), new W.Text(CollapseSpaces(child.Value)) { Space = SpaceProcessingModeValues.Preserve })
                    : new W.Run(new W.Text(CollapseSpaces(child.Value)) { Space = SpaceProcessingModeValues.Preserve });
            }
            else if (child.Kind == NodeKind.Element)
            {
                foreach (var r in RenderInlineRunsForNode(child))
                {
                    yield return r;
                }
            }
        }
    }

    private string? KeyTextFor(DitaNode node)
    {
        var keyref = node.GetAttribute("keyref");
        if (string.IsNullOrWhiteSpace(keyref))
        {
            return null;
        }

        return _project.ResolveKey(keyref!.Split('/')[0], _options.CurrentKeyScope)?.KeyText;
    }

    private IEnumerable<OpenXmlElement> RenderXref(DitaNode node)
    {
        var href = node.GetAttribute("href");
        var keyref = node.GetAttribute("keyref");
        string? bookmark = null;
        string? external = null;
        string? label = null;

        if (!string.IsNullOrWhiteSpace(keyref))
        {
            var keyDef = _project.ResolveKey(keyref!.Split('/')[0], _options.CurrentKeyScope);
            if (keyDef is not null)
            {
                label = keyDef.KeyText;
                if (keyDef.ResolvedPath is not null)
                {
                    bookmark = _options.TopicBookmark?.Invoke(keyDef.ResolvedPath, null);
                }
                else if (keyDef.Href is not null)
                {
                    external = keyDef.Href;
                }
            }
        }

        if (bookmark is null && external is null && !string.IsNullOrWhiteSpace(href))
        {
            if (RefResolver.IsExternal(href!) || node.GetAttribute("scope") is "external" or "peer")
            {
                external = href;
            }
            else if (_document.FilePath is not null)
            {
                var reference = RefResolver.Parse(_document.FilePath, href!);
                if (reference.Path is not null)
                {
                    bookmark = _options.TopicBookmark?.Invoke(reference.Path, reference.ElementId ?? reference.TopicId);
                    label ??= TitleOf(reference);
                }
            }
        }

        var innerRuns = RenderInlineRuns(node).ToList();
        var hasText = innerRuns.OfType<W.Run>().Any(r => r.GetFirstChild<W.Text>()?.Text.Length > 0);
        var target = CrossReferenceLabels.TargetOf(node, _document.FilePath);
        if (target is var (targetPath, targetId) && bookmark is null)
        {
            // Ссылка на элемент (рисунок, таблицу, пункт, раздел) — на его закладку; нет её в документе — станет текстом.
            bookmark = CrossReferenceLabels.BookmarkName(targetPath, targetId);
        }

        if (!hasText)
        {
            var fallback = label ?? external ?? href ?? string.Empty;
            innerRuns = new List<OpenXmlElement>
            {
                new W.Run(new W.Text(target is var (path, id)
                    ? CrossReferences.Token(path, id, CrossReferenceLabels.FormOf(node), fallback)
                    : fallback) { Space = SpaceProcessingModeValues.Preserve })
            };
        }

        if (bookmark is not null)
        {
            yield return new W.Hyperlink(LinkRuns(innerRuns)) { Anchor = bookmark, History = true };
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(external))
        {
            var relId = "hlink" + _nextImageId++;
            _mainPart.AddHyperlinkRelationship(new Uri(external!, UriKind.RelativeOrAbsolute), true, relId);
            yield return new W.Hyperlink(LinkRuns(innerRuns)) { Id = relId, History = true };
            yield break;
        }

        foreach (var r in innerRuns)
        {
            yield return r;
        }
    }

    private string? TitleOf(DitaReference reference)
    {
        if (reference.Path is null || !File.Exists(reference.Path))
        {
            return null;
        }

        var doc = _project.TryGetDocument(reference.Path);
        if (doc is null)
        {
            return null;
        }

        if (reference.TopicId is null)
        {
            return doc.Title;
        }

        var topic = RefResolver.FindById(doc.Root, reference.TopicId);
        var title = topic?.FirstElement("title")?.InnerText.Trim();
        return string.IsNullOrEmpty(title) ? doc.Title : title;
    }

    private IEnumerable<OpenXmlCompositeElement> RenderRelatedLinks(DitaNode node)
    {
        var links = node.DescendantsAndSelf()
            .Where(n => n.Kind == NodeKind.Element && n.Name == "link" && Include(n))
            .ToList();
        if (links.Count == 0)
        {
            yield break;
        }

        yield return Para(DocxStyleCatalog.RelatedLinksTitle, L.RelatedLinks);
        foreach (var link in links)
        {
            yield return Para(DocxStyleCatalog.RelatedLink, RenderXref(link).ToList());
        }
    }

    private W.Run RenderFootnote(DitaNode node)
    {
        var footnotesPart = _mainPart.FootnotesPart ?? _mainPart.AddNewPart<FootnotesPart>();
        EnsureFootnotesRoot(footnotesPart);

        var id = _nextFootnoteId++;
        var callout = node.GetAttribute("callout");
        RecordTarget(null, node, XrefTargetKind.Footnote, null,
            string.IsNullOrWhiteSpace(callout) ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : callout, node.InnerText);
        var runs = RenderInlineRuns(node);
        var paragraph = new W.Paragraph(
            new W.ParagraphProperties(new W.ParagraphStyleId { Val = DocxStyleCatalog.FootnoteText }),
            new W.Run(new W.RunProperties(new W.RunStyle { Val = "FootnoteReference" }), new W.FootnoteReferenceMark()),
            new W.Run(new W.Text(" ") { Space = SpaceProcessingModeValues.Preserve }));
        foreach (var run in runs)
        {
            paragraph.Append(run);
        }

        footnotesPart.Footnotes!.Append(new W.Footnote(paragraph) { Id = id });

        return new W.Run(new W.RunProperties(new W.RunStyle { Val = "FootnoteReference" }), new W.FootnoteReference { Id = id });
    }

    private static void EnsureFootnotesRoot(FootnotesPart part)
    {
        if (part.Footnotes is not null)
        {
            return;
        }

        part.Footnotes = new W.Footnotes(
            new W.Footnote(new W.Paragraph(new W.Run(new W.SeparatorMark()))) { Type = W.FootnoteEndnoteValues.Separator, Id = -1 },
            new W.Footnote(new W.Paragraph(new W.Run(new W.ContinuationSeparatorMark()))) { Type = W.FootnoteEndnoteValues.ContinuationSeparator, Id = 0 });
    }

    private IEnumerable<OpenXmlElement> RenderImage(DitaNode node)
    {
        var href = node.GetAttribute("href");
        if (string.IsNullOrWhiteSpace(href))
        {
            var keyDef = node.GetAttribute("keyref") is { } k ? _project.ResolveKey(k, _options.CurrentKeyScope) : null;
            href = keyDef?.Href;
        }

        if (string.IsNullOrWhiteSpace(href) || RefResolver.IsExternal(href!) || _document.FilePath is null)
        {
            yield break;
        }

        var absolute = ImagePaths.Resolve(_document.FilePath, _project.RootPath, href!);
        if (absolute is null || !File.Exists(absolute))
        {
            _options.Warnings.Add(Loc.T("Core_ImageNotFound0", href));
            yield break;
        }

        var alt = node.GetAttribute("alt") ?? node.FirstElement("alt")?.InnerText ?? string.Empty;
        var extension = Path.GetExtension(absolute).ToLowerInvariant();
        var supported = extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".tif" or ".tiff";

        if (extension == ".svg" && _options.ImageRasterizer is { } rasterizer)
        {
            // SVG Word не читает: на экспорте он растеризуется в PNG (вдвое плотнее экрана — чётче в печати), размер — как у обычной картинки.
            var (svgWidth, svgHeight) = ImageSize.ReadEmuSize(absolute, node.GetAttribute("width"), node.GetAttribute("height"));
            var svgLook = Sheet.ImageLookFor(node, TextWidthPt);
            if (svgLook is not null)
            {
                (svgWidth, svgHeight) = svgLook.Apply(svgWidth, svgHeight);
            }

            const long emuPerPixel = 9525;
            var png = rasterizer.RasterizeSvg(absolute, (int)Math.Clamp(svgWidth * 2 / emuPerPixel, 1, 8000), (int)Math.Clamp(svgHeight * 2 / emuPerPixel, 1, 8000));
            if (png is { Length: > 0 } && DocxPictures.AddPng(_mainPart, png) is { } svgRelId)
            {
                yield return DocxPictures.Inline(svgRelId, svgWidth, svgHeight, (uint)_nextImageId++, Path.GetFileName(absolute), alt, svgLook?.Border);
                yield break;
            }

            _options.Warnings.Add(Loc.T("Core_TheSVGImage0CouldNot", href));
            yield return new W.Run(new W.RunProperties(new W.Italic(), new W.Color { Val = "808080" }),
                new W.Text($"[изображение: {Path.GetFileName(absolute)}{(string.IsNullOrEmpty(alt) ? string.Empty : " — " + alt)}]"));
            yield break;
        }

        if (!supported)
        {
            _options.Warnings.Add(Loc.T("Core_TheImageFormatIsNotSupported", href));
            yield return new W.Run(new W.RunProperties(new W.Italic(), new W.Color { Val = "808080" }),
                new W.Text($"[изображение: {Path.GetFileName(absolute)}{(string.IsNullOrEmpty(alt) ? string.Empty : " — " + alt)}]"));
            yield break;
        }

        var relId = DocxPictures.AddImage(_mainPart, absolute)!;
        var (widthEmu, heightEmu) = ImageSize.ReadEmuSize(absolute, node.GetAttribute("width"), node.GetAttribute("height"));
        var look = Sheet.ImageLookFor(node, TextWidthPt);
        if (look is not null)
        {
            (widthEmu, heightEmu) = look.Apply(widthEmu, heightEmu); // CSS перекрывает размер из атрибутов DITA
        }

        var imageId = _nextImageId++;
        yield return DocxPictures.Inline(relId, widthEmu, heightEmu, (uint)imageId, Path.GetFileName(absolute), alt, look?.Border);
    }
}
