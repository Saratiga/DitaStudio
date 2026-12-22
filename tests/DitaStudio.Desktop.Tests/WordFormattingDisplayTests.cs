using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class WordFormattingDisplayTests
{
    [AvaloniaFact]
    public void WordTableCell_IsBoldColoredCenteredAndMiddleAligned()
    {
        var table = HtmlToDita.Convert("""
            <table>
              <tr><th>Заголовок</th></tr>
              <tr><td style='text-align:center;vertical-align:middle'>
                <p><span style='font-weight:bold;color:#12ab34'>Текст</span></p>
              </td></tr>
            </table>
            """).Single();
        var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody/></concept>");
        document.Root.FirstElement("conbody")!.Add(table);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 600, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var entry = table.Descendants().First(n => n.Name == "entry" && n.InnerText.Contains("Текст"));
        var paragraph = entry.ElementChildren().Single(n => n.Name == "p");
        var editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(paragraph.InnerText.IndexOf("Текст") + 1);
        Dispatcher.UIThread.RunJobs();
        var formatting = author.CurrentFormatting()!;
        Assert.True(formatting.Has("b"));
        Assert.Equal("#12AB34", formatting.ColorHex);
        Assert.Equal("center", formatting.Align);
        Assert.Equal(HorizontalAlignment.Center, editor.HorizontalAlignment);
        Assert.Equal("middle", entry.GetAttribute("valign"));
        window.Close();
    }
}
