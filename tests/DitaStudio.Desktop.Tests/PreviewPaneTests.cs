using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DitaStudio.Core.Project;
using DitaStudio.Core.Localization;
using DitaStudio.Desktop.Preview;
using DitaStudio.Presentation.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class PreviewPaneTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioPreviewTests", Guid.NewGuid().ToString("N"));

    public PreviewPaneTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "t.dita"),
            "<concept id=\"t\"><title>Тема</title><conbody><p>Первый</p><p>Второй</p></conbody></concept>");
        File.WriteAllText(Path.Combine(_root, "m.ditamap"),
            "<map><title>Книга</title><topicref href=\"t.dita\"/></map>");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private sealed class NoPdf : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, bool showHeaderFooter, string? headerText, string? footerText) =>
            Task.FromResult<string?>("нет принтера");
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [Fact]
    public void LayoutWarning_OnlyEnlargedSheets_NotHeaderSplitDiagnostics()
    {
        // header-split — чисто диагностическая запись: лист не увеличивался, предупреждения
        // «лист увеличен» в строке состояния быть не должно.
        Assert.Equal(string.Empty, PreviewPane.LayoutWarning(Array.Empty<string>()));
        Assert.Equal(string.Empty, PreviewPane.LayoutWarning(new[] { "header-split" }));
        Assert.Equal(string.Empty, PreviewPane.LayoutWarning(new[] { "header-split", "header-split" }));

        var enlarged = PreviewPane.LayoutWarning(new[] { "enlarged" });
        Assert.Equal(Loc.T("Preview_LivePagesEnlargedSheet", 1), enlarged);
        Assert.Contains("1", enlarged);

        var both = PreviewPane.LayoutWarning(new[] { "header-split", "enlarged", "enlarged" });
        Assert.Equal(Loc.T("Preview_LivePagesEnlargedSheet", 2), both);
        Assert.Contains("2", both);
    }

    [AvaloniaFact]
    public async Task Toolbar_HidesPageControlsForHtml_AndShowsForPages()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "m.ditamap"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Html;
        await pane.RefreshAsync();
        Assert.False(Named<Button>(pane, "PreviewPrevPage").IsVisible);
        Assert.False(Named<TextBox>(pane, "PreviewPageBox").IsVisible);
        Assert.True(Named<Button>(pane, "PreviewZoomFit").IsVisible);
        Assert.True(Named<ComboBox>(pane, "PreviewFormatBox").IsVisible);

        pane.Format = PreviewFormat.Pages;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named<Button>(pane, "PreviewPrevPage").IsVisible);
        Assert.True(Named<TextBox>(pane, "PreviewPageBox").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task NotifyChanged_InHtmlMode_UpdatesVisiblePreviewFile()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "t.dita"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Html;
        var first = await pane.RefreshAsync();
        Assert.NotNull(first);
        var before = File.ReadAllText(first!);
        Assert.Contains("Первый", before);

        doc.Root.Descendants().First(n => n.Name == "p").SetText("Изменённый");
        pane.NotifyChanged();
        await Task.Delay((int)PreviewPane.LiveDelay.TotalMilliseconds + 300);
        Dispatcher.UIThread.RunJobs();
        var after = File.ReadAllText(pane.CurrentFile!);
        Assert.Contains("Изменённый", after);
        window.Close();
    }

    [AvaloniaFact]
    public async Task NotifyChanged_InPagesMode_WithoutBrowser_DoesNotRebuildPagesFile()
    {
        // «Страницы (живой)» при правке подменяют текст в уже открытой странице (ditaSetContent), а не пересобирают
        // файл заново. Без браузера (headless) это no-op: файл и его mtime не должны меняться после NotifyChanged.
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "t.dita"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        var file = await pane.RefreshAsync();
        Assert.NotNull(file);
        var before = File.ReadAllText(file!);
        var mtime = File.GetLastWriteTimeUtc(file!);

        doc.Root.Descendants().First(n => n.Name == "p").SetText("Изменённый");
        pane.NotifyChanged();
        await Task.Delay((int)PreviewPane.LiveDelay.TotalMilliseconds + 300);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, File.ReadAllText(file!));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(file!));
        window.Close();
    }

    [AvaloniaFact]
    public async Task HtmlPreview_ContainsZoomScript_AndInitialApply()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "t.dita"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Html;
        var file = await pane.RefreshAsync();
        Assert.NotNull(file);
        var html = File.ReadAllText(file!);
        Assert.Contains("window.ditaPreviewSetZoom", html);   // скрипт масштаба внедрён
        Assert.Contains("ditaPreviewSetZoom('fit')", html);  // и применяется при загрузке («по ширине»)
        window.Close();
    }

    [AvaloniaFact]
    public async Task PdfPreview_ShowsHeadings()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "t.dita"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pdf;
        await pane.RefreshAsync();
        var headings = Named<ComboBox>(pane, "PreviewHeadings");
        Assert.True(headings.IsVisible); // по брифе заголовки видны и в PDF
        Assert.NotEmpty(headings.Items);
        window.Close();
    }
}
