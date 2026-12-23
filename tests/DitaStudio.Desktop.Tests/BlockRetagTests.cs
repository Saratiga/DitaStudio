using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class BlockRetagTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, UndoStack Undo, List<string> Descriptions)
        ShowUndoable(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var undo = new UndoStack();
        var descriptions = new List<string>();
        var author = new AuthorView();
        author.Load(document);
        author.BeforeStructuralEdit += (_, description) =>
        {
            descriptions.Add(description);
            undo.Push(document, description);
        };
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo, descriptions);
    }

    [AvaloniaFact]
    public void Surface_RefusesBeforeSnapshot_ThenRetagsList_WithOneUndo()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><p id=\"p1\">Первый.</p>" +
            "<p id=\"p2\"><b>Второй</b>.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
        var span = BlockRanges.Between(ps[0], ps[1])!;
        var before = document.ToXmlString();

        Assert.Null(author.Surface.RetagBlocks(span, "b"));
        Assert.Equal(before, document.ToXmlString());
        Assert.False(document.IsDirty);
        Assert.False(undo.CanUndo);
        Assert.Empty(descriptions);

        var result = author.Surface.RetagBlocks(span, "ul");
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(result);
        var list = Assert.Single(result!);
        Assert.Equal("ul", list.Name);
        Assert.Equal(new[] { "Первый.", "Второй." }, list.ElementChildren().Select(n => n.InnerText));
        Assert.True(document.IsDirty);
        Assert.Equal(new[] { Loc.T("Msg_RetagBlocks0", "ul") }, descriptions);
        Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), undo.NextUndoDescription);
        Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error));

        // UndoStack.Restore всегда ставит IsDirty = true, поэтому после Undo проверяем только XML.
        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }
}
