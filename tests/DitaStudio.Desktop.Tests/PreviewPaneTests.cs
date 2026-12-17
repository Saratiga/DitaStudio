using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DitaStudio.Core.Project;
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
}
