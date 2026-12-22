using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Tests;

// Г6: «живой» постраничный предпросмотр — геометрия листа, страница с листами, вызов подмены текста.
// Саму раскладку (JS) проверяет CefPreviewTests в настоящем Chromium.
internal static partial class CoreChecks
{
    internal static void PagedPreviewTests()
    {
        Section("Постраничный предпросмотр");

        // JS-API страниц: масштаб, переходы по страницам, текущая страница и число страниц, переход к якорю,
        // пропуск пересчёта при неизменившемся теле (lastContent).
        var api = PagedPreview.Build(PageGeometry.A4, "", "T", "", "", "<p>Текст</p>");
        Check(api.Contains("window.ditaSetZoom", StringComparison.Ordinal), "есть JS-API масштаба");
        Check(api.Contains("window.ditaGoToPage", StringComparison.Ordinal), "есть JS-API перехода к странице");
        Check(api.Contains("window.ditaCurrentPage", StringComparison.Ordinal), "есть JS-API текущей страницы");
        Check(api.Contains("window.ditaPageCount", StringComparison.Ordinal), "есть JS-API числа страниц");
        Check(api.Contains("window.ditaScrollToAnchor", StringComparison.Ordinal), "есть JS-API перехода к якорю");
        Check(!api.Contains("document.getElementById(id)", StringComparison.Ordinal), "переход к якорю ищет цель только на видимых листах, не в скрытом #src");
        Check(api.Contains("ditaGoToPage(anchorPages[id])", StringComparison.Ordinal), "переход к якорю к контейнеру без видимого id идёт по странице из anchorPages");
        Check(api.Contains("lastContent", StringComparison.Ordinal), "ditaSetContent пропускает неизменившееся тело");
        Check(api.Contains("sourceBlocks", StringComparison.Ordinal), "раскладка хранит верхнеуровневые блоки для инкрементального префикса");
        Check(api.Contains("document.fonts.ready", StringComparison.Ordinal), "раскладка ждёт готовности шрифтов");
        Check(api.Contains("function requestResources", StringComparison.Ordinal), "раскладка ждёт загрузки/ошибки всех картинок");
        Check(api.Contains("function scheduleLayout", StringComparison.Ordinal), "пересчёт отложен и объединяет события ресурсов");
        Check(api.Contains("window.ditaLayoutReport", StringComparison.Ordinal), "есть отчёт о раскладке для тестов");
        Check(api.Contains("function incrementalLayout(forceFrom)", StringComparison.Ordinal), "инкрементальный путь умеет перезапуск с блока, зависящего от ресурса");
        Check(api.Contains("loadingdone", StringComparison.Ordinal), "поздняя подгрузка шрифтов ставит пересчёт");
        Check(api.Contains("function placeOversized", StringComparison.Ordinal), "неделимый блок не ставится вслепую: последняя мера увеличивает лист и пишет диагностику");
        Check(!api.Contains("function placeWhole", StringComparison.Ordinal), "placeWhole без проверки высоты удалён");
        Check(api.Contains("function cutOffsets", StringComparison.Ordinal) && api.Contains("function cutAt", StringComparison.Ordinal), "текстовые блоки режутся по смещениям текста с сохранением разметки");
        Check(api.Contains("function fitImages", StringComparison.Ordinal), "картинки ужимаются по полезной области с сохранением пропорций");
        Check(api.Contains("function growSheetToContent", StringComparison.Ordinal) && api.Contains("layoutWarnings", StringComparison.Ordinal), "увеличение листа и диагностика");
        Check(api.Contains("white-space:pre-wrap", StringComparison.Ordinal), "длинные строки pre переносятся, а не режутся краем");
        Check(api.Contains("hadWarnings", StringComparison.Ordinal), "увеличенный лист в сохранённом префиксе не теряет предупреждение при инкрементальной раскладке");
        Check(api.Contains("MIN_FIT_IMAGE", StringComparison.Ordinal), "ужатие картинки не допускает исчезающе малого размера");
        Check(api.Contains(".sheet main{overflow-wrap:anywhere;}", StringComparison.Ordinal), "длинные слова переносятся во всех текстовых блоках, включая note и blockquote");
        Check(api.Contains("function hasBlockChild", StringComparison.Ordinal), "контейнеры только с inline-содержимым режутся как один текстовый блок");
        Check(api.Contains("sheetPool", StringComparison.Ordinal), "листы переиспользуются из пула");
        Check(api.Contains("function buildTableGrid", StringComparison.Ordinal), "таблица анализируется как сетка строк/колонок с colspan/rowspan");
        Check(api.Contains("function tableColumnWidths", StringComparison.Ordinal) && api.Contains("tableLayout = 'fixed'", StringComparison.Ordinal), "ширины колонок измеряются один раз и фиксируются на фрагментах");
        Check(api.Contains("data-paged-cont", StringComparison.Ordinal), "ячейки-продолжения помечаются");
        Check(api.Contains("function placeTable", StringComparison.Ordinal), "таблица раскладывается по строкам своей моделью");
        Check(!api.Contains("entry.head = c", StringComparison.Ordinal), "шапка больше не назначается после попытки размещения строки");
        Check(api.Contains("function splitRowShell", StringComparison.Ordinal), "высокая строка делится на сегменты-оболочки тех же колонок");
        Check(api.Contains("function tableNextFragment", StringComparison.Ordinal) && api.Contains("function tableBegin", StringComparison.Ordinal), "драйвер таблицы переиспользуется вложенной таблицей");
        Check(api.Contains("function placeNestedTable", StringComparison.Ordinal), "вложенная таблица фрагментируется рекурсивно");
        Check(!api.Contains("Task 4 заменит", StringComparison.Ordinal), "временная последняя мера Task 3 для высокой строки заменена делением");
        Check(!api.Contains("stack[i].head", StringComparison.Ordinal), "старый повтор шапки из startSheet удалён");
        Check(!api.Contains("entry.head", StringComparison.Ordinal) && !api.Contains("head: null", StringComparison.Ordinal),
            "шапка больше не назначается и не хранится в stack-записи");
        Check(api.Contains("data-paged-repeat", StringComparison.Ordinal) && api.Contains("aria-hidden", StringComparison.Ordinal),
            "клоны шапки презентационные");
        Check(api.Contains("tallHeader", StringComparison.Ordinal), "шапка выше листа фрагментируется, а не обрезается");
        Check(api.Contains("model.thead.cloneNode(true)", StringComparison.Ordinal) ||
              api.Contains("state.model.thead.cloneNode(true)", StringComparison.Ordinal),
            "шапка клонируется целиком из снятого до раскладки model.thead");
        Check(api.Contains("function headerIsFresh(ctx)", StringComparison.Ordinal) &&
              api.Contains("!fits() && headerIsFresh(ctx)", StringComparison.Ordinal),
            "снятие шапки (tallHeader) и сброс next/start — только пока строки ещё не размещены");
        Check(api.Contains("function headerFitsSheet(state)", StringComparison.Ordinal) &&
              api.Contains("headerIsFresh(ctx) && !headerFitsSheet(ctx)", StringComparison.Ordinal),
            "вложенная шапка: header-split только если она не помещается на пустом листе");
        Check(api.Contains("node.parentNode.removeChild(node)", StringComparison.Ordinal) &&
              api.Contains("} finally {", StringComparison.Ordinal) &&
              api.Contains("state.headNotes.indexOf(li)", StringComparison.Ordinal) &&
              api.Contains("content.scrollHeight <= content.clientHeight + 0.5", StringComparison.Ordinal),
            "шапка на пустом листе измеряется реальной раскладкой: соседи отсоединяются (first-child как на свежем листе), свои сноски шапки учитываются, восстановление в finally");
        Check(api.Contains("ol.children", StringComparison.Ordinal) &&
              api.Contains("notes[q].tagName !== 'LI'", StringComparison.Ordinal),
            "замер учитывает сноски шапки целиком: только верхние li .fnarea > ol, вложенные списки внутри сноски остаются");

        var layout = new DocxLayout();
        var a4 = PageGeometry.For(layout);
        Check(a4 == PageGeometry.A4 && a4.ContentWidthMm == 170 && a4.ContentHeightMm == 257, "без параметров страницы — A4 с полями 20 мм");

        layout.PaperSize = "A5";
        layout.Landscape = true;
        layout.MarginTopMm = 10;
        layout.MarginLeftMm = 15;
        var a5 = PageGeometry.For(layout);
        Check(a5.WidthMm == 210 && a5.HeightMm == 148 && a5.TopMm == 10 && a5.LeftMm == 15 && a5.RightMm == 20, "A5 альбомная: бумага повёрнута, заданные поля взяты из параметров, остальные — 20 мм");

        layout.PaperWidthMm = 100;
        layout.PaperHeightMm = 150;
        layout.Landscape = false;
        var custom = PageGeometry.For(layout);
        Check(custom.WidthMm == 100 && custom.HeightMm == 150, "свой размер бумаги главнее выбранного формата");

        var html = PagedPreview.Build(a5, ".p{color:red}", "Заголовок <1>", "Шапка {title}", "{page} из {pages}", "<h1>Тема</h1><p>Текст</p>");
        Check(html.Contains("width:210mm") && html.Contains("height:148mm"), "размер листа в стилях страницы");
        Check(html.Contains("left:15mm") && html.Contains("top:10mm") && html.Contains("width:175mm") && html.Contains("height:118mm"), "поля листа: область текста = бумага минус поля");
        Check(html.Contains(".p{color:red}") && html.Contains("ditaSetContent") && html.Contains("<title>Заголовок &lt;1&gt;</title>"), "стили публикации, скрипт раскладки и название на месте");
        Check(html.Contains("\"{page} из {pages}\"") && html.Contains("Шапка {title}"), "колонтитулы передаются скрипту как шаблоны с полями");

        var tricky = PagedPreview.SetContentCall("<p class=\"a\">x\\y</p>\n</script><!--" + (char)0x2028);
        Check(tricky.StartsWith("if(window.ditaSetContent){ditaSetContent(\"") && !tricky.Contains('\n') && !tricky.Contains("</script>") && !tricky.Contains((char)0x2028) &&
              tricky.Contains("\\\"a\\\"") && tricky.Contains("x\\\\y") && tricky.Contains("\\n") && tricky.Contains("\\u2028"),
            "вызов подмены текста: кавычки, обратный слэш, перевод строки, </script> и U+2028 экранируются");

        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = "<topic id=\"t\"><title>Тема</title><body><p>АБЗАЦ_ТЕКСТ</p></body></topic>"
        }, (root, project) =>
        {
            var document = DitaDocument.Load(Path.Combine(root, "t.dita"));
            var (body, css) = new HtmlPublisher(project).RenderPagedParts(document);
            Check(body.Contains("АБЗАЦ_ТЕКСТ") && body.Contains("<h1") && !body.Contains("<html"), "тело топика — без оболочки страницы");
            Check(css.Contains(".toc") || css.Contains("body"), "стили публикации переданы");

            project.DocxLayout.PaperSize = "A3";
            var page = PageGeometry.For(project.DocxLayout);
            Check(page.WidthMm == 297 && page.HeightMm == 420, "параметры страницы проекта попадают в предпросмотр");
        });

        WithProject(new Dictionary<string, string>
        {
            ["m.ditamap"] = "<map><title>Издание</title><topichead navtitle=\"Раздел\">" +
                            "<topicref href=\"a.dita\"/><topicref href=\"b.dita\"/></topichead></map>",
            ["a.dita"] = "<topic id=\"a\"><title>Тема А</title><body><p>ТЕКСТ_А</p></body></topic>",
            ["b.dita"] = "<topic id=\"b\"><title>Тема Б</title><body><p>ТЕКСТ_Б</p></body></topic>"
        }, (root, project) =>
        {
            var (body, css) = new HtmlPublisher(project).RenderMapPagedParts(Path.Combine(root, "m.ditamap"));
            Check(body.Contains("ТЕКСТ_А") && body.Contains("ТЕКСТ_Б") && body.Contains("Издание") && body.Contains("Раздел"),
                "тело карты — все топики издания и раздел-заголовок в одном HTML");
            Check(!body.Contains("<html"), "тело карты — без оболочки страницы");
            Check(body.Contains("toc"), "оглавление в теле карты");
            Check(css.Contains("body") && css.Contains(".toc"), "стили публикации переданы");
        });

        // Оформление «Оформление DOCX» в «Страницах (живой)»: титул, оглавление, разрывы перед главами, номера страниц в оглавлении.
        WithProject(new Dictionary<string, string>
        {
            ["a.dita"] = "<topic id=\"a\"><title>Первая</title><body><p>ТЕКСТ_А</p></body></topic>",
            ["b.dita"] = "<topic id=\"b\"><title>Вторая</title><body><p>ТЕКСТ_Б</p></body></topic>",
            ["c.dita"] = "<topic id=\"c\"><title>Вложенная</title><body><p>ТЕКСТ_В</p></body></topic>",
            ["m.ditamap"] = "<map><title>Книга</title><topicref href=\"a.dita\"/><topicref href=\"b.dita\"><topicref href=\"c.dita\"/></topicref></map>"
        }, (root, project) =>
        {
            project.SetDocxLayout(new DocxLayout
            {
                TitlePage = true, TitlePageMapTitle = true, Subtitle = "ПОДЗАГОЛОВОК", Author = "АВТОР", TitlePageDate = true,
                TableOfContents = true, TocDepth = 1, TocTitle = "ОГЛАВЛЕНИЕ_СВОЁ", PageBreakBeforeTopLevel = true
            });
            var (body, _) = new HtmlPublisher(project).RenderMapPagedParts(Path.Combine(root, "m.ditamap"));
            Check(body.Contains("ПОДЗАГОЛОВОК") && body.Contains("АВТОР") && body.Contains("book-title"), "титул: название, подзаголовок и автор");
            Check(body.Contains(DateTime.Now.Year.ToString()), "дата на титуле");
            Check(body.Contains("ОГЛАВЛЕНИЕ_СВОЁ") && !body.Contains("lvl2"), "оглавление: своё название, глубина 1 — вложенной темы нет");
            var chunks = System.Text.RegularExpressions.Regex.Matches(body, "class=\"topic-chunk[^\"]*\"").Select(m => m.Value).ToList();
            Check(chunks.Count == 3 && chunks[0].Contains("page-break-before") && chunks[1].Contains("page-break-before") && !chunks[2].Contains("page-break-before"),
                "«каждый топик верхнего уровня — с новой страницы»: разрыв у двух глав, у вложенной нет");
            project.SetDocxLayout(new DocxLayout
            {
                TitlePage = true, TitlePageMapTitle = true, TableOfContents = true, TocDepth = 1, PageBreakBeforeTopLevel = false
            });
            var (broken, _) = new HtmlPublisher(project).RenderMapPagedParts(Path.Combine(root, "m.ditamap"));
            Check(broken.Contains("<div class=\"page-break-before\"></div>"), "разрыв после титула и оглавления перед текстом");
            Check(body.Contains("class=\"page\""), "в оглавлении «Страниц (живой)» есть номер страницы");

            var single = File.ReadAllText(new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"),
                new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true }).EntryFile);
            Check(!single.Contains("class=\"page\""), "в едином HTML у оглавления нет номеров страниц");

            project.SetDocxLayout(new DocxLayout { TitlePage = false, TableOfContents = false, PageBreakBeforeTopLevel = false });
            var (plain, _) = new HtmlPublisher(project).RenderMapPagedParts(Path.Combine(root, "m.ditamap"));
            Check(!plain.Contains("toc-title") && !plain.Contains("ПОДЗАГОЛОВОК") && !plain.Contains("page-break-before"),
                "без титула и оглавления — ни подзаголовка, ни оглавления, ни лишних разрывов");
        });

        var options = new PagedPreviewOptions
        {
            Language = "en-US",
            AutoHyphenation = true,
            Header = new PagedHeaderFooter("Шапка {page}", DocxHeaderAlignment.Right, "data:image/png;base64,AAAA", DocxHeaderAlignment.Left, 8),
            Footer = new PagedHeaderFooter("Подвал", DocxHeaderAlignment.Center),
            NoHeaderOnFirstPage = true,
            FirstPageFooterText = "Первая",
            DifferentOddEven = true,
            EvenHeaderText = "Чёт {page}",
            MirrorMargins = true,
            GutterMm = 5
        };
        var pageOptions = new PageGeometry(210, 297, 20, 15, 20, 25);
        var pageHtml = PagedPreview.Build(pageOptions, "", "Книга", "", "", "<p>Текст</p>", options);
        Check(pageHtml.Contains("lang=\"en-US\"") && pageHtml.Contains("hyphens: auto"), "язык листа и переносы по настройкам");
        Check(pageHtml.Contains("left:30mm") && pageHtml.Contains("width:165mm"), "поля: переплёт добавлен к левому полю, ширина текста уменьшена");
        Check(pageHtml.Contains(".sheet.even .content{left:20mm"), "зеркальные поля: чётный лист меняет левое и правое местами");
        Check(pageHtml.Contains("data:image/png;base64,AAAA") && pageHtml.Contains("\"imageHeight\":8"), "картинка колонтитула и её высота переданы листам");
        Check(pageHtml.Contains("\"firstNo\":true") && pageHtml.Contains("\"oddEven\":true") && pageHtml.Contains("\"evenHeader\":\"Чёт {page}\""),
            "особые первая и чётные страницы переданы скрипту");
        Check(pageHtml.Contains("fillTocPages") && pageHtml.Contains("anchorPages"), "номера страниц в оглавлении считает скрипт раскладки");
    }
}
