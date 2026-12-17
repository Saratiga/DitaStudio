using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Publishing;

/// <summary>
/// Правила представления текста при публикации: что считается «основным текстом», который по
/// умолчанию выравнивается по ширине, а что — заголовком, кодом, таблицей или иным блоком,
/// который по ширине не растягивается. Правила не зависят от CSS: ими руководствуется и
/// HTML/DOCX-экспорт (базовый CSS, стили Word), и режим «Автор» (см. задачу Task 6).
/// </summary>
public static class TextPresentationRules
{
    /// <summary>Элементы, которые никогда не выравниваются по ширине: заголовки, подписи,
    /// код/листинги, таблицы и их части, метаданные и служебные блоки.</summary>
    private static readonly HashSet<string> Exclusions = new(StringComparer.Ordinal)
    {
        "title", "navtitle", "searchtitle", "shorttitle", "fig",
        "pre", "codeblock", "screen", "msgblock", "lines",
        "table", "simpletable", "properties", "choicetable",
        "entry", "stentry", "row", "thead", "tbody", "tgroup", "tfoot", "colspec",
        "topicmeta", "prolog", "draft-comment", "indexterm", "related-links"
    };

    /// <summary>Элементы основного текста: абзацы, пункты списков, определения, примечания,
    /// цитаты, разделы и прямые текстовые сегменты. Выравниваются по ширине по умолчанию.</summary>
    private static readonly HashSet<string> BodyText = new(StringComparer.Ordinal)
    {
        "p", "shortdesc", "li", "sli", "choice", "cmd", "dd", "dt", "glossdef", "fn",
        "stepresult", "info", "stepxmp", "note", "lq", "section", "div"
    };

    /// <summary>Является ли узел основным текстом: сам узел и все его предки не входят в
    /// исключения, а сам узел — перечисленный элемент основного текста или блочный элемент
    /// каталога с собственным текстом.</summary>
    public static bool IsBodyText(DitaNode node)
    {
        for (var cur = node; cur is not null; cur = cur.Parent)
        {
            if (cur.Kind == NodeKind.Element && Exclusions.Contains(cur.Name))
            {
                return false;
            }
        }

        if (node.Kind != NodeKind.Element)
        {
            return false;
        }

        if (BodyText.Contains(node.Name))
        {
            return true;
        }

        var def = DitaCatalog.Default.Get(node.Name);
        if (def?.IsInline == true)
        {
            return false;
        }

        // Блочный элемент без явного исключения — основной текст.
        if (def?.Display is DisplayKind.Block or DisplayKind.Preformatted)
        {
            return true;
        }

        // Контейнер или неизвестный элемент: основной текст только если есть прямой текст
        // (иначе это обёртка без собственного содержимого, которую растягивать не нужно).
        return node.Children.Any(c => c.Kind == NodeKind.Text && !string.IsNullOrWhiteSpace(c.Value));
    }

    /// <summary>Выравнивается ли узел по ширине. Явный класс выравнивания (<c>align-…</c>)
    /// сильнее правила: возвращает true только для <c>align-justify</c>, иначе результат
    /// <see cref="IsBodyText"/>.</summary>
    public static bool ShouldJustify(DitaNode node, string? explicitAlignment)
    {
        if (explicitAlignment is not null)
        {
            return explicitAlignment == "align-justify";
        }

        return IsBodyText(node);
    }
}
