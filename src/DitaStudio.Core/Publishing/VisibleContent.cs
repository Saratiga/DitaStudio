using DitaStudio.Core.Model;

namespace DitaStudio.Core.Publishing;

/// <summary>
/// Видимость блочного узла в конвертации (HTML, DOCX) и предпросмотре: определяет, есть ли в
/// блоке что показать после условной фильтрации, и можно ли пропустить пустую строку, которую
/// иначе оставил бы пустой абзац, пункт списка или примечание. Источник DITA при этом не меняется —
/// пропуск касается только вывода.
/// </summary>
public static class VisibleContent
{
    /// <summary>Текстовые блоки, которые при отсутствии видимого содержимого дают пустую строку.</summary>
    private static readonly HashSet<string> TextBlocks = new(StringComparer.Ordinal)
    {
        "p", "shortdesc", "li", "sli", "choice", "cmd", "dd", "dt", "stepresult", "info", "stepxmp", "note", "lq", "glossdef"
    };

    /// <summary>
    /// Структурные и особые узлы, которые не удаляются целиком, даже если у них нет видимого
    /// текста: заголовки, таблицы (и их ячейки/строки), pre-семейство, картинки, указатели,
    /// ссылки, топики и их тела, карта и метаданные. Пустая ячейка таблицы сохраняет структуру.
    /// </summary>
    private static readonly HashSet<string> Structural = new(StringComparer.Ordinal)
    {
        "title", "table", "simpletable", "properties", "choicetable", "tgroup", "thead", "tbody",
        "row", "entry", "stentry", "colspec",
        "pre", "codeblock", "screen", "msgblock", "lines",
        "image", "object", "draft-comment", "indexterm", "related-links",
        "topic", "map", "topicmeta", "prolog", "body",
        // типы топиков и их тела (вложенные топики тоже не выбрасываются).
        "concept", "task", "reference", "glossentry", "glossgroup",
        "learningContent", "learningOverview", "learningSummary", "learningAssessment", "learningPlan",
        "machineryTask", "troubleshooting",
        "conbody", "refbody", "taskbody", "troublebody", "glossBody",
        "learningBasebody", "learningOverviewbody", "learningContentbody", "learningSummarybody",
        "learningAssessmentbody", "learningPlanbody"
    };

    /// <summary>Блочные контейнеры: пустой контейнер пропускается, если внутри нет видимого содержимого.</summary>
    private static readonly HashSet<string> Containers = new(StringComparer.Ordinal)
    {
        "section", "example", "refsyn", "prereq", "context", "result", "postreq", "tasktroubleshooting",
        "condition", "cause", "remedy", "troubleSolution", "steps-informal",
        "lcIntro", "lcObjectives", "lcSummary", "lcReview", "lcNextSteps", "lcPrereqs", "lcResources",
        "lcAudience", "lcDuration",
        "div", "bodydiv", "conbodydiv", "refbodydiv", "sectiondiv", "itemgroup", "equation-block",
        "ul", "ol", "sl", "choices", "steps", "steps-unordered", "substeps",
        "dl", "parml", "note", "lq", "fig", "li", "step", "substep", "choice", "info", "stepsection", "abstract"
    };

    /// <summary>
    /// Видимое фразовое содержимое: непробельный текст или элемент, который сам по себе что-то
    /// показывает (картинка, ссылка, сноска, медиа, инородная разметка). Пустые контейнеры и
    /// комментарии/PI не в счёт; рекурсия заглядывает во вложенные фразовые элементы (b, ph, …).
    /// </summary>
    public static bool HasVisibleInlineContent(DitaNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Kind == NodeKind.Text)
            {
                if (!string.IsNullOrWhiteSpace(child.Value))
                {
                    return true;
                }

                continue;
            }

            if (child.Kind != NodeKind.Element)
            {
                continue; // комментарии и PI игнорируем
            }

            if (child.Name is "image" or "xref" or "fn" or "object" or "video" or "audio"
                or "svg-container" or "foreign" or "mathml")
            {
                return true;
            }

            if (HasVisibleInlineContent(child))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Пустой текстовый блок (p, li, note, cmd… без видимого содержимого). pre-семейство,
    /// codeblock, screen, msgblock, lines и title сюда не входят — их пробелы/пустые строки сохраняются.
    /// </summary>
    public static bool IsEmptyTextBlock(DitaNode node) =>
        node.Kind == NodeKind.Element && TextBlocks.Contains(node.Name) && !HasVisibleInlineContent(node);

    /// <summary>
    /// Есть ли в узле что показать. Структурные узлы считаются непустыми всегда (их не удаляют
    /// целиком), контейнеры — по видимому содержимому детей.
    /// </summary>
    public static bool HasRenderableContent(DitaNode node)
    {
        if (IsEmptyTextBlock(node))
        {
            return false;
        }

        if (HasVisibleInlineContent(node))
        {
            return true;
        }

        if (Structural.Contains(node.Name))
        {
            return true;
        }

        return node.ElementChildren().Any(HasRenderableContent);
    }

    /// <summary>
    /// Пропускается ли блок рендерером: пустой текстовый блок или пустой контейнер.
    /// Структурные узлы (title, таблицы, pre, картинки, указатели…) и всё внутри pre-семейства не пропускаются.
    /// </summary>
    public static bool IsSkippable(DitaNode node)
    {
        if (node.Kind != NodeKind.Element || Structural.Contains(node.Name))
        {
            return false;
        }

        if (IsEmptyTextBlock(node))
        {
            return true;
        }

        return Containers.Contains(node.Name) && !HasRenderableContent(node);
    }
}
