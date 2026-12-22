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
    private const string SingleStepTask =
        "<task id=\"t\"><title>Т</title><taskbody><steps><step><cmd>Шаг.</cmd></step></steps></taskbody></task>";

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

    private static void AssertInNewStep(DitaNode steps, DitaNode originalStep, DitaNode inline)
    {
        Assert.Equal(2, steps.ElementChildren().Count());
        Assert.Same(originalStep, steps.ElementChildren().First());
        var inserted = steps.ElementChildren().ElementAt(1);
        Assert.Equal("step", inserted.Name);
        var cmd = Assert.Single(inserted.ElementChildren());
        Assert.Equal("cmd", cmd.Name);
        Assert.Same(inline, Assert.Single(cmd.ElementChildren()));
        Assert.Equal("Шаг.", originalStep.FirstElement("cmd")!.InnerText);
        Assert.Empty(originalStep.ElementChildren().Skip(1));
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

    [AvaloniaFact]
    public void PrepareFootnote_AtSlot_CreatesParagraphAtSlot()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        // Сноска остаётся в точном слоте: черновик готовится без правки, подтверждение создаёт абзац в слоте.
        var session = author.PrepareFootnote();
        Assert.NotNull(session);
        Assert.Equal(new[] { "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.NotNull(author.CurrentInsertPoint);
        Assert.Empty(undo);
        session!.Draft.Add(DitaNode.Text("Пояснение."));
        Assert.Null(session.Commit());

        Assert.Equal(new[] { "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = body.ElementChildren().ElementAt(1);
        Assert.NotSame(second, wrapper);
        var fn = wrapper.FirstElement("fn");
        Assert.NotNull(fn);
        Assert.Equal("Пояснение.", fn!.InnerText);
        Assert.Same(first, body.ElementChildren().First());
        Assert.Equal("Первый.", first.InnerText);
        Assert.Equal("Второй.", second.InnerText);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertElement_PhraseInDivSlot_WrapsInParagraphInsteadOfBareInline()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><div><p>Первый.</p></div></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var div = body.FirstElement("div")!;
        var anchor = div.FirstElement("p")!;
        Assert.True(author.PlaceInsertPointBefore(anchor));

        Assert.True(author.Surface.InsertElement("keyword"));

        Assert.Equal(new[] { "p", "p" }, div.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = div.ElementChildren().First();
        Assert.NotSame(anchor, wrapper);
        var keyword = wrapper.FirstElement("keyword");
        Assert.NotNull(keyword);
        Assert.NotEmpty(keyword!.InnerText);
        Assert.Same(anchor, div.ElementChildren().Last());
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertBulletList_AtSlotAfterListItem_CreatesListAfterList_NotNestedInAnchor()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li>Один.</li><li>Два.</li></ul><p>После.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ul = body.FirstElement("ul")!;
        var first = ul.ElementChildren().First();
        Assert.True(author.PlaceInsertPointAfter(first));

        Assert.True(author.Surface.InsertBulletList());

        Assert.Equal(new[] { "ul", "ul", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(ul, body.ElementChildren().First());
        Assert.Equal(2, ul.ElementChildren().Count());
        Assert.Empty(first.ElementChildren());
        var inserted = body.ElementChildren().ElementAt(1);
        Assert.Equal("ul", inserted.Name);
        Assert.Single(inserted.ElementChildren());
        Assert.Equal("li", inserted.ElementChildren().Single().Name);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertBulletList_AtStepSlot_NoPlace_ReturnsFalse_NoUndo()
    {
        var (window, author, document, undo) = Show(
            "<task id=\"t\"><title>Т</title><taskbody><steps><step><cmd>Шаг.</cmd></step></steps></taskbody></task>");
        var taskbody = document.Root.FirstElement("taskbody")!;
        var steps = taskbody.FirstElement("steps")!;
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));

        Assert.False(author.Surface.InsertBulletList());

        Assert.Empty(undo);
        Assert.Equal(new[] { "steps" }, taskbody.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Same(steps, taskbody.ElementChildren().Single());
        Assert.Same(step, steps.ElementChildren().Single());
        Assert.Equal("Шаг.", step.FirstElement("cmd")!.InnerText);
        Assert.NotNull(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertInlineElement_EquationAtSlot_CreatesParagraphAtSlot_NotAnchorEditor()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        Assert.True(author.Surface.InsertInlineElement(DitaNode.Element("equation-inline"), "Место для уравнения"));

        Assert.Equal(new[] { "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = body.ElementChildren().ElementAt(1);
        Assert.NotSame(second, wrapper);
        var inline = wrapper.FirstElement("equation-inline");
        Assert.NotNull(inline);
        Assert.Equal("Место для уравнения", inline!.InnerText);
        Assert.Null(first.FirstElement("equation-inline"));
        Assert.Null(second.FirstElement("equation-inline"));
        Assert.Same(first, body.ElementChildren().First());
        Assert.Same(second, body.ElementChildren().Last());
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertInlineFragment_EquationAtSlot_CreatesParagraphAtSlot_NotAnchorEditor()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        var equation = Equations.Build("circle")!;
        Assert.True(author.Surface.InsertInlineFragment(equation));

        Assert.Equal(new[] { "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = body.ElementChildren().ElementAt(1);
        Assert.NotSame(second, wrapper);
        Assert.Same(equation, wrapper.ElementChildren().Single());
        Assert.Null(first.FirstElement("equation-inline"));
        Assert.Null(second.FirstElement("equation-inline"));
        Assert.Same(first, body.ElementChildren().First());
        Assert.Same(second, body.ElementChildren().Last());
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertUnnumberedImage_AtStepSlot_CreatesStepWithImageInCmd()
    {
        var (window, author, document, undo) = Show(SingleStepTask);
        var taskbody = document.Root.FirstElement("taskbody")!;
        var steps = taskbody.FirstElement("steps")!;
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "x.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));

        AssertInNewStep(steps, step, image);
        Assert.Single(undo);
        Assert.Same(steps, taskbody.ElementChildren().Single());
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InlineNodes_AtStepSlot_CreateNewStepWithEditableCmd()
    {
        var cases = new (string Name, Action<DitaNode> Configure)[]
        {
            ("xref", node => node.SetAttribute("href", "#c/target")),
            ("keyword", node => node.SetAttribute("keyref", "product-name")),
            ("image", node => node.SetAttribute("href", "x.png"))
        };

        foreach (var (name, configure) in cases)
        {
            var (window, author, document, undo) = Show(SingleStepTask);
            var steps = document.Root.Descendants().First(n => n.Name == "steps");
            var step = steps.FirstElement("step")!;
            Assert.True(author.PlaceInsertPointAfter(step));
            var inline = DitaNode.Element(name);
            configure(inline);

            Assert.True(author.Surface.InsertInlineNode(inline));

            AssertInNewStep(steps, step, inline);
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void NumberedImage_AtStepSlot_FallsBackToInlineImageInNewStepCmd()
    {
        var (window, author, document, undo) = Show(SingleStepTask);
        var steps = document.Root.Descendants().First(n => n.Name == "steps");
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));
        var figureImage = DitaNode.Element("image");
        figureImage.SetAttribute("href", "x.png");
        var fallbackImage = DitaNode.Element("image");
        fallbackImage.SetAttribute("href", "x.png");
        fallbackImage.SetAttribute("placement", "break");

        Assert.False(author.Surface.InsertFigure(figureImage));
        Assert.Empty(undo);
        Assert.NotNull(author.CurrentInsertPoint);
        Assert.True(author.Surface.InsertInlineNode(fallbackImage));

        AssertInNewStep(steps, step, fallbackImage);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void PrepareFootnote_AtStepSlot_CreatesItInNewStepCmd()
    {
        var (window, author, document, undo) = Show(SingleStepTask);
        var steps = document.Root.Descendants().First(n => n.Name == "steps");
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));

        var session = author.PrepareFootnote();
        Assert.NotNull(session);
        session!.Draft.Add(DitaNode.Text("Пояснение."));
        Assert.Null(session.Commit());

        var inserted = steps.ElementChildren().ElementAt(1);
        Assert.Equal("step", inserted.Name);
        var cmd = Assert.Single(inserted.ElementChildren());
        Assert.Equal("cmd", cmd.Name);
        var fn = Assert.Single(cmd.ElementChildren());
        Assert.Equal("fn", fn.Name);
        Assert.Equal("Пояснение.", fn.InnerText);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertInlineEquation_AtStepSlot_CreatesItInNewStepCmd()
    {
        var (window, author, document, undo) = Show(SingleStepTask);
        var steps = document.Root.Descendants().First(n => n.Name == "steps");
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));
        var equation = DitaNode.Element("equation-inline");

        Assert.True(author.Surface.InsertInlineElement(equation, "Место для уравнения"));

        AssertInNewStep(steps, step, equation);
        Assert.Equal("Место для уравнения", equation.InnerText);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertBuiltInEquation_AtStepSlot_CreatesItInNewStepCmd()
    {
        var (window, author, document, undo) = Show(SingleStepTask);
        var steps = document.Root.Descendants().First(n => n.Name == "steps");
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));
        var equation = Equations.Build("circle")!;

        Assert.True(author.Surface.InsertInlineFragment(equation));

        AssertInNewStep(steps, step, equation);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertEquationBlock_AtStepSlot_CreatesStepWithNestedEquation()
    {
        var (window, author, document, undo) = Show(SingleStepTask);
        var steps = document.Root.Descendants().First(n => n.Name == "steps");
        var step = steps.FirstElement("step")!;
        Assert.True(author.PlaceInsertPointAfter(step));

        Assert.True(author.Surface.InsertElement("equation-block"));

        Assert.Equal(2, steps.ElementChildren().Count());
        Assert.Same(step, steps.ElementChildren().First());
        var inserted = steps.ElementChildren().ElementAt(1);
        Assert.Equal("step", inserted.Name);
        Assert.Equal(new[] { "cmd", "info" }, inserted.ElementChildren().Select(n => n.Name).ToArray());
        var info = inserted.FirstElement("info")!;
        var equation = Assert.Single(info.ElementChildren());
        Assert.Equal("equation-block", equation.Name);
        Assert.Equal("Шаг.", step.FirstElement("cmd")!.InnerText);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertUnnumberedImage_AtDlEntrySlot_ClimbsAfterDefinitionList()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><dl><dlentry><dt>Термин.</dt><dd>Определение.</dd></dlentry>" +
            "<dlentry><dt>Второй.</dt><dd>Второе.</dd></dlentry></dl><p>После.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var dl = body.FirstElement("dl")!;
        var firstEntry = dl.ElementChildren().First();
        Assert.True(author.PlaceInsertPointAfter(firstEntry));
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "x.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));

        Assert.Equal(new[] { "dl", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = body.ElementChildren().ElementAt(1);
        Assert.Equal("p", wrapper.Name);
        Assert.Same(image, wrapper.ElementChildren().Single());
        Assert.Equal(2, dl.ElementChildren().Count());
        Assert.Same(firstEntry, dl.ElementChildren().First());
        Assert.Null(dl.DescendantsAndSelf().FirstOrDefault(n => n.Name == "image"));
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }
}
