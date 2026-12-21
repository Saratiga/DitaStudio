using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class ClipboardInsertionTests
{
    private const string TwoParagraphs =
        "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>";

    private const string Png1x1Base64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml, string? projectRoot = null)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        if (projectRoot is not null)
        {
            author.Project = new DitaProject(projectRoot);
            document.FilePath = Path.Combine(projectRoot, "topic.dita");
        }

        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    [AvaloniaFact]
    public async Task HtmlTableAndLink_AtBeforeSlot_ReplaceTheSamePlace()
    {
        var (window, author, document, undo) = Show(TwoParagraphs);
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);

        Assert.True(author.PlaceInsertPointBefore(second));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: "<table><tr><td>A</td></tr></table>")));
        Assert.Equal("table", body.ElementChildren().ElementAt(1).Name);
        Assert.Equal("Второй.", body.ElementChildren().ElementAt(2).InnerText);
        Assert.Single(undo);

        Assert.True(author.PlaceInsertPointBefore(second));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: "<p><a href=\"https://example.com\">Сайт</a></p>")));
        var linkParagraph = body.ElementChildren().ElementAt(2);
        Assert.Equal("p", linkParagraph.Name);
        var xref = Assert.Single(linkParagraph.Descendants(), n => n.Name == "xref");
        Assert.Equal("https://example.com", xref.GetAttribute("href"));
        Assert.Equal(2, undo.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Tsv_DitaBlocks_PlainText_AtAfterSlot_UseTheSameClassifierOrder()
    {
        var (window, author, document, undo) = Show(TwoParagraphs);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();

        Assert.True(author.PlaceInsertPointAfter(first));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: "A\tB\r\nC\tD")));
        Assert.Equal("table", body.ElementChildren().ElementAt(1).Name);
        Assert.Single(undo);

        var blocks = "<note><p>Заметка.</p></note>";
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: blocks, OwnBlocks: blocks)));
        Assert.Equal("note", body.ElementChildren().ElementAt(1).Name);
        Assert.Equal(2, undo.Count);

        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().Last()));
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: "Новый текст.")));
        var wrapper = body.ElementChildren().ElementAt(body.ElementChildren().Count() - 2);
        Assert.Equal("p", wrapper.Name);
        Assert.Equal("Новый текст.", wrapper.InnerText);
        Assert.Equal(3, undo.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlV_AtInsertPoint_ReadsTheSystemClipboardAndInsertsABlock()
    {
        var (window, author, document, _) = Show(TwoParagraphs);
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("A\tB\r\nC\tD");
        window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        for (var i = 0; i < 40 && !body.ElementChildren().Any(n => n.Name == "table"); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal("table", body.ElementChildren().ElementAt(1).Name);
        Assert.Equal(new[] { "p", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task OtherEditorFormats_DoNotFallBackToRawText_AtInsertSlot()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        Assert.False(await author.PastePayloadAsync(new ClipboardPayload(HasImage: true, Text: "OBJ")));
        Assert.Single(body.ElementChildren());
        Assert.NotNull(author.CurrentInsertPoint); // отказ не потребляет черту
        window.Close();
    }

    [AvaloniaFact]
    public async Task HasImageWithoutBytes_RefusesWithMessage_LeavesDocumentUndoAndSlot()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
        var before = XmlSerializer.ToXml(document.Root);
        var status = new List<string>();
        author.StatusRequested += (_, message) => status.Add(message);

        Assert.False(await author.PastePayloadAsync(new ClipboardPayload(HasImage: true, Text: "OBJ")));

        Assert.Equal(before, XmlSerializer.ToXml(document.Root));
        Assert.Empty(undo);
        Assert.NotNull(author.CurrentInsertPoint);
        Assert.Contains("вставить нельзя", status[^1]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HtmlWithImage_InParagraph_AtSlot_CreatesParagraphWithImage_OneUndo()
    {
        var (window, author, document, undo) = Show(TwoParagraphs);
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(
            Html: "<p>Текст <img src=\"pic.png\" alt=\"Схема\"> конец</p>")));

        var inserted = body.ElementChildren().ElementAt(1);
        Assert.Equal("p", inserted.Name);
        Assert.Same(second, body.ElementChildren().ElementAt(2));
        var image = Assert.Single(inserted.Descendants(), n => n.Name == "image");
        Assert.Equal("pic.png", image.GetAttribute("href"));
        Assert.Contains("Текст", inserted.InnerText);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ImageBytes_AtSlot_CreatesUnnumberedImageBlock_WithFileAndOneUndo()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var second = body.ElementChildren().ElementAt(1);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointBefore(second));
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

            Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Image: png)));

            var wrapper = body.ElementChildren().ElementAt(1);
            Assert.Equal("p", wrapper.Name);
            var image = Assert.Single(wrapper.ElementChildren());
            Assert.Equal("image", image.Name);
            var href = image.GetAttribute("href")!;
            Assert.StartsWith(AuthorView.ImagesFolder + "/", href);
            var file = Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file));
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories)));
            Assert.Same(second, body.ElementChildren().ElementAt(2));
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            Assert.Contains("Картинка вставлена", status[^1]);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task DitaBlocks_BeforeSlot_KeepDirection_AndMakeIdsUnique_OneUndo()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p>" +
            "<note id=\"n\"><p>Первая заметка.</p></note><p>Последний.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var last = body.ElementChildren().Last();
        var status = new List<string>();
        author.StatusRequested += (_, message) => status.Add(message);
        Assert.True(author.PlaceInsertPointBefore(last));
        var blocks = "<note id=\"n\"><p>Вторая заметка.</p></note>";

        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: blocks, OwnBlocks: blocks)));

        Assert.Equal(new[] { "p", "note", "note", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var inserted = body.ElementChildren().ElementAt(2);
        Assert.Equal("n-копия", inserted.GetAttribute("id"));
        Assert.Equal("Вторая заметка.", inserted.InnerText);
        Assert.Same(last, body.ElementChildren().ElementAt(3));
        Assert.Single(undo);
        Assert.Contains("повторяющихся id заменено: 1", status[^1]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TsvTable_WhenConstrainedCatalogRejects_RefusesAtomically_WithMessage()
    {
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p|ul)*",
                new Dictionary<string, AttributeDef>(), "Тело: абзацы и списки")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            var before = XmlSerializer.ToXml(document.Root);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointAfter(first));

            Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Text: "A\tB\r\nC\tD")));

            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Single(body.ElementChildren());
            Assert.Empty(undo);
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.Contains("вставить нельзя", status[^1]);
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    [AvaloniaFact]
    public async Task HtmlTable_WhenConstrainedCatalogRejects_RefusesAtomically_WithMessage()
    {
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p|ul)*",
                new Dictionary<string, AttributeDef>(), "Тело: абзацы и списки")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            var before = XmlSerializer.ToXml(document.Root);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointAfter(first));

            Assert.False(await author.PastePayloadAsync(new ClipboardPayload(
                Html: "<table><tr><td>A</td></tr></table>")));

            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Single(body.ElementChildren());
            Assert.Empty(undo);
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.Contains("вставить нельзя", status[^1]);
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    [AvaloniaFact]
    public async Task PlainText_WhenOnlyNonTextBlockFitsSlot_RefusesAtomically_WithMessage()
    {
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p, fig)",
                new Dictionary<string, AttributeDef>(), "Тело: абзац, затем рисунок")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            var before = XmlSerializer.ToXml(document.Root);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointAfter(first));

            Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Text: "Новый текст.")));

            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Equal(new[] { "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
            Assert.Empty(undo);
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.Contains("вставить нельзя", status[^1]);
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    [AvaloniaFact]
    public async Task WhitespaceOnlyText_AtSlot_IsNoOp_KeepsDocumentUndoAndSlot()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var before = XmlSerializer.ToXml(document.Root);
        Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));

        Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Text: "   ")));

        Assert.Equal(before, XmlSerializer.ToXml(document.Root));
        Assert.Single(body.ElementChildren());
        Assert.Empty(undo);
        Assert.NotNull(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void PasteAsTable_IntoTextOnlyCell_KeepsCellTextBeforeTable()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"1\"><tbody>" +
            "<row><entry>Текст ячейки</entry></row></tbody></tgroup></table></conbody></concept>");
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        author.CurrentNode = entry;

        Assert.True(author.Surface.PasteAsTable("A\tB\r\nC\tD"));

        Assert.Equal("Текст ячейки", entry.Children.First().Value);
        var table = Assert.Single(entry.ElementChildren());
        Assert.Equal("table", table.Name);
        Assert.Same(table, entry.Children.Last());
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task PlainText_AtStepSlot_CreatesStepWithCommandText_OneUndo()
    {
        var (window, author, document, undo) = Show(
            "<task id=\"t\"><title>Т</title><taskbody><steps><step><cmd>Первый шаг.</cmd></step></steps></taskbody></task>");
        var steps = document.Root.Descendants().First(n => n.Name == "steps");
        var first = steps.ElementChildren().First();
        Assert.True(author.PlaceInsertPointAfter(first));

        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: "Второй шаг.")));

        var created = steps.ElementChildren().ElementAt(1);
        Assert.Equal("step", created.Name);
        var cmd = Assert.Single(created.ElementChildren(), n => n.Name == "cmd");
        Assert.Equal("Второй шаг.", cmd.InnerText);
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HtmlMultipleBlocks_BeforeSlot_KeepOrder_AreSelected_OneUndo()
    {
        var (window, author, document, undo) = Show(TwoParagraphs);
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(author.PlaceInsertPointBefore(second));

        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Html: "<p>А.</p><p><b>Б.</b></p>")));

        Assert.Equal(new[] { "p", "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        Assert.Equal(new[] { "А.", "Б." }, body.ElementChildren().Skip(1).Take(2).Select(n => n.InnerText).ToArray());
        Assert.Same(second, body.ElementChildren().ElementAt(3));
        Assert.Equal(new[] { "А.", "Б." }, author.SelectedBlocks.Select(n => n.InnerText).ToArray());
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public async Task OwnSingleCellTable_AtSlot_UsesRememberedRowsAndKeepsRichContent()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\" colnum=\"1\"/><colspec colname=\"c2\" colnum=\"2\"/><tbody>" +
            "<row><entry><p><b>Жирный</b> текст</p></entry><entry>Два</entry></row></tbody></tgroup></table>" +
            "<p>Последний.</p></conbody></concept>");
        try
        {
            var body = document.Root.FirstElement("conbody")!;
            var originalTable = body.FirstElement("table")!;
            Assert.True(author.SelectCellRange(originalTable, new CellRange(0, 0, 0, 0)));
            var copied = author.Surface.CopySelectedCells(cut: false);
            Assert.NotNull(copied);
            Assert.Equal("Жирный текст", copied);
            author.ClearCellSelection();
            var first = body.ElementChildren().First();
            Assert.True(author.PlaceInsertPointAfter(first));

            Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: copied, OwnTable: copied)));

            Assert.Equal(new[] { "p", "table", "table", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
            var created = body.ElementChildren().ElementAt(1);
            Assert.NotSame(originalTable, created);
            Assert.Same(originalTable, body.ElementChildren().ElementAt(2));
            var pastedCell = Assert.Single(created.Descendants(), n => n.Name == "entry");
            Assert.Equal("Жирный текст", pastedCell.InnerText);
            Assert.Contains(pastedCell.Descendants(), n => n.Name == "p");
            Assert.Contains(pastedCell.Descendants(), n => n.Name == "b" && n.InnerText == "Жирный");
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            window.Close();
        }
        finally
        {
            TableClipboard.LastCopied = null;
        }
    }

    [AvaloniaFact]
    public async Task OwnMultiCellRows_WithoutTabsInText_AtSlot_PreserveRichRows()
    {
        var richParagraph = DitaNode.Element("p");
        var bold = DitaNode.Element("b");
        bold.Add(DitaNode.Text("Жирный"));
        richParagraph.Add(bold);
        richParagraph.Add(DitaNode.Text(" текст"));
        var rows = new List<IReadOnlyList<PastedCell>>
        {
            new List<PastedCell>
            {
                new("Жирный текст", new[] { richParagraph }),
                new("Вторая ячейка")
            },
            new List<PastedCell>
            {
                new("Третья ячейка"),
                new("Четвёртая ячейка")
            }
        };
        const string text = "ячейки без табуляций";
        TableClipboard.LastCopied = new CopiedCells(rows, text);
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs);
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            Assert.True(author.PlaceInsertPointAfter(first));

            Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: text, OwnTable: text)));

            var created = body.ElementChildren().ElementAt(1);
            Assert.Equal("table", created.Name);
            var pastedRows = created.Descendants().Where(n => n.Name == "row").ToList();
            Assert.Equal(2, pastedRows.Count);
            var entries = pastedRows.Select(r => r.ElementChildren().ToList()).ToList();
            Assert.Equal("Жирный текст", entries[0][0].InnerText);
            Assert.Equal("Вторая ячейка", entries[0][1].InnerText);
            Assert.Equal("Третья ячейка", entries[1][0].InnerText);
            Assert.Equal("Четвёртая ячейка", entries[1][1].InnerText);
            Assert.Contains(entries[0][0].Descendants(), n => n.Name == "b" && n.InnerText == "Жирный");
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            window.Close();
        }
        finally
        {
            TableClipboard.LastCopied = null;
        }
    }

    [AvaloniaFact]
    public async Task OwnTable_WithoutRememberedRows_StillPastesOneCellAtSlot()
    {
        TableClipboard.LastCopied = null;
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs);
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            Assert.True(author.PlaceInsertPointAfter(first));
            const string text = "Одна ячейка";

            Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: text, OwnTable: text)));

            var created = body.ElementChildren().ElementAt(1);
            Assert.Equal("table", created.Name);
            var cell = Assert.Single(created.Descendants(), n => n.Name == "entry");
            Assert.Equal(text, cell.InnerText);
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            window.Close();
        }
        finally
        {
            TableClipboard.LastCopied = null;
        }
    }

    [AvaloniaFact]
    public async Task CtrlV_SingleCellCopy_AtSlot_PastesOwnTableWithFormatting()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\" colnum=\"1\"/><colspec colname=\"c2\" colnum=\"2\"/><tbody>" +
            "<row><entry><p><b>Жирный</b> текст</p></entry><entry>Два</entry></row></tbody></tgroup></table>" +
            "<p>Последний.</p></conbody></concept>");
        try
        {
            var body = document.Root.FirstElement("conbody")!;
            var originalTable = body.FirstElement("table")!;
            Assert.True(author.SelectCellRange(originalTable, new CellRange(0, 0, 0, 0)));
            var copied = author.Surface.CopySelectedCells(cut: false);
            Assert.NotNull(copied);
            author.ClearCellSelection();
            Assert.True(author.PlaceInsertPointAfter(body.ElementChildren().First()));
            var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
            await clipboard.SetTextAsync(copied!);

            window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
            for (var i = 0; i < 40 && body.ElementChildren().Count() == 3; i++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal(4, body.ElementChildren().Count());
            var created = body.ElementChildren().ElementAt(1);
            Assert.Equal("table", created.Name);
            Assert.Same(originalTable, body.ElementChildren().ElementAt(2));
            var cell = Assert.Single(created.Descendants(), n => n.Name == "entry");
            Assert.Equal("Жирный текст", cell.InnerText);
            Assert.Contains(cell.Descendants(), n => n.Name == "b" && n.InnerText == "Жирный");
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            window.Close();
        }
        finally
        {
            TableClipboard.LastCopied = null;
        }
    }

    [AvaloniaFact]
    public async Task RefusedHtmlWithDataImage_LeavesExistingMediaUnchanged()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        var media = Path.Combine(root, AuthorView.ImagesFolder);
        Directory.CreateDirectory(media);
        var keep = Path.Combine(media, "keep.png");
        var keepBytes = new byte[] { 1, 2, 3, 4 };
        File.WriteAllBytes(keep, keepBytes);
        var keepTime = File.GetLastWriteTimeUtc(keep);
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p|ul)*",
                new Dictionary<string, AttributeDef>(), "Тело: абзацы и списки")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>", root);
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            var before = XmlSerializer.ToXml(document.Root);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointAfter(first));
            var png = Convert.ToBase64String(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
            var html = $"<p>Картинка <img src=\"data:image/png;base64,{png}\"></p><table><tr><td>A</td></tr></table>";

            Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Html: html)));

            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Single(body.ElementChildren());
            Assert.Empty(undo);
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.Contains("вставить нельзя", status[^1]);
            Assert.Equal(keepBytes, File.ReadAllBytes(keep));
            Assert.Equal(keepTime, File.GetLastWriteTimeUtc(keep));
            Assert.Equal(new[] { keep }, Directory.GetFiles(media, "*", SearchOption.AllDirectories));
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task DirectImageAtStepSlot_WritesOneFileAndCreatesStepWithImage()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, undo) = Show(
                "<task id=\"t\"><title>Т</title><taskbody><steps><step><cmd>Первый шаг.</cmd></step></steps></taskbody></task>", root);
            var steps = document.Root.Descendants().First(n => n.Name == "steps");
            var first = steps.ElementChildren().First();
            Assert.True(author.PlaceInsertPointAfter(first));
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

            Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Image: png)));

            Assert.Equal(2, steps.ElementChildren().Count());
            Assert.Same(first, steps.ElementChildren().First());
            var inserted = steps.ElementChildren().ElementAt(1);
            Assert.Equal("step", inserted.Name);
            var cmd = Assert.Single(inserted.ElementChildren());
            Assert.Equal("cmd", cmd.Name);
            var image = Assert.Single(cmd.ElementChildren());
            Assert.Equal("image", image.Name);
            var href = image.GetAttribute("href")!;
            Assert.StartsWith(AuthorView.ImagesFolder + "/", href);
            var file = Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file));
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories)));
            Assert.Equal("Первый шаг.", first.FirstElement("cmd")!.InnerText);
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task RefusedDirectImageAtInvalidSlot_LeavesNoMediaFolderOrFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p, fig)",
                new Dictionary<string, AttributeDef>(), "Тело: абзац, затем рисунок")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>", root);
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            var before = XmlSerializer.ToXml(document.Root);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointAfter(first));
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

            Assert.False(await author.PastePayloadAsync(new ClipboardPayload(Image: png)));

            Assert.False(Directory.Exists(Path.Combine(root, AuthorView.ImagesFolder)));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Empty(undo);
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.Contains("вставить нельзя", status[^1]);
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task HtmlDataUriImage_AtSlot_WritesExactlyOneFileAndInsertsImage()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var second = body.ElementChildren().ElementAt(1);
            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            Assert.True(author.PlaceInsertPointBefore(second));
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
            var html = $"<p>Текст <img src=\"data:image/png;base64,{Convert.ToBase64String(png)}\"> конец</p>";

            Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Html: html)));

            var inserted = body.ElementChildren().ElementAt(1);
            Assert.Equal("p", inserted.Name);
            Assert.Same(second, body.ElementChildren().ElementAt(2));
            var image = Assert.Single(inserted.Descendants(), n => n.Name == "image");
            var href = image.GetAttribute("href")!;
            Assert.StartsWith(AuthorView.ImagesFolder + "/", href);
            var files = Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories);
            var file = Assert.Single(files);
            Assert.Equal(Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar)), file);
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Single(undo);
            Assert.Null(author.CurrentInsertPoint);
            Assert.Contains("Вставлено блоков: 1", status[^1]);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task SlotHtml_PostInsertionNotificationThrows_KeepsInsertedImageFileAndDocumentConsistent()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var second = body.ElementChildren().ElementAt(1);
            Assert.True(author.PlaceInsertPointBefore(second));
            author.DocumentModified += (_, _) => throw new InvalidOperationException("ui boom");
            var png = Convert.FromBase64String(Png1x1Base64);
            var html = $"<p>Текст <img src=\"data:image/png;base64,{Convert.ToBase64String(png)}\"></p>";

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => author.PastePayloadAsync(new ClipboardPayload(Html: html)));

            Assert.Equal("ui boom", ex.Message);
            var inserted = body.ElementChildren().ElementAt(1);
            Assert.Equal("p", inserted.Name);
            Assert.Same(second, body.ElementChildren().ElementAt(2));
            var image = Assert.Single(inserted.Descendants(), n => n.Name == "image");
            var href = image.GetAttribute("href")!;
            var file = Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file));
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories)));
            Assert.Null(author.CurrentInsertPoint);
            Assert.Single(undo);
            AssertImageHrefsExist(document, root);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task PasteImage_WhenBeforeStructuralEditThrows_RollsBackFileAndRethrows()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, _) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var second = body.ElementChildren().ElementAt(1);
            Assert.True(author.PlaceInsertPointBefore(second));
            var before = XmlSerializer.ToXml(document.Root);
            author.BeforeStructuralEdit += (_, _) => throw new InvalidOperationException("undo boom");
            var png = Convert.FromBase64String(Png1x1Base64);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => author.PastePayloadAsync(new ClipboardPayload(Image: png)));

            Assert.Equal("undo boom", ex.Message);
            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.DoesNotContain(body.Descendants(), n => n.Name == "image");
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.False(Directory.Exists(Path.Combine(root, AuthorView.ImagesFolder)));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task PasteImage_PostInsertionNotificationThrows_KeepsFileAndInsertedImage()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var second = body.ElementChildren().ElementAt(1);
            Assert.True(author.PlaceInsertPointBefore(second));
            author.DocumentModified += (_, _) => throw new InvalidOperationException("ui boom");
            var png = Convert.FromBase64String(Png1x1Base64);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => author.PastePayloadAsync(new ClipboardPayload(Image: png)));

            Assert.Equal("ui boom", ex.Message);
            var inserted = body.ElementChildren().ElementAt(1);
            Assert.Equal("p", inserted.Name);
            var image = Assert.Single(inserted.ElementChildren());
            Assert.Equal("image", image.Name);
            var href = image.GetAttribute("href")!;
            var file = Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file));
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories)));
            Assert.Same(second, body.ElementChildren().ElementAt(2));
            Assert.Null(author.CurrentInsertPoint);
            Assert.Single(undo);
            AssertImageHrefsExist(document, root);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public void LegacyCaretHtml_WhenBeforeStructuralEditThrows_RollsBackImageFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, _) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>", root);
            var paragraph = document.Root.Descendants().First(n => n.Name == "p");
            author.EditorFor(paragraph)!.FocusEditor("Начало.".Length);
            Dispatcher.UIThread.RunJobs();
            var before = XmlSerializer.ToXml(document.Root);
            author.BeforeStructuralEdit += (_, _) => throw new InvalidOperationException("undo boom");
            var html = $"<p><img src=\"data:image/png;base64,{Png1x1Base64}\"></p>";

            var ex = Assert.Throws<InvalidOperationException>(() => author.PasteHtml(html));

            Assert.Equal("undo boom", ex.Message);
            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.DoesNotContain(paragraph.Descendants(), n => n.Name == "image");
            Assert.False(Directory.Exists(Path.Combine(root, AuthorView.ImagesFolder)));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public void LegacyCaretHtml_PostInsertionNotificationThrows_KeepsInsertedImageFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, _) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>", root);
            var paragraph = document.Root.Descendants().First(n => n.Name == "p");
            author.EditorFor(paragraph)!.FocusEditor("Начало.".Length);
            Dispatcher.UIThread.RunJobs();
            author.DocumentModified += (_, _) => throw new InvalidOperationException("ui boom");
            var png = Convert.FromBase64String(Png1x1Base64);
            var html = $"<p><img src=\"data:image/png;base64,{Png1x1Base64}\"></p>";

            var ex = Assert.Throws<InvalidOperationException>(() => author.PasteHtml(html));

            Assert.Equal("ui boom", ex.Message);
            author.FlushPendingEdits();
            var image = Assert.Single(paragraph.Descendants(), n => n.Name == "image");
            var href = image.GetAttribute("href")!;
            var file = Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file));
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories)));
            AssertImageHrefsExist(document, root);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public void LegacyCaretHtml_RefusalWithDataAndLocalImages_LeavesNoFiles()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        var root = Path.Combine(baseDir, "project");
        var sourceDir = Path.Combine(baseDir, "source");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(sourceDir);
        var source = Path.Combine(sourceDir, "source.png");
        var png = Convert.FromBase64String(Png1x1Base64);
        File.WriteAllBytes(source, png);
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("stentry", "- topic/stentry ", DisplayKind.Table, "(#PCDATA)*",
                new Dictionary<string, AttributeDef>(), "Ячейка только с текстом")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><simpletable><strow><stentry>Клетка</stentry></strow></simpletable></conbody></concept>",
                root);
            var cell = document.Root.Descendants().First(n => n.Name == "stentry");
            author.EditorFor(cell)!.FocusEditor(0);
            Dispatcher.UIThread.RunJobs();
            var before = XmlSerializer.ToXml(document.Root);
            var html = $"<p>Текст <img src=\"data:image/png;base64,{Png1x1Base64}\"><img src=\"{new Uri(source).AbsoluteUri}\"></p>";

            Assert.False(author.PasteHtml(html));

            author.FlushPendingEdits();
            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Empty(undo);
            Assert.False(Directory.Exists(Path.Combine(root, AuthorView.ImagesFolder)));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            Assert.Equal(png, File.ReadAllBytes(source));
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
            try
            {
                Directory.Delete(baseDir, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public void LegacyBlockHtml_RefusalWithDataImage_LeavesNoFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("conbody", "- topic/body concept/conbody ", DisplayKind.Container, "(p|ul)*",
                new Dictionary<string, AttributeDef>(), "Тело: абзацы и списки")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p></conbody></concept>", root);
            var body = document.Root.FirstElement("conbody")!;
            author.CurrentNode = body.ElementChildren().First();
            var before = XmlSerializer.ToXml(document.Root);
            var html = $"<p>Картинка <img src=\"data:image/png;base64,{Png1x1Base64}\"></p><table><tr><td>A</td></tr></table>";

            Assert.False(author.PasteHtml(html));

            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Empty(undo);
            Assert.False(Directory.Exists(Path.Combine(root, AuthorView.ImagesFolder)));
            Assert.Empty(Directory.GetFileSystemEntries(root));
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public async Task SlotHtml_MultipleImages_WhenBeforeStructuralEditThrows_RollsBackAllNewMedia_KeepsSentinel()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        var media = Path.Combine(root, AuthorView.ImagesFolder);
        Directory.CreateDirectory(media);
        var keep = Path.Combine(media, "keep.png");
        var keepBytes = new byte[] { 1, 2, 3, 4 };
        File.WriteAllBytes(keep, keepBytes);
        var keepTime = File.GetLastWriteTimeUtc(keep);
        try
        {
            var (window, author, document, _) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var second = body.ElementChildren().ElementAt(1);
            Assert.True(author.PlaceInsertPointBefore(second));
            var before = XmlSerializer.ToXml(document.Root);
            author.BeforeStructuralEdit += (_, _) => throw new InvalidOperationException("undo boom");
            var html = $"<p>Один <img src=\"data:image/png;base64,{Png1x1Base64}\"></p>" +
                       $"<p>Два <img src=\"data:image/png;base64,{Png1x1Base64}\"></p>";

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                () => author.PastePayloadAsync(new ClipboardPayload(Html: html)));

            Assert.Equal("undo boom", ex.Message);
            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.NotNull(author.CurrentInsertPoint);
            Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "image");
            Assert.Equal(new[] { keep }, Directory.GetFiles(media, "*", SearchOption.AllDirectories));
            Assert.Equal(keepBytes, File.ReadAllBytes(keep));
            Assert.Equal(keepTime, File.GetLastWriteTimeUtc(keep));
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    [AvaloniaFact]
    public void LegacyBlockHtml_PostInsertionNotificationThrows_KeepsInsertedImageFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioClipboard", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (window, author, document, undo) = Show(TwoParagraphs, root);
            var body = document.Root.FirstElement("conbody")!;
            var first = body.ElementChildren().First();
            var second = body.ElementChildren().ElementAt(1);
            author.CurrentNode = first;
            author.DocumentModified += (_, _) => throw new InvalidOperationException("ui boom");
            var png = Convert.FromBase64String(Png1x1Base64);
            var html = $"<p><img src=\"data:image/png;base64,{Png1x1Base64}\"></p>";

            var ex = Assert.Throws<InvalidOperationException>(() => author.PasteHtml(html));

            Assert.Equal("ui boom", ex.Message);
            var inserted = body.ElementChildren().ElementAt(1);
            Assert.Equal("p", inserted.Name);
            Assert.Same(second, body.ElementChildren().ElementAt(2));
            var image = Assert.Single(inserted.ElementChildren());
            Assert.Equal("image", image.Name);
            var href = image.GetAttribute("href")!;
            var file = Path.Combine(root, href.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file));
            Assert.Equal(png, File.ReadAllBytes(file));
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.Combine(root, AuthorView.ImagesFolder), "*", SearchOption.AllDirectories)));
            Assert.Single(undo);
            AssertImageHrefsExist(document, root);
            window.Close();
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // Временные файлы удалит система.
            }
        }
    }

    private static void AssertImageHrefsExist(DitaDocument document, string projectRoot)
    {
        foreach (var image in document.Root.Descendants().Where(n => n.Name == "image"))
        {
            var href = image.GetAttribute("href");
            if (href is not null && href.StartsWith(AuthorView.ImagesFolder + "/", StringComparison.Ordinal))
            {
                var file = Path.Combine(projectRoot, href.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(file), $"Нет файла для image href={href}");
            }
        }
    }
}
