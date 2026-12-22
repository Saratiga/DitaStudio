using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Localization;
using DitaStudio.Desktop.Preview;
using Xunit;
using Xunit.Abstractions;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Настоящий Chromium (CefGlue): печать в PDF с колонтитулами. Нужен X-сервер, поэтому
/// раздел идёт только при DITASTUDIO_CEF_TESTS=1 (в CI — под xvfb-run); в обычном прогоне
/// тесты отмечаются как пройденные без действия.
/// </summary>
public sealed class CefPreviewTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("DITASTUDIO_CEF_TESTS") == "1";

    private readonly ITestOutputHelper _output;

    public CefPreviewTests(ITestOutputHelper output) => _output = output;

    /// <summary>Маркер ставится последней строкой теста, уже выполнившего проверки в Chromium:
    /// без DITASTUDIO_CEF_TESTS=1 тест выходит раньше и маркера нет.</summary>
    private void Ran(string test) => _output.WriteLine("CEF:RAN " + test);

    private static async Task<bool> WaitAsync(PreviewPane pane, string expression, Func<string?, bool> done, int tries = 150)
    {
        for (var i = 0; i < tries; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            if (done(await pane.EvaluateAsync(expression)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Пустой проект с топиком «Начало», A5, формат «Страницы (живой)», готовая страница листов.</summary>
    private static async Task<(PreviewPane Pane, Window Window)> OpenLivePagesAsync(string root)
    {
        var file = Path.Combine(root, "live.dita");
        await File.WriteAllTextAsync(file, "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        project.DocxLayout.PaperSize = "A5";
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();
        Assert.True(await WaitAsync(pane, "document.documentElement.getAttribute('data-pages')",
            value => int.TryParse(value, out var ready) && ready >= 1), "страница листов загрузилась и разложена");
        return (pane, window);
    }

    /// <summary>Геометрическое обрезание: любой видимый потомок .content должен лежать внутри его границ.
    /// Пустая строка — обрезания нет; иначе тег/класс первых виноватых элементов.</summary>
    private const string GeometryProbe =
        "(function(){var bad=[];Array.prototype.forEach.call(document.querySelectorAll('.sheet .content'),function(c){" +
        "var r=c.getBoundingClientRect();Array.prototype.forEach.call(c.querySelectorAll('*'),function(el){" +
        "var q=el.getBoundingClientRect();if(q.width<=0||q.height<=0)return;" +
        "if(q.right>r.right+1.5||q.bottom>r.bottom+1.5||q.left<r.left-1.5||q.top<r.top-1.5)bad.push(el.tagName+'.'+(el.className||''));" +
        "});});return bad.length?bad.slice(0,5).join(','):'';})()";

    private static async Task AssertNoClippingAsync(PreviewPane pane)
    {
        var bad = await pane.EvaluateAsync(GeometryProbe);
        Assert.True(string.IsNullOrEmpty(bad), "элементы выходят за область текста листа: " + bad);
    }

    [AvaloniaFact]
    public async Task PrintToPdf_WithHeaderAndFooter()
    {
        if (!Enabled)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var html = Path.Combine(dir, "page.html");
        var pdf = Path.Combine(dir, "page.pdf");
        await File.WriteAllTextAsync(html,
            "<html><body><h1>Проверка печати</h1>" + string.Concat(Enumerable.Repeat("<p>Абзац текста для второй страницы.</p>", 120)) + "</body></html>");

        var error = await new CefPdfPrinter().ExportAsync(html, pdf, showHeaderFooter: true, headerText: "Шапка", footerText: "Подвал");

        Assert.Null(error);
        var bytes = await File.ReadAllBytesAsync(pdf);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        var pages = Regex.Matches(System.Text.Encoding.Latin1.GetString(bytes), @"/Type\s*/Page[^s]").Count;
        Assert.True(pages >= 2, $"ожидалось несколько страниц, получено {pages}");
    }

    [AvaloniaFact]
    public async Task PrintToPdf_WithLogoInHeader()
    {
        if (!Enabled)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var html = Path.Combine(dir, "page.html");
        var pdf = Path.Combine(dir, "page.pdf");
        await File.WriteAllTextAsync(html, "<html><body><h1>Логотип в шапке</h1><p>Текст без картинок.</p></body></html>");
        const string logo = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

        var error = await new CefPdfPrinter().ExportAsync(html, pdf,
            new DitaStudio.Presentation.Services.PdfPageDecoration(true, "Шапка", "Подвал", logo, Core.Publishing.DocxHeaderAlignment.Left, 10));

        Assert.Null(error);
        var text = System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(pdf));
        Assert.Matches(@"/Subtype\s*/Image", text);
    }

    [AvaloniaFact]
    public async Task PrintToPdf_PlacedBlockGetsItsOwnPage()
    {
        if (!Enabled)
        {
            return;
        }

        // Блок «внизу листа» — своя страница между текстом, блок в конце — последний лист без
        // пустого за ним: 4 листа вместо одного.
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "a.dita"),
            "<concept id=\"a\"><title>Глава</title><conbody><p>До</p><p outputclass=\"place-bottom-right\">Гриф</p><p>После</p><p outputclass=\"place-top-left\">Конец</p></conbody></concept>");
        await File.WriteAllTextAsync(Path.Combine(root, "guide.ditamap"), "<map><title>Книга</title><topicref href=\"a.dita\"/></map>");
        var project = new DitaProject(root);
        project.Scan();
        project.SetDocxLayout(new Core.Publishing.DocxLayout { TitlePage = false, TableOfContents = false });
        var single = new Core.Publishing.HtmlPublisher(project).Publish(Path.Combine(root, "guide.ditamap"),
            new Core.Publishing.PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true });
        var pdf = Path.Combine(root, "book.pdf");

        var error = await new CefPdfPrinter().ExportAsync(single.EntryFile, pdf, showHeaderFooter: false, headerText: null, footerText: null);

        Assert.Null(error);
        var pages = Regex.Matches(System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(pdf)), @"/Type\s*/Page[^s]").Count;
        Assert.Equal(4, pages);
    }

    [AvaloniaTheory]
    [InlineData(PreviewFormat.Html)]
    [InlineData(PreviewFormat.Pdf)]
    [InlineData(PreviewFormat.DocxApprox)]
    public async Task PreviewPane_ShowsDocumentInEmbeddedBrowser(PreviewFormat format)
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(RepositoryRoot(), "samples", "GuideSample");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(Path.Combine(root, "tasks", "install.dita"));
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();

        pane.Format = format;
        var shown = await pane.RefreshAsync();

        Assert.Equal(string.Empty, pane.StatusText);
        Assert.EndsWith(format == PreviewFormat.Pdf ? ".pdf" : ".html", shown);

        // Даём Chromium загрузить и отрисовать страницу (PDF-просмотрщику — чуть дольше).
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);
        frame!.Save(Path.Combine(dir, $"preview-{format.ToString().ToLowerInvariant()}.png"));
        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>Г6: настоящая раскладка на листы в Chromium — всё содержимое на месте один раз, листы не переполнены,
    /// заголовок не остаётся внизу листа одиноко, правка текста пересчитывает число листов без перезагрузки.</summary>
    [AvaloniaFact]
    public async Task LivePagedPreview_SplitsTextIntoSheets_AndRecalculatesOnChange()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var paragraphs = string.Concat(Enumerable.Range(1, 60).Select(i => $"<p>АБЗАЦ{i:000} " + string.Concat(Enumerable.Repeat("слово ", 40)) + "</p>"));
        var items = string.Concat(Enumerable.Range(1, 30).Select(i => $"<li>ПУНКТ{i:000}</li>"));
        var rows = string.Concat(Enumerable.Range(1, 40).Select(i => $"<row><entry>СТРОКА{i:000}</entry><entry>значение</entry></row>"));
        var file = Path.Combine(root, "long.dita");
        await File.WriteAllTextAsync(file,
            "<topic id=\"t\"><title>Длинный топик</title><body>" + paragraphs + "<ul>" + items + "</ul>" +
            "<table><tgroup cols=\"2\"><thead><row><entry>ШАПКА</entry><entry>Значение</entry></row></thead><tbody>" + rows + "</tbody></tgroup></table></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        project.DocxLayout.PaperSize = "A5";
        project.DocxLayout.FooterText = "{page} из {pages}";
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();

        string? _lastValue = null;
        async Task<int> WaitPagesAsync(Func<int, bool> ready)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                var value = await pane.EvaluateAsync("document.documentElement.getAttribute('data-pages') || '0'");
                _lastValue = value;
                if (int.TryParse(value, out var pages) && ready(pages))
                {
                    return pages;
                }
            }

            return 0;
        }

        async Task<bool> WaitForAsync(string expression, Func<string?, bool> done)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (done(await pane.EvaluateAsync(expression)))
                {
                    return true;
                }
            }

            return false;
        }

        var before = await WaitPagesAsync(n => n > 1);
        Assert.True(before > 1, "текст должен лечь на несколько листов; data-pages=" + _lastValue + "; файл " + pane.CurrentFile + "; " + pane.StatusText);

        // Всё на месте ровно один раз: абзацы, пункты списка, строки таблицы.
        foreach (var marker in new[] { "АБЗАЦ001", "АБЗАЦ060", "ПУНКТ001", "ПУНКТ030", "СТРОКА001", "СТРОКА040" })
        {
            var count = await pane.EvaluateAsync($"document.getElementById('pages').innerText.split('{marker}').length - 1");
            Assert.Equal("1", count);
        }

        // Ни один лист не переполнен (каждый блок меньше листа).
        var overflowing = await pane.EvaluateAsync("Array.from(document.querySelectorAll('.sheet .content')).filter(c => c.scrollHeight > c.clientHeight + 1).length");
        Assert.Equal("0", overflowing);

        // Список и таблица режутся между пунктами/строками: на листах, где они продолжаются, оболочка ul/table повторяется.
        var tableSheets = await pane.EvaluateAsync("document.querySelectorAll('.sheet table').length");
        Assert.True(int.Parse(tableSheets!) >= 2, "таблица должна лечь на несколько листов");
        var headers = await pane.EvaluateAsync("document.getElementById('pages').innerText.split('ШАПКА').length - 1");
        Assert.Equal(tableSheets, headers); // шапка таблицы повторяется на каждом листе, как при печати

        // Колонтитул: поля {page} и {pages}.
        var footer = await pane.EvaluateAsync("document.querySelectorAll('.sheet .foot')[1].textContent");
        Assert.Equal($"2 из {before}", footer);

        // Правка текста — пересчёт без перезагрузки страницы: больше текста — больше листов, меньше — меньше.
        var longer = string.Concat(Enumerable.Repeat("<p>Дополнительный абзац. " + string.Concat(Enumerable.Repeat("текст ", 120)) + "</p>", 60));
        Assert.True(pane.UpdateLiveWith(longer));
        var more = await WaitPagesAsync(n => n > before + 1);
        Assert.True(more > before, $"после добавления текста листов должно стать больше ({before} → {more})");
        Assert.True(pane.UpdateLiveWith("<p>Коротко</p>"));
        var one = await WaitPagesAsync(n => n == 1);
        Assert.Equal(1, one);

        // Бюджет: топик из 500 абзацев раскладывается на листы быстро — пересчёт после каждой правки не мешает печатать.
        var big = PagedPreview_Html(500);
        Assert.True(pane.UpdateLiveWith(big));
        Assert.True(await WaitForAsync("'ms:' + ditaLayoutReport().lastMs", value =>
            value is not null && value.StartsWith("ms:", StringComparison.Ordinal) &&
            int.TryParse(value[3..], out var ms) && ms > 0 && ms < 1500), "раскладка 500 абзацев уложилась в 1500 мс");
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots"));
        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>«Страницы (живой)» карты: всё издание — оба топика и раздел-заголовок — на листах, текст каждого топика ровно один раз.</summary>
    [AvaloniaFact]
    public async Task MapPagesPreview_LaysWholePublicationOnSheets()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string Topic(string name, string title, string marker) =>
            $"<topic id=\"{name}\"><title>{title}</title><body>" +
            string.Concat(Enumerable.Range(1, 30).Select(i => $"<p>{marker}{i:000} " + string.Concat(Enumerable.Repeat("слово ", 50)) + "</p>")) +
            "</body></topic>";
        await File.WriteAllTextAsync(Path.Combine(root, "a.dita"), Topic("a", "Тема А", "ПЕРВАЯ"));
        await File.WriteAllTextAsync(Path.Combine(root, "b.dita"), Topic("b", "Тема Б", "ВТОРАЯ"));
        var map = Path.Combine(root, "book.ditamap");
        await File.WriteAllTextAsync(map,
            "<map><title>Книга карты</title><topichead navtitle=\"РАЗДЕЛ_КАРТЫ\">" +
            "<topicref href=\"a.dita\"/><topicref href=\"b.dita\"/></topichead></map>");
        var project = new DitaProject(root);
        project.Scan();
        project.DocxLayout.PaperSize = "A5";
        project.DocxLayout.FooterText = "{page} из {pages}";
        var document = DitaDocument.Load(map);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        var file = await pane.RefreshAsync();
        Assert.EndsWith("-pages.html", file);

        async Task<int> WaitPagesAsync(Func<int, bool> ready)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (int.TryParse(await pane.EvaluateAsync("document.documentElement.getAttribute('data-pages') || '0'"), out var pages) && ready(pages))
                {
                    return pages;
                }
            }

            return 0;
        }

        var pages = await WaitPagesAsync(n => n > 2);
        Assert.True(pages > 2, "издание должно лечь на несколько листов; " + pane.CurrentFile + "; " + pane.StatusText);

        // Всё на месте ровно один раз и в порядке карты: текст обоих топиков, заголовок раздела и оглавление.
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').innerText.split('ПЕРВАЯ001').length - 1"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').innerText.split('ВТОРАЯ030').length - 1"));
        Assert.Contains("РАЗДЕЛ_КАРТЫ", await pane.EvaluateAsync("document.getElementById('pages').innerText"));
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('.sheet nav.toc').length") ?? "0") >= 1, "оглавление издания на листах");
        Assert.Equal("0", await pane.EvaluateAsync("Array.from(document.querySelectorAll('.sheet .content')).filter(c => c.scrollHeight > c.clientHeight + 1).length"));
        Assert.Equal("true", await pane.EvaluateAsync("document.getElementById('pages').innerText.indexOf('ПЕРВАЯ001') < document.getElementById('pages').innerText.indexOf('ВТОРАЯ001')"));
        Assert.Equal($"2 из {pages}", await pane.EvaluateAsync("document.querySelectorAll('.sheet .foot')[1].textContent"));
        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>«Страницы (живой)» карты учитывают «Оформление DOCX»: каждый топик верхнего уровня — с новой страницы,
    /// в оглавлении справа номер страницы, колонтитулы со своими первой и чётными страницами.</summary>
    [AvaloniaFact]
    public async Task MapPagesPreview_HonorsDocxLayout_PageBreaksAndTocPageNumbers()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string Topic(string name, string title, string marker) =>
            $"<topic id=\"{name}\"><title>{title}</title><body>" +
            string.Concat(Enumerable.Range(1, 20).Select(i => $"<p>{marker}{i:000} " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>")) +
            "</body></topic>";
        await File.WriteAllTextAsync(Path.Combine(root, "a.dita"), Topic("a", "Тема А", "ПЕРВАЯ"));
        await File.WriteAllTextAsync(Path.Combine(root, "b.dita"), Topic("b", "Тема Б", "ВТОРАЯ"));
        var map = Path.Combine(root, "book.ditamap");
        await File.WriteAllTextAsync(map, "<map><title>Книга</title><topicref href=\"a.dita\"/><topicref href=\"b.dita\"/></map>");
        var project = new DitaProject(root);
        project.Scan();
        project.DocxLayout.PaperSize = "A5";
        project.DocxLayout.TitlePage = false;
        project.DocxLayout.TableOfContents = true;
        project.DocxLayout.TocDepth = 1;
        project.DocxLayout.PageBreakBeforeTopLevel = true;
        project.DocxLayout.HeaderText = "ШАПКА {page}";
        project.DocxLayout.FooterText = "{page} из {pages}";
        project.DocxLayout.DifferentOddEven = true;
        project.DocxLayout.EvenHeaderText = "ЧЁТ {page}";
        project.DocxLayout.NoHeaderOnFirstPage = true;
        var document = DitaDocument.Load(map);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();

        async Task<int> WaitPagesAsync()
        {
            for (var i = 0; i < 150; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (int.TryParse(await pane.EvaluateAsync("document.documentElement.getAttribute('data-pages') || '0'"), out var pages) && pages > 2)
                {
                    return pages;
                }
            }

            return 0;
        }

        var pages = await WaitPagesAsync();
        Assert.True(pages > 2, "издание должно лечь на несколько листов; " + pane.CurrentFile + "; " + pane.StatusText);

        // Номер страницы в оглавлении совпадает с листом, где начинается глава.
        var toc = await pane.EvaluateAsync("(function(){" +
            "var sheets=Array.from(document.querySelectorAll('.sheet'));" +
            "function sheetOf(m){for(var i=0;i<sheets.length;i++){if(sheets[i].innerText.indexOf(m)>=0)return i+1;}return 0;}" +
            "var entries=Array.from(document.querySelectorAll('#pages .toc li'));" +
            "function tocPage(title){for(var i=0;i<entries.length;i++){var a=entries[i].querySelector('a.text');" +
            "if(a&&a.textContent.trim()===title)return entries[i].querySelector('.page').textContent;}return 'нет';}" +
            "return [sheetOf('ПЕРВАЯ001'),tocPage('Тема А'),sheetOf('ВТОРАЯ001'),tocPage('Тема Б')].join('|');})()");
        var parts = (toc ?? string.Empty).Split('|');
        Assert.Equal(4, parts.Length);
        Assert.True(int.Parse(parts[0]) > 0, "глава А найдена на листах: " + toc);
        Assert.Equal(parts[0], parts[1]); // номер страницы «Тема А» в оглавлении = лист начала главы
        Assert.Equal(parts[2], parts[3]); // то же для «Тема Б»
        Assert.True(int.Parse(parts[0]) != int.Parse(parts[2]), "каждый топик верхнего уровня начинается с нового листа: " + toc);

        // Колонтитулы: первая страница без колонтитула, чётная — свой текст, нечётная — основной.
        Assert.Equal("", await pane.EvaluateAsync("document.querySelectorAll('.sheet .head')[0].textContent"));
        Assert.Equal("ЧЁТ 2", await pane.EvaluateAsync("document.querySelectorAll('.sheet .head')[1].textContent"));
        Assert.Equal("", await pane.EvaluateAsync("document.querySelectorAll('.sheet .foot')[1].textContent")); // чётная — своего нижнего колонтитула нет
        Assert.Equal($"3 из {pages}", await pane.EvaluateAsync("document.querySelectorAll('.sheet .foot')[2].textContent"));
        Assert.Equal("ШАПКА 3", await pane.EvaluateAsync("document.querySelectorAll('.sheet .head')[2].textContent"));

        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>Г6: «Предпросмотр рядом с текстом» в окне — редактор слева, листы справа; набор в «Авторе» доходит до листов.</summary>
    [AvaloniaFact]
    public async Task LivePagedPreview_SideBySide_TypingReachesSheets()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(RepositoryRoot(), "samples", "GuideSample");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(Path.Combine(root, "concepts", "about.dita"));
        var view = new Desktop.Views.DocumentView(project, document, new CefPdfPrinter());
        var window = new Window { Width = 1400, Height = 850, Content = view };
        window.Show();
        view.ShowLivePreview = true;
        var live = view.LivePreview!;
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }

        // Правка текста абзаца в «Авторе» → через задержку новый текст в листах.
        var paragraph = document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        var editor = view.AuthorEditor.EditorFor(paragraph)!;
        editor.FocusEditor(0);
        editor.Text = "НАБРАННЫЙ_ТЕКСТ " + editor.Text;
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }

        var found = await live.EvaluateAsync("document.getElementById('pages').innerText.indexOf('НАБРАННЫЙ_ТЕКСТ') >= 0");
        Assert.Equal("true", found);

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);
        frame!.Save(Path.Combine(dir, "live-preview-side-by-side.png"));
        view.Dispose();
        window.Close();
    }

    /// <summary>Образцы таблиц (подписи, границы) в опубликованных HTML, DOCX и PDF — складываются в screenshots для просмотра глазами.</summary>
    [AvaloniaFact]
    public async Task TableSamples_PublishedToHtmlDocxPdf()
    {
        if (!Enabled)
        {
            return;
        }

        static string Table(string title, string attrs = "", int rows = 2) =>
            "<table" + attrs + ">" + title + "<tgroup cols=\"3\"><thead><row><entry>Параметр</entry><entry>Тип</entry><entry>Описание</entry></row></thead><tbody>" +
            string.Concat(Enumerable.Range(1, rows).Select(i => $"<row><entry>поле{i}</entry><entry>число</entry><entry>Описание {i}</entry></row>")) + "</tbody></tgroup></table>";
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "t.dita"),
            "<concept id=\"t\"><title>Таблицы</title><conbody><p>Все границы, с названием:</p>" + Table("<title>Параметры изображения</title>") +
            "<p>Без границ, пустое название:</p>" + Table("<title/>", " frame=\"none\" rowsep=\"0\" colsep=\"0\"") +
            "<p>Только горизонтальные линии, без названия:</p>" + Table("", " frame=\"topbot\" colsep=\"0\"") +
            "<p>Убрана линия под строкой и справа от столбца:</p>" + Table("<title>Выборочные линии</title>", " rowsep=\"0\"") +
            "<p>Маркер (Д3): <ph outputclass=\"mark-yellow\">жёлтый</ph>, <ph outputclass=\"mark-green\">зелёный</ph>, <ph outputclass=\"mark-red\">красный</ph>, " +
            "<ph outputclass=\"mark-blue\">синий</ph>, свой <ph outputclass=\"mark-ff8800\">оранжевый</ph> и <ph outputclass=\"mark-000080\">тёмно-синий</ph>; " +
            "<ph outputclass=\"mark-yellow size-18\">крупный</ph> и <ph outputclass=\"mark-yellow color-red\">красный по жёлтому</ph>.</p>" +
            "<p>Границы по сторонам (Д11): без верха, внутренние вертикальные убраны:</p>" +
            "<table frame=\"sides\" outputclass=\"frame-bottom frame-left frame-right\" colsep=\"0\"><title>Границы по сторонам</title><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\" colnum=\"1\"/><colspec colname=\"c2\" colnum=\"2\"/><colspec colname=\"c3\" colnum=\"3\"/><tbody>" +
            "<row><entry>А1</entry><entry>Б1</entry><entry>В1</entry></row><row><entry>А2</entry><entry rowsep=\"0\">Б2</entry><entry>В2</entry></row>" +
            "<row><entry>А3</entry><entry>Б3</entry><entry>В3</entry></row></tbody></tgroup></table>" +
            "<p>Блоки внутри ячеек (Д9):</p><table><tgroup cols=\"2\"><thead><row><entry>Что</entry><entry>Подробно</entry></row></thead><tbody>" +
            "<row><entry>Два абзаца</entry><entry><p>Первый абзац ячейки.</p><p>Второй абзац ячейки.</p></entry></row>" +
            "<row><entry>Абзац и список</entry><entry><p>Вводная фраза.</p><ul><li>Пункт один</li><li>Пункт два</li></ul></entry></row>" +
            "<row><entry>Текст и абзац</entry><entry>Текст прямо в ячейке<p>Абзац после текста.</p></entry></row>" +
            "<row><entry>Примечание</entry><entry><note>Заметка внутри ячейки.</note></entry></row></tbody></tgroup></table>" +
            "<p>Длинная таблица:</p>" + Table("<title>Длинная</title>", "", 50) + "</conbody></concept>");
        await File.WriteAllTextAsync(Path.Combine(root, "m.ditamap"), "<map><title>Образцы</title><topicref href=\"t.dita\"/></map>");
        var project = new DitaProject(root);
        project.Scan();
        var map = Path.Combine(root, "m.ditamap");
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);

        var html = new Core.Publishing.HtmlPublisher(project).Publish(map,
            new Core.Publishing.PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true });
        File.Copy(html.EntryFile, Path.Combine(dir, "tables.html"), true);
        var docx = Path.Combine(dir, "tables.docx");
        new Docx.DocxPublisher(project).Publish(map, new Core.Publishing.PublishOptions { Language = "ru" }, docx);
        var error = await new CefPdfPrinter().ExportAsync(html.EntryFile, Path.Combine(dir, "tables.pdf"), showHeaderFooter: false, headerText: null, footerText: null);
        Assert.Null(error);
    }

    /// <summary>
    /// Замечания (3): длинный топик со сносками и разрывом страницы — в «Страницах (живой)» и рядом с текстом: несколько листов, каждая сноска
    /// внизу того листа, где на неё ссылаются (без списка «Сноски» в конце), листы не переполнены, разрыв начинает новый лист,
    /// правка в «Авторе» добавляет листы.
    /// </summary>
    [AvaloniaFact]
    public async Task LivePages_Footnotes_AtSheetBottom_ManyPages_SideBySide()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var body = new System.Text.StringBuilder();
        for (var s = 1; s <= 6; s++)
        {
            body.Append($"<section><title>Раздел {s}</title>");
            for (var i = 1; i <= 5; i++)
            {
                body.Append($"<p>Абзац {s}.{i}. ").Append(string.Concat(Enumerable.Repeat("Текст для раскладки по листам. ", 12)));
                if (i == 3)
                {
                    body.Append($"Ссылка<fn>Сноска {s} — пояснение.</fn> в тексте.");
                }

                body.Append("</p>");
            }

            body.Append("</section>");
        }

        body.Append("<p outputclass=\"page-break-before\">С НОВОГО ЛИСТА</p>");
        var file = Path.Combine(root, "long.dita");
        await File.WriteAllTextAsync(file, "<topic id=\"t\"><title>Длинный</title><body>" + body + "</body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(file);
        var view = new Desktop.Views.DocumentView(project, document, new CefPdfPrinter());
        var window = new Window { Width = 1400, Height = 850, Content = view };
        window.Show();
        view.ShowLivePreview = true;
        var live = view.LivePreview!;

        async Task<int> PagesAsync(Func<int, bool> ready)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (int.TryParse(await live.EvaluateAsync("document.documentElement.getAttribute('data-pages') || '0'"), out var n) && ready(n))
                {
                    return n;
                }
            }

            return 0;
        }

        var pages = await PagesAsync(n => n > 2);
        Assert.True(pages > 2, "длинный топик — несколько листов, а не один: " + pages);

        // Каждая сноска — на листе со ссылкой на неё; в конце списка «Сноски» нет.
        var mismatched = await live.EvaluateAsync(
            "Array.from(document.querySelectorAll('.sheet')).filter(s => s.querySelectorAll('a.fn-ref').length !== s.querySelectorAll('.fnarea li').length).length");
        Assert.Equal("0", mismatched);
        Assert.Equal("6", await live.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.Equal("0", await live.EvaluateAsync("document.querySelectorAll('#pages .footnotes').length"));
        Assert.Equal("0", await live.EvaluateAsync("Array.from(document.querySelectorAll('.sheet .content')).filter(c => c.scrollHeight > c.clientHeight + 1).length"));
        Assert.Equal("1", await live.EvaluateAsync("document.querySelectorAll('.sheet .fn-ref')[0].textContent")); // номер без скобок

        // Разрыв страницы: абзац — первым на своём листе.
        Assert.Equal("true", await live.EvaluateAsync(
            "(function(){var p=Array.from(document.querySelectorAll('#pages p')).find(x=>x.textContent.indexOf('С НОВОГО ЛИСТА')>=0);var m=p.closest('main');return m.textContent.trim().indexOf('С НОВОГО ЛИСТА')===0;})()"));

        // Все листы досягаемы прокруткой (страница выше окна).
        Assert.Equal("true", await live.EvaluateAsync("document.documentElement.scrollHeight > window.innerHeight * 2"));

        // Правка в «Авторе» — листов больше.
        var paragraph = document.Root.DescendantsAndSelf().First(n => n.Name == "p");
        var editor = view.AuthorEditor.EditorFor(paragraph)!;
        editor.FocusEditor(0);
        editor.Text = string.Concat(Enumerable.Repeat("Ещё много текста. ", 400)) + editor.Text;
        var more = await PagesAsync(n => n > pages);
        Assert.True(more > pages, $"после правки листов должно стать больше ({pages} → {more})");

        // Абзац длиннее листа не обрезается краем: он продолжается на следующих листах, весь текст на месте, листы не переполнены.
        Assert.Equal("400", await live.EvaluateAsync("(document.getElementById('pages').innerText.match(/Ещё много текста/g) || []).length"));
        Assert.Equal("0", await live.EvaluateAsync("Array.from(document.querySelectorAll('.sheet .content')).filter(c => c.scrollHeight > c.clientHeight + 1).length"));
        Assert.True(int.Parse((await live.EvaluateAsync("document.querySelectorAll('#pages p.cont').length"))!) >= 1, "у разрезанного абзаца есть продолжение");
        // Заголовок раздела не остаётся один: на первом листе после него есть начало абзаца.
        Assert.Equal("true", await live.EvaluateAsync("document.querySelectorAll('.sheet')[0].innerText.indexOf('Ещё много текста') >= 0"));

        var frame = window.CaptureRenderedFrame();
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots"));
        frame?.Save(Path.Combine(AppContext.BaseDirectory, "screenshots", "live-pages-footnotes.png"));
        view.Dispose();
        window.Close();
    }

    /// <summary>Task 15: правка одного верхнеуровневого блока переразбивает только хвост документа — число листов и текст
    /// листов совпадают с полной раскладкой; листы префикса не пересоздаются (пул и инкрементальный путь работают).</summary>
    [AvaloniaFact]
    public async Task LivePagedPreview_IncrementalChange_MatchesFullRelayout()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "one.dita");
        await File.WriteAllTextAsync(file,
            "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();

        async Task<bool> WaitForAsync(string expression, Func<string?, bool> done)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (done(await pane.EvaluateAsync(expression)))
                {
                    return true;
                }
            }
            return false;
        }

        // Страница листов должна успеть загрузить скрипт раскладки, иначе первый ditaSetContent уйдёт в пустоту.
        Assert.True(await WaitForAsync("document.documentElement.getAttribute('data-pages')",
            value => int.TryParse(value, out var ready) && ready >= 1), "страница листов загрузилась и разложена");

        var first = PagedPreview_Html(80);
        Assert.True(pane.UpdateLiveWith(first));
        Assert.True(await WaitForAsync("ditaPageCount()",
            value => int.TryParse(value, out var pages) && pages > 2),
            "исходный документ должен занимать несколько страниц");

        // Инкрементальный путь сохраняет <main> первого листа нетронутым; полный — очищает лист (даже из пула) заново.
        Assert.True(await WaitForAsync(
            "(function(){window.__firstMain = document.querySelector('#pages .sheet .content main'); return 'arm:ok';})()",
            value => value == "arm:ok"), "проба первого листа поставлена");

        var changed = first.Replace("Абзац 40.", "ИЗМЕНЕННЫЙ_АБЗАЦ_40.");
        Assert.True(pane.UpdateLiveWith(changed));
        Assert.True(await WaitForAsync(
            "'inc:' + (document.getElementById('pages').innerText.indexOf('ИЗМЕНЕННЫЙ_АБЗАЦ_40.') >= 0)",
            value => value == "inc:true"),
            "инкрементальное обновление должно дойти до листов");
        Assert.True(await WaitForAsync(
            "'same:' + (document.querySelector('#pages .sheet .content main') === window.__firstMain)",
            value => value == "same:true"),
            "инкрементальный путь не пересоздаёт лист с сохранённым префиксом");
        // Снимок инкрементального результата — на странице: длинный innerText не гоняем через заголовок.
        Assert.True(await WaitForAsync(
            "(function(){window.__incPages = document.documentElement.getAttribute('data-pages');" +
            "window.__incText = document.getElementById('pages').innerText;" +
            "window.__incCount = String(ditaPageCount()); return 'snap:ok';})()",
            value => value == "snap:ok"), "снимок инкрементальной раскладки сохранён");

        // Заведомо другое промежуточное тело отключает инкрементальный путь — далее полная раскладка.
        Assert.True(pane.UpdateLiveWith("<p>ПОЛНЫЙ_СБРОС</p>"));
        Assert.True(await WaitForAsync("'reset:' + (document.getElementById('pages').innerText.indexOf('ПОЛНЫЙ_СБРОС') >= 0)",
            value => value == "reset:true"),
            "промежуточный сброс должен переразложить документ");
        Assert.True(pane.UpdateLiveWith(changed));
        Assert.True(await WaitForAsync(
            "'back:' + (document.getElementById('pages').innerText.indexOf('ИЗМЕНЕННЫЙ_АБЗАЦ_40.') >= 0)",
            value => value == "back:true"),
            "полная раскладка должна вернуть изменённый текст");

        Assert.True(await WaitForAsync(
            "'cmp:' + [(document.documentElement.getAttribute('data-pages') === window.__incPages).toString()," +
            "(document.getElementById('pages').innerText === window.__incText).toString()," +
            "(String(ditaPageCount()) === window.__incCount).toString()].join('|')",
            value => value == "cmp:true|true|true"),
            "полная раскладка совпадает с инкрементальной: число листов и текст листов");
        Assert.True(await WaitForAsync(
            "'ovf:' + Array.from(document.querySelectorAll('.sheet .content')).filter(c => c.scrollHeight > c.clientHeight + 1).length",
            value => value == "ovf:0"), "листы не переполнены");
        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>Task 15 (остаточные проверки Task 14): якорь скроллит видимый лист и возвращает false для неизвестного id;
    /// переход к странице, текущая страница и восстановление позиции согласованы при ручном масштабе 2.0 и 0.25 и fit ~0.1;
    /// неизменившееся тело не пересчитывает листы и не сбрасывает прокрутку; resize в ручном режиме не меняет масштаб.</summary>
    [AvaloniaFact]
    public async Task LivePagedPreview_NavigationZoomAndAnchor_Roundtrip()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "nav.dita");
        await File.WriteAllTextAsync(file,
            "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();

        async Task<bool> WaitForAsync(string expression, Func<string?, bool> done)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (done(await pane.EvaluateAsync(expression)))
                {
                    return true;
                }
            }
            return false;
        }

        static double Number(string? text) => double.Parse(text ?? "0", CultureInfo.InvariantCulture);
        static double? ZoomOf(string? value)
        {
            if (value is null)
            {
                return null;
            }
            var colon = value.IndexOf(':');
            var bar = value.IndexOf('|');
            return colon >= 0 && bar > colon &&
                   double.TryParse(value[(colon + 1)..bar], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? z : null;
        }
        static string PageOf(string? value)
        {
            var bar = value?.IndexOf('|') ?? -1;
            return bar < 0 ? string.Empty : value![(bar + 1)..];
        }
        static bool ZoomPageIs(string? value, double zoom, int page) =>
            ZoomOf(value) is { } z && Math.Abs(z - zoom) < 0.001 && PageOf(value) == page.ToString(CultureInfo.InvariantCulture);

        Assert.True(await WaitForAsync("document.documentElement.getAttribute('data-pages')",
            value => int.TryParse(value, out var ready) && ready >= 1), "страница листов загрузилась и разложена");

        static string Paragraphs(int from, int to) =>
            string.Concat(Enumerable.Range(from, to - from + 1).Select(i =>
                $"<p>Абзац {i}. " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>"));
        var body = Paragraphs(1, 60) + "<h2 id=\"anchor-target\">ЦЕЛЬ_ЯКОРЯ</h2>" + Paragraphs(61, 200);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitForAsync(
            "'body:' + (document.getElementById('pages').innerText.indexOf('Абзац 200.') >= 0)",
            value => value == "body:true"), "длинный документ разложен по листам");
        Assert.True(await WaitForAsync("'pc:' + ditaPageCount()",
            value => value is not null && value.StartsWith("pc:", StringComparison.Ordinal) &&
                     int.TryParse(value[3..], out var pages) && pages >= 6), "документ занимает много листов");

        // (а) Якорь: переход к видимому элементу листа прокручивает окно; неизвестный id — false.
        Assert.True(await WaitForAsync(
            "(function(){var ok=ditaScrollToAnchor('anchor-target');" +
            "var el=document.querySelector('#pages [id=\"anchor-target\"]');" +
            "if(!el){return 'anc:'+ok+'|нет-элемента';}" +
            "var r=el.getBoundingClientRect();" +
            "return 'anc:' + [ok, document.getElementById('pages').contains(el), r.top >= -2, r.top < window.innerHeight, " +
            "window.pageYOffset > 0, ditaScrollToAnchor('НЕТ_ТАКОГО_ЯКОРЯ')].join('|');})()",
            value => value == "anc:true|true|true|true|true|false"),
            "якорь скроллит видимый лист, неизвестный id — false");

        // (в) То же самое тело: ditaSetContent ничего не пересчитывает и не трогает прокрутку.
        await pane.EvaluateAsync("ditaSetZoom(1)");
        await pane.EvaluateAsync("ditaGoToPage(3)");
        Assert.True(await WaitForAsync("'nav1:' + document.getElementById('pages').style.zoom + '|' + ditaCurrentPage()",
            value => ZoomPageIs(value, 1, 3)), "переход к странице 3 при масштабе 1");
        Assert.True(await WaitForAsync(
            "(function(){window.__noopY = window.pageYOffset; window.__noopMain = document.querySelector('#pages .sheet .content main');" +
            "window.__noopMain.setAttribute('data-probe','kept'); return 'nooparm:ok';})()",
            value => value == "nooparm:ok"), "проба неизменившегося тела поставлена");
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitForAsync(
            "'noop:' + [window.pageYOffset===window.__noopY, document.querySelector('#pages .sheet .content main')===window.__noopMain," +
            "window.__noopMain.getAttribute('data-probe')==='kept'].join('|')",
            value => value == "noop:true|true|true"), "неизменившееся тело не пересчитывает листы и не сбрасывает прокрутку");

        // (б) Один и тот же номер страницы до и после инкрементальной перераскладки — на всех масштабах.
        async Task AssertPageRoundtripAsync(string zoomJs, double zoom, int page, string marker, string changedBody)
        {
            await pane.EvaluateAsync("ditaSetZoom(" + zoomJs + ")");
            await pane.EvaluateAsync("ditaGoToPage(" + page + ")");
            Assert.True(await WaitForAsync("'rt:' + document.getElementById('pages').style.zoom + '|' + ditaCurrentPage()",
                value => ZoomPageIs(value, zoom, page)), $"переход к странице {page} при масштабе {zoom}");
            Assert.True(pane.UpdateLiveWith(changedBody));
            Assert.True(await WaitForAsync("'txt:' + (document.getElementById('pages').innerText.indexOf('" + marker + "') >= 0)",
                value => value == "txt:true"), "новый текст дошёл до листов: " + marker);
            Assert.True(await WaitForAsync("'rt2:' + document.getElementById('pages').style.zoom + '|' + ditaCurrentPage()",
                value => ZoomPageIs(value, zoom, page)), $"позиция страницы {page} восстанавливается при масштабе {zoom}");
        }

        var v1 = body.Replace("Абзац 200.", "АБЗАЦ_200.");
        await AssertPageRoundtripAsync("2", 2.0, 3, "АБЗАЦ_200.", v1);

        var v2 = v1.Replace("Абзац 199.", "АБЗАЦ_199.");
        await AssertPageRoundtripAsync("0.25", 0.25, 3, "АБЗАЦ_199.", v2);

        // Режим fit в узком окне сжимает лист примерно до 0.1.
        await pane.EvaluateAsync("ditaSetZoom('fit')");
        window.Width = 120;
        string? fitZoomText = null;
        Assert.True(await WaitForAsync(
            "'fit:' + document.documentElement.clientWidth + '|' + document.getElementById('pages').style.zoom",
            value =>
            {
                if (value is null || !value.StartsWith("fit:", StringComparison.Ordinal))
                {
                    return false;
                }
                var bar = value.IndexOf('|');
                if (bar < 0 || !int.TryParse(value[4..bar], out var width) || width > 300 ||
                    !double.TryParse(value[(bar + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ||
                    z <= 0.05 || z >= 0.2)
                {
                    return false;
                }
                fitZoomText = value[(bar + 1)..];
                return true;
            }),
            "в режиме fit узкое окно уменьшает лист примерно до 0.1");
        var fitZoom = Number(fitZoomText);
        await pane.EvaluateAsync("ditaGoToPage(3)");
        Assert.True(await WaitForAsync("'rtf:' + document.getElementById('pages').style.zoom + '|' + ditaCurrentPage()",
            value => ZoomPageIs(value, fitZoom, 3)), "переход к странице 3 в режиме fit");
        var v3 = v2.Replace("Абзац 198.", "АБЗАЦ_198.");
        Assert.True(pane.UpdateLiveWith(v3));
        Assert.True(await WaitForAsync("'txt3:' + (document.getElementById('pages').innerText.indexOf('АБЗАЦ_198.') >= 0)",
            value => value == "txt3:true"), "новый текст дошёл до листов в fit-масштабе");
        Assert.True(await WaitForAsync("'rtf2:' + document.getElementById('pages').style.zoom + '|' + ditaCurrentPage()",
            value => ZoomPageIs(value, fitZoom, 3)), "позиция страницы 3 восстанавливается в режиме fit");

        // (г) Ручной масштаб переживает изменение размера окна.
        await pane.EvaluateAsync("ditaSetZoom(2)");
        window.Width = 700;
        Assert.True(await WaitForAsync(
            "'wide:' + document.documentElement.clientWidth + '|' + document.getElementById('pages').style.zoom",
            value =>
            {
                if (value is null || !value.StartsWith("wide:", StringComparison.Ordinal))
                {
                    return false;
                }
                var bar = value.IndexOf('|');
                return bar > 5 && int.TryParse(value[5..bar], out var width) && width > 300 &&
                       double.TryParse(value[(bar + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) &&
                       Math.Abs(z - 2.0) < 0.001;
            }), "ручной масштаб 2.0 сохраняется после изменения размера окна");

        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>Task 15: инкрементальная перераскладка документа с разрывами перед главами и оглавлением — номера страниц
    /// в оглавлении и якоря пересчитываются, результат совпадает с полной раскладкой; ручной ditaPaginate() — всегда
    /// полный пересчёт.</summary>
    [AvaloniaFact]
    public async Task LivePagedPreview_IncrementalChange_UpdatesTocPages_AndManualPaginateIsFull()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "toc.dita");
        await File.WriteAllTextAsync(file,
            "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();

        async Task<bool> WaitForAsync(string expression, Func<string?, bool> done)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (done(await pane.EvaluateAsync(expression)))
                {
                    return true;
                }
            }
            return false;
        }

        Assert.True(await WaitForAsync("document.documentElement.getAttribute('data-pages')",
            value => int.TryParse(value, out var ready) && ready >= 1), "страница листов загрузилась и разложена");

        static string Paragraphs(int from, int to) =>
            string.Concat(Enumerable.Range(from, to - from + 1).Select(i =>
                $"<p>Абзац {i}. " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>"));
        var toc = "<nav class=\"toc\"><ul><li><a class=\"text\" href=\"#ch2\">Глава 2</a><span class=\"page\"></span></li>" +
                  "<li><a class=\"text\" href=\"#ch3\">Глава 3</a><span class=\"page\"></span></li></ul></nav>";
        var body = toc + "<h1 id=\"intro\">Введение</h1>" + Paragraphs(1, 30) +
                   "<h2 id=\"ch2\" class=\"page-break-before\">Глава 2</h2>" + Paragraphs(31, 60) +
                   "<h2 id=\"ch3\" class=\"page-break-before\">Глава 3</h2>" + Paragraphs(61, 90);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitForAsync("'pc:' + ditaPageCount()",
            value => value is not null && value.StartsWith("pc:", StringComparison.Ordinal) &&
                     int.TryParse(value[3..], out var pages) && pages >= 5), "документ с главами разложен по листам");
        Assert.True(await WaitForAsync("'toc:' + Array.from(document.querySelectorAll('#pages .toc li .page')).map(p => p.textContent).join(',')",
            value => value is not null && value.StartsWith("toc:", StringComparison.Ordinal) &&
                     value[4..].Split(',', StringSplitOptions.RemoveEmptyEntries).Length == 2), "оглавление получило номера страниц");

        Assert.True(await WaitForAsync(
            "(function(){window.__firstMain = document.querySelector('#pages .sheet .content main'); return 'arm:ok';})()",
            value => value == "arm:ok"), "проба первого листа поставлена");

        var changed = body.Replace("Абзац 45. ", "Абзац 45. ДОБАВКА_45 " + string.Concat(Enumerable.Repeat("дополнительное слово ", 200)));
        Assert.True(pane.UpdateLiveWith(changed));
        Assert.True(await WaitForAsync("'inc:' + (document.getElementById('pages').innerText.indexOf('ДОБАВКА_45') >= 0)",
            value => value == "inc:true"), "инкрементальное обновление дошло до листов");
        Assert.True(await WaitForAsync(
            "'same:' + (document.querySelector('#pages .sheet .content main') === window.__firstMain)",
            value => value == "same:true"), "инкрементальный путь сохранил листы префикса");
        Assert.True(await WaitForAsync(
            "(function(){window.__pages = document.documentElement.getAttribute('data-pages');" +
            "window.__text = document.getElementById('pages').innerText;" +
            "window.__toc = Array.from(document.querySelectorAll('#pages .toc li .page')).map(p => p.textContent).join(',');" +
            "return 'snap:ok';})()",
            value => value == "snap:ok"), "снимок инкрементального результата сохранён");

        // Ручной ditaPaginate() — всегда полная раскладка: <main> первого листа пересоздаётся, результат тот же.
        await pane.EvaluateAsync("ditaPaginate()");
        Assert.True(await WaitForAsync(
            "'man:' + (document.querySelector('#pages .sheet .content main') === window.__firstMain)",
            value => value == "man:false"), "ditaPaginate() пересчитывает листы полностью");
        Assert.True(await WaitForAsync(
            "'cmp:' + [(document.documentElement.getAttribute('data-pages') === window.__pages).toString()," +
            "(document.getElementById('pages').innerText === window.__text).toString()," +
            "(Array.from(document.querySelectorAll('#pages .toc li .page')).map(p => p.textContent).join(',') === window.__toc).toString()," +
            "(window.__toc.split(',').length === 2 && window.__toc.split(',')[1] !== window.__toc.split(',')[0]).toString()].join('|')",
            value => value == "cmp:true|true|true|true"), "полная раскладка совпала с инкрементальной, номера глав в оглавлении разные");

        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>Task 13: EvaluateAsync и таймер страниц делят document.title — параллельные вызовы
    /// должны получать собственный результат, а не маркер соседнего вызова (регрессия таймерной гонки).</summary>
    [AvaloniaFact]
    public async Task EvaluateAsync_ConcurrentCalls_ReturnOwnResults()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "one.dita");
        await File.WriteAllTextAsync(file,
            "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();

        async Task<bool> WaitForAsync(string expression, Func<string?, bool> done)
        {
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                if (done(await pane.EvaluateAsync(expression)))
                {
                    return true;
                }
            }
            return false;
        }

        Assert.True(await WaitForAsync("document.documentElement.getAttribute('data-pages')",
            value => int.TryParse(value, out var ready) && ready >= 1), "страница листов загрузилась и разложена");

        // Таймер страниц уже тикает (Format=Pages запускает его в UpdateToolbar). Параллельные вызовы
        // проверяют, что общий маркер заголовка сериализован, а результат не подменяется чужим.
        for (var round = 0; round < 5; round++)
        {
            var values = await Task.WhenAll(
                pane.EvaluateAsync("'A' + " + round),
                pane.EvaluateAsync("'B' + " + round));
            Assert.Equal("A" + round, values[0]);
            Assert.Equal("B" + round, values[1]);
        }

        pane.DisposeBrowser();
        window.Close();
    }

    /// <summary>Первая раскладка ждёт load картинки (waitImages ≥ 1), картинка рисуется в натуральных
    /// пропорциях, следующий текст — после неё, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_FirstLayout_WaitsForImageLoad()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);

        Assert.Equal("sent", await pane.EvaluateAsync(
            "(function(){var svg='<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"300\"><rect width=\"200\" height=\"300\" fill=\"#36c\"/></svg>';" +
            "window.__blobUrl=URL.createObjectURL(new Blob([svg],{type:'image/svg+xml'}));" +
            "ditaSetContent('<p>ДО_КАРТИНКИ</p><p><img id=\"waited\" src=\"'+window.__blobUrl+'\" alt=\"картинка\"></p><p>ПОСЛЕ_КАРТИНКИ</p>');" +
            "return 'sent';})()"));

        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var doc = JsonDocument.Parse(value);
            var e = doc.RootElement;
            return e.GetProperty("layouts").GetInt32() > before && !e.GetProperty("pending").GetBoolean();
        }), "раскладка с новой картинкой завершилась");
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("waitedImages").GetInt32() >= 1, "раскладка ждала незагруженную картинку: " + report);

        var geom = await pane.EvaluateAsync(
            "(function(){var img=document.querySelector('#pages img#waited');if(!img)return 'нет';" +
            "var r=img.getBoundingClientRect(),c=img.closest('.content').getBoundingClientRect();" +
            "return [img.naturalWidth,img.naturalHeight,Math.round(r.width),Math.round(r.height)," +
            "Math.round(c.height),Math.round(r.height)<=Math.round(c.height)+1].join('|');})()");
        var parts = (geom ?? string.Empty).Split('|');
        Assert.Equal(6, parts.Length);
        var naturalWidth = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var naturalHeight = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var drawnWidth = int.Parse(parts[2], CultureInfo.InvariantCulture);
        var drawnHeight = int.Parse(parts[3], CultureInfo.InvariantCulture);
        Assert.True(naturalWidth > 0 && naturalHeight > 0, "картинка загружена до замера: " + geom);
        Assert.True(drawnHeight > 100 && drawnHeight <= int.Parse(parts[4], CultureInfo.InvariantCulture) + 1, "высота картинки в пределах листа: " + geom);
        Assert.True(Math.Abs((double)drawnWidth / drawnHeight - (double)naturalWidth / naturalHeight) < 0.03, "пропорции картинки сохранены: " + geom);
        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').textContent.indexOf('ДО_КАРТИНКИ') >= 0 && " +
            "document.getElementById('pages').textContent.indexOf('ДО_КАРТИНКИ') < document.getElementById('pages').textContent.indexOf('ПОСЛЕ_КАРТИНКИ'))"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_FirstLayout_WaitsForImageLoad");
    }

    /// <summary>Поздний load картинок (одна операция, две картинки) пересчитывает документ, сохраняя
    /// лист; два события, пришедшие пока пересчёт ждёт ресурсы, дают ровно один новый пересчёт.</summary>
    [AvaloniaFact]
    public async Task LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        static string Paragraphs(int from, int to) =>
            string.Concat(Enumerable.Range(from, to - from + 1).Select(i =>
                $"<p>Абзац {i}. " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>"));
        var body = Paragraphs(1, 25) + "<p>ДО_КАРТИНКИ</p><p><img data-deferred=\"1\" alt=\"первая\"></p>" +
                   Paragraphs(26, 50) + "<p>ДО_ВТОРОЙ</p><p><img data-deferred=\"2\" alt=\"вторая\"></p>" +
                   Paragraphs(51, 80) + "<p>КОНЕЦ_ДОКУМЕНТА</p>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "исходное тело разложено");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var pages) && pages >= 3), "тело занимает несколько листов");
        await pane.EvaluateAsync("ditaSetZoom(1)");
        await pane.EvaluateAsync("ditaGoToPage(2)");
        var before = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement.GetProperty("layouts").GetInt32();

        Assert.Equal("2", await pane.EvaluateAsync(
            "(function(){var imgs=document.querySelectorAll('#src img[data-deferred]');" +
            "for(var i=0;i<imgs.length;i++){imgs[i].src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(" +
            "'<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"300\"><rect width=\"200\" height=\"300\" fill=\"#6a3\"/></svg>');}" +
            "return String(imgs.length);})()"));

        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return d.RootElement.GetProperty("layouts").GetInt32() > before && !d.RootElement.GetProperty("pending").GetBoolean();
        }), "поздняя загрузка картинок вызвала пересчёт");
        var afterLoad = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement.GetProperty("layouts").GetInt32();
        Assert.Equal("2", await pane.EvaluateAsync("ditaCurrentPage()"));
        Assert.Equal("2", await pane.EvaluateAsync("document.querySelectorAll('#pages img[data-deferred]').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages img[data-deferred]'),function(i){return i.getBoundingClientRect().height>50;})"));

        // Два события ресурсов в одном синхронном вызове: второе приходит, пока первый пересчёт ждёт ресурсы.
        Assert.Equal("ok", await pane.EvaluateAsync(
            "(function(){var imgs=document.querySelectorAll('#src img[data-deferred]');" +
            "imgs[0].dispatchEvent(new Event('load'));imgs[1].dispatchEvent(new Event('load'));return 'ok';})()"));
        Assert.True(await WaitAsync(pane, "ditaLayoutReport().layouts", v => int.TryParse(v, out var n) && n > afterLoad), "события ресурсов вызвали пересчёт");
        Assert.True(await WaitAsync(pane, "ditaLayoutReport().pending", v => v == "false"), "пересчёт завершён");
        await Task.Delay(700);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((afterLoad + 1).ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("ditaLayoutReport().layouts"));
        Assert.Equal("2", await pane.EvaluateAsync("ditaCurrentPage()"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('КОНЕЦ_ДОКУМЕНТА').length - 1"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage");
    }

    /// <summary>Поздняя загрузка картинки и событие шрифтов запускают полную перераскладку документа
    /// со сносками: текст сноски не теряется и остаётся внизу листа со ссылкой на неё.</summary>
    [AvaloniaFact]
    public async Task LivePages_LateResourceLoad_KeepsFootnoteText()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        var body =
            "<p>Абзац со сноской <a class=\"fn-ref\" href=\"#fn1\" id=\"fnref1\">[1]</a> в тексте.</p>" +
            "<p class=\"page-break-before\">ВТОРОЙ_ЛИСТ_СО_СНОСКОЙ</p>" +
            string.Concat(Enumerable.Repeat("<p>Текст второго листа. " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>", 6)) +
            "<p><img data-late=\"1\" alt=\"поздняя картинка\"></p>" +
            "<p>ПОСЛЕ_ПОЗДНЕЙ_КАРТИНКИ</p>" +
            "<div class=\"footnotes\"><h2>Сноски</h2><ol><li id=\"fn1\">СНОСКА_ДЛЯ_РЕГРЕССИИ — текст сноски. <a href=\"#fnref1\">&#8617;</a></li></ol></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "тело со сноской разложено");
        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var s=document.querySelector('#pages .sheet');" +
            "return String(!!s && !!s.querySelector('a.fn-ref') && !!s.querySelector('.fnarea') && " +
            "s.querySelector('.fnarea').textContent.indexOf('СНОСКА_ДЛЯ_РЕГРЕССИИ') >= 0);})()"));

        var afterFirst = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.Equal("ok", await pane.EvaluateAsync(
            "(function(){var img=document.querySelector('#src img[data-late]');" +
            "img.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(" +
            "'<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"300\"><rect width=\"200\" height=\"300\" fill=\"#6a3\"/></svg>');" +
            "return 'ok';})()"));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > afterFirst;
        }), "поздняя загрузка картинки пересчитала документ");
        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var s=document.querySelector('#pages .sheet');" +
            "return String(!!s && !!s.querySelector('a.fn-ref') && !!s.querySelector('.fnarea') && " +
            "s.querySelector('.fnarea').textContent.indexOf('СНОСКА_ДЛЯ_РЕГРЕССИИ') >= 0);})()"));

        var afterImage = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.Equal("ok", await pane.EvaluateAsync("(document.fonts.dispatchEvent(new Event('loadingdone')), 'ok')"));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > afterImage;
        }), "позднее событие шрифтов пересчитало документ");
        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var s=document.querySelector('#pages .sheet');" +
            "return String(!!s && !!s.querySelector('a.fn-ref') && !!s.querySelector('.fnarea') && " +
            "s.querySelector('.fnarea').textContent.indexOf('СНОСКА_ДЛЯ_РЕГРЕССИИ') >= 0);})()"));
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_LateResourceLoad_KeepsFootnoteText");
    }

    /// <summary>Правка раннего блока и поздний load картинки из более позднего блока: пересчёт начинается
    /// с более раннего из двух блоков, поэтому на сохранённых листах нет старого текста.</summary>
    [AvaloniaFact]
    public async Task LivePages_EarlierEditWithLaterImageLoad_ShowsEditedText()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        static string Words() => string.Concat(Enumerable.Repeat("слово ", 30));
        string Body(string early) =>
            "<p>ПЕРВЫЙ_ЛИСТ. " + Words() + "</p>" +
            "<p class=\"page-break-before\">" + early + " " + Words() + "</p>" +
            "<p>Второй абзац второго листа. " + Words() + "</p>" +
            "<p class=\"page-break-before\">ТРЕТИЙ_ЛИСТ. " + Words() + "</p>" +
            "<p>Абзац перед картинкой на третьем листе. " + Words() + "</p>" +
            "<p><img data-reload=\"1\" alt=\"картинка\"></p>" +
            "<p>ПОСЛЕ_КАРТИНКИ. " + Words() + "</p>";
        var first = Body("СТАРЫЙ_ТЕКСТ_РАННЕГО_БЛОКА");
        var changed = Body("НОВЫЙ_ТЕКСТ_РАННЕГО_БЛОКА");
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(first));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "исходное тело разложено");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var pages) && pages >= 3), "тело занимает три листа");
        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').innerText.indexOf('СТАРЫЙ_ТЕКСТ_РАННЕГО_БЛОКА') >= 0)"));
        Assert.Equal("false", await pane.EvaluateAsync(
            "String(document.getElementById('pages').innerText.indexOf('НОВЫЙ_ТЕКСТ_РАННЕГО_БЛОКА') >= 0)"));

        var beforeEdit = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        // Правка и поздний load картинки из более позднего блока приходят в одном синхронном вызове:
        // картинка уже успела «загрузиться» из нового DOM, пока раскладка ждёт ресурсы (микрозадачу).
        Assert.Equal("ok", await pane.EvaluateAsync(
            "(function(){ditaSetContent(" + Core.Publishing.PagedPreview.JsString(changed) + ");" +
            "var pending=ditaLayoutReport().pending;" +
            "document.querySelector('#src img[data-reload]').dispatchEvent(new Event('load'));" +
            "return pending ? 'ok' : 'not-pending';})()"));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > beforeEdit;
        }), "правка с перезагрузкой картинки разложена");
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').innerText.split('НОВЫЙ_ТЕКСТ_РАННЕГО_БЛОКА').length - 1"));
        Assert.Equal("0", await pane.EvaluateAsync("document.getElementById('pages').innerText.split('СТАРЫЙ_ТЕКСТ_РАННЕГО_БЛОКА').length - 1"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_EarlierEditWithLaterImageLoad_ShowsEditedText");
    }

    /// <summary>pre, подпись figure и одно длинное слово делятся между листами: весь текст на месте,
    /// у разрезанных блоков есть продолжение, ни один видимый элемент не выходит за .content.</summary>
    [AvaloniaFact]
    public async Task LivePages_PreFigcaptionAndLongWord_AreSplit_WithoutClipping()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var code = string.Concat(Enumerable.Range(1, 90).Select(i => $"СТРОКА_КОДА_{i:000} значение {i}\n")).TrimEnd();
        var caption = "ПОДПИСЬ_НАЧАЛО " + string.Concat(Enumerable.Repeat("слово подписи ", 400)) + "ПОДПИСЬ_КОНЕЦ";
        var word = "НЕРАЗРЫВНОЕ_" + new string('Ж', 900) + "_СЛОВО";
        var body = "<p>НАЧАЛО_ТЕЛА " + string.Concat(Enumerable.Repeat("вводный текст ", 40)) + "</p>" +
                   "<pre>КОД_НАЧАЛО\n" + code + "\nКОД_КОНЕЦ</pre>" +
                   "<figure><figcaption class=\"fig-title\">" + caption + "</figcaption></figure>" +
                   "<p class=\"long-word\">" + word + "</p><p>КОНЕЦ_ДОКУМЕНТА</p>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "документ разложен");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 3), "длинное содержимое занимает несколько листов");

        // Длинный textContent не возвращаем через заголовок (он ограничен по длине):
        // проверяем наличие каждого фрагмента в самой странице.
        foreach (var token in new[] { "КОД_НАЧАЛО", "КОД_КОНЕЦ", "ПОДПИСЬ_КОНЕЦ", word, "КОНЕЦ_ДОКУМЕНТА" })
        {
            Assert.Equal("true", await pane.EvaluateAsync(
                "String(document.getElementById('pages').textContent.replace(/\\s+/g,'').indexOf(" +
                Core.Publishing.PagedPreview.JsString(token) + ") >= 0)"));
        }
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages pre').length") ?? "0") >= 2, "pre разрезан на несколько листов");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages .cont').length") ?? "0") >= 2, "у разрезанных блоков есть продолжения");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "нормальный текст не потребовал увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_PreFigcaptionAndLongWord_AreSplit_WithoutClipping");
    }

    /// <summary>Картинка выше листа масштабируется с сохранением пропорций до полезной высоты;
    /// следующий за ней текст на месте, обрезания и предупреждений нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_OversizedImage_IsScaledToContentBox()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"4000\"><rect width=\"300\" height=\"4000\" fill=\"#36c\"/></svg>";
        var uri = "data:image/svg+xml;charset=utf-8," + Uri.EscapeDataString(svg);
        var body = "<p>ДО_КАРТИНКИ</p><p><img src=\"" + uri + "\" alt=\"высокая\"></p><p>ПОСЛЕ_КАРТИНКИ</p>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "тело с высокой картинкой разложено");

        var geom = await pane.EvaluateAsync(
            "(function(){var img=document.querySelector('#pages img');if(!img)return 'нет';" +
            "var r=img.getBoundingClientRect(),c=img.closest('.content').getBoundingClientRect();" +
            "return [r.width,r.height,c.height,img.naturalWidth,img.naturalHeight].join('|');})()");
        var parts = (geom ?? string.Empty).Split('|');
        Assert.Equal(5, parts.Length);
        static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var drawnWidth = D(parts[0]);
        var drawnHeight = D(parts[1]);
        var contentHeight = D(parts[2]);
        Assert.True(drawnHeight > 100 && drawnHeight <= contentHeight + 1, "высокая картинка ужата до полезной высоты: " + geom);
        Assert.True(drawnWidth > 0 && Math.Abs(drawnWidth / drawnHeight - D(parts[3]) / D(parts[4])) < 0.02, "пропорции картинки сохранены: " + geom);
        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').textContent.indexOf('ДО_КАРТИНКИ') < document.getElementById('pages').textContent.indexOf('ПОСЛЕ_КАРТИНКИ'))"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ПОСЛЕ_КАРТИНКИ').length - 1"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "ужатая картинка не считается переполнением: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_OversizedImage_IsScaledToContentBox");
    }

    /// <summary>Неделимый блок выше листа — последняя мера: лист увеличивается, содержимое не
    /// обрезается, ditaLayoutReport().overflow содержит запись об enlarged, строка состояния предупреждает.</summary>
    [AvaloniaFact]
    public async Task LivePages_UnbreakableBlock_EnlargesSheet_AndReports()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var baseHeight = double.Parse(await pane.EvaluateAsync("document.querySelector('.sheet').offsetHeight") ?? "0", CultureInfo.InvariantCulture);
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(
            "<p>ДО_ВЫСОКОГО</p><div class=\"oversize\" style=\"height:400mm\"></div><p>ПОСЛЕ_ВЫСОКОГО</p>"));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "документ разложен");
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        Assert.True(overflow.GetArrayLength() >= 1 && overflow[0].GetProperty("kind").GetString() == "enlarged",
            "диагностика сообщает об увеличении листа: " + report);
        Assert.Equal("DIV", overflow[0].GetProperty("tag").GetString());
        var height = double.Parse(await pane.EvaluateAsync("document.querySelector('#pages .oversize').closest('.sheet').offsetHeight") ?? "0", CultureInfo.InvariantCulture);
        // 400 мм — это ~1512 px при 96 dpi; полезная область A5 ~643 px, поэтому рост листа ~869 px.
        Assert.True(height > baseHeight + 800, $"лист вырос под блок 400 мм ({baseHeight} → {height})");
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ПОСЛЕ_ВЫСОКОГО').length - 1"));
        await AssertNoClippingAsync(pane);
        Assert.True(await WaitStatusAsync(pane, s => s.Contains('1')), "строка состояния сообщает об увеличении листа: " + pane.StatusText);
        Assert.Equal(Loc.T("Preview_LivePagesEnlargedSheet", 1), pane.StatusText);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_UnbreakableBlock_EnlargesSheet_AndReports");
    }

    private static async Task<bool> WaitStatusAsync(PreviewPane pane, Func<string, bool> done, int tries = 60)
    {
        for (var i = 0; i < tries; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            if (done(pane.StatusText))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Правка хвоста после увеличенного первого листа: предупреждение и строка состояния
    /// не исчезают, пока увеличенный лист остаётся в сохранённом префиксе.</summary>
    [AvaloniaFact]
    public async Task LivePages_IncrementalTailEdit_KeepsEnlargedSheetWarning()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        static string Words() => string.Concat(Enumerable.Repeat("слово ", 30));
        var first = "<div class=\"oversize\" style=\"height:400mm\"></div>" +
                    "<p>ХВОСТ_СТАРЫЙ " + Words() + "</p>" +
                    "<p>КОНЕЦ_ДОКУМЕНТА</p>";
        var changed = first.Replace("ХВОСТ_СТАРЫЙ", "ХВОСТ_НОВЫЙ");
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(first));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "исходное тело разложено");
        Assert.True(await WaitAsync(pane, "ditaLayoutReport().overflow.length",
            v => int.TryParse(v, out var count) && count > 0), "увеличенный первый лист записан в диагностику");
        Assert.True(await WaitStatusAsync(pane, s => s.Length > 0), "строка состояния предупреждает об увеличенном листе: " + pane.StatusText);
        Assert.Equal("true", await pane.EvaluateAsync("String(document.querySelectorAll('#pages .sheet')[0].offsetHeight > 900)"));

        var beforeEdit = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(changed));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > beforeEdit;
        }), "правка хвоста разложена");
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ХВОСТ_НОВЫЙ').length - 1"));

        // Тик таймера страниц переносит overflow в строку состояния. Даём ему пройти уже после раскладки:
        // старая строка состояния не должна маскировать потерю предупреждения на инкрементальном пути.
        await Task.Delay(700);
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(40);
        }
        Dispatcher.UIThread.RunJobs();

        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() > 0,
            "увеличенный лист в сохранённом префиксе не теряет предупреждение: " + report);
        Assert.Equal("enlarged", report.GetProperty("overflow")[0].GetProperty("kind").GetString());
        Assert.True(pane.StatusText.Length > 0, "строка состояния всё ещё предупреждает об увеличенном листе: " + pane.StatusText);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_IncrementalTailEdit_KeepsEnlargedSheetWarning");
    }

    /// <summary>Длинный текстовый блок с большой картинкой: ужатие по фактическому переливу не должно
    /// принимать нулевой/исчезающе малый размер картинки; при невозможности ужать блок уходит в нарезку
    /// или последнюю меру с диагностикой и предупреждением, а не прячет изображение молча.</summary>
    [AvaloniaFact]
    public async Task LivePages_LongTextWithLargeImage_DoesNotHideImage()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"600\" height=\"4000\"><rect width=\"600\" height=\"4000\" fill=\"#36c\"/></svg>";
        var uri = "data:image/svg+xml;charset=utf-8," + Uri.EscapeDataString(svg);
        var longText = string.Concat(Enumerable.Repeat("длинный текст шага ", 250));
        var body = "<p class=\"step\">НАЧАЛО_ШАГА " + longText +
                   "<img src=\"" + uri + "\" alt=\"большой скриншот\"> КОНЕЦ_ШАГА</p><p>ПОСЛЕ_ШАГА</p>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "тело с длинным текстом и большой картинкой разложено");

        foreach (var token in new[] { "НАЧАЛО_ШАГА", "КОНЕЦ_ШАГА", "ПОСЛЕ_ШАГА" })
        {
            Assert.Equal("true", await pane.EvaluateAsync(
                "String(document.getElementById('pages').textContent.indexOf(" +
                Core.Publishing.PagedPreview.JsString(token) + ") >= 0)"));
        }
        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages img').length"));
        var geom = await pane.EvaluateAsync(
            "(function(){var img=document.querySelector('#pages img');if(!img)return 'нет';" +
            "var r=img.getBoundingClientRect();return [r.width,r.height,img.naturalWidth,img.naturalHeight].join('|');})()");
        var parts = (geom ?? string.Empty).Split('|');
        Assert.Equal(4, parts.Length);
        static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var drawnWidth = D(parts[0]);
        var drawnHeight = D(parts[1]);
        Assert.True(drawnWidth >= 24 && drawnHeight >= 24,
            "картинка не ужата до нуля/исчезающе малого размера: " + geom);
        Assert.True(Math.Abs(drawnWidth / drawnHeight - D(parts[2]) / D(parts[3])) < 0.03,
            "пропорции картинки сохранены: " + geom);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() > 0,
            "не поместившийся с текстом блок сообщает об увеличении листа: " + report);
        Assert.True(await WaitStatusAsync(pane, s => s.Length > 0),
            "строка состояния предупреждает об увеличении листа: " + pane.StatusText);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_LongTextWithLargeImage_DoesNotHideImage");
    }

    /// <summary>Длинное примечание с вложенным inline-label и длинным словом режется между листами;
    /// длинное слово в примечании и blockquote переносится внутри области текста, а не обрезается справа.</summary>
    [AvaloniaFact]
    public async Task LivePages_LongNoteWithLongWord_IsSplitAndWrapped()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var word = "ДЛИННОЕ_СЛОВО_В_ПРИМЕЧАНИИ_" + new string('Ж', 500) + "_КОНЕЦ_СЛОВА";
        var quoteWord = "ЦИТАТА_ДЛИННОЕ_СЛОВО_" + new string('Щ', 500) + "_КОНЕЦ_ЦИТАТЫ";
        var noteText = string.Concat(Enumerable.Repeat("длинный текст примечания ", 220));
        var body = "<p>ДО_ПРИМЕЧАНИЯ</p>" +
                   "<div class=\"note\"><span class=\"label\">Примечание:</span> " +
                   "<span class=\"long-url\">" + word + "</span> " + noteText + "КОНЕЦ_ПРИМЕЧАНИЯ</div>" +
                   "<p>ПОСЛЕ_ПРИМЕЧАНИЯ</p>" +
                   "<blockquote><span class=\"long-quote\">" + quoteWord + "</span></blockquote>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "тело с длинным примечанием разложено");

        foreach (var token in new[] { word, quoteWord, "Примечание:", "ДО_ПРИМЕЧАНИЯ", "КОНЕЦ_ПРИМЕЧАНИЯ", "ПОСЛЕ_ПРИМЕЧАНИЯ" })
        {
            Assert.Equal("true", await pane.EvaluateAsync(
                "String(document.getElementById('pages').textContent.indexOf(" +
                Core.Publishing.PagedPreview.JsString(token) + ") >= 0)"));
        }
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages .note').length") ?? "0") >= 2,
            "длинное примечание разрезано на несколько листов");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages .note.cont').length") ?? "0") >= 1,
            "у продолжения примечания есть класс cont");
        var horizontal = await pane.EvaluateAsync(
            "(function(){var all=document.querySelectorAll('#pages .note,#pages blockquote');" +
            "for(var i=0;i<all.length;i++){var e=all[i];if(e.scrollWidth>e.clientWidth+1)" +
            "return e.tagName+'.'+e.className+' '+e.scrollWidth+'/'+e.clientWidth;}return 'ok';})()");
        Assert.Equal("ok", horizontal);
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0,
            "длинное примечание не потребовало увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_LongNoteWithLongWord_IsSplitAndWrapped");
    }

    /// <summary>Таблица из 200 строк: ячейка rowspan=120 colspan=2 пересекает листы; продолжения
    /// занимают те же колонки, обычные ячейки не сдвигаются, границы колонок одинаковы на всех
    /// фрагментах, текст каждой строки встречается один раз, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_RowspanAndColspan_StayOnColumnsAcrossSheets()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sb = new System.Text.StringBuilder();
        sb.Append("<p>ДО_ТАБЛИЦЫ</p><table><tbody>");
        sb.Append("<tr><td rowspan=\"120\" colspan=\"2\">ДВОЙНОЙ_СПАН</td><td>КОЛ2_000</td><td>КОЛ3_000</td></tr>");
        for (var i = 1; i < 120; i++)
        {
            sb.Append($"<tr><td>КОЛ2_{i:000}</td><td>КОЛ3_{i:000}</td></tr>");
        }

        for (var i = 120; i < 200; i++)
        {
            sb.Append($"<tr><td>КОЛ0_{i:000}</td><td>КОЛ1_{i:000}</td><td>КОЛ2_{i:000}</td><td>КОЛ3_{i:000}</td></tr>");
        }

        sb.Append("</tbody></table><p>ПОСЛЕ_ТАБЛИЦЫ</p>");
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(sb.ToString()));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица разложена");
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 3), "таблица занимает несколько фрагментов");
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "return t.style.tableLayout==='fixed'&&t.querySelectorAll(':scope > colgroup > col').length===4;})"));
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages tbody tr:first-child [data-paged-cont=\"cell\"]').length") ?? "0") >= 2,
            "на каждом следующем фрагменте есть ячейка-продолжение span-ячейки");

        // Левая граница ячеек колонок 2 и 3 (относительно таблицы) одинакова на всех фрагментах и листах.
        var colsProbe =
            "(function(){var seen={};var bad=[];var tables=document.querySelectorAll('#pages table');" +
            "Array.prototype.forEach.call(tables,function(t){var base=t.getBoundingClientRect().left;" +
            "Array.prototype.forEach.call(t.querySelectorAll('td'),function(td){var m=/^(КОЛ2|КОЛ3)_/.exec(td.textContent.trim());if(!m)return;" +
            "var x=Math.round(td.getBoundingClientRect().left-base);var key=m[1];" +
            "if(!(key in seen))seen[key]=x;else if(Math.abs(seen[key]-x)>1.5)bad.push(key+':'+seen[key]+'/'+x);});});" +
            "return bad.length?bad.slice(0,5).join(','):'ok';})()";
        Assert.Equal("ok", await pane.EvaluateAsync(colsProbe));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ДВОЙНОЙ_СПАН').length - 1"));
        foreach (var marker in new[] { "КОЛ2_000", "КОЛ3_000", "КОЛ2_120", "КОЛ0_150", "КОЛ1_199", "КОЛ3_199" })
        {
            Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("true", await pane.EvaluateAsync("String(document.getElementById('pages').textContent.indexOf('ПОСЛЕ_ТАБЛИЦЫ') > document.getElementById('pages').textContent.indexOf('КОЛ3_199'))"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "таблица уложена без последней меры: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_RowspanAndColspan_StayOnColumnsAcrossSheets");
    }

    /// <summary>Без colwidth (автоширины) и с явным colgroup доли колонок одинаковы на всех
    /// фрагментах таблицы; доли явного colgroup сохраняются.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_AutoAndExplicitWidths_AreFixedOnFragments()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sb = new System.Text.StringBuilder();
        sb.Append("<table><tbody>");
        for (var i = 0; i < 140; i++)
        {
            sb.Append($"<tr><td>ШИРОКАЯ_КОЛОНКА_{i:000} " + string.Concat(Enumerable.Repeat("длинный текст ", 6)) + "</td><td>УЗКАЯ</td><td>СРЕДНЯЯ_КОЛОНКА</td></tr>");
        }

        sb.Append("</tbody></table>");

        async Task<string> ColumnWidthsAsync()
        {
            return (await pane.EvaluateAsync(
                "(function(){var out=[];Array.prototype.forEach.call(document.querySelectorAll('#pages table'),function(t){" +
                "var row=Array.prototype.find.call(t.querySelectorAll('tbody tr'),function(r){return r.children.length===3;});if(!row)return;" +
                "var w=t.getBoundingClientRect().width;out.push([0,1,2].map(function(i){return (row.children[i].getBoundingClientRect().width/w).toFixed(3);}).join('/'));});" +
                "return out.join(';');})()")) ?? string.Empty;
        }

        async Task WaitLayoutAsync(int was)
        {
            Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
            {
                if (value is null) { return false; }
                using var d = JsonDocument.Parse(value);
                return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > was;
            }), "раскладка завершена");
        }

        var was = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(sb.ToString()));
        await WaitLayoutAsync(was);
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "return t.style.tableLayout==='fixed'&&t.querySelectorAll(':scope > colgroup > col').length===3;})"));
        var autoAll = (await ColumnWidthsAsync()).Split(';', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(autoAll.Length >= 2, "автоширины: несколько фрагментов, ширины: " + string.Join(" | ", autoAll));
        var auto = autoAll.Distinct().ToArray();
        Assert.Single(auto);

        var explicitBody = "<table><colgroup><col style=\"width:60%\"/><col style=\"width:25%\"/><col style=\"width:15%\"/></colgroup><tbody>" +
                           string.Concat(Enumerable.Range(0, 140).Select(i => $"<tr><td>ШИРОКАЯ_КОЛОНКА_{i:000} длинный текст длинный текст</td><td>УЗКАЯ</td><td>СРЕДНЯЯ</td></tr>")) +
                           "</tbody></table>";
        was = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(explicitBody));
        await WaitLayoutAsync(was);
        var shares = (await ColumnWidthsAsync()).Split(';', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        Assert.Single(shares);
        var parts = shares[0].Split('/').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        Assert.True(Math.Abs(parts[0] - 0.60) < 0.04 && Math.Abs(parts[1] - 0.25) < 0.04 && Math.Abs(parts[2] - 0.15) < 0.04,
            "доли явного colgroup сохраняются на фрагментах: " + shares[0]);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_AutoAndExplicitWidths_AreFixedOnFragments");
    }

    /// <summary>Строка выше листа режется по содержимому ячеек: сегменты на нескольких листах,
    /// текст всех ячеек на месте ровно по одному разу, у ячеек есть продолжения `.cont`,
    /// без увеличения листа и геометрического обрезания.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TallRow_IsSplitByCellContent()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var tall = "ЯЧЕЙКА_БОЛЬШАЯ_НАЧАЛО " + string.Concat(Enumerable.Repeat("очень много текста в ячейке ", 500)) + " ЯЧЕЙКА_БОЛЬШАЯ_КОНЕЦ";
        var shortCell = "КОРОТКАЯ_ЯЧЕЙКА_НАЧАЛО " + string.Concat(Enumerable.Repeat("короткий текст ", 30)) + " КОРОТКАЯ_ЯЧЕЙКА_КОНЕЦ";
        var body = "<table><tbody><tr><td>ЯЧЕЙКА_ВЫСОКАЯ</td><td>" + tall + "</td><td>" + shortCell + "</td></tr>" +
                   "<tr><td>ПОСЛЕ_СТРОКИ_1</td><td>ПОСЛЕ_СТРОКИ_2</td><td>ПОСЛЕ_СТРОКИ_3</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица разложена");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 3), "высокая строка занимает несколько листов");
        // Длинный текст не тащим через document.title (канал EvaluateAsync обрезает его на ~4 тыс.
        // символов): проверяем наличие марок в самой странице коротким булевым ответом.
        foreach (var token in new[] { "ЯЧЕЙКА_БОЛЬШАЯ_КОНЕЦ", "КОРОТКАЯ_ЯЧЕЙКА_КОНЕЦ", "ПОСЛЕ_СТРОКИ_3" })
        {
            Assert.Equal("true", await pane.EvaluateAsync(
                "String(document.getElementById('pages').textContent.replace(/\\s+/g,'').indexOf(" +
                Core.Publishing.PagedPreview.JsString(token) + ") >= 0)"));
        }

        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').textContent.split('ЯЧЕЙКА_ВЫСОКАЯ').length-1===1)"));
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages td.cont, #pages td .cont').length") ?? "0") >= 2,
            "у продолжений ячеек есть пометка cont");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0") >= 3, "таблица повторяет оболочку на листах");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "высокая строка не потребовала увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TallRow_IsSplitByCellContent");
    }

    /// <summary>Высокая ячейка с вложенной таблицей: вложенная таблица режется своим движком
    /// (строки не теряются, оболочка повторяется), внешняя строка продолжается на следующем
    /// сегменте, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedTable_IsFragmentedRecursively()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = new System.Text.StringBuilder("<table><tbody>");
        for (var i = 0; i < 90; i++)
        {
            inner.Append($"<tr><td>ВНУТРЕННЯЯ_СТРОКА_{i:000}</td><td>значение {i}</td></tr>");
        }

        inner.Append("</tbody></table>");
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ_ЯЧЕЙКА_НАЧАЛО</td><td>" + inner + "<p>ПОСЛЕ_ВНУТРЕННЕЙ</p></td></tr>" +
                   "<tr><td>ВНЕШНЯЯ_СТРОКА_2</td><td>КОНЕЦ_ВНЕШНЕЙ</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "вложенная таблица разложена");
        var text = (await pane.EvaluateAsync("document.getElementById('pages').textContent")) ?? string.Empty;
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_СТРОКА_000", "ВНУТРЕННЯЯ_СТРОКА_045", "ВНУТРЕННЯЯ_СТРОКА_089", "ПОСЛЕ_ВНУТРЕННЕЙ", "КОНЕЦ_ВНЕШНЕЙ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0") >= 2,
            "фрагменты вложенной таблицы внутри внешних фрагментов");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "вложенная таблица уложена без увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedTable_IsFragmentedRecursively");
    }

    /// <summary>Собственная строка вложенной таблицы выше листа: она делится по содержимому
    /// ячеек так же, как верхнеуровневая; строки до/после и концы длинного текста на месте
    /// ровно по одному разу, оболочка вложенной таблицы повторяется, лист не увеличивается.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedTallRow_IsFragmentedByContent()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var tallInner = "ВНУТРЕННЯЯ_ВЫСОКАЯ_НАЧАЛО " + string.Concat(Enumerable.Repeat("очень много текста в ячейке ", 400)) + " ВНУТРЕННЯЯ_ВЫСОКАЯ_КОНЕЦ";
        var innerSibling = "ВНУТРЕННЯЯ_СОСЕДНЯЯ_НАЧАЛО " + string.Concat(Enumerable.Repeat("короткий текст ", 150)) + " ВНУТРЕННЯЯ_СОСЕДНЯЯ_КОНЕЦ";
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ_ЯЧЕЙКА_НАЧАЛО</td><td><table><tbody>" +
                   "<tr><td>ВНУТРЕННЯЯ_ДО_ВЫСОКОЙ</td><td>значение до</td></tr>" +
                   "<tr><td>" + tallInner + "</td><td>" + innerSibling + "</td></tr>" +
                   "<tr><td>ВНУТРЕННЯЯ_ПОСЛЕ_СТРОКИ</td><td>значение после</td></tr>" +
                   "</tbody></table><p>ПОСЛЕ_ВНУТРЕННЕЙ_ТАБЛИЦЫ</p></td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "вложенная таблица с высокой строкой разложена");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 4),
            "высокая строка вложенной таблицы занимает несколько листов");
        foreach (var marker in new[]
                 {
                     "ВНУТРЕННЯЯ_ДО_ВЫСОКОЙ", "ВНУТРЕННЯЯ_ВЫСОКАЯ_НАЧАЛО", "ВНУТРЕННЯЯ_ВЫСОКАЯ_КОНЕЦ",
                     "ВНУТРЕННЯЯ_СОСЕДНЯЯ_КОНЕЦ", "ВНУТРЕННЯЯ_ПОСЛЕ_СТРОКИ", "ПОСЛЕ_ВНУТРЕННЕЙ_ТАБЛИЦЫ"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0") >= 3,
            "вложенная таблица повторяет оболочку на листах");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table td.cont').length") ?? "0") >= 2,
            "у продолжений ячеек вложенной высокой строки есть пометка cont");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0,
            "высокая строка вложенной таблицы не увеличивает лист: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedTallRow_IsFragmentedByContent");
    }

    /// <summary>Высокая строка с двумя высокими колонками, собственным rowspan и rowspan'ом
    /// сверху: все маркеры ровно по одному разу, границы колонок совпадают на всех фрагментах,
    /// продолжения rowspan на местах, увеличения листа и обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TallRow_WithRowspans_KeepsColumns()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var tall1 = "ТАЛЛ_КОЛ1_НАЧАЛО " + string.Concat(Enumerable.Repeat("высокая строка рядом со спаном ", 300)) + " ТАЛЛ_КОЛ1_КОНЕЦ";
        var tall3 = "ТАЛЛ_КОЛ3_НАЧАЛО " + string.Concat(Enumerable.Repeat("вторая высокая колонка строки ", 300)) + " ТАЛЛ_КОЛ3_КОНЕЦ";
        var body = "<table><tbody><tr><td rowspan=\"4\">СПАН_СВЕРХУ_НАЧАЛО</td><td>СТРОКА_0_КОЛ1</td><td>СТРОКА_0_КОЛ2</td><td>СТРОКА_0_КОЛ3</td></tr>" +
                   "<tr><td>" + tall1 + "</td><td rowspan=\"3\">СВОЙ_СПАН_СТРОКИ_НАЧАЛО</td><td>" + tall3 + "</td></tr>" +
                   "<tr><td>ПОСЛЕ_1_КОЛ1</td><td>ПОСЛЕ_1_КОЛ3</td></tr>" +
                   "<tr><td>ПОСЛЕ_2_КОЛ1</td><td>ПОСЛЕ_2_КОЛ3</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица с высокой строкой и rowspan разложена");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 3),
            "высокая строка с двумя высокими колонками занимает несколько листов");
        foreach (var marker in new[]
                 {
                     "СПАН_СВЕРХУ_НАЧАЛО", "СВОЙ_СПАН_СТРОКИ_НАЧАЛО", "ТАЛЛ_КОЛ1_НАЧАЛО", "ТАЛЛ_КОЛ1_КОНЕЦ",
                     "ТАЛЛ_КОЛ3_НАЧАЛО", "ТАЛЛ_КОЛ3_КОНЕЦ", "СТРОКА_0_КОЛ1", "СТРОКА_0_КОЛ2", "СТРОКА_0_КОЛ3",
                     "ПОСЛЕ_1_КОЛ1", "ПОСЛЕ_1_КОЛ3", "ПОСЛЕ_2_КОЛ1", "ПОСЛЕ_2_КОЛ3"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0") >= 3,
            "таблица повторяет оболочку на листах");
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "return t.style.tableLayout==='fixed'&&t.querySelectorAll(':scope > colgroup > col').length===4;})"));
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages [data-paged-cont=\"cell\"]').length") ?? "0") >= 2,
            "на следующих фрагментах есть продолжения rowspan сверху");
        var cols = await pane.EvaluateAsync(
            "(function(){var seen={};var bad=[];var tables=document.querySelectorAll('#pages table');" +
            "Array.prototype.forEach.call(tables,function(t){var base=t.getBoundingClientRect().left;" +
            "Array.prototype.forEach.call(t.querySelectorAll('td'),function(td){var txt=td.textContent.replace(/\\s+/g,'');" +
            "var m=/^(?:ТАЛЛ_КОЛ1_|ПОСЛЕ_1_КОЛ1|ПОСЛЕ_2_КОЛ1|СТРОКА_0_КОЛ1)/.test(txt)?'c1':/^(?:ТАЛЛ_КОЛ3_|ПОСЛЕ_1_КОЛ3|ПОСЛЕ_2_КОЛ3|СТРОКА_0_КОЛ3)/.test(txt)?'c3':/^(?:СВОЙ_СПАН|СТРОКА_0_КОЛ2)/.test(txt)?'c2':null;" +
            "if(!m)return;var x=Math.round(td.getBoundingClientRect().left-base);" +
            "if(!(m in seen))seen[m]=x;else if(Math.abs(seen[m]-x)>1.5)bad.push(m+':'+seen[m]+'/'+x);});});" +
            "return bad.length?bad.slice(0,5).join(','):'ok '+JSON.stringify(seen);})()");
        Assert.True(cols is not null && cols.StartsWith("ok ", StringComparison.Ordinal), "границы колонок не совпадают: " + cols);
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0,
            "высокая строка с rowspan не потребовала увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TallRow_WithRowspans_KeepsColumns");
    }

    /// <summary>Сноски в высокой ячейке и в короткой соседней ячейке той же высокой строки:
    /// ссылки и тексты сносок не теряются и не дублируются, на каждом листе число ссылок равно
    /// числу сносок, обрезания и увеличения листа нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TallRow_Footnotes_StayOnTheirSheets()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var tall = "ВЫСОКАЯ_СНОСКА_НАЧАЛО <a class=\"fn-ref\" href=\"#fn1\">[1]</a> " +
                   string.Concat(Enumerable.Repeat("очень много текста в ячейке ", 300)) + " ВЫСОКАЯ_СНОСКА_КОНЕЦ";
        var sibling = "СОСЕДНЯЯ_СНОСКА <a class=\"fn-ref\" href=\"#fn2\">[2]</a>";
        var body = "<table><tbody><tr><td>" + tall + "</td><td>" + sibling + "</td></tr></tbody></table>" +
                   "<div class=\"footnotes\"><ol><li id=\"fn1\">ТЕКСТ_СНОСКИ_1</li><li id=\"fn2\">ТЕКСТ_СНОСКИ_2</li></ol></div>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица со сносками в высокой строке разложена");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 3),
            "высокая строка со сносками занимает несколько листов");
        foreach (var marker in new[]
                 {
                     "ВЫСОКАЯ_СНОСКА_НАЧАЛО", "ВЫСОКАЯ_СНОСКА_КОНЕЦ", "СОСЕДНЯЯ_СНОСКА",
                     "ТЕКСТ_СНОСКИ_1", "ТЕКСТ_СНОСКИ_2"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        Assert.Equal("2", await pane.EvaluateAsync("document.querySelectorAll('#pages a.fn-ref').length"));
        Assert.Equal("2", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.True(await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages .sheet'),function(s){" +
            "return s.querySelectorAll('a.fn-ref').length===s.querySelectorAll('.fnarea li').length;})") == "true",
            "на каждом листе сноска стоит рядом со своей ссылкой");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages td.cont').length") ?? "0") >= 2,
            "у продолжений ячеек есть пометка cont");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0,
            "высокая строка со сносками не потребовала увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TallRow_Footnotes_StayOnTheirSheets");
    }

    /// <summary>Многострочная thead (3 строки, rowspan в шапке) повторяется ЦЕЛИКОМ на каждом
    /// фрагменте таблицы; строки тела не повторяются; повторы презентационные, у первого фрагмента
    /// шапка без пометки повтора; id остаются только у первого (настоящего) экземпляра шапки.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_MultiRowHeader_RepeatsInFull_OnEveryFragment()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sb = new System.Text.StringBuilder();
        sb.Append("<p>ВВОДНЫЙ_АБЗАЦ " + string.Concat(Enumerable.Repeat("слово ", 40)) + "</p><table><thead id=\"HDR5\">");
        sb.Append("<tr><th id=\"HDR5L\" rowspan=\"2\">ШАПКА_ЛЕВАЯ</th><th>ШАПКА_СТРОКА_1 " +
                  string.Concat(Enumerable.Repeat("длинный заголовок ", 8)) + "</th><th>ШАПКА_ТРЕТЬЯ_КОЛОНКА</th></tr>");
        sb.Append("<tr><th>ШАПКА_СТРОКА_2 " + string.Concat(Enumerable.Repeat("ещё заголовок ", 6)) + "</th><th>ШАПКА_ЧЕТВЁРТАЯ</th></tr>");
        sb.Append("<tr><th colspan=\"3\">ШАПКА_СТРОКА_3</th></tr></thead><tbody>");
        for (var i = 0; i < 120; i++)
        {
            sb.Append($"<tr><td>ТЕЛО_{i:000}_1</td><td>ТЕЛО_{i:000}_2</td><td>ТЕЛО_{i:000}_3</td></tr>");
        }

        sb.Append("</tbody></table>");
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(sb.ToString()));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица с многострочной шапкой разложена");
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 3), "таблица занимает несколько фрагментов");
        var fragments = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0", CultureInfo.InvariantCulture);
        foreach (var marker in new[] { "ШАПКА_ЛЕВАЯ", "ШАПКА_СТРОКА_1", "ШАПКА_СТРОКА_2", "ШАПКА_СТРОКА_3", "ШАПКА_ТРЕТЬЯ_КОЛОНКА", "ШАПКА_ЧЕТВЁРТАЯ" })
        {
            Assert.Equal(fragments.ToString(CultureInfo.InvariantCulture),
                await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ТЕЛО_000_1').length - 1"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ТЕЛО_119_3').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "var h=t.querySelector(':scope > thead');return !!h&&h.querySelectorAll(':scope > tr').length===3;})"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var ts=document.querySelectorAll('#pages table');for(var i=0;i<ts.length;i++){" +
            "var h=ts[i].querySelector(':scope > thead');var repeated=h.getAttribute('data-paged-repeat')==='head';" +
            "if(i===0&&repeated)return false;if(i>0&&(!repeated||h.getAttribute('aria-hidden')!=='true'))return false;}return true;})()"));
        // Настоящая шапка первого фрагмента сохраняет id (цели ссылок), у повторов id нет.
        Assert.Equal("2", await pane.EvaluateAsync("document.querySelectorAll('#pages thead[id],#pages thead [id]').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var ts=document.querySelectorAll('#pages table');var h0=ts[0].querySelector(':scope > thead');" +
            "if(h0.id!=='HDR5'||!h0.querySelector('#HDR5L'))return false;" +
            "for(var i=1;i<ts.length;i++){var h=ts[i].querySelector(':scope > thead');" +
            "if(h.getAttribute('id')||h.querySelector('[id]'))return false;}return true;})()"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "многострочная шапка уложена без последней меры: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_MultiRowHeader_RepeatsInFull_OnEveryFragment");
    }

    /// <summary>Первая строка tbody из th — НЕ шапка: она не повторяется и [data-paged-repeat] нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_ThInTbody_IsNotRepeatedAsHeader()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var body = "<table><tbody><tr><th>ПЕРВАЯ_СТРОКА_ТЕЛА</th><th>ВТОРОЙ_ЗАГОЛОВОК</th></tr>" +
                   string.Concat(Enumerable.Range(0, 100).Select(i => $"<tr><td>ТЕЛО_{i:000}</td><td>значение {i}</td></tr>")) +
                   "</tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 2), "таблица без thead разложена на несколько фрагментов");
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ПЕРВАЯ_СТРОКА_ТЕЛА').length - 1"));
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages [data-paged-repeat]').length"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_ThInTbody_IsNotRepeatedAsHeader");
    }

    /// <summary>Высокая многострочная шапка (≈70 мм) не режется и не остаётся одна внизу листа:
    /// если в остатке шапка + первая строка тела не помещаются — таблица переносится на новый
    /// лист; на каждом фрагменте полная шапка и есть хотя бы одна строка тела.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TallHeader_IsMovedWholeAndRepeated()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var filler = string.Concat(Enumerable.Repeat(
            "<p>заполнитель страницы слово слово слово слово слово слово слово слово слово слово слово слово</p>", 14));
        var header = "<thead><tr>" +
                     "<th style=\"height:38mm\">ВЫСОКАЯ_ШАПКА_1 " + string.Concat(Enumerable.Repeat("заголовок ", 10)) + "</th>" +
                     "<th style=\"height:38mm\">ВЫСОКАЯ_ШАПКА_2</th></tr>" +
                     "<tr><th colspan=\"2\" style=\"height:38mm\">ВЫСОКАЯ_ШАПКА_3 " + string.Concat(Enumerable.Repeat("подзаголовок ", 10)) + "</th></tr></thead>";
        var rows = string.Concat(Enumerable.Range(0, 80).Select(i => $"<tr><td>ТЕЛО_{i:000}_A</td><td>ТЕЛО_{i:000}_B</td></tr>"));
        Assert.True(pane.UpdateLiveWith(filler + "<table>" + header + "<tbody>" + rows + "</tbody></table>"));
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 3), "таблица с высокой шапкой разложена на несколько фрагментов");
        var fragments = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0", CultureInfo.InvariantCulture);
        foreach (var marker in new[] { "ВЫСОКАЯ_ШАПКА_1", "ВЫСОКАЯ_ШАПКА_2", "ВЫСОКАЯ_ШАПКА_3" })
        {
            Assert.Equal(fragments.ToString(CultureInfo.InvariantCulture),
                await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "var h=t.querySelector(':scope > thead'),b=t.querySelector(':scope > tbody');" +
            "return !!h&&h.querySelectorAll(':scope > tr').length===2&&!!b&&b.rows.length>=1;})"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "высокая, но помещающаяся шапка не требует увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TallHeader_IsMovedWholeAndRepeated");
    }

    /// <summary>Шапка выше листа: не обрезается — её строки делятся по общим правилам (Task 4),
    /// весь текст шапки и тела на месте, о фрагментации шапки сообщает overflow kind=header-split,
    /// геометрического обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var headerText = "ОГРОМНАЯ_ШАПКА_НАЧАЛО " + string.Concat(Enumerable.Repeat("слово шапки ", 900)) + "ОГРОМНАЯ_ШАПКА_КОНЕЦ";
        var body = "<table><thead><tr><th>" + headerText + "</th><th>ВТОРАЯ_ЯЧЕЙКА_ШАПКИ</th></tr></thead><tbody>" +
                   string.Concat(Enumerable.Range(0, 20).Select(i => $"<tr><td>ТЕЛО_{i:000}_A</td><td>ТЕЛО_{i:000}_B</td></tr>")) +
                   "</tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "таблица с шапкой выше листа разложена");
        // EvaluateAsync передаёт ответ через document.title и обрезает длинный текст (~4 тыс. символов):
        // проверяем маркеры короткими булевыми запросами в самой странице.
        foreach (var marker in new[] { "ОГРОМНАЯ_ШАПКА_КОНЕЦ", "ВТОРАЯ_ЯЧЕЙКА_ШАПКИ", "ТЕЛО_019_B" })
        {
            Assert.Equal("true", await pane.EvaluateAsync(
                "String(document.getElementById('pages').textContent.indexOf(" +
                Core.Publishing.PagedPreview.JsString(marker) + ") >= 0)"));
        }

        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0") >= 2, "таблица разбита на фрагменты");
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВТОРАЯ_ЯЧЕЙКА_ШАПКИ').length - 1"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        var headerSplit = 0;
        for (var i = 0; i < overflow.GetArrayLength(); i++)
        {
            if (overflow[i].GetProperty("kind").GetString() == "header-split") { headerSplit++; }
        }

        Assert.True(headerSplit >= 1, "шапка выше листа отмечена как header-split: " + report);
        var enlarged = 0;
        for (var i = 0; i < overflow.GetArrayLength(); i++)
        {
            if (overflow[i].GetProperty("kind").GetString() == "enlarged") { enlarged++; }
        }

        Assert.Equal(0, enlarged); // fixture: шапка выше листа делится без увеличения листа

        // Чистый header-split не показывает в строке состояния предупреждение «лист увеличен»:
        // даём таймеру страниц пройти уже после раскладки.
        await Task.Delay(700);
        for (var i = 0; i < 6; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(40);
        }

        Assert.Equal(string.Empty, pane.StatusText);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules");
    }

    /// <summary>Вложенная таблица с явной thead, разорванная на несколько сегментов внешней
    /// высокой строки: её шапка повторяется целиком на каждом вложенном фрагменте, первый
    /// экземпляр настоящий (с id), повторы презентационные без id; текст шапки — по разу на
    /// фрагмент, обрезания и увеличения листа нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_RepeatsOnEveryNestedFragment()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = new System.Text.StringBuilder("<table><thead><tr><th id=\"INHDR\">ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>");
        for (var i = 0; i < 90; i++)
        {
            inner.Append($"<tr><td>ВНУТРЕННЯЯ_СТРОКА_{i:000}</td><td>значение {i}</td></tr>");
        }

        inner.Append("</tbody></table>");
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ_ЯЧЕЙКА_НАЧАЛО</td><td>" + inner + "<p>ПОСЛЕ_ВНУТРЕННЕЙ</p></td></tr>" +
                   "<tr><td>ВНЕШНЯЯ_СТРОКА_2</td><td>КОНЕЦ_ВНЕШНЕЙ</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "вложенная таблица с шапкой разложена");
        await Task.Delay(300);
        Dispatcher.UIThread.RunJobs();
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица занимает несколько фрагментов: " + nested);
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table table'),function(t){" +
            "var h=t.querySelector(':scope > thead');return !!h&&h.querySelectorAll(':scope > tr').length===1;})"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var ts=document.querySelectorAll('#pages table table');for(var i=0;i<ts.length;i++){" +
            "var h=ts[i].querySelector(':scope > thead');var repeated=h.getAttribute('data-paged-repeat')==='head';" +
            "if(i===0&&(repeated||!h.querySelector('#INHDR')))return false;" +
            "if(i>0&&(!repeated||h.getAttribute('aria-hidden')!=='true'||h.getAttribute('id')||h.querySelector('[id]')))return false;}" +
            "return true;})()"));
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_СТРОКА_000", "ВНУТРЕННЯЯ_СТРОКА_089", "ПОСЛЕ_ВНУТРЕННЕЙ", "КОНЕЦ_ВНЕШНЕЙ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0,
            "вложенная таблица с шапкой уложена без последней меры: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_RepeatsOnEveryNestedFragment");
    }

    /// <summary>Вложенная шапка выше листа: нельзя повторить её целиком — она сразу делится по
    /// общим правилам (Task 4), повтор отключён, в диагностике header-split; при этом не остаётся
    /// пустого сегмента/листа внешней строки: каждый лист содержит вложенный фрагмент, число
    /// листов равно числу вложенных фрагментов; весь текст шапки и тела на месте ровно по разу,
    /// обрезания и увеличения листа нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeaderTallerThanSheet_IsFragmentedWithoutWastedPage()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var headerText = "ВНУТРЕННЯЯ_ОГРОМНАЯ_ШАПКА_НАЧАЛО " + string.Concat(Enumerable.Repeat("слово шапки ", 900)) + "ВНУТРЕННЯЯ_ОГРОМНАЯ_ШАПКА_КОНЕЦ";
        var inner = "<table><thead><tr><th>" + headerText + "</th><th>ВНУТРЕННЯЯ_ВТОРАЯ_ШАПКИ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 20).Select(i => $"<tr><td>ВНУТР_{i:000}_A</td><td>ВНУТР_{i:000}_B</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner + "</td></tr></tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "вложенная таблица с шапкой выше листа разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.Equal(pages, nested);
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages .sheet'),function(s){return s.querySelectorAll('table table').length>=1;})"));
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_ОГРОМНАЯ_ШАПКА_КОНЕЦ", "ВНУТР_019_B" })
        {
            Assert.Equal("true", await pane.EvaluateAsync(
                "String(document.getElementById('pages').textContent.indexOf(" +
                Core.Publishing.PagedPreview.JsString(marker) + ") >= 0)"));
        }

        foreach (var marker in new[] { "ВНУТРЕННЯЯ_ВТОРАЯ_ШАПКИ", "ВНУТР_000_A", "ВНУТР_019_B" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        var headerSplit = 0;
        var enlarged = 0;
        for (var i = 0; i < overflow.GetArrayLength(); i++)
        {
            var kind = overflow[i].GetProperty("kind").GetString();
            if (kind == "header-split") { headerSplit++; }
            if (kind == "enlarged") { enlarged++; }
        }

        Assert.True(headerSplit >= 1, "вложенная шапка выше листа отмечена как header-split: " + report);
        Assert.Equal(0, enlarged);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeaderTallerThanSheet_IsFragmentedWithoutWastedPage");
    }

    /// <summary>Вложенная шапка помещается на пустом листе, но внешняя таблица повторяет свою
    /// высокую шапку на каждом фрагменте и места для неё не остаётся: вложенная шапка сразу
    /// делится с header-split (без пустого сегмента внешней строки — листов столько же, сколько
    /// вложенных фрагментов), внешняя шапка повторяется целой на каждом листе.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_OuterThead_IsSplitWithoutWastedPage()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:400px\">ВНУТРЕННЯЯ_ШАПКА</th><th>ВТОРАЯ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 40).Select(i => $"<tr><td>СТР_{i:000}_A</td><td>СТР_{i:000}_B</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><thead><tr><th style=\"height:200px\">ВНЕШНЯЯ_ШАПКА</th></tr></thead><tbody><tr><td>ВНЕШНЯЯ</td><td>" +
                   inner + "</td></tr></tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "таблица с внешней и вложенной шапками разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.Equal(pages, nested);
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages table table thead').length"));
        Assert.Equal(pages.ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal(pages.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНЕШНЯЯ_ШАПКА').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages thead'),function(h){" +
            "return h.querySelectorAll(':scope > tr').length===1;})"));
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_ШАПКА", "ВТОРАЯ", "СТР_000_A", "СТР_039_B" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        var headerSplit = 0;
        for (var i = 0; i < overflow.GetArrayLength(); i++)
        {
            if (overflow[i].GetProperty("kind").GetString() == "header-split") { headerSplit++; }
        }

        Assert.True(headerSplit >= 1, "вложенная шапка под высокой внешней шапкой отмечена как header-split: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_OuterThead_IsSplitWithoutWastedPage");
    }

    /// <summary>Вложенная таблица начинается на занятом остатке листа (над ней — текст в
    /// контейнере): шапка помещается на пустом листе, поэтому она переносится целиком на новый
    /// лист и повторяется на каждом вложенном фрагменте (первый — настоящий, с id; повторы —
    /// презентационные без id); все строки ровно по разу, текст над таблицей не потерян,
    /// обрезания и последней меры нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_InUsedRemainder_RepeatsWhole_RowsOnce()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var intro = "НАЧАЛО_ВВОДНОГО " + string.Concat(Enumerable.Repeat("вводный текст слово ", 85)) + "КОНЕЦ_ВВОДНОГО";
        var inner = "<table><thead id=\"URHDR\"><tr><th id=\"URHDRL\">ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<div>" + intro + "<table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner + "</td></tr></tbody></table></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "вложенная таблица на занятом остатке листа разложена");
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        // Первый лист занят вводным текстом и шапка вложенной таблицы в остаток не влезла —
        // вложенная таблица начинается на следующем листе целиком, а не разрезанной шапкой.
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelector('#pages .sheet').querySelectorAll('table table').length"));
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table table'),function(t){var h=t.querySelector(':scope > thead');" +
            "return !!h&&h.querySelectorAll(':scope > tr').length===1&&h.querySelectorAll(':scope > tr > th').length===2;})"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var ts=document.querySelectorAll('#pages table table');for(var i=0;i<ts.length;i++){" +
            "var h=ts[i].querySelector(':scope > thead');var repeated=h.getAttribute('data-paged-repeat')==='head';" +
            "if(i===0&&(repeated||h.id!=='URHDR'||!h.querySelector('#URHDRL')))return false;" +
            "if(i>0&&(!repeated||h.getAttribute('aria-hidden')!=='true'||h.getAttribute('id')||h.querySelector('[id]')))return false;}" +
            "return true;})()"));
        foreach (var marker in new[] { "ВНУТР_000", "ВНУТР_059", "НАЧАЛО_ВВОДНОГО", "КОНЕЦ_ВВОДНОГО" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("85", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('вводный текст слово').length - 1"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        foreach (var warning in report.GetProperty("overflow").EnumerateArray())
        {
            Assert.Equal("enlarged", warning.GetProperty("kind").GetString());
        }
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_InUsedRemainder_RepeatsWhole_RowsOnce");
    }

    /// <summary>Граница высоты вложенной шапки с учётом внешних отступов таблиц-предков
    /// (`table { margin: 1.2em 0 }`): шапка ≈590 px по высоте НЕ помещается на лист вместе с
    /// нижним отступом внешней таблицы (fits() = false), хотя сама по себе в clientHeight
    /// укладывается. Раскладка обязана завершиться за конечное число листов: шапка сразу делится
    /// (header-split, повтор отключён), без бесконечного «переноса на следующий сегмент»;
    /// строки и текст на месте ровно по разу, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_AncestorMarginsBoundary_IsBounded()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:590px\">ГРАНИЦА_590_ВЕРХ</th><th>ВТОРАЯ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 40).Select(i => $"<tr><td>ГР_{i:000}_A</td><td>ГР_{i:000}_B</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ_ГРАНИЦА</td><td>" + inner + "</td></tr></tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }, tries: 100), "раскладка у границы высоты вложенной шапки завершилась (без бесконечного цикла)");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(pages >= 2 && pages <= 10, "число листов ограничено: " + pages);
        Assert.Equal(pages, nested);
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages .sheet'),function(s){return s.querySelectorAll('table table').length>=1;})"));
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ГРАНИЦА_590_ВЕРХ').length - 1"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ГР_000_A').length - 1"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ГР_039_B').length - 1"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        var headerSplit = 0;
        for (var i = 0; i < overflow.GetArrayLength(); i++)
        {
            if (overflow[i].GetProperty("kind").GetString() == "header-split") { headerSplit++; }
        }

        Assert.True(headerSplit >= 1, "шапка у границы (не влезает с отступом внешней таблицы) отмечена как header-split: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_AncestorMarginsBoundary_IsBounded");
    }

    /// <summary>Высокий сосед в той же строке с распределёнными по тексту сносками занимает
    /// остаток каждого листа раньше, чем проверяется вложенная шапка. Шапка, помещающаяся на
    /// пустом листе, НЕ делится: она целиком переносится и повторяется на каждом вложенном
    /// фрагменте, пока конечный текст соседа не кончится; строки и текст соседа — по разу,
    /// листы не пустые, число листов ограничено, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_StarvingFootnotesSibling_StaysWholeAndRepeats()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sibling = new System.Text.StringBuilder("СОСЕД_НАЧАЛО ");
        for (var k = 1; k <= 20; k++)
        {
            sibling.Append("соседний текст слово слово слово слово слово <a class=\"fn-ref\" href=\"#fn" + k + "\">[" + k + "]</a> ");
        }

        sibling.Append("СОСЕД_КОНЕЦ");
        var notes = "<div class=\"footnotes\"><ol>" +
                    string.Concat(Enumerable.Range(1, 20).Select(k => $"<li id=\"fn{k}\">СНОСКА_{k}</li>")) + "</ol></div>";
        var inner = "<table><thead><tr><th style=\"height:450px\">ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td>" + sibling + "</td><td>" + inner + "</td></tr></tbody></table>" + notes;
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "таблица с высоким соседом-сносками и вложенной шапкой разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages <= 60, "число листов ограничено: " + pages);
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table table'),function(t){" +
            "var h=t.querySelector(':scope > thead');return !!h&&h.querySelectorAll(':scope > tr').length===1&&h.querySelectorAll(':scope > tr > th').length===2;})"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var ts=document.querySelectorAll('#pages table table');for(var i=0;i<ts.length;i++){" +
            "var h=ts[i].querySelector(':scope > thead');var repeated=h.getAttribute('data-paged-repeat')==='head';" +
            "if(i===0&&repeated)return false;if(i>0&&(!repeated||h.getAttribute('aria-hidden')!=='true'))return false;}return true;})()"));
        foreach (var marker in new[] { "ВНУТР_000", "ВНУТР_059", "СОСЕД_НАЧАЛО", "СОСЕД_КОНЕЦ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("20", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.Equal("20", await pane.EvaluateAsync("document.querySelectorAll('#pages a.fn-ref').length"));
        Assert.Equal("0", await pane.EvaluateAsync(
            "Array.prototype.filter.call(document.querySelectorAll('#pages .sheet'),function(s){var c=s.querySelector('.content');" +
            "return c.textContent.trim()===''&&c.querySelectorAll('img,table').length===0;}).length"));
        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.Equal(0, counts.GetProperty("split").GetInt32());
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_StarvingFootnotesSibling_StaysWholeAndRepeats");
    }

    /// <summary>Схлопывание внешних отступов: внешняя таблица в обёртке с margin:30px 0 (нижний
    /// отступ таблицы 1.2em схлопывается с отступом обёртки, а не складывается). Вложенная
    /// таблица начинается на занятом остатке листа (над ней — вводный текст); шапка 530 px ещё
    /// помещается на пустом листе — она остаётся целой и повторяется на каждом фрагменте;
    /// header-split нет, листы ограничены, строки по разу, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_CollapsingWrapperMargins_FittingHeaderStaysWhole()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var intro = string.Concat(Enumerable.Repeat("вводный текст слово ", 85));
        var inner = "<table><thead><tr><th style=\"height:530px\">ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<div>" + intro + "<div style=\"margin:30px 0\"><table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner +
                   "</td></tr></tbody></table></div></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "таблица в обёртке со схлопывающимися отступами разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages <= 80, "число листов ограничено: " + pages);
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table table'),function(t){" +
            "var h=t.querySelector(':scope > thead');return !!h&&h.querySelectorAll(':scope > tr').length===1;})"));
        // Первый лист занят вводным текстом — шапка туда не влезла и была перенесена целиком.
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelector('#pages .sheet').querySelectorAll('table table').length"));
        foreach (var marker in new[] { "ВНУТР_000", "ВНУТР_059" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.Equal(0, counts.GetProperty("split").GetInt32());
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_CollapsingWrapperMargins_FittingHeaderStaysWhole");
    }

    /// <summary>Тот же занятый остаток и контейнер со схлопывающимися отступами, но вложенная
    /// шапка 540 px уже не помещается на пустом листе: она сразу делится (header-split, повтора
    /// нет), листов столько же, сколько вложенных фрагментов; строки и шапка по разу, обрезания
    /// нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_CollapsingWrapperMargins_TooTallSplitsBounded()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var intro = string.Concat(Enumerable.Repeat("вводный текст слово ", 85));
        var inner = "<table><thead><tr><th style=\"height:540px\">ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<div>" + intro + "<div style=\"margin:30px 0\"><table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner +
                   "</td></tr></tbody></table></div></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "таблица с не помещающейся шапкой в обёртке разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages >= 2 && pages <= 10, "число листов ограничено: " + pages);
        Assert.True(pages >= nested && pages <= nested + 2,
            "листов с учётом вводного текста: " + pages + ", вложенных фрагментов: " + nested);
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        foreach (var marker in new[] { "ВНУТР_000", "ВНУТР_059" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.True(counts.GetProperty("split").GetInt32() >= 1, "шапка выше листа отмечена как header-split: " + counts);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_CollapsingWrapperMargins_TooTallSplitsBounded");
    }

    /// <summary>Перед таблицей — отдельный верхнеуровневый абзац (не текст в той же обёртке):
    /// таблица начинает новый лист, и правило margin-top:0 для первого блока листа действует в
    /// измерении так же, как на свежем листе. Вложенная шапка у границы (536 px в обёртке
    /// margin:30px 0) остаётся целой и повторяется; header-split нет, листы ограничены, строки
    /// по разу, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_TopLevelParagraphBefore_StaysWholeAtBoundary()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:536px\">ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<p>ВВОДНЫЙ_АБЗАЦ слово слово слово слово слово слово слово слово слово слово</p>" +
                   "<div style=\"margin:30px 0\"><table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner + "</td></tr></tbody></table></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "таблица после отдельного верхнеуровневого абзаца разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages <= 80, "число листов ограничено: " + pages);
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        Assert.Equal((nested - 1).ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.querySelectorAll('#pages thead[data-paged-repeat]').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table table'),function(t){" +
            "var h=t.querySelector(':scope > thead');return !!h&&h.querySelectorAll(':scope > tr').length===1;})"));
        foreach (var marker in new[] { "ВНУТР_000", "ВНУТР_059", "ВВОДНЫЙ_АБЗАЦ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.Equal(0, counts.GetProperty("split").GetInt32());
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_TopLevelParagraphBefore_StaysWholeAtBoundary");
    }

    /// <summary>Вложенная шапка со СВОЕЙ сноской: высота 570 px + сноска в thead не помещаются на
    /// пустом листе (хотя без сноски шапка ещё влезала). Измерение обязано учесть собственную
    /// сноску шапки — иначе бесконечный перенос. Шапка делится (header-split, повтора нет),
    /// листов столько же, сколько вложенных фрагментов, текст шапки/строк/сноски по разу,
    /// обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_FootnoteInHeader_TooTall_SplitsBounded()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:570px\"><a class=\"fn-ref\" href=\"#fnH\">[1]</a> ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner + "</td></tr></tbody></table>" +
                   "<div class=\"footnotes\"><ol><li id=\"fnH\">СНОСКА_ШАПКИ</li></ol></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "вложенная шапка со сноской разложена за конечное время");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages >= 2 && pages <= 10, "число листов ограничено: " + pages);
        Assert.Equal(pages, nested);
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_ШАПКА", "ВНУТР_000", "ВНУТР_059", "СНОСКА_ШАПКИ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.True(counts.GetProperty("split").GetInt32() >= 1, "шапка со сноской выше листа отмечена как header-split: " + counts);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_FootnoteInHeader_TooTall_SplitsBounded");
    }

    /// <summary>Вложенная шапка со своей сноской, но помещающаяся на лист (300 px): остаётся
    /// целой и повторяется на каждом фрагменте, собственных сносок одна (не дублируется на
    /// повторах), header-split нет, строки по разу, листы ограничены, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_FootnoteInHeader_Fitting_RepeatsWhole()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:300px\"><a class=\"fn-ref\" href=\"#fnH\">[1]</a> ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ</td><td>" + inner + "</td></tr></tbody></table>" +
                   "<div class=\"footnotes\"><ol><li id=\"fnH\">СНОСКА_ШАПКИ</li></ol></div>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "вложенная шапка со сноской (помещается) разложена");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages <= 20, "число листов ограничено: " + pages);
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        Assert.Equal(nested.ToString(CultureInfo.InvariantCulture),
            await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ВНУТРЕННЯЯ_ШАПКА').length - 1"));
        foreach (var marker in new[] { "ВНУТР_000", "ВНУТР_059", "СНОСКА_ШАПКИ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.Equal(0, counts.GetProperty("split").GetInt32());
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_FootnoteInHeader_Fitting_RepeatsWhole");
    }

    /// <summary>Сноска собственной шапки вложенной таблицы содержит вложенный список (fn допускает
    /// блочное содержимое). Замер на пустом листе обязан сохранять сноску целиком со всем
    /// поддеревом: отсоединять можно только верхние li списка .fnarea > ol. Шапка 420 px вместе с
    /// такой сноской на лист не помещается — сразу header-split (без бесконечного переноса):
    /// листов столько же, сколько вложенных фрагментов, строки, текст шапки и сноски (включая
    /// все вложенные пункты) по разу, .fnarea li = 13, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_FootnoteWithNestedList_TooTall_SplitsBounded()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:420px\"><a class=\"fn-ref\" href=\"#fnH\">[1]</a> ВНУТРЕННЯЯ_ШАПКА</th><th>ЗНАЧЕНИЕ</th></tr></thead><tbody>" +
                    string.Concat(Enumerable.Range(0, 60).Select(i => $"<tr><td>ВНУТР_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var footnotes = "<div class=\"footnotes\"><ol><li id=\"fnForeign\">ЧУЖАЯ_СНОСКА</li><li id=\"fnH\">СНОСКА_ШАПКИ_НАЧАЛО<ul>" +
                        string.Concat(Enumerable.Range(1, 12).Select(k => $"<li>ВЛОЖЕННЫЙ_ПУНКТ_{k:000} вложенный текст сноски слово слово слово</li>")) +
                        "</ul>СНОСКА_ШАПКИ_КОНЕЦ</li></ol></div>";
        var body = "<table><tbody><tr><td><a class=\"fn-ref\" href=\"#fnForeign\">[F]</a> ВНЕШНЯЯ</td><td>" + inner + "</td></tr></tbody></table>" + footnotes;
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "String(ditaLayoutReport().pending)+'|'+ditaLayoutReport().layouts", value =>
        {
            var parts = value?.Split('|');
            return parts is { Length: 2 } && parts[0] == "false" && int.TryParse(parts[1], out var layouts) && layouts >= 2;
        }, tries: 100), "вложенная шапка со сноской-вложенным-списком разложена за конечное время");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.True(pages >= 2 && pages <= 10, "число листов ограничено: " + pages);
        Assert.Equal(pages, nested);
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead').length"));
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_ШАПКА", "ВНУТР_000", "ВНУТР_059", "ЧУЖАЯ_СНОСКА", "СНОСКА_ШАПКИ_НАЧАЛО", "СНОСКА_ШАПКИ_КОНЕЦ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        for (var k = 1; k <= 12; k++)
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split('ВЛОЖЕННЫЙ_ПУНКТ_" + k.ToString("000", CultureInfo.InvariantCulture) + "').length - 1"));
        }

        Assert.Equal("14", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea li').length"));
        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages .fnarea').length"));
        var counts = JsonDocument.Parse((await pane.EvaluateAsync(
            "JSON.stringify({split:ditaLayoutReport().overflow.filter(function(o){return o.kind==='header-split';}).length})"))!).RootElement;
        Assert.True(counts.GetProperty("split").GetInt32() >= 1, "шапка со сноской-списком выше листа отмечена как header-split: " + counts);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_FootnoteWithNestedList_TooTall_SplitsBounded");
    }

    /// <summary>Длинная первая строка pre (минифицированный JSON без пробелов) с обычными строками
    /// после неё: переносы pre-wrap не должны превращать всю строку в неделимый блок. Строка
    /// режется и по границам слов/символов внутри строки; весь текст по разу, несколько листов,
    /// увеличения листа нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Pre_LongFirstLine_WithFollowingLines_IsFragmentedWithoutEnlarging()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var json = "{" + string.Join(",", Enumerable.Range(1, 160).Select(i =>
            $"\"ключ_{i:000}\":\"значение_{i:000}_{new string('Ж', 12)}\"")) + "}";
        var lines = string.Concat(Enumerable.Range(1, 35).Select(i => $"ОБЫЧНАЯ_СТРОКА_{i:000} значение {i}\n"));
        var body = "<pre>ДЛИННАЯ_ПЕРВАЯ_СТРОКА_НАЧАЛО" + json + "ДЛИННАЯ_ПЕРВАЯ_СТРОКА_КОНЕЦ\n" + lines +
                   "ПОСЛЕДНЯЯ_СТРОКА_КОНЕЦ</pre><p>КОНЕЦ_ДОКУМЕНТА</p>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "pre с длинной строкой разложен");
        var pages = int.Parse(await pane.EvaluateAsync("ditaPageCount()") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(pages >= 3, "длинная первая строка pre занимает несколько листов, листов: " + pages);
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages pre').length") ?? "0") >= 2,
            "pre разрезан на несколько листов");
        foreach (var marker in new[]
                 {
                     "ДЛИННАЯ_ПЕРВАЯ_СТРОКА_НАЧАЛО", "ДЛИННАЯ_ПЕРВАЯ_СТРОКА_КОНЕЦ",
                     "ОБЫЧНАЯ_СТРОКА_001", "ОБЫЧНАЯ_СТРОКА_020", "ОБЫЧНАЯ_СТРОКА_035",
                     "ПОСЛЕДНЯЯ_СТРОКА_КОНЕЦ", "КОНЕЦ_ДОКУМЕНТА"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").EnumerateArray().All(x => x.GetProperty("kind").GetString() != "enlarged"),
            "длинная строка pre не увеличивает лист: " + report);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Pre_LongFirstLine_WithFollowingLines_IsFragmentedWithoutEnlarging");
    }

    /// <summary>Смешанное содержимое ячейки: абзац до вложенной таблицы, сама таблица и абзац после
    /// неё идут в порядке документа; после окончания таблицы хвост продолжается на том же листе,
    /// а не отдельным сегментом.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedInCell_TextTableText_PreservesOrderAndSameSegmentTail()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><tbody>" +
                    string.Concat(Enumerable.Range(0, 45).Select(i => $"<tr><td>ВНУТРЕННЯЯ_СТРОКА_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td><p>ДО_ВЛОЖЕННОЙ_ТАБЛИЦЫ</p>" + inner +
                   "<p>ПОСЛЕ_ВЛОЖЕННОЙ_ТАБЛИЦЫ</p></td><td>СОСЕДНЯЯ_ЯЧЕЙКА</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "ячейка со смешанным содержимым разложена");

        var order = (await pane.EvaluateAsync(
            "(function(){var t=document.getElementById('pages').textContent;" +
            "return [t.indexOf('ДО_ВЛОЖЕННОЙ_ТАБЛИЦЫ'),t.indexOf('ВНУТРЕННЯЯ_СТРОКА_000'),t.indexOf('ВНУТРЕННЯЯ_СТРОКА_044')," +
            "t.indexOf('ПОСЛЕ_ВЛОЖЕННОЙ_ТАБЛИЦЫ')].join('|');})()") ?? string.Empty).Split('|').Select(int.Parse).ToArray();
        Assert.True(order[0] >= 0 && order[0] < order[1] && order[1] < order[2] && order[2] < order[3],
            "абзац до, строки вложенной таблицы и абзац после идут в порядке документа: " + string.Join("|", order));
        foreach (var marker in new[]
                 {
                     "ДО_ВЛОЖЕННОЙ_ТАБЛИЦЫ", "ВНУТРЕННЯЯ_СТРОКА_000", "ВНУТРЕННЯЯ_СТРОКА_044",
                     "ПОСЛЕ_ВЛОЖЕННОЙ_ТАБЛИЦЫ"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        var tailSameSheet = await pane.EvaluateAsync(
            "(function(){var p=Array.prototype.find.call(document.querySelectorAll('#pages p'),function(x){return x.textContent.indexOf('ПОСЛЕ_ВЛОЖЕННОЙ_ТАБЛИЦЫ')>=0;});" +
            "var cell=Array.prototype.find.call(document.querySelectorAll('#pages table table td'),function(x){return x.textContent.indexOf('ВНУТРЕННЯЯ_СТРОКА_044')>=0;});" +
            "if(!p||!cell)return 'нет';return p.closest('.sheet')===cell.closest('.sheet')?'да':'нет';})()");
        Assert.Equal("да", tailSameSheet);
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0") >= 2,
            "вложенная таблица занимает несколько фрагментов");
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").EnumerateArray().All(x => x.GetProperty("kind").GetString() != "enlarged"),
            "смешанная ячейка не увеличивает лист: " + report);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedInCell_TextTableText_PreservesOrderAndSameSegmentTail");
    }

    /// <summary>Вложенная таблица внутри обёртки (заметка/li/div) сохраняет предка на всех своих
    /// фрагментах, а содержимое обёртки до и после таблицы остаётся в порядке документа.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedInsideWrapper_KeepsWrapperAndOrder()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><tbody>" +
                    string.Concat(Enumerable.Range(0, 45).Select(i => $"<tr><td>ВНУТРЕННЯЯ_СТРОКА_{i:000}</td><td>значение {i}</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td><div class=\"nested-wrap\" style=\"border:2px solid rgb(10, 20, 30);padding:6px\">" +
                   "<p>ДО_В_ОБЁРТКЕ</p>" + inner + "<p>ПОСЛЕ_В_ОБЁРТКЕ</p></div></td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "обёрнутая вложенная таблица разложена");
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(nested >= 2, "вложенная таблица разбита на несколько фрагментов: " + nested);
        Assert.Equal("0", await pane.EvaluateAsync(
            "(function(){var bad=0;Array.prototype.forEach.call(document.querySelectorAll('#pages table table'),function(t){" +
            "if(!t.closest('.nested-wrap'))bad++;});return bad;})()"));
        var order = (await pane.EvaluateAsync(
            "(function(){var t=document.getElementById('pages').textContent;" +
            "return [t.indexOf('ДО_В_ОБЁРТКЕ'),t.indexOf('ВНУТРЕННЯЯ_СТРОКА_000'),t.indexOf('ВНУТРЕННЯЯ_СТРОКА_044')," +
            "t.indexOf('ПОСЛЕ_В_ОБЁРТКЕ')].join('|');})()") ?? string.Empty).Split('|').Select(int.Parse).ToArray();
        Assert.True(order[0] >= 0 && order[0] < order[1] && order[1] < order[2] && order[2] < order[3],
            "содержимое обёртки до и после таблицы сохраняет порядок: " + string.Join("|", order));
        foreach (var marker in new[]
                 {
                     "ДО_В_ОБЁРТКЕ", "ВНУТРЕННЯЯ_СТРОКА_000", "ВНУТРЕННЯЯ_СТРОКА_044", "ПОСЛЕ_В_ОБЁРТКЕ"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").EnumerateArray().All(x => x.GetProperty("kind").GetString() != "enlarged"),
            "обёрнутая вложенная таблица не увеличивает лист: " + report);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedInsideWrapper_KeepsWrapperAndOrder");
    }

    /// <summary>Две вложенные таблицы подряд в одной ячейке: обе измеряются, пока присоединены к
    /// листу, поэтому заданные доли колонок (70/30 и 25/75) сохраняются на всех фрагментах; текст
    /// идёт по порядку и по одному разу.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TwoNestedTables_KeepWidthsAndOrder()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var firstRows = string.Concat(Enumerable.Range(0, 30).Select(i =>
            $"<tr><td>ПЕРВАЯ_ТАБЛИЦА_{i:000}</td><td>значение {i}</td></tr>"));
        var secondRows = string.Concat(Enumerable.Range(0, 30).Select(i =>
            $"<tr><td>ВТОРАЯ_ТАБЛИЦА_{i:000}</td><td>значение {i}</td></tr>"));
        var first = "<table style=\"width:100%\"><colgroup><col style=\"width:70%\"><col style=\"width:30%\"></colgroup><tbody>" +
                    firstRows + "</tbody></table>";
        var second = "<table style=\"width:100%\"><colgroup><col style=\"width:25%\"><col style=\"width:75%\"></colgroup><tbody>" +
                     secondRows + "</tbody></table>";
        var body = "<table><tbody><tr><td><p>ДО_ДВУХ_ТАБЛИЦ</p>" + first +
                   "<p>МЕЖДУ_ТАБЛИЦАМИ</p>" + second + "<p>ПОСЛЕ_ДВУХ_ТАБЛИЦ</p></td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "две вложенные таблицы разложены");
        var ratios = (await pane.EvaluateAsync(
            "(function(){var out=[];Array.prototype.forEach.call(document.querySelectorAll('#pages table table'),function(t){" +
            "var kind=t.textContent.indexOf('ВТОРАЯ_ТАБЛИЦА')>=0?'2':'1';var tr=t.querySelector('tbody tr');if(!tr)return;" +
            "var w=tr.children[0].getBoundingClientRect().width+tr.children[1].getBoundingClientRect().width;" +
            "if(w>0)out.push(kind+':'+(tr.children[0].getBoundingClientRect().width/w).toFixed(3));});return out.join(',');})()")) ?? string.Empty;
        var parts = ratios.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(parts.Count(x => x.StartsWith("1:")) >= 2 && parts.Count(x => x.StartsWith("2:")) >= 2,
            "обе таблицы имеют несколько фрагментов: " + ratios);
        foreach (var part in parts)
        {
            var pieces = part.Split(':');
            var actual = double.Parse(pieces[1], CultureInfo.InvariantCulture);
            var expected = pieces[0] == "1" ? 0.70 : 0.25;
            Assert.True(Math.Abs(actual - expected) < 0.06, "доли колонок сохранены на фрагменте " + part + " (ожидалось " + expected + ")");
        }

        var order = (await pane.EvaluateAsync(
            "(function(){var t=document.getElementById('pages').textContent;return [t.indexOf('ДО_ДВУХ_ТАБЛИЦ')," +
            "t.indexOf('ПЕРВАЯ_ТАБЛИЦА_000'),t.indexOf('ПЕРВАЯ_ТАБЛИЦА_029'),t.indexOf('МЕЖДУ_ТАБЛИЦАМИ')," +
            "t.indexOf('ВТОРАЯ_ТАБЛИЦА_000'),t.indexOf('ВТОРАЯ_ТАБЛИЦА_029'),t.indexOf('ПОСЛЕ_ДВУХ_ТАБЛИЦ')].join('|');})()") ?? string.Empty)
            .Split('|').Select(int.Parse).ToArray();
        Assert.True(order[0] >= 0 && order.Zip(order.Skip(1), (a, b) => a < b).All(x => x),
            "две таблицы и текст вокруг них идут в порядке документа: " + string.Join("|", order));
        foreach (var marker in new[]
                 {
                     "ДО_ДВУХ_ТАБЛИЦ", "ПЕРВАЯ_ТАБЛИЦА_000", "ПЕРВАЯ_ТАБЛИЦА_029", "МЕЖДУ_ТАБЛИЦАМИ",
                     "ВТОРАЯ_ТАБЛИЦА_000", "ВТОРАЯ_ТАБЛИЦА_029", "ПОСЛЕ_ДВУХ_ТАБЛИЦ"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").EnumerateArray().All(x => x.GetProperty("kind").GetString() != "enlarged"),
            "две вложенные таблицы не увеличивают лист: " + report);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TwoNestedTables_KeepWidthsAndOrder");
    }

    /// <summary>Шапка вложенной таблицы влезает в остаток занятого листа сама, но не вместе с первой
    /// строкой тела. Первая логическая строка целиком помещается на пустом листе, поэтому таблица
    /// переносится туда с шапкой, а не режется/не увеличивает лист: на первом листе вложенной
    /// таблицы нет, на следующем — шапка и целая первая строка.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedHeader_FirstRowFitsFreshSheet_IsMovedWithHeader()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = "<table><thead><tr><th style=\"height:120px\">ВНУТРЕННЯЯ_ШАПКА_ВЫСОТА</th></tr></thead><tbody>" +
                    "<tr><td><div style=\"height:200px\">ПЕРВАЯ_СТРОКА_ЦЕЛИКОМ</div></td></tr>" +
                    string.Concat(Enumerable.Range(1, 4).Select(i => $"<tr><td>ВНУТРЕННЯЯ_СТРОКА_{i:000}</td></tr>")) +
                    "</tbody></table>";
        var body = "<table><tbody><tr><td><div style=\"height:270px\">ПРЕФИКС_ПЕРЕД_ВЛОЖЕННОЙ</div>" + inner +
                   "</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }, tries: 100), "вложенная шапка с первой строкой разложена");
        var firstSheet = (await pane.EvaluateAsync(
            "(function(){var s=document.querySelectorAll('#pages .sheet')[0];return s?s.querySelectorAll('table table').length:-1;})()") ?? "-1");
        Assert.Equal("0", firstSheet);
        var nested = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0", CultureInfo.InvariantCulture);
        Assert.Equal(1, nested);
        Assert.Equal("1", await pane.EvaluateAsync("document.querySelectorAll('#pages table table thead').length"));
        Assert.Equal("1", await pane.EvaluateAsync(
            "(function(){var t=document.querySelector('#pages table table');return t&&t.querySelector('thead')&&t.querySelector('tbody tr')?'1':'0';})()"));
        foreach (var marker in new[]
                 {
                     "ПРЕФИКС_ПЕРЕД_ВЛОЖЕННОЙ", "ВНУТРЕННЯЯ_ШАПКА_ВЫСОТА", "ПЕРВАЯ_СТРОКА_ЦЕЛИКОМ",
                     "ВНУТРЕННЯЯ_СТРОКА_001", "ВНУТРЕННЯЯ_СТРОКА_004"
                 })
        {
            Assert.Equal("1", await pane.EvaluateAsync(
                "document.getElementById('pages').textContent.split(" + Core.Publishing.PagedPreview.JsString(marker) + ").length - 1"));
        }

        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").EnumerateArray().All(x => x.GetProperty("kind").GetString() != "enlarged"),
            "перенос шапки с первой строкой не увеличивает лист: " + report);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedHeader_FirstRowFitsFreshSheet_IsMovedWithHeader");
    }

    private static string PagedPreview_Html(int paragraphs) =>
        string.Concat(Enumerable.Range(1, paragraphs).Select(i => $"<p>Абзац {i}. " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>"));

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DitaStudio.sln")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Не найден корень репозитория (DitaStudio.sln).");
    }
}
