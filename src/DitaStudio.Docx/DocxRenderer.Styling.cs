using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx.Styling;
using DocumentFormat.OpenXml;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Docx;

// Оформление через именованные стили: абзацы получают стиль из DocxStyleCatalog, а если у
// элемента (или его предка) есть класс с правилом в пользовательском CSS — производный стиль
// «базовый + класс», который Word показывает в списке стилей как обычный.
public sealed partial class DocxRenderer
{
    private readonly List<ClassContext> _blockContexts = new();
    private readonly List<ClassContext> _inlineContexts = new();
    private readonly Dictionary<string, string> _derivedStyles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usedStyleIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _firstLineStyles = new(StringComparer.Ordinal);
    private readonly HashSet<W.Run> _classStyledRuns = new(ReferenceEqualityComparer.Instance);

    private DocxStyleSheet Sheet => _options.Styles;

    /// <summary>Классы и правила элемента для производного стиля. <paramref name="TextOnly"/> — элемент таблицы (ячейка, строка, таблица): его рамки,
    /// заливка и поля — свойства ячейки и таблицы, в стиль абзаца внутри идёт только оформление текста.</summary>
    private sealed record ClassContext(string Key, IReadOnlyList<string> Classes, IReadOnlyList<DocxSelectorRule> Rules, bool TextOnly = false);

    // Части таблиц DITA: правила CSS для них оформляют ячейку или таблицу, а не абзацы внутри.
    private static readonly HashSet<string> TableParts = new(StringComparer.Ordinal)
    {
        "table", "tgroup", "thead", "tbody", "row", "entry", "simpletable", "sthead", "strow", "stentry",
        "properties", "prophead", "property", "proptypehd", "propvaluehd", "propdeschd", "proptype", "propvalue", "propdesc",
        "choicetable", "chhead", "chrow", "choptionhd", "chdeschd", "choption", "chdesc"
    };

    private sealed class Scope : IDisposable
    {
        private readonly List<ClassContext>? _list;
        private readonly Action? _onDispose;

        public Scope(List<ClassContext>? list, Action? onDispose = null)
        {
            _list = list;
            _onDispose = onDispose;
        }

        public void Dispose()
        {
            _list?.RemoveAt(_list.Count - 1);
            _onDispose?.Invoke();
        }
    }

    // ::before блока — текст в начале его первого абзаца, ::after — в конце последнего (content из CSS).
    private readonly List<string> _pendingBefore = new();
    private W.Paragraph? _lastParagraph;

    private W.Paragraph Track(W.Paragraph paragraph)
    {
        if (_pendingBefore.Count > 0)
        {
            var text = string.Concat(_pendingBefore);
            _pendingBefore.Clear();
            var run = new W.Run(new W.Text(text) { Space = SpaceProcessingModeValues.Preserve });
            var first = paragraph.ChildElements.FirstOrDefault(e => e is not W.ParagraphProperties);
            if (first is null)
            {
                paragraph.Append(run);
            }
            else
            {
                paragraph.InsertBefore(run, first);
            }
        }

        _lastParagraph = paragraph;
        return paragraph;
    }

    /// <summary>Классы элемента, для которых в CSS есть правило: значения outputclass и имя
    /// элемента (HTML-публикация ставит его классом, так что «.keyword {…}» работает и тут).</summary>
    private ClassContext? ContextFor(DitaNode node)
    {
        // Правила для картинки (размер, рамка) — свойства самого рисунка (DocxStyleSheet.Images), а не абзаца вокруг: иначе рамка
        // .fig image { border } ложилась ещё и на абзац — линией во всю ширину страницы.
        if (node.Kind != NodeKind.Element || node.Name == "image")
        {
            return null;
        }

        var classes = new List<string>();
        var tokens = (node.GetAttribute("outputclass") ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Append(node.Name).ToList();
        tokens.RemoveAll(IsHighlightMark); // маркер из палитры Word ставится выделением на знаки, а не стилем (см. WithMarker)
        foreach (var token in tokens)
        {
            Sheet.RegisterSizeClass(token); // свой размер шрифта — класс создаётся на лету
        }

        foreach (var token in tokens)
        {
            if (Sheet.CustomClasses.Contains(token) && !classes.Contains(token))
            {
                classes.Add(token);
            }
        }

        var rules = Sheet.HasSelectorRules ? Sheet.MatchSelectorRules(node) : Array.Empty<DocxSelectorRule>();
        if (classes.Count == 0 && rules.Count == 0 || Sheet.PropsFor(classes, rules, Styling.DocxDefaults.FontSizePt) is null)
        {
            return null;
        }

        // Ключ читается в названии стиля Word: классы, затем селекторы сработавших правил.
        var key = string.Join(".", classes);
        if (rules.Count > 0)
        {
            key += (key.Length > 0 ? " · " : string.Empty) + string.Join(" · ", rules.Select(r => r.Selector.Text));
        }

        return new ClassContext(key, classes, rules, TableParts.Contains(node.Name));
    }

    private static bool IsHighlightMark(string token) =>
        DitaStudio.Core.Publishing.TextFormatting.ParseMarkToken(token) is { } hex && DocxPropsWriter.HighlightFor(hex[1..]) is not null;

    /// <summary>Пока область открыта, все абзацы получают производный стиль с классами узла.</summary>
    private IDisposable BlockScope(DitaNode node)
    {
        var context = ContextFor(node);
        var before = Sheet.HasSelectorRules ? Sheet.PseudoContent(node, "before") : null;
        var after = Sheet.HasSelectorRules ? Sheet.PseudoContent(node, "after") : null;
        if (before is not null)
        {
            _pendingBefore.Add(before);
        }

        void Finish()
        {
            if (before is not null)
            {
                _pendingBefore.Remove(before); // абзацев внутри не было — метка не переносится на чужой абзац
            }

            if (after is not null && _lastParagraph is not null)
            {
                _lastParagraph.Append(new W.Run(new W.Text(after) { Space = SpaceProcessingModeValues.Preserve }));
            }
        }

        if (context is null)
        {
            return new Scope(null, before is null && after is null ? null : Finish);
        }

        _blockContexts.Add(context);
        return new Scope(_blockContexts, before is null && after is null ? null : Finish);
    }

    private string ParagraphStyle(string baseStyle) =>
        _blockContexts.Count == 0 ? baseStyle : Derived(baseStyle, DocxStyleKind.Paragraph, _blockContexts);

    private string Derived(string? baseStyle, DocxStyleKind kind, IReadOnlyList<ClassContext> contexts)
    {
        var baseKey = baseStyle ?? string.Empty;
        var key = kind + "|" + baseKey + "|" + string.Join("|", contexts.Select(c => c.Key));
        if (_derivedStyles.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var baseSize = Sheet.FontSizeOf(string.IsNullOrEmpty(baseStyle) ? DocxStyleCatalog.Normal : baseStyle!);
        var props = new DocxStyleProps();
        foreach (var context in contexts)
        {
            if (Sheet.PropsFor(context.Classes, context.Rules, baseSize) is { } overlay)
            {
                props.Overlay(context.TextOnly ? overlay.TextOnly() : overlay);
            }
        }

        if (kind == DocxStyleKind.Character)
        {
            props = props.RunOnly();
        }

        if (props.IsEmpty)
        {
            _derivedStyles[key] = baseKey;
            return baseKey;
        }

        var seed = (baseKey.Length == 0 ? "Char" : baseKey) + "_" + string.Join("_", contexts.Select(c => c.Key));
        var id = SafeStyleId(seed);
        var unique = id;
        for (var n = 2; !_usedStyleIds.Add(unique) || DocxStyleCatalog.Get(unique) is not null; n++)
        {
            unique = id + n;
        }

        if (props.FirstLinePt is not null)
        {
            _firstLineStyles.Add(unique);
        }

        var baseName = DocxStyleCatalog.Get(baseKey)?.Name ?? (baseKey.Length == 0 ? "Текст" : baseKey);
        var name = baseName + " · " + string.Join(" · ", contexts.Select(c => c.Key));
        _mainPart.StyleDefinitionsPart?.Styles?.Append(
            DocxStyleWriter.Create(unique, name, kind, baseKey.Length == 0 ? null : baseKey, props));

        _derivedStyles[key] = unique;
        return unique;
    }

    private static string SafeStyleId(string seed)
    {
        var chars = seed.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        var id = new string(chars);
        return id.Length > 60 ? id[..60] : id;
    }

    /// <summary>
    /// Глобальная красная строка из «Оформления DOCX» для обычного абзаца. Прямое свойство абзаца
    /// перекрывает стиль, поэтому не ставится, когда отступ уже задан классом first-line-* или CSS
    /// (там его даёт стиль Word). Заголовки и подписи не затрагиваются — сюда попадают только p.
    /// </summary>
    private W.Paragraph ApplyDefaultFirstLine(W.Paragraph paragraph, DitaNode node)
    {
        if (_options.DefaultFirstLineIndentPt is not { } indent || indent <= 0 || ParagraphFormatting.FirstLineOf(node) is not null)
        {
            return paragraph;
        }

        var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        if (styleId is not null &&
            (_firstLineStyles.Contains(styleId) ||
             (Sheet.Styles.TryGetValue(styleId, out var props) && props.FirstLinePt is not null)))
        {
            return paragraph;
        }

        var properties = paragraph.ParagraphProperties ??= new W.ParagraphProperties();
        properties.Indentation = new W.Indentation { FirstLine = DocxPropsWriter.Twips(indent).ToString() };
        return paragraph;
    }

    /// <summary>Абзац заданного стиля (с учётом открытых областей классов).</summary>
    private W.Paragraph Para(string styleId, IEnumerable<OpenXmlElement> runs)
    {
        var effective = ParagraphStyle(styleId);
        var paragraph = new W.Paragraph();
        if (effective != DocxStyleCatalog.Normal)
        {
            paragraph.Append(new W.ParagraphProperties(new W.ParagraphStyleId { Val = effective }));
        }

        paragraph.Append(runs);
        if (styleId != DocxStyleCatalog.CodeBlock)
        {
            TrimEdges(paragraph);
        }

        return Track(paragraph);
    }

    /// <summary>
    /// Пробелы и переносы строк из исходного XML схлопываются в один пробел — как в HTML. Неразрывный пробел (U+00A0) не трогаем:
    /// он для того и ставится, чтобы слова не разрывались при переносе (Ctrl+Shift+Пробел в «Авторе», &amp;nbsp; в Word).
    /// </summary>
    private static string CollapseSpaces(string text) => WhitespaceRun.Replace(text, " ");

    private static readonly System.Text.RegularExpressions.Regex WhitespaceRun =
        new(@"[^\S\u00A0]+", System.Text.RegularExpressions.RegexOptions.Compiled);

    // Пробелы по краям абзаца (отступы исходного XML): только переносимые — неразрывный пробел остаётся значимым.
    private static readonly char[] EdgeWhitespace = { ' ', '\t', '\r', '\n', '\f', '\v' };

    /// <summary>Пробел в начале и в конце абзаца (отступы исходного XML вокруг текста) не нужен.</summary>
    private static void TrimEdges(W.Paragraph paragraph)
    {
        var texts = paragraph.Descendants<W.Text>().ToList();
        var first = texts.FirstOrDefault(t => t.Text.Length > 0);
        if (first is not null)
        {
            first.Text = first.Text.TrimStart(EdgeWhitespace);
        }

        var last = texts.LastOrDefault(t => t.Text.Length > 0);
        if (last is not null)
        {
            last.Text = last.Text.TrimEnd(EdgeWhitespace);
        }
    }

    private W.Paragraph Para(string styleId, string text) =>
        Para(styleId, new OpenXmlElement[] { new W.Run(new W.Text(text) { Space = SpaceProcessingModeValues.Preserve }) });

    /// <summary>Инлайн-элемент с классом: его знаки получают производный символьный стиль.
    /// Самый вложенный элемент назначает стиль первым (со всеми классами предков), внешние
    /// элементы оформляют только оставшийся собственный текст — так вложенный класс важнее.</summary>
    private IEnumerable<OpenXmlElement> WithInlineClasses(DitaNode node, Func<IEnumerable<OpenXmlElement>> render)
    {
        var context = ContextFor(node);
        var before = Sheet.HasSelectorRules ? Sheet.PseudoContent(node, "before") : null;
        var after = Sheet.HasSelectorRules ? Sheet.PseudoContent(node, "after") : null;
        if (context is null)
        {
            return before is null && after is null ? render() : WithPseudo(render(), before, after);
        }

        _inlineContexts.Add(context);
        List<OpenXmlElement> produced;
        List<ClassContext> active;
        try
        {
            produced = render().ToList();
            active = _inlineContexts.ToList();
        }
        finally
        {
            _inlineContexts.RemoveAt(_inlineContexts.Count - 1);
        }

        foreach (var run in produced.SelectMany(e => e is W.Run r ? new[] { r } : e.Descendants<W.Run>()))
        {
            if (!_classStyledRuns.Add(run))
            {
                continue;
            }

            var baseStyle = run.RunProperties?.RunStyle?.Val?.Value;
            var derived = Derived(baseStyle, DocxStyleKind.Character, active);
            if (derived.Length > 0 && derived != baseStyle)
            {
                SetRunStyle(run, derived);
            }
        }

        return before is null && after is null ? produced : WithPseudo(produced, before, after);
    }

    private static List<OpenXmlElement> WithPseudo(IEnumerable<OpenXmlElement> runs, string? before, string? after)
    {
        var result = new List<OpenXmlElement>();
        if (before is not null)
        {
            result.Add(new W.Run(new W.Text(before) { Space = SpaceProcessingModeValues.Preserve }));
        }

        result.AddRange(runs);
        if (after is not null)
        {
            result.Add(new W.Run(new W.Text(after) { Space = SpaceProcessingModeValues.Preserve }));
        }

        return result;
    }

    private static void SetRunStyle(W.Run run, string styleId)
    {
        var properties = run.RunProperties ??= new W.RunProperties();
        properties.RunStyle = new W.RunStyle { Val = styleId };
    }

    private static readonly DocxBorder NoBorder = new("none", 0, "auto");

    /// <summary>Свойства таблицы: ширина, рамки и поля ячеек из CSS (table, th, td).</summary>
    /// <summary>Вид той таблицы, которая сейчас отрисовывается (общий вид документа и правила CSS для её класса и селекторов).</summary>
    private DocxTableLook TableLook => _tableLook ?? Sheet.Table;

    private DocxTableLook? _tableLook;

    // Стиль таблицы из шаблона для таблицы, которая сейчас отрисовывается; null — свои рамки и заливка.
    private string? _tableStyle;

    private W.TableProperties TableProperties()
    {
        var look = TableLook;
        if (_tableStyle is { } styleId)
        {
            return StyledTableProperties(styleId, look);
        }

        var properties = new W.TableProperties(
            look.WidthPt is { } widthPt
                ? new W.TableWidth { Width = DocxPropsWriter.Twips(widthPt).ToString(), Type = W.TableWidthUnitValues.Dxa }
                : new W.TableWidth { Width = ((int)Math.Round((look.WidthPercent ?? 100) * 50)).ToString(), Type = W.TableWidthUnitValues.Pct },
            // У таблицы с отключёнными линиями всё задано в ячейках (tcBorders): на уровне таблицы границ нет.
            new W.TableBorders(
                DocxPropsWriter.Border(new W.TopBorder(), _cellBorders is null ? look.OuterTop : NoBorder),
                DocxPropsWriter.Border(new W.LeftBorder(), _cellBorders is null ? look.OuterLeft : NoBorder),
                DocxPropsWriter.Border(new W.BottomBorder(), _cellBorders is null ? look.OuterBottom : NoBorder),
                DocxPropsWriter.Border(new W.RightBorder(), _cellBorders is null ? look.OuterRight : NoBorder),
                DocxPropsWriter.Border(new W.InsideHorizontalBorder(), _cellBorders is null ? look.Inner : NoBorder),
                DocxPropsWriter.Border(new W.InsideVerticalBorder(), _cellBorders is null ? look.Inner : NoBorder)));

        if ((look.CellPaddingPt ?? _options.TableCellPaddingPt) is { } padding)
        {
            properties.Append(CellMargins(padding));
        }

        return properties;
    }

    /// <summary>
    /// Таблица со стилем из шаблона: рамки, заливку и поля даёт стиль; от CSS — только то, что в нём задано явно. Флаги tblLook включают условное
    /// оформление первой строки и чередование строк, как у таблицы, вставленной в Word.
    /// </summary>
    private W.TableProperties StyledTableProperties(string styleId, DocxTableLook look)
    {
        var properties = new W.TableProperties
        {
            TableStyle = new W.TableStyle { Val = styleId },
            TableWidth = look.WidthPt is { } widthPt
                ? new W.TableWidth { Width = DocxPropsWriter.Twips(widthPt).ToString(), Type = W.TableWidthUnitValues.Dxa }
                : new W.TableWidth { Width = ((int)Math.Round((look.WidthPercent ?? 100) * 50)).ToString(), Type = W.TableWidthUnitValues.Pct }
        };

        if (look.ExplicitBorders && _cellBorders is null)
        {
            properties.TableBorders = new W.TableBorders(
                DocxPropsWriter.Border(new W.TopBorder(), look.OuterTop),
                DocxPropsWriter.Border(new W.LeftBorder(), look.OuterLeft),
                DocxPropsWriter.Border(new W.BottomBorder(), look.OuterBottom),
                DocxPropsWriter.Border(new W.RightBorder(), look.OuterRight),
                DocxPropsWriter.Border(new W.InsideHorizontalBorder(), look.Inner),
                DocxPropsWriter.Border(new W.InsideVerticalBorder(), look.Inner));
        }

        properties.TableLook = new W.TableLook
        {
            // Битовая маска схемы 2007 (атрибуты firstRow… — только с Word 2010): 0x0020 — первая строка, 0x0400 — без чередования столбцов.
            Val = "0420"
        };
        if ((look.CellPaddingPt ?? _options.TableCellPaddingPt) is { } padding)
        {
            // tblCellMar идёт до tblLook — иначе OpenXmlValidator отвергает порядок дочерних tblPr.
            properties.InsertBefore(CellMargins(padding), properties.TableLook);
        }
        return properties;
    }

    private static W.TableCellMarginDefault CellMargins(double padding)
    {
        var twips = DocxPropsWriter.Twips(padding).ToString();
        return new W.TableCellMarginDefault(
            new W.TopMargin { Width = twips, Type = W.TableWidthUnitValues.Dxa },
            new W.TableCellLeftMargin { Width = (short)DocxPropsWriter.Twips(padding), Type = W.TableWidthValues.Dxa },
            new W.BottomMargin { Width = twips, Type = W.TableWidthUnitValues.Dxa },
            new W.TableCellRightMargin { Width = (short)DocxPropsWriter.Twips(padding), Type = W.TableWidthValues.Dxa });
    }

    /// <summary>Ячейка простой таблицы (simpletable, properties, choicetable) из готовых знаков — один абзац.</summary>
    private W.TableCell Cell(IEnumerable<OpenXmlElement> runs, bool isHeader, int column = -1) =>
        Cell(new OpenXmlCompositeElement[] { Para(isHeader ? DocxStyleCatalog.TableHeading : DocxStyleCatalog.TableText, runs) }, isHeader, column);

    /// <summary>Ячейка простой таблицы из блоков (<see cref="CellBlocks"/>): абзацы, списки, примечания — каждый отдельно.</summary>
    private W.TableCell Cell(IReadOnlyList<OpenXmlCompositeElement> blocks, bool isHeader, int column = -1)
    {
        var properties = new W.TableCellProperties();
        if (CellWidth(column, 1) is { } width)
        {
            properties.Append(width);
        }

        if (CellShading(isHeader) is { } shading)
        {
            properties.Append(shading);
        }

        var cell = new W.TableCell();
        if (properties.HasChildren)
        {
            cell.Append(properties);
        }

        cell.Append(blocks);
        return cell;
    }

    /// <summary>Копии знаков для гиперссылки: знакам без своего стиля — стиль «Hyperlink».</summary>
    private static OpenXmlElement[] LinkRuns(IEnumerable<OpenXmlElement> runs)
    {
        var copies = runs.Select(r => r.CloneNode(true)).ToArray();
        foreach (var run in copies.SelectMany(e => e is W.Run r ? new[] { r } : e.Descendants<W.Run>()))
        {
            if (run.RunProperties?.RunStyle is null)
            {
                SetRunStyle(run, DocxStyleCatalog.Hyperlink);
            }
        }

        return copies;
    }

    private static W.Run HyperlinkRun(string text) =>
        new(new W.RunProperties(new W.RunStyle { Val = DocxStyleCatalog.Hyperlink }), new W.Text(text));

    /// <summary>Заливка ячейки: шапка или тело таблицы; null — без заливки.</summary>
    private W.Shading? CellShading(bool isHeader)
    {
        // У таблицы со стилем из шаблона заливку даёт стиль; своя — только заданная в CSS.
        if (_tableStyle is not null && !(isHeader ? TableLook.ExplicitHeaderFill : TableLook.ExplicitBodyFill))
        {
            return null;
        }

        var fill = isHeader ? TableLook.HeaderFill : TableLook.BodyFill;
        return string.IsNullOrEmpty(fill) ? null : DocxPropsWriter.Shading(fill);
    }
}
