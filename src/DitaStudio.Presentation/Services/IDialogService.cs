using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Localization;

namespace DitaStudio.Presentation.Services;

public enum AskButtons
{
    YesNo,
    YesNoCancel
}

public enum AskResult
{
    Yes,
    No,
    Cancel
}

public enum AskIcon
{
    Question,
    Warning
}

/// <summary>
/// Все диалоги редактора. Асинхронные, потому что в Avalonia модальное окно — это
/// <c>Task</c>; WPF-оболочка показывает свои модальные окна синхронно и возвращает
/// уже завершённую задачу. null / false в результате — пользователь отказался.
/// </summary>
public interface IDialogService
{
    Task MessageAsync(string title, string message);

    Task<bool> ConfirmAsync(string title, string message);

    Task<AskResult> AskAsync(string title, string message, AskButtons buttons, AskIcon icon = AskIcon.Question);

    Task<T?> PickOneAsync<T>(string title, string prompt, IReadOnlyList<T> items, Func<T, string> display) where T : class;

    /// <summary>Запрашивает одну строку текста; null — отмена. Оболочки без такого окна возвращают null.</summary>
    Task<string?> PromptTextAsync(string title, string label, string initial, string hint, string? okText = null, bool allowEmpty = false) => Task.FromResult<string?>(null);

    /// <summary>Окно выбора цвета: палитра и шестнадцатеричный код. Возвращает «#RRGGBB» или null (отмена). Оболочки без такого окна возвращают null.</summary>
    Task<string?> PickColorAsync(string title, string? initialHex) => Task.FromResult<string?>(null);

    /// <summary>Окно выбора исходного и целевого языков XLIFF (коды как в xml:lang); null — отмена. Оболочки без такого окна оставляют предложенные языки.</summary>
    Task<(string Source, string Target)?> PickXliffLanguagesAsync(string source, string target) =>
        Task.FromResult<(string Source, string Target)?>((source, target));

    Task AboutAsync();

    Task<NewDocumentResult?> NewDocumentAsync(string projectRoot, IEnumerable<string> folders, string? preselectedFolder);

    Task<TableResult?> InsertTableAsync();

    Task<XrefResult?> InsertXrefAsync(DitaProject project, string? currentFile);

    /// <summary>Выбор нескольких топиков для добавления в карту; уже присутствующие пути исключены. null — отмена.</summary>
    Task<IReadOnlyList<ProjectFile>?> PickTopicsAsync(DitaProject project, IReadOnlyCollection<string> excludedPaths) =>
        Task.FromResult<IReadOnlyList<ProjectFile>?>(null);

    /// <summary>
    /// Окно «Перекрёстная ссылка» (как в Word): тип цели (топик, раздел, рисунок, таблица, нумерованный пункт, сноска),
    /// документ, сама цель и вид текста ссылки. <paramref name="documentFor"/> — документ по пути (открытый во вкладке —
    /// с несохранёнными правками).
    /// </summary>
    Task<CrossReferenceChoice?> InsertCrossReferenceAsync(DitaProject project, string currentFile, Func<string, DitaDocument?> documentFor);

    /// <summary>Модальное окно сноски: редактирует черновик и вызывает Commit только по «Вставить».</summary>
    Task<bool> EditFootnoteAsync(FootnoteDialogRequest request) => Task.FromResult(false);

    Task<List<List<RelTableCell>>?> EditRelTableAsync(DitaProject project, List<List<RelTableCell>> initialRows);

    Task<string?> RenameIdAsync(string currentId);

    Task<string?> RenameFileAsync(string currentRelativePath);

    Task<ExtractToConrefResult?> ExtractToConrefAsync(DitaProject project, string suggestedId);

    Task<ConditionsResult?> PublishConditionsAsync(DitaProject project, ConditionsResult? current);

    /// <summary>Окно списка продуктов проекта (добавить, удалить, редактировать, импорт, экспорт); null — отмена.</summary>
    Task<ProductsEditResult?> EditProductsAsync(DitaProject project) => Task.FromResult<ProductsEditResult?>(null);

    Task<bool> EditDitavalAsync(DitaProject project);

    Task<PdfHeaderFooterResult?> PdfHeaderFooterAsync(DitaProject project);

    Task CustomCssAsync(DitaProject project);

    Task<DocxLayout?> DocxLayoutSettingsAsync(DitaProject project);

    /// <summary>Диалог «Параметры абзаца»: выравнивание, отступы, интервалы, межстрочный; null — отмена.</summary>
    Task<ParagraphSettings?> ParagraphSettingsAsync(ParagraphSettings current);

    /// <summary>Размер бумаги, ориентация и поля (DOCX и PDF); без своей реализации — общий диалог оформления.</summary>
    Task<DocxLayout?> PageSetupAsync(DitaProject project) => DocxLayoutSettingsAsync(project);

    /// <summary>Окно построчного сравнения двух файлов со слиянием.</summary>
    Task ShowDiffAsync(string leftPath, string rightPath);

    /// <summary>Окно «Создать ключ» (или «Изменить ключ» при <paramref name="existing"/>): имя, тип и значение keydef; null — отмена.</summary>
    Task<KeyCreateResult?> CreateKeyAsync(DitaProject project, KeyDefinition? existing = null);

    /// <summary>Окно выбора существующего ключа проекта для вставки keyref; null — отмена.</summary>
    Task<KeyDefinition?> PickKeyAsync(DitaProject project);
}
