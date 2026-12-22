using DitaStudio.Core.Model;

namespace DitaStudio.Presentation.Services;

/// <summary>
/// Черновик сноски. Редактор меняет только <see cref="Draft"/>; <see cref="Commit"/> —
/// единственная дверь к документу. Возвращает текст ошибки для окна либо null при успехе.
/// </summary>
public sealed class FootnoteEditSession
{
    private readonly Func<string?> _commit;
    private readonly Func<string?>? _validate;
    private bool _committed;

    public FootnoteEditSession(DitaNode draft, Func<string?> commit, Func<string?>? validate = null)
    {
        Draft = draft;
        _commit = commit;
        _validate = validate;
    }

    /// <summary>Корневой <c>fn</c> в памяти; атрибуты существующего fn в черновик не копируются.</summary>
    public DitaNode Draft { get; }

    /// <summary>Проверить, что Commit сейчас пройдёт, не меняя документ и черновик.</summary>
    public string? Validate() => _committed ? null : _validate?.Invoke();

    public string? Commit()
    {
        if (_committed)
        {
            return null;
        }

        var error = _commit();
        _committed = error is null;
        return error;
    }
}

/// <summary>Запрос окна сноски: черновик, проект/файл для xref и транзакция целей (может быть null вне проекта).</summary>
public sealed record FootnoteDialogRequest(
    FootnoteEditSession Session,
    DitaStudio.Core.Project.DitaProject? Project,
    string? SourceFile,
    CrossReferenceTransaction? CrossReferences);
