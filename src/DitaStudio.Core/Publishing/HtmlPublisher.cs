using System.Text;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Validation;
using DitaStudio.Core.Localization;

namespace DitaStudio.Core.Publishing;

public sealed class PublishOptions
{
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>Собрать всё в один HTML-файл (удобно для печати в PDF).</summary>
    public bool SingleFile { get; set; }

    public bool ShowDraftComments { get; set; }

    /// <summary>Язык подписей публикации («Содержание»/«Contents»). null — по <c>xml:lang</c> карты или документа, нет его — по языку интерфейса.</summary>
    public string? Language { get; set; }

    /// <summary>Условная фильтрация: атрибут -> значения, которые нужно исключить.</summary>
    public Dictionary<string, HashSet<string>> ExcludeConditions { get; } = new(StringComparer.Ordinal);

    /// <summary>Атрибуты, у которых исключены все значения, кроме возвращённых <see cref="IncludeConditions"/> (.ditaval: exclude без val).</summary>
    public HashSet<string> ExcludeUnlistedConditions { get; } = new(StringComparer.Ordinal);

    /// <summary>Возвращаемые значения (.ditaval: include) для атрибутов из <see cref="ExcludeUnlistedConditions"/>.</summary>
    public Dictionary<string, HashSet<string>> IncludeConditions { get; } = new(StringComparer.Ordinal);

    /// <summary>Правила подсветки (action="flag" из .ditaval) — цвет/фон/начертание по атрибуту.</summary>
    public List<DitavalFlagRule> FlagConditions { get; } = new();

    /// <summary>Правила passthrough из .ditaval: значение атрибута выводится в HTML как data-атрибут.</summary>
    public List<DitavalPassthroughRule> PassthroughConditions { get; } = new();

    public bool CopyImages { get; set; } = true;

    /// <summary>Растеризатор SVG для DOCX; null — SVG в DOCX заменяется плашкой с именем файла.</summary>
    public IImageRasterizer? ImageRasterizer { get; set; }

    /// <summary>Вместо картинки, которой нет на диске, — плашка «Картинка не найдена» (предпросмотр).</summary>
    public bool MarkMissingImages { get; set; }
}

public sealed class PublishResult
{
    public PublishResult(string entryFile, IReadOnlyList<string> files, IReadOnlyList<string> warnings)
    {
        EntryFile = entryFile;
        Files = files;
        Warnings = warnings;
    }

    public string EntryFile { get; }

    public IReadOnlyList<string> Files { get; }

    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>Заголовок для навигации предпросмотра: якорь в HTML, название и уровень вложенности.</summary>
public sealed record PreviewHeading(string Id, string Title, int Level);

/// <summary>
/// Сборка публикации: карта превращается в набор HTML-страниц с оглавлением
/// или в один файл, пригодный для печати в PDF.
/// </summary>
public sealed class HtmlPublisher
{
    private readonly DitaProject _project;

    public HtmlPublisher(DitaProject project)
    {
        _project = project;
    }

    public PublishResult Publish(string mapPath, PublishOptions options)
    {
        var tree = MapTree.Build(_project, mapPath, node => PublishFilter.IsIncluded(node, options));
        var labels = Labels.For(options.Language ?? DocumentLanguage.ForPublication(_project.TryGetDocument(mapPath)));
        var warnings = new List<string>();
        var written = new List<string>();

        Directory.CreateDirectory(options.OutputDirectory);

        var topics = tree.PublicationOrder.ToList();
        var fileNames = AssignFileNames(topics);
        var mediaMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var cssPath = Path.Combine(options.OutputDirectory, "style.css");
        File.WriteAllText(cssPath, Assets.StyleSheet, new UTF8Encoding(false));
        written.Add(cssPath);

        var customCss = LoadCustomCss(out var customCssWarning);
        if (customCssWarning is not null)
        {
            warnings.Add(customCssWarning);
        }

        string ImageSource(string absolute)
        {
            if (!options.CopyImages)
            {
                return absolute.Replace('\\', '/');
            }

            if (mediaMap.TryGetValue(absolute, out var existing))
            {
                return existing;
            }

            if (!File.Exists(absolute))
            {
                warnings.Add(Loc.T("Core_ImageNotFound0", absolute));
                return Path.GetFileName(absolute);
            }

            var mediaDir = Path.Combine(options.OutputDirectory, "media");
            Directory.CreateDirectory(mediaDir);
            var name = Path.GetFileName(absolute);
            var target = Path.Combine(mediaDir, name);
            var counter = 1;
            while (File.Exists(target) &&
                   !string.Equals(Path.GetFullPath(target), absolute, StringComparison.OrdinalIgnoreCase))
            {
                name = $"{Path.GetFileNameWithoutExtension(absolute)}-{counter++}{Path.GetExtension(absolute)}";
                target = Path.Combine(mediaDir, name);
            }

            try
            {
                File.Copy(absolute, target, true);
                written.Add(target);
            }
            catch (Exception ex)
            {
                warnings.Add(Loc.T("Core_CouldNotCopy01", absolute, ex.Message));
            }

            var relative = "media/" + name;
            mediaMap[absolute] = relative;
            return relative;
        }

        var renderOptions = new RenderOptions
        {
            Labels = labels,
            ShowDraftComments = options.ShowDraftComments,
            ImageSource = ImageSource,
            Filter = node => PublishFilter.IsIncluded(node, options),
            FlagRules = options.FlagConditions,
            PassthroughRules = options.PassthroughConditions,
            Numbering = new HeadingNumbering(_project.DocxLayout.NumberHeadings, _project.DocxLayout.NumberingDepth),
            NumberFiguresAndTables = _project.DocxLayout.NumberFiguresAndTables,
            CaptionSeparator = _project.DocxLayout.CaptionSeparator,
            MarkMissingImages = options.MarkMissingImages,
            // Номера рисунков, таблиц, пунктов для перекрёстных ссылок — одни на всё издание.
            CrossReferences = new CrossReferenceLabels()
        };

        if (options.SingleFile)
        {
            renderOptions.SingleFileAnchors = true;
            renderOptions.TopicLink = (path, id) =>
            {
                var full = Path.GetFullPath(path);
                if (fileNames.TryGetValue(full, out _))
                {
                    return "#" + AnchorFor(full, id ?? RootIdOf(full));
                }

                return id is null ? "#" : "#" + id;
            };

            var entry = PublishSingleFile(tree, renderOptions, options, labels, customCss);
            written.Add(entry);
            return new PublishResult(entry, written, warnings);
        }

        renderOptions.TopicLink = (path, id) =>
        {
            var full = Path.GetFullPath(path);
            if (fileNames.TryGetValue(full, out var name))
            {
                return id is null ? name : $"{name}#{id}";
            }

            return Path.GetFileName(path);
        };

        var renderer = new HtmlRenderer(_project, renderOptions);

        // Страницы пишутся после обхода всех топиков: ссылка на указатель в навигации нужна и на первых страницах,
        // а есть ли термины, известно только после рендера последнего топика.
        var pages = new List<(string OutPath, MapItem Item, string Body)>();
        var numbers = new Dictionary<MapItem, string>(ReferenceEqualityComparer.Instance);

        for (var i = 0; i < topics.Count; i++)
        {
            var item = topics[i];
            var path = item.TargetPath!;
            var doc = _project.TryGetDocument(path);
            if (doc is null)
            {
                warnings.Add(Loc.T("Core_CouldNotRead0", path));
                continue;
            }

            var expanded = RefResolver.ExpandConrefs(_project, doc);
            var topicNode = item.TargetTopicId is null
                ? expanded.Root
                : RefResolver.FindById(expanded.Root, item.TargetTopicId) ?? expanded.Root;

            renderOptions.CurrentKeyScope = item.KeyScopeChain;
            renderOptions.TopicLevel = Math.Clamp(item.Level, 1, 9);
            renderOptions.TopicUnnumbered = TocRules.IsHiddenInMap(item.Node);
            renderOptions.RelatedTopics = tree.RelatedLinks.TryGetValue(Path.GetFullPath(path), out var related) ? related : null;
            var body = renderer.RenderTopic(expanded, topicNode);
            var previous = i > 0 ? topics[i - 1] : null;
            var next = i + 1 < topics.Count ? topics[i + 1] : null;
            if (renderer.TopicNumber is { } number)
            {
                numbers[item] = number;
            }

            pages.Add((Path.Combine(options.OutputDirectory, fileNames[Path.GetFullPath(path)]), item, body + Pager(previous, next, fileNames)));
        }

        var hasIndex = renderer.HasIndexTerms;
        var toc = BuildToc(tree, fileNames, null, hasIndex ? (IndexPageName, labels.Index, false) : null, numbers);
        foreach (var (outPath, item, pageBody) in pages)
        {
            var pageToc = BuildToc(tree, fileNames, item, hasIndex ? (IndexPageName, labels.Index, false) : null, numbers);
            var resolvedBody = renderOptions.CrossReferences.Resolve(pageBody, HtmlRenderer.Escape);
            File.WriteAllText(outPath, Page(item.Title, pageToc, resolvedBody, labels, customCss), new UTF8Encoding(false));
            written.Add(outPath);
        }

        if (hasIndex)
        {
            var indexTermsPath = Path.Combine(options.OutputDirectory, IndexPageName);
            var indexTermsBody = "<h1>" + HtmlRenderer.Escape(labels.Index) + "</h1>\n" + renderer.RenderIndexSection(heading: false);
            File.WriteAllText(indexTermsPath,
                Page(labels.Index, BuildToc(tree, fileNames, null, (IndexPageName, labels.Index, true), numbers), indexTermsBody, labels, customCss),
                new UTF8Encoding(false));
            written.Add(indexTermsPath);
        }

        var indexPath = Path.Combine(options.OutputDirectory, "index.html");
        if (!written.Any(w => string.Equals(w, indexPath, StringComparison.OrdinalIgnoreCase)))
        {
            var first = topics.FirstOrDefault();
            var indexBody = new StringBuilder()
                .Append("<h1>").Append(HtmlRenderer.Escape(tree.Root.Title)).Append("</h1>\n")
                .Append(first is null
                    ? "<p>В карте нет топиков.</p>"
                    : $"<p><a href=\"{fileNames[Path.GetFullPath(first.TargetPath!)]}\">{HtmlRenderer.Escape(first.Title)}</a></p>")
                .ToString();
            File.WriteAllText(indexPath, Page(tree.Root.Title, toc, indexBody, labels, customCss), new UTF8Encoding(false));
            written.Add(indexPath);
        }

        return new PublishResult(indexPath, written, warnings);
    }

    private string PublishSingleFile(
        MapTree tree,
        RenderOptions renderOptions,
        PublishOptions options,
        Labels labels,
        string? customCss)
    {
        var body = BuildSingleFileBody(tree, renderOptions, labels);
        var html = Page(tree.Root.Title, null, body, labels, customCss);
        var outPath = Path.Combine(options.OutputDirectory, SafeFileName(tree.Root.Title) + ".html");
        File.WriteAllText(outPath, html, new UTF8Encoding(false));
        return outPath;
    }

    /// <summary>
    /// Тело «единого HTML» издания без оболочки страницы: титульная картинка, заголовок карты, оглавление, все топики
    /// в порядке <see cref="MapTree.PublicationOrderWithHeadings"/> (вместе с разделами-заголовками), предметный указатель
    /// и подставленные перекрёстные ссылки. Его используют и публикация в один файл, и «Страницы (живой)» карты.
    /// </summary>
    private string BuildSingleFileBody(MapTree tree, RenderOptions renderOptions, Labels labels, bool withTocPageNumbers = false)
    {
        var layout = _project.DocxLayout;
        var renderer = new HtmlRenderer(_project, renderOptions);
        var body = new StringBuilder();
        var frontMatter = false;

        if (layout.TitlePage)
        {
            var titlePage = new StringBuilder();
            if (layout.TitleImage.Length > 0 && DocxLayout.ResolveImage(_project.RootPath, layout.TitleImage) is { } titleImage)
            {
                var align = layout.TitleImageAlignment switch
                {
                    DocxHeaderAlignment.Left => "left",
                    DocxHeaderAlignment.Right => "right",
                    _ => "center"
                };
                titlePage.Append("<div class=\"title-image\" style=\"text-align:").Append(align).Append("\"><img src=\"")
                    .Append(HtmlRenderer.Escape(renderOptions.ImageSource?.Invoke(titleImage) ?? titleImage)).Append("\" style=\"height:")
                    .Append(layout.TitleImageHeightMm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("mm;max-width:100%\" alt=\"\"></div>\n");
            }

            if (layout.TitlePageMapTitle)
            {
                titlePage.Append("<h1 class=\"book-title\">").Append(HtmlRenderer.Escape(tree.Root.Title)).Append("</h1>\n");
            }

            if (layout.Subtitle.Length > 0)
            {
                titlePage.Append("<p class=\"book-subtitle\">").Append(HtmlRenderer.Escape(layout.Subtitle)).Append("</p>\n");
            }

            if (layout.Author.Length > 0)
            {
                titlePage.Append("<p class=\"title-author\">").Append(HtmlRenderer.Escape(layout.Author)).Append("</p>\n");
            }

            if (layout.TitlePageDate)
            {
                titlePage.Append("<p class=\"title-author\">")
                    .Append(HtmlRenderer.Escape(DateTime.Now.ToString("d MMMM yyyy", CultureFor(layout.Language))))
                    .Append("</p>\n");
            }

            if (titlePage.Length > 0)
            {
                body.Append("<div class=\"title-page\">\n").Append(titlePage).Append("</div>\n");
                frontMatter = true;
                if (layout.TableOfContents)
                {
                    // Титул и оглавление — на разных листах, как в DOCX.
                    body.Append("<div class=\"page-break-before\"></div>\n");
                }
            }
        }
        else
        {
            // Титульной страницы нет: название карты — обычным заголовком издания.
            body.Append("<h1 class=\"book-title\">").Append(HtmlRenderer.Escape(tree.Root.Title)).Append("</h1>\n");
        }

        var tocTitle = layout.TocTitle.Length > 0 ? layout.TocTitle : labels.Contents;
        var tocSlot = body.Length; // оглавление вставляется после обхода топиков: номера разделов известны только после их отрисовки
        var topicNumbers = new Dictionary<MapItem, string>(ReferenceEqualityComparer.Instance);
        var headAnchors = new Dictionary<MapItem, string>(ReferenceEqualityComparer.Instance);
        var sections = tree.PublicationOrderWithHeadings.ToList();

        // Классы разрыва страницы перед топиком: выбор строки карты (page-break-before / page-break-none) главнее
        // настройки «каждый топик верхнего уровня — с новой страницы»; без выбора — по настройке.
        string BreakClass(MapItem entry)
        {
            var choice = TopicPageBreak.Of(entry.Node);
            var newPage = choice == true || (choice is null && layout.PageBreakBeforeTopLevel && entry.Level == 1);
            return newPage ? " " + TopicPageBreak.Before : choice == false ? " " + TopicPageBreak.None : string.Empty;
        }

        foreach (var item in sections)
        {
            if (item.IsHeadingOnly)
            {
                // Раздел карты без своего топика (topichead) — только заголовок своего уровня.
                var headAnchor = "head-" + (headAnchors.Count + 1);
                headAnchors[item] = headAnchor;
                body.Append("<div class=\"topic-chunk").Append(item.Level == 1 ? " chapter-heading" : string.Empty)
                    .Append(BreakClass(item))
                    .Append("\" id=\"").Append(headAnchor).Append("\">\n");
                renderOptions.TopicLevel = Math.Clamp(item.Level, 1, 9);
                renderOptions.TopicUnnumbered = TocRules.IsHiddenInMap(item.Node);
                body.Append(renderer.RenderHeadingOnly(item.Title, Math.Clamp(item.Level, 1, 5), null));
                body.Append("</div>\n");
                if (renderer.TopicNumber is { } headNumber)
                {
                    topicNumbers[item] = headNumber;
                }

                continue;
            }

            var doc = _project.TryGetDocument(item.TargetPath!);
            if (doc is null)
            {
                continue;
            }

            var expanded = RefResolver.ExpandConrefs(_project, doc);
            var topicNode = item.TargetTopicId is null
                ? expanded.Root
                : RefResolver.FindById(expanded.Root, item.TargetTopicId) ?? expanded.Root;

            var anchor = AnchorFor(Path.GetFullPath(item.TargetPath!), item.TargetTopicId ?? doc.Root.GetAttribute("id"));
            var level = Math.Clamp(item.Level, 1, 5);
            body.Append("<div class=\"topic-chunk").Append(level == 1 ? " chapter-heading" : string.Empty)
                .Append(BreakClass(item))
                .Append("\" id=\"").Append(anchor).Append("\">\n");
            renderOptions.CurrentKeyScope = item.KeyScopeChain;
            renderOptions.TopicLevel = Math.Clamp(item.Level, 1, 9);
            renderOptions.TopicUnnumbered = TocRules.IsHiddenInMap(item.Node);
            renderOptions.RelatedTopics = tree.RelatedLinks.TryGetValue(Path.GetFullPath(item.TargetPath!), out var related)
                ? related
                : null;
            body.Append(renderer.RenderTopic(expanded, topicNode, level));
            body.Append("</div>\n");
            if (renderer.TopicNumber is { } topicNumber)
            {
                topicNumbers[item] = topicNumber;
            }
        }

        var front = new StringBuilder();
        if (layout.TableOfContents)
        {
            var depthLimit = Math.Clamp(layout.TocDepth, 1, 6);
            var toc = new StringBuilder("<nav class=\"toc toc-inline\">\n<h2 class=\"toc-title\">").Append(HtmlRenderer.Escape(tocTitle)).Append("</h2>\n<ul>\n");
            foreach (var item in sections.Where(i => TocRules.Includes(_project, i) && Math.Clamp(i.Level, 1, 6) <= depthLimit))
            {
                var anchor = headAnchors.TryGetValue(item, out var headAnchor)
                    ? headAnchor
                    : AnchorFor(Path.GetFullPath(item.TargetPath!), item.TargetTopicId ?? RootIdOf(Path.GetFullPath(item.TargetPath!)));
                var depth = Math.Clamp(item.Level, 1, 6);
                var hasNumber = topicNumbers.TryGetValue(item, out var number);
                toc.Append("<li class=\"lvl").Append(depth).Append(hasNumber ? " has-num" : string.Empty).Append("\" style=\"margin-left:")
                   .Append(Math.Max(0, item.Level - 1) * 16).Append("px\">");
                if (hasNumber)
                {
                    toc.Append("<span class=\"num\">").Append(HtmlRenderer.Escape(number!)).Append("</span> ");
                }

                toc.Append("<a class=\"text\" href=\"#").Append(anchor).Append("\">").Append(HtmlRenderer.Escape(item.Title)).Append("</a>");
                if (withTocPageNumbers)
                {
                    // Слева название, справа номер страницы (как в Word): точки-выноски и номер проставляет скрипт «Страниц (живой)».
                    toc.Append("<span class=\"leader\"></span><span class=\"page\"></span>");
                }

                toc.Append("</li>\n");
            }

            toc.Append("</ul>\n</nav>\n");
            front.Append(toc);
        }

        // Разрыв страницы после титула и оглавления; при «каждый топик верхнего уровня — с новой страницы» его даёт первый
        // топик, а если разрыв уже стоит у первого топика из карты — второй разрыв дал бы пустой лист.
        var firstStartsNewPage = sections.Count > 0 && BreakClass(sections[0]).Contains(TopicPageBreak.Before, StringComparison.Ordinal);
        if ((frontMatter || layout.TableOfContents) && !layout.PageBreakBeforeTopLevel && !firstStartsNewPage)
        {
            front.Append("<div class=\"page-break-before\"></div>\n");
        }

        body.Insert(tocSlot, front.ToString());

        body.Append(renderer.RenderIndexSection());

        var resolved = renderOptions.CrossReferences?.Resolve(body.ToString(), HtmlRenderer.Escape) ?? body.ToString();
        return resolved;
    }

    private static System.Globalization.CultureInfo CultureFor(string language)
    {
        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(language);
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        }
    }

    /// <summary>
    /// Единый HTML всего издания в памяти — без записи файлов и копирования картинок: картинки по абсолютным
    /// <c>file:///</c>-адресам (как в <see cref="RenderMapPagedParts"/>), поэтому предпросмотр подхватывает их напрямую.
    /// Тело — то же, что у публикации в один файл (<see cref="BuildSingleFileBody"/>): заголовок карты, оглавление,
    /// все топики и разделы-заголовки, предметный указатель.
    /// </summary>
    public string RenderMapPreviewInMemory(string mapPath, PublishOptions? options = null, string? extraCss = null)
    {
        options ??= new PublishOptions();
        var tree = MapTree.Build(_project, mapPath, node => PublishFilter.IsIncluded(node, options));
        var labels = Labels.For(options.Language ?? DocumentLanguage.ForPublication(_project.TryGetDocument(mapPath)));
        var fileNames = AssignFileNames(tree.PublicationOrder.ToList());
        var renderOptions = PreviewRenderOptions(options, labels, fileNames);
        var body = BuildSingleFileBody(tree, renderOptions, labels);
        var css = LoadCustomCss(out _);
        if (!string.IsNullOrEmpty(extraCss))
        {
            css = string.IsNullOrEmpty(css) ? extraCss : css + "\n" + extraCss;
        }

        return Page(tree.Root.Title, null, body, labels, css);
    }

    /// <summary>
    /// Предпросмотр всей карты: тот же HTML, что <see cref="RenderMapPreviewInMemory"/>, записанный в файл
    /// <paramref name="outputDirectory"/> (картинки не копируются — они по абсолютным адресам). Возвращается путь к HTML.
    /// </summary>
    public string RenderMapPreview(string mapPath, string outputDirectory, PublishOptions? options = null)
    {
        Directory.CreateDirectory(outputDirectory);
        var html = RenderMapPreviewInMemory(mapPath, options);
        var entry = Path.Combine(outputDirectory, SafeFileName(Path.GetFileNameWithoutExtension(mapPath)) + ".html");
        File.WriteAllText(entry, html, new UTF8Encoding(false));
        return entry;
    }

    /// <summary>
    /// Заголовки издания для навигации предпросмотра карты — те же строки и якоря, что в оглавлении единого HTML:
    /// <see cref="MapTree.PublicationOrderWithHeadings"/>, <see cref="TocRules.Includes"/>, якорь «head-…» у строки-заголовка
    /// или <see cref="AnchorFor"/> у топика, уровень в пределах глубины оглавления.
    /// </summary>
    public IReadOnlyList<PreviewHeading> GetMapPreviewHeadings(string mapPath, PublishOptions? options = null)
    {
        options ??= new PublishOptions();
        var tree = MapTree.Build(_project, mapPath, node => PublishFilter.IsIncluded(node, options));
        var sections = tree.PublicationOrderWithHeadings.ToList();

        // Якоря строк-заголовков — те же, что в BuildSingleFileBody: счётчик «head-N» идёт по всем строкам-заголовкам
        // в порядке обхода (не только по попавшим в оглавление), поэтому нумерация совпадает.
        var headAnchors = new Dictionary<MapItem, string>(ReferenceEqualityComparer.Instance);
        foreach (var item in sections)
        {
            if (item.IsHeadingOnly)
            {
                headAnchors[item] = "head-" + (headAnchors.Count + 1);
            }
        }

        var depthLimit = Math.Clamp(_project.DocxLayout.TocDepth, 1, 6);
        var headings = new List<PreviewHeading>();
        foreach (var item in sections.Where(i => TocRules.Includes(_project, i) && Math.Clamp(i.Level, 1, 6) <= depthLimit))
        {
            var anchor = headAnchors.TryGetValue(item, out var headAnchor)
                ? headAnchor
                : AnchorFor(Path.GetFullPath(item.TargetPath!), item.TargetTopicId ?? RootIdOf(Path.GetFullPath(item.TargetPath!)));
            headings.Add(new PreviewHeading(anchor, item.Title, Math.Clamp(item.Level, 1, 6)));
        }

        return headings;
    }

    /// <summary>
    /// Заголовки одного топика для навигации предпросмотра: корневой <c>title</c> с id корня (уровень 1) и <c>title</c>
    /// вложенных <c>section</c>/<c>sectiondiv</c>, у которых есть id (без id цели перехода не создать — строка пропускается).
    /// Уровень — глубина вложенности разделов. Предпросмотр топика собирается без префиксов однофайловой сборки, поэтому id — как есть.
    /// </summary>
    public IReadOnlyList<PreviewHeading> GetTopicPreviewHeadings(DitaDocument document)
    {
        var headings = new List<PreviewHeading>();
        var rootId = document.Root.GetAttribute("id");
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            headings.Add(new PreviewHeading(rootId!, document.Title, 1));
        }

        CollectSectionHeadings(document.Root, sectionDepth: 1, headings);
        return headings;
    }

    private static void CollectSectionHeadings(DitaNode node, int sectionDepth, List<PreviewHeading> headings)
    {
        foreach (var child in node.ElementChildren())
        {
            if (child.Name is "section" or "sectiondiv")
            {
                var level = sectionDepth + 1;
                var id = child.GetAttribute("id");
                var title = child.FirstElement("title");
                if (!string.IsNullOrWhiteSpace(id) && title is not null)
                {
                    headings.Add(new PreviewHeading(id!, title.InnerText.Trim(), level));
                }

                CollectSectionHeadings(child, level, headings);
            }
            else
            {
                CollectSectionHeadings(child, sectionDepth, headings);
            }
        }
    }

    /// <summary>
    /// Общие <see cref="RenderOptions"/> для предпросмотра карты (единый HTML в памяти и «Страницы (живой)»): картинки —
    /// по абсолютным <c>file:///</c>-адресам без копирования, ненайденные — плашкой, якоря однофайловой сборки, черновики показаны.
    /// </summary>
    private RenderOptions PreviewRenderOptions(PublishOptions options, Labels labels, Dictionary<string, string> fileNames)
    {
        return new RenderOptions
        {
            Labels = labels,
            ShowDraftComments = true,
            ImageSource = absolute => new Uri(absolute).AbsoluteUri,
            Filter = node => PublishFilter.IsIncluded(node, options),
            FlagRules = options.FlagConditions,
            PassthroughRules = options.PassthroughConditions,
            Numbering = new HeadingNumbering(_project.DocxLayout.NumberHeadings, _project.DocxLayout.NumberingDepth),
            NumberFiguresAndTables = _project.DocxLayout.NumberFiguresAndTables,
            CaptionSeparator = _project.DocxLayout.CaptionSeparator,
            MarkMissingImages = true,
            CrossReferences = new CrossReferenceLabels(),
            SingleFileAnchors = true,
            TopicLink = (path, id) =>
            {
                var full = Path.GetFullPath(path);
                return fileNames.ContainsKey(full)
                    ? "#" + AnchorFor(full, id ?? RootIdOf(full))
                    : id is null ? "#" : "#" + id;
            }
        };
    }

    /// <summary>Отрисовка одного топика для панели предпросмотра.</summary>
    /// <summary>extraCss — довешивается после пользовательского CSS проекта, поэтому побеждает
    /// его в каскаде; используется DocumentPane для режима предпросмотра "как в DOCX"
    /// (Assets.WordPreviewCss), саму публикацию не затрагивает.</summary>
    public string RenderPreview(DitaDocument document, PublishOptions? options = null, string? extraCss = null)
    {
        options ??= new PublishOptions();
        var labels = Labels.For(options.Language ?? DocumentLanguage.ForPublication(document));
        var body = PreviewBody(document, options, labels);
        var customCss = LoadCustomCss(out _);
        if (!string.IsNullOrEmpty(extraCss))
        {
            customCss = customCss is null ? extraCss : customCss + "\n" + extraCss;
        }

        return Page(document.Title, null, body, labels, customCss);
    }

    /// <summary>
    /// Текст топика и стили для постраничного предпросмотра (<see cref="PagedPreview"/>): тело без оболочки страницы и
    /// CSS (стили публикации + CSS проекта). Вызывается при каждой правке, поэтому ничего не пишет на диск.
    /// Правки track changes здесь уже применены — удалённое не выводится, вставленное идёт обычным текстом без
    /// пометок: страницы должны совпадать с печатью, а не с правкой.
    /// </summary>
    public (string Body, string Css) RenderPagedParts(DitaDocument document, PublishOptions? options = null)
    {
        options ??= new PublishOptions();
        var labels = Labels.For(options.Language ?? DocumentLanguage.ForPublication(document));
        var body = PreviewBody(document, options, labels, showTrackedChanges: false);
        return (body, Assets.StyleSheet + "\n" + LoadCustomCss(out _));
    }

    /// <summary>
    /// Тело и стили всего издания для «живого» постраничного предпросмотра карты: тот же «единый HTML», что и при
    /// публикации (заголовок, оглавление, все топики и разделы-заголовки, предметный указатель), но без оболочки
    /// страницы и без записи файлов — картинки по абсолютным адресам, ненайденные — плашкой. Правки track changes
    /// применены, как в публикации: «Страницы (живой)» должны совпадать с печатью, а не с правкой.
    /// </summary>
    public (string Body, string Css) RenderMapPagedParts(string mapPath, PublishOptions? options = null)
    {
        options ??= new PublishOptions();
        var tree = MapTree.Build(_project, mapPath, node => PublishFilter.IsIncluded(node, options));
        var labels = Labels.For(options.Language ?? DocumentLanguage.ForPublication(_project.TryGetDocument(mapPath)));
        var fileNames = AssignFileNames(tree.PublicationOrder.ToList());
        var renderOptions = PreviewRenderOptions(options, labels, fileNames);
        var body = BuildSingleFileBody(tree, renderOptions, labels, withTocPageNumbers: true);
        return (body, Assets.StyleSheet + "\n" + LoadCustomCss(out _));
    }

    private string PreviewBody(DitaDocument document, PublishOptions options, Labels labels, bool showTrackedChanges = true)
    {
        var renderOptions = new RenderOptions
        {
            Labels = labels,
            ShowDraftComments = true,
            // Предпросмотр одного топика: номеров по изданию не знает — нумерованные абзацы 1, 2, 3.
            Numbering = new HeadingNumbering(numberHeadings: false, depth: 1),
            MarkMissingImages = true,
            ImageSource = absolute => new Uri(absolute).AbsoluteUri,
            TopicLink = (path, id) => id is null ? new Uri(path).AbsoluteUri : new Uri(path).AbsoluteUri + "#" + id,
            // В отличие от Publish() — предпросмотр HTML показывает помеченное на удаление содержимое (зачёркнутым), чтобы правку
            // можно было принять или отклонить осознанно; для «Страниц (живой)» правки уже применены (showTrackedChanges: false).
            Filter = node => PublishFilter.IsIncluded(node, options, showTrackedDeletions: showTrackedChanges),
            ShowTrackedMarks = showTrackedChanges,
            FlagRules = options.FlagConditions,
            PassthroughRules = options.PassthroughConditions,
            NumberFiguresAndTables = _project.DocxLayout.NumberFiguresAndTables,
            CaptionSeparator = _project.DocxLayout.CaptionSeparator
        };

        var renderer = new HtmlRenderer(_project, renderOptions);
        if (document.Kind == DitaDocumentKind.Map)
        {
            return RenderMapPreview(document, labels);
        }

        DitaDocument expanded;
        try
        {
            expanded = RefResolver.ExpandConrefs(_project, document);
        }
        catch
        {
            expanded = document;
        }

        return renderer.RenderTopic(expanded, expanded.Root);
    }

    private string RenderMapPreview(DitaDocument document, Labels labels)
    {
        if (document.FilePath is null)
        {
            return "<p>Карта не сохранена.</p>";
        }

        var tree = MapTree.Build(_project, document.FilePath);
        var sb = new StringBuilder();
        sb.Append("<h1>").Append(HtmlRenderer.Escape(tree.Root.Title)).Append("</h1>\n");
        sb.Append("<nav class=\"toc-inline\"><ul>\n");
        foreach (var item in tree.Items.Skip(1))
        {
            sb.Append("<li style=\"margin-left:").Append(Math.Max(0, item.Level - 1) * 16).Append("px\">")
              .Append(HtmlRenderer.Escape(item.Title));
            if (item.IsBroken)
            {
                sb.Append(" <span style=\"color:#c0392b\">— файл не найден</span>");
            }
            else if (item.IsResourceOnly)
            {
                sb.Append(" <span style=\"color:#5b6472\">— только ресурс</span>");
            }

            sb.Append("</li>\n");
        }

        sb.Append("</ul></nav>\n");
        return sb.ToString();
    }

    // ------------------------------------------------------------- служебное


    private static Dictionary<string, string> AssignFileNames(IEnumerable<MapItem> topics)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "index.html", "style.css", IndexPageName };

        foreach (var item in topics)
        {
            var full = Path.GetFullPath(item.TargetPath!);
            if (result.ContainsKey(full))
            {
                continue;
            }

            var baseName = SafeFileName(Path.GetFileNameWithoutExtension(full));
            var name = baseName + ".html";
            var counter = 1;
            while (!used.Add(name))
            {
                name = $"{baseName}-{counter++}.html";
            }

            result[full] = name;
        }

        return result;
    }

    internal static string AnchorFor(string fullPath, string? id)
    {
        var basePart = SafeFileName(Path.GetFileNameWithoutExtension(fullPath));
        return id is null ? basePart : $"{basePart}--{id}";
    }

    /// <summary>Id корневого элемента топика — используется как запасной идентификатор для
    /// якоря, когда ссылка на файл не повторяет id в фрагменте (обычный случай для topicref
    /// без "#…" в href), чтобы такой self-anchor совпадал с id, который получит div-обёртка
    /// топика в однофайловой сборке.</summary>
    private string? RootIdOf(string fullPath) => _project.TryGetDocument(fullPath)?.Root.GetAttribute("id");

    private static string SafeFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (ch is ' ' or '.' or '/' or '\\')
            {
                sb.Append('-');
            }
        }

        var result = sb.ToString().Trim('-');
        return result.Length == 0 ? "topic" : result;
    }

    /// <summary>Имя страницы предметного указателя многостраничного сайта.</summary>
    private const string IndexPageName = "index-terms.html";

    private static string BuildToc(MapTree tree, IReadOnlyDictionary<string, string> fileNames, MapItem? current,
        (string Href, string Title, bool IsCurrent)? indexPage = null, IReadOnlyDictionary<MapItem, string>? numbers = null)
    {
        var sb = new StringBuilder();
        sb.Append("<ul>\n");
        foreach (var child in tree.Root.Children)
        {
            AppendTocItem(sb, child, fileNames, current, 1, numbers);
        }

        if (indexPage is { } page)
        {
            sb.Append("<li class=\"lvl1\"><a class=\"text").Append(page.IsCurrent ? " current" : string.Empty).Append("\" href=\"").Append(page.Href).Append("\">")
              .Append(HtmlRenderer.Escape(page.Title)).Append("</a></li>\n");
        }

        sb.Append("</ul>\n");
        return sb.ToString();
    }

    private static bool HasPublished(MapItem item) =>
        item.Children.Any(c => !c.IsResourceOnly && c.TargetPath is not null || HasPublished(c));

    private static void AppendTocItem(
        StringBuilder sb,
        MapItem item,
        IReadOnlyDictionary<string, string> fileNames,
        MapItem? current,
        int depth,
        IReadOnlyDictionary<MapItem, string>? numbers)
    {
        // Только ресурс (в том числе исключённая флажком ветка) без публикуемых потомков — в
        // навигации нечего показывать.
        if (item.IsResourceOnly && !HasPublished(item))
        {
            return;
        }

        // Разметка оглавления общая для CSS пользователя: li.lvlN > span.num + a.text (см. DocxStyleSheet.Toc).
        string? number = null;
        var hasNumber = item.TargetPath is not null && !item.IsBroken && !item.IsResourceOnly && numbers is not null && numbers.TryGetValue(item, out number);
        sb.Append("<li class=\"lvl").Append(Math.Min(depth, 6));
        if (item.TargetPath is null || item.IsBroken || item.IsResourceOnly)
        {
            sb.Append(" head\"><span>").Append(HtmlRenderer.Escape(item.Title)).Append("</span>");
        }
        else
        {
            var full = Path.GetFullPath(item.TargetPath);
            var href = fileNames.TryGetValue(full, out var name) ? name : "#";
            var cls = ReferenceEquals(item, current) ? " current" : string.Empty;
            sb.Append(hasNumber ? " has-num\">" : "\">");
            if (hasNumber)
            {
                sb.Append("<span class=\"num\">").Append(HtmlRenderer.Escape(number!)).Append("</span>");
            }

            sb.Append("<a class=\"text").Append(cls).Append("\" href=\"").Append(href).Append("\">")
              .Append(HtmlRenderer.Escape(item.Title)).Append("</a>");
        }

        if (item.Children.Count > 0)
        {
            sb.Append("\n<ul>\n");
            foreach (var child in item.Children)
            {
                AppendTocItem(sb, child, fileNames, current, depth + 1, numbers);
            }

            sb.Append("</ul>\n");
        }

        sb.Append("</li>\n");
    }

    private static string Pager(MapItem? previous, MapItem? next, IReadOnlyDictionary<string, string> fileNames)
    {
        if (previous is null && next is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder("<div class=\"pager\">");
        sb.Append("<span>");
        if (previous?.TargetPath is not null && fileNames.TryGetValue(Path.GetFullPath(previous.TargetPath), out var p))
        {
            sb.Append("&larr; <a href=\"").Append(p).Append("\">").Append(HtmlRenderer.Escape(previous.Title)).Append("</a>");
        }

        sb.Append("</span><span>");
        if (next?.TargetPath is not null && fileNames.TryGetValue(Path.GetFullPath(next.TargetPath), out var n))
        {
            sb.Append("<a href=\"").Append(n).Append("\">").Append(HtmlRenderer.Escape(next.Title)).Append("</a> &rarr;");
        }

        sb.Append("</span></div>\n");
        return sb.ToString();
    }

    private static string Page(string title, string? toc, string body, Labels labels, string? customCss = null)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"ru\">\n<head>\n<meta charset=\"utf-8\" />\n");
        sb.Append("<meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\" />\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />\n");
        sb.Append("<title>").Append(HtmlRenderer.Escape(title)).Append("</title>\n");
        sb.Append("<link rel=\"stylesheet\" href=\"style.css\" />\n");
        sb.Append("<style>\n").Append(Assets.StyleSheet).Append("\n</style>\n");
        if (!string.IsNullOrEmpty(customCss))
        {
            sb.Append("<style class=\"custom-css\">\n").Append(customCss).Append("\n</style>\n");
        }

        sb.Append("</head>\n<body>\n<div class=\"layout\">\n");

        if (toc is not null)
        {
            sb.Append("<aside class=\"toc\">\n<h2 class=\"toc-title\">").Append(HtmlRenderer.Escape(labels.Contents)).Append("</h2>\n")
              .Append(toc).Append("</aside>\n");
        }

        sb.Append("<main>\n").Append(body).Append("\n</main>\n</div>\n</body>\n</html>\n");
        return sb.ToString();
    }

    /// <summary>Читает подключённый к проекту файл пользовательских стилей (см. DitaProject.CustomCssPath).
    /// Возвращает null, если CSS не подключён; предупреждение — если подключён, но файл не найден.</summary>
    /// <summary>
    /// Классы оформления из «Автора» (выравнивание, размер, цвет), затем CSS проекта (может их
    /// переопределить) и @page из параметров страницы проекта (они главнее).
    /// </summary>
    private string? LoadCustomCss(out string? warning)
    {
        var css = _project.ReadCustomCss(out warning);
        var page = _project.DocxLayout.PageCss();
        return string.Join("\n", new[] { TextFormatting.Css, css, page }.Where(part => !string.IsNullOrEmpty(part)));
    }

}
