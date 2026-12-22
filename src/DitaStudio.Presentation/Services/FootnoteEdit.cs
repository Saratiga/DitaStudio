using DitaStudio.Core.Model;

namespace DitaStudio.Presentation.Services;

/// <summary>
/// Черновик сноски. Редактор меняет только <see cref="Draft"/>; <see cref="Commit"/> —
/// единственная дверь к документу. Возвращает текст ошибки для окна либо null при успехе.
/// </summary>
public sealed class FootnoteEditSession
{
    private readonly Func<string?> _commit;

    public FootnoteEditSession(DitaNode draft, Func<string?> commit)
    {
        Draft = draft;
        _commit = commit;
    }

    /// <summary>Корневой <c>fn</c> в памяти; атрибуты существующего fn в черновик не копируются.</summary>
    public DitaNode Draft { get; }

    public string? Commit() => _commit();
}

/// <summary>Запрос окна сноски: черновик, проект/файл для xref и транзакция целей (может быть null вне проекта).</summary>
public sealed record FootnoteDialogRequest(
    FootnoteEditSession Session,
    DitaStudio.Core.Project.DitaProject? Project,
    string? SourceFile,
    CrossReferenceTransaction? CrossReferences);
