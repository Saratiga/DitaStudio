using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Desktop.Authoring;

/// <summary>
/// Подпись пустой перекрёстной ссылки в «Авторе»: не «🔗 путь», а текст выбранной формы
/// («1», «Рисунок 1», «Рисунок 1. Схема», название). Модель xref при этом не меняется —
/// номер остаётся вычисляемым и пересчитывается при каждой публикации.
/// </summary>
internal static class XrefChipLabels
{
    public static string? Resolve(
        DitaNode xref,
        DitaDocument? sourceDocument,
        string? sourceFile,
        Func<string, DitaDocument?> documentFor,
        Labels labels,
        bool numberFiguresAndTables,
        CaptionSeparator separator)
    {
        if (xref.Name != "xref" || xref.Children.Count > 0 || !string.IsNullOrWhiteSpace(xref.GetAttribute("keyref")))
        {
            return null;
        }

        var href = xref.GetAttribute("href");
        if (string.IsNullOrWhiteSpace(href) || RefResolver.IsExternal(href) ||
            xref.GetAttribute("scope") is "external" or "peer")
        {
            return null;
        }

        var file = sourceFile ?? sourceDocument?.FilePath;
        if (file is null && !href.StartsWith('#'))
        {
            return null;
        }

        var reference = RefResolver.Parse(file ?? string.Empty, href);
        var targetDocument = reference.Path is null
            ? sourceDocument ?? (file is null ? null : documentFor(Path.GetFullPath(file)))
            : documentFor(reference.Path);
        if (targetDocument is null)
        {
            return null;
        }

        DitaNode? targetNode;
        if (reference.ElementId is { Length: > 0 } elementId)
        {
            // file#topic/element: одинаковые id элементов в разных топиках одного файла
            // различаются топиком — ищем так же, как публикация.
            var topic = reference.TopicId is { Length: > 0 } topicId
                ? targetDocument.Root.DescendantsAndSelf().FirstOrDefault(node => node.GetAttribute("id") == topicId)
                : targetDocument.Root;
            targetNode = topic?.DescendantsAndSelf().FirstOrDefault(node => node.GetAttribute("id") == elementId);
        }
        else if (reference.TopicId is { Length: > 0 } id)
        {
            targetNode = targetDocument.Root.DescendantsAndSelf().FirstOrDefault(node => node.GetAttribute("id") == id);
        }
        else
        {
            return null;
        }

        var target = targetNode is null ? null : XrefTargets.Find(targetDocument, targetNode);
        // В «Авторе» показываем только подписи рисунков и таблиц: их нумерация по документу
        // совпадает с видимой в окне перекрёстной ссылки. Номера заголовков и пунктов зависят
        // от нумерации всей публикации — для них оставляем прежнюю плашку ссылки.
        if (target is null || target.Kind is not (XrefTargetKind.Figure or XrefTargetKind.Table))
        {
            return null;
        }

        var text = target.Preview(
            CrossReferenceLabels.FormOf(xref),
            labels,
            numberFiguresAndTables,
            CaptionRules.Separator(separator));
        return text.Length > 0 ? text : null;
    }
}
