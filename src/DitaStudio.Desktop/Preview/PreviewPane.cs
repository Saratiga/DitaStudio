using DitaStudio.Desktop.Localization;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Services;
using Xilium.CefGlue.Avalonia;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Preview;

/// <summary>Как показывать вкладку «Предпросмотр» — под какой из форматов публикации.</summary>
public enum PreviewFormat
{
    Html,
    Pdf,

    /// <summary>Приближённая имитация вида DOCX через CSS (<see cref="Assets.WordPreviewCss"/>) —
    /// не настоящий .docx: реальную пагинацию, сноски и разрывы страниц показывает только экспорт.</summary>
    DocxApprox,

    /// <summary>«Живой» постраничный вид: листы размера из «Параметров страницы», текст разбивается на листы
    /// прямо в браузере (<see cref="PagedPreview"/>) и пересчитывается при каждой правке. У карты — всё издание.</summary>
    Pages
}

/// <summary>
/// Вкладка «Предпросмотр» — как в WPF DocumentPane: HTML как есть, PDF — настоящая печать
/// встроенным Chromium (<see cref="CefPdfPrinter"/>, с колонтитулами проекта) во временный
/// файл, который показывает встроенный просмотрщик PDF того же Chromium, DOCX — тот же HTML
/// со скином Word. Без Chromium (не запустился, headless-тесты) — файл открывается внешним
/// приложением по кнопке.
/// </summary>
public sealed class PreviewPane : UserControl
{
    private readonly DitaProject _project;
    private readonly DitaDocument _document;
    private readonly Func<string?> _commitPendingEdits;
    private readonly IPdfPrinter _pdfPrinter;
    private readonly ComboBox _format;
    private readonly Button _external;
    private readonly TextBlock _status = new() { Name = "PreviewStatus", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 4, 4, 4), FontSize = 12 };
    private readonly ComboBox _headings;
    private readonly Button _prevPage;
    private readonly Button _nextPage;
    private readonly TextBox _pageBox;
    private readonly TextBlock _pageTotal;
    private readonly Button _zoomOut;
    private readonly Button _zoomIn;
    private readonly Button _zoomReset;
    private readonly Button _zoomFit;
    private readonly Border _host = new();
    private HostedCefBrowser? _browser;
    private int _requestId;
    private DispatcherTimer? _liveTimer;
    private DispatcherTimer? _pageTimer;
    private string? _pagedFile;

    // Живое обновление: уведомления копятся, сборка идёт по одной, новые правки во время сборки — повторный пересчёт.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private bool _notifyPending;
    private string _layoutWarning = string.Empty;
    private bool _refreshing;
    private bool _refreshAgain;

    // Масштаб: ручной коэффициент и режим «по ширине» (включается по умолчанию).
    private double _zoom = 1;
    private bool _fitZoom = true;
    private bool _hasHeadings;
    private bool _liveMode;
    private bool _pageQuerying;

    // Заголовок document.title — общий канал результата EvaluateAsync: ручные вызовы и таймер страниц
    // идут по очереди, а метка каждого вызова уникальна (старый заголовок не примут за новый ответ).
    private readonly SemaphoreSlim _evaluateGate = new(1, 1);
    private int _evaluateId;

    public PreviewPane(DitaProject project, DitaDocument document, Func<string?> commitPendingEdits, IPdfPrinter pdfPrinter)
    {
        _project = project;
        _document = document;
        _commitPendingEdits = commitPendingEdits;
        _pdfPrinter = pdfPrinter;
        _status.Bind(TextBlock.ForegroundProperty, _status.GetResourceObservable("TextMuted"));

        _format = new ComboBox
        {
            Name = "PreviewFormatBox",
            ItemsSource = new[] { "HTML", "PDF", Loc.T("Preview_DOCXApproximate"), Loc.T("Preview_PagesLive") },
            SelectedIndex = 0,
            Margin = new Thickness(6, 4, 4, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        _format.SelectionChanged += (_, _) =>
        {
            UpdateToolbar();
            _ = RefreshAsync();
        };

        var refresh = new Button { Name = "PreviewRefresh", Margin = new Thickness(4) }.Tr(ContentControl.ContentProperty, "Btn_Refresh");
        refresh.Click += (_, _) => _ = RefreshAsync();

        var external = _external = new Button { Name = "PreviewExternal", Margin = new Thickness(0, 4, 4, 4) }.Tr(ContentControl.ContentProperty, "Preview_OpenInExternalApplication");
        external.Click += async (_, _) =>
        {
            if (await RefreshAsync() is { } file)
            {
                OpenExternally(file);
            }
        };

        _headings = new ComboBox
        {
            Name = "PreviewHeadings",
            Margin = new Thickness(4),
            MinWidth = 120,
            VerticalAlignment = VerticalAlignment.Center
        };
        _headings.ItemTemplate = new FuncDataTemplate<PreviewHeading>((heading, _) =>
            new TextBlock { Text = heading?.Title ?? string.Empty, VerticalAlignment = VerticalAlignment.Center });
        _headings.SelectionChanged += (_, e) =>
        {
            if (e.AddedItems is { } added && added.Count > 0 && added[0] is PreviewHeading heading)
            {
                OnHeadingSelected(heading);
            }
        };

        _prevPage = new Button { Name = "PreviewPrevPage", Content = "◀", Margin = new Thickness(4, 4, 0, 4) };
        _prevPage.Click += (_, _) => RunScript("ditaGoToPage(ditaCurrentPage()-1)");

        _nextPage = new Button { Name = "PreviewNextPage", Content = "▶", Margin = new Thickness(0, 4, 4, 4) };
        _nextPage.Click += (_, _) => RunScript("ditaGoToPage(ditaCurrentPage()+1)");

        _pageBox = new TextBox { Name = "PreviewPageBox", Width = 44, VerticalAlignment = VerticalAlignment.Center };
        _pageBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && int.TryParse(_pageBox.Text, out var page))
            {
                RunScript("ditaGoToPage(" + page.ToString(CultureInfo.InvariantCulture) + ")");
            }
        };

        _pageTotal = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };

        _zoomOut = new Button { Name = "PreviewZoomOut", Content = "−", Margin = new Thickness(4, 4, 0, 4) };
        _zoomOut.Click += (_, _) => ZoomOut();

        _zoomIn = new Button { Name = "PreviewZoomIn", Content = "+", Margin = new Thickness(0, 4, 0, 4) };
        _zoomIn.Click += (_, _) => ZoomIn();

        _zoomReset = new Button { Name = "PreviewZoomReset", Margin = new Thickness(0, 4, 0, 4) };
        _zoomReset.Click += (_, _) => ZoomReset();

        _zoomFit = new Button { Name = "PreviewZoomFit", Content = "По ширине", Margin = new Thickness(0, 4, 4, 4) };
        _zoomFit.Click += (_, _) => ZoomFit();

        var bar = new WrapPanel
        {
            Children =
            {
                _format, _headings, _prevPage, _nextPage, _pageBox, _pageTotal,
                _zoomOut, _zoomIn, _zoomReset, _zoomFit, refresh, external, _status
            }
        };
        var barBorder = new Border { Child = bar, BorderThickness = new Thickness(0, 0, 0, 1) };
        barBorder.Bind(Border.BackgroundProperty, barBorder.GetResourceObservable("SurfaceAlt"));
        barBorder.Bind(Border.BorderBrushProperty, barBorder.GetResourceObservable("Line"));
        DockPanel.SetDock(barBorder, Dock.Top);

        Content = new DockPanel { Children = { barBorder, _host } };

        UpdateToolbar();
        UpdateZoomLabel();
    }

    /// <summary>Окно «рядом с текстом»: только «живые» страницы, без выбора формата и внешнего приложения.</summary>
    public void MakeLive()
    {
        _liveMode = true;
        Format = PreviewFormat.Pages;
        UpdateToolbar();
    }

    /// <summary>Что показывать в «живом» режиме (например, разобранный исходный код, ещё не перенесённый в модель); null — сам документ.</summary>
    public Func<DitaDocument?>? LiveDocument { get; set; }

    /// <summary>Записать несохранённый текст «Автора» в модель на время пересчёта (без закрытия правки); null — ничего.</summary>
    public Action? LiveCommit { get; set; }

    private bool IsMap => _document.Root.Name is "map" or "bookmap" && _document.FilePath is not null;

    public PreviewFormat Format
    {
        get => (PreviewFormat)Math.Max(0, _format.SelectedIndex);
        set => _format.SelectedIndex = (int)value;
    }

    /// <summary>Текст строки состояния (ошибки печати, «Печать в PDF…»).</summary>
    public string StatusText => _status.Text ?? string.Empty;

    /// <summary>Файл, показанный последним (для «Открыть внешним приложением» и тестов).</summary>
    public string? CurrentFile { get; private set; }

    /// <summary>
    /// Строит предпросмотр в выбранном формате и показывает его. Возвращает показанный файл.
    /// Номер запроса защищает от гонки: если формат сменили, пока PDF ещё печатался,
    /// устаревший результат не затирает более новый. Сборка идёт под общим замком — только одна за раз.
    /// </summary>
    public async Task<string?> RefreshAsync()
    {
        return await RefreshInternalAsync(refreshHeadings: true);
    }

    /// <summary>Общая сборка под замком; <paramref name="refreshHeadings"/> — пересчитывать ли заголовки
    /// навигации (да при ручном обновлении/смене формата, нет — при живом пересчёте, чтобы не строить дерево карты дважды).</summary>
    private async Task<string?> RefreshInternalAsync(bool refreshHeadings)
    {
        await _refreshGate.WaitAsync();
        try
        {
            try
            {
                return await BuildAndShowAsync(refreshHeadings);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _status.Text = Loc.T("Preview_CouldNotUpdateThePreview") + ex.Message;
                return null; // прежний предпросмотр остаётся (CurrentFile не трогаем)
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task<string?> BuildAndShowAsync(bool refreshHeadings)
    {
        var requestId = ++_requestId;
        var format = Format;
        _commitPendingEdits();
        if (refreshHeadings)
        {
            RefreshHeadings();
        }

        if (format == PreviewFormat.Pages)
        {
            _notifyPending = false;
            return await ShowPagesAsync();
        }

        _pagedFile = null;
        string html;
        try
        {
            var extraCss = format == PreviewFormat.DocxApprox ? Assets.WordPreviewCss : null;
            html = IsMap
                ? new HtmlPublisher(_project).RenderMapPreviewInMemory(_document.FilePath!, extraCss: extraCss)
                : new HtmlPublisher(_project).RenderPreview(_document, extraCss: extraCss);
        }
        catch (Exception ex)
        {
            html = Loc.T("Preview_HtmlBodyStyleFontFamilySans") +
                   System.Net.WebUtility.HtmlEncode(ex.Message) + "</pre></body></html>";
        }

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "DitaStudioPreview");
            Directory.CreateDirectory(dir);
            var baseName = PreviewFileBaseName(_document.FilePath);
            var htmlPath = Path.Combine(dir, baseName + ".html");

            // Масштаб (HTML/DOCX) и сохранение позиции прокрутки (HTML/DOCX/PDF-html) — перед </body>.
            html = InjectBodyScripts(html, includeZoom: format != PreviewFormat.Pdf);
            await File.WriteAllTextAsync(htmlPath, html, Encoding.UTF8);

            var shown = htmlPath;
            if (format == PreviewFormat.Pdf)
            {
                _status.Text = Loc.T("Preview_PrintToPDF");
                var pdfPath = Path.Combine(dir, baseName + ".pdf");
                var error = await _pdfPrinter.ExportAsync(htmlPath, pdfPath, PdfPageDecoration.For(_project));
                if (requestId != _requestId)
                {
                    return CurrentFile;
                }

                if (error is null)
                {
                    shown = pdfPath;
                    _status.Text = string.Empty;
                }
                else
                {
                    _status.Text = Loc.T("Preview_PDFPrintingError") + error;
                }
            }
            else
            {
                _status.Text = string.Empty;
            }

            CurrentFile = shown;
            _notifyPending = false;
            Show(shown);
            return shown;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = Loc.T("Preview_CouldNotWriteTheTemporaryPreview") + ex.Message;
            return null;
        }
    }

    /// <summary>Интервал между правкой и пересчётом листов в «живом» режиме.</summary>
    public static readonly TimeSpan LiveDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Показать «живой» постраничный вид: страница с листами публикуется один раз, дальше текст подменяется скриптом.</summary>
    private async Task<string?> ShowPagesAsync()
    {
        try
        {
            var publisher = new HtmlPublisher(_project);
            var (body, css) = IsMap
                ? publisher.RenderMapPagedParts(_document.FilePath!)
                : publisher.RenderPagedParts(_document);
            var layout = _project.DocxLayout;
            var page = PageGeometry.For(layout);
            var header = _project.PdfShowHeaderFooter ? _project.PdfHeaderText ?? string.Empty : layout.HeaderText;
            var footer = _project.PdfShowHeaderFooter ? _project.PdfFooterText ?? string.Empty : layout.FooterText;
            string? ImageUri(string relative) =>
                DocxLayout.ResolveImage(_project.RootPath, relative) is { } full ? DocxLayout.ImageDataUri(full) : null;
            var options = new PagedPreviewOptions
            {
                Header = new PagedHeaderFooter(header ?? string.Empty, layout.HeaderAlignment,
                    ImageUri(layout.HeaderImage), layout.HeaderImageAlignment,
                    layout.FitHeaderFooterImages ? PdfMarginTemplates.AreaHeightMm(page.TopMm) : layout.HeaderImageHeightMm),
                Footer = new PagedHeaderFooter(footer ?? string.Empty, layout.FooterAlignment,
                    ImageUri(layout.FooterImage), layout.FooterImageAlignment,
                    layout.FitHeaderFooterImages ? PdfMarginTemplates.AreaHeightMm(page.BottomMm) : layout.FooterImageHeightMm),
                NoHeaderOnFirstPage = layout.NoHeaderOnFirstPage,
                FirstPageHeaderText = layout.FirstPageHeaderText,
                FirstPageFooterText = layout.FirstPageFooterText,
                DifferentOddEven = layout.DifferentOddEven,
                EvenHeaderText = layout.EvenHeaderText,
                EvenFooterText = layout.EvenFooterText,
                MirrorMargins = layout.MirrorMargins,
                GutterMm = layout.GutterMm,
                AutoHyphenation = layout.AutoHyphenation,
                Language = string.IsNullOrWhiteSpace(layout.Language) ? "ru-RU" : layout.Language
            };
            var html = PagedPreview.Build(page, css, _document.Title, header ?? string.Empty, footer ?? string.Empty, body, options);
            html = InjectPagesZoom(html);

            var dir = Path.Combine(Path.GetTempPath(), "DitaStudioPreview");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, PreviewFileBaseName(_document.FilePath) + "-pages.html");
            await File.WriteAllTextAsync(path, html, Encoding.UTF8);
            _status.Text = string.Empty;
            _layoutWarning = string.Empty;
            _pagedFile = path;
            CurrentFile = path;
            Show(path);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = Loc.T("Preview_CouldNotWriteTheTemporaryPreview") + ex.Message;
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = Loc.T("Preview_CouldNotUpdateThePreview") + ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Документ изменился: через <see cref="LiveDelay"/> (для PDF — чуть дольше) пересобирает предпросмотр.
    /// Пока вкладка не видна — только запоминает, что пересчёт нужен (он случится при входе через <see cref="RefreshAsync"/>).
    /// </summary>
    public void NotifyChanged()
    {
        _notifyPending = true;
        if (!IsEffectivelyVisible)
        {
            return; // обновим при входе на вкладку через RefreshAsync
        }

        StartLiveTimer();
    }

    private void StartLiveTimer()
    {
        var interval = Format == PreviewFormat.Pdf ? TimeSpan.FromMilliseconds(600) : LiveDelay;
        _liveTimer ??= new DispatcherTimer();
        _liveTimer.Interval = interval;
        _liveTimer.Tick -= OnLiveTick;
        _liveTimer.Tick += OnLiveTick;
        _liveTimer.Stop();
        _liveTimer.Start();
    }

    private void OnLiveTick(object? sender, EventArgs e)
    {
        _liveTimer?.Stop();

        // «Страницы (живой)» — подмена текста в уже открытой странице без перезагрузки (сохраняет лист и смещение).
        if (Format == PreviewFormat.Pages)
        {
            _notifyPending = false;
            UpdateLive();
            return;
        }

        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _ = RefreshLiveAsync();
    }

    private async Task RefreshLiveAsync()
    {
        _refreshing = true;
        try
        {
            await RefreshInternalAsync(refreshHeadings: false);
        }
        finally
        {
            _refreshing = false;
        }

        if (_refreshAgain || _notifyPending)
        {
            _refreshAgain = false;
            _notifyPending = false;
            StartLiveTimer();
        }
    }

    /// <summary>Немедленный пересчёт «живого» вида (обновление текста в уже открытой странице).</summary>
    public bool UpdateLive()
    {
        if (_pagedFile is null || _browser is null)
        {
            return false;
        }

        try
        {
            LiveCommit?.Invoke();
            var publisher = new HtmlPublisher(_project);
            var (body, _) = IsMap
                ? publisher.RenderMapPagedParts(_document.FilePath!)
                : publisher.RenderPagedParts(LiveDocument?.Invoke() ?? _document);
            return _browser.RunScript(PagedPreview.SetContentCall(body));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = Loc.T("Preview_CouldNotUpdateThePreview") + ex.Message;
            return false;
        }
    }

    /// <summary>Подменяет текст листов готовым HTML (для проверок раскладки без модели документа).</summary>
    public bool UpdateLiveWith(string bodyHtml) => _browser?.RunScript(PagedPreview.SetContentCall(bodyHtml)) ?? false;

    /// <summary>Значение выражения JavaScript на показанной странице (для проверок); null — браузера нет.</summary>
    public async Task<string?> EvaluateAsync(string expression)
    {
        if (_browser is null)
        {
            return null;
        }

        // Заголовок страницы — общий канал результата, поэтому все вызовы (ручные и таймера страниц)
        // идут строго по очереди: иначе один вызов прочитает маркер другого. Ждать асинхронно,
        // не блокируя поток интерфейса (внутри цикла — Dispatcher.UIThread.RunJobs).
        await _evaluateGate.WaitAsync();
        try
        {
            if (_browser is null)
            {
                return null;
            }

            // Метка уникальна для вызова: заголовок прошлого (в том числе прерванного по таймауту)
            // вызова не совпадёт с новым маркером и не будет принят за результат.
            var marker = "@@eval:" + (++_evaluateId).ToString(CultureInfo.InvariantCulture) + ":";
            // Результат возвращается через заголовок страницы: EvaluateJavaScript у CefGlue.Avalonia значения не отдаёт.
            if (!_browser.RunScript("document.title = " + PagedPreview.JsString(marker) + " + String(" + expression + ");"))
            {
                return null;
            }

            for (var i = 0; i < 30; i++)
            {
                await Task.Delay(30);
                Dispatcher.UIThread.RunJobs();
                if (_browser is null)
                {
                    return null;
                }

                if (_browser.Title is { } title && title.StartsWith(marker, StringComparison.Ordinal))
                {
                    return title[marker.Length..];
                }
            }

            return null;
        }
        finally
        {
            _evaluateGate.Release();
        }
    }

    /// <summary>Видимость элементов панели по формату: страницы — навигация по листам, PDF — только встроенный просмотрщик.</summary>
    private void UpdateToolbar()
    {
        var format = Format;
        var pages = format == PreviewFormat.Pages;
        var pdf = format == PreviewFormat.Pdf;

        _format.IsVisible = !_liveMode;
        _external.IsVisible = !_liveMode;

        _prevPage.IsVisible = pages;
        _nextPage.IsVisible = pages;
        _pageBox.IsVisible = pages;
        _pageTotal.IsVisible = pages;

        var zoom = !pdf;
        _zoomOut.IsVisible = zoom;
        _zoomIn.IsVisible = zoom;
        _zoomReset.IsVisible = zoom;
        _zoomFit.IsVisible = zoom;

        _headings.IsVisible = _hasHeadings;

        if (pages)
        {
            StartPageTimer();
        }
        else
        {
            StopPageTimer();
        }
    }

    /// <summary>Заголовки для навигации: у карты — оглавление издания, у топика — заголовок и разделы с id.</summary>
    private void RefreshHeadings()
    {
        IReadOnlyList<PreviewHeading> headings;
        try
        {
            var publisher = new HtmlPublisher(_project);
            headings = IsMap
                ? publisher.GetMapPreviewHeadings(_document.FilePath!)
                : publisher.GetTopicPreviewHeadings(_document);
        }
        catch (Exception)
        {
            headings = Array.Empty<PreviewHeading>();
        }

        _hasHeadings = headings.Count > 0;
        _headings.ItemsSource = headings;
        _headings.SelectedIndex = -1;
        UpdateToolbar();
    }

    private void OnHeadingSelected(PreviewHeading heading)
    {
        if (Format == PreviewFormat.Pages)
        {
            RunScript("ditaScrollToAnchor(" + PagedPreview.JsString(heading.Id) + ")");
        }
        else
        {
            // HTML/DOCX: скролл к якорю. В PDF-просмотрщике якорей нет — вызов безвреден.
            RunScript("document.getElementById(" + PagedPreview.JsString(heading.Id) + ")?.scrollIntoView({block:'start'});");
        }
    }

    private void ZoomOut()
    {
        _fitZoom = false;
        _zoom = Math.Max(0.1, _zoom - 0.1);
        ApplyZoom();
        UpdateZoomLabel();
    }

    private void ZoomIn()
    {
        _fitZoom = false;
        _zoom = Math.Min(4, _zoom + 0.1);
        ApplyZoom();
        UpdateZoomLabel();
    }

    private void ZoomReset()
    {
        _fitZoom = false;
        _zoom = 1;
        ApplyZoom();
        UpdateZoomLabel();
    }

    private void ZoomFit()
    {
        _fitZoom = true;
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        if (Format == PreviewFormat.Pages)
        {
            RunScript(_fitZoom ? "ditaSetZoom('fit')" : "ditaSetZoom(" + _zoom.ToString(CultureInfo.InvariantCulture) + ")");
        }
        else
        {
            RunScript(_fitZoom
                ? "window.ditaPreviewSetZoom('fit')"
                : "window.ditaPreviewSetZoom(" + _zoom.ToString(CultureInfo.InvariantCulture) + ")");
        }
    }

    private void UpdateZoomLabel()
    {
        _zoomReset.Content = (int)Math.Round(_zoom * 100) + "%";
    }

    /// <summary>Периодическое обновление номера текущей страницы и общего числа листов (пока есть браузер).</summary>
    private void StartPageTimer()
    {
        _pageTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _pageTimer.Tick -= OnPageTick;
        _pageTimer.Tick += OnPageTick;
        _pageTimer.Stop();
        _pageTimer.Start();
    }

    private void StopPageTimer()
    {
        _pageTimer?.Stop();
    }

    private async void OnPageTick(object? sender, EventArgs e)
    {
        // Ручной EvaluateAsync уже занял канал заголовка — тик пропускаем, не встаём в очередь.
        if (_browser is null || _pageQuerying || _evaluateGate.CurrentCount == 0)
        {
            return;
        }

        _pageQuerying = true;
        try
        {
            var value = await EvaluateAsync(
                "(function(){var r=window.ditaLayoutReport?ditaLayoutReport():null;var k=[];" +
                "if(r){for(var i=0;i<r.overflow.length;i++){k.push(r.overflow[i].kind);}}" +
                "return ditaCurrentPage()+'|'+ditaPageCount()+'|'+k.join(',');})()");
            if (value is null)
            {
                return;
            }

            var parts = value.Split('|');
            if (parts.Length >= 2)
            {
                _pageBox.Text = parts[0];
                _pageTotal.Text = " / " + parts[1];
                var kinds = parts.Length >= 3
                    ? parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries)
                    : Array.Empty<string>();
                var warning = LayoutWarning(kinds);
                if (_status.Text == _layoutWarning)
                {
                    _status.Text = warning; // не затираем ошибку сборки/печати, показываем только свою диагностику
                }
                _layoutWarning = warning;
            }
        }
        finally
        {
            _pageQuerying = false;
        }
    }

    /// <summary>
    /// Предупреждение строки состояния «Страниц (живой)»: только записи <c>enlarged</c>, когда лист
    /// действительно увеличился. Чисто диагностические записи вроде <c>header-split</c> в это
    /// предупреждение не входят; сам отчёт <c>ditaLayoutReport().overflow</c> остаётся полным.
    /// </summary>
    internal static string LayoutWarning(IReadOnlyList<string> overflowKinds)
    {
        var enlarged = 0;
        for (var i = 0; i < overflowKinds.Count; i++)
        {
            if (overflowKinds[i] == "enlarged")
            {
                enlarged++;
            }
        }

        return enlarged > 0 ? Loc.T("Preview_LivePagesEnlargedSheet", enlarged) : string.Empty;
    }

    /// <summary>Выполняет скрипт в браузере; без браузера — ничего (no-op).</summary>
    private void RunScript(string script)
    {
        _browser?.RunScript(script);
    }

    private void Show(string path)
    {
        if (EnsureBrowser() is { } browser)
        {
            var uri = new Uri(path).AbsoluteUri;
            if (browser.Address == uri)
            {
                browser.Reload(ignoreCache: true);
            }
            else
            {
                browser.Address = uri;
            }

            return;
        }

        // Без встроенного браузера — подсказка и кнопка открыть файл снаружи.
        var open = new Button { Content = Loc.T("Preview_Open") + Path.GetFileName(path), HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) => OpenExternally(path);
        var note = new TextBlock
        {
            Text = Loc.T("Preview_TheBuiltInBrowserIsUnavailable") + (CefHost.EnsureStarted() ?? Loc.T("Preview_UnknownReason")) +
                   Loc.T("Preview_ThePreviewIsBuiltItCan"),
            TextWrapping = TextWrapping.Wrap
        };
        note.Bind(TextBlock.ForegroundProperty, note.GetResourceObservable("TextMuted"));
        _host.Child = new StackPanel { Margin = new Thickness(16), Spacing = 10, Children = { note, open } };
    }

    private HostedCefBrowser? EnsureBrowser()
    {
        if (_browser is not null)
        {
            return _browser;
        }

        if (CefHost.EnsureStarted() is not null)
        {
            return null;
        }

        try
        {
            _browser = new HostedCefBrowser();
            _host.Child = _browser;
            return _browser;
        }
        catch (Exception)
        {
            _browser = null;
            return null;
        }
    }

    private static void OpenExternally(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // нет приложения для этого типа файла — предпросмотр остаётся во вкладке
        }
    }

    /// <summary>Имя временного файла: имя документа + короткий хэш полного пути — одноимённые
    /// документы из разных папок (или двух запущенных редакторов) не затирают друг друга.</summary>
    public static string PreviewFileBaseName(string? filePath)
    {
        if (filePath is null)
        {
            return "preview";
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(filePath).ToUpperInvariant()));
        return Path.GetFileNameWithoutExtension(filePath) + "-" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
    }

    /// <summary>Закрытие вкладки документа — браузер больше не нужен.</summary>
    public void DisposeBrowser()
    {
        StopPageTimer();
        _liveTimer?.Stop();
        _browser?.Dispose();
        _browser = null;
    }

    /// <summary>Скрипт масштаба предпросмотра HTML/DOCX: «по ширине» или ручной коэффициент на <c>main</c>.</summary>
    private const string ZoomScript = """
<script>
(function () {
  window.ditaPreviewSetZoom = function (value) {
    var main = document.querySelector('main') || document.body;
    if (value === 'fit') {
      main.style.zoom = 1;
      var k = Math.min(1, window.innerWidth / Math.max(1, main.scrollWidth));
      main.style.zoom = k > 0.1 ? k : 0.1;
    } else {
      main.style.zoom = Number(value) || 1;
    }
  };
})();
</script>
""";

    /// <summary>Сохранение и восстановление позиции прокрутки предпросмотра (доля от высоты) через sessionStorage.</summary>
    private const string ScrollKeeper = """
<script>
(function(){
  var key = 'ditaPreviewScroll:' + location.pathname;
  window.addEventListener('beforeunload', function(){
    try { sessionStorage.setItem(key, JSON.stringify({r: window.scrollY / Math.max(1, document.documentElement.scrollHeight - window.innerHeight)})); } catch(e){}
  });
  try {
    var saved = JSON.parse(sessionStorage.getItem(key) || 'null');
    if (saved && typeof saved.r === 'number') {
      requestAnimationFrame(function(){ window.scrollTo(0, saved.r * Math.max(0, document.documentElement.scrollHeight - window.innerHeight)); });
    }
  } catch(e){}
})();
</script>
""";

    /// <summary>Вставляет перед <c></body></c> скрипты предпросмотра: масштаб с начальным применением (HTML/DOCX)
    /// и сохранение прокрутки (все, кроме «Страниц»).</summary>
    private string InjectBodyScripts(string html, bool includeZoom)
    {
        var script = includeZoom
            ? ZoomScript + "\n<script>window.ditaPreviewSetZoom(" + (_fitZoom ? "'fit'" : _zoom.ToString(CultureInfo.InvariantCulture)) + ");</script>\n" + ScrollKeeper
            : ScrollKeeper;
        return html.Replace("</body>", script + "</body>");
    }

    /// <summary>Повторно применяет сохранённый масштаб после загрузки листов (по умолчанию — «по ширине»).</summary>
    private string InjectPagesZoom(string html)
    {
        var call = _fitZoom ? "ditaSetZoom('fit')" : "ditaSetZoom(" + _zoom.ToString(CultureInfo.InvariantCulture) + ")";
        return html.Replace("</body>", "<script>if(window.ditaSetZoom){" + call + ";}</script></body>");
    }
}
