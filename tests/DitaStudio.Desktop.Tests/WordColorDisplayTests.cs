using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class WordColorDisplayTests
{
    [AvaloniaFact]
    public void CustomColor_IsReadByCaretFormattingAndWholeBlockDisplay()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<p>До <ph outputclass=\"color-12ab34\">цвет</ph></p>" +
            "<p outputclass=\"color-12ab34\">Весь блок</p></conbody></concept>");
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 800, Height = 400, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var editor = author.EditorFor(paragraphs[0])!;
        editor.FocusEditor(paragraphs[0].InnerText.IndexOf("цвет") + 1);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("#12AB34", author.CurrentFormatting()!.ColorHex);
        Assert.Equal(
            Avalonia.Media.Color.Parse("#12AB34"),
            ((Avalonia.Media.SolidColorBrush)author.EditorFor(paragraphs[1])!.Foreground!).Color);
        window.Close();
    }
}
