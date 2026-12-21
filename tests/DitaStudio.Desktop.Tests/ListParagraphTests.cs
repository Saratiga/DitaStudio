using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class ListParagraphTests
{
    private const string Xml =
        "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один ХВОСТ</p>" +
        "<ul><li>Вложенный.</li></ul></li><li><p>Два.</p></li></ul></conbody></concept>";

    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml = Xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    [AvaloniaFact]
    public void Enter_InListItemParagraph_CreatesNextListItem_AfterWholeItem_WithTail()
    {
        var (window, author, document, undo) = Show();
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var head = ul.FirstElement("li")!.FirstElement("p")!;
        var editor = author.EditorFor(head)!;
        editor.FocusEditor("Один ".Length);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal("Один ", items[0].FirstElement("p")!.InnerText);
        Assert.Contains(items[0].ElementChildren(), n => n.Name == "ul"); // вложенный список остался в первом li
        Assert.Equal("ХВОСТ", items[1].FirstElement("p")!.InnerText);
        Assert.Equal("Два.", items[2].FirstElement("p")!.InnerText);
        Assert.Single(undo);

        Assert.Single(items[0].ElementChildren().Where(n => n.Name == "p"));
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_InListItemParagraph_OffersParagraphAfterOuterList_NotInsideItem()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один.</p></li></ul></conbody></concept>");
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var paragraph = ul.FirstElement("li")!.FirstElement("p")!;
        author.EditorFor(paragraph)!.FocusEditor(paragraph.InnerText.Length);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        var suggestions = Assert.IsType<ElementSuggestions>(author.Suggestions);
        var item = suggestions.Visible.FirstOrDefault(s => s.Element == "p");
        Assert.NotNull(item);
        Assert.EndsWith("после <ul>", item!.Title);
        suggestions.Select(item);
        suggestions.Apply();
        Dispatcher.UIThread.RunJobs();

        var body = document.Root.FirstElement("conbody")!;
        Assert.Equal(new[] { "ul", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Single(ul.FirstElement("li")!.ElementChildren().Where(n => n.Name == "p"));
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public void ExplicitInsertElementAt_AllowsSecondParagraph_OnlyWhenMenuRequested()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один.</p></li></ul></conbody></concept>");
        var author = new AuthorView { Project = null };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var li = document.Root.Descendants().First(n => n.Name == "li");
        Assert.True(author.PlaceInsertPointAfter(li.FirstElement("p")!));
        Assert.True(author.Surface.InsertElementAt(li, 1, "p", allowInsideListItem: true));
        Assert.Equal(2, li.ElementChildren().Count(n => n.Name == "p"));
        window.Close();
    }

    [AvaloniaFact]
    public void EnterMenu_AtInsertPointAfterListItemParagraph_AddsSecondParagraphInsideItem()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один.</p></li></ul></conbody></concept>");
        var li = document.Root.Descendants().First(n => n.Name == "li");
        var paragraph = li.FirstElement("p")!;
        Assert.True(author.PlaceInsertPointAfter(paragraph));

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        var menu = Assert.IsType<ElementSuggestions>(author.InsertMenu);
        menu.Filter("после этого блока");
        var item = menu.Visible.FirstOrDefault(s => s.Element == "p");
        Assert.NotNull(item);
        menu.Select(item!);
        menu.Apply();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, li.ElementChildren().Count(n => n.Name == "p"));
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public void HtmlTable_AtCaretInListItem_StaysAfterOuterList_AndTailIsNextListItem()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>До ХВОСТ</p></li></ul></conbody></concept>");
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var p = ul.FirstElement("li")!.FirstElement("p")!;
        author.EditorFor(p)!.FocusEditor(3);
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.PasteHtml("Да<table><tr><td>A</td></tr></table>"));
        author.FlushPendingEdits();
        Dispatcher.UIThread.RunJobs();
        var body = document.Root.FirstElement("conbody")!;
        Assert.Equal(new[] { "ul", "table" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal("До Да", items[0].FirstElement("p")!.InnerText.Trim());
        Assert.Equal("ХВОСТ", items[1].FirstElement("p")!.InnerText.Trim());
        Assert.Single(undo);
        Assert.Same(p, author.CurrentNode);
        var headEditor = author.EditorFor(p)!;
        Assert.True(headEditor.TextArea.IsKeyboardFocusWithin);
        Assert.Equal("До Да".Length, headEditor.CaretOffset);
        window.Close();
    }

    [AvaloniaFact]
    public void HtmlTable_AtCaretInParagraph_FocusStaysInHeadAfterInsertedLeadingText()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>До ХВОСТ</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var head = body.FirstElement("p")!;
        author.EditorFor(head)!.FocusEditor(3);
        Dispatcher.UIThread.RunJobs();

        Assert.True(author.PasteHtml("Да<table><tr><td>A</td></tr></table>"));
        author.FlushPendingEdits();
        Dispatcher.UIThread.RunJobs();

        var children = body.ElementChildren().ToList();
        Assert.Equal(new[] { "p", "table", "p" }, children.Select(n => n.Name).ToArray());
        Assert.Equal("До Да", children[0].InnerText.Trim());
        Assert.Equal("ХВОСТ", children[2].InnerText.Trim());
        Assert.Same(head, author.CurrentNode);
        var headEditor = author.EditorFor(head);
        Assert.NotNull(headEditor);
        Assert.True(headEditor!.TextArea.IsKeyboardFocusWithin);
        Assert.Equal("До Да".Length, headEditor.CaretOffset);
        Assert.Single(undo);

        // Следующий ввод остаётся в месте вставки (в укороченной голове), а не уходит в хвост.
        window.KeyTextInput("!");
        author.FlushPendingEdits();
        Assert.Equal("До Да!", head.InnerText.Trim());
        Assert.Equal("ХВОСТ", children[2].InnerText.Trim());
        window.Close();
    }

    [AvaloniaFact]
    public void HtmlTable_AtCaretInListItem_WithNoPlace_RefusedWithoutMutationOrUndo()
    {
        var constrained = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p|ul)*",
                new Dictionary<string, AttributeDef>(), "Тело без таблиц")
        });
        DitaCatalog.Activate(constrained);
        try
        {
            const string xml =
                "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>До ХВОСТ</p></li></ul></conbody></concept>";
            var (window, author, document, undo) = Show(xml);
            var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
            var p = ul.FirstElement("li")!.FirstElement("p")!;
            var editor = author.EditorFor(p)!;
            editor.FocusEditor(0);
            editor.Select(0, "До".Length);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("До", editor.SelectedText);
            var before = DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root);

            Assert.False(author.PasteHtml("Да<table><tr><td>A</td></tr></table>"));
            author.FlushPendingEdits();
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(undo);
            Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
            Assert.Equal("До", editor.SelectedText);
            Assert.False(editor.TextArea.Selection.IsEmpty);
            var body = document.Root.FirstElement("conbody")!;
            Assert.Equal(new[] { "ul" }, body.ElementChildren().Select(n => n.Name).ToArray());
            var item = Assert.Single(ul.ElementChildren().Where(n => n.Name == "li"));
            Assert.Equal("До ХВОСТ", item.FirstElement("p")!.InnerText);
            Assert.Empty(body.Descendants().Where(n => n.Name == "table"));
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    [AvaloniaFact]
    public void TableBlockPaste_IntoEntryWithText_KeepsTextBeforeInsertedBlocks()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"1\"><tbody>" +
            "<row><entry>текст</entry></row><row><entry><p>Первый.</p>хвост</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var entries = document.Root.Descendants().Where(n => n.Name == "entry").ToList();
        var textOnly = entries[0];
        var withTail = entries[1];

        var first = BlockClipboard.Parse("<p>Блок.</p>")!;
        var firstPlace = BlockClipboard.FindInsertion(textOnly, first);
        Assert.NotNull(firstPlace);
        Assert.Same(textOnly, firstPlace!.Parent);
        Assert.Equal(textOnly.Children.Count, firstPlace.Index);
        Assert.True(author.Surface.InsertBlocks(firstPlace.Parent, firstPlace.Index, first));
        Assert.Equal("текст", textOnly.Children[0].Value);
        Assert.Equal("p", textOnly.Children[^1].Name);

        var second = BlockClipboard.Parse("<p>Второй.</p>")!;
        var secondPlace = BlockClipboard.FindInsertion(withTail, second);
        Assert.NotNull(secondPlace);
        Assert.Same(withTail, secondPlace!.Parent);
        Assert.Equal(withTail.Children.Count, secondPlace.Index);
        Assert.True(author.Surface.InsertBlocks(secondPlace.Parent, secondPlace.Index, second));
        Assert.Equal("p", withTail.Children[0].Name);
        Assert.Equal("хвост", withTail.Children[^2].Value);
        Assert.Equal("p", withTail.Children[^1].Name);
        window.Close();
    }

    [Fact]
    public void SplitBlock_LowLevel_InListItemParagraph_CreatesNextListItem()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один ХВОСТ</p></li><li><p>Два.</p></li></ul></conbody></concept>");
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var head = ul.FirstElement("li")!.FirstElement("p")!;

        var created = BlockOperations.SplitBlock(head, "Один ".Length);

        Assert.NotNull(created);
        var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal("Один ", items[0].FirstElement("p")!.InnerText);
        Assert.Same(created, items[1].FirstElement("p"));
        Assert.Equal("ХВОСТ", created!.InnerText);
        Assert.Equal("Два.", items[2].FirstElement("p")!.InnerText);
    }

    [Fact]
    public void EditCommandsSplitBlock_InListItemParagraph_CreatesNextListItem()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один ХВОСТ</p></li><li><p>Два.</p></li></ul></conbody></concept>");
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var head = ul.FirstElement("li")!.FirstElement("p")!;

        var created = EditCommands.SplitBlock(head, "Один ".Length);

        Assert.NotNull(created);
        var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal("Один ", items[0].FirstElement("p")!.InnerText);
        Assert.Same(created, items[1].FirstElement("p"));
        Assert.Equal("ХВОСТ", created!.InnerText);
        Assert.Equal("Два.", items[2].FirstElement("p")!.InnerText);
    }

    [Fact]
    public void UndoSplit_MergesTailBackAndRemovesCreatedListItem()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>До ХВОСТ</p></li><li><p>Два.</p></li></ul></conbody></concept>");
        var ul = document.Root.FirstElement("conbody")!.FirstElement("ul")!;
        var head = ul.FirstElement("li")!.FirstElement("p")!;
        var tail = BlockOperations.SplitBlock(head, 3);
        Assert.NotNull(tail);

        BlockOperations.UndoSplit(head, tail!);

        var items = ul.ElementChildren().Where(n => n.Name == "li").ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal("До ХВОСТ", items[0].FirstElement("p")!.InnerText);
        Assert.Equal("Два.", items[1].FirstElement("p")!.InnerText);
    }
}
