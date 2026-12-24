using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Templates;

namespace DitaStudio.Presentation.Services;

// Результаты диалогов — общие для обеих оболочек (раньше вложенные типы Dialogs в WPF-версии).

public sealed record NewDocumentResult(DocumentTemplate Template, string Title, string FileName, string Folder);

public sealed record TableResult(int Rows, int Columns, bool Header, string Title);

public sealed record XrefResult(ProjectFile File, string? TopicId, string Text);

/// <summary>
/// Выбор в окне «Перекрёстная ссылка»: цель (<see cref="Target"/>) в файле <see cref="FilePath"/>, вид текста ссылки
/// (<see cref="Form"/>) и свой текст (<see cref="Text"/>; пусто — текст по цели при публикации).
/// Ссылка на сторонний ресурс (сайт, программа, файл вне проекта) — <see cref="ExternalAddress"/> задан, цели нет.
/// </summary>
public sealed record CrossReferenceChoice(string FilePath, XrefTarget? Target, DitaStudio.Core.Publishing.XrefForm Form, string Text,
    string? ExternalAddress = null)
{
    public bool IsExternal => ExternalAddress is not null;

    public static CrossReferenceChoice External(string address, string text) =>
        new(string.Empty, null, DitaStudio.Core.Publishing.XrefForm.Default, text, address);
}

/// <summary>Одна ячейка таблицы соответствий (reltable) — не более одного topicref на
/// ячейку; DITA допускает несколько, но для редактора этого достаточно (частый случай на
/// практике). Пустая ячейка (File == null) — допустимо, relcell может быть пустой.</summary>
public sealed class RelTableCell
{
    public ProjectFile? File { get; set; }

    public string? TopicId { get; set; }
}

public sealed class ExtractToConrefResult
{
    public ProjectFile? TargetFile { get; set; }

    public string? NewFileName { get; set; }

    public string ElementId { get; set; } = string.Empty;
}

public sealed record ConditionsResult(Dictionary<string, HashSet<string>> Exclude, bool ShowDraftComments,
    IReadOnlyList<ProductRename>? ProductRenames = null);

/// <summary>Переименование продукта (старое имя → новое): вызывающий применяет его к файлам и условиям проекта.</summary>
public sealed record ProductRename(string OldName, string NewName);

/// <summary>Результат окна «Список продуктов»: новый список и переименования продуктов, которые нужно применить к проекту.</summary>
public sealed record ProductsEditResult(IReadOnlyList<ProductInfo> Products, IReadOnlyList<ProductRename> Renames);

public sealed record PdfHeaderFooterResult(bool Show, string HeaderText, string FooterText);

/// <summary>
/// Результат окна «Создать ключ»: имя (одно или несколько через пробел), тип и значение.
/// <see cref="Href"/> — абсолютный путь файла (топик/изображение/глоссарий; путь к карте
/// пересчитывается вызывающим) или внешний адрес; <see cref="Text"/> — текст ключа
/// (для «Текст»), текст ссылки (внешний адрес) или заголовок ссылки (топик);
/// <see cref="Description"/> — необязательное описание ключа (<c>topicmeta/shortdesc</c>).
/// </summary>
public sealed record KeyCreateResult(string Keys, KeyKind Kind, string? Href, string? Text, string? Description = null);

/// <summary>Параметры абзаца: null-поля = «не задано» (значение снимается). Выравнивание — токен align-…, остальные — в pt, межстрочный — множитель.</summary>
public sealed record ParagraphSettings(
    string? Alignment,
    double? IndentLeftPt,
    double? IndentRightPt,
    double? FirstLinePt,
    double? SpaceBeforePt,
    double? SpaceAfterPt,
    double? LineHeight,
    ParagraphFormatting.LineHeightRule LineHeightRule = ParagraphFormatting.LineHeightRule.Multiple);
