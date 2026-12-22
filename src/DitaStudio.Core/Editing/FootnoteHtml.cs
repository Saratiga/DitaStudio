using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;

namespace DitaStudio.Core.Editing;

/// <summary>Итог разбора сносок Word из HTML-буфера: блоки DITA, сообщение об ошибке и признак, что сноски были.</summary>
public sealed record FootnoteConversion(IReadOnlyList<DitaNode> Blocks, string? Error, bool HadFootnotes);

/// <summary>
/// Разбор сносок Word из HTML-буфера обмена. Распознаётся только явная пара «ссылка <c>a[href="#_ftnN"]</c> —
/// определение <c>div[mso-element:footnote][id=ftnN]</c>», связанная по совпадающему якорю, а не по порядку номеров.
/// Содержимое определения переносится во фразовый <c>fn</c> на месте ссылки; обратная ссылка <c>_ftnref…</c> внутри
/// определения удаляется, номер Word отбрасывается. Обычные ссылки, закладки и якоря не трогаются. Распознанная ссылка
/// без определения или определение без ссылки — ошибка, а не молчаливое превращение в текст или гиперссылку.
/// </summary>
public static class FootnoteHtml
{
    private const char MarkerStart = '\uE000';
    private const char MarkerEnd = '\uE001';

    private static readonly Regex ReferenceHref = new(@"^#_ftn(.+)$", RegexOptions.Compiled);
    private static readonly Regex BacklinkHref = new(@"^#_ftnref", RegexOptions.Compiled);
    private static readonly Regex Marker = new("\uE000(\\d+)\uE001", RegexOptions.Compiled);

    /// <summary>Фразовые обёртки, которыми оформляется только сам маркер сноски; пустую обёртку после подстановки fn снимаем.</summary>
    private static readonly HashSet<string> InlineWrappers = new(StringComparer.Ordinal)
    {
        "b", "i", "u", "sup", "sub", "line-through", "ph"
    };

    /// <summary>
    /// Блоки DITA из HTML Word со сносками. <paramref name="imageResolver"/> и <paramref name="options"/> передаются
    /// <see cref="HtmlToDita.Convert"/> для основного текста и для содержимого каждого определения.
    /// </summary>
    public static FootnoteConversion Convert(string html,
        Func<string, string?>? imageResolver = null, HtmlToDitaOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return new FootnoteConversion(Array.Empty<DitaNode>(), null, false);
        }

        var (fragmentStart, fragmentEnd) = FragmentBounds(html);
        var fragment = html[fragmentStart..fragmentEnd];

        // Один проход по тегам с границами, затем пары «ссылка — определение» по якорю.
        var elements = MatchElements(Tokenize(fragment));

        var references = new List<(string Anchor, int Open, int Close)>();
        var backlinks = new List<(int Open, int Close)>();
        var divs = new List<Div>();

        foreach (var element in elements)
        {
            if (element.Name == "a")
            {
                var href = Attribute(element.Attributes, "href");
                if (href is null)
                {
                    continue;
                }

                if (BacklinkHref.IsMatch(href))
                {
                    backlinks.Add((element.Open, element.Close));
                }
                else if (ReferenceHref.Match(href) is { Success: true } reference)
                {
                    references.Add((reference.Groups[1].Value, element.Open, element.Close));
                }
            }
            else if (element.Name == "div")
            {
                var style = Attribute(element.Attributes, "style") ?? string.Empty;
                var id = Attribute(element.Attributes, "id");
                var anchor = id is not null && id.StartsWith("ftn", StringComparison.Ordinal)
                    ? id["ftn".Length..]
                    : null;
                divs.Add(new Div(id, anchor, IsFootnoteStyle(style), element.Open, element.OpenEnd, element.CloseOpen, element.Close));
            }
        }

        var anchors = references.Select(r => r.Anchor).ToHashSet(StringComparer.Ordinal);

        // Определение — div с mso-element:footnote либо div с id="ftnN", на который ссылается #_ftnN.
        var definitions = new Dictionary<string, Definition>(StringComparer.Ordinal);
        foreach (var div in divs)
        {
            var recognized = div.IsFootnote || (div.Anchor is not null && anchors.Contains(div.Anchor));
            if (!recognized)
            {
                continue;
            }

            if (div.Anchor is null)
            {
                return Error("Определение сноски без ссылки в тексте");
            }

            if (definitions.ContainsKey(div.Anchor))
            {
                return Error("Повторное определение сноски (" + div.Id + ")");
            }

            var inner = CleanInner(fragment, div, backlinks);
            if (inner is null)
            {
                return Error("Пересекающаяся или вложенная разметка сносок Word");
            }

            definitions[div.Anchor] = new Definition(div.Anchor, inner, div.IsFootnote, div.Open, div.Close);
        }

        foreach (var reference in references)
        {
            if (!definitions.ContainsKey(reference.Anchor))
            {
                return Error("Ссылка на сноску (#_ftn" + reference.Anchor + ") не имеет определения");
            }
        }

        foreach (var definition in definitions.Values)
        {
            if (definition.IsFootnote && !anchors.Contains(definition.Anchor))
            {
                return Error("Определение сноски (" + definition.Anchor + ") не имеет ссылки в тексте");
            }
        }

        // Каждая ссылка заменяется уникальным текстовым маркером, определения изымаются из потока.
        var edits = new List<(int Start, int End, string Replacement)>(references.Count + definitions.Count);
        for (var i = 0; i < references.Count; i++)
        {
            edits.Add((references[i].Open, references[i].Close, MarkerText(i)));
        }

        foreach (var definition in definitions.Values)
        {
            edits.Add((definition.Open, definition.Close, string.Empty));
        }

        edits.Sort((left, right) => left.Start.CompareTo(right.Start));
        if (Overlaps(edits.Select(e => (e.Start, e.End)).ToList()))
        {
            return Error("Пересекающаяся или вложенная разметка сносок Word");
        }

        var modified = html[..fragmentStart] + ApplyEdits(fragment, edits) + html[fragmentEnd..];

        var blocks = HtmlToDita.Convert(modified, imageResolver, options);

        // Содержимое каждого определения переводится в DITA один раз; на каждую ссылку — собственная копия fn.
        var content = new List<IReadOnlyList<DitaNode>>(references.Count);
        var cache = new Dictionary<string, IReadOnlyList<DitaNode>>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            if (!cache.TryGetValue(reference.Anchor, out var children))
            {
                children = FootnoteChildren(definitions[reference.Anchor].InnerHtml, imageResolver, options);
                cache[reference.Anchor] = children;
            }

            content.Add(children);
        }

        foreach (var block in blocks)
        {
            ReplaceMarkers(block, index => BuildFootnote(content[index]));
            LiftLoneFootnotes(block);
        }

        var errors = Validate(blocks);
        if (errors.Count > 0)
        {
            return new FootnoteConversion(Array.Empty<DitaNode>(), errors[0].Message, true);
        }

        return new FootnoteConversion(blocks, null, references.Count > 0 || definitions.Count > 0);
    }

    private static FootnoteConversion Error(string message) =>
        new(Array.Empty<DitaNode>(), message, true);

    /// <summary>Диапазон содержимого между <c>StartFragment</c> и <c>EndFragment</c> (как у HtmlToDita).</summary>
    private static (int Start, int End) FragmentBounds(string html)
    {
        var start = html.IndexOf("<!--StartFragment-->", StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            start += "<!--StartFragment-->".Length;
        }
        else
        {
            var body = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            start = body >= 0 && html.IndexOf('>', body) is var gt and > 0 ? gt + 1 : 0;
        }

        var end = html.IndexOf("<!--EndFragment-->", start, StringComparison.OrdinalIgnoreCase);
        return end < 0 ? (start, html.Length) : (start, end);
    }

    private static string MarkerText(int index) => $"{MarkerStart}{index.ToString(CultureInfo.InvariantCulture)}{MarkerEnd}";

    /// <summary>Содержимое определения в DITA: единственный <c>p</c> раскрывается в детей без лишнего абзаца.</summary>
    private static IReadOnlyList<DitaNode> FootnoteChildren(string innerHtml,
        Func<string, string?>? imageResolver, HtmlToDitaOptions? options)
    {
        var blocks = HtmlToDita.Convert(innerHtml, imageResolver, options);
        if (blocks.Count == 1 && blocks[0].Name == "p")
        {
            var paragraph = blocks[0];
            var children = paragraph.Children.ToList();
            foreach (var child in children)
            {
                paragraph.Remove(child);
            }

            return children;
        }

        return blocks;
    }

    private static DitaNode BuildFootnote(IReadOnlyList<DitaNode> children)
    {
        var fn = DitaNode.Element("fn");
        foreach (var child in children)
        {
            fn.Add(child.CloneDeep());
        }

        return fn;
    }

    /// <summary>Маркеры — текстовые узлы (возможно, слитые с соседним текстом); подставляем fn на их место.</summary>
    private static void ReplaceMarkers(DitaNode node, Func<int, DitaNode> footnote)
    {
        if (node.Kind == NodeKind.Text)
        {
            var value = node.Value;
            if (value.IndexOf(MarkerStart) < 0 || node.Parent is not { } parent)
            {
                return;
            }

            var index = parent.IndexOf(node);
            parent.Remove(node);

            var cursor = index;
            var position = 0;
            foreach (Match match in Marker.Matches(value))
            {
                if (match.Index > position)
                {
                    parent.Insert(cursor++, DitaNode.Text(value[position..match.Index]));
                }

                parent.Insert(cursor++, footnote(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)));
                position = match.Index + match.Length;
            }

            if (position < value.Length)
            {
                parent.Insert(cursor, DitaNode.Text(value[position..]));
            }

            return;
        }

        foreach (var child in node.Children.ToList())
        {
            ReplaceMarkers(child, footnote);
        }
    }

    /// <summary>Пустая фразовая обёртка, оставшаяся вокруг единственного fn, снимается; fn встаёт на её место.</summary>
    private static void LiftLoneFootnotes(DitaNode node)
    {
        foreach (var child in node.Children.ToList())
        {
            LiftLoneFootnotes(child);
        }

        if (InlineWrappers.Contains(node.Name) && node.Children.Count == 1 &&
            node.Children[0] is { Kind: NodeKind.Element, Name: "fn" } fn && node.Parent is { } parent)
        {
            var index = node.IndexInParent;
            node.Remove(fn);
            node.RemoveSelf();
            parent.Insert(index, fn);
        }
    }

    /// <summary>Блоки проверяются по модели DITA без правил стиля; ошибка модели возвращается в <see cref="FootnoteConversion.Error"/>.</summary>
    private static List<ValidationIssue> Validate(IReadOnlyList<DitaNode> blocks)
    {
        var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        foreach (var block in blocks)
        {
            body.Add(block);
        }

        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(issue => issue.Severity == IssueSeverity.Error).ToList();

        foreach (var block in blocks)
        {
            body.Remove(block);
        }

        return errors;
    }

    // ------------------------------------------------------------------ разбор HTML

    private readonly record struct Tag(int Start, int End, string Name, bool Closing, bool SelfClosing, string Attributes);

    private readonly record struct Matched(string Name, string Attributes, int Open, int OpenEnd, int CloseOpen, int Close);

    private readonly record struct Div(string? Id, string? Anchor, bool IsFootnote, int Open, int OpenEnd, int CloseOpen, int Close);

    private sealed record Definition(string Anchor, string InnerHtml, bool IsFootnote, int Open, int Close);

    private static List<Tag> Tokenize(string html)
    {
        var tags = new List<Tag>();
        var index = 0;
        while (index < html.Length)
        {
            var lt = html.IndexOf('<', index);
            if (lt < 0)
            {
                break;
            }

            if (html.AsSpan(lt).StartsWith("<!--"))
            {
                var commentEnd = html.IndexOf("-->", lt, StringComparison.Ordinal);
                index = commentEnd < 0 ? html.Length : commentEnd + 3;
                continue;
            }

            var gt = html.IndexOf('>', lt);
            if (gt < 0)
            {
                break;
            }

            var raw = html[(lt + 1)..gt];
            index = gt + 1;
            if (raw.Length == 0 || raw[0] is '!' or '?')
            {
                continue;
            }

            var closing = raw[0] == '/';
            if (closing)
            {
                raw = raw[1..];
            }

            var selfClosing = raw.EndsWith('/');
            if (selfClosing)
            {
                raw = raw[..^1];
            }

            var space = raw.IndexOfAny([' ', '\t', '\r', '\n']);
            var name = (space < 0 ? raw : raw[..space]).Trim().ToLowerInvariant();
            if (name.Length == 0)
            {
                continue;
            }

            var attributes = space < 0 ? string.Empty : raw[space..];
            tags.Add(new Tag(lt, gt + 1, name, closing, selfClosing, attributes));
        }

        return tags;
    }

    /// <summary>Сопоставляет открывающие и закрывающие теги, возвращая границы элементов (в порядке закрытия).</summary>
    private static List<Matched> MatchElements(List<Tag> tags)
    {
        var result = new List<Matched>();
        var stack = new Stack<Tag>();
        foreach (var tag in tags)
        {
            if (tag.SelfClosing)
            {
                if (tag.Name is "a" or "div")
                {
                    result.Add(new Matched(tag.Name, tag.Attributes, tag.Start, tag.End, tag.End, tag.End));
                }

                continue;
            }

            if (!tag.Closing)
            {
                stack.Push(tag);
                continue;
            }

            Tag? open = null;
            while (stack.Count > 0)
            {
                var top = stack.Pop();
                if (top.Name == tag.Name)
                {
                    open = top;
                    break;
                }
            }

            if (open is { Name: "a" or "div" } matched)
            {
                result.Add(new Matched(matched.Name, matched.Attributes, matched.Start, matched.End, tag.Start, tag.End));
            }
        }

        return result;
    }

    private static bool IsFootnoteStyle(string style)
    {
        var match = Regex.Match(style, @"mso-element\s*:\s*([A-Za-z-]+)");
        return match.Success && match.Groups[1].Value.Equals("footnote", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Attribute(string attributes, string name)
    {
        if (attributes.Length == 0)
        {
            return null;
        }

        var match = Regex.Match(attributes,
            @"(?:^|\s)" + Regex.Escape(name) + @"\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))",
            RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        return match.Groups[2].Success ? match.Groups[2].Value
            : match.Groups[3].Success ? match.Groups[3].Value
            : match.Groups[4].Value;
    }

    /// <summary>Внутренний HTML определения без обратных ссылок <c>_ftnref…</c>; null — ссылки пересекаются.</summary>
    private static string? CleanInner(string fragment, Div div, IReadOnlyList<(int Open, int Close)> backlinks)
    {
        var inner = fragment[div.OpenEnd..div.CloseOpen];
        var spans = new List<(int Start, int End)>();
        foreach (var (open, close) in backlinks)
        {
            if (open >= div.OpenEnd && close <= div.CloseOpen)
            {
                spans.Add((open - div.OpenEnd, close - div.OpenEnd));
            }
        }

        spans.Sort((left, right) => left.Start.CompareTo(right.Start));
        if (Overlaps(spans))
        {
            return null;
        }

        return RemoveSpans(inner, spans);
    }

    /// <summary>Отсортированные диапазоны не должны пересекаться или вкладываться — иначе разборка строки невозможна.</summary>
    private static bool Overlaps(IReadOnlyList<(int Start, int End)> spans)
    {
        var previousEnd = -1;
        foreach (var (start, end) in spans)
        {
            if (end < start || start < previousEnd)
            {
                return true;
            }

            previousEnd = end;
        }

        return false;
    }

    private static string RemoveSpans(string source, IReadOnlyList<(int Start, int End)> spans)
    {
        if (spans.Count == 0)
        {
            return source;
        }

        var builder = new StringBuilder(source.Length);
        var position = 0;
        foreach (var (start, end) in spans)
        {
            builder.Append(source, position, start - position);
            position = end;
        }

        builder.Append(source, position, source.Length - position);
        return builder.ToString();
    }

    private static string ApplyEdits(string source, IReadOnlyList<(int Start, int End, string Replacement)> edits)
    {
        var builder = new StringBuilder(source.Length);
        var position = 0;
        foreach (var (start, end, replacement) in edits)
        {
            builder.Append(source, position, start - position);
            builder.Append(replacement);
            position = end;
        }

        builder.Append(source, position, source.Length - position);
        return builder.ToString();
    }
}
