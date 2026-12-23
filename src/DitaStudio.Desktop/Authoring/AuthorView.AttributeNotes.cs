using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Authoring;

// Серые пометки у блоков: атрибуты (продукт, @class, любые другие) и метка размещения на странице.
public sealed partial class AuthorView
{
    /// <summary>
    /// Блок «на отдельном листе» (outputclass place-…): над ним — подпись с положением. В самом
    /// «Авторе» блок остаётся в тексте: лист есть только у печатного издания (PDF, DOCX).
    /// </summary>
    private static Control WithPlacementMark(string place, Control view)
    {
        var mark = new TextBlock
        {
            Text = Loc.T("Author_SeparateSheet") + PagePlacement.LabelOf(place)?.ToLowerInvariant(),
            FontSize = 11,
            Margin = new Thickness(4, 4, 0, 0),
            Tag = "placement-mark"
        };
        Themed(mark, TextBlock.ForegroundProperty, "Accent");
        ToolTip.SetTip(mark, Loc.T("Author_InPDFAndDOCXTheBlock") +
                             Loc.T("Author_ToChangeContextMenuFormattingPosition"));
        return new StackPanel { Tag = ViewWrapperTag, Children = { mark, view } };
    }

    /// <summary>Показывать у блоков серые пометки условных атрибутов (<c>product</c>, <c>audience</c>…) и <c>outputclass</c>.</summary>
    public static bool AttributeNotesEnabled { get; set; } = true;

    private static readonly string[] ConditionAttributes = { "product", "audience", "platform", "props", "otherprops", "deliveryTarget" };

    // Классы, которые «Автор» показывает иначе (оформление текста, положение на листе, высота строки) — в пометку не попадают.
    private static readonly string[] HiddenClassPrefixes = { "align-", "size-", "color-", "mark-", "frame-", "row-height-", "place-", "page-break-" };

    // Служебные атрибуты: пространства имён и «технический» class каталога — пользователю не интересны.
    // id показывается первым (на него ссылаются перекрёстные ссылки и conref), outputclass — в конце как «class».
    private static readonly string[] ServiceAttributes = { "id", "class", "domains", "xtrf", "xtrc" };

    // Раскладка таблицы (CALS) и простой таблицы: ею управляют команды и рамка таблицы в «Авторе», в пометки она не попадает.
    private static readonly string[] TableLayoutAttributes =
    {
        "cols", "colname", "colnum", "colwidth", "colsep", "rowsep", "frame", "namest", "nameend", "spanname", "morerows",
        "align", "valign", "char", "charoff", "scale", "pgwide", "rowheader", "keycol", "relcolwidth", "orient", "tabstyle", "tocentry", "shortdesc"
    };

    private const int NoteValueLimit = 60;

    /// <summary>Часть пометки у блока: текст и статус правки, которой он окрашен (null — обычная серая пометка).
    /// У пометки со смешанными правками части красятся каждая своим цветом: удалённое — красным, вставленное — зелёным.</summary>
    public readonly record struct NotePart(string Text, string? Status);

    /// <summary>
    /// Части серой пометки у блока с атрибутами: описание правки, <c>id</c>, условные атрибуты, остальные атрибуты, классы оформления
    /// и помеченные слова внутри. Правки получают свой статус — по нему пометка красится по частям (см. <see cref="NotePart"/>).
    /// </summary>
    public static IReadOnlyList<NotePart> AttributeNoteParts(DitaNode node)
    {
        var parts = new List<NotePart>();
        var ownStatus = DitaStudio.Core.Editing.TrackChanges.IsTracked(node) ? node.GetAttribute("status") : null;
        void Add(string name, string value)
        {
            var tokens = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                return;
            }

            var text = ConditionAttributes.Contains(name) ? string.Join(", ", tokens) : string.Join(" ", tokens);
            parts.Add(new NotePart($"{name}: {(text.Length > NoteValueLimit ? text[..(NoteValueLimit - 1)] + "…" : text)}", null));
        }

        // Правка track changes — первой и по-человечески: «Изменено · Иванов · 17.11.2026 14:05», за ней комментарий рецензента.
        if (DitaStudio.Core.Editing.TrackChanges.Describe(node) is { } change)
        {
            parts.Add(new NotePart(change, ownStatus));
        }

        if (DitaStudio.Core.Editing.TrackChanges.CommentOf(node) is { } comment)
        {
            parts.Add(new NotePart(Loc.T("Track_Comment0", comment), ownStatus));
        }

        // id самого топика есть всегда и виден в имени файла и на вкладке — его пометкой не дублируем.
        if (node.GetAttribute("id") is { } id && DitaCatalog.Default.Get(node.Name)?.IsTopicType != true)
        {
            Add("id", id);
        }

        foreach (var name in ConditionAttributes)
        {
            if (node.GetAttribute(name) is { } value)
            {
                Add(name, value);
            }
        }

        var others = node.Attributes
            .Where(a => !ConditionAttributes.Contains(a.Name) && a.Name != "outputclass" && !ServiceAttributes.Contains(a.Name) &&
                        !(TrackAttributes.Contains(a.Name) && DitaStudio.Core.Editing.TrackChanges.IsTracked(node)) &&
                        !TableLayoutAttributes.Contains(a.Name) && !a.Name.StartsWith("xml:", StringComparison.Ordinal) &&
                        !a.Name.StartsWith("xmlns", StringComparison.Ordinal) && !a.Name.StartsWith("ditaarch:", StringComparison.Ordinal))
            .OrderBy(a => a.Name, StringComparer.Ordinal);
        foreach (var attribute in others)
        {
            Add(attribute.Name, attribute.Value);
        }

        var classes = (node.GetAttribute("outputclass") ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(token => !HiddenClassPrefixes.Any(prefix => token.StartsWith(prefix, StringComparison.Ordinal))).ToList();
        if (classes.Count > 0)
        {
            Add("class", string.Join(" ", classes));
        }

        // Слова внутри блока со своими условиями или правкой: «‹слово›: product: Альфа» — коротко, сами слова подчёркнуты в тексте.
        foreach (var inline in InlineMarked(node))
        {
            var words = string.Join(' ', inline.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (words.Length > InlineWordsLimit)
            {
                words = words[..(InlineWordsLimit - 1)] + "…";
            }

            var marks = new List<string>();
            var status = null as string;
            if (DitaStudio.Core.Editing.TrackChanges.StatusLabel(inline) is { } label)
            {
                status = inline.GetAttribute("status");
                marks.Add(label.ToLowerInvariant());
            }

            if (DitaStudio.Core.Editing.TrackChanges.CommentOf(inline) is { } wordComment)
            {
                marks.Add(Loc.T("Track_Comment0", wordComment));
            }

            foreach (var name in ConditionAttributes)
            {
                if (inline.GetAttribute(name) is { Length: > 0 } value)
                {
                    marks.Add($"{name}: {string.Join(", ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
                }
            }

            parts.Add(new NotePart($"‹{words}› {string.Join(", ", marks)}", status));
        }

        return parts;
    }

    /// <summary>
    /// Текст серой пометки у блока с атрибутами: «id: intro · product: Альфа, Бета · rev: 2 · class: warning-box». id и условные атрибуты — первыми,
    /// остальные по алфавиту, классы оформления (<c>outputclass</c>) — в конце. Не показываются служебные атрибуты, раскладка
    /// таблицы и классы, которые «Автор» рисует иначе. null — у элемента нечего показывать.
    /// </summary>
    public static string? AttributeNote(DitaNode node)
    {
        var parts = AttributeNoteParts(node);
        return parts.Count == 0 ? null : string.Join(" · ", parts.Select(part => part.Text));
    }

    // Структурные строки таблицы: у шапки simpletable (sthead/prophead/chhead) отдельной строки нет — только ячейки.
    private static readonly string[] TableRowElementNames = { "row", "strow", "property", "chrow" };

    /// <summary>
    /// Части пометки у ячейки таблицы: её собственные атрибуты, а у первой ячейки строки с собственным <c>product</c> —
    /// ещё и продукт строки с указанием, что он относится к строке («product: … · строка»). У остальных ячеек той же
    /// строки пометка строки не повторяется; у шапки simpletable её нет, потому что sthead/prophead/chhead — не строка.
    /// </summary>
    public static IReadOnlyList<NotePart> CellNoteParts(DitaNode cellNode)
    {
        var parts = AttributeNoteParts(cellNode).ToList();
        if (cellNode.Parent is not { } row || !TableRowElementNames.Contains(row.Name) ||
            row.GetAttribute("product") is not { Length: > 0 } product ||
            !ReferenceEquals(row.ElementChildren().FirstOrDefault(), cellNode))
        {
            return parts;
        }

        var text = string.Join(", ", product.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0)
        {
            return parts;
        }

        if (text.Length > NoteValueLimit)
        {
            text = text[..(NoteValueLimit - 1)] + "…";
        }

        parts.Add(new NotePart($"product: {text} · {Loc.T("Author_TableRow")}", null));
        return parts;
    }

    private static readonly string[] TrackAttributes = { "status", "tcauthor", "tcdate" };

    private const int InlineWordsLimit = 24;

    /// <summary>Фразовые элементы в собственном тексте блока (не во вложенных блоках) с условиями или пометкой правки.</summary>
    private static IEnumerable<DitaNode> InlineMarked(DitaNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Kind != NodeKind.Element || InlineContent.IsStructuralChild(child) || child.Name == "fn")
            {
                continue;
            }

            if (DitaStudio.Core.Editing.TrackChanges.IsTracked(child) || InlineStyles.HasConditions(child))
            {
                yield return child;
            }

            foreach (var nested in InlineMarked(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>
    /// Пересобирает только обёртки блока (метка размещения, серая пометка атрибутов) после того, как атрибуты узла изменились
    /// без перестройки блока (панель «Атрибуты»): блок и его редакторы остаются на месте, курсор не сбивается.
    /// </summary>
    public void RefreshMarks(DitaNode node)
    {
        // Пометка слов внутри блока — в пометке самого блока: у фразового элемента своего представления нет, поднимаемся к блоку.
        var target = node;
        while (DitaCatalog.Default.Get(target.Name) is { IsInline: true } && target.Parent is { } ancestor)
        {
            target = ancestor;
        }

        node = target;
        if (!_views.TryGetValue(node, out var outer) || outer.Parent is null)
        {
            // Ячейка таблицы своего представления в _views не имеет — перестраивается таблица вокруг, курсор остаётся в ячейке.
            if (node.Name is "entry" or "stentry" && _editors.TryGetValue(node, out var cellEditor))
            {
                var caret = cellEditor.CaretOffset;
                RebuildAround(node, node, caret);
            }

            return;
        }

        var note = AttributeNotesEnabled ? AttributeNoteParts(node) : new List<NotePart>();
        var place = PagePlacement.Of(node);
        if (ReferenceEquals(outer, ViewFor(node)) && note.Count == 0 && place is null)
        {
            return;
        }

        if (!Detach(outer))
        {
            return;
        }

        var core = outer;
        while (core is StackPanel { Tag: ViewWrapperTag } wrapper && wrapper.Children.Count > 0)
        {
            var inner = wrapper.Children[^1];
            wrapper.Children.Remove(inner);
            core = inner;
        }

        var view = core;
        if (place is not null)
        {
            view = WithPlacementMark(place, view);
        }

        if (note.Count > 0)
        {
            view = WithAttributeNote(note, view);
        }

        _viewNodes.Remove(outer);
        _views[node] = view;
        _viewNodes[view] = node;
        _replaceSlot!(view);
        _replaceSlot = null;
    }

    /// <summary>Цвет пометки: правка по <c>status</c> — new зелёная, changed оранжевая, deleted красная; остальные пометки серые.</summary>
    public static string NoteBrushKey(string? status) => status switch
    {
        "new" => "Success",
        "changed" => "Warning",
        "deleted" => "Danger",
        _ => "EditorTag"
    };

    /// <summary>
    /// Пометка у блока: части правок окрашены каждая своим статусом (удалённое красным, вставленное зелёным — как в Word),
    /// обычные атрибуты — серым.
    /// </summary>
    private static Control WithAttributeNote(IReadOnlyList<NotePart> parts, Control view)
    {
        var note = new TextBlock { FontSize = 10.5, Margin = new Thickness(4, 2, 0, 0), Tag = "attribute-note", TextWrapping = TextWrapping.Wrap };
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                var separator = new Run { Text = " · " };
                Themed(separator, Run.ForegroundProperty, NoteBrushKey(null));
                note.Inlines!.Add(separator);
            }

            var changed = parts[i].Status is "new" or "changed" or "deleted";
            var run = new Run { Text = parts[i].Text, FontWeight = changed ? FontWeight.SemiBold : FontWeight.Normal };
            Themed(run, Run.ForegroundProperty, NoteBrushKey(parts[i].Status));
            note.Inlines!.Add(run);
        }

        ToolTip.SetTip(note, Loc.T("Author_ElementAttributesInAConditionalBuild") +
                             Loc.T("Author_EditOnTheAttributesPanelTo"));
        return new StackPanel { Tag = ViewWrapperTag, Children = { note, view } };
    }
}
