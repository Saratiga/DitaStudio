using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class ImagePlacementTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private static DitaNode Image() => DitaNode.Element("image");

    [AvaloniaFact]
    public void UnnumberedImage_WhenCursorNotInText_GoesAfterCurrentBlock_InNewParagraph()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый</p><p>Второй</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.FirstElement("p")!;
        author.CurrentNode = first;
        var image = Image();
        image.SetAttribute("href", "pic.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));
        // Текстовые абзацы не тронуты; картинка — в новом абзаце после текущего блока.
        Assert.Equal(new[] { "Первый", "Второй" }, body.ElementChildren().Where(n => n.Name == "p" && n.FirstElement("image") is null).Select(n => n.InnerText).ToArray());
        var inserted = body.ElementChildren().Skip(1).First();
        Assert.Equal("p", inserted.Name);
        Assert.Same(image, inserted.FirstElement("image"));
        window.Close();
    }

    [AvaloniaFact]
    public void UnnumberedImage_UsesChosenInsertPointBeforeBlock()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый</p><p>Второй</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().Last(n => n.Name == "p");
        author.CurrentNode = second;
        Assert.True(author.PlaceInsertPointBefore(second));
        var image = Image();
        image.SetAttribute("href", "pic.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));
        var names = body.ElementChildren().Select(n => n.Name).ToArray();
        Assert.Equal(new[] { "p", "p", "p" }, names);
        Assert.Same(image, body.ElementChildren().ElementAt(1).FirstElement("image"));
        window.Close();
    }

    [AvaloniaFact]
    public void UnnumberedImage_WhenCursorInText_RemainsInline()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        author.EditorFor(p)!.FocusEditor(3);
        Dispatcher.UIThread.RunJobs();
        var image = Image();
        image.SetAttribute("href", "pic.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));
        author.FlushPendingEdits();
        Assert.Single(p.Descendants().Where(n => n.Name == "image"));
        Assert.Null(p.FirstElement("image")?.GetAttribute("placement"));
        Assert.Single(document.Root.Descendants().Where(n => n.Name == "p"));
        window.Close();
    }
}
