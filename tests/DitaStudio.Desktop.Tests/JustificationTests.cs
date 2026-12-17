using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class JustificationTests
{
    [AvaloniaFact]
    public void Author_JustifiesBodyText_ButNotHeading_TableOrExplicitLeft()
    {
        JustifyingTextFormatter.Install();
        Assert.IsType<JustifyingTextFormatter>(TextFormatter.Current);

        var text = string.Join(" ", Enumerable.Repeat("длинное слово", 60));
        var document = DitaDocument.Parse(
            $"<concept id=\"c\"><title>Заголовок</title><conbody>" +
            $"<p>{text}</p><p outputclass=\"align-left\">{text}</p>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry>Ячейка</entry></row></tbody></tgroup></table>" +
            "</conbody></concept>");
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 420, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var title = document.Root.FirstElement("title")!;
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        Assert.True(author.EditorFor(paragraphs[0])!.JustifyParagraph);
        Assert.False(author.EditorFor(title)!.JustifyParagraph);
        Assert.False(author.EditorFor(paragraphs[1])!.JustifyParagraph);
        Assert.False(author.EditorFor(entry)!.JustifyParagraph);

        var view = author.EditorFor(paragraphs[0])!.TextArea.TextView;
        view.EnsureVisualLines();
        var firstLine = view.VisualLines[0].TextLines[0];
        Assert.True(firstLine.WidthIncludingTrailingWhitespace > view.Bounds.Width * 0.8,
            $"первая строка должна заполнять ширину: {firstLine.WidthIncludingTrailingWhitespace} из {view.Bounds.Width}");

        // Реальное поведение, а не только свойство: оправданная первая строка шире неоправданной
        // того же текста и той же ширины (у неоправданной хвост последнего слова переносится).
        var leftView = author.EditorFor(paragraphs[1])!.TextArea.TextView;
        leftView.EnsureVisualLines();
        var leftFirstLine = leftView.VisualLines[0].TextLines[0];
        Assert.True(firstLine.WidthIncludingTrailingWhitespace > leftFirstLine.WidthIncludingTrailingWhitespace,
            $"оправданная строка должна быть шире неоправданной: {firstLine.WidthIncludingTrailingWhitespace} против {leftFirstLine.WidthIncludingTrailingWhitespace}");
        window.Close();
    }
}
