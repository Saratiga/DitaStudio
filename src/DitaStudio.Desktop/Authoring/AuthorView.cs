using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Presentation.Services;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Authoring;

/// <summary>
/// Режим «Автор» Avalonia-оболочки: документ показывается как оформленный текст, каждая
/// правка сразу попадает в дерево DITA, структурные операции проверяются по контент-модели.
/// Порт WPF AuthorView: блоки — <see cref="BlockEditor"/>, контейнеры, списки, таблицы и
/// плашки строятся так же; модельные операции — общие (<see cref="AuthorSurfaceBase"/>).
/// Цвета берутся из ресурсов темы привязкой — переключение темы не требует перестройки.
/// </summary>
public sealed partial class AuthorView : UserControl
{
    private readonly StackPanel _panel = new() { Margin = new Thickness(24, 18, 24, 120) };
    private readonly ScrollViewer _scroll;

    // Область «Сноски» внизу топика — быстрое редактирование; то же окно открывается по щелчку плашки
    // и командой. Текст правится здесь, а не литералом-заглушкой; в строке — плашка с номером.
    private readonly StackPanel _footnotes = new() { Margin = new Thickness(0, 28, 0, 0) };
    private List<DitaNode> _shownFootnotes = new();

    // Корень: прокрутка с блоками и всплывающие подсказки (им нужно место в дереве — ресурсы темы).
    private readonly Panel _root = new();
    private readonly Dictionary<DitaNode, BlockEditor> _editors = new();
    private readonly List<BlockEditor> _order = new();
    private readonly Dictionary<DitaNode, Control> _views = new();
    private readonly Dictionary<Control, DitaNode> _viewNodes = new();

    // Панели детей простых контейнеров (body, section…): их можно сверять поэлементно.
    private readonly Dictionary<DitaNode, StackPanel> _childPanels = new();

    private DitaNode? _current;
    private int _selectionNotificationDepth;
    private BlockEditor? _activeEditor;
    private Border? _currentBorder;
    private IDisposable? _currentBorderBinding;

    // Последнее обработанное (сообщённое) значение корневого заголовка топика — единый учёт смены заголовка.
    private string? _handledRootTitle;

    public AuthorView()
    {
        InitializeBlockSelection();
        // Esc выключает кисть маркера раньше редактора блока (тот ловит Esc сам).
        AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) =>
        {
            if (_markerPen && e.Key == Avalonia.Input.Key.Escape)
            {
                e.Handled = true;
                StopMarkerPen();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _scroll = new ScrollViewer
        {
            Content = _panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _root.Children.Add(_scroll);
        _scroll.AddHandler(PointerPressedEvent, OnScrollPointerPressed, RoutingStrategies.Bubble, handledEventsToo: false);
        _scroll.AddHandler(PointerMovedEvent, (_, e) =>
        {
            var inMargin = e.GetPosition(_panel).X < 0 && e.GetPosition(_panel).Y >= 0;
            if (inMargin != ReferenceEquals(_scroll.Cursor, MarginCursor))
            {
                _scroll.Cursor = inMargin ? MarginCursor : null;
                ToolTip.SetTip(_scroll, inMargin ? Loc.T("Author_MarginSelectsBlock") : null);
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        // Любой щелчок в «Авторе» (до того, как блок откроет своё меню), прокрутка и уход из окна закрывают открытое контекстное меню.
        AddHandler(PointerPressedEvent, (_, _) => AuthorMenus.Close(), RoutingStrategies.Tunnel, handledEventsToo: true);
        _scroll.AddHandler(PointerWheelChangedEvent, (_, _) => AuthorMenus.Close(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                window.Deactivated -= OnWindowDeactivated;
                window.Deactivated += OnWindowDeactivated;
            }
        };
        Content = _root;
        Focusable = true;
        Themed(this, BackgroundProperty, "Surface");
        Surface = new AuthorViewSurface(this);
    }

    private static void OnWindowDeactivated(object? sender, EventArgs e) => AuthorMenus.Close();

    public DitaDocument? Document { get; private set; }

    /// <summary>Проект документа — для разрешения текста ключей в подписях плашек. Выставляет DocumentView.</summary>
    public DitaProject? Project { get; set; }

    /// <summary>Операции «Автора» для общих ViewModel'ей (IAuthorSurface).</summary>
    public AuthorSurfaceBase Surface { get; }

    /// <summary>Проверка орфографии, передаваемая редакторам блоков (в тестах — с личным словарём во временном файле).</summary>
    public SpellChecker Spelling { get; set; } = SpellChecker.Default;

    public Labels Labels { get; set; } = Labels.For(Loc.Instance.Language);

    /// <summary>Элемент, в котором сейчас находится курсор.</summary>
    public DitaNode? CurrentNode
    {
        get => _current;
        set
        {
            if (ReferenceEquals(_current, value))
            {
                return;
            }

            _current = value;
            NotifySelectionChanged();
        }
    }

    private void NotifySelectionChanged()
    {
        if (_selectionNotificationDepth == 0)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Технические изменения выделения внутри одной операции (перестройка таблицы, возврат подсветки)
    /// не должны пересоздавать панель «Атрибуты» и закрывать её раскрытый список продуктов.
    /// </summary>
    internal void WithoutSelectionNotifications(Action action)
    {
        _selectionNotificationDepth++;
        try
        {
            action();
        }
        finally
        {
            _selectionNotificationDepth--;
        }
    }

    public event EventHandler? SelectionChanged;

    /// <summary>Документ изменён (для отметки «не сохранено»).</summary>
    public event EventHandler? DocumentModified;

    /// <summary>Фокус ушёл из заголовка (title) корневого топика, и текст заголовка был изменён.</summary>
    public event EventHandler? RootTitleCommitted;

    /// <summary>Сообщение для строки состояния (скопировано, вставлено, вставить нельзя).</summary>
    public event EventHandler<string>? StatusRequested;

    /// <summary>Правка текста в блоке (отправитель — <see cref="BlockEditor"/>), до записи в модель: оболочка группирует ввод для отмены.</summary>
    public event EventHandler<TextChange>? TextChanging;

    /// <summary>Просьба сохранить состояние для отмены перед структурной операцией.</summary>
    public event EventHandler<string>? BeforeStructuralEdit;

    /// <summary>Меню правой кнопки у блока строится — можно добавить свои пункты.</summary>
    public event Action<BlockEditor, List<Control>>? ContextMenuBuilding;

    /// <summary>Курсор сдвинулся в тексте — кнопки оформления на панели показывают оформление под ним.</summary>
    public event EventHandler? CaretFormattingChanged;

    /// <summary>Оформление у курсора активного редактора; null — курсора в тексте нет.</summary>
    public CaretFormatting? CurrentFormatting() =>
        _activeEditor is { } editor && editor.GetVisualRoot() is not null && editor.Node is { } block
            ? CaretFormatting.Of(editor.FormattingAtCaret(), block)
            : null;

    /// <summary>Редакторы блоков в порядке документа (для тестов и переходов).</summary>
    public IReadOnlyList<BlockEditor> Editors => _order;

    /// <summary>Редактор узла (первый участок, если текст узла разбит вложенными блоками).</summary>
    public BlockEditor? EditorFor(DitaNode node) => _editors.TryGetValue(node, out var editor) ? editor : null;

    /// <summary>Редактор, в котором последним был курсор, если он относится к узлу, иначе — первый редактор узла.</summary>
    /// <summary>Отрисованный блок узла (рамка, строка текста) или null.</summary>
    public Control? ViewFor(DitaNode node)
    {
        if (!_views.TryGetValue(node, out var view))
        {
            return null;
        }

        // Пометки над блоком (отдельный лист, атрибуты) — обёртка вокруг самого блока: наружу отдаётся блок.
        while (view is StackPanel { Tag: ViewWrapperTag } wrapper && wrapper.Children.Count > 0)
        {
            view = wrapper.Children[^1];
        }

        return view;
    }

    private const string ViewWrapperTag = "view-wrapper";

    public BlockEditor? ActiveEditorFor(DitaNode node) =>
        _activeEditor is { } active && ReferenceEquals(active.Node, node) && _order.Contains(active) ? active : EditorFor(node);

    // ---------------------------------------------------------------- загрузка

    public void Load(DitaDocument document)
    {
        Document = document;
        _handledRootTitle = document.Root.FirstElement("title") is { } title ? NormalizedTitle(title) : null;
        Rebuild();
    }

    public void Rebuild(DitaNode? focusNode = null, int caretOffset = 0)
    {
        _editors.Clear();
        _order.Clear();
        _views.Clear();
        _viewNodes.Clear();
        _childPanels.Clear();
        _activeEditor = null;
        ClearInsertPoint();
        _panel.Children.Clear();
        _shownFootnotes = new List<DitaNode>();
        ClearHighlight();

        if (Document is null)
        {
            return;
        }

        if (BuildNode(Document.Root, 0) is { } root)
        {
            _panel.Children.Add(root);
        }

        FocusAfterRebuild(focusNode, caretOffset);
    }

    private void FocusAfterRebuild(DitaNode? focusNode, int caretOffset)
    {
        RefreshFootnotes();
        RefreshCaptionBadges();
        if (focusNode is not null && _editors.TryGetValue(focusNode, out var editor))
        {
            CurrentNode = focusNode;
            // Если за это время выделили блоки целиком (вставка, «Обернуть в…»), фокус в текст не забирается — иначе выделение сразу бы снялось.
            Dispatcher.UIThread.Post(() =>
            {
                if (_outlines.Count == 0 && _cellTable is null)
                {
                    editor.FocusEditor(caretOffset);
                }
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// После правки детей <paramref name="parent"/>: пересобираются только блоки из
    /// <paramref name="changed"/> и новые, остальные представления остаются как есть (Enter в
    /// топике из сотен абзацев не перерисовывает их все). Списки, смешанное содержимое и
    /// таблицы перестраиваются целиком — см. <see cref="RebuildAround"/>.
    /// </summary>
    public void RefreshChildren(DitaNode parent, IEnumerable<DitaNode> changed, DitaNode? focusNode, int caretOffset = 0)
    {
        if (!_childPanels.TryGetValue(parent, out var stack) || stack.Parent is null)
        {
            RebuildAround(parent, focusNode, caretOffset);
            return;
        }

        // Убираются представления изменённых детей и детей, которых больше нет у родителя.
        var rebuild = new HashSet<DitaNode>(changed, ReferenceEqualityComparer.Instance);
        foreach (var control in stack.Children.ToList())
        {
            if (_viewNodes.TryGetValue(control, out var node) && (rebuild.Contains(node) || !ReferenceEquals(node.Parent, parent)))
            {
                stack.Children.Remove(control);
                ForgetViews(node);
            }
        }

        var index = stack.Children.TakeWhile(c => !_viewNodes.ContainsKey(c)).Count();
        foreach (var child in parent.Children)
        {
            var view = _views.TryGetValue(child, out var existing) ? existing : BuildNode(child, 0);
            if (view is null)
            {
                continue;
            }

            var at = stack.Children.IndexOf(view);
            if (at < 0)
            {
                stack.Children.Insert(index, view);
            }
            else if (at != index)
            {
                stack.Children.Move(at, index);
            }

            index++;
        }

        AfterPartialRebuild(focusNode, caretOffset);
    }

    /// <summary>
    /// Область «Сноски»: перестраивается, если сноски документа (набор или порядок) изменились —
    /// после записи абзаца, структурной правки, отмены.
    /// </summary>
    public void RefreshFootnotes()
    {
        if (Document is null)
        {
            return;
        }

        var notes = Document.Root.Descendants().Where(n => n.Kind == NodeKind.Element && n.Name == "fn").ToList();
        if (notes.Count == _shownFootnotes.Count && notes.Zip(_shownFootnotes).All(pair => ReferenceEquals(pair.First, pair.Second)))
        {
            return;
        }

        foreach (var old in _shownFootnotes)
        {
            if (_editors.Remove(old, out var editor))
            {
                _order.Remove(editor);
            }

            ForgetViews(old);
        }

        _footnotes.Children.Clear();
        _panel.Children.Remove(_footnotes);
        _shownFootnotes = notes;
        if (notes.Count > 0)
        {
            var rule = new Border { Height = 1, Width = 180, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            Themed(rule, Border.BackgroundProperty, "Line");
            var header = new TextBlock { Text = Loc.T("Author_Footnotes"), FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
            Themed(header, TextBlock.ForegroundProperty, "TextMuted");
            _footnotes.Children.Add(rule);
            _footnotes.Children.Add(header);
            for (var i = 0; i < notes.Count; i++)
            {
                var number = new TextBlock { Text = $"{i + 1}.", Margin = new Thickness(0, 5, 6, 0), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
                Themed(number, TextBlock.ForegroundProperty, "EditorChipText");
                var view = BuildNode(notes[i], 0) ?? new Panel();
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*") };
                Grid.SetColumn(view, 1);
                row.Children.Add(number);
                row.Children.Add(view);
                _footnotes.Children.Add(row);
            }

            _panel.Children.Add(_footnotes);
        }

        // Номера на плашках сносок в тексте — по новому порядку.
        foreach (var editor in _order)
        {
            editor.TextArea.TextView.Redraw();
        }
    }

    /// <summary>Курсор — в текст сноски в области «Сноски» (весь текст выделен, если нужно).</summary>
    public void FocusFootnote(DitaNode fn, bool selectAll)
    {
        RefreshFootnotes();
        if (!_editors.TryGetValue(fn, out var editor))
        {
            return;
        }

        CurrentNode = fn;
        Dispatcher.UIThread.Post(() =>
        {
            editor.FocusEditor(0);
            if (selectAll)
            {
                editor.SelectAll();
            }
        }, DispatcherPriority.Background);
    }

    private void ForgetViews(DitaNode root)
    {
        foreach (var node in root.DescendantsAndSelf())
        {
            if (_views.Remove(node, out var view))
            {
                _viewNodes.Remove(view);
            }

            _childPanels.Remove(node);
        }
    }

    private void AfterPartialRebuild(DitaNode? focusNode, int caretOffset)
    {
        if (_currentBorder is not null && _currentBorder.GetVisualRoot() is null)
        {
            ClearHighlight();
        }

        // Порядок редакторов — по документу; редакторы убранных блоков ушли вместе с ними.
        _order.Clear();
        _order.AddRange(_panel.GetLogicalDescendants().OfType<BlockEditor>());
        _editors.Clear();
        foreach (var editor in _order)
        {
            _editors.TryAdd(editor.Node, editor);
        }

        if (_activeEditor is not null && !_order.Contains(_activeEditor))
        {
            _activeEditor = null;
        }

        FocusAfterRebuild(focusNode, caretOffset);
    }

    /// <summary>
    /// Перестраивает только ближайший к <paramref name="changed"/> показанный контейнер —
    /// Enter, Backspace и Tab в большом документе не перерисовывают весь топик. Если такого
    /// контейнера нет, перестраивается всё.
    /// </summary>
    public void RebuildAround(DitaNode changed, DitaNode? focusNode, int caretOffset = 0)
    {
        var target = changed;
        while (target is not null && !(_views.TryGetValue(target, out var shown) && shown.Parent is not null && target.Parent is not null))
        {
            target = target.Parent;
        }

        if (target is null || !_views.TryGetValue(target, out var old) || !Detach(old))
        {
            Rebuild(focusNode, caretOffset);
            return;
        }

        ForgetViews(target);
        var fresh = BuildNode(target, 0) ?? new Panel();
        _replaceSlot!(fresh);
        _replaceSlot = null;
        AfterPartialRebuild(focusNode, caretOffset);
    }

    private Action<Control>? _replaceSlot;

    /// <summary>Вынимает представление из родителя и запоминает, как вставить замену на то же место.</summary>
    private bool Detach(Control old)
    {
        switch (old.Parent)
        {
            case Panel panel:
            {
                var index = panel.Children.IndexOf(old);
                var (row, column, rowSpan, columnSpan) = (Grid.GetRow(old), Grid.GetColumn(old), Grid.GetRowSpan(old), Grid.GetColumnSpan(old));
                panel.Children.RemoveAt(index);
                _replaceSlot = fresh =>
                {
                    Grid.SetRow(fresh, row);
                    Grid.SetColumn(fresh, column);
                    Grid.SetRowSpan(fresh, rowSpan);
                    Grid.SetColumnSpan(fresh, columnSpan);
                    panel.Children.Insert(index, fresh);
                };
                return true;
            }

            case Decorator decorator:
                decorator.Child = null;
                _replaceSlot = fresh => decorator.Child = fresh;
                return true;

            case ContentControl content:
                content.Content = null;
                _replaceSlot = fresh => content.Content = fresh;
                return true;

            default:
                return false;
        }
    }

    /// <summary>Сохраняет незаписанные правки всех редакторов блоков в модель.</summary>
    public void FlushPendingEdits()
    {
        // Копия: запись абзаца может перестроить область «Сноски», а с ней и список редакторов.
        foreach (var editor in _order.ToList())
        {
            editor.Flush();
        }
    }

    /// <summary>Фиксирует правку заголовка и сообщает о ней один раз на каждое завершённое изменение.</summary>
    public void CommitTitleIfChanged()
    {
        if (Document is null) return;
        FlushPendingEdits();
        // Узел заголовка разрешается заново: после правки исходного кода Document.Root заменяется
        // новым деревом, и прежний снимок узла остался бы оторванным от модели.
        var node = Document.Root.FirstElement("title");
        if (node is null || _handledRootTitle is null) return;
        var current = NormalizedTitle(node);
        if (current == _handledRootTitle) return;
        _handledRootTitle = current;
        RootTitleCommitted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Записывает несохранённый текст блоков в модель для «живого» предпросмотра, не закрывая правку (см. <see cref="BlockEditor.FlushForPreview"/>).</summary>
    public void FlushForPreview()
    {
        foreach (var editor in _order.ToList())
        {
            editor.FlushForPreview();
        }
    }

    /// <summary>Ставит курсор в редактор узла; false — у узла нет своего редактора.</summary>
    public bool FocusNode(DitaNode node)
    {
        if (!_editors.TryGetValue(node, out var editor))
        {
            return false;
        }

        CurrentNode = node;
        editor.FocusEditor();
        editor.BringIntoView();
        return true;
    }

    /// <summary>Есть ли в «Автора» место для элемента: свой текст, текст внутри, текст вокруг (фраза) или рамка блока.</summary>
    public bool CanReveal(DitaNode node) => RevealTarget(node) is not null;

    private (BlockEditor? Editor, DitaNode? Block)? RevealTarget(DitaNode node)
    {
        if (_editors.TryGetValue(node, out var own))
        {
            return (own, null);
        }

        // Фраза (ссылка, картинка, пустой ph) — в тексте ближайшего блока.
        for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (_editors.TryGetValue(ancestor, out var around))
            {
                return (around, null);
            }

            if (_views.ContainsKey(ancestor))
            {
                break;
            }
        }

        // Контейнер (раздел, таблица, список) — первый текст внутри; без текста — рамка блока.
        if (node.Descendants().FirstOrDefault(n => _editors.ContainsKey(n)) is { } inner)
        {
            return (_editors[inner], node);
        }

        return FindBlockBorder(node) is not null ? (null, node) : null;
    }

    /// <summary>
    /// Показывает элемент в «Авторе», чтобы его можно было исправить (двойной щелчок по строке «Проверки»): курсор — в его текст (у фразы —
    /// на её место в тексте блока, у контейнера — в первый текст внутри), у блока без текста — выделение рамкой. false — элемента не видно.
    /// </summary>
    public bool RevealNode(DitaNode node)
    {
        if (RevealTarget(node) is not var (editor, block))
        {
            return false;
        }

        if (editor is not null)
        {
            CurrentNode = editor.Node;
            var extent = ReferenceEquals(editor.Node, node) ? null : editor.Content.ExtentOf(node) ?? ChipExtent(editor, node);
            editor.FocusEditor(extent?.Start ?? 0);
            if (extent is { } span)
            {
                editor.Select(span.Start, span.Length);
            }

            editor.BringIntoView();
            Dispatcher.UIThread.Post(editor.ScrollCaretIntoView, DispatcherPriority.Loaded);
            return true;
        }

        if (block is not null && FindBlockBorder(block) is { } border)
        {
            SelectBlock(border, block);
            border.BringIntoView();
            return true;
        }

        return false;
    }

    private static (int Start, int Length)? ChipExtent(BlockEditor editor, DitaNode node)
    {
        for (var i = 0; i < editor.Content.Length; i++)
        {
            if (editor.Content.ChipAt(i) is { } chip && (ReferenceEquals(chip, node) || chip.Descendants().Contains(node)))
            {
                return (i, 1);
            }
        }

        return null;
    }

    private void Modified()
    {
        if (Document is not null)
        {
            Document.IsDirty = true;
        }

        DocumentModified?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- тема

    /// <summary>Привязывает свойство к ресурсу темы (обновляется при переключении темы).</summary>
    private static IDisposable Themed(StyledElement target, AvaloniaProperty property, string key) =>
        target.Bind(property, target.GetResourceObservable(key));

    // ---------------------------------------------------------------- выделение блока

    private void AttachSelection(Border border, DitaNode node)
    {
        border.Tag = node;
        border.AddHandler(PointerPressedEvent, (_, e) =>
        {
            // Щелчок по самой рамке, подписи или плашке (не внутри редактора — тот помечает
            // событие обработанным) выбирает элемент, как щелчок по рамке в WPF-версии.
            var owner = (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true);
            while (owner is not null && owner.Tag is not DitaNode)
            {
                owner = owner.FindAncestorOfType<Border>();
            }

            if (ReferenceEquals(owner, border))
            {
                // Блок целиком выделяет щелчок по левой полосе рамки, по подписи элемента и по полю слева от текста (см.
                // OnScrollPointerPressed). Промах мимо текста по пустым полям текстового блока — не выделение, а курсор в ближайшее
                // место текста; пустое место ячейки с абзацами — черта между ними.
                if (e.GetCurrentPoint(border).Properties.IsLeftButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) &&
                    e.Source is Border or Panel && e.GetPosition(border).X > border.BorderThickness.Left + SelectStripWidth)
                {
                    if (OwnEditor(border) is { } own)
                    {
                        PlaceCaretNear(own, e.GetPosition(own));
                        e.Handled = true;
                        return;
                    }

                    if (e.ClickCount == 1 && node.Name is "entry" or "stentry" && PlaceInsertPointAt(e.GetPosition(_panel)))
                    {
                        e.Handled = true;
                        return;
                    }
                }

                SelectBlock(border, node);
                e.Handled = true;
            }
        });
    }

    private static readonly Cursor MarginCursor = new(StandardCursorType.Hand);

    /// <summary>Ширина полосы у левого края рамки блока, щелчок по которой выделяет блок целиком.</summary>
    private const double SelectStripWidth = 6;

    /// <summary>Выделяет блок рамкой целиком: он забирает клавиатуру, Delete и Backspace удаляют его, Esc снимает выделение.</summary>
    private void SelectBlock(Border border, DitaNode node)
    {
        CurrentNode = node;
        HighlightBorder(border);
        SelectOutline(border);
        Focus();
    }

    /// <summary>Редактор текста самого блока рамки (не вложенного блока); null — у рамки нет своего текста.</summary>
    private static BlockEditor? OwnEditor(Border border)
    {
        foreach (var editor in border.GetLogicalDescendants().OfType<BlockEditor>())
        {
            var tagged = editor.FindAncestorOfType<Border>();
            while (tagged is not null && tagged.Tag is not DitaNode)
            {
                tagged = tagged.FindAncestorOfType<Border>();
            }

            if (ReferenceEquals(tagged, border))
            {
                return editor;
            }
        }

        return null;
    }

    /// <summary>Курсор в ближайшее к точке место текста редактора (точка может быть чуть выше, ниже или сбоку от текста).</summary>
    private static void PlaceCaretNear(BlockEditor editor, Point point)
    {
        var view = editor.TextArea.TextView;
        var clamped = new Point(Math.Clamp(point.X, 0, Math.Max(0, editor.Bounds.Width - 1)), Math.Clamp(point.Y, 1, Math.Max(1, editor.Bounds.Height - 1)));
        var offset = editor.GetPositionFromPoint(clamped) is { } position
            ? editor.Document.GetOffset(position.Location)
            : point.Y < editor.Bounds.Height / 2 ? 0 : editor.PlainTextLength;
        editor.FocusEditor(offset);
        // Фокус по щелчку окно ставит уже после обработчиков нажатия (на ближайший фокусируемый предок) — курсор возвращается в текст следом.
        Dispatcher.UIThread.Post(() => editor.FocusEditor(offset), DispatcherPriority.Input);
        view.InvalidateVisual();
    }

    /// <summary>
    /// Поле слева от текста (как полоса выделения в Word): щелчок выделяет блок на этой высоте целиком, повторный щелчок по уже выделенному
    /// блоку — его родителя (раздел, список, заметку). Shift+щелчок — диапазон блоков от выделенного до этого.
    /// </summary>
    private bool SelectFromMargin(Point point, bool extend)
    {
        Border? best = null;
        DitaNode? bestNode = null;
        foreach (var border in _panel.GetVisualDescendants().OfType<Border>())
        {
            if (border.Tag is not DitaNode node || node.Name is "entry" or "stentry" or "row" or "strow" || border.GetVisualRoot() is null ||
                border.TranslatePoint(new Point(0, 0), _panel) is not { } origin)
            {
                continue;
            }

            var bounds = new Rect(origin, border.Bounds.Size);
            if (point.Y < bounds.Top || point.Y > bounds.Bottom || bounds.Height <= 0)
            {
                continue;
            }

            // Самый вложенный блок на этой высоте (абзац, а не раздел вокруг него).
            if (best is null || bounds.Height < best.Bounds.Height - 0.5)
            {
                best = border;
                bestNode = node;
            }
        }

        if (best is null || bestNode is null)
        {
            return false;
        }

        if (extend && SelectedBlocks.FirstOrDefault() is { } anchor && !ReferenceEquals(anchor, bestNode) &&
            DitaStudio.Core.Editing.BlockRanges.Between(anchor, bestNode) is { } span && SelectSpan(span, focus: true))
        {
            return true;
        }

        // Повторный щелчок по выделенному блоку — выделить родителя (кроме тела топика и самого топика).
        if (SelectedBlocks.Count == 1 && ReferenceEquals(SelectedBlocks[0], bestNode) && bestNode.Parent is { } parent &&
            DitaStudio.Core.Schema.DitaCatalog.Default.Get(parent.Name) is { IsTopicType: false } && parent.Name is not ("body" or "conbody" or "taskbody" or "refbody" or "troublebody") &&
            FindBlockBorder(parent) is { } parentBorder)
        {
            SelectBlock(parentBorder, parent);
            return true;
        }

        SelectBlock(best, bestNode);
        return true;
    }

    private void HighlightEditor(BlockEditor editor)
    {
        var border = editor.FindAncestorOfType<Border>();
        while (border is not null && border.Tag is not DitaNode)
        {
            border = border.FindAncestorOfType<Border>();
        }

        if (border is not null)
        {
            HighlightBorder(border);
        }
    }

    private void HighlightBorder(Border border)
    {
        if (ReferenceEquals(_currentBorder, border))
        {
            return;
        }

        // Подсвечиваются только строки текстовых блоков (левая полоса), как в WPF-версии.
        if (border.BorderThickness.Left < 2 || border.BorderThickness.Top != 0)
        {
            return;
        }

        ClearHighlight();
        _currentBorderBinding = Themed(border, Border.BorderBrushProperty, "Accent");
        _currentBorder = border;
    }

    // ---------------------------------------------------------------- кисть маркера

    private bool _markerPen;
    private string? _markerPenToken;

    /// <summary>Режим кисти: выделение текста мышью сразу закрашивается выбранным цветом (null — «ластик»), пока не нажат Esc.</summary>
    public bool MarkerPenActive => _markerPen;

    public string? MarkerPenToken => _markerPenToken;

    /// <summary>Есть ли выделенный текст в блоке, где стоит курсор.</summary>
    public bool HasTextSelection => _activeEditor is { } editor && _order.Contains(editor) && !editor.TextArea.Selection.IsEmpty;

    public bool StartMarkerPen(string? token)
    {
        _markerPen = true;
        _markerPenToken = token;
        NotifySelectionChanged(); // панель инструментов обновляет вид кнопки
        return true;
    }

    public void StopMarkerPen()
    {
        if (!_markerPen)
        {
            return;
        }

        _markerPen = false;
        _markerPenToken = null;
        NotifySelectionChanged();
    }

    private void OnMouseSelectionFinished(BlockEditor editor)
    {
        if (!_markerPen || editor.TextArea.Selection.IsEmpty || !_order.Contains(editor))
        {
            return;
        }

        _activeEditor = editor;
        CurrentNode = editor.Node;
        Surface.ApplyTextFormat(TextFormatting.MarkPrefix, _markerPenToken);
    }

    private void ClearHighlight()
    {
        ClearOutline();
        ClearCellSelection();
        _currentBorderBinding?.Dispose();
        _currentBorderBinding = null;
        if (_currentBorder is not null)
        {
            _currentBorder.BorderBrush = Brushes.Transparent;
        }

        _currentBorder = null;
    }

    /// <summary>Модельные операции «Автора» поверх этого представления.</summary>
    private sealed class AuthorViewSurface : AuthorSurfaceBase
    {
        private readonly AuthorView _view;

        public AuthorViewSurface(AuthorView view)
        {
            _view = view;
        }

        public override DitaDocument? Document => _view.Document;

        public override DitaNode? CurrentNode
        {
            get => _view.CurrentNode;
            protected set => _view.CurrentNode = value;
        }

        public override bool SelectCurrentTable()
        {
            if (CurrentTable() is not { } table || _view.ViewFor(table) is not { } view ||
                (view as Border ?? view.GetLogicalDescendants().OfType<Border>().FirstOrDefault(b => ReferenceEquals(b.Tag, table))) is not { } border)
            {
                return false;
            }

            _view.SelectTableOutline(border, table);
            return true;
        }

        protected override void BeforeStructuralEdit(string description) => _view.BeforeStructuralEdit?.Invoke(_view, description);

        public override InsertPoint? CurrentInsertPoint => _view.CurrentInsertPoint;

        protected override void AfterStructuralEdit(DitaNode? focus, DitaNode? parent, IReadOnlyList<DitaNode> changed)
        {
            _view.ClearInsertPoint();
            _view.DocumentModified?.Invoke(_view, EventArgs.Empty);
            var top = parent;
            while (top?.Parent is not null)
            {
                top = top.Parent;
            }

            if (parent is null || !ReferenceEquals(top, _view.Document?.Root))
            {
                _view.Rebuild(focus, 0);
            }
            else
            {
                _view.RefreshChildren(parent, changed, focus);
            }
        }

        public override void FlushPendingEdits() => _view.FlushPendingEdits();

        public override CaretFormatting? FormattingAtCursor() => _view.CurrentFormatting();

        public override bool ToggleCurrentInline(string element)
        {
            if (CurrentNode is null || IsMultiCellSelection() || _view.ActiveEditorFor(CurrentNode) is not { } editor || editor.ToggleMode(element) is not { } unwrap)
            {
                return false;
            }

            _view.BeforeStructuralEdit?.Invoke(_view, unwrap ? Loc.T("Author_RemoveFormatting0", element) : Loc.T("Author_Formatting0", element));
            return editor.ToggleInline(element);
        }

        public override void RefreshAttributeNotes(DitaNode node) => _view.RefreshMarks(node);

        protected override bool TrackSelection(string description, string status)
        {
            if (CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor || !editor.HasPartialSelection)
            {
                return false;
            }

            _view.BeforeStructuralEdit?.Invoke(_view, description);
            var when = DateTime.Now.ToString(DitaStudio.Core.Editing.TrackChanges.DateFormat, System.Globalization.CultureInfo.InvariantCulture);
            editor.SetSelectionAttributes(new KeyValuePair<string, string?>[]
            {
                new("status", status), new("tcauthor", TrackAuthor), new("tcdate", when)
            });
            _view.RefreshMarks(CurrentNode);
            return true;
        }

        public override bool HasPartialTextSelection =>
            CurrentNode is not null && _view.ActiveEditorFor(CurrentNode) is { } editor && editor.HasPartialSelection;

        public override DitaNode? InlineAttributeTarget()
        {
            if (CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return null;
            }

            if (editor.HasPartialSelection)
            {
                // Выделена часть слов внутри тега с условием/правкой — показываем атрибуты
                // этого тега, а не пустой черновик новой обёртки. Точный ph — запасной вариант.
                return editor.FormattingAtCaret().LastOrDefault(n =>
                           InlineStyles.HasConditions(n) || DitaStudio.Core.Editing.TrackChanges.IsTracked(n))
                       ?? editor.SelectionWrapper();
            }

            return editor.TextArea.Selection.IsEmpty
                ? editor.FormattingAtCaret().LastOrDefault(n => n.Name == "ph" && (InlineStyles.HasConditions(n) || DitaStudio.Core.Editing.TrackChanges.IsTracked(n)))
                : null;
        }

        public override DitaNode? SetSelectionAttributes(IReadOnlyList<KeyValuePair<string, string?>> attributes)
        {
            if (CurrentNode is not { } block || _view.ActiveEditorFor(block) is not { } editor || editor.TextArea.Selection.IsEmpty)
            {
                return null;
            }

            var result = editor.SetSelectionAttributes(attributes);
            _view.RefreshMarks(block);
            return result;
        }

        public override DitaNode? TrackedInlineAtCursor() =>
            CurrentNode is not null && _view.ActiveEditorFor(CurrentNode) is { } editor ? editor.TrackedAtCaret() : null;

        public override void Rebuild()
        {
            _view.FlushPendingEdits();
            _view.Rebuild(_view.CurrentNode);
        }

        public override bool WrapCurrentInline(string element)
        {
            if (CurrentNode is null || IsMultiCellSelection() || _view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return false;
            }

            _view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_Formatting0", element));
            editor.WrapSelection(element);
            return true;
        }

        public override bool ApplyTextFormat(string prefix, string? token)
        {
            if (CurrentNode is null || IsMultiCellSelection())
            {
                return false;
            }

            // Маркер — всегда фразовый элемент вокруг выделенного текста (в DOCX это выделение знаков, а не заливка абзаца), поэтому
            // у контейнера без текста и без выделения он недоступен.
            var marker = prefix == TextFormatting.MarkPrefix;

            // Контейнер (note, section, div…), выбранный щелчком по рамке: у него нет своего текста —
            // класс ставится на сам контейнер и действует на всё внутри.
            if (_view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return !marker && SetCurrentBlockFormat(prefix, token);
            }

            var selection = editor.TextArea.Selection;
            var wholeBlock = !marker && !selection.IsEmpty && selection.SurroundingSegment.Offset == 0 &&
                             selection.SurroundingSegment.Length == editor.Document.TextLength;
            if (wholeBlock)
            {
                // Весь текст блока — класс на самом абзаце, без лишней обёртки; фразы внутри с
                // классом той же группы больше не нужны.
                _view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_TextFormatting"));
                editor.ApplyInlineClass(prefix, null);
                return SetCurrentBlockFormat(prefix, token);
            }

            _view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_TextFormatting"));
            if (!marker && token is null && selection.IsEmpty && TextFormatting.Token(CurrentNode, prefix) is not null)
            {
                return SetCurrentBlockFormat(prefix, null);
            }

            editor.ApplyInlineClass(prefix, token);
            editor.TextArea.Focus();
            return true;
        }

        public override (DitaNode Table, DitaStudio.Core.Editing.CellRange Range)? CellSelection => _view.SelectedCells;

        public override ITableCellGrid? SelectedCellGrid => _view.SelectedCellGrid;

        public override bool SelectedCellsAreWholeRow => _view.SelectedCellsAreWholeRow;

        protected override void WithoutSelectionNotifications(Action action) =>
            _view.WithoutSelectionNotifications(action);

        protected override void ReselectCells(DitaNode table, DitaStudio.Core.Editing.CellRange? range,
            bool focus = true, bool notify = true, bool? wholeRow = null)
        {
            if (range is null)
            {
                _view.ClearCellSelection(notify);
            }
            else
            {
                _view.SelectCellRange(table, range.Value, focus, notify, wholeRow ?? _view.SelectedCellsAreWholeRow);
            }
        }

        protected override void ReselectCells(ITableCellGrid grid, DitaStudio.Core.Editing.CellRange? range,
            bool focus = true, bool notify = true, bool? wholeRow = null)
        {
            if (range is null)
            {
                _view.ClearCellSelection(notify);
            }
            else
            {
                _view.SelectCellRange(grid, range.Value, focus, notify, wholeRow ?? _view.SelectedCellsAreWholeRow);
            }
        }

        public override bool HasTextSelection => _view.HasTextSelection;

        public override bool MarkerPenActive => _view.MarkerPenActive;

        public override string? MarkerPenToken => _view.MarkerPenToken;

        public override bool StartMarkerPen(string? token) => _view.StartMarkerPen(token);

        public override void StopMarkerPen() => _view.StopMarkerPen();

        public override FootnoteEditSession? PrepareFootnote() => _view.PrepareFootnote();

        public override FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn) => _view.PrepareFootnoteEdit(fn);

        public override bool InsertInlineElement(DitaNode element, string placeholder)
        {
            if (element.Name == "fn")
            {
                return false; // новая сноска — только через модальное окно
            }

            // Черта между блоками: фразовый элемент с заготовкой идёт в новый допустимый текстовый блок
            // ровно в её слоте, а не в редактор абзаца-якоря.
            if (_view.CurrentInsertPoint is not null)
            {
                return TryInsertInlineElementAtInsertPoint(element, placeholder);
            }

            if (CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return false;
            }

            _view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_Insert0", element.Name));
            editor.InsertInlineElement(element, placeholder);
            editor.TextArea.Focus();
            return true;
        }

        public override bool InsertInlineFragment(DitaNode node)
        {
            // Черта между блоками: готовая формула идёт в новый текстовый блок ровно в её слоте.
            if (_view.CurrentInsertPoint is not null)
            {
                return TryInsertInlineAtInsertPoint(node);
            }

            if (CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return false;
            }

            _view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_Insert0", node.Name));
            editor.InsertFragment(node);
            editor.TextArea.Focus();
            return true;
        }

        public override bool InsertText(string text)
        {
            if (CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return false;
            }

            editor.InsertTyped(text);
            return true;
        }

        public override bool InsertInlineNode(DitaNode node)
        {
            // Черта между блоками: фразовый узел идёт в новый допустимый текстовый блок ровно в её слоте,
            // а не в редактор абзаца-якоря.
            if (_view.CurrentInsertPoint is not null)
            {
                return TryInsertInlineAtInsertPoint(node);
            }

            if (CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor)
            {
                return false;
            }

            _view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_Insert0", node.Name));
            editor.InsertInlineNode(node);
            return true;
        }
    }
}
