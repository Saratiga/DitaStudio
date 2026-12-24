using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Authoring;

public enum StructureRequest
{
    Split,
    MergeWithPrevious,
    Indent,
    Outdent,
    DeleteForward,
    NextBlock,
    PreviousBlock,

    /// <summary>Ctrl+Enter: меню допустимых элементов после текущего блока, в том числе после внешних (таблицы, div).</summary>
    InsertAfterBlock,

    /// <summary>Backspace стёр последний знак — блок опустел и должен быть удалён (если это допустимо).</summary>
    RemoveEmptyBlockAfterBackspace
}

public sealed class StructureRequestEventArgs : EventArgs
{
    public StructureRequestEventArgs(StructureRequest request, DitaNode node, int caretOffset)
    {
        Request = request;
        Node = node;
        CaretOffset = caretOffset;
    }

    public StructureRequest Request { get; }

    public DitaNode Node { get; }

    public int CaretOffset { get; }

    public bool Handled { get; set; }
}

/// <summary>Правка текста в блоке: где, сколько удалено и сколько вставлено (смещения — в тексте блока до правки).</summary>
public sealed record TextChange(int Offset, int RemovalLength, int InsertionLength);

/// <summary>
/// Редактор смешанного содержимого одного элемента DITA (абзац, заголовок, ячейка, cmd…) —
/// замена WPF InlineEditor (RichTextBox) на AvaloniaEdit. Текст блока — одна строка документа
/// редактора; фразовые элементы живут в <see cref="InlineContent"/> (цепочка на символ) и
/// рисуются раскраской, плашки — встроенными элементами на месте символа-заместителя.
/// Клавиши и структурные запросы — как в WPF-версии.
/// </summary>
public sealed class BlockEditor : TextEditor
{
    private readonly InlineContent _content;
    private readonly SpellChecker _spellChecker;
    private bool _syncing;
    private bool _dirty;
    private bool _justifyParagraph;
    private List<Misspelling>? _misspellings;
    private string? _placeholderText;
    private readonly FirstLineIndentElementGenerator _firstLineIndent = new();
    private readonly double _defaultLineHeightFactor;
    private double _firstLineIndentDip;
    private bool _firstLineIndentFallback;

    // Backspace стёр последний знак блока: после записи пустого текста в модель блок удаляется отдельным
    // структурным запросом (не синхронно из обработчика правки — это реентерабельная правка дерева).
    private bool _backspaceEdit;
    private bool _emptyBlockAfterBackspace;

    // TextEditor стилизуется темой AvaloniaEdit по своему типу — наследник берёт ту же тему.
    protected override Type StyleKeyOverride => typeof(TextEditor);

    public BlockEditor(InlineContent content, SpellChecker? spellChecker = null)
    {
        _content = content;
        _spellChecker = spellChecker ?? SpellChecker.Default;

        WordWrap = true;
        ShowLineNumbers = false;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Background = Brushes.Transparent;
        Padding = new Thickness(0);
        FontSize = 14.5;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.HighlightCurrentLine = false;
        Options.ShowBoxForControlCharacters = false;
        Options.EnableRectangularSelection = false;
        Options.AllowScrollBelowDocument = false;
        Options.CutCopyWholeLine = false;
        Options.EnableImeSupport = true;
        _defaultLineHeightFactor = Options.LineHeightFactor;

        this.Bind(FontFamilyProperty, this.GetResourceObservable("UiFont"));
        this.Bind(ForegroundProperty, this.GetResourceObservable("TextPrimary"));

        Document = new TextDocument(_content.Text);
        Document.UndoStack.ClearAll();
        // Своей истории у блока нет: ввод текста попадает в общую историю документа (снимки, Ctrl+Z/Ctrl+Y окна) —
        // см. TextChanging. Пустая история AvaloniaEdit не перехватывает Ctrl+Z, и сочетание доходит до окна.
        Document.UndoStack.SizeLimit = 0;
        Document.Changed += OnDocumentChanged;

        TextArea.TextView.LineTransformers.Add(new InlineColorizer(this));
        TextArea.TextView.ElementGenerators.Add(_firstLineIndent);
        TextArea.TextView.ElementGenerators.Add(new ChipGenerator(this));
        TextArea.Caret.PositionChanged += (_, _) => CaretMoved?.Invoke(this, EventArgs.Empty);
        TextArea.SelectionChanged += (_, _) => CaretMoved?.Invoke(this, EventArgs.Empty);
        TextArea.TextView.BackgroundRenderers.Add(new SpellingRenderer(this));
        // Выделение рисуется своим слоем: штатный слой AvaloniaEdit у перенесённой строки растягивает подсветку за конец текста
        // (большой прямоугольник справа от последнего слова строки) и рвёт её на куски по участкам оформления.
        TextArea.SelectionBrush = Brushes.Transparent;
        TextArea.SelectionBorder = null;
        TextArea.SelectionCornerRadius = 0;
        TextArea.TextView.BackgroundRenderers.Add(new SelectionRenderer(this));
        TextArea.TextView.BackgroundRenderers.Add(new PlaceholderRenderer(this));
        TextArea.TextView.PointerMoved += OnMarksPointerMoved;
        TextArea.AddHandler(PointerPressedEvent, OnPointerPressedTunnel, RoutingStrategies.Tunnel);
        // Щелчок по плашке: поле Capture у TextArea уводит отпускание кнопки на себя, поэтому ловим и нажатие, и отпускание здесь.
        TextArea.AddHandler(PointerPressedEvent, OnChipPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        TextArea.AddHandler(PointerReleasedEvent, OnChipPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += (_, _) =>
        {
            _spellChecker.Changed += OnSpellingChanged;
            _ = _spellChecker.EnsureLoadedAsync();
        };
        DetachedFromVisualTree += (_, _) => _spellChecker.Changed -= OnSpellingChanged;
        TextArea.AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        TextArea.GotFocus += (_, _) =>
        {
            GotFocusRecorded?.Invoke(this, EventArgs.Empty);
            Focused?.Invoke(this, EventArgs.Empty);
        };
        TextArea.LostFocus += (_, _) =>
        {
            var edited = _dirty || _commitPending;
            _commitPending = false;
            Flush();
            if (edited)
            {
                EditCommitted?.Invoke(this, EventArgs.Empty);
            }
        };
        // Курсор, поставленный мышью, полосу прокрутки не двигает: место, куда щёлкнули, и так на экране, а прыжок из-за отступа
        // от края (особенно в таблице, где блоки идут вплотную) мешает ставить курсор. Флаг держится, пока кнопка нажата.
        TextArea.AddHandler(PointerPressedEvent, (_, _) => _pointerPlacesCaret = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        void EndPointerCaret() => Dispatcher.UIThread.Post(() => _pointerPlacesCaret = false, DispatcherPriority.Background);
        TextArea.AddHandler(PointerReleasedEvent, (_, _) => EndPointerCaret(), RoutingStrategies.Tunnel, handledEventsToo: true);
        TextArea.PointerCaptureLost += (_, _) => EndPointerCaret();
        // Выделение мышью закончено (кнопку отпустили) — для режима кисти маркера: выделенное сразу закрашивается.
        TextArea.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!TextArea.Selection.IsEmpty)
            {
                MouseSelectionFinished?.Invoke(this, EventArgs.Empty);
            }
        }, DispatcherPriority.Input), RoutingStrategies.Tunnel, handledEventsToo: true);
        // При получении фокуса TextArea просит внешнюю область показать её целиком (весь блок, иногда выше экрана) — щелчок мышью
        // из-за этого прокручивал полосу. Когда курсор ставят мышью, запрос гасится; с клавиатуры (Tab, стрелки) работает как раньше.
        TextArea.AddHandler(RequestBringIntoViewEvent, (_, e) =>
        {
            if (_pointerPlacesCaret)
            {
                e.Handled = true;
            }
        }, RoutingStrategies.Bubble);

        // Внешняя полоса прокрутки следует за курсором (клавиши, правка, переход в блок): длинный абзац и блоки далеко за экраном.
        TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (TextArea.IsFocused && !_pointerPlacesCaret)
            {
                // После раскладки: сразу после правки текста размеры строк ещё прежние.
                Dispatcher.UIThread.Post(ScrollCaretIntoView, DispatcherPriority.Loaded);
            }
        };
        ActualThemeVariantChanged += (_, _) => TextArea.TextView.Redraw();

        // Регистрируем TextArea.TextView, чтобы обёртка TextFormatter могла по источнику текста
        // найти свой BlockEditor и выровнять его строки по ширине (см. JustifyingTextFormatter).
        JustifyingTextFormatter.Register(TextArea.TextView, this);
    }

    private bool _pointerPlacesCaret;

    /// <summary>Элемент DITA, который редактируется (участок его содержимого — <see cref="Content"/>).</summary>
    public DitaNode Node => _content.Node;

    /// <summary>Плоское содержимое блока или участка между вложенными блоками.</summary>
    public InlineContent Content => _content;

    public double FirstLineIndentDip => _firstLineIndentDip;

    public bool UsesFallbackFirstLineIndent => _firstLineIndentFallback;

    public void SetFirstLineIndent(double? points)
    {
        _firstLineIndentDip = points is { } value && value > 0 ? value * 96.0 / 72.0 : 0.0;
        UpdateFirstLineIndent();
    }

    /// <summary>Множитель высоты строки «Автора» из параметров абзаца; null — обычная высота редактора.</summary>
    public void SetLineHeightFactor(double? factor)
    {
        var wanted = factor is { } value && double.IsFinite(value) && value > 0 ? value : _defaultLineHeightFactor;
        if (Math.Abs(Options.LineHeightFactor - wanted) >= 0.0001)
        {
            Options.LineHeightFactor = wanted;
        }
    }

    /// <summary>
    /// Точная/минимальная высота строки в пунктах: переводим её в множитель от фактической
    /// базовой высоты шрифта AvaloniaEdit (TextView.DefaultLineHeight), а не от FontSize.
    /// </summary>
    public void SetLineHeightPoints(double points, bool atLeast = false)
    {
        var view = TextArea.TextView;
        var current = Options.LineHeightFactor > 0 ? Options.LineHeightFactor : _defaultLineHeightFactor;
        var baseHeight = view.DefaultLineHeight / current;
        var factor = baseHeight > 0 ? points * 96 / 72 / baseHeight : _defaultLineHeightFactor;
        if (atLeast)
        {
            // «Минимум» не может сжать строку ниже обычной высоты шрифта.
            factor = Math.Max(_defaultLineHeightFactor, factor);
        }
        SetLineHeightFactor(factor);
    }

    private void UpdateFirstLineIndent()
    {
        // VisualLine.ConstructVisualElements не запускает генераторы для document line длиннее 3000:
        // без запасного сдвига длинный абзац/заголовок молча потерял бы отступ.
        var fallback = _firstLineIndentDip > 0 && Document.TextLength > VisualLine.LENGTH_LIMIT;
        var generatedWidth = fallback ? 0.0 : _firstLineIndentDip;
        var changed = Math.Abs(_firstLineIndent.Width - generatedWidth) >= 0.0001;
        _firstLineIndent.Width = generatedWidth;
        var padding = fallback ? _firstLineIndentDip : 0.0;
        if (_firstLineIndentFallback != fallback || Math.Abs(Padding.Left - padding) >= 0.0001)
        {
            _firstLineIndentFallback = fallback;
            Padding = new Thickness(padding, Padding.Top, Padding.Right, Padding.Bottom);
            changed = true;
        }

        if (changed)
        {
            TextArea.TextView.Redraw();
        }
    }

    /// <summary>Необязательная фоновая подсказка пустого редактора; в документ и буфер она не входит.</summary>
    public string? PlaceholderText
    {
        get => _placeholderText;
        set
        {
            if (_placeholderText == value)
            {
                return;
            }

            _placeholderText = value;
            TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }
    }

    /// <summary>Рисуется ли сейчас фоновая подсказка (её нет в TextDocument и в InlineContent).</summary>
    public bool IsPlaceholderVisible =>
        !string.IsNullOrEmpty(_placeholderText) && Document.TextLength == 0 && _content.Length == 0;

    /// <summary>Кисть подсказки — та же muted-кисть темы, что у второстепенных подписей.</summary>
    public IBrush? PlaceholderBrush => ThemeBrush("TextMuted");

    public event EventHandler<StructureRequestEventArgs>? StructureRequested;

    /// <summary>В буфере обмена блоки, скопированные «Автором»: вставка в этот блок — вставка блоков после него.</summary>
    public event EventHandler? BlocksPasteRequested;

    /// <summary>В буфере обмена ячейки (текст с табуляциями из Excel/Word или ячейки этого редактора): оболочка вставляет их в таблицу, а если места нет — оставляет вставку текстом.</summary>
    public event EventHandler<TablePasteEventArgs>? TablePasteRequested;

    /// <summary>В буфере обмена HTML (Word, Writer, браузер): оболочка вставляет из него блоки — абзацы, списки, таблицы.</summary>
    public event EventHandler<HtmlPasteEventArgs>? PasteHtmlRequested;

    /// <summary>В буфере обмена картинка: оболочка сохраняет её в проект и вставляет изображение.</summary>
    public event EventHandler<ImagePasteEventArgs>? PasteImageRequested;

    /// <summary>В буфере обмена внутреннее фразовое выделение со сноской: оболочка вставляет его настоящей <c>fn</c>
    /// одним шагом отмены (в этом редакторе или, при недопустимом месте, в точную точку вставки).</summary>
    public event EventHandler<InlinePasteEventArgs>? RichPasteRequested;

    /// <summary>
    /// У редактора нет подписчиков на HTML/фразовую вставку (например, окно сноски): если богатый
    /// формат не обработан, вставить из буфера обычный текст. В «Авторе» остаётся false: там
    /// неподходящую богатую вставку оболочка осознанно отклоняет, а не подменяет текстом.
    /// </summary>
    public bool PlainTextFallback { get; set; }

    /// <summary>«Рисунок с нумерацией» в меню картинки: оболочка выносит изображение в <c>fig</c> с подписью.</summary>
    public event EventHandler? ImageAsFigureRequested;

    /// <summary>Выделение мышью закончено: кнопку отпустили, выделенный текст не пуст.</summary>
    public event EventHandler? MouseSelectionFinished;

    /// <summary>Текст изменён пользователем (для отметки «не сохранено»).</summary>
    public event EventHandler? ContentChanged;

    /// <summary>Правка текста пользователем (набор, удаление, вставка) — до того, как она записана в модель.</summary>
    public event EventHandler<TextChange>? TextChanging;

    /// <summary>Меню по правой кнопке строится: подписчик добавляет свои пункты (например, «Вставить»).</summary>
    public event Action<BlockEditor, List<Control>>? ContextMenuBuilding;

    /// <summary>Сообщение для строки состояния — итог команды «Добавить в словарь».</summary>
    public event EventHandler<string>? StatusMessage;

    public event EventHandler? Focused;

    public int PlainTextLength => Document.TextLength;

    /// <summary>Выравнивать ли текст блока по ширине. Ставится из <c>TextPresentationRules.ShouldJustify</c>
    /// при построении «Автора»: основной текст — да, заголовки/таблицы/явное выравнивание — нет.</summary>
    public bool JustifyParagraph
    {
        get => _justifyParagraph;
        set
        {
            if (_justifyParagraph == value)
            {
                return;
            }

            _justifyParagraph = value;
            TextArea.TextView.Redraw();
        }
    }

    // ------------------------------------------------------------ синхронизация с моделью

    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_firstLineIndentDip > 0)
        {
            UpdateFirstLineIndent();
        }

        if (_syncing)
        {
            return;
        }

        // До записи правки в модель: оболочка может сохранить снимок для отмены (модель ещё без этой правки).
        TextChanging?.Invoke(this, new TextChange(e.Offset, e.RemovalLength, e.InsertionLength));
        _content.Replace(e.Offset, e.RemovalLength, e.InsertedText.Text);
        if (!string.IsNullOrEmpty(_placeholderText))
        {
            TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        _misspellings = null;
        _dirty = true;
        ContentChanged?.Invoke(this, EventArgs.Empty);

        if (e.RemovalLength > 0 && _content.Length == 0 &&
            _content.IsFirstSegment && _content.IsLastSegment && !_emptyBlockAfterBackspace)
        {
            // Блок опустел после удаления: записываем пустой текст в модель сразу (иначе обычный Delete
            // оставил бы «последний знак» в модели до ухода фокуса). Удаление самого блока — только по Backspace.
            _emptyBlockAfterBackspace = true;
            Flush();
            if (_backspaceEdit)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_content.Length == 0 && _content.IsFirstSegment && _content.IsLastSegment)
                    {
                        Raise(StructureRequest.RemoveEmptyBlockAfterBackspace, 0);
                    }
                }, DispatcherPriority.Background);
            }
        }
    }

    // Правка уже записана в модель для предпросмотра (FlushForPreview), но «закончена» она будет только с уходом фокуса.
    private bool _commitPending;

    /// <summary>Записывает правки в модель, не считая их законченными: уход фокуса всё равно сообщит <see cref="EditCommitted"/>
    /// (вопрос о смене имени файла при правке заголовка не пропадает из-за «живого» предпросмотра).</summary>
    public void FlushForPreview()
    {
        if (_dirty)
        {
            _commitPending = true;
            Flush();
        }
    }

    /// <summary>Записывает правки в модель, если они есть.</summary>
    public void Flush()
    {
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        _content.WriteBack();
        Written?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Фокус пришёл в редактор (до остальных обработчиков) — здесь запоминается исходный текст.</summary>
    public event EventHandler? GotFocusRecorded;

    /// <summary>Фокус ушёл из редактора, в котором текст был изменён, — правка записана в модель.</summary>
    public event EventHandler? EditCommitted;

    /// <summary>Содержимое записано в модель (например, по уходу фокуса).</summary>
    public event EventHandler? Written;

    /// <summary>Перечитывает содержимое из модели (после отмены или правки исходного кода).</summary>
    public void Reload()
    {
        _dirty = false;
        _content.Load();
        _misspellings = null;
        SetDocumentText(_content.Text);
    }

    private void SetDocumentText(string text)
    {
        _syncing = true;
        try
        {
            var caret = CaretOffset;
            Document.Text = text;
            Document.UndoStack.ClearAll();
            CaretOffset = Math.Min(caret, Document.TextLength);
        }
        finally
        {
            _syncing = false;
        }

        TextArea.TextView.Redraw();
    }

    // ------------------------------------------------------------ операции

    public void PlaceCaretAt(int offset)
    {
        // Курсор ставится заново — прежнее выделение снимается (иначе следующая вставка заменила бы невидимо выделенный текст).
        if (!TextArea.Selection.IsEmpty)
        {
            TextArea.ClearSelection();
        }

        CaretOffset = Math.Clamp(offset, 0, Document.TextLength);
        TextArea.Caret.BringCaretToView();
    }

    public void PlaceCaretAtEnd() => PlaceCaretAt(Document.TextLength);

    /// <summary>Прокручивает окружающую область так, чтобы строка с курсором была видна (с запасом сверху и снизу).</summary>
    public void ScrollCaretIntoView()
    {
        var view = TextArea.TextView;
        if (view.Bounds.Height <= 0 || this.FindAncestorOfType<ScrollViewer>() is not { } outer)
        {
            return;
        }

        // Своя прокрутка вместо BringIntoView: внутренняя область AvaloniaEdit запрос не пропускает наружу.
        var caret = TextArea.Caret.CalculateCaretRectangle();
        if (view.TranslatePoint(new Point(0, caret.Y - view.ScrollOffset.Y), outer) is not { } top)
        {
            return;
        }

        const double margin = 28;
        var bottom = top.Y + caret.Height;
        var offset = outer.Offset;
        if (top.Y < margin)
        {
            outer.Offset = new Vector(offset.X, Math.Max(0, offset.Y + top.Y - margin));
        }
        else if (bottom > outer.Viewport.Height - margin)
        {
            outer.Offset = new Vector(offset.X, offset.Y + bottom - (outer.Viewport.Height - margin));
        }
    }

    public void FocusEditor(int? caretOffset = null)
    {
        TextArea.Focus();
        if (caretOffset is { } offset)
        {
            PlaceCaretAt(offset);
        }
    }

    /// <summary>Оборачивает выделение во фразовый элемент DITA. False — нечего оборачивать.</summary>
    public bool WrapSelection(string elementName)
    {
        var selection = TextArea.Selection;
        if (selection.IsEmpty || DitaCatalog.Default.Get(elementName) is not { IsInline: true })
        {
            return false;
        }

        var segment = selection.SurroundingSegment;
        if (!_content.Wrap(segment.Offset, segment.Length, elementName))
        {
            return false;
        }

        CommitFormatting();
        return true;
    }

    /// <summary>Фразовые элементы у курсора (у всего выделения).</summary>
    public IReadOnlyList<DitaNode> FormattingAtCaret()
    {
        var selection = TextArea.Selection;
        return selection.IsEmpty
            ? _content.FormattingIn(CaretOffset, 0)
            : _content.FormattingIn(selection.SurroundingSegment.Offset, selection.SurroundingSegment.Length);
    }

    /// <summary>
    /// Что сделает кнопка <paramref name="elementName"/>: true — снимет оформление, false — обернёт выделение, null — ничего (курсор не в таком
    /// тексте и выделения нет).
    /// </summary>
    public bool? ToggleMode(string elementName)
    {
        if (FormattingAtCaret().Any(n => n.Name == elementName))
        {
            return true;
        }

        return TextArea.Selection.IsEmpty ? null : false;
    }

    /// <summary>
    /// Переключает фразовое оформление: у оформленного текста снимает его (с выделенной части или со всего элемента под курсором), иначе оборачивает
    /// выделение. false — ничего не изменилось.
    /// </summary>
    public bool ToggleInline(string elementName)
    {
        switch (ToggleMode(elementName))
        {
            case false:
                return WrapSelection(elementName);
            case null:
                return false;
        }

        var selection = TextArea.Selection;
        int start, length;
        if (!selection.IsEmpty)
        {
            (start, length) = (selection.SurroundingSegment.Offset, selection.SurroundingSegment.Length);
        }
        else if (FormattingAtCaret().LastOrDefault(n => n.Name == elementName) is { } element && _content.ExtentOf(element) is { } extent)
        {
            (start, length) = extent;
        }
        else
        {
            return false;
        }

        if (!_content.Unwrap(start, length, elementName))
        {
            return false;
        }

        CommitFormatting();
        CaretMoved?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Курсор или выделение сдвинулись — панель обновляет вид кнопок оформления.</summary>
    public event EventHandler? CaretMoved;

    /// <summary>Снимает фразовое оформление с выделения.</summary>
    public bool ClearFormatting()
    {
        var selection = TextArea.Selection;
        if (selection.IsEmpty)
        {
            return false;
        }

        var segment = selection.SurroundingSegment;
        _content.ClearFormatting(segment.Offset, segment.Length);
        CommitFormatting();
        return true;
    }

    /// <summary>Вставляет неразрывный пробел (U+00A0) в позицию курсора или вместо выделения — Ctrl+Shift+Пробел, как в Word.</summary>
    private void InsertNonBreakingSpace()
    {
        var selection = TextArea.Selection;
        int offset, length;
        if (selection.IsEmpty)
        {
            offset = CaretOffset;
            length = 0;
        }
        else
        {
            var segment = selection.SurroundingSegment;
            offset = segment.Offset;
            length = segment.Length;
        }

        TextArea.ClearSelection();
        Document.Replace(offset, length, "\u00A0");
        CaretOffset = offset + 1;
    }

    /// <summary>Вставляет готовый элемент (ссылку, изображение, сноску) плашкой в позицию курсора.</summary>
    public void InsertInlineNode(DitaNode node)
    {
        if (!TextArea.Selection.IsEmpty)
        {
            var selected = TextArea.Selection.SurroundingSegment;
            Document.Remove(selected.Offset, selected.Length);
            CaretOffset = selected.Offset;
        }

        var offset = CaretOffset;

        // Ссылка со своим текстом (<xref>текст</xref>) — не плашка: плашкой рисуется только пустая ссылка, а у непустой
        // в строке оставался голый символ U+FFFC. Её текст вставляется как текст элемента — так же, как набранный руками.
        // Сноска остаётся плашкой: её текст живёт в области «Сноски» или в модальном окне.
        if (node.Name != "fn" && node.Children.Count > 0 && node.Children.All(c => c.Kind == NodeKind.Text))
        {
            var text = string.Concat(node.Children.Select(c => c.Value));
            var element = DitaNode.Element(node.Name);
            foreach (var attribute in node.Attributes)
            {
                element.SetAttribute(attribute.Name, attribute.Value);
            }

            text = text.Replace(InlineContent.ChipChar, ' ');
            _content.InsertElementText(offset, element, text);
            _syncing = true;
            try
            {
                Document.Insert(offset, text);
            }
            finally
            {
                _syncing = false;
            }

            CaretOffset = offset + text.Length;
            CommitFormatting();
            return;
        }

        _content.InsertChip(offset, node);
        _syncing = true;
        try
        {
            Document.Insert(offset, InlineContent.ChipChar.ToString());
        }
        finally
        {
            _syncing = false;
        }

        CaretOffset = offset + 1;
        CommitFormatting();
    }

    /// <summary>Вставляет у курсора (вместо выделения) фразовый элемент с оформленным содержимым — готовую формулу.</summary>
    public void InsertFragment(DitaNode element)
    {
        if (!TextArea.Selection.IsEmpty)
        {
            var segment = TextArea.Selection.SurroundingSegment;
            Document.Remove(segment.Offset, segment.Length);
        }

        var offset = CaretOffset;
        var length = _content.InsertFragment(offset, element);
        _syncing = true;
        try
        {
            Document.Insert(offset, _content.Text.Substring(offset, length));
        }
        finally
        {
            _syncing = false;
        }

        CaretOffset = offset + length;
        CommitFormatting();
    }

    /// <summary>Вставляет текст у курсора поверх выделения — как набор с клавиатуры (общая история отмены, оформление слева).</summary>
    public void InsertTyped(string text)
    {
        TextArea.Selection.ReplaceSelectionWithText(text.Replace(InlineContent.ChipChar, ' '));
        TextArea.Focus();
    }

    /// <summary>
    /// Вставляет у курсора фразовый элемент с текстом (сноска, термин): выделение оборачивается,
    /// иначе внутрь ставится выделенная заготовка — набор сразу её заменяет.
    /// </summary>
    public void InsertInlineElement(DitaNode element, string placeholder)
    {
        if (!TextArea.Selection.IsEmpty && WrapSelection(element.Name))
        {
            return;
        }

        var offset = CaretOffset;
        _content.InsertElementText(offset, element, placeholder);
        _syncing = true;
        try
        {
            Document.Insert(offset, placeholder);
        }
        finally
        {
            _syncing = false;
        }

        Select(offset, placeholder.Length);
        CommitFormatting();
    }

    /// <summary>
    /// Класс оформления (размер, цвет) для выделения: уже оформленный ровно этим участком ph
    /// получает новый класс, иначе выделение оборачивается в ph с классом. Без выделения у курсора
    /// появляется выделенная заготовка с классом — дальше текст печатается уже так. null — снять
    /// класс группы с выделения (или с фрагмента у курсора).
    /// </summary>
    public void ApplyInlineClass(string prefix, string? token)
    {
        var selection = TextArea.Selection;
        if (token is null)
        {
            var (start, length) = selection.IsEmpty
                ? (Math.Max(0, CaretOffset - 1), 1)
                : (selection.SurroundingSegment.Offset, selection.SurroundingSegment.Length);
            if (_content.ClearClass(start, length, prefix))
            {
                CommitFormatting();
            }

            return;
        }

        if (selection.IsEmpty)
        {
            var ph = DitaNode.Element("ph");
            ph.SetAttribute("outputclass", token);
            InsertInlineElement(ph, Loc.T("Author_Text"));
            return;
        }

        var segment = selection.SurroundingSegment;
        if (_content.ExactWrapper(segment.Offset, segment.Length, "ph") is { } existing)
        {
            TextFormatting.SetToken(existing, prefix, token);
        }
        else if (_content.WrapNode(segment.Offset, segment.Length, "ph") is { } wrapper)
        {
            wrapper.SetAttribute("outputclass", token);
        }

        CommitFormatting();
    }

    /// <summary>Выделение — часть текста блока (не пусто и не весь текст): атрибуты ставятся на слова, а не на блок.</summary>
    public bool HasPartialSelection
    {
        get
        {
            var selection = TextArea.Selection;
            if (selection.IsEmpty)
            {
                return false;
            }

            var segment = selection.SurroundingSegment;
            return !(segment.Offset == 0 && segment.Length >= Document.TextLength && _content.IsFirstSegment && _content.IsLastSegment);
        }
    }

    /// <summary>ph ровно по выделенным словам (уже существующий); null — такого нет или выделения нет.</summary>
    public DitaNode? SelectionWrapper()
    {
        var selection = TextArea.Selection;
        return selection.IsEmpty ? null : _content.ExactWrapper(selection.SurroundingSegment.Offset, selection.SurroundingSegment.Length, "ph");
    }

    /// <summary>
    /// Ставит атрибуты выделенным словам: ph ровно по выделению получает их, иначе выделение оборачивается в новый ph (null-значение
    /// снимает атрибут). Возвращает ph уже из модели (после записи); null — выделения нет.
    /// </summary>
    public DitaNode? SetSelectionAttributes(IReadOnlyList<KeyValuePair<string, string?>> attributes)
    {
        var selection = TextArea.Selection;
        if (selection.IsEmpty)
        {
            return null;
        }

        var segment = selection.SurroundingSegment;
        var wrapper = _content.ExactWrapper(segment.Offset, segment.Length, "ph") ?? _content.WrapNode(segment.Offset, segment.Length, "ph");
        if (wrapper is null)
        {
            return null;
        }

        foreach (var (name, value) in attributes)
        {
            wrapper.SetAttribute(name, string.IsNullOrWhiteSpace(value) ? null : value);
        }

        CommitFormatting();
        var model = _content.ExactWrapper(segment.Offset, segment.Length, "ph");
        if (model is not null && model.Attributes.Count == 0)
        {
            // Последний атрибут снят — обёртка больше не нужна.
            _content.UnwrapNode(model);
            CommitFormatting();
            return null;
        }

        return model;
    }

    /// <summary>Помеченные правкой слова под курсором (самый глубокий элемент); null — курсор не в них.</summary>
    public DitaNode? TrackedAtCaret() => FormattingAtCaret().LastOrDefault(DitaStudio.Core.Editing.TrackChanges.IsTracked);

    /// <summary>Подсказка к словам под указателем: правка (кто и когда) и условные атрибуты; null — ничего особенного.</summary>
    public string? MarksTipAt(int offset)
    {
        if (offset < 0 || offset >= _content.Length)
        {
            return null;
        }

        var lines = new List<string>();
        foreach (var node in _content.ChainAt(offset).Nodes)
        {
            if (DitaStudio.Core.Editing.TrackChanges.Describe(node) is { } change)
            {
                lines.Add(change);
            }

            if (DitaStudio.Core.Editing.TrackChanges.CommentOf(node) is { } comment)
            {
                lines.Add(Loc.T("Track_Comment0", comment));
            }

            foreach (var name in InlineStyles.ConditionAttributes)
            {
                if (node.GetAttribute(name) is { Length: > 0 } value)
                {
                    lines.Add($"{name}: {string.Join(", ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
                }
            }
        }

        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }

    private void OnMarksPointerMoved(object? sender, PointerEventArgs e)
    {
        string? tip = null;
        if (GetPositionFromPoint(e.GetPosition(this)) is { } position)
        {
            var offset = Document.GetOffset(position.Location);
            // Позиция — граница между знаками: берётся знак, над которым указатель (левее границы, если указатель за серединой).
            tip = MarksTipAt(offset) ?? MarksTipAt(offset - 1);
        }

        if (!Equals(ToolTip.GetTip(TextArea.TextView), tip))
        {
            ToolTip.SetTip(TextArea.TextView, tip);
        }
    }

    private void CommitFormatting()
    {
        _misspellings = null;
        _dirty = true;
        Flush();
        TextArea.TextView.Redraw();
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------ клавиатура

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        _backspaceEdit = e.Key == Key.Back;
        if (_backspaceEdit)
        {
            _emptyBlockAfterBackspace = false;
            Dispatcher.UIThread.Post(() => _backspaceEdit = false, DispatcherPriority.Input);
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl)
        {
            // Копирование/вырезание выделения, содержащего сноску: самодостаточное представление, чтобы сноска
            // не потерялась. Без сноски — штатное копирование AvaloniaEdit не трогаем.
            if ((e.Key == Key.C || e.Key == Key.X) && SelectionContainsFootnote())
            {
                e.Handled = true;
                _ = CopyRichSelectionAsync(e.Key == Key.X);
                return;
            }

            var wrap = e.Key switch
            {
                Key.B => "b",
                Key.I => "i",
                Key.U when !shift => "u",
                Key.U => "uicontrol",
                Key.OemTilde => "codeph",
                Key.OemPlus when shift => "sup",
                Key.OemPlus => "sub",
                _ => null
            };

            if (wrap is not null)
            {
                e.Handled = true;
                RaiseWrap(wrap);
                return;
            }

            if (e.Key == Key.Space)
            {
                e.Handled = true;
                if (shift)
                {
                    InsertNonBreakingSpace();
                }
                else
                {
                    // Ctrl+Пробел — снять фразовое оформление с выделения (как «Очистить форматирование» в Word).
                    ClearFormatting();
                }

                return;
            }

            if (e.Key == Key.V)
            {
                e.Handled = true;
                _ = PastePlainTextAsync();
                return;
            }
        }

        if (e.Key == Key.Insert && shift)
        {
            e.Handled = true;
            _ = PastePlainTextAsync();
            return;
        }

        var selectionEmpty = TextArea.Selection.IsEmpty;
        switch (e.Key)
        {
            case Key.Enter when ctrl:
                e.Handled = true;
                Flush();
                Raise(StructureRequest.InsertAfterBlock, CaretOffset);
                return;

            case Key.Enter:
                // Перевода строки внутри блока не бывает — Enter всегда структурная операция.
                e.Handled = true;
                Flush();
                Raise(StructureRequest.Split, CaretOffset);
                return;

            case Key.Back when CaretOffset == 0 && selectionEmpty && _content.IsFirstSegment:
                Flush();
                e.Handled = Raise(StructureRequest.MergeWithPrevious, 0);
                return;

            case Key.Delete when selectionEmpty && CaretOffset >= PlainTextLength && _content.IsLastSegment:
                Flush();
                e.Handled = Raise(StructureRequest.DeleteForward, CaretOffset);
                return;

            case Key.Tab:
                e.Handled = true;
                Flush();
                Raise(shift ? StructureRequest.Outdent : StructureRequest.Indent, CaretOffset);
                return;

            case Key.Down when !shift && CaretOnEdgeRow(last: true):
                Flush();
                e.Handled = Raise(StructureRequest.NextBlock, CaretOffset);
                return;

            case Key.Up when !shift && CaretOnEdgeRow(last: false):
                Flush();
                e.Handled = Raise(StructureRequest.PreviousBlock, CaretOffset);
                return;
        }
    }

    /// <summary>Просьба обернуть выделение — через AuthorView, чтобы до правки сохранить точку отмены.</summary>
    public event EventHandler<string>? WrapRequested;

    private void RaiseWrap(string element)
    {
        if (WrapRequested is null)
        {
            WrapSelection(element);
        }
        else
        {
            WrapRequested(this, element);
        }
    }

    private bool Raise(StructureRequest request, int caretOffset)
    {
        var args = new StructureRequestEventArgs(request, Node, caretOffset);
        StructureRequested?.Invoke(this, args);
        return args.Handled;
    }

    /// <summary>Курсор в первой (или последней) визуальной строке блока с учётом переноса.</summary>
    private bool CaretOnEdgeRow(bool last)
    {
        try
        {
            var caret = TextArea.Caret;
            var visualLine = TextArea.TextView.GetOrConstructVisualLine(Document.GetLineByNumber(caret.Line));
            var row = visualLine.GetTextLine(caret.VisualColumn, caret.IsInVirtualSpace);
            return ReferenceEquals(row, last ? visualLine.TextLines[^1] : visualLine.TextLines[0]);
        }
        catch (InvalidOperationException)
        {
            // Строка ещё не размечена (редактор не показан) — судим по смещению.
            return last ? CaretOffset >= PlainTextLength : CaretOffset == 0;
        }
    }

    /// <summary>
    /// Копирует (или вырезает) выделение, содержащее сноску, самодостаточным представлением: плоский текст
    /// остаётся читаемым, а HTML-вариант несёт собственный маркер DitaStudio, по которому сноска и оформление
    /// восстанавливаются при вставке — без опоры на <c>LastCopied</c>. Вырезание убирает только выделенные знаки
    /// обычной правкой текста. false — выделения со сноской нет либо системного буфера нет.
    /// </summary>
    public async Task<bool> CopyRichSelectionAsync(bool cut)
    {
        var selection = TextArea.Selection;
        if (selection.IsEmpty)
        {
            return false;
        }

        var segment = selection.SurroundingSegment;
        var offset = segment.Offset;
        var length = segment.Length;
        var selected = _content.CopyNodes(offset, offset + length);
        if (!FootnoteClipboard.ContainsFootnote(selected))
        {
            return false;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            return false;
        }

        var plainText = Document.GetText(offset, length);
        var encoded = FootnoteClipboard.Encode(selected, plainText);
        await ClipboardContent.WriteRichAsync(clipboard, encoded.PlainText, encoded.Html);

        if (cut)
        {
            // Вырезать: убрать только выделенные знаки — обычная отмена текста вернёт их вместе со сноской.
            Document.Replace(offset, length, string.Empty);
        }

        return true;
    }

    /// <summary>Есть ли в текущем выделении сноска — для неё копирование/вырезание идёт богатым путём, а не штатным AvaloniaEdit.</summary>
    private bool SelectionContainsFootnote()
    {
        if (TextArea.Selection.IsEmpty)
        {
            return false;
        }

        var segment = TextArea.Selection.SurroundingSegment;
        var selected = _content.CopyNodes(segment.Offset, segment.Offset + segment.Length);
        return FootnoteClipboard.ContainsFootnote(selected);
    }

    /// <summary>
    /// Пункт меню «Копировать»: выделение со сноской — тем же богатым представлением, что и Ctrl+C;
    /// без сноски — штатное копирование AvaloniaEdit. Текущее выделение читается в момент щелчка: меню
    /// могло быть построено с другим offset.
    /// </summary>
    private void CopyFromContextMenu()
    {
        if (SelectionContainsFootnote())
        {
            _ = CopyRichSelectionAsync(cut: false);
            return;
        }

        Copy();
    }

    /// <summary>Пункт меню «Вырезать»: со сноской — богатое копирование и обычная правка текста, без сноски — штатное вырезание.</summary>
    private void CutFromContextMenu()
    {
        if (SelectionContainsFootnote())
        {
            _ = CopyRichSelectionAsync(cut: true);
            return;
        }

        Cut();
    }

    /// <summary>Вставка — только простой текст одной строкой, чтобы в документ не попадала чужая разметка.</summary>
    internal async Task<bool> PastePlainTextAsync()
    {
        // Без системного буфера (окно без него) — последнее, что редактор сам копировал блоками.
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var payload = clipboard is not null
            ? await ClipboardContent.ReadPayloadAsync(clipboard)
            : new ClipboardPayload(
                Text: BlockClipboard.LastCopiedText,
                OwnBlocks: BlockClipboard.LastCopiedText);

        // Word и Writer кладут в буфер HTML: вставляем структуру (абзацы, списки, таблицы с объединёнными ячейками),
        // а не строки текста; картинка из буфера сохраняется в проект. Порядок видов один — из классификатора.
        switch (ClipboardClassifier.Kind(payload))
        {
            case ClipboardKind.DitaInline:
                if (!FootnoteClipboard.TryDecode(payload.Html, out var inlineNodes, out var decodeError))
                {
                    if (PlainTextFallback && !string.IsNullOrEmpty(payload.Text))
                    {
                        goto case ClipboardKind.Text;
                    }
                    StatusMessage?.Invoke(this, Loc.T("Author_ClipboardFootnoteMalformed", decodeError ?? string.Empty));
                    return false;
                }

                var inlineRequest = new InlinePasteEventArgs(inlineNodes);
                RichPasteRequested?.Invoke(this, inlineRequest);
                if (inlineRequest.Handled)
                {
                    return true;
                }

                if (PlainTextFallback && !string.IsNullOrEmpty(payload.Text))
                {
                    goto case ClipboardKind.Text;
                }

                StatusMessage?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                return false;
            case ClipboardKind.Html:
                var htmlRequest = new HtmlPasteEventArgs(payload.Html!);
                PasteHtmlRequested?.Invoke(this, htmlRequest);
                if (htmlRequest.Handled)
                {
                    return true;
                }

                if (PlainTextFallback && !string.IsNullOrEmpty(payload.Text))
                {
                    goto case ClipboardKind.Text;
                }

                return false;
            case ClipboardKind.Image:
                if (payload.Image is not { Length: > 0 } bytes)
                {
                    if (PlainTextFallback && !string.IsNullOrEmpty(payload.Text))
                    {
                        goto case ClipboardKind.Text;
                    }
                    return false; // HasImage без читаемых байтов: текст «OBJ» вставлять нельзя
                }

                if (PlainTextFallback && !string.IsNullOrEmpty(payload.Text))
                {
                    goto case ClipboardKind.Text;
                }

                var imageRequest = new ImagePasteEventArgs(bytes, payload.ImageExtension);
                PasteImageRequested?.Invoke(this, imageRequest);
                return imageRequest.Handled;
            case ClipboardKind.DitaBlocks:
                if (BlocksPasteRequested is null && PlainTextFallback && !string.IsNullOrEmpty(payload.Text))
                {
                    goto case ClipboardKind.Text;
                }

                BlocksPasteRequested?.Invoke(this, EventArgs.Empty);
                return true;
            case ClipboardKind.Table:
                var tableRequest = new TablePasteEventArgs(payload.Text!);
                TablePasteRequested?.Invoke(this, tableRequest);
                if (!tableRequest.Handled)
                {
                    goto case ClipboardKind.Text;
                }

                return true;
            case ClipboardKind.Text:
                var clean = payload.Text!.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ')
                    .Replace(InlineContent.ChipChar.ToString(), string.Empty);
                TextArea.Selection.ReplaceSelectionWithText(clean);
                return true;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------ орфография

    // Код, имена файлов, команды и параметры — не слова языка, их не проверяем.
    private static readonly HashSet<string> NoSpellElements = new(StringComparer.Ordinal)
    {
        "codeph", "codeblock", "tt", "synph", "filepath", "systemoutput", "msgph", "msgnum", "parmname",
        "apiname", "option", "cmdname", "markupname", "xmlatt", "xmlelement", "xmlnsname", "xmlpi",
        "numcharref", "parameterentity", "textentity", "userinput", "varname", "keyword", "xref", "tm"
    };

    /// <summary>Слова с ошибками в тексте блока (пусто, пока словари не загружены).</summary>
    public IReadOnlyList<Misspelling> Misspellings
    {
        get
        {
            if (_misspellings is null)
            {
                _misspellings = _content.Length == Document.TextLength
                    ? _spellChecker.Find(_content.Text, SkipSpelling)
                    : new List<Misspelling>();
            }

            return _misspellings;
        }
    }

    private bool SkipSpelling(int offset)
    {
        var chain = _content.ChainAt(offset);
        return chain.IsChip || chain.Nodes.Any(n => NoSpellElements.Contains(n.Name));
    }

    private void OnSpellingChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            _misspellings = null;
            TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        });

    /// <summary>Фоновая подсказка пустого редактора: рисуется ниже текста и не является узлом документа.</summary>
    private sealed class PlaceholderRenderer : IBackgroundRenderer
    {
        private readonly BlockEditor _editor;

        public PlaceholderRenderer(BlockEditor editor) => _editor = editor;

        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!_editor.IsPlaceholderVisible || textView.VisualLines.Count == 0)
            {
                return;
            }

            var text = new FormattedText(
                _editor.PlaceholderText!,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(_editor.FontFamily, _editor.FontStyle, _editor.FontWeight),
                _editor.FontSize,
                _editor.PlaceholderBrush ?? Brushes.Gray);
            var line = textView.VisualLines[0];
            var y = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.TextTop) -
                    textView.ScrollOffset.Y;
            drawingContext.DrawText(text, new Point(-textView.ScrollOffset.X, y));
        }
    }

    /// <summary>
    /// Подсветка выделения по строкам переноса: от первого до последнего выделенного знака строки, без хвоста за концом текста. Если выделение
    /// продолжается на следующей строке, к строке добавляется ширина одного пробела (как в Word у переноса).
    /// </summary>
    internal sealed class SelectionRenderer : IBackgroundRenderer
    {
        private readonly BlockEditor _editor;

        public SelectionRenderer(BlockEditor editor)
        {
            _editor = editor;
        }

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            var selection = _editor.TextArea.Selection;
            if (selection.IsEmpty || !textView.VisualLinesValid)
            {
                return;
            }

            var accent = _editor.ThemeBrush("Accent") is ISolidColorBrush solid ? solid.Color : Colors.SteelBlue;
            var brush = new SolidColorBrush(accent, _editor.TextArea.IsFocused ? 0.28 : 0.16);
            var segment = selection.SurroundingSegment;
            foreach (var rect in SelectionRects(textView, segment.Offset, segment.EndOffset))
            {
                drawingContext.FillRectangle(brush, rect);
            }
        }

        public static IEnumerable<Rect> SelectionRects(TextView textView, int start, int end)
        {
            foreach (var line in textView.VisualLines)
            {
                var lineStart = line.FirstDocumentLine.Offset;
                var lineEnd = line.LastDocumentLine.EndOffset;
                if (end < lineStart || start > lineEnd)
                {
                    continue;
                }

                var startColumn = line.GetVisualColumn(Math.Clamp(start, lineStart, lineEnd) - lineStart);
                var endColumn = line.GetVisualColumn(Math.Clamp(end, lineStart, lineEnd) - lineStart);
                var rowStart = 0;
                foreach (var row in line.TextLines)
                {
                    var rowEnd = rowStart + row.Length;
                    var from = Math.Max(startColumn, rowStart);
                    var to = Math.Min(endColumn, rowEnd);
                    if (from < to)
                    {
                        var left = line.GetTextLineVisualXPosition(row, from);
                        var right = line.GetTextLineVisualXPosition(row, to);
                        var lastOffset = lineStart + line.GetRelativeOffset(to - 1);
                        if (to == rowEnd && lastOffset < textView.Document.TextLength && char.IsWhiteSpace(textView.Document.GetCharAt(lastOffset)))
                        {
                            // Строка кончается пробелом переноса: его подсветка — шириной одного пробела, а не до края области.
                            var lastChar = line.GetTextLineVisualXPosition(row, to - 1);
                            right = Math.Min(right, lastChar + textView.WideSpaceWidth);
                        }

                        var top = line.GetTextLineVisualYPosition(row, VisualYPosition.LineTop) - textView.ScrollOffset.Y;
                        yield return new Rect(left - textView.ScrollOffset.X, top, Math.Max(1, right - left), row.Height);
                    }

                    rowStart = rowEnd;
                }
            }
        }
    }

    /// <summary>Прямоугольники подсветки текущего выделения (для проверок): по одному на строку переноса.</summary>
    public IReadOnlyList<Rect> SelectionRectangles()
    {
        var selection = TextArea.Selection;
        if (selection.IsEmpty)
        {
            return Array.Empty<Rect>();
        }

        // Select() сам сбрасывает строки, пересекающие выделение (TextView.Redraw(offset, length)):
        // до следующего прохода раскладки VisualLines ещё недействительны, а прямоугольники уже нужны.
        TextArea.TextView.EnsureVisualLines();
        var segment = selection.SurroundingSegment;
        return SelectionRenderer.SelectionRects(TextArea.TextView, segment.Offset, segment.EndOffset).ToList();
    }

    /// <summary>Волнистое подчёркивание слов с ошибками — как проверка орфографии WPF.</summary>
    private sealed class SpellingRenderer : IBackgroundRenderer
    {
        private readonly BlockEditor _editor;

        public SpellingRenderer(BlockEditor editor)
        {
            _editor = editor;
        }

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid || _editor.Misspellings.Count == 0)
            {
                return;
            }

            var pen = new Pen(_editor.ThemeBrush("Danger") ?? Brushes.Red, 1);
            foreach (var word in _editor.Misspellings)
            {
                var segment = new TextSegment { StartOffset = word.Start, Length = word.Length };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    var geometry = new StreamGeometry();
                    using (var context = geometry.Open())
                    {
                        var y = rect.Bottom - 1.5;
                        context.BeginFigure(new Point(rect.Left, y), false);
                        var up = true;
                        for (var x = rect.Left + 2; x <= rect.Right; x += 2)
                        {
                            context.LineTo(new Point(x, up ? y - 1.5 : y));
                            up = !up;
                        }

                        context.EndFigure(false);
                    }

                    drawingContext.DrawGeometry(null, pen, geometry);
                }
            }
        }
    }

    // ------------------------------------------------------------ контекстное меню

    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            return;
        }

        var position = GetPositionFromPoint(e.GetPosition(this));
        int? offset = position is { } p ? Document.GetOffset(p.Location) : null;
        var selection = TextArea.Selection.SurroundingSegment;
        if (offset is { } o && (TextArea.Selection.IsEmpty || o < selection.Offset || o > selection.EndOffset))
        {
            TextArea.ClearSelection();
            CaretOffset = o;
        }

        TextArea.Focus();
        Flush(); // узлы ссылки в меню — уже из модели
        AuthorMenus.Open(BuildContextMenu(offset), this);
        e.Handled = true;
    }

    /// <summary>Меню правки: варианты исправления слова под курсором, «Пропустить все», буфер обмена.</summary>
    public ContextMenu BuildContextMenu(int? offset)
    {
        var items = new List<Control>();
        if (offset is { } o && Misspellings.FirstOrDefault(m => o >= m.Start && o <= m.Start + m.Length) is { Length: > 0 } word)
        {
            var text = Document.GetText(word.Start, word.Length);
            var suggestions = _spellChecker.Suggest(text);
            foreach (var suggestion in suggestions)
            {
                var item = new MenuItem { Header = suggestion, FontWeight = FontWeight.SemiBold };
                item.Click += (_, _) =>
                {
                    Document.Replace(word.Start, word.Length, suggestion);
                    CaretOffset = word.Start + suggestion.Length;
                };
                items.Add(item);
            }

            if (suggestions.Count == 0)
            {
                items.Add(new MenuItem { Header = Loc.T("Author_NoSuggestions"), IsEnabled = false });
            }

            var ignore = new MenuItem { Header = Loc.T("Author_SkipAll") };
            ignore.Click += (_, _) => _spellChecker.Ignore(text);
            items.Add(ignore);

            // «Добавить в словарь» — только для ошибочного слова; успех/повтор/ошибка записи — сообщением в строку состояния.
            var addToDictionary = new MenuItem { Header = Loc.T("Author_AddToDictionary") };
            addToDictionary.Click += (_, _) =>
            {
                switch (_spellChecker.TryAddUserWord(text))
                {
                    case AddWordResult.Added:
                        StatusMessage?.Invoke(this, Loc.T("Author_WordAddedToDictionary", text));
                        break;
                    case AddWordResult.AlreadyExists:
                        StatusMessage?.Invoke(this, Loc.T("Author_WordAlreadyInDictionary", text));
                        break;
                    case AddWordResult.Failed:
                        StatusMessage?.Invoke(this, Loc.T("Author_WordDictionaryWriteFailed"));
                        break;
                }
            };
            items.Add(addToDictionary);
            items.Add(new Separator());
        }

        // Картинка под курсором (в том числе вставленная из Word): «Рисунок с нумерацией» — вынести в fig с подписью.
        if (ImageAt(offset) is not null)
        {
            var figure = new MenuItem { Header = Loc.T("Menu_ImageAsFigure"), FontWeight = FontWeight.SemiBold };
            figure.Click += (_, _) => ImageAsFigureRequested?.Invoke(this, EventArgs.Empty);
            items.Add(figure);
            items.Add(new Separator());
        }

        // Ссылка под курсором: окно её настройки (текст, адрес, область) и «Убрать ссылку» — текст остаётся.
        if (LinkAt(offset) is { } link)
        {
            var settings = new MenuItem { Header = Loc.T("Menu_LinkSettings"), FontWeight = FontWeight.SemiBold };
            settings.Click += (_, _) => LinkSettingsRequested?.Invoke(this, new ChipClickedEventArgs(link, this));
            items.Add(settings);
            if (link.Children.Count > 0)
            {
                var unlink = new MenuItem { Header = Loc.T("Menu_RemoveLink") };
                unlink.Click += (_, _) => UnwrapRequested?.Invoke(this, link);
                items.Add(unlink);
            }

            items.Add(new Separator());
        }

        var hasSelection = !TextArea.Selection.IsEmpty;
        var cut = new MenuItem { Header = Loc.T("Menu_Cut"), InputGesture = new KeyGesture(Key.X, KeyModifiers.Control), IsEnabled = hasSelection };
        cut.Click += (_, _) => CutFromContextMenu();
        var copy = new MenuItem { Header = Loc.T("Menu_Copy"), InputGesture = new KeyGesture(Key.C, KeyModifiers.Control), IsEnabled = hasSelection };
        copy.Click += (_, _) => CopyFromContextMenu();
        var paste = new MenuItem { Header = Loc.T("Author_Paste"), InputGesture = new KeyGesture(Key.V, KeyModifiers.Control) };
        paste.Click += (_, _) => _ = PastePlainTextAsync();
        items.Add(cut);
        items.Add(copy);
        items.Add(paste);

        var extra = new List<Control>();
        ContextMenuBuilding?.Invoke(this, extra);
        if (extra.Count > 0)
        {
            items.Add(new Separator());
            items.AddRange(extra);
        }

        return new ContextMenu { ItemsSource = items };
    }

    /// <summary>Изображение у позиции: плашка картинки или <c>image</c> в цепочке фразовых элементов; null — не картинка.</summary>
    public DitaNode? ImageAt(int? offset)
    {
        if (offset is not { } at || _content.Length == 0)
        {
            return null;
        }

        foreach (var index in new[] { at, at - 1 })
        {
            if (index < 0 || index >= _content.Length)
            {
                continue;
            }

            var chain = _content.ChainAt(index);
            if (chain.Chip is { Name: "image" } chip)
            {
                return chip;
            }

            if (chain.Nodes.LastOrDefault(n => n.Name == "image") is { } node)
            {
                return node;
            }
        }

        return null;
    }
    /// <summary>Ссылка (xref, link) у позиции: текст ссылки или её плашка; null — не ссылка.</summary>
    public DitaNode? LinkAt(int? offset)
    {
        if (offset is not { } o || _content.Length == 0)
        {
            return null;
        }

        foreach (var at in new[] { o, o - 1 })
        {
            if (at < 0 || at >= _content.Length)
            {
                continue;
            }

            var chain = _content.ChainAt(at);
            if (chain.Chip is { Name: "xref" or "link" } chip)
            {
                return chip;
            }

            if (chain.Nodes.LastOrDefault(n => n.Name is "xref" or "link") is { } node)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>«Настройка ссылки» в меню: оболочка открывает окно с текстом, адресом и областью ссылки.</summary>
    public event EventHandler<ChipClickedEventArgs>? LinkSettingsRequested;

    /// <summary>Убрать фразовый элемент (например, ссылку), оставив текст, — через оболочку, чтобы сохранить точку отмены.</summary>
    public event EventHandler<DitaNode>? UnwrapRequested;

    /// <summary>Убирает фразовый элемент <paramref name="node"/>: его текст остаётся без обёртки.</summary>
    public bool UnwrapInline(DitaNode node)
    {
        if (!_content.UnwrapNode(node))
        {
            return false;
        }

        CommitFormatting();
        return true;
    }

    // ------------------------------------------------------------ оформление

    private IBrush? ThemeBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;

    private FontFamily MonoFont =>
        this.TryFindResource("MonoFont", ActualThemeVariant, out var value) && value is FontFamily family
            ? family
            : new FontFamily("monospace");

    /// <summary>Оформление фразовых элементов по цепочкам символов.</summary>
    private sealed class InlineColorizer : DocumentColorizingTransformer
    {
        private readonly BlockEditor _editor;

        public InlineColorizer(BlockEditor editor)
        {
            _editor = editor;
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            var content = _editor._content;
            if (content.Length != CurrentContext.Document.TextLength)
            {
                return;
            }

            var mono = _editor.MonoFont;
            foreach (var span in content.Spans())
            {
                if (span.Chain.IsChip)
                {
                    continue;
                }

                var start = Math.Max(span.Start, line.Offset);
                var end = Math.Min(span.End, line.EndOffset);
                if (start >= end)
                {
                    continue;
                }

                var nodes = span.Chain.Nodes;

                // Блок помечен правкой целиком (выделение всего текста ставит пометку на блок) — цвет правки на всём тексте.
                var whole = InlineStyles.WholeBlockMark(nodes, content.Node);
                if (nodes.Count == 0 && whole is null)
                {
                    continue;
                }

                ChangeLinePart(start, end, element =>
                {
                    foreach (var node in nodes)
                    {
                        InlineStyles.Apply(element.TextRunProperties, node.Name, _editor.ThemeBrush, mono);
                        InlineStyles.ApplyFormatting(element.TextRunProperties, node, _editor.ThemeBrush);
                    }

                    if (whole is not null)
                    {
                        InlineStyles.ApplyTrackMarks(element.TextRunProperties, whole, _editor.ThemeBrush);
                    }
                });
            }
        }
    }

    /// <summary>Плашки на месте символа-заместителя: картинка, ссылка, сноска, комментарий…</summary>
    private sealed class ChipGenerator : VisualLineElementGenerator
    {
        private readonly BlockEditor _editor;

        public ChipGenerator(BlockEditor editor)
        {
            _editor = editor;
        }

        public override int GetFirstInterestedOffset(int startOffset)
        {
            var document = CurrentContext.Document;
            var end = CurrentContext.VisualLine.LastDocumentLine.EndOffset;
            return startOffset >= end ? -1 : document.IndexOf(InlineContent.ChipChar, startOffset, end - startOffset);
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            if (_editor._content.Length != CurrentContext.Document.TextLength)
            {
                return null;
            }

            var node = _editor._content.ChipAt(offset);
            return new InlineObjectElement(1, _editor.BuildChip(node));
        }
    }

    /// <summary>Свой вид плашки (например, картинка вместо подписи); null — обычная плашка.</summary>
    public Func<DitaNode, Control?>? ChipFactory { get; set; }

    /// <summary>Разрешает имя ключа в его текст — для подписи плашки пустого keyref. null — не разрешать.</summary>
    public Func<string, string?>? KeyTextResolver { get; set; }

    /// <summary>Подпись плашки вместо стандартной (например, номер перекрёстной ссылки); null — обычная.</summary>
    public Func<DitaNode, string?>? ChipLabelResolver { get; set; }

    /// <summary>Щелчок по плашке (без протаскивания): интерфейс открывает правку её атрибутов.</summary>
    public event EventHandler<ChipClickedEventArgs>? ChipClicked;

    private Control BuildChip(DitaNode? node)
    {
        var chip = CreateChip(node);
        if (node is not null)
        {
            _chipNodes.AddOrUpdate(chip, node);
        }

        return chip;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, DitaNode> _chipNodes = new();
    private (Control Chip, DitaNode Node, Point At)? _chipPress;

    private (Control Chip, DitaNode Node)? ChipUnder(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Control control && _chipNodes.TryGetValue(control, out var node))
            {
                return (control, node);
            }
        }

        return null;
    }

    private void OnChipPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _chipPress = null;
        if (e.GetCurrentPoint(TextArea).Properties.IsLeftButtonPressed && ChipUnder(e.Source) is var (chip, node) &&
            !(chip is ResizableImage image && image.IsThumb(e.Source))) // маркер размера — не щелчок по плашке
        {
            _chipPress = (chip, node, e.GetPosition(TextArea));
        }
    }

    private void OnChipPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_chipPress is not var (chip, node, at))
        {
            return;
        }

        _chipPress = null;
        var delta = e.GetPosition(TextArea) - at;
        if (delta.X * delta.X + delta.Y * delta.Y < 16)
        {
            ChipClicked?.Invoke(this, new ChipClickedEventArgs(node, chip));
        }
    }

    private Control CreateChip(DitaNode? node)
    {
        if (node is not null && ChipFactory?.Invoke(node) is { } custom)
        {
            return custom;
        }

        var label = node is null ? "?" : ChipLabelResolver?.Invoke(node) ?? InlineContent.DescribeChip(node, KeyTextResolver);
        var chip = new Border
        {
            Background = ThemeBrush("EditorChipBackground"),
            BorderBrush = ThemeBrush("EditorChipBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(1, 0, 1, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = label,
                FontSize = 11,
                FontFamily = MonoFont,
                Foreground = ThemeBrush("EditorChipText")
            }
        };

        if (node is not null)
        {
            ToolTip.SetTip(chip, Core.Model.XmlSerializer.ToXml(node));
        }

        return chip;
    }
}

/// <summary>Внутреннее фразовое выделение со сноской, расшифрованное из HTML-варианта буфера; <see cref="Handled"/> —
/// оболочка вставила его настоящей <c>fn</c> (простой текст вставлять не нужно).</summary>
public sealed class InlinePasteEventArgs(IReadOnlyList<DitaNode> nodes) : EventArgs
{
    public IReadOnlyList<DitaNode> Nodes { get; } = nodes;

    public bool Handled { get; set; }
}

/// <summary>Текст ячеек из буфера обмена; <see cref="Handled"/> — оболочка уже вставила его таблицей.</summary>
public sealed class TablePasteEventArgs : EventArgs
{
    public TablePasteEventArgs(string text) => Text = text;

    public string Text { get; }

    public bool Handled { get; set; }
}

/// <summary>Плашка, по которой щёлкнули, и её представление (место для окна правки).</summary>
public sealed class ChipClickedEventArgs : EventArgs
{
    public ChipClickedEventArgs(DitaNode node, Control control)
    {
        Node = node;
        Control = control;
    }

    public DitaNode Node { get; }

    public Control Control { get; }
}
