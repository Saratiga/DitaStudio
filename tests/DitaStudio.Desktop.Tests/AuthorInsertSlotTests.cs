using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class AuthorInsertSlotTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml)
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
    public void Commands_BeforeAndAfter_InsertBlockAndInlineAtExactSlot_OneUndo()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);

        Assert.True(author.PlaceInsertPointBefore(second));
        var table = TableNodeBuilder.Build(new TableResult(1, 1, false, string.Empty));
        Assert.True(author.Surface.InsertBlock(table));
        Assert.Equal(new[] { "p", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(table, body.ElementChildren().ElementAt(1));
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);

        // Ссылка, ключ и картинка без текстового курсора получают p ровно в слоте.
        Assert.True(author.PlaceInsertPointAfter(table));
        var xref = DitaNode.Element("xref");
        xref.SetAttribute("href", "#c/target");
        Assert.True(author.Surface.InsertInlineNode(xref));
        var wrapper = body.ElementChildren().ElementAt(2);
        Assert.Equal("p", wrapper.Name);
        Assert.Same(xref, wrapper.ElementChildren().Single());
        Assert.Equal("p", body.ElementChildren().ElementAt(3).Name);

        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().First()));
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-name");
        Assert.True(author.Surface.InsertInlineNode(keyword));
        Assert.Same(keyword, body.ElementChildren().First().ElementChildren().Single());
        window.Close();
    }

    [AvaloniaFact]
    public void InlineObject_InListSlot_GetsAllowedListItem_NotParagraphAnchor()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li>Один.</li><li>Два.</li></ul></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ul = body.FirstElement("ul")!;
        var first = ul.ElementChildren().First();
        Assert.True(author.PlaceInsertPointAfter(first));

        var image = DitaNode.Element("image");
        image.SetAttribute("href", "../Рисунки/x.png");
        Assert.True(author.Surface.InsertUnnumberedImage(image));

        var inserted = ul.ElementChildren().ElementAt(1);
        Assert.Equal("li", inserted.Name);
        Assert.Same(image, inserted.ElementChildren().Single());
        Assert.Same(first, ul.ElementChildren().First()); // чужой пункт не дополнен
        window.Close();
    }

    [AvaloniaFact]
    public void TableCommand_AtBeforeSlot_DoesNotInsertAfterAnchor()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><note><p>В заметке.</p></note><p>После.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var after = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(after));

        var table = TableNodeBuilder.Build(new TableResult(2, 2, false, string.Empty));
        Assert.True(author.Surface.InsertBlock(table)); // так делает InsertViewModel.InsertTable
        Assert.Same(table, body.ElementChildren().ElementAt(1));
        Assert.Equal(new[] { "note", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public void Command_AtCellInsertPoint_StaysInsideEntry_NotAfterTable()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"1\"><tbody>" +
            "<row><entry><p>В ячейке.</p></entry></row></tbody></tgroup></table></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var table = body.FirstElement("table")!;
        var entry = table.Descendants().First(n => n.Name == "entry");
        var inside = entry.FirstElement("p")!;
        Assert.True(author.PlaceInsertPointBefore(inside));
        Assert.True(author.Surface.InsertElement("ul"));
        Assert.Equal("ul", entry.ElementChildren().First().Name);
        Assert.Same(inside, entry.ElementChildren().Last());
        Assert.Single(body.ElementChildren());
        Assert.Same(table, body.ElementChildren().Single());
        window.Close();
    }

    [AvaloniaFact]
    public void InlineObject_BeforeParagraphAnchor_CreatesNewBlockInsteadOfEditingAnchor()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        Assert.True(author.PlaceInsertPointBefore(first));

        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-name");
        Assert.True(author.Surface.InsertInlineNode(keyword));

        Assert.Equal(new[] { "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = body.ElementChildren().First();
        Assert.NotSame(first, wrapper);
        Assert.Same(keyword, wrapper.ElementChildren().Single());
        Assert.Equal("Первый.", first.InnerText);
        Assert.Empty(first.ElementChildren());
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void Figure_AtBeforeSlot_IsInsertedBeforeAnchor()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        var image = DitaNode.Element("image");
        image.SetAttribute("href", "x.png");
        Assert.True(author.Surface.InsertFigure(image));

        Assert.Equal(new[] { "p", "fig", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var figure = body.ElementChildren().ElementAt(1);
        Assert.Same(image, figure.FirstElement("image"));
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void Table_AtListItemSlot_GoesAfterTheList_NotInsideAnchorListItem()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li>Один.</li><li>Два.</li></ul><p>После.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ul = body.FirstElement("ul")!;
        var second = ul.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointAfter(second));

        var table = TableNodeBuilder.Build(new TableResult(1, 1, false, string.Empty));
        Assert.True(author.Surface.InsertBlock(table));

        Assert.Equal(new[] { "ul", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(table, body.ElementChildren().ElementAt(1));
        Assert.Equal(2, ul.ElementChildren().Count());
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertBlocks_AtBeforeSlot_InsertsAllInOrder_OneUndo()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        var one = DitaNode.Element("p");
        one.SetText("Один.");
        var two = DitaNode.Element("p");
        two.SetText("Два.");
        Assert.True(author.Surface.InsertBlocks(new[] { one, two }));

        Assert.Equal(new[] { "p", "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(one, body.ElementChildren().ElementAt(1));
        Assert.Same(two, body.ElementChildren().ElementAt(2));
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertBlock_WithNoPlace_ReturnsFalse_KeepsDocumentAndInsertPoint()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        Assert.True(author.PlaceInsertPointBefore(first));

        Assert.False(author.Surface.InsertBlock(DitaNode.Element("conbody")));

        Assert.Equal(new[] { "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(first, body.ElementChildren().Single());
        Assert.Empty(undo);
        Assert.NotNull(author.CurrentInsertPoint);
        window.Close();
    }
}
