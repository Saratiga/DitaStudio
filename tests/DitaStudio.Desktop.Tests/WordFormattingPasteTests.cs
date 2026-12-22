using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class WordFormattingPasteTests
{
    private static (Window Window, AuthorView Author, DitaNode Paragraph) Show(string content)
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody>" + content + "</conbody></concept>");
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 500, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document.Root.Descendants().First(n => n.Name == "p"));
    }

    [AvaloniaFact]
    public void StyledWordSentenceInMiddle_KeepsRunsInsideInsertionOnly()
    {
        var (window, author, paragraph) = Show("<p>До После</p>");
        var editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(3);
        Assert.True(author.PasteHtml(
            "<p style='text-align:center;font-weight:bold;color:#123456'>Вставка</p>"));
        author.FlushPendingEdits();

        Assert.DoesNotContain("align-center", paragraph.GetAttribute("outputclass") ?? string.Empty);
        var bold = Assert.Single(paragraph.Descendants().Where(n => n.Name == "b"));
        Assert.Equal("Вставка", bold.InnerText);
        Assert.DoesNotContain("До", bold.InnerText);
        Assert.DoesNotContain("После", bold.InnerText);
        var colored = paragraph.Descendants().Where(n => n.Name == "ph").ToList();
        Assert.Single(colored);
        Assert.Equal("Вставка", colored[0].InnerText);
        Assert.Equal("#123456", DitaStudio.Core.Publishing.TextFormatting.ColorOf(colored[0]));

        editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(paragraph.InnerText.IndexOf("До") + 1);
        Dispatcher.UIThread.RunJobs();
        Assert.False(author.CurrentFormatting()!.Has("b"));
        Assert.Null(author.CurrentFormatting()!.ColorHex);
        editor.FocusEditor(paragraph.InnerText.IndexOf("Вставка") + 1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.CurrentFormatting()!.Has("b"));
        Assert.Equal("#123456", author.CurrentFormatting()!.ColorHex);
        window.Close();
    }

    [AvaloniaFact]
    public void StyledWordSentenceIntoEmptyParagraph_TransfersWholeParagraphAlignment()
    {
        var (window, author, paragraph) = Show("<p></p>");
        author.EditorFor(paragraph)!.FocusEditor(0);
        Assert.True(author.PasteHtml(
            "<p style='text-align:center'><span style='font-weight:bold'>Центр</span></p>"));
        author.FlushPendingEdits();

        Assert.Equal("align-center", paragraph.GetAttribute("outputclass"));
        Assert.Contains(paragraph.Descendants(), n => n.Name == "b" && n.InnerText == "Центр");
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center,
            author.EditorFor(paragraph)!.HorizontalAlignment);
        window.Close();
    }
}
