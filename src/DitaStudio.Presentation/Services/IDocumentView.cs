using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Presentation.Services;

/// <summary>Режим вкладки документа.</summary>
public enum EditorMode
{
    Author,
    Source,
    Preview
}

/// <summary>
/// Вкладка открытого документа — то, что ViewModel'ям нужно от неё знать и уметь, без
/// привязки к UI-фреймворку. Реализация — контрол вкладки в оболочке (WPF <c>DocumentPane</c>,
/// Avalonia — свой). Через этот же интерфейс с документом работают плагины команд «Автора».
/// </summary>
public interface IDocumentView
{
    DitaDocument Document { get; }

    string Title { get; }

    string? FilePath { get; }

    bool IsDirty { get; }

    EditorMode Mode { get; set; }

    IAuthorSurface Author { get; }

    /// <summary>Место между блоками (черта), выбранное в «Авторе», или null.</summary>
    InsertPoint? CurrentInsertPoint => Author.CurrentInsertPoint;

    /// <summary>Изменился признак несохранённости.</summary>
    event EventHandler? DirtyChanged;

    /// <summary>Документ записан на диск.</summary>
    event EventHandler? Saved;

    /// <summary>Модель документа изменилась (текст, атрибуты, правки) — панель «Правки» перечитывает список без кнопки «Обновить».
    /// Оболочки, которым это не нужно, событие не поднимают.</summary>
    event EventHandler? ModelChanged
    {
        add { }
        remove { }
    }

    /// <summary>Сменился текущий элемент (курсор в «Авторе» или исходном коде).</summary>
    event EventHandler? SelectionChanged;

    /// <summary>Сообщение для строки состояния от самого редактора (например, «блоки сюда вставить нельзя»). Оболочки без такого не поднимают.</summary>
    event EventHandler<string>? StatusRequested
    {
        add { }
        remove { }
    }

    /// <summary>Просьба открыть файл (двойной щелчок по топику в списке карты). Оболочки без такого списка событие не поднимают.</summary>
    event EventHandler<string>? OpenFileRequested
    {
        add { }
        remove { }
    }

    /// <summary>Фокус ушёл из изменённого заголовка топика: имя файла можно привести в соответствие с ним.
    /// Оболочки без такого редактирования событие не поднимают.</summary>
    event EventHandler? RootTitleCommitted
    {
        add { }
        remove { }
    }

    /// <summary>Переносит в модель несохранённый ввод (текст редактора, исходный XML).
    /// Возвращает текст ошибки разбора или null.</summary>
    string? CommitPendingEdits();

    bool Save(out string? error);

    /// <summary>Текущий XML документа (для копии восстановления) — включая недописанный исходный код.</summary>
    string SnapshotXml();

    void ReloadFromDisk();

    void MarkMissingOnDisk();

    void RestoreFromRecovery(string content);

    /// <summary>Перестраивает все представления из модели (после правки модели извне).</summary>
    void ReloadViews();

    void PerformUndo();

    void PerformRedo();

    void PushUndo(string description);

    /// <summary>Показывает и фокусирует узел в «Авторе»; false — узла там нет (например,
    /// он не отображается) — тогда вызывающий может открыть исходный код.</summary>
    bool FocusNode(DitaNode node);

    /// <summary>Переключает на исходный код и переходит к строке.</summary>
    void GoToSourceLine(int line);

    /// <summary>Выравнивает ширины выделенных колонок таблицы (см. <see cref="IAuthorSurface.EqualizeSelectedColumns"/>).</summary>
    bool EqualizeSelectedColumns() => false;

    /// <summary>Назначает продукт выделенным строкам и ячейкам таблицы (см. <see cref="IAuthorSurface.AssignProductToSelectedCells"/>).</summary>
    bool AssignProductToSelectedCells(string product) => false;

    /// <summary>Делает выбранную полную строку тела шапкой таблицы (см. <see cref="IAuthorSurface.MakeSelectedTableHeader"/>).</summary>
    bool MakeSelectedTableHeader() => false;
}

/// <summary>Структурные операции режима «Автор» над текущим элементом.</summary>
public interface IAuthorSurface
{
    /// <summary>Элемент под курсором.</summary>
    DitaNode? CurrentNode { get; }

    /// <summary>Место между блоками (черта), выбранное в «Авторе», или null — тогда вставка идёт от курсора.</summary>
    InsertPoint? CurrentInsertPoint => null;

    bool ShowElementTags { get; set; }

    /// <summary>Перестраивает визуальное дерево из модели.</summary>
    void Rebuild();

    bool InsertElement(string name);

    /// <summary>Черновик новой сноски у курсора/поверх выделения; документ и отмена не меняются.</summary>
    FootnoteEditSession? PrepareFootnote() => null;

    /// <summary>Черновик существующей сноски; Commit заменяет детей, сохраняя атрибуты fn.</summary>
    FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn) => null;

    /// <summary>Вставляет блок в точное место вставки (черту) или после текущего блока. false — места нет.</summary>
    bool InsertBlock(DitaNode block) => false;

    /// <summary>Вставляет несколько блоков одним шагом отмены в точное место вставки или после текущего блока. false — места нет.</summary>
    bool InsertBlocks(IReadOnlyList<DitaNode> blocks) => false;

    /// <summary>
    /// Вставляет блок в указанное место: <paramref name="parent"/> и <paramref name="elementIndex"/> — индекс среди дочерних
    /// элементов. <paramref name="allowInsideListItem"/> разрешает абзацу остаться внутри пункта списка.
    /// </summary>
    bool InsertElementAt(DitaNode parent, int elementIndex, string name, bool allowInsideListItem = false) => false;

    /// <summary>Вставляет фразовый узел в позицию курсора внутри текстового блока.</summary>
    bool InsertInlineNode(DitaNode node);

    /// <summary>Вставляет у курсора фразовый элемент с текстом-заготовкой (выделение оборачивается). false — курсор не в тексте.</summary>
    bool InsertInlineElement(DitaNode element, string placeholder) => false;

    /// <summary>Вставляет у курсора готовый фразовый элемент с оформленным содержимым (формула). false — курсор не в тексте.</summary>
    bool InsertInlineFragment(DitaNode node) => false;

    /// <summary>Вставляет текст у курсора (поверх выделения), как набор с клавиатуры. false — курсор не в тексте.</summary>
    bool InsertText(string text) => false;

    /// <summary>Вставляет рисунок (блок <c>fig</c> с названием и этим изображением) после текущего блока.</summary>
    bool InsertFigure(DitaNode image) => false;

    /// <summary>Вставляет изображение без нумерации в строку или в допустимый блок в месте курсора/выбранной позиции.</summary>
    bool InsertUnnumberedImage(DitaNode image) => false;

    /// <summary>Выносит изображение из абзаца под курсором в рисунок <c>fig</c> с названием.</summary>
    bool WrapImageAsFigure() => false;

    /// <summary>
    /// Подпись рисунка или таблицы под курсором: есть <c>title</c> — убирает (подписи не будет), нет — добавляет пустой
    /// (подпись «Рисунок N» / «Таблица N»). true — добавлена, false — убрана, null — здесь нет ни рисунка, ни таблицы.
    /// </summary>
    bool? ToggleCaption() => null;

    /// <summary>
    /// Кнопка фразового оформления (Ж, К, Ч, код): у текста с этим оформлением снимает его (с выделения — только с выделенной части, без выделения —
    /// со всего элемента под курсором), иначе оборачивает выделение. false — ни снять, ни обернуть нечего.
    /// </summary>
    bool ToggleCurrentInline(string element) => WrapCurrentInline(element);

    /// <summary>Оформление у курсора для кнопок панели; null — оболочка не умеет или курсора в тексте нет.</summary>
    Authoring.CaretFormatting? FormattingAtCursor() => null;

    /// <summary>Рисунок или таблица под курсором (<c>fig</c> / <c>table</c>) или null.</summary>
    DitaNode? CaptionedAtCursor() => null;

    /// <summary>
    /// Наименование рисунка или таблицы под курсором: текст пишется в <c>title</c> (его нет — создаётся), пустой текст убирает наименование, подпись
    /// с номером остаётся. false — здесь нет ни рисунка, ни таблицы.
    /// </summary>
    bool SetCaptionName(string text) => false;

    /// <summary>Границы таблицы CALS под курсором одним выбором (все, внешняя рамка, горизонтальные, без границ). false — курсор не в таблице.</summary>
    bool SetTableBorders(TableBorderMode mode) => false;

    /// <summary>Линия под строкой таблицы, в которой стоит курсор: показать или убрать. false — курсор не в строке таблицы.</summary>
    bool SetRowBorder(bool visible) => false;

    /// <summary>Линия справа от столбца, в котором стоит курсор: показать или убрать. false — курсор не в ячейке таблицы.</summary>
    bool SetColumnBorder(bool visible) => false;

    /// <summary>Выделяет целиком таблицу, в которой стоит курсор (контур; Delete удаляет). false — курсор не в таблице.</summary>
    bool SelectCurrentTable() => false;

    /// <summary>Удаляет таблицу, в которой стоит курсор, целиком. false — курсор не в таблице.</summary>
    bool DeleteCurrentTable() => false;

    /// <summary>Оборачивает выделенный текст в фразовый элемент.</summary>
    bool WrapCurrentInline(string element);

    bool MoveCurrent(bool up);

    bool DeleteCurrent();

    bool MergeCurrentCellRight();

    bool MergeCurrentCellDown();

    /// <summary>Оформление выделенного текста (или текста, который будет набран у курсора).</summary>
    bool ApplyTextFormat(string prefix, string? token) => false;

    /// <summary>Есть ли выделенный текст (в «Авторе» — внутри одного блока).</summary>
    bool HasTextSelection => false;

    /// <summary>Выделена часть текста блока (не весь): условные атрибуты и правки ставятся только на эти слова.</summary>
    bool HasPartialTextSelection => false;

    /// <summary>
    /// Элемент, чьи атрибуты показывает панель «Атрибуты»: ph ровно по выделенным словам или фраза с условиями под курсором;
    /// null — сам блок (<see cref="CurrentNode"/>).
    /// </summary>
    DitaNode? InlineAttributeTarget() => null;

    /// <summary>Ставит атрибуты выделенным словам (обёртка ph); null-значение снимает. Возвращает ph из модели; null — выделения нет.</summary>
    DitaNode? SetSelectionAttributes(IReadOnlyList<KeyValuePair<string, string?>> attributes) => null;

    /// <summary>Выделены ли ячейки таблицы (прямоугольник, выбранный мышью): строки, столбцы, объединение, границы действуют на них.</summary>
    bool HasCellSelection => false;

    /// <summary>
    /// Цели общей вкладки «Атрибуты» для выделения таблицы: полная строка — её структурный элемент,
    /// иначе выделенные ячейки. Пусто — ячейки таблицы не выделены.
    /// </summary>
    IReadOnlyList<DitaNode> SelectedCellProductTargets => [];

    /// <summary>
    /// Границы выделенных ячеек (или ячейки под курсором) как в меню «Границы» Word: выбранные стороны показываются, а если уже все есть —
    /// убираются. Null — курсор не в CALS-таблице; true — применено; false — применено не полностью (край таблицы — только для всей длины).
    /// </summary>
    bool? SetCellBorders(DitaStudio.Core.Publishing.BorderEdges edges) => null;

    /// <summary>Выделяет строку (столбец) таблицы, в которой курсор. false — курсор не в CALS-таблице.</summary>
    bool SelectCurrentRow() => false;

    bool SelectCurrentColumn() => false;

    /// <summary>
    /// Выравнивает ширины выделенных колонок (CALS и simpletable): каждая получает среднее от их прежней суммы,
    /// невыделенные доли не меняются. false — выделено меньше двух колонок или ячейки не выделены.
    /// </summary>
    bool EqualizeSelectedColumns() => false;

    /// <summary>
    /// Назначает выбранный продукт выделенным строкам и ячейкам (CALS и simpletable): полная строка получает
    /// product на структурном элементе строки, частичная — на выделенных ячейках. false — пустое имя, нет выделения или целей.
    /// </summary>
    bool AssignProductToSelectedCells(string product) => false;

    /// <summary>
    /// Добавляет или снимает один продукт у всех целей выделения таблицы, сохраняя остальные значения product.
    /// false — нет выделения, продукт пустой или менять нечего.
    /// </summary>
    bool SetSelectedCellsProduct(string product, bool present) => false;

    /// <summary>Делает выбранную полную строку тела шапкой таблицы (CALS или simpletable). false — выделение не подходит.</summary>
    bool MakeSelectedTableHeader() => false;

    /// <summary>Очищает выделенные ячейки (содержимое уходит, ячейки остаются). false — ячейки не выделены.</summary>
    bool ClearSelectedCells() => false;

    /// <summary>Включён ли режим «кисти» маркера: выделение текста мышью сразу закрашивается выбранным цветом (как в Word).</summary>
    bool MarkerPenActive => false;

    /// <summary>Цвет кисти маркера — класс <c>mark-…</c>; null при включённой кисти — «ластик» (выделение снимает маркер).</summary>
    string? MarkerPenToken => null;

    /// <summary>Включает кисть маркера выбранным цветом (<paramref name="token"/> = null — ластик). false — оболочка так не умеет.</summary>
    bool StartMarkerPen(string? token) => false;

    /// <summary>Выключает кисть маркера.</summary>
    void StopMarkerPen() { }

    /// <summary>Оформление текущего блока — класс группы вместо прежнего (null — снять).</summary>
    bool SetCurrentBlockFormat(string prefix, string? token) => false;

    /// <summary>Ставит несколько групп оформления блока за одну операцию (null-токен снимает группу). false — блока нет.</summary>
    bool SetBlockFormats(IReadOnlyList<(string Prefix, string? Token)> groups) => false;

    /// <summary>Ставит отступ первой строки 1,5 пт всем абзацам и заголовкам документа одной операцией отмены.
    /// false — документа нет или менять нечего.</summary>
    bool ApplyFirstLineIndentToAll() => false;

    /// <summary>Вертикальное выравнивание ячейки таблицы CALS под курсором (или выделенных ячеек): top, middle, bottom; null — снять. false — курсор не в ячейке.</summary>
    bool SetCellValign(string? valign) => false;

    /// <summary>Строки и столбцы таблицы под курсором; false — здесь невозможно (или оболочка не умеет).</summary>
    bool EditCurrentTable(TableOperation operation) => false;

    /// <summary>Атрибуты элемента изменились извне (панель «Атрибуты»): обновить серые пометки у его блока. Оболочки без пометок ничего не делают.</summary>
    void RefreshAttributeNotes(DitaNode node)
    {
    }

    /// <summary>Переключает класс в outputclass текущего элемента; null — элемента нет.</summary>
    bool? ToggleCurrentOutputClass(string className);

    /// <summary>Нумерация абзаца под курсором: «numbered» — по заголовкам, «numbered-N» — на уровне N, null — снять.
    /// false — курсор не в абзаце.</summary>
    bool SetNumberedParagraphToken(string? token) => false;

    /// <summary>Маркер маркированного списка, в котором стоит курсор: класс marker-… на ul; null — снять маркер.
    /// false — курсор не в маркированном списке.</summary>
    bool SetListMarkerToken(string? token) => false;

    /// <summary>Вид нумерации нумерованного списка, в котором стоит курсор: класс number-… на ol; null — снять,
    /// вернётся обычная нумерация. false — курсор не в нумерованном списке.</summary>
    bool SetListNumberingToken(string? token) => false;

    /// <summary>
    /// Маркированный список у курсора: внутри пункта списка — вложенный (подпункт этого пункта), иначе обычный список после
    /// текущего блока. false — вставить нельзя.
    /// </summary>
    bool InsertBulletList() => InsertElement("ul");

    /// <summary>Переключает пометку rev; null — элемента нет.</summary>
    bool? ToggleCurrentRev();

    /// <summary>Track changes: помечает выделенные слова (обёртка ph), а без выделения — блок под курсором.</summary>
    void MarkCurrentInserted();

    void MarkCurrentChanged();

    void MarkCurrentDeleted();

    /// <summary>Правка под курсором: помеченные слова или помеченный блок; null — правки нет.</summary>
    DitaNode? TrackedAtCursor();

    void AcceptCurrentTrackedChange();

    void RejectCurrentTrackedChange();
}
