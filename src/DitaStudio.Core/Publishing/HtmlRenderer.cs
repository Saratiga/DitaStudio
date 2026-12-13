using System.Text;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;
using DitaStudio.Core.Validation;

namespace DitaStudio.Core.Publishing;

public sealed class RenderOptions
{
    public Labels Labels { get; set; } = Labels.Russian;

    public bool ShowDraftComments { get; set; }

    /// <summary>
    /// Показывать правки track changes пометками (цвет, зачёркивание). В публикации и в «Страницах (живой)» — false:
    /// правки там уже применены к тексту (удалённое не попало, вставленное идёт обычным текстом), а в предпросмотре
    /// HTML пометки остаются, чтобы правку можно было осознанно принять или отклонить.
    /// </summary>
    public bool ShowTrackedMarks { get; set; } = true;

    /// <summary>Ссылка на топик по абсолютному пути и идентификатору — возвращает href в выходном формате.</summary>
    public Func<string, string?, string>? TopicLink { get; set; }

    /// <summary>Преобразование пути к изображению в src выходного документа.</summary>
    public Func<string, string>? ImageSource { get; set; }

    /// <summary>Условная фильтрация: возвращает false, если элемент нужно исключить.</summary>
    public Func<DitaNode, bool>? Filter { get; set; }

    /// <summary>Правила подсветки (action="flag" из .ditaval) — цвет/фон/начертание по атрибуту.</summary>
    public IReadOnlyList<DitavalFlagRule>? FlagRules { get; set; }

    /// <summary>Правила passthrough из .ditaval: значение атрибута попадает в HTML как data-атрибут.</summary>
    public IReadOnlyList<DitavalPassthroughRule>? PassthroughRules { get; set; }

    public bool NumberFiguresAndTables { get; set; } = true;

    /// <summary>Вместо картинки, которой нет на диске, выводится заметная плашка «Картинка не найдена: путь» (предпросмотр).</summary>
    public bool MarkMissingImages { get; set; }

    public CaptionSeparator CaptionSeparator { get; set; } = CaptionSeparator.Period;

    /// <summary>Номера заголовков и нумерованных абзацев (один счётчик на издание); null — без номеров.</summary>
    public HeadingNumbering? Numbering { get; set; }

    /// <summary>Уровень текущего топика в карте — для номеров (страница сайта рисуется с h1).</summary>
    public int? TopicLevel { get; set; }

    /// <summary>Строка карты текущего топика — «без номера» (toc="no").</summary>
    public bool TopicUnnumbered { get; set; }

    /// <summary>Цепочка имён областей ключей (keyscope) для топика, который сейчас рендерится —
    /// см. MapItem.KeyScopeChain. Публикатор обновляет её перед каждым RenderTopic.</summary>
    public IReadOnlyList<string>? CurrentKeyScope { get; set; }

    /// <summary>Связанные топики из таблицы соответствий (reltable) для топика, который сейчас
    /// рендерится — см. MapTree.RelatedLinks. Публикатор обновляет перед каждым RenderTopic.</summary>
    public IReadOnlyList<MapTree.RelatedLink>? RelatedTopics { get; set; }

    /// <summary>Однофайловая сборка: все топики живут в одном HTML, поэтому голый id элемента
    /// (например, note id="warn1") может повторяться в разных топиках. Когда включено, id элементов
    /// и вложенных топиков получают тот же префикс "имяФайла--", что и HtmlPublisher.AnchorFor —
    /// иначе xref на file.dita#topicId/elementId целится в несуществующий якорь.</summary>
    public bool SingleFileAnchors { get; set; }

    /// <summary>
    /// Номера целей перекрёстных ссылок на всё издание (рисунки, таблицы, пункты, сноски): публикатор создаёт один на
    /// издание и заменяет метки в готовом тексте (<see cref="CrossReferenceLabels.Resolve"/>). null — у отрисовщика свой,
    /// метки заменяются в конце каждого топика.
    /// </summary>
    public CrossReferenceLabels? CrossReferences { get; set; }
}

/// <summary>
/// Преобразование DITA в HTML. Обрабатывает базовые типы топиков, домены
/// и таблицы CALS; неизвестные элементы выводятся по их отображению из каталога.
/// </summary>
public sealed partial class HtmlRenderer
{
    private readonly DitaProject _project;
    private readonly RenderOptions _options;
    private readonly DitaCatalog _catalog;

    private DitaDocument _document = null!;
    private List<DitaNode> _footnotes = new();
    private readonly List<IndexEntry> _indexTerms = new();
    private string? _currentTopicHref;
    private int _figureNumber;
    private int _tableNumber;

    public HtmlRenderer(DitaProject project, RenderOptions? options = null)
    {
        _project = project;
        _catalog = project.Catalog;
        _options = options ?? new RenderOptions();
        _ownCrossReferences = _options.CrossReferences is null;
        _xrefs = _options.CrossReferences ?? new CrossReferenceLabels();
    }

    private readonly CrossReferenceLabels _xrefs;
    private readonly bool _ownCrossReferences;

    /// <summary>Номера и подписи целей перекрёстных ссылок, записанные при отрисовке.</summary>
    public CrossReferenceLabels CrossReferences => _xrefs;

    /// <summary>Последний выданный номер заголовка (для подписи ссылки на раздел).</summary>
    private string? _lastHeadingNumber;

    public int FigureNumber
    {
        get => _figureNumber;
        set => _figureNumber = value;
    }

    public int TableNumber
    {
        get => _tableNumber;
        set => _tableNumber = value;
    }

    private Labels L => _options.Labels;

    /// <summary>Отрисовывает один топик. headingLevel = 1 для отдельной страницы.</summary>
    public string RenderTopic(DitaDocument document, DitaNode topic, int headingLevel = 1)
    {
        if (_nestedDepth == 0)
        {
            _levelOffset = (_options.TopicLevel ?? headingLevel) - headingLevel;
            TopicNumber = null;
        }

        _document = document;
        _footnotes = new List<DitaNode>();

        var sb = new StringBuilder();
        var def = _catalog.Get(topic.Name);
        var cls = def?.ClassAttr.Contains("concept/concept") == true ? "concept"
            : def?.ClassAttr.Contains("task/task") == true ? "task"
            : def?.ClassAttr.Contains("reference/reference") == true ? "reference"
            : def?.ClassAttr.Contains("troubleshooting/") == true ? "troubleshooting"
            : def?.ClassAttr.Contains("glossentry/") == true ? "glossentry"
            : "topic";

        var id = topic.GetAttribute("id");
        _currentTopicHref = _options.TopicLink?.Invoke(document.FilePath ?? string.Empty, id);
        sb.Append("<article class=\"").Append(cls).Append('"');
        if (!string.IsNullOrEmpty(id))
        {
            sb.Append(" id=\"").Append(Escape(PrefixedId(id!))).Append('"');
        }

        sb.Append(">\n");

        foreach (var child in topic.ElementChildren())
        {
            if (!Include(child))
            {
                continue;
            }

            switch (child.Name)
            {
                case "title" when DitaValidator.IsEmptyTitle(child):
                    // Топик без заголовка (например, из одной таблицы) — пустой заголовок не печатается.
                    break;

                case "title":
                case "glossterm":
                    _lastHeadingNumber = null;
                    var topicHeadingNumber = HeadingNumber(headingLevel, _options.TopicUnnumbered || TocRules.IsUnnumbered(child));
                    _xrefs.Record(document.FilePath, id, XrefTargetKind.Topic, null, _lastHeadingNumber, child.InnerText);
                    sb.Append('<').Append(H(headingLevel)).Append(OptionalClassAttr(child))
                      .Append('>')
                      .Append(topicHeadingNumber)
                      .Append(RenderInlineChildren(child))
                      .Append("</").Append(H(headingLevel)).Append(">\n");
                    break;

                case "shortdesc":
                    sb.Append("<p class=\"shortdesc\">").Append(RenderInlineChildren(child)).Append("</p>\n");
                    break;

                case "abstract":
                case "glossdef":
                    sb.Append("<div class=\"abstract\">").Append(RenderChildren(child, headingLevel)).Append("</div>\n");
                    break;

                case "prolog":
                    CollectPrologIndexTerms(child); // в тексте пролога нет, но его термины входят в указатель
                    break;

                case "titlealts":
                    break;

                case "body":
                case "conbody":
                case "refbody":
                case "taskbody":
                case "troublebody":
                case "glossBody":
                case "learningBasebody":
                case "learningOverviewbody":
                case "learningContentbody":
                case "learningSummarybody":
                case "learningAssessmentbody":
                case "learningPlanbody":
                    sb.Append(RenderChildren(child, headingLevel));
                    break;

                case "related-links":
                    sb.Append(RenderRelatedLinks(child));
                    break;

                default:
                    if (_catalog.Get(child.Name)?.IsTopicType == true)
                    {
                        sb.Append(RenderNestedTopic(document, child, headingLevel + 1));
                    }
                    else
                    {
                        sb.Append(RenderNode(child, headingLevel));
                    }

                    break;
            }
        }

        sb.Append(RenderFootnotes());
        sb.Append(RenderReltableLinks());
        sb.Append("</article>\n");
        var html = sb.ToString();
        // Свой набор номеров (предпросмотр одного топика): метки ссылок заменяются сразу; у издания — после всех топиков.
        return _ownCrossReferences && _nestedDepth == 0 ? _xrefs.Resolve(html, Escape) : html;
    }

    /// <summary>
    /// Заголовок раздела без своего топика — строка карты <c>topichead</c> (<see cref="MapItem.IsHeadingOnly"/>) в едином HTML и PDF:
    /// номер идёт тем же счётчиком, что у заголовков топиков, <see cref="TopicNumber"/> — для оглавления.
    /// </summary>
    public string RenderHeadingOnly(string title, int headingLevel, string? anchor)
    {
        _levelOffset = (_options.TopicLevel ?? headingLevel) - headingLevel;
        TopicNumber = null;
        var sb = new StringBuilder("<article class=\"topichead\"");
        if (!string.IsNullOrEmpty(anchor))
        {
            sb.Append(" id=\"").Append(Escape(anchor!)).Append('"');
        }

        sb.Append(">\n<").Append(H(headingLevel)).Append('>')
          .Append(HeadingNumber(headingLevel, _options.TopicUnnumbered))
          .Append(Escape(title))
          .Append("</").Append(H(headingLevel)).Append(">\n</article>\n");
        return sb.ToString();
    }

    /// <summary>Автоматический блок «Смотрите также» из таблицы соответствий (reltable) —
    /// отдельно от авторского related-links, который топик мог указать в разметке сам.</summary>
    private string RenderReltableLinks()
    {
        if (_options.RelatedTopics is null || _options.RelatedTopics.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder("<nav class=\"related-links reltable-links\">\n<h2>")
            .Append(Escape(L.RelatedLinks)).Append("</h2>\n<ul>\n");

        foreach (var link in _options.RelatedTopics)
        {
            var reference = new DitaReference(link.Path, link.TopicId, null, link.Path);
            var title = TitleOf(reference) ?? System.IO.Path.GetFileNameWithoutExtension(link.Path);
            var target = _options.TopicLink?.Invoke(link.Path, link.TopicId) ?? "#";
            sb.Append("<li><a href=\"").Append(Escape(target)).Append("\">")
              .Append(Escape(title)).Append("</a></li>\n");
        }

        sb.Append("</ul>\n</nav>\n");
        return sb.ToString();
    }

    private string RenderNestedTopic(DitaDocument document, DitaNode topic, int level)
    {
        var savedFootnotes = _footnotes;
        var savedHref = _currentTopicHref;
        var savedRelated = _options.RelatedTopics;
        _options.RelatedTopics = null; // связи reltable относятся к topicref карты, а не к вложенным топикам файла
        _nestedDepth++;
        var savedUnnumbered = _options.TopicUnnumbered;
        _options.TopicUnnumbered = false;
        var html = RenderTopic(document, topic, Math.Min(level, 6));
        _options.TopicUnnumbered = savedUnnumbered;
        _nestedDepth--;
        _footnotes = savedFootnotes;
        _currentTopicHref = savedHref;
        _options.RelatedTopics = savedRelated;
        return html;
    }

    private static string H(int level) => "h" + Math.Clamp(level, 1, 6);

    // Уровень заголовка в издании = уровень в разметке страницы + сдвиг (страница сайта — всегда h1).
    private int _levelOffset;
    private int _nestedDepth;

    /// <summary>Номер заголовка самого топика («2.3») после <see cref="RenderTopic"/>; null — заголовки не нумеруются или у топика нет заголовка. Нужен оглавлению.</summary>
    public string? TopicNumber { get; private set; }

    /// <summary>Номер заголовка «2.3 » в разметке (или пусто) — счётчик идёт по всем заголовкам издания.</summary>
    private string HeadingNumber(int pageLevel, bool unnumbered)
    {
        if (_options.Numbering?.Heading(pageLevel + _levelOffset, unnumbered) is not { } number)
        {
            return string.Empty;
        }

        _lastHeadingNumber = number;

        if (_nestedDepth == 0 && TopicNumber is null)
        {
            TopicNumber = number; // первый заголовок верхнего уровня — заголовок самого топика
        }

        return $"<span class=\"heading-number\">{number}</span> ";
    }

    private bool Include(DitaNode node) => _options.Filter?.Invoke(node) ?? true;
}
