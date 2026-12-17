using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Editing;

/// <summary>Режим преобразования HTML из буфера (Word): списки — обычными абзацами.</summary>
public sealed record HtmlToDitaOptions(bool FlattenLists = false);

/// <summary>
/// Разбор HTML из буфера обмена (Word, Writer, браузер) в блоки DITA. Поддерживается то, ради чего копируют из
/// текстового процессора: абзацы, маркированные и нумерованные списки с вложенностью, таблицы с объединёнными ячейками
/// (<c>colspan</c>/<c>rowspan</c> → <c>namest</c>/<c>nameend</c>/<c>morerows</c>), оформление текста (жирный, курсив,
/// подчёркнутый, над- и подстрочный), картинки. Неизвестная разметка (служебные теги Word <c>o:p</c>, <c>style</c>,
/// <c>meta</c>) пропускается, а текст из неё сохраняется.
/// </summary>
public static class HtmlToDita
{
    /// <summary>Похоже ли содержимое буфера на HTML для вставки блоков (а не просто текст с угловыми скобками).</summary>
    public static bool LooksLikeHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var sample = text.Length > 4000 ? text[..4000] : text;
        return sample.Contains("StartFragment", StringComparison.OrdinalIgnoreCase) ||
               sample.Contains("<p", StringComparison.OrdinalIgnoreCase) ||
               sample.Contains("<table", StringComparison.OrdinalIgnoreCase) ||
               sample.Contains("<ul", StringComparison.OrdinalIgnoreCase) ||
               sample.Contains("<ol", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Блоки DITA из HTML. <paramref name="imageResolver"/> получает адрес картинки из буфера (<c>data:</c> или файл) и
    /// возвращает путь для <c>href</c>; null — картинка не сохранилась, она пропускается.
    /// <paramref name="options"/> задаёт режим вставки (например, списки из Word — обычными абзацами).
    /// </summary>
    public static IReadOnlyList<DitaNode> Convert(string html,
        Func<string, string?>? imageResolver = null, HtmlToDitaOptions? options = null)
    {
        var blocks = new Parser(Fragment(html), imageResolver).Parse();
        return options?.FlattenLists == true ? FlattenLists(blocks) : blocks;
    }

    /// <summary>
    /// Разворачивает списки <c>ul</c>/<c>ol</c> в обычные абзацы: каждый пункт (включая вложенные списки и списки
    /// внутри ячеек таблиц) становится <c>p</c>, сохраняя inline-оформление и порядок чтения.
    /// </summary>
    private static IReadOnlyList<DitaNode> FlattenLists(IReadOnlyList<DitaNode> blocks) => FlattenChildren(blocks);

    /// <summary>Строит список детей, разворачивая каждый <c>ul</c>/<c>ol</c> в последовательность <c>p</c> и рекурсивно
    /// обрабатывая остальные контейнеры.</summary>
    private static List<DitaNode> FlattenChildren(IReadOnlyList<DitaNode> children)
    {
        var result = new List<DitaNode>();
        foreach (var child in children)
        {
            FlattenInto(child, result);
        }

        return result;
    }

    /// <summary>Узел в плоский результат: список — абзацами, контейнер — рекурсивно, текст — как есть.</summary>
    private static void FlattenInto(DitaNode node, List<DitaNode> output)
    {
        if (node.Kind != NodeKind.Element)
        {
            output.Add(node);
            return;
        }

        if (node.Name is "ul" or "ol")
        {
            FlattenList(node, output);
            return;
        }

        // Контейнер (p, entry, note, li вне списка, table, row, …): ul/ol среди детей заменяем на абзацы,
        // остальных детей обрабатываем рекурсивно, сохраняя порядок.
        var children = FlattenChildren(node.Children);
        foreach (var child in node.Children.ToList())
        {
            node.Remove(child);
        }

        foreach (var child in children)
        {
            node.Add(child);
        }

        output.Add(node);
    }

    /// <summary>Список: каждый пункт становится <c>p</c>, вложенные списки разворачиваются сразу после своего абзаца.</summary>
    private static void FlattenList(DitaNode list, List<DitaNode> output)
    {
        foreach (var item in list.ElementChildren())
        {
            if (item.Name is not ("li" or "sli" or "choice"))
            {
                continue;
            }

            var paragraph = DitaNode.Element("p");
            var pending = false;
            foreach (var child in item.Children.ToList())
            {
                if (child.Kind == NodeKind.Element && child.Name is "ul" or "ol")
                {
                    FlushParagraph(paragraph, output, ref pending);
                    FlattenList(child, output);
                    // Содержимое после вложенного списка — новый абзац: уже отданный paragraph
                    // нельзя доиспользовать, иначе он изменится постфактум и попадёт в результат дважды.
                    paragraph = DitaNode.Element("p");
                    continue;
                }

                paragraph.Add(child);
                pending = true;
            }

            FlushParagraph(paragraph, output, ref pending);
        }
    }

    /// <summary>Добавляет собранный абзац в результат, если в нём есть видимое содержимое.</summary>
    private static void FlushParagraph(DitaNode paragraph, List<DitaNode> output, ref bool pending)
    {
        if (!pending)
        {
            return;
        }

        pending = false;
        if (paragraph.ElementChildren().Any() ||
            paragraph.InnerText.Replace("\u00A0", string.Empty).Trim().Length > 0)
        {
            output.Add(paragraph);
        }
    }

    /// <summary>Кусок HTML для разбора: Word кладёт свою разметку между <c>&lt;!--StartFragment--&gt;</c> и <c>&lt;!--EndFragment--&gt;</c>.</summary>
    private static string Fragment(string html)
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
        return end < 0 ? html[start..] : html[start..end];
    }

    private enum Open
    {
        Block,
        List,
        Table,
        Cell
    }

    private sealed class Parser(string html, Func<string, string?>? imageResolver)
    {
        private readonly List<DitaNode> _root = new();
        private readonly Stack<(Open Kind, DitaNode Node)> _stack = new();
        private readonly Stack<DitaNode> _inline = new();
        private TableBuilder? _table;
        private DitaNode? _block;

        // Списки Word: абзацы со стилем mso-list. _msoLists — открытые списки по уровням (0 — внешний).
        private readonly List<DitaNode> _msoLists = new();
        private bool _msoPending;
        private int _msoLevel;
        private string? _msoMarker;
        private bool _skipMarker;
        private bool _linkPushed;

        public IReadOnlyList<DitaNode> Parse()
        {
            var index = 0;
            while (index < html.Length)
            {
                var lt = html.IndexOf('<', index);
                if (lt < 0)
                {
                    AddText(html[index..]);
                    break;
                }

                if (lt > index)
                {
                    AddText(html[index..lt]);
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
                if (closing)
                {
                    Close(name);
                }
                else
                {
                    OpenTag(name, attributes);
                    if (selfClosing)
                    {
                        Close(name);
                    }
                }
            }

            FlushBlock();
            return _root;
        }

        // ------------------------------------------------------------------ теги

        private static readonly HashSet<string> BlockTags = new(StringComparer.Ordinal)
        {
            "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "dd", "dt"
        };

        private static readonly HashSet<string> InlineTags = new(StringComparer.Ordinal)
        {
            "b", "strong", "i", "em", "cite", "u", "ins", "s", "strike", "del", "sup", "sub", "span", "font", "small", "big", "a"
        };

        private void OpenTag(string name, string attributes)
        {
            if (BlockTags.Contains(name))
            {
                StartBlock(name);
                // Word отдаёт список не тегом <ol>, а абзацами со стилем mso-list и скрытым маркером в span:
                // <p style='... mso-list:l0 level1 lfo1'><span style='mso-list:Ignore'>1.</span>Текст</p>.
                // Уровень берём из стиля, вид списка (нумерованный или маркированный) — из текста маркера.
                if (Regex.Match(attributes, @"mso-list:\s*l\d+\s+level(\d+)", RegexOptions.IgnoreCase) is { Success: true } mso)
                {
                    _msoPending = true;
                    _msoLevel = int.TryParse(mso.Groups[1].Value, out var level) ? Math.Max(0, level - 1) : 0;
                    _msoMarker = null;
                }
            }
            else if (InlineTags.Contains(name))
            {
                if (name == "span" && Regex.IsMatch(attributes, @"mso-list\s*:\s*Ignore", RegexOptions.IgnoreCase))
                {
                    _skipMarker = true; // маркер списка — не текст пункта
                    return;
                }

                PushInline(name, attributes);
            }
            else
            {
                switch (name)
                {
                    case "ul":
                    case "ol":
                        StartList(name);
                        break;
                    case "li":
                        StartItem();
                        break;
                    case "table":
                        StartTable();
                        break;
                    case "tr":
                        _table?.StartRow();
                        break;
                    case "td":
                    case "th":
                        StartCell(attributes, header: name == "th");
                        break;
                    case "br":
                        AddText(" ");
                        break;
                    case "img":
                        AddImage(attributes);
                        break;
                }
            }
        }

        private void Close(string name)
        {
            if (BlockTags.Contains(name) || name == "li")
            {
                FlushBlock();
            }
            else if (InlineTags.Contains(name))
            {
                if (name == "span" && _skipMarker)
                {
                    _skipMarker = false; // закрылся служебный span с маркером списка
                    return;
                }

                if (name == "a" && !_linkPushed)
                {
                    return; // <a> без href не создавал обёртку — снимать нечего
                }

                PopInline();
            }
            else if (name is "ul" or "ol")
            {
                FlushBlock();
                PopUntil(Open.List);
            }
            else if (name is "td" or "th")
            {
                FlushBlock();
                _table?.EndCell();
                PopUntil(Open.Cell);
            }
            else if (name == "table")
            {
                FlushBlock();
                if (_table is { } table && table.Build() is { } node)
                {
                    Attach(node, asTable: true);
                }

                _table = null;
                PopUntil(Open.Table);
            }
            else if (name == "tr")
            {
                _table?.StartRow();
            }
        }

        // ------------------------------------------------------------------ блоки

        private void StartBlock(string source)
        {
            FlushBlock();
            _block = DitaNode.Element("p");
            if (source.Length == 2 && source[0] == 'h' && source[1] is >= '1' and <= '6')
            {
                _block.SetAttribute("outputclass", "heading-" + source[1]);
            }

            Attach(_block);
            _stack.Push((Open.Block, _block));
        }

        private void StartList(string name)
        {
            FlushBlock();
            var list = DitaNode.Element(name);
            Attach(list);
            _stack.Push((Open.List, list));
        }

        private void StartItem()
        {
            FlushBlock();
            var item = DitaNode.Element("li");
            if (CurrentList() is { } list)
            {
                list.Add(item);
            }
            else
            {
                // <li> без списка (бывает в разметке Word) — пункт нового маркированного списка.
                var created = DitaNode.Element("ul");
                Attach(created);
                created.Add(item);
                _stack.Push((Open.List, created));
            }

            _block = item;
            _stack.Push((Open.Block, item));
        }

        private void StartTable()
        {
            FlushBlock();
            _table = new TableBuilder();
            _stack.Push((Open.Table, DitaNode.Element("table")));
        }

        private void StartCell(string attributes, bool header)
        {
            FlushBlock();
            _table?.StartCell(Number(attributes, "colspan"), Number(attributes, "rowspan"), header);
            _stack.Push((Open.Cell, DitaNode.Element("entry")));
        }

        /// <summary>Последний открытый список, внутри которого стоит текущий блок (для вложенных списков — ближайший).</summary>
        private DitaNode? CurrentList()
        {
            foreach (var (kind, node) in _stack)
            {
                if (kind == Open.List)
                {
                    return node;
                }

                if (kind is Open.Table or Open.Cell)
                {
                    return null;
                }
            }

            return null;
        }

        /// <summary>Куда положить блок: в ячейку таблицы, в последний пункт списка или в корень результата.</summary>
        private void Attach(DitaNode block, bool asTable = false)
        {
            if (_table is { } table && !asTable && table.InCell)
            {
                table.AddBlock(block);
                return;
            }

            if (!asTable && CurrentList() is { } list)
            {
                if (list.ElementChildren().LastOrDefault(n => n.Name == "li") is not { } last ||
                    !ReferenceEquals(list.ElementChildren().Last(), last))
                {
                    last = DitaNode.Element("li");
                    list.Add(last);
                }

                last.Add(block);
                return;
            }

            _root.Add(block);
        }

        private void FlushBlock()
        {
            if (_block is not { } block)
            {
                return;
            }

            _block = null;
            _inline.Clear();

            // Абзац со стилем mso-list — это пункт списка Word, а не обычный абзац: собираем список по уровням.
            if (_msoPending)
            {
                _msoPending = false;
                AppendMsoItem(block, _msoLevel, OrderedMarker(_msoMarker));
                _msoMarker = null;
                return;
            }

            var text = block.InnerText.Replace("\u00A0", string.Empty).Trim();
            if (block.ElementChildren().Any() || text.Length > 0)
            {
                _msoLists.Clear(); // настоящий блок закрывает список: следующий пункт начнёт новый
                return;
            }

            // Пустой абзац (только пробелы или <br>) не нужен — как при вставке из Word; список он не закрывает.
            _table?.RemoveBlock(block);
            _root.Remove(block); // у блоков верхнего уровня родителя-узла нет — из списка убираем явно
            block.RemoveSelf();
        }

        /// <summary>Нумерованный ли маркер Word: «1.», «a.», «iv.» — да; «•», «–», «o» — маркированный список.</summary>
        private static bool OrderedMarker(string? marker) =>
            marker is not null && Regex.IsMatch(marker.Trim(), @"^(\d+|[a-zA-Z]|[ivxlcdmIVXLCDM]+)[.)]$");

        /// <summary>
        /// Пункт списка Word на уровне <paramref name="level"/>: список нужного уровня создаётся (или берётся открытый),
        /// содержимое абзаца переезжает в <c>li</c>. Уровни сопоставляются как в Word: глубже — вложенный список предыдущего пункта.
        /// </summary>
        private void AppendMsoItem(DitaNode paragraph, int level, bool ordered)
        {
            _table?.RemoveBlock(paragraph);
            _root.Remove(paragraph);

            // Смена вида списка (номера → маркер) начинает новый список: в Word это разные списки.
            if (_msoLists.Count == 0 || (_msoLists[0].Name == "ol") != ordered)
            {
                _msoLists.Clear();
                var first = DitaNode.Element(ordered ? "ol" : "ul");
                Attach(first);
                _msoLists.Add(first);
            }

            while (_msoLists.Count <= level)
            {
                var parentItem = _msoLists[^1].ElementChildren().LastOrDefault(n => n.Name == "li") ?? _msoLists[^1].ElementChildren().LastOrDefault()!;
                var nested = parentItem?.ElementChildren().LastOrDefault(n => n.Name is "ul" or "ol");
                if (nested is null)
                {
                    nested = DitaNode.Element(ordered ? "ol" : "ul");
                    parentItem?.Add(nested);
                }

                if (nested.Parent is null)
                {
                    break;
                }

                _msoLists.Add(nested);
            }

            while (_msoLists.Count > level + 1)
            {
                _msoLists.RemoveAt(_msoLists.Count - 1);
            }

            var item = DitaNode.Element("li");
            foreach (var child in paragraph.Children.ToList())
            {
                item.Add(child);
            }

            paragraph.RemoveSelf();
            if (!item.ElementChildren().Any() && item.InnerText.Replace("\u00A0", string.Empty).Trim().Length == 0)
            {
                return; // пустой пункт не нужен
            }

            // Уровень мог не создаться (в разметке Word уровни идут с пропусками) — пункт встаёт в ближайший список.
            _msoLists[Math.Min(level, _msoLists.Count - 1)].Add(item);
        }

        private void PopUntil(Open kind)
        {
            while (_stack.Count > 0)
            {
                if (_stack.Pop().Kind == kind)
                {
                    return;
                }
            }
        }

        // ------------------------------------------------------------------ текст и оформление

        private void AddText(string text)
        {
            var decoded = WebUtility.HtmlDecode(text);
            if (decoded.Length == 0)
            {
                return;
            }

            if (_skipMarker)
            {
                _msoMarker += decoded; // текст маркера списка («1.», «•») — не содержимое пункта
                return;
            }

            if (_table is { InCell: false })
            {
                return;
            }

            // HTML схлопывает пробелы; неразрывный пробел (U+00A0) остаётся значимым.
            var builder = new StringBuilder(decoded.Length);
            var lastSpace = false;
            foreach (var ch in decoded)
            {
                if (ch is ' ' or '\t' or '\r' or '\n' or '\f')
                {
                    if (!lastSpace)
                    {
                        builder.Append(' ');
                        lastSpace = true;
                    }

                    continue;
                }

                builder.Append(ch);
                lastSpace = false;
            }

            var value = builder.ToString();
            if (value.Length == 0)
            {
                return;
            }

            if (_block is null)
            {
                if (_table is { InCell: false })
                {
                    return;
                }

                StartBlock("p");
            }

            if (_block is not { } block)
            {
                return;
            }

            var parent = _inline.Count > 0 ? _inline.Peek() : block;
            if (parent.Children.LastOrDefault() is { Kind: NodeKind.Text } last)
            {
                last.Value += value;
            }
            else
            {
                parent.Add(DitaNode.Text(value));
            }
        }

        private void PushInline(string name, string attributes)
        {
            // Ссылка <a href="…">: xref с href; абсолютный адрес — ещё scope="external" и format="html".
            // Без href обёртку не создаём — текст внутри обработается как обычный.
            if (name == "a")
            {
                var href = Attribute(attributes, "href");
                if (string.IsNullOrEmpty(href))
                {
                    _linkPushed = false; // обёртки нет — Close("a") не должен снимать чужой уровень
                    return;
                }

                if (_block is null)
                {
                    StartBlock("p");
                }

                var xref = DitaNode.Element("xref");
                xref.SetAttribute("href", href);
                if (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                    href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                {
                    xref.SetAttribute("scope", "external");
                    xref.SetAttribute("format", "html");
                }

                (_inline.Count > 0 ? _inline.Peek() : _block!).Add(xref);
                _inline.Push(xref);
                _spanDepth.Push(1);
                _linkPushed = true;
                return;
            }

            var wrappers = new List<string>();
            switch (name)
            {
                case "b" or "strong":
                    wrappers.Add("b");
                    break;
                case "i" or "em" or "cite":
                    wrappers.Add("i");
                    break;
                case "u" or "ins":
                    wrappers.Add("u");
                    break;
                case "s" or "strike" or "del":
                    wrappers.Add("line-through");
                    break;
                case "sup":
                    wrappers.Add("sup");
                    break;
                case "sub":
                    wrappers.Add("sub");
                    break;
                case "span" or "font" or "small" or "big":
                    wrappers.AddRange(StyledWrappers(Attribute(attributes, "style")));
                    break;
            }

            if (wrappers.Count == 0)
            {
                return; // <a> без ссылки и <span> без оформления — просто текст
            }

            if (_block is null)
            {
                StartBlock("p");
            }

            foreach (var wrapper in wrappers)
            {
                var node = DitaNode.Element(wrapper);
                (_inline.Count > 0 ? _inline.Peek() : _block!).Add(node);
                _inline.Push(node);
            }

            // Компенсация: PopInline вызывается один раз на закрывающий тег, поэтому лишние вложенные обёртки
            // складываются в одну запись — закрываем их все сразу в Close (см. _spanDepth).
            _spanDepth.Push(wrappers.Count);
        }

        private readonly Stack<int> _spanDepth = new();

        /// <summary>Оформление Word задаётся стилем: <c>font-weight:bold</c>, <c>font-style:italic</c>, <c>text-decoration:underline</c>.</summary>
        private static IEnumerable<string> StyledWrappers(string? style)
        {
            if (string.IsNullOrWhiteSpace(style))
            {
                yield break;
            }

            if (Regex.IsMatch(style, @"font-weight\s*:\s*(bold|bolder|[6-9]00)", RegexOptions.IgnoreCase))
            {
                yield return "b";
            }

            if (Regex.IsMatch(style, @"font-style\s*:\s*italic", RegexOptions.IgnoreCase))
            {
                yield return "i";
            }

            if (Regex.IsMatch(style, @"text-decoration[^;]*underline", RegexOptions.IgnoreCase))
            {
                yield return "u";
            }

            if (Regex.IsMatch(style, @"text-decoration[^;]*line-through", RegexOptions.IgnoreCase))
            {
                yield return "line-through";
            }

            if (Regex.IsMatch(style, @"vertical-align\s*:\s*super", RegexOptions.IgnoreCase))
            {
                yield return "sup";
            }

            if (Regex.IsMatch(style, @"vertical-align\s*:\s*sub", RegexOptions.IgnoreCase))
            {
                yield return "sub";
            }
        }

        private void PopInline()
        {
            var count = _spanDepth.Count > 0 ? _spanDepth.Pop() : 1;
            for (var i = 0; i < count && _inline.Count > 0; i++)
            {
                _inline.Pop();
            }
        }

        private void AddImage(string attributes)
        {
            var src = Attribute(attributes, "src");
            if (string.IsNullOrWhiteSpace(src) || imageResolver?.Invoke(src) is not { Length: > 0 } href)
            {
                return;
            }

            var image = DitaNode.Element("image");
            image.SetAttribute("href", href);
            if (Attribute(attributes, "alt") is { Length: > 0 } alt)
            {
                image.SetAttribute("alt", alt);
            }

            if (_block is null)
            {
                StartBlock("p");
            }

            (_inline.Count > 0 ? _inline.Peek() : _block!).Add(image);
        }

        // ------------------------------------------------------------------ атрибуты

        private static string? Attribute(string attributes, string name)
        {
            if (attributes.Length == 0)
            {
                return null;
            }

            // Word пишет числа без кавычек (colspan=2), а текст — в кавычках; понимаем оба вида.
            var match = Regex.Match(attributes, @"(?:^|\s)" + Regex.Escape(name) + @"\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))",
                RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return null;
            }

            var value = match.Groups[2].Success ? match.Groups[2].Value
                : match.Groups[3].Success ? match.Groups[3].Value
                : match.Groups[4].Value;
            return WebUtility.HtmlDecode(value);
        }

        private static int Number(string attributes, string name) =>
            int.TryParse(Attribute(attributes, name), out var value) && value > 0 ? value : 1;
    }

    /// <summary>
    /// Таблица из HTML: строки и ячейки с объединениями. В DITA (CALS) объединение по горизонтали — <c>namest</c>/<c>nameend</c>
    /// по именам столбцов <c>colspec</c>, по вертикали — <c>morerows</c>. Объединённая ячейка — одна запись в строке, а столбцы,
    /// которые она накрывает ниже, пропускаются: иначе на каждую строку появлялись «лишние» ячейки.
    /// </summary>
    private sealed class TableBuilder
    {
        private sealed record Cell(List<DitaNode> Blocks, int Width, int Height, bool Header);

        private readonly List<List<Cell>> _rows = new();
        private List<Cell>? _row;
        private List<DitaNode>? _blocks;
        private int _width = 1;
        private int _height = 1;
        private bool _header;

        /// <summary>Идёт текст внутрь ячейки (между &lt;td&gt; и &lt;/td&gt;).</summary>
        public bool InCell => _blocks is not null;

        public void StartRow()
        {
            EndRow();
            _row = new List<Cell>();
        }

        public void StartCell(int width, int height, bool header)
        {
            EndCell();
            _row ??= new List<Cell>();
            _blocks = new List<DitaNode>();
            _width = width;
            _height = height;
            _header = header;
        }

        public void EndCell()
        {
            if (_blocks is null)
            {
                return;
            }

            _row ??= new List<Cell>();
            _row.Add(new Cell(_blocks, _width, _height, _header));
            _blocks = null;
        }

        public void AddBlock(DitaNode block) => _blocks?.Add(block);

        public void RemoveBlock(DitaNode block) => _blocks?.Remove(block);

        private void EndRow()
        {
            EndCell();
            if (_row is { } row)
            {
                _rows.Add(row);
                _row = null;
            }
        }

        public DitaNode? Build()
        {
            EndRow();
            var rows = _rows.Where(row => row.Count > 0).ToList();
            if (rows.Count == 0)
            {
                return null;
            }

            // Раскладка с учётом объединений: (строка, столбец) → ячейка, которая здесь начинается, и занятость.
            var starts = new Dictionary<(int Row, int Column), Cell>();
            var taken = new HashSet<(int Row, int Column)>();
            var width = 0;
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                var column = 0;
                foreach (var cell in rows[rowIndex])
                {
                    while (taken.Contains((rowIndex, column)))
                    {
                        column++;
                    }

                    for (var down = 0; down < cell.Height; down++)
                    {
                        for (var right = 0; right < cell.Width; right++)
                        {
                            taken.Add((rowIndex + down, column + right));
                        }
                    }

                    starts[(rowIndex, column)] = cell;
                    column += cell.Width;
                    width = Math.Max(width, column);
                }
            }

            var table = DitaNode.Element("table");
            var tgroup = DitaNode.Element("tgroup");
            tgroup.SetAttribute("cols", width.ToString(CultureInfo.InvariantCulture));
            for (var index = 1; index <= width; index++)
            {
                var colspec = DitaNode.Element("colspec");
                colspec.SetAttribute("colname", "c" + index.ToString(CultureInfo.InvariantCulture));
                tgroup.Add(colspec);
            }

            var tbody = DitaNode.Element("tbody");
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                var row = DitaNode.Element("row");
                for (var column = 0; column < width; column++)
                {
                    if (!starts.TryGetValue((rowIndex, column), out var cell))
                    {
                        // Место занято объединением сверху — своей ячейки в строке нет.
                        if (!taken.Contains((rowIndex, column)))
                        {
                            row.Add(DitaNode.Element("entry"));
                        }

                        continue;
                    }

                    var entry = DitaNode.Element("entry");
                    if (cell.Header)
                    {
                        entry.SetAttribute("outputclass", "header");
                    }

                    if (cell.Width > 1)
                    {
                        entry.SetAttribute("namest", "c" + (column + 1).ToString(CultureInfo.InvariantCulture));
                        entry.SetAttribute("nameend", "c" + (column + cell.Width).ToString(CultureInfo.InvariantCulture));
                    }

                    if (cell.Height > 1)
                    {
                        entry.SetAttribute("morerows", (cell.Height - 1).ToString(CultureInfo.InvariantCulture));
                    }

                    foreach (var block in cell.Blocks)
                    {
                        entry.Add(block);
                    }

                    row.Add(entry);
                }

                tbody.Add(row);
            }

            tgroup.Add(tbody);
            table.Add(tgroup);
            return table;
        }
    }
}
