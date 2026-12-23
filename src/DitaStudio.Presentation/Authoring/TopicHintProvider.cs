using DitaStudio.Core.Project;

namespace DitaStudio.Presentation.Authoring;

/// <summary>
/// Подсказка для строки карты: причина «битой» ссылки или краткое описание целевого топика.
/// Описание читается из документа проекта (<see cref="DitaProject.TryGetDocument"/>) — это уже
/// загруженная модель, поэтому несохранённые правки видны сразу, а закрытый файл загружается
/// один раз и повторно отдаётся из кэша проекта. Отдельного кэша текста нет: чтение
/// <c>shortdesc</c> из модели дёшево, а актуальность обеспечивает кэш документов проекта.
/// </summary>
public sealed class TopicHintProvider(DitaProject project)
{
    public string? HintFor(MapItem item)
    {
        if (item.IsBroken)
        {
            return string.IsNullOrWhiteSpace(item.BrokenReason) ? null : item.BrokenReason;
        }

        if (item.TargetPath is not { Length: > 0 } path || item.IsResourceOnly || item.IsMapRef)
        {
            return null;
        }

        var document = project.TryGetDocument(path);
        return document is null ? null : TopicShortDescription.Read(document, item.TargetTopicId);
    }
}
