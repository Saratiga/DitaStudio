using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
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

    private static Point InsideBlock(Window window, AuthorView author, DitaNode node) =>
        author.EditorFor(node)!.TranslatePoint(
            new Point(60, author.EditorFor(node)!.Bounds.Height / 2), window)!.Value;

    private static ContextMenu OpenSelectionMenu(Window window, AuthorView author, DitaNode block)
    {
        var point = InsideBlock(window, author, block);
        window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return Assert.IsType<ContextMenu>(AuthorMenus.Current);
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

    [AvaloniaFact]
    public void SelectionMenu_Retag_ShowsOnlyValidTargets_AppliesList_KeepsSelection_Undoes()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><p id=\"p1\">Первый.</p>" +
            "<p id=\"p2\"><b>Второй</b>.</p><p>Третий.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.True(author.SelectBlocks(ps[0], ps[1]));
        var before = document.ToXmlString();

        var menu = OpenSelectionMenu(window, author, ps[0]);
        var wrap = menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_WrapIn"));
        Assert.NotNull(wrap.InputGesture);
        Assert.Equal(Key.Enter, Assert.IsType<KeyGesture>(wrap.InputGesture).Key);
        var retag = menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_RetagBlocks"));
        retag.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var popup = Assert.IsType<ElementSuggestions>(author.Suggestions);
        var valid = BlockRetag.Candidates(BlockRanges.Between(ps[0], ps[1])!)
            .Select(d => d.Name).OrderBy(n => n).ToList();
        Assert.Equal(valid, popup.Visible.Select(s => s.Element!).OrderBy(n => n).ToList());
        Assert.DoesNotContain("p", popup.Visible.Select(s => s.Element));
        Assert.DoesNotContain("b", popup.Visible.Select(s => s.Element));
        Assert.DoesNotContain("table", popup.Visible.Select(s => s.Element));
        Assert.DoesNotContain("pre", popup.Visible.Select(s => s.Element));
        popup.Filter("<ul>");
        Assert.Equal("ul", popup.Visible.Single().Element);
        popup.Apply();
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

        var list = body.ElementChildren().Single(n => n.Name == "ul");
        Assert.Equal(new[] { "Первый.", "Второй." }, list.ElementChildren().Select(n => n.InnerText));
        Assert.Same(list, author.SelectedBlock);
        Assert.Equal(1, descriptions.Count);
        Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), descriptions[0]);
        Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), undo.NextUndoDescription);
        Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error));

        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public void SelectionMenu_RetagSingleParagraph_ToUl_SelectsOneItemList()
    {
        var (window, author, document, undo, _) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><p id=\"one\">Один.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var p = body.FirstElement("p")!;
        var before = document.ToXmlString();
        Assert.True(author.SelectBlocks(p, p));

        var menu = OpenSelectionMenu(window, author, p);
        menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_RetagBlocks"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var popup = Assert.IsType<ElementSuggestions>(author.Suggestions);
        popup.Filter("<ul>");
        Assert.Equal("ul", popup.Visible.Single().Element);
        popup.Apply();
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

        var list = body.FirstElement("ul")!;
        var item = Assert.Single(list.ElementChildren());
        Assert.Equal("li", item.Name);
        Assert.Equal("Один.", item.InnerText);
        Assert.Same(list, author.SelectedBlock);
        Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), undo.NextUndoDescription);
        Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error));
        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public void SelectionMenu_RetagRange_ToNote_ReplacesEveryBlock_SelectsAll_Undoes()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
        var before = document.ToXmlString();
        Assert.True(author.SelectBlocks(ps[0], ps[1]));

        var menu = OpenSelectionMenu(window, author, ps[0]);
        menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_RetagBlocks"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var popup = Assert.IsType<ElementSuggestions>(author.Suggestions);
        popup.Filter("<note>");
        Assert.Equal("note", popup.Visible.Single().Element);
        popup.Apply();
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

        var notes = body.ElementChildren().Where(n => n.Name == "note").ToList();
        Assert.Equal(2, notes.Count);
        Assert.Equal(new[] { "Первый.", "Второй." }, notes.Select(n => n.InnerText));
        Assert.Equal(notes, author.SelectedBlocks);
        Assert.Equal(1, descriptions.Count);
        Assert.Equal(Loc.T("Msg_RetagBlocks0", "note"), descriptions[0]);
        Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error));

        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public void SelectionMenu_HidesRetag_WhenNoTargets_AndRefusalLeavesNoUndoOrDirty()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><p id=\"ref\" conref=\"other.dita#t/p\">Текст.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var p = body.FirstElement("p")!;
        Assert.True(author.SelectBlocks(p, p));
        var before = document.ToXmlString();

        var menu = author.BuildSelectionMenu();
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(),
            item => (string?)item.Header == Loc.T("Menu_RetagBlocks"));

        var span = new BlockSpan(body, p.IndexInParent, p.IndexInParent);
        Assert.Null(author.Surface.RetagBlocks(span, "note"));
        Assert.Equal(before, document.ToXmlString());
        Assert.False(document.IsDirty);
        Assert.False(undo.CanUndo);
        Assert.Empty(descriptions);
        window.Close();
    }
}
