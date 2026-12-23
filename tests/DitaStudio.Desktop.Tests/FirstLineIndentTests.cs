using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class FirstLineIndentTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 640, Height = 480, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
    }

    private static BlockEditor Focus(Window window, AuthorView author, DitaNode node, int offset = 0)
    {
        var editor = author.EditorFor(node)!;
        editor.FocusEditor(offset);
        Settle();
        Assert.Same(node, author.CurrentNode);
        return editor;
    }

    [AvaloniaFact]
    public void EnterInBody_NewParagraphInheritsCurrentBlocksValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-6\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-12\">Первый абзац.</p>" +
            "<p outputclass=\"first-line-1_5\">Второй абзац.</p>" +
            "</conbody></concept>");
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var first = paragraphs[0];
        var second = paragraphs[1];
        Focus(window, author, first, "Первый".Length);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle();
        var created = author.CurrentNode!;
        Assert.Equal("p", created.Name);
        Assert.NotSame(first, created);
        Assert.NotSame(second, created);
        Assert.Same(created, first.NextSibling);
        Assert.Same(second, created.NextSibling);
        Assert.Equal(12, ParagraphFormatting.FirstLineOf(created)!.Value);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(second)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void EnterInDirectCellText_MakesBothParagraphsInherit()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<table><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry>Первый абзац.</entry></row></tbody></tgroup></table></conbody></concept>");
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        Focus(window, author, entry, 3);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle();
        var paragraphs = entry.ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.Equal(2, paragraphs.Count);
        Assert.All(paragraphs, p => Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(p)!.Value));
        Assert.Equal("Первый абзац.", entry.InnerText);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertedParagraphAndTermAtInsertPoint_InheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.Surface.InsertElement("p"));
        Settle();
        var paletteParagraph = author.CurrentNode!;
        Assert.NotSame(p, paletteParagraph);
        Assert.Equal("p", paletteParagraph.Name);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(paletteParagraph)!.Value);

        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        Assert.True(author.Surface.InsertElement("term"));
        Settle();
        var phraseBlock = document.Root.Descendants().FirstOrDefault(n =>
            n.Name == "p" && n.DescendantsAndSelf().Any(d => d.Name == "term"));
        Assert.NotNull(phraseBlock);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(phraseBlock!)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void PasteHtmlAtInsertPoint_NewBlocksInheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        Assert.True(author.PasteHtml("<p>Вставка из Word.</p>"));
        Settle();
        var pasted = document.Root.Descendants().Single(n => n.Name == "p" && n.InnerText == "Вставка из Word.");
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(pasted)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void PasteHtmlWithTable_SplitAtCaret_GivesTailParagraphInheritedValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">До ХВОСТ</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var head = body.FirstElement("p")!;
        Focus(window, author, head, 3);
        Assert.True(author.PasteHtml("Да<table><tr><td>A</td></tr></table>"));
        author.FlushPendingEdits();
        Dispatcher.UIThread.RunJobs();
        var children = body.ElementChildren().ToList();
        Assert.Equal(new[] { "p", "table", "p" }, children.Select(n => n.Name).ToArray());
        Assert.Equal("До Да", children[0].InnerText.Trim());
        Assert.Equal("ХВОСТ", children[2].InnerText.Trim());
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(children[2])!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void NewTableAndCaptionTitles_InheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Перед таблицей.</p>" +
            "<table id=\"with-caption\"><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry>Ячейка.</entry></row></tbody></tgroup></table></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        var table = TableNodeBuilder.Build(new TableResult(1, 1, false, "Новая таблица"), document, p);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(table.FirstElement("title")!)!.Value);
        Assert.True(author.Surface.InsertBlock(table));
        Settle();
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(table.FirstElement("title")!)!.Value);

        var existing = document.Root.Descendants().First(n => n.Name == "table" && n.GetAttribute("id") == "with-caption");
        var cell = existing.Descendants().First(n => n.Name == "entry");
        Focus(window, author, cell, 0);
        Assert.True(author.Surface.SetCaptionName("Подпись"));
        Settle();
        var oldTitle = existing.FirstElement("title")!;
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(oldTitle)!.Value);
        Focus(window, author, cell, 0);
        Assert.False(author.Surface.ToggleCaption());
        Settle();
        Assert.Null(existing.FirstElement("title"));
        Focus(window, author, cell, 0);
        Assert.True(author.Surface.ToggleCaption());
        Settle();
        var recreated = existing.FirstElement("title")!;
        Assert.NotSame(oldTitle, recreated);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(recreated)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void FillFigure_BothInsertionRoutesWriteInheritedTitle()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Текст <image href=\"pic.png\"/> и ещё.</p>" +
            "</conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.Surface.WrapImageAsFigure());
        Settle();
        var wrapped = document.Root.Descendants().Single(n => n.Name == "fig");
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(wrapped.FirstElement("title")!)!.Value);

        var second = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, second, 0);
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "other.png");
        var knownFigures = document.Root.Descendants().Where(n => n.Name == "fig").ToHashSet();
        Assert.True(author.Surface.InsertFigure(image));
        Settle();
        var inserted = document.Root.Descendants().Single(n => n.Name == "fig" && !knownFigures.Contains(n));
        Assert.NotSame(wrapped, inserted);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(inserted.FirstElement("title")!)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void TypeAtInsertPoint_NewParagraphInheritsValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        Assert.True(author.TypeAtInsertPoint("Набранный текст."));
        Settle();
        var typed = document.Root.Descendants().Single(n => n.Name == "p" && n.InnerText == "Набранный текст.");
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(typed)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void InsertElementAt_InsertUnnumberedImage_InsertBlocks_NewParagraphsInheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var p = body.FirstElement("p")!;
        Focus(window, author, p, 0);

        var beforeInsertAt = body.ElementChildren().ToHashSet();
        Assert.True(author.Surface.InsertElementAt(body, body.IndexOf(p) + 1, "p"));
        Settle();
        var at = body.ElementChildren().Single(n => !beforeInsertAt.Contains(n));
        Assert.Equal("p", at.Name);
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(at)!.Value);

        Focus(window, author, p, 0);
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "z.png");
        Assert.True(author.Surface.InsertUnnumberedImage(image));
        Settle();
        var withImage = body.ElementChildren().Last(n => n.Name == "p" && n.DescendantsAndSelf().Any(d => d.Name == "image"));
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(withImage)!.Value);

        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        var manual = DitaNode.Element("p");
        manual.SetText("Ручной абзац.");
        Assert.True(author.Surface.InsertBlocks(new[] { manual }));
        Settle();
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(manual)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public async Task PasteDitaBlocks_PasteInline_AtInsertPoint_InheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var p = body.FirstElement("p")!;
        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        var blocks = "<note><p>Заметка.</p></note>";
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Text: blocks, OwnBlocks: blocks)));
        Settle();
        var noteParagraph = body.ElementChildren().Single(n => n.Name == "note").Descendants().Single(n => n.Name == "p");
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(noteParagraph)!.Value);

        Focus(window, author, p, 0);
        Assert.True(author.PlaceInsertPointAfter(p));
        Settle();
        var term = DitaNode.Element("term");
        term.SetText("Термин.");
        var encoded = FootnoteClipboard.Encode(new[] { term }, "Термин.");
        Assert.True(await author.PastePayloadAsync(new ClipboardPayload(Html: encoded.Html)));
        Settle();
        var inlineParagraph = body.ElementChildren().Single(n =>
            n.Name == "p" && n.DescendantsAndSelf().Any(d => d.Name == "term"));
        Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(inlineParagraph)!.Value);
        window.Close();
    }

    [AvaloniaFact]
    public void PasteCells_ParagraphsClonedIntoExistingEntries_InheritValue()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<table><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry>Ячейка.</entry></row></tbody></tgroup></table></conbody></concept>");
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        Focus(window, author, entry, 0);
        var copiedParagraph = DitaNode.Element("p");
        copiedParagraph.SetText("Вставка.");
        TableClipboard.LastCopied = new CopiedCells(
            new[] { new[] { new PastedCell("Вставка.", new[] { copiedParagraph }) } }, "Вставка.");
        try
        {
            var result = author.Surface.PasteCells("Вставка.", entry);
            Settle();
            Assert.NotNull(result);
            Assert.Equal(1, result!.Value.Written);
            var pasted = entry.ElementChildren().Single(n => n.Name == "p");
            Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(pasted)!.Value);
        }
        finally
        {
            TableClipboard.LastCopied = null;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Indent_IsTwoDip_OnlyOnFirstLine_AndTextIsUnchanged()
    {
        var text = string.Join(' ', Enumerable.Repeat("длинный текст для проверки переноса строк", 10));
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            $"<p outputclass=\"first-line-1_5 align-left\">{text}</p>" +
            $"<p outputclass=\"align-left\">{text}</p>" +
            "</conbody></concept>");
        window.Width = 320;
        Settle();
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var indented = author.EditorFor(paragraphs[0])!;
        var plain = author.EditorFor(paragraphs[1])!;
        Assert.Equal(2.0, indented.FirstLineIndentDip, 3);
        Assert.Equal(0.0, plain.FirstLineIndentDip, 3);
        var before = XmlSerializer.ToXml(document.Root);

        static (double First, double Next) Geometry(BlockEditor editor)
        {
            var view = editor.TextArea.TextView;
            view.EnsureVisualLines();
            var line = Assert.Single(view.VisualLines);
            Assert.True(line.TextLines.Count > 1, "длинный абзац должен переноситься");
            var first = line.TextLines[0];
            var next = line.TextLines[1];
            var startColumn = editor.FirstLineIndentDip > 0 ? 1 : 0;
            return (line.GetTextLineVisualXPosition(first, startColumn),
                    line.GetTextLineVisualXPosition(next, line.GetTextLineVisualStartColumn(next)));
        }

        var i = Geometry(indented);
        var p = Geometry(plain);
        Assert.InRange(i.First - p.First, 1.95, 2.05);
        Assert.InRange(Math.Abs(i.Next - p.Next), 0.0, 0.05);
        Assert.Equal(text, indented.Text);
        Assert.Equal(text, plain.Text);
        author.FlushPendingEdits();
        Assert.Equal(before, XmlSerializer.ToXml(document.Root));
        window.Close();
    }

    [AvaloniaFact]
    public void CaretSelectionHitTest_AndSpellingGeometry_FollowIndentWithoutText()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Слово и ещё слово.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        var editor = Focus(window, author, p, 0);
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        var line = Assert.Single(view.VisualLines);
        var first = line.TextLines[0];
        var startX = line.GetTextLineVisualXPosition(first, 1);
        Assert.InRange(startX, 1.95, 2.05);
        Assert.Equal(0, editor.CaretOffset);
        Assert.Equal(1, editor.TextArea.Caret.VisualColumn);
        var caret = editor.TextArea.Caret.CalculateCaretRectangle();
        Assert.InRange(caret.X, startX - 0.05, startX + 0.05);

        var y = view.GetVisualPosition(new TextViewPosition(editor.Document.GetLocation(0)), VisualYPosition.TextMiddle).Y;
        var hit = view.GetPosition(new Point(1, y));
        Assert.NotNull(hit);
        Assert.Equal(0, editor.Document.GetOffset(hit!.Value.Location));
        editor.CaretOffset = editor.Document.GetOffset(hit.Value.Location);
        Assert.Equal(1, editor.TextArea.Caret.VisualColumn);

        editor.Select(0, 5);
        var selection = Assert.Single(editor.SelectionRectangles());
        Assert.InRange(selection.Left, startX - 0.05, startX + 0.05);
        var spelling = BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = 0, Length = 5 }).ToList();
        Assert.NotEmpty(spelling);
        Assert.True(spelling.Min(r => r.Left) >= startX - 1.0, "геометрия орфографии начинается у текста, а не у фиктивного пробела");

        editor.TextArea.ClearSelection();
        editor.CaretOffset = 0;
        Focus(window, author, p, 0);
        var before = p.InnerText;
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Settle();
        Assert.Equal(before, p.InnerText);
        Assert.Equal(before, editor.Text);
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Settle();
        var keyboardOwner = author.Editors.FirstOrDefault(e => e.TextArea.IsKeyboardFocusWithin);
        Assert.NotNull(keyboardOwner);
        if (ReferenceEquals(keyboardOwner, editor))
        {
            Assert.Equal(0, editor.CaretOffset);
            Assert.NotEqual(0, editor.TextArea.Caret.VisualColumn);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void EmptyParagraph_DrawsNoIndent_AndGetsItAfterFirstCharacter()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\"></p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        var editor = author.EditorFor(p)!;
        var view = editor.TextArea.TextView;
        Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
        view.EnsureVisualLines();
        Assert.DoesNotContain(view.VisualLines.SelectMany(l => l.Elements), e => e.DocumentLength == 0);
        Focus(window, author, p, 0);
        window.KeyTextInput("Текст");
        Settle();
        view.EnsureVisualLines();
        var line = Assert.Single(view.VisualLines);
        Assert.Equal(0, line.Elements[0].DocumentLength);
        Assert.Equal(1, line.Elements[0].VisualLength);
        window.Close();
    }

    [AvaloniaFact]
    public void ChipAtOffsetZero_IsAfterIndent_AndDoesNotDisplaceIt()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\"><image href=\"pic.png\"/>Начало.</p>" +
            "<p><image href=\"pic.png\"/>Начало.</p></conbody></concept>");
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var indented = author.EditorFor(paragraphs[0])!;
        var plain = author.EditorFor(paragraphs[1])!;
        var beforeText = indented.Text;
        var iv = indented.TextArea.TextView;
        var pv = plain.TextArea.TextView;
        iv.EnsureVisualLines();
        pv.EnsureVisualLines();
        var il = Assert.Single(iv.VisualLines);
        var pl = Assert.Single(pv.VisualLines);
        Assert.True(il.Elements.Count >= 2);
        Assert.Equal(0, il.Elements[0].DocumentLength);
        Assert.Equal(1, il.Elements[0].VisualLength);
        Assert.Equal(1, il.Elements[1].VisualColumn);
        Assert.True(il.Elements[1].DocumentLength > 0);
        var ix = il.GetVisualPosition(1, VisualYPosition.TextMiddle).X;
        var px = pl.GetVisualPosition(0, VisualYPosition.TextMiddle).X;
        Assert.InRange(ix - px, 1.95, 2.05);
        Assert.Equal(beforeText, indented.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void TableTitleAndCells_WithoutBuildTextBlockRow_ReceiveIndent()
    {
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            "<table><title outputclass=\"first-line-1_5\">Таблица</title>" +
            "<tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry outputclass=\"first-line-1_5\">Ячейка</entry></row></tbody></tgroup></table>" +
            "<simpletable><strow><stentry outputclass=\"first-line-1_5\">Простая</stentry></strow></simpletable>" +
            "</conbody></concept>");
        var tableTitle = document.Root.Descendants().First(n => n.Name == "table").FirstElement("title")!;
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        var stentry = document.Root.Descendants().First(n => n.Name == "stentry");
        Assert.Equal(2.0, author.EditorFor(tableTitle)!.FirstLineIndentDip, 3);
        Assert.Equal(2.0, author.EditorFor(entry)!.FirstLineIndentDip, 3);
        Assert.Equal(2.0, author.EditorFor(stentry)!.FirstLineIndentDip, 3);
        window.Close();
    }

    [AvaloniaFact]
    public void ParagraphLongerThanThreeThousand_UsesWholeBlockFallback_InsteadOfLostIndent()
    {
        var text = new string('Ж', 3001);
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            $"<p outputclass=\"first-line-1_5 align-left\">{text}</p>" +
            $"<p outputclass=\"align-left\">{text}</p>" +
            "</conbody></concept>");
        window.Width = 320;
        Settle();
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var indented = author.EditorFor(paragraphs[0])!;
        var plain = author.EditorFor(paragraphs[1])!;
        var iv = indented.TextArea.TextView;
        var pv = plain.TextArea.TextView;
        Assert.True(indented.UsesFallbackFirstLineIndent);
        Assert.False(plain.UsesFallbackFirstLineIndent);
        Assert.Equal(2.0, indented.FirstLineIndentDip, 3);
        Assert.Equal(2.0, indented.Padding.Left, 3);
        Assert.Equal(0.0, plain.Padding.Left, 3);
        iv.EnsureVisualLines();
        pv.EnsureVisualLines();
        var il = Assert.Single(iv.VisualLines);
        var pl = Assert.Single(pv.VisualLines);
        Assert.True(il.TextLines.Count > 1);
        Assert.True(pl.TextLines.Count > 1);
        Assert.DoesNotContain(il.Elements, e => e.DocumentLength == 0);
        var ix = iv.TranslatePoint(new Point(0, 0), window)!.Value.X;
        var px = pv.TranslatePoint(new Point(0, 0), window)!.Value.X;
        Assert.InRange(ix - px, 1.95, 2.05);
        Assert.Equal(text, indented.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void CrossingThreeThousandCharacters_SwitchesFallbackBothWays()
    {
        var text = new string('Ж', 2999);
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            $"<p outputclass=\"first-line-1_5\">{text}</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        var editor = author.EditorFor(p)!;
        Assert.False(editor.UsesFallbackFirstLineIndent);
        Assert.Equal(0.0, editor.Padding.Left, 3);
        editor.Document.Insert(editor.Document.TextLength, "аб");
        Settle();
        Assert.True(editor.UsesFallbackFirstLineIndent);
        Assert.Equal(2.0, editor.Padding.Left, 3);
        Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
        editor.Document.Remove(editor.Document.TextLength - 2, 2);
        Settle();
        Assert.False(editor.UsesFallbackFirstLineIndent);
        Assert.Equal(0.0, editor.Padding.Left, 3);
        Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
        window.Close();
    }

    [AvaloniaFact]
    public void ReloadAcrossThreeThousandCharacters_RefreshesFallback()
    {
        var text = new string('Ж', 2999);
        var (window, author, document, _) = Show(
            "<concept id=\"c\"><title>Тема</title><conbody>" +
            $"<p outputclass=\"first-line-1_5\">{text}</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        var editor = author.EditorFor(p)!;
        Assert.False(editor.UsesFallbackFirstLineIndent);
        Assert.Equal(0.0, editor.Padding.Left, 3);

        p.SetText(new string('Ж', 3001));
        editor.Reload();
        Settle();
        Assert.True(editor.UsesFallbackFirstLineIndent);
        Assert.Equal(2.0, editor.Padding.Left, 3);
        Assert.Equal(2.0, editor.FirstLineIndentDip, 3);

        p.SetText(text);
        editor.Reload();
        Settle();
        Assert.False(editor.UsesFallbackFirstLineIndent);
        Assert.Equal(0.0, editor.Padding.Left, 3);
        Assert.Equal(2.0, editor.FirstLineIndentDip, 3);
        window.Close();
    }

    [AvaloniaFact]
    public void ApplyToAll_WhenAlreadyExactlyOnePointFive_DoesNothing()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title outputclass=\"first-line-1_5\">Тема</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Абзац.</p></conbody></concept>");
        document.IsDirty = false;
        var before = XmlSerializer.ToXml(document.Root);
        Assert.False(author.Surface.ApplyFirstLineIndentToAll());
        Assert.Equal(before, XmlSerializer.ToXml(document.Root));
        Assert.False(document.IsDirty);
        Assert.Empty(undo);
        window.Close();
    }
}
