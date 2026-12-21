using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class AuthorImagePathTests : IDisposable
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioAuthorImages", Guid.NewGuid().ToString("N"));
    private readonly string _doc;
    private readonly string _concepts;

    public AuthorImagePathTests()
    {
        _concepts = Directory.CreateDirectory(Path.Combine(_root, "concepts")).FullName;
        _doc = Path.Combine(_concepts, "topic.dita");
        File.WriteAllText(_doc, "<concept id=\"t\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        Directory.CreateDirectory(Path.Combine(_root, "Рисунки"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [AvaloniaFact]
    public async Task PasteImage_IntoNestedTopic_WritesRootImages_RelativeToDocument()
    {
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));

        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Image: Png, HasImage: true)));
        var img = document.Root.Descendants().First(n => n.Name == "image");
        var href = img.GetAttribute("href")!;
        Assert.StartsWith("../Рисунки/", href);
        Assert.True(File.Exists(ImagePaths.Resolve(_doc, _root, href)), href);
        var html = new DitaStudio.Core.Publishing.HtmlRenderer(new DitaProject(_root),
            new DitaStudio.Core.Publishing.RenderOptions { MarkMissingImages = true }).RenderTopic(document, document.Root);
        Assert.DoesNotContain("Картинка не найдена", html);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HtmlImage_AtInsertPoint_UsesTheSameDocumentRelativePath()
    {
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().First()));
        var data = Convert.ToBase64String(Png);
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: $"<p><img src=\"data:image/png;base64,{data}\" alt=\"Схема\"></p>")));
        var image = document.Root.Descendants().First(n => n.Name == "image");
        var href = image.GetAttribute("href")!;
        Assert.StartsWith("../Рисунки/", href);
        Assert.True(File.Exists(ImagePaths.Resolve(_doc, _root, href)), href);
        window.Close();
    }

    [AvaloniaFact]
    public void OldRootRelativeImage_IsStillShownInAuthor()
    {
        Directory.CreateDirectory(_concepts);
        File.WriteAllBytes(Path.Combine(_root, "Рисунки", "old.png"), Png);
        File.WriteAllText(_doc, "<concept id=\"t\"><title>Т</title><conbody><p>До <image href=\"Рисунки/old.png\"/> после.</p></conbody></concept>");
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task NestedTopic_BeforeStructuralEditThrows_RollsBackDocumentRelativeImageFile()
    {
        var pictures = Path.Combine(_root, "Рисунки");
        Directory.Delete(pictures); // в конструкторе создана пустая папка — здесь проверяем и её удаление
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        author.BeforeStructuralEdit += (_, _) => throw new InvalidOperationException("undo boom");
        var data = Convert.ToBase64String(Png);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => author.PastePayloadAsync(new ClipboardPayload(
            Html: $"<p><img src=\"data:image/png;base64,{data}\"></p>")));

        Assert.Equal("undo boom", ex.Message);
        Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "image");
        Assert.False(Directory.Exists(pictures));
        Assert.Empty(Directory.GetFiles(_root));
        window.Close();
    }

    [AvaloniaFact]
    public async Task NestedTopic_PostInsertionNotificationThrows_KeepsDocumentRelativeImageFile()
    {
        var document = DitaDocument.Load(_doc);
        var author = new AuthorView { Project = new DitaProject(_root) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().First()));
        author.DocumentModified += (_, _) => throw new InvalidOperationException("ui boom");
        var data = Convert.ToBase64String(Png);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => author.PastePayloadAsync(new ClipboardPayload(
            Html: $"<p><img src=\"data:image/png;base64,{data}\"></p>")));

        Assert.Equal("ui boom", ex.Message);
        var image = Assert.Single(document.Root.Descendants(), n => n.Name == "image");
        var href = image.GetAttribute("href")!;
        Assert.StartsWith("../Рисунки/", href);
        var full = ImagePaths.Resolve(_doc, _root, href);
        Assert.NotNull(full);
        Assert.True(File.Exists(full), href);
        Assert.Equal(Png, File.ReadAllBytes(full!));
        window.Close();
    }

    [AvaloniaFact]
    public async Task PasteImage_WithoutSavedDocument_DoesNotWriteAndExplainsIt()
    {
        var document = DitaDocument.Parse("<concept id=\"t\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var author = new AuthorView { Project = new DitaProject(_root) };
        var messages = new List<string>();
        author.StatusRequested += (_, text) => messages.Add(text);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.PlaceInsertPointAfter(document.Root.Descendants().First(n => n.Name == "p")));
        Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Image: Png, HasImage: true)));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "Рисунки")));
        Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "image");
        Assert.Contains(messages, m => m.Contains("сохраните документ", StringComparison.OrdinalIgnoreCase));
        window.Close();
    }
}
