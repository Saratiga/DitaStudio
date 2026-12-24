using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Services;
using DitaStudio.Core.Localization;

namespace DitaStudio.Presentation.Authoring;

/// <summary>
/// Структурные операции режима «Автор», которые меняют только модель (вставка, удаление,
/// перемещение, объединение ячеек, outputclass, rev, track changes) — общие для любой оболочки.
/// Наследник даёт документ, текущий узел, точку отмены и перерисовку; операции над выделенным
/// текстом (<see cref="WrapCurrentInline"/>, <see cref="InsertInlineNode"/>) — его забота.
/// Логика перенесена из WPF AuthorView.Commands без изменений.
/// </summary>
public abstract partial class AuthorSurfaceBase : IAuthorSurface
{
    public abstract DitaDocument? Document { get; }

    public abstract DitaNode? CurrentNode { get; protected set; }

    /// <summary>Место между блоками (черта), выбранное в оболочке, или null — вставка идёт от курсора.</summary>
    public virtual InsertPoint? CurrentInsertPoint => null;

    public bool ShowElementTags { get; set; } = true;

    /// <summary>Перед правкой — снимок для отмены (<paramref name="description"/> — её название).</summary>
    protected abstract void BeforeStructuralEdit(string description);

    /// <summary>
    /// После правки: документ изменён, представление обновляется с курсором в <paramref name="focus"/>.
    /// <paramref name="parent"/> — элемент, у которого менялись дети (null — неизвестно, перестроить
    /// всё), <paramref name="changed"/> — его дети с изменённым содержимым или атрибутами;
    /// добавленные, удалённые и переставленные дети определяются по самому родителю.
    /// </summary>
    protected abstract void AfterStructuralEdit(DitaNode? focus, DitaNode? parent, IReadOnlyList<DitaNode> changed);

    /// <summary>Записывает в модель незаписанный ввод редактора (если есть).</summary>
    public virtual void FlushPendingEdits()
    {
    }

    public abstract void Rebuild();

    public abstract bool WrapCurrentInline(string element);

    public abstract bool InsertInlineNode(DitaNode node);

    /// <summary>
    /// Размер или цвет выделенного текста: весь текст блока — классом на самом блоке, часть —
    /// фразой ph с классом, без выделения — заготовкой у курсора. false — оболочка так не умеет.
    /// </summary>
    public virtual bool ApplyTextFormat(string prefix, string? token) => false;

    public virtual bool HasTextSelection => false;

    public virtual bool HasPartialTextSelection => false;

    public virtual DitaNode? InlineAttributeTarget() => null;

    public virtual DitaNode? SetSelectionAttributes(IReadOnlyList<KeyValuePair<string, string?>> attributes) => null;

    public virtual bool MarkerPenActive => false;

    public virtual string? MarkerPenToken => null;

    public virtual bool StartMarkerPen(string? token) => false;

    public virtual void StopMarkerPen()
    {
    }

    /// <summary>
    /// Вставляет у курсора фразовый элемент с текстом: выделение оборачивается, иначе внутрь
    /// ставится выделенная заготовка <paramref name="placeholder"/>. false — оболочка так не умеет
    /// (тогда элемент вставляется блоком после текущего).
    /// </summary>
    public virtual bool InsertInlineElement(DitaNode element, string placeholder) => false;

    /// <summary>Черновик новой сноски у курсора/поверх выделения; документ и отмена не меняются.</summary>
    public virtual FootnoteEditSession? PrepareFootnote() => null;

    /// <summary>Черновик существующей сноски; Commit заменяет детей, сохраняя атрибуты fn.</summary>
    public virtual FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn) => null;

    public virtual bool InsertInlineFragment(DitaNode node) => false;

    public virtual bool InsertText(string text) => false;

    /// <summary>Ячейки simpletable и её специализаций, которые считаются текстовыми даже без флага смешанного содержимого.</summary>
    private static readonly string[] SimpleTableTextCells =
    {
        "stentry", "choption", "chdesc", "proptype", "propvalue", "propdesc"
    };

    /// <summary>Первый элемент со смешанным содержимым внутри узла — куда ставить курсор после правки.</summary>
    protected static DitaNode FirstEditable(DitaNode node)
    {
        foreach (var candidate in node.DescendantsAndSelf())
        {
            if (candidate.Kind == NodeKind.Element &&
                (DitaCatalog.Default.Get(candidate.Name) is { IsMixed: true } || SimpleTableTextCells.Contains(candidate.Name)))
            {
                return candidate;
            }
        }

        return node;
    }

    private void Changed(DitaNode? focus, DitaNode? parent, params DitaNode[] changed)
    {
        Document!.IsDirty = true;
        AfterStructuralEdit(focus, parent, changed);
    }

    /// <summary>Выполняет техническую перестройку выделения, не поднимая событие смены выделения наружу.</summary>
    protected virtual void WithoutSelectionNotifications(Action action) => action();

    /// <summary>
    /// Новые p/title (и их потомки) получают first-line-* документа до <see cref="Changed"/>:
    /// снимок существующих берётся после подключения узлов к окончательному родителю.
    /// </summary>
    private void InheritFirstLine(DitaNode? anchor, params DitaNode[] inserted)
    {
        if (Document is null || inserted.Length == 0)
        {
            return;
        }

        ParagraphFormatting.WithDocumentDefaults(Document, inserted,
            anchor is { Name: "p" or "title" } ? anchor : null);
    }

    public bool InsertElement(string name)
    {
        if (name == "fn")
        {
            return false; // новая сноска — только через модальное окно; старый синхронный путь удалён
        }

        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        // Фразовый элемент (сноска, термин, картинка) — в строку у курсора, а не блоком после абзаца.
        // При выбранной черте он получает новый допустимый текстовый блок ровно в её слоте.
        var catalog = DitaCatalog.Default;
        if (catalog.Get(name) is { Display: DisplayKind.Inline or DisplayKind.Empty } def)
        {
            if (CurrentInsertPoint is not null)
            {
                var element = catalog.CreateElement(name);
                return def.IsMixed && element.Children.Count == 0
                    ? InsertInlineElement(element, PlaceholderFor(def))
                    : InsertInlineNode(element);
            }

            if (TryInsertInline(CurrentNode, name))
            {
                return true;
            }
        }

        var place = InsertionPlanner.PlaceBlock(CurrentNode, name, CurrentInsertPoint);
        if (place is not { } p)
        {
            // step допускает только cmd и служебные блоки: выключная формула идёт в info нового шага,
            // а не теряет допустимую позицию после шага. Прочие блоки по-прежнему отказывают.
            return name == "equation-block" && TryInsertNestedBlockAtInsertPoint(name);
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", name));
        var created = EditCommands.InsertInto(p.Parent, name, p.ElementIndex);
        if (created is null)
        {
            return false;
        }

        InheritFirstLine(CurrentNode, created);
        Changed(FirstEditable(created), created.Parent);
        return true;
    }

    public bool InsertElementAt(DitaNode parent, int elementIndex, string name, bool allowInsideListItem = false)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        var slot = new InsertPoint(CurrentNode, parent, elementIndex);
        var place = InsertionPlanner.PlaceBlock(CurrentNode, name, slot,
            allowInsideListItem ? ParagraphPlacement.InsideListItem : ParagraphPlacement.Default);
        if (place is not { } p)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", name));
        var created = EditCommands.InsertInto(p.Parent, name, p.ElementIndex);
        if (created is null)
        {
            return false;
        }

        InheritFirstLine(CurrentNode, created);
        Changed(FirstEditable(created), created.Parent);
        return true;
    }

    public bool InsertBlock(DitaNode block)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        if (InsertionPlanner.PlaceBlocks(CurrentNode, new[] { block }, CurrentInsertPoint) is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", block.Name));
        var inserted = InsertionPlanner.InsertBlocks(CurrentNode, new[] { block }, CurrentInsertPoint);
        if (inserted is null)
        {
            return false;
        }

        InheritFirstLine(CurrentNode, inserted.ToArray());
        Changed(FirstEditable(block), block.Parent);
        return true;
    }

    public bool InsertBlocks(IReadOnlyList<DitaNode> blocks)
    {
        if (Document is null || CurrentNode is null || blocks.Count == 0)
        {
            return false;
        }

        if (InsertionPlanner.PlaceBlocks(CurrentNode, blocks, CurrentInsertPoint) is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_PasteBlocks0", blocks.Count));
        if (InsertionPlanner.InsertBlocks(CurrentNode, blocks, CurrentInsertPoint) is null)
        {
            return false;
        }

        InheritFirstLine(CurrentNode, blocks.ToArray());
        Changed(FirstEditable(blocks[0]), blocks[0].Parent);
        return true;
    }

    /// <summary>
    /// Вставляет готовый фразовый узел (xref, keyword, image, формула) в новый допустимый текстовый блок
    /// ровно в выбранную черту; если стандартный блок слота узел не принимает — абзац ищет место у предков.
    /// false — черты нет, места нет или узел недопустим.
    /// </summary>
    protected bool TryInsertInlineAtInsertPoint(DitaNode node)
    {
        if (Document is null || CurrentNode is null || CurrentInsertPoint is null)
        {
            return false;
        }

        if (!TryPlaceInlineBlock(node.Name, out var blockName, out var place))
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", node.Name));
        var block = EditCommands.InsertInto(place.Parent, blockName, place.ElementIndex);
        if (block is null)
        {
            return false;
        }

        if (!TryAddInlineToBlock(block, node))
        {
            block.RemoveSelf();
            return false;
        }

        InheritFirstLine(CurrentNode, block);
        Changed(FirstEditable(block), block.Parent);
        return true;
    }

    /// <summary>
    /// Вставляет в новый допустимый текстовый блок фразовый элемент с заготовкой текста (сноска, термин,
    /// формула): при активной черте — в её слот, без подмены редактором абзаца-якоря.
    /// </summary>
    protected bool TryInsertInlineElementAtInsertPoint(DitaNode element, string placeholder)
    {
        if (Document is null || CurrentNode is null || CurrentInsertPoint is null)
        {
            return false;
        }

        if (element.Children.Count == 0 && DitaCatalog.Default.Get(element.Name) is { IsMixed: true })
        {
            element.Add(DitaNode.Text(placeholder));
        }

        return TryInsertInlineAtInsertPoint(element);
    }

    /// <summary>Можно ли вставить фразовый элемент в активный слот, не меняя документ.</summary>
    public bool CanInsertInlineAtInsertPoint(string inlineName)
    {
        if (Document is null || CurrentNode is null || CurrentInsertPoint is null)
        {
            return false;
        }

        return TryPlaceInlineBlock(inlineName, out _, out _);
    }

    /// <summary>
    /// Место для нового текстового блока с фразовым узлом: при активной черте — её точный слот, если
    /// стандартный текстовый блок слота принимает узел; иначе абзац ищет место у предков (планировщик).
    /// Без черты — абзац после текущего блока с обычным правилом списка. false — места нет.
    /// </summary>
    private bool TryPlaceInlineBlock(string inlineName, out string blockName, out BlockPlacement placement)
    {
        blockName = string.Empty;
        placement = default;
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        if (CurrentInsertPoint is { } point)
        {
            var name = InsertionPlanner.DefaultTextBlock(point);
            if (name is not null && AcceptsInline(name, inlineName) &&
                InsertionPlanner.PlaceBlock(CurrentNode, name, point) is { } exact)
            {
                blockName = name;
                placement = exact;
                return true;
            }

            // Стандартный блок слота не принимает узел (step, dlentry…): просим планировщик поставить
            // абзац — он поднимется к ближайшему предку, который это допускает (например, после списка).
            if (AcceptsInline("p", inlineName) && InsertionPlanner.PlaceBlock(CurrentNode, "p", point) is { } climbed)
            {
                blockName = "p";
                placement = climbed;
                return true;
            }

            return false;
        }

        if (AcceptsInline("p", inlineName) && InsertionPlanner.PlaceBlock(CurrentNode, "p") is { } placed)
        {
            blockName = "p";
            placement = placed;
            return true;
        }

        return false;
    }

    private static bool AcceptsInline(string blockName, string inlineName)
    {
        return MaterializeInlineBlock(blockName, inlineName) is not null;
    }

    /// <summary>Новый блок и его редактируемый смешанный потомок, куда вставлено содержимое.</summary>
    private readonly record struct MaterializedBlock(DitaNode Block, DitaNode Editable);

    /// <summary>
    /// Пробный новый блок с содержимым: p/li/dd/entry сами смешанные, у step обязательный cmd —
    /// его первое (и единственное) текстовое поле. Блок с несколькими обязательными полями (dlentry)
    /// не материализуется: для него сохраняется прежний подъём к предку.
    /// </summary>
    private static MaterializedBlock? MaterializeInlineBlock(string blockName, string inlineName)
    {
        var block = DitaCatalog.Default.CreateElement(blockName);
        if (EditableTextField(block) is not { } editable ||
            !DitaCatalog.Default.CanInsert(editable, inlineName, editable.ElementChildren().Count()))
        {
            return null;
        }

        editable.Add(DitaCatalog.Default.CreateElement(inlineName));
        return IsValidTree(block) ? new MaterializedBlock(block, editable) : null;
    }

    private static bool TryAddInlineToBlock(DitaNode block, DitaNode inline)
    {
        if (EditableTextField(block) is not { } editable ||
            !DitaCatalog.Default.CanInsert(editable, inline.Name, editable.ElementChildren().Count()))
        {
            return false;
        }

        editable.Add(inline);
        if (IsValidTree(block))
        {
            return true;
        }

        inline.RemoveSelf();
        return false;
    }

    /// <summary>Сам смешанный блок или его единственное обязательное смешанное поле (cmd у step).</summary>
    private static DitaNode? EditableTextField(DitaNode block)
    {
        if (DitaCatalog.Default.Get(block.Name) is { IsMixed: true })
        {
            return block;
        }

        var required = block.ElementChildren().ToList();
        return required.Count == 1 && DitaCatalog.Default.Get(required[0].Name) is { IsMixed: true }
            ? required[0]
            : null;
    }

    private static bool IsValidTree(DitaNode node)
    {
        if (node.Kind != NodeKind.Element)
        {
            return true;
        }

        if (DitaCatalog.Default.Get(node.Name) is not { } def ||
            !def.Automaton.Validate(DitaCatalog.ChildNames(node), out _, out _))
        {
            return false;
        }

        return node.ElementChildren().All(IsValidTree);
    }

    /// <summary>
    /// Создаёт допустимый блок в точке вставки и вкладывает выключную формулу в его смешанный
    /// потомок (у step это info после обязательного cmd). Сначала пробует уже существующего
    /// потомка, затем разрешённый необязательный смешанный контейнер; дерево проверяется целиком.
    /// </summary>
    private bool TryInsertNestedBlockAtInsertPoint(string name)
    {
        if (Document is null || CurrentNode is null || CurrentInsertPoint is not { } point ||
            InsertionPlanner.DefaultTextBlock(point) is not { } blockName ||
            InsertionPlanner.PlaceBlock(CurrentNode, blockName, point) is not { } place ||
            MaterializeBlockWithBlock(blockName, name) is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", name));
        var block = EditCommands.InsertInto(place.Parent, blockName, place.ElementIndex);
        if (block is null)
        {
            return false;
        }

        var content = DitaCatalog.Default.CreateElement(name);
        if (!TryAddNestedBlock(block, content, out _))
        {
            content.RemoveSelf();
            block.RemoveSelf();
            return false;
        }

        InheritFirstLine(CurrentNode, block);
        Changed(FirstEditable(block), block.Parent);
        return true;
    }

    private static MaterializedBlock? MaterializeBlockWithBlock(string blockName, string contentName)
    {
        var block = DitaCatalog.Default.CreateElement(blockName);
        if (EditableTextField(block) is null)
        {
            return null;
        }

        return TryAddNestedBlock(block, DitaCatalog.Default.CreateElement(contentName), out var target)
            ? new MaterializedBlock(block, target)
            : null;
    }

    private static bool TryAddNestedBlock(DitaNode block, DitaNode content, out DitaNode target)
    {
        target = block;
        foreach (var candidate in block.DescendantsAndSelf())
        {
            if (DitaCatalog.Default.Get(candidate.Name) is not { IsMixed: true } ||
                !DitaCatalog.Default.CanInsert(candidate, content.Name, candidate.ElementChildren().Count()))
            {
                continue;
            }

            candidate.Add(content);
            if (IsValidTree(block))
            {
                target = candidate;
                return true;
            }

            content.RemoveSelf();
        }

        var last = block.ElementChildren().Count();
        for (var index = 0; index <= last; index++)
        {
            foreach (var def in DitaCatalog.Default.InsertableAt(block, index))
            {
                if (!def.IsMixed)
                {
                    continue;
                }

                var container = DitaCatalog.Default.CreateElement(def.Name);
                if (!DitaCatalog.Default.CanInsert(container, content.Name, container.ElementChildren().Count()))
                {
                    continue;
                }

                container.Add(content);
                if (!IsValidTree(container))
                {
                    content.RemoveSelf();
                    continue;
                }

                block.Insert(EditCommands.ChildIndexForElementIndex(block, index), container);
                if (IsValidTree(block))
                {
                    target = container;
                    return true;
                }

                container.RemoveSelf();
                content.RemoveSelf();
            }
        }

        return false;
    }

    /// <summary>Заготовка названия нового рисунка — сразу видна и выделена для замены.</summary>
    public static string FigureTitlePlaceholder => Loc.T("Msg_FigureTitle");

    /// <summary>
    /// Вставляет рисунок: блок <c>fig</c> с названием и изображением в точное место вставки или после
    /// текущего блока (подпись «Рисунок N. Название» получается при публикации). false — сюда рисунок
    /// не поставить, тогда вызывающий может вставить изображение в строку.
    /// </summary>
    public bool InsertFigure(DitaNode image)
    {
        if (Document is null || CurrentNode is null || DitaCatalog.Default.Get("fig") is null)
        {
            return false;
        }

        // Заранее: если fig нигде не допустим, отмена и перерисовка не нужны.
        if (InsertionPlanner.PlaceBlock(CurrentNode, "fig", CurrentInsertPoint) is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_InsertFigure"));
        var figure = InsertionPlanner.InsertBlock(CurrentNode, "fig", CurrentInsertPoint);
        if (figure is null)
        {
            return false;
        }

        FillFigure(figure, image, CurrentNode);
        Changed(figure.FirstElement("title") ?? figure, figure.Parent);
        return true;
    }

    /// <summary>
    /// Можно ли вставить изображение без нумерации в текущее место — той же проверкой, что и
    /// <see cref="InsertUnnumberedImage"/>, но без изменения документа и без снимка отмены.
    /// Нужна до сохранения файла картинки: при отказе в проекте не должно оставаться лишнего файла.
    /// </summary>
    public bool CanInsertUnnumberedImage()
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        // Условие вставки в строку совпадает с InsertUnnumberedImage; при активной черте её нет.
        if (CurrentInsertPoint is null && FormattingAtCursor() is not null)
        {
            return true;
        }

        return TryPlanStandaloneImage(out _) || TryPlaceInlineBlock("image", out _, out _);
    }

    /// <summary>
    /// Вставляет изображение без нумерации: у курсора в тексте — в строку, иначе — прямым блочным
    /// <c>image</c> в выбранную точку вставки или после текущего блока; если контент-модель
    /// принимает только текстовый блок, он оборачивает картинку в него. false — места нет.
    /// </summary>
    public bool InsertUnnumberedImage(DitaNode image)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        // В строку — только когда курсор действительно в тексте (FormattingAtCursor() непуст);
        // иначе InsertInlineNode вернул бы true и для выбранного блока без курсора в тексте.
        // При выбранной черте вставка идёт только в её точный слот.
        if (CurrentInsertPoint is null && FormattingAtCursor() is not null && InsertInlineNode(image))
        {
            return true;
        }

        if (TryInsertStandaloneImage(image))
        {
            return true;
        }

        if (!TryPlaceInlineBlock("image", out var blockName, out var place))
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", "image"));
        var created = EditCommands.InsertInto(place.Parent, blockName, place.ElementIndex);
        if (created is null)
        {
            return false;
        }

        if (!TryAddInlineToBlock(created, image))
        {
            created.RemoveSelf();
            return false;
        }

        InheritFirstLine(CurrentNode, created);
        Changed(FirstEditable(created), created.Parent);
        return true;
    }

    /// <summary>
    /// Отдельный блок картинки без обёртки <c>p</c>: <c>image</c> прямо в body/section/ячейке/fig
    /// там, где его принимает контент-модель. false — в этом месте допустим только текстовый блок.
    /// </summary>
    private bool TryInsertStandaloneImage(DitaNode image)
    {
        if (!TryPlanStandaloneImage(out var place))
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Author_Insert0", "image"));
        place.Parent.Insert(EditCommands.ChildIndexForElementIndex(place.Parent, place.ElementIndex), image);
        if (!IsValidTree(image))
        {
            image.RemoveSelf();
            return false;
        }

        Changed(FirstEditable(image), image.Parent);
        return true;
    }

    /// <summary>План прямого блочного <c>image</c> без изменения документа — тот же, что у <see cref="TryInsertStandaloneImage"/>.</summary>
    private bool TryPlanStandaloneImage(out BlockPlacement place)
    {
        place = default;
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        if (CurrentInsertPoint is { } slot)
        {
            // Явная черта неприкосновенна: если её контейнер принимает только li/p/…,
            // сработает прежний путь с подходящим текстовым блоком, а не прыжок после списка.
            if (!DitaCatalog.Default.CanInsert(slot.Parent, "image", slot.Index))
            {
                return false;
            }

            place = new BlockPlacement(slot.Parent, slot.Index);
            return true;
        }

        if (InsertionPlanner.PlaceBlock(CurrentNode, "image") is { } planned &&
            DitaCatalog.Default.CanInsert(planned.Parent, "image", planned.ElementIndex))
        {
            place = planned;
            return true;
        }

        return false;
    }

    private void FillFigure(DitaNode figure, DitaNode image, DitaNode? anchor = null)
    {
        var title = figure.FirstElement("title");
        if (title is null)
        {
            title = DitaNode.Element("title");
            figure.Insert(0, title);
        }

        if (string.IsNullOrWhiteSpace(title.InnerText))
        {
            title.SetText(FigureTitlePlaceholder);
        }

        figure.Add(image);
        if (Document is not null && title.Name == "title")
        {
            ParagraphFormatting.WithDocumentDefault(Document, title,
                anchor is { Name: "p" or "title" } ? anchor : null);
        }
    }

    /// <summary>Таблица (table, simpletable…), в которой стоит курсор, или null.</summary>
    protected DitaNode? CurrentTable()
    {
        for (var node = CurrentNode; node is not null; node = node.Parent)
        {
            if (node.Name is "table" or "simpletable" or "properties" or "choicetable")
            {
                return node;
            }
        }

        return null;
    }

    public virtual bool SelectCurrentTable() => false;

    private DitaNode? CurrentCalsTable() => CurrentTable() is { Name: "table" } table ? table : null;

    /// <summary>Границы всей таблицы CALS: frame, rowsep и colsep (см. <see cref="CalsBorders"/>).</summary>
    public bool SetTableBorders(TableBorderMode mode)
    {
        if (Document is null || CurrentCalsTable() is not { } table)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_TableBorders"));
        CalsBorders.SetMode(table, mode);
        Changed(FirstEditable(table), table.Parent, table);
        return true;
    }

    /// <summary>Линия под строкой таблицы под курсором.</summary>
    public bool SetRowBorder(bool visible)
    {
        var row = CurrentNode;
        while (row is not null && row.Name != "row")
        {
            row = row.Parent;
        }

        if (Document is null || row is null || CurrentCalsTable() is not { } table)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_LineBelowRow"));
        CalsBorders.SetRowSeparator(row, visible);
        Changed(FirstEditable(row), table.Parent, table);
        return true;
    }

    /// <summary>Линия справа от столбца таблицы под курсором (колонка — по ячейке с курсором).</summary>
    public bool SetColumnBorder(bool visible)
    {
        var entry = CurrentNode;
        while (entry is not null && entry.Name != "entry")
        {
            entry = entry.Parent;
        }

        if (Document is null || entry is null || CurrentCalsTable() is not { } table || entry.Closest("tgroup") is not { } tgroup)
        {
            return false;
        }

        var column = CalsBorders.LastColumnOf(entry);
        if (column < 0)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_LineRightOfColumn"));
        CalsBorders.SetColumnSeparator(tgroup, column, visible);
        Changed(FirstEditable(entry), table.Parent, table);
        return true;
    }

    /// <summary>Удаляет таблицу под курсором целиком (один шаг отмены).</summary>
    public bool DeleteCurrentTable()
    {
        if (CurrentTable() is not { } table)
        {
            return false;
        }

        CurrentNode = table;
        return DeleteCurrent();
    }

    /// <summary>Рисунок или таблица, в которых стоит курсор (или сам выбранный рисунок/таблица).</summary>
    public DitaNode? CaptionedAtCursor()
    {
        var captioned = CurrentNode;
        while (captioned is not null && captioned.Name is not ("fig" or "table"))
        {
            captioned = captioned.Parent;
        }

        return captioned;
    }

    /// <summary>Наименование рисунка или таблицы под курсором (см. <see cref="IAuthorSurface.SetCaptionName"/>) — одна структурная правка.</summary>
    public bool SetCaptionName(string text)
    {
        if (Document is null || CaptionedAtCursor() is not { } captioned)
        {
            return false;
        }

        text = text.Trim();
        var title = captioned.FirstElement("title");
        if ((title?.InnerText ?? string.Empty) == text && (title is not null || text.Length == 0))
        {
            return true; // ничего не изменилось — правки и отмены нет
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_CaptionName"));
        var createdTitle = title is null;
        if (title is null)
        {
            title = DitaNode.Element("title");
            captioned.Insert(0, title);
        }

        // Пустой title — подпись «Таблица N» без наименования (номер сохраняется).
        title.SetText(text);
        if (createdTitle)
        {
            ParagraphFormatting.WithDocumentDefault(Document, title);
        }

        Changed(title, captioned.Parent, captioned);
        return true;
    }

    /// <summary>Подпись рисунка или таблицы: есть <c>title</c> — убрать, нет — добавить пустой (см. <see cref="IAuthorSurface.ToggleCaption"/>).</summary>
    public bool? ToggleCaption()
    {
        if (Document is null || CurrentNode is null)
        {
            return null;
        }

        var captioned = CurrentNode;
        while (captioned is not null && captioned.Name is not ("fig" or "table"))
        {
            captioned = captioned.Parent;
        }

        if (captioned is null)
        {
            return null;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(captioned.FirstElement("title") is null ? Loc.T("Msg_CaptionAdd") : Loc.T("Msg_CaptionRemove"));
        if (captioned.FirstElement("title") is { } existing)
        {
            var focus = FirstEditable(captioned);
            existing.RemoveSelf();
            Changed(focus, captioned.Parent, captioned);
            return false;
        }

        var title = DitaNode.Element("title");
        captioned.Insert(0, title);
        ParagraphFormatting.WithDocumentDefault(Document, title);
        Changed(title, captioned.Parent, captioned);
        return true;
    }

    /// <summary>
    /// «Оформить как рисунок»: изображение из абзаца под курсором выносится в блок <c>fig</c> с названием,
    /// который встаёт сразу после абзаца; пустой после этого абзац убирается. false — нечего оформлять
    /// (в блоке нет изображения, оно уже в <c>fig</c>) или <c>fig</c> здесь недопустим.
    /// </summary>
    public bool WrapImageAsFigure()
    {
        if (Document is null || CurrentNode is not { Parent: { } parent } paragraph ||
            paragraph.ElementChildren().FirstOrDefault(child => child.Name == "image") is not { } image ||
            parent.Name == "fig")
        {
            return false;
        }

        var index = parent.ElementChildren().TakeWhile(child => !ReferenceEquals(child, paragraph)).Count() + 1;
        if (!DitaCatalog.Default.CanInsert(parent, "fig", index))
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_MakeImageAFigure"));
        var figure = DitaCatalog.Default.CreateElement("fig");
        image.RemoveSelf();
        image.RemoveAttribute("placement");
        parent.Insert(parent.IndexOf(paragraph) + 1, figure);
        FillFigure(figure, image, paragraph);

        var empty = string.IsNullOrWhiteSpace(paragraph.InnerText) && !paragraph.ElementChildren().Any();
        if (empty)
        {
            paragraph.RemoveSelf();
        }

        Changed(figure.FirstElement("title") ?? figure, parent);
        return true;
    }

    private bool TryInsertInline(DitaNode current, string name)
    {
        if (name == "fn")
        {
            return false; // fn не может обойти окно сноски другим вызовом
        }

        var catalog = DitaCatalog.Default;
        if (catalog.Get(name) is not { Display: DisplayKind.Inline or DisplayKind.Empty } def ||
            catalog.Get(current.Name) is not { IsMixed: true } ||
            !catalog.CanInsert(current, name, current.ElementChildren().Count()))
        {
            return false;
        }

        var element = catalog.CreateElement(name);
        return def.IsMixed && element.Children.Count == 0
            ? InsertInlineElement(element, PlaceholderFor(def))
            : InsertInlineNode(element);
    }

    /// <summary>Заготовка текста нового фразового элемента — выделена, набор её заменяет.</summary>
    public static string PlaceholderFor(ElementDef def) => def.Name switch
    {
        _ when def.Description.Length is > 0 and <= 40 => def.Description,
        _ => Loc.T("Author_Text")
    };

    public bool DeleteCurrent()
    {
        if (Document is null || CurrentNode?.Parent is not { } parent)
        {
            return false;
        }

        BeforeStructuralEdit(Loc.T("Msg_Delete0", CurrentNode.Name));
        var focus = EditCommands.PreviousElement(CurrentNode) ?? parent;
        EditCommands.Delete(CurrentNode);
        CurrentNode = null;
        Changed(FirstEditable(focus), parent);
        return true;
    }

    /// <summary>Удаляет выделенные блоки (соседи одного родителя) одним шагом отмены.</summary>
    public bool DeleteBlocks(IReadOnlyList<DitaNode> nodes)
    {
        if (Document is null || nodes.Count == 0 || nodes[0].Parent is not { } parent)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_DeleteBlocks0", nodes.Count));
        var focus = EditCommands.PreviousElement(nodes[0]) ?? parent;
        foreach (var node in nodes)
        {
            EditCommands.Delete(node);
        }

        CurrentNode = null;
        Changed(FirstEditable(focus), parent);
        return true;
    }

    /// <summary>Вставляет блоки (копии из буфера) в <paramref name="parent"/> на позицию <paramref name="index"/> среди всех детей одним шагом отмены.
    /// <paramref name="pushUndo"/> — делать ли снимок отмены: вставка из Word уже сделала его один раз на всю операцию (текст + блоки).</summary>
    public bool InsertBlocks(DitaNode parent, int index, IReadOnlyList<DitaNode> blocks, bool pushUndo = true)
    {
        if (Document is null || blocks.Count == 0)
        {
            return false;
        }

        FlushPendingEdits();
        if (pushUndo)
        {
            BeforeStructuralEdit(Loc.T("Msg_PasteBlocks0", blocks.Count));
        }
        for (var i = 0; i < blocks.Count; i++)
        {
            parent.Insert(Math.Min(index + i, parent.Children.Count), blocks[i]);
        }

        InheritFirstLine(CurrentNode, blocks.ToArray());
        Changed(FirstEditable(blocks.FirstOrDefault(b => b.Kind == NodeKind.Element) ?? parent), parent, blocks.ToArray());
        return true;
    }

    /// <summary>
    /// Оборачивает диапазон детей <paramref name="parent"/> (индексы <paramref name="first"/>…<paramref name="last"/>) в новый элемент
    /// <paramref name="name"/> одним шагом отмены. Null — обернуть нельзя.
    /// </summary>
    public DitaNode? WrapBlocks(DitaNode parent, int first, int last, string name)
    {
        if (Document is null)
        {
            return null;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_WrapIn0", name));
        if (EditCommands.Wrap(parent, first, last, name) is not { } wrapper)
        {
            return null;
        }

        if (wrapper.Name is "p" or "title")
        {
            ParagraphFormatting.WithDocumentDefault(Document, wrapper,
                CurrentNode is { Name: "p" or "title" } ? CurrentNode : null);
        }

        Changed(FirstEditable(wrapper), parent, wrapper);
        return wrapper;
    }

    /// <summary>
    /// Переназначает выделенные соседние блоки в допустимый блочный тип одним снимком отмены.
    /// null — проверка не прошла: документ, история и <see cref="DitaDocument.IsDirty"/> не меняются.
    /// Непустой результат — новые/переназначенные блоки для выделения.
    /// </summary>
    public IReadOnlyList<DitaNode>? RetagBlocks(BlockSpan span, string targetName)
    {
        if (Document is null)
        {
            return null;
        }

        FlushPendingEdits();
        if (BlockRetag.Prepare(span, targetName) is not { } plan)
        {
            return null;
        }

        BeforeStructuralEdit(Loc.T("Msg_RetagBlocks0", targetName));
        var result = BlockRetag.Apply(Document, plan);
        Changed(FirstEditable(result[0]), plan.Span.Parent, result.ToArray());
        return result;
    }

    public bool MoveCurrent(bool up)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        BeforeStructuralEdit(up ? Loc.T("Msg_MoveUp") : Loc.T("Msg_MoveDown"));
        if (!(up ? EditCommands.MoveUp(CurrentNode) : EditCommands.MoveDown(CurrentNode)))
        {
            return false;
        }

        Changed(FirstEditable(CurrentNode), CurrentNode.Parent);
        return true;
    }

    public bool MergeCurrentCellRight() => MergeSelectedCells() ?? MergeCell(EditCommands.MergeTableCellRight, Loc.T("Msg_MergeCellsHorizontally"));

    public bool MergeCurrentCellDown() => MergeSelectedCells() ?? MergeCell(EditCommands.MergeTableCellDown, Loc.T("Msg_MergeCellsVertically"));

    public bool EditCurrentTable(TableOperation operation)
    {
        if (EditSelectedCells(operation) is { } handled)
        {
            return handled;
        }

        if (Document is null || CurrentNode is null || TableCommands.CellOf(CurrentNode) is not { } cell ||
            TableCommands.TableOf(cell) is not { Parent: { } holder } table)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(TableCommands.Describe(operation));
        if (TableCommands.Apply(cell, operation) is not { } focus)
        {
            return false;
        }

        CurrentNode = focus;
        Changed(FirstEditable(focus), holder, table);
        return true;
    }

    private bool MergeCell(Func<DitaNode, DitaNode?> merge, string description)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        BeforeStructuralEdit(description);
        if (merge(CurrentNode) is not { } merged)
        {
            return false;
        }

        CurrentNode = merged;
        Changed(FirstEditable(merged), merged.Parent, merged);
        return true;
    }

    /// <summary>Переключает фразовое оформление (см. <see cref="IAuthorSurface.ToggleCurrentInline"/>); в базе — только обёртка.</summary>
    public virtual bool ToggleCurrentInline(string element) => WrapCurrentInline(element);

    /// <summary>Оформление у курсора для кнопок панели; в базе — неизвестно.</summary>
    public virtual CaretFormatting? FormattingAtCursor() => null;

    /// <summary>Серые пометки у блока узла после изменения атрибутов извне; в базе — ничего (пометки рисует оболочка).</summary>
    public virtual void RefreshAttributeNotes(DitaNode node)
    {
    }

    public bool? ToggleCurrentOutputClass(string className)
    {
        if (Document is null || CurrentNode is null)
        {
            return null;
        }

        if (IsMultiCellSimpleSelection())
        {
            return null;
        }

        BeforeStructuralEdit(Loc.T("Msg_ChangeOutputFormatting"));
        var enabled = EditCommands.ToggleOutputClassToken(CurrentNode, className);
        Changed(FirstEditable(CurrentNode), CurrentNode.Parent, CurrentNode);
        return enabled;
    }

    /// <summary>
    /// Маркированный список у курсора: при активной черте — в её слот или выше планировщиком; курсор в пункте
    /// списка — подпункт (вложенный список) этого пункта, иначе обычный список после текущего блока.
    /// В подпункте сразу есть пустой пункт — можно печатать.
    /// </summary>
    public bool InsertBulletList()
    {
        if (Document is null || CurrentNode is not { } node)
        {
            return false;
        }

        // Активная черта: список ставится в её слот (или выше) планировщиком, а не подпунктом якорного пункта.
        if (CurrentInsertPoint is not null)
        {
            return InsertElement("ul");
        }

        if (BlockOperations.ListItemFor(node) is not { } item)
        {
            return InsertElement("ul");
        }

        var nestedName = item.Parent?.Name is "ol" ? "ol" : "ul";
        if (!DitaCatalog.Default.CanInsert(item, nestedName, DitaCatalog.ChildNames(item).Count))
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Menu_BulletedList"));
        var nested = EditCommands.Append(item, nestedName);
        if (nested is null)
        {
            return false;
        }

        // Первый пункт создаёт сам CreateElement (у списка он обязателен) — печатать уже можно.
        Changed(FirstEditable(item), item.Parent, item);
        return true;
    }

    /// <summary>
    /// Маркер маркированного списка, в котором стоит курсор: <paramref name="token"/> — класс marker-… на <c>ul</c>,
    /// null — снять свой маркер (вернётся обычный кружок). Прежний маркер снимается, новый ставится — одним шагом отмены.
    /// false — курсор не в маркированном списке.
    /// </summary>
    public bool SetListMarkerToken(string? token)
    {
        if (Document is null || CurrentNode is not { } node)
        {
            return false;
        }

        var list = node.Name == "ul" ? node : node.Ancestors().FirstOrDefault(n => n.Name == "ul");
        if (list?.Parent is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Menu_BulletedList"));
        var current = ListMarkers.For(list);
        if (current is not null)
        {
            EditCommands.ToggleOutputClassToken(list, current.Token);
        }

        if (token is not null && token != current?.Token)
        {
            EditCommands.ToggleOutputClassToken(list, token);
        }

        Changed(FirstEditable(node), list.Parent, list);
        return true;
    }

    /// <summary>
    /// Вид нумерации нумерованного списка, в котором стоит курсор: <paramref name="token"/> — класс number-… на <c>ol</c>,
    /// null — снять свой вид (вернётся обычная нумерация). Прежний вид снимается, новый ставится — одним шагом отмены.
    /// false — курсор не в нумерованном списке.
    /// </summary>
    public bool SetListNumberingToken(string? token)
    {
        if (Document is null || CurrentNode is not { } node)
        {
            return false;
        }

        var list = node.Name == "ol" ? node : node.Ancestors().FirstOrDefault(n => n.Name == "ol");
        if (list?.Parent is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Menu_NumberedList"));
        var current = ListNumberings.For(list);
        if (current is not null)
        {
            EditCommands.ToggleOutputClassToken(list, current.Token);
        }

        if (token is not null && token != current?.Token)
        {
            EditCommands.ToggleOutputClassToken(list, token);
        }

        Changed(FirstEditable(node), list.Parent, list);
        return true;
    }

    /// <summary>
    /// Нумерация абзаца под курсором: <paramref name="token"/> — «numbered» (по заголовкам) или «numbered-N» (уровень N),
    /// null — снять нумерацию. Прежний токен нумерации снимается, новый ставится — одним шагом отмены.
    /// false — курсор не в абзаце.
    /// </summary>
    public bool SetNumberedParagraphToken(string? token)
    {
        if (Document is null || CurrentNode is not { Name: "p" } node)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Menu_NumberedParagraph"));
        if (HeadingNumbering.TokenOf(node) is { } current)
        {
            EditCommands.ToggleOutputClassToken(node, current);
        }

        if (token is not null)
        {
            EditCommands.ToggleOutputClassToken(node, token);
        }

        Changed(FirstEditable(node), node.Parent, node);
        return true;
    }

    /// <summary>
    /// Оформление текущего блока (абзац, заголовок, ячейка): ставит класс группы
    /// <paramref name="prefix"/> вместо прежнего или снимает (null). Выравнивание ячейки CALS —
    /// стандартным @align.
    /// </summary>
    public bool SetCurrentBlockFormat(string prefix, string? token)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        // Несколько ячеек simpletable: блочное форматирование идёт через один CurrentNode и затронуло бы только первую.
        if (IsMultiCellSimpleSelection())
        {
            return false;
        }

        // Выделены ячейки CALS (прямоугольник): выравнивание — у всех сразу.
        if (prefix == TextFormatting.AlignPrefix && SelectedGridTarget() is { } selection && selection.Grid is CellGrid selectedGrid)
        {
            var cells = selectedGrid.CellsIn(selection.Range).Select(c => c.Entry).ToList();
            FlushPendingEdits();
            BeforeStructuralEdit(Loc.T("Msg_CellAlignment"));
            TableRanges.SetAlign(cells, TextFormatting.Alignments.FirstOrDefault(a => a.Token == token).Css);
            Changed(FirstEditable(cells[0]), selectedGrid.Table.Parent, selectedGrid.Table);
            ReselectCells(selectedGrid, selection.Range);
            return true;
        }

        var node = CurrentNode;
        if (prefix == PagePlacement.Prefix)
        {
            // Положение на листе — у всего блока: курсор в подписи рисунка или ячейке таблицы
            // ставит на лист рисунок или таблицу целиком.
            if (PagePlacement.PlaceableFor(node) is not { } block)
            {
                return false;
            }

            node = block;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_BlockFormatting"));
        if (prefix == PagePlacement.Prefix)
        {
            PagePlacement.Set(node, token);
        }
        else if (prefix == TextFormatting.AlignPrefix && node.Name == "entry")
        {
            var value = TextFormatting.Alignments.FirstOrDefault(a => a.Token == token).Css;
            if (value is null)
            {
                node.RemoveAttribute("align");
            }
            else
            {
                node.SetAttribute("align", value);
            }

            TextFormatting.SetToken(node, prefix, null);
        }
        else
        {
            TextFormatting.SetToken(node, prefix, token);
        }

        Changed(FirstEditable(node), node.Parent, node);
        return true;
    }

    /// <summary>Вертикальное выравнивание ячейки CALS: у выделенных ячеек — у всех сразу, иначе — у ячейки под курсором.
    /// Стандартный DITA-атрибут <c>@valign</c> (top, middle, bottom); null — снять (вернётся верх по умолчанию).</summary>
    public bool SetCellValign(string? valign)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        if (SelectedGridTarget() is { } selection && selection.Grid is CellGrid selectedGrid)
        {
            var cells = selectedGrid.CellsIn(selection.Range).Select(c => c.Entry).ToList();
            FlushPendingEdits();
            BeforeStructuralEdit(Loc.T("Msg_CellVerticalAlignment"));
            TableRanges.SetValign(cells, valign);
            Changed(FirstEditable(cells[0]), selectedGrid.Table.Parent, selectedGrid.Table);
            ReselectCells(selectedGrid, selection.Range);
            return true;
        }

        var cell = TableCommands.CellOf(CurrentNode);
        if (cell is not { Name: "entry" })
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_CellVerticalAlignment"));
        TableRanges.SetValign(new[] { cell }, valign);
        Changed(FirstEditable(CurrentNode), cell.Parent, cell);
        return true;
    }

    public bool SetBlockFormats(IReadOnlyList<(string Prefix, string? Token)> groups)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        if (IsMultiCellSimpleSelection())
        {
            return false;
        }

        var node = CurrentNode;
        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_ParagraphSettings"));
        foreach (var (prefix, token) in groups)
        {
            if (prefix == TextFormatting.AlignPrefix && node.Name == "entry")
            {
                // Выравнивание ячейки CALS — стандартным @align, а не классом.
                var value = TextFormatting.Alignments.FirstOrDefault(a => a.Token == token).Css;
                if (value is null)
                {
                    node.RemoveAttribute("align");
                }
                else
                {
                    node.SetAttribute("align", value);
                }

                TextFormatting.SetToken(node, prefix, null);
            }
            else
            {
                TextFormatting.SetToken(node, prefix, token);
            }
        }

        Changed(FirstEditable(node), node.Parent, node);
        return true;
    }

    public bool ApplyFirstLineIndentToAll()
    {
        if (Document is null)
        {
            return false;
        }

        FlushPendingEdits();
        var targets = ParagraphFormatting.FirstLineTargets(Document, ParagraphFormatting.FirstLine15Pt);
        if (targets.Count == 0)
        {
            return false;
        }

        BeforeStructuralEdit(Loc.T("Msg_FirstLineIndentAll"));
        ParagraphFormatting.ApplyFirstLineToAll(Document, ParagraphFormatting.FirstLine15Pt);
        var focus = CurrentNode is { } node &&
                    Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, node)) ? node : null;
        Changed(focus, null, Document.Root);
        return true;
    }

    public bool? ToggleCurrentRev()
    {
        if (Document is null || CurrentNode is null)
        {
            return null;
        }

        BeforeStructuralEdit(Loc.T("Msg_ChangeMarkRev"));
        var hasRev = !string.IsNullOrWhiteSpace(CurrentNode.GetAttribute("rev"));
        CurrentNode.SetAttribute("rev", hasRev ? null : "changed");
        Changed(FirstEditable(CurrentNode), CurrentNode.Parent, CurrentNode);
        return !hasRev;
    }

    public void MarkCurrentInserted() => Track(Loc.T("Msg_MarkAsInsertedTrackChanges"), TrackChanges.StatusNew);

    public void MarkCurrentChanged() => Track(Loc.T("Msg_MarkAsChangedTrackChanges"), TrackChanges.StatusChanged);

    public void MarkCurrentDeleted() => Track(Loc.T("Msg_MarkAsDeletedTrackChanges"), TrackChanges.StatusDeleted);

    /// <summary>Автор правок track changes — имя пользователя системы.</summary>
    public static string TrackAuthor => Environment.UserName;

    /// <summary>
    /// Пометка только выделенных слов блока (обёртка ph со status, tcauthor, tcdate). true — выделение было и помечено;
    /// false — выделения нет, помечается блок целиком. Оболочка без выделения текста ничего не делает.
    /// </summary>
    protected virtual bool TrackSelection(string description, string status) => false;

    /// <summary>Фразовый элемент с пометкой правки под курсором (самый глубокий); null — курсор не в помеченных словах.</summary>
    public virtual DitaNode? TrackedInlineAtCursor() => null;

    /// <summary>Правка под курсором: помеченные слова, иначе сам блок, если он помечен; null — правки здесь нет.</summary>
    public DitaNode? TrackedAtCursor() =>
        TrackedInlineAtCursor() ?? (CurrentNode is { } node && TrackChanges.IsTracked(node) ? node : null);

    private void Track(string description, string status)
    {
        if (Document is null || CurrentNode is null)
        {
            return;
        }

        FlushPendingEdits();
        if (TrackSelection(description, status))
        {
            return;
        }

        BeforeStructuralEdit(description);
        TrackChanges.Mark(CurrentNode, status, TrackAuthor);
        Changed(FirstEditable(CurrentNode), CurrentNode.Parent, CurrentNode);
    }

    public void AcceptCurrentTrackedChange() => ResolveTracked(accept: true);

    public void RejectCurrentTrackedChange() => ResolveTracked(accept: false);

    private void ResolveTracked(bool accept)
    {
        FlushPendingEdits();
        if (Document is null || CurrentNode is not { } current || TrackedAtCursor() is not { } node)
        {
            return;
        }

        BeforeStructuralEdit(Loc.T(accept ? "Msg_AcceptChangeTrackChanges" : "Msg_RejectChangeTrackChanges"));
        if (!ReferenceEquals(node, current))
        {
            // Помеченные слова внутри блока: блок остаётся, перестраивается его текст.
            if (accept)
            {
                TrackChanges.Accept(node);
            }
            else
            {
                TrackChanges.Reject(node);
            }

            Changed(FirstEditable(current), current.Parent, current);
            return;
        }

        var removes = accept ? TrackChanges.IsDeleted(node) : TrackChanges.IsInserted(node);
        var parent = node.Parent;
        if (accept)
        {
            TrackChanges.Accept(node);
        }
        else
        {
            TrackChanges.Reject(node);
        }

        Changed(removes ? null : FirstEditable(node), parent, node);
    }
}
