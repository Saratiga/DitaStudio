using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Узкие колонки «Автора»: текст ячейки переносится внутри её ширины и не раздвигает
/// звёздные колонки — ни в CALS, ни в simpletable.</summary>
public sealed class TableCellLayoutTests
{
    // Не менее 80 букв без пробелов: переносить негде, а слово длиннее колонки в 640 px окне.
    private static readonly string LongWord = string.Concat(Enumerable.Repeat("ОченьДлинноеСловоБезПробелов", 4));

    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJ0lEQVR4nGM8oaHBMBCAaUBsHbV41OJRi0ctHrV41OJRi0ctHhAAABx5AUDfR9jWAAAAAElFTkSuQmCC";

    private static string Topic(bool simpleTable, string firstCell)
    {
        if (simpleTable)
        {
            return "<concept id=\"c\"><title>Т</title><conbody><simpletable relcolwidth=\"1* 1*\">" +
                   $"<strow><stentry>{firstCell}</stentry><stentry>Сосед</stentry></strow>" +
                   "</simpletable></conbody></concept>";
        }

        return "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
               "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"1*\"/><tbody>" +
               $"<row><entry>{firstCell}</entry><entry>Сосед</entry></row>" +
               "</tbody></tgroup></table></conbody></concept>";
    }

    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml, double width = 640)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = width, Height = 600, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private static (Window Window, AuthorView Author, DitaDocument Document, UndoStack Undo) ShowWithUndo(string xml, double width = 640)
    {
        var document = DitaDocument.Parse(xml);
        var undo = new UndoStack();
        var author = new AuthorView();
        author.BeforeStructuralEdit += (_, description) => undo.Push(document, description);
        author.Load(document);
        var window = new Window { Width = width, Height = 600, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    private static DitaNode FirstCell(DitaDocument document) =>
        document.Root.Descendants().First(n => n.Name is "entry" or "stentry");

    // AvaloniaEdit держит одну VisualLine на логическую строку, а перенесённые куски — в её TextLines.
    private static int VisualLineCount(BlockEditor editor)
    {
        var view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        return view.VisualLines.Sum(line => line.TextLines.Count);
    }

    private static Border NeighborCell(Border first, Grid grid) =>
        grid.Children.OfType<Border>().Single(b => b.Tag is not ("column-handle" or "row-handle") && !ReferenceEquals(b, first));

    /// <summary>Ячейка — Border, который лежит в сетке таблицы (в той же сетке есть ручки-разделители).</summary>
    private static Border CellBorderOf(Control content)
    {
        for (Visual? current = content.GetVisualParent(); current is not null; current = current.GetVisualParent())
        {
            if (current is Border border &&
                border.Parent is Grid grid &&
                grid.Children.Contains(border) &&
                grid.Children.OfType<Border>().Any(child => child.Tag is "column-handle"))
            {
                return border;
            }
        }

        throw new Xunit.Sdk.XunitException("Содержимое не лежит внутри Border ячейки сетки таблицы.");
    }

    /// <summary>Область обрезки вне самого содержимого (внутренние Clip самого редактора не считаются).</summary>
    private static Control? FindClipViewport(Border cell, Control content)
    {
        for (Visual? current = content.GetVisualParent(); current is not null && !ReferenceEquals(current, cell); current = current.GetVisualParent())
        {
            if (current is Control control && control.ClipToBounds)
            {
                return control;
            }
        }

        return null;
    }

    private static void AssertCellDoesNotOverflow(AuthorView author, Border first, Grid grid, bool equalColumns = true)
    {
        var firstX = first.TranslatePoint(default, author)!.Value.X;
        var second = NeighborCell(first, grid);
        var secondX = second.TranslatePoint(default, author)!.Value.X;
        var secondRight = secondX + second.Bounds.Width;

        Assert.True(first.Bounds.Width < 380,
            $"первая колонка не растянулась под длинное слово: {first.Bounds.Width:0.##} px (сосед {secondX:0.##})");
        Assert.True(secondX >= firstX + first.Bounds.Width - 1,
            $"вторая колонка начинается не левее границы первой: {secondX:0.##} < {firstX + first.Bounds.Width:0.##}");
        if (equalColumns)
        {
            Assert.InRange(second.Bounds.Width, first.Bounds.Width - 2, first.Bounds.Width + 2);
        }
        Assert.True(secondRight <= author.Bounds.Width - 20,
            $"таблица вышла за поля «Автора»: правый край {secondRight:0.##} при ширине {author.Bounds.Width:0.##}");
        Assert.True(grid.Bounds.Width <= author.Bounds.Width - 40,
            $"сетка раздулась: {grid.Bounds.Width:0.##} при ширине «Автора» {author.Bounds.Width:0.##}");
    }

    /// <summary>Обрезка — на обёртке внутри ячейки, её область совпадает с внутренней областью Border,
    /// и в ней лежит именно содержимое (со всеми слоями отрисовки редактора).</summary>
    private static void AssertClippedInsideCell(Border cell, Control content)
    {
        var viewport = FindClipViewport(cell, content);
        Assert.True(viewport is not null,
            "содержимое не обёрнуто в обрезающую область: ClipToBounds/Clip есть только у самой ячейки или его нет");
        Assert.NotSame(cell, viewport);
        Assert.True(viewport!.IsVisualAncestorOf(content), "область обрезки не содержит содержимое ячейки");

        var innerWidth = cell.Bounds.Width - cell.BorderThickness.Left - cell.BorderThickness.Right -
                         cell.Padding.Left - cell.Padding.Right;
        Assert.True(innerWidth > 50, $"внутренняя область ячейки слишком мала: {innerWidth:0.##}");
        Assert.True(Math.Abs(viewport.Bounds.Width - innerWidth) <= 1.5,
            $"область обрезки шириной {viewport.Bounds.Width:0.##} не совпадает с внутренней областью ячейки {innerWidth:0.##}");

        var offset = viewport.TranslatePoint(default, cell)!.Value;
        Assert.True(offset.X >= cell.BorderThickness.Left + cell.Padding.Left - 0.5,
            $"обрезка начинается левее внутренней области ячейки: {offset.X:0.##}");
        Assert.True(offset.X + viewport.Bounds.Width <= cell.Bounds.Width - cell.BorderThickness.Right - cell.Padding.Right + 0.5,
            "обрезка выходит правее внутренней области ячейки");
        Assert.True(viewport.Bounds.Height > 0, "область обрезки не имеет высоты — содержимое не видно");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongUnbreakableWord_WrapsInsideColumn_AndRowGrows(bool simpleTable)
    {
        var (window, author, document) = Show(Topic(simpleTable, LongWord));
        var cell = FirstCell(document);
        var editor = author.EditorFor(cell);
        Assert.NotNull(editor);
        var border = CellBorderOf(editor!);
        var grid = Assert.IsType<Grid>(border.Parent);

        AssertCellDoesNotOverflow(author, border, grid);
        AssertClippedInsideCell(border, editor!);
        Assert.True(editor!.WordWrap, "в ячейке таблицы текст переносится");
        Assert.True(VisualLineCount(editor) > 1, "длинное слово разбито на несколько строк внутри ячейки");

        // Такая же таблица с коротким словом: перенесённый текст увеличивает высоту строки.
        var cellHeight = border.Bounds.Height;
        var (shortWindow, shortAuthor, shortDocument) = Show(Topic(simpleTable, "Коротко"));
        var shortEditor = shortAuthor.EditorFor(FirstCell(shortDocument))!;
        var shortBorder = CellBorderOf(shortEditor);
        Assert.True(cellHeight > shortBorder.Bounds.Height + 5,
            $"строка с перенесённым словом выше короткой: {cellHeight:0.##} против {shortBorder.Bounds.Height:0.##}");
        shortWindow.Close();

        // Редактор не заменён статическим текстом: тот же контрол, текст цел в документе.
        Assert.Same(editor, author.GetVisualDescendants().OfType<BlockEditor>().First(e => e.Text == LongWord));
        Assert.Equal(LongWord, cell.InnerText);
        Assert.Equal("Сосед", FirstCell(document).NextSibling!.InnerText);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructuralMultiParagraphCell_LongWord_WrapsInsideColumn(bool simpleTable)
    {
        var (window, author, document) = Show(Topic(simpleTable, $"<p>{LongWord}</p><p>Второй абзац</p>"));
        var cell = FirstCell(document);
        var firstParagraph = cell.FirstElement("p")!;
        var editor = author.EditorFor(firstParagraph);
        Assert.NotNull(editor);
        var border = CellBorderOf(editor!);
        var grid = Assert.IsType<Grid>(border.Parent);

        AssertCellDoesNotOverflow(author, border, grid);
        AssertClippedInsideCell(border, editor!);
        var secondEditor = author.EditorFor(cell.FirstElement("p")!.NextSibling!)!;
        Assert.NotNull(secondEditor);
        Assert.True(editor!.WordWrap, "абзац внутри ячейки таблицы переносится");
        Assert.True(secondEditor.WordWrap);
        Assert.True(VisualLineCount(editor) > 1, "длинное слово в абзаце ячейки перенесено");
        Assert.Equal(1, VisualLineCount(secondEditor));

        // Два коротких абзаца занимают меньше места по высоте, чем абзац с перенесённым словом.
        var cellHeight = border.Bounds.Height;
        var (shortWindow, shortAuthor, shortDocument) = Show(Topic(simpleTable, "<p>Коротко</p><p>Второй абзац</p>"));
        var shortBorder = CellBorderOf(shortAuthor.EditorFor(FirstCell(shortDocument).FirstElement("p")!)!);
        Assert.True(cellHeight > shortBorder.Bounds.Height + 5,
            $"ячейка с переносом выше ячейки из двух коротких абзацев: {cellHeight:0.##} против {shortBorder.Bounds.Height:0.##}");
        shortWindow.Close();

        Assert.Equal(LongWord, firstParagraph.InnerText);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LoneImageCell_WideImage_DoesNotGrowColumn_AndIsClippedToCell(bool simpleTable)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioCellLayoutTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(Png));
            var path = Path.Combine(dir, "topic.dita");
            File.WriteAllText(path, Topic(simpleTable, "<image href=\"pic.png\" width=\"800px\"/>"));
            var document = DitaDocument.Load(path);
            var author = new AuthorView();
            author.Load(document);
            var window = new Window { Width = 640, Height = 600, Content = author };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var picture = Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
            Assert.True(picture.ShownWidth > 700, $"картинка шире колонки: {picture.ShownWidth}");
            var border = CellBorderOf(picture);
            var grid = Assert.IsType<Grid>(border.Parent);

            AssertCellDoesNotOverflow(author, border, grid);
            AssertClippedInsideCell(border, picture);
            Assert.NotEmpty(border.GetLogicalDescendants().OfType<BlockEditor>());
            Assert.All(border.GetLogicalDescendants().OfType<BlockEditor>(),
                e => Assert.True(e.WordWrap, "редактор ячейки с картинкой тоже переносит текст"));
            var cell = FirstCell(document);
            Assert.Equal("image", cell.FirstElement("image")!.Name);
            Assert.Equal("Сосед", cell.NextSibling!.InnerText);
            window.Close();
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongWordCell_Wraps_WhileEditorKeepsFocus_EndTyping_AndDocumentText(bool simpleTable)
    {
        var (window, author, document) = Show(Topic(simpleTable, LongWord));
        var cell = FirstCell(document);
        var editor = author.EditorFor(cell);
        Assert.NotNull(editor);
        var border = CellBorderOf(editor!);
        var grid = Assert.IsType<Grid>(border.Parent);
        Assert.True(editor!.WordWrap, "в ячейке таблицы текст переносится");
        Assert.True(VisualLineCount(editor) > 1, "длинное слово перенесено на несколько строк");

        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.True(editor.TextArea.IsKeyboardFocusWithin, "Фокус остался в редакторе ячейки");
        window.KeyTextInput("!");
        Dispatcher.UIThread.RunJobs();
        editor.Flush();
        Assert.Equal("!" + LongWord, cell.InnerText);
        Assert.Equal("!" + LongWord, editor.Text);

        window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
        Dispatcher.UIThread.RunJobs();
        // Ctrl+End — конец текста, даже когда он разбит переносом на несколько визуальных строк.
        Assert.Equal(editor.Text.Length, editor.TextArea.Caret.Offset);
        window.KeyPress(Key.Home, RawInputModifiers.Shift, PhysicalKey.Home, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(editor.TextArea.Selection.IsEmpty, "выделение текста в ячейке работает");
        var selected = editor.TextArea.Selection.SurroundingSegment;
        Assert.Equal(editor.Text[selected.Offset..selected.EndOffset], editor.SelectedText);
        Assert.True(selected.Length < editor.Text.Length, "Shift+Home выделяет визуальную строку, а не весь перенесённый текст");
        window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(editor.Text.Length, editor.TextArea.Caret.Offset);
        window.KeyTextInput("хвост");
        Dispatcher.UIThread.RunJobs();
        editor.Flush();
        Assert.Equal("!" + LongWord + "хвост", cell.InnerText);
        Assert.Equal("!" + LongWord + "хвост", editor.Text);
        Assert.True(VisualLineCount(editor) > 1, "после ввода текст по-прежнему перенесён");

        // Ctrl+End и стрелки по-прежнему двигают курсор по всему тексту.
        window.KeyPress(Key.End, RawInputModifiers.Control, PhysicalKey.End, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(editor.Text.Length, editor.TextArea.Caret.Offset);
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(editor.Text.Length - 1, editor.TextArea.Caret.Offset);
        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(editor.Text.Length, editor.TextArea.Caret.Offset);

        // Длинное слово по-прежнему в том же редакторе, доступном по клавиатуре; колонка не раздулась.
        AssertCellDoesNotOverflow(author, border, grid);
        AssertClippedInsideCell(border, editor);
        window.Close();
    }

    [AvaloniaFact]
    public void ColumnHandleResize_RecomputesWrapArea_KeepingTextInsideNewCellWidth()
    {
        var (window, author, document) = Show(Topic(false, LongWord));
        var cell = FirstCell(document);
        var editor = author.EditorFor(cell)!;
        var border = CellBorderOf(editor);
        var grid = Assert.IsType<Grid>(border.Parent);
        var initialWidth = border.Bounds.Width;
        var initialHeight = border.Bounds.Height;
        Assert.True(editor.WordWrap);
        var initialLines = VisualLineCount(editor);
        Assert.True(initialLines > 1, "длинное слово изначально занимает несколько строк");
        var viewport = FindClipViewport(border, editor);
        Assert.True(viewport is not null, "до перетаскивания у ячейки нет обрезающей области");
        var initialClipWidth = viewport!.Bounds.Width;

        // Ручка живёт в сетке, а не в Border ячейки: её можно схватить, даже когда содержимое обрезано.
        var handle = grid.Children.OfType<Border>().Single(b => b.Tag is "column-handle");
        window.CaptureRenderedFrame();
        var at = handle.TranslatePoint(new Point(3, 10), window)!.Value;
        window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(at + new Vector(-80, 0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(at + new Vector(-80, 0), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(border.Bounds.Width < initialWidth - 50,
            $"первая колонка сузилась: было {initialWidth:0.##}, стало {border.Bounds.Width:0.##}");
        var newViewport = FindClipViewport(border, editor);
        Assert.True(newViewport is not null, "после изменения ширины обрезающая область пропала");
        Assert.True(newViewport!.Bounds.Width < initialClipWidth - 50,
            $"область обрезки сузилась вместе с колонкой: было {initialClipWidth:0.##}, стало {newViewport.Bounds.Width:0.##}");
        Assert.True(VisualLineCount(editor) > initialLines, "в узкой колонке текст занимает больше строк");
        Assert.True(border.Bounds.Height > initialHeight, "высота строки выросла после сужения колонки");
        AssertClippedInsideCell(border, editor);
        AssertCellDoesNotOverflow(author, border, grid, equalColumns: false);
        Assert.Same(editor, author.EditorFor(cell));
        window.Close();
    }

    [AvaloniaFact]
    public void MarkedPhrase_AndAttributeNote_InLongCell_AreInsideTheSameClippedViewport()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"1*\"/><tbody>" +
            $"<row><entry product=\"p1\"><ph outputclass=\"mark-yellow\">{LongWord}</ph><ph/></entry><entry>Сосед</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var cell = FirstCell(document);
        var editor = author.EditorFor(cell);
        Assert.NotNull(editor);
        var border = CellBorderOf(editor!);
        var grid = Assert.IsType<Grid>(border.Parent);
        Assert.True(editor!.WordWrap);
        Assert.True(VisualLineCount(editor) > 1);

        // Плашка и пометка атрибутов — тот же редактор внутри общего viewport: обрезаются заодно с текстом.
        Assert.Contains(author.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Tag is "attribute-note" && t.Inlines!.OfType<Avalonia.Controls.Documents.Run>()
                .Any(r => r.Text?.Contains("product: p1") == true));
        Assert.Contains(editor!.Text, c => c == Presentation.Authoring.InlineContent.ChipChar);
        AssertCellDoesNotOverflow(author, border, grid);
        AssertClippedInsideCell(border, editor!);
        window.Close();
    }

    [AvaloniaFact]
    public void OrdinaryParagraph_KeepsWordWrap_AndWrapsTheLongWord()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>" + LongWord + "</p></conbody></concept>");
        var paragraph = document.Root.Descendants().Single(n => n.Name == "p");
        var editor = author.EditorFor(paragraph);
        Assert.NotNull(editor);
        Assert.True(editor!.WordWrap, "обычный абзац «Автора» по-прежнему переносится");
        Assert.True(VisualLineCount(editor) > 1, "длинное слово в обычном абзаце разбито на несколько строк");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongWord_IsNotDrawnIntoNeighborCell_OrCellPadding_RenderedFrameMatchesShortWord(bool simpleTable)
    {
        var (longWindow, longAuthor, longDocument) = Show(Topic(simpleTable, LongWord));
        var longEditor = longAuthor.EditorFor(FirstCell(longDocument))!;
        var longBorder = CellBorderOf(longEditor);
        var grid = Assert.IsType<Grid>(longBorder.Parent);
        var longViewport = FindClipViewport(longBorder, longEditor)!;
        longWindow.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var longFrame = longWindow.CaptureRenderedFrame()!;

        // Справа от viewport ячейки: её padding и рамка, затем вся соседняя ячейка. В первой строке
        // перенесённый текст не должен попадать ни туда, ни в соседнюю колонку.
        var viewportRight = longViewport.TranslatePoint(new Point(longViewport.Bounds.Width, 0), longWindow)!.Value.X;
        var borderTop = longBorder.TranslatePoint(default, longWindow)!.Value.Y;
        var neighbor = NeighborCell(longBorder, grid);
        var neighborRight = neighbor.TranslatePoint(new Point(neighbor.Bounds.Width, 0), longWindow)!.Value.X;
        var scale = longFrame.PixelSize.Width / longWindow.Bounds.Width;
        longWindow.Close();

        var (shortWindow, shortAuthor, shortDocument) = Show(Topic(simpleTable, "Коротко"));
        var shortBorder = CellBorderOf(shortAuthor.EditorFor(FirstCell(shortDocument))!);
        shortWindow.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var shortFrame = shortWindow.CaptureRenderedFrame()!;
        var region = new PixelRect(
            (int)Math.Ceiling((viewportRight + 1) * scale),
            (int)Math.Ceiling((borderTop + 1) * scale),
            Math.Max(1, (int)Math.Floor((neighborRight - 1) * scale) - (int)Math.Ceiling((viewportRight + 1) * scale)),
            Math.Max(1, (int)Math.Floor((borderTop + shortBorder.Bounds.Height - 1) * scale) -
                         (int)Math.Ceiling((borderTop + 1) * scale)));
        shortWindow.Close();

        Assert.Equal(shortFrame.PixelSize, longFrame.PixelSize);
        var longPixels = CopyPixels(longFrame, region);
        var shortPixels = CopyPixels(shortFrame, region);
        Assert.True(longPixels.AsSpan().SequenceEqual(shortPixels),
            "длинное слово не рисуется в padding ячейки и поверх соседней колонки");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructuralCell_BackspaceMergingParagraphs_RebuiltEditorKeepsWordWrap(bool simpleTable)
    {
        var (window, author, document, undo) = ShowWithUndo(Topic(simpleTable, $"<p>{LongWord}</p><p>Второй абзац</p>"));
        var cell = FirstCell(document);
        var firstParagraph = cell.FirstElement("p")!;
        var secondParagraph = firstParagraph.NextSibling!;
        var firstEditor = author.EditorFor(firstParagraph)!;
        var secondEditor = author.EditorFor(secondParagraph)!;
        Assert.True(firstEditor.WordWrap);
        Assert.True(secondEditor.WordWrap);
        Assert.True(VisualLineCount(firstEditor) > 1);
        Assert.Equal(1, VisualLineCount(secondEditor));
        var twoParagraphHeight = CellBorderOf(firstEditor).Bounds.Height;

        secondEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Dispatcher.UIThread.RunJobs();

        var merged = cell.FirstElement("p");
        Assert.NotNull(merged);
        Assert.Null(merged!.NextSibling);
        Assert.Equal(LongWord + "Второй абзац", merged.InnerText);
        var rebuilt = author.EditorFor(merged);
        Assert.NotNull(rebuilt);
        Assert.True(rebuilt!.WordWrap, "абзац, пересобранный слиянием, сохраняет перенос");
        Assert.True(VisualLineCount(rebuilt) > 1, "длинный текст после слияния переносится");
        var border = CellBorderOf(rebuilt);
        var mergedHeight = border.Bounds.Height;
        Assert.True(mergedHeight < twoParagraphHeight - 5,
            $"после слияния пропал промежуток между абзацами: {mergedHeight:0.##} против {twoParagraphHeight:0.##}");

        // Поведение сохраняется и после ввода в пересобранный редактор.
        rebuilt.FocusEditor(rebuilt.Text.Length);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("!");
        Dispatcher.UIThread.RunJobs();
        rebuilt.Flush();
        Assert.Equal(LongWord + "Второй абзац!", merged.InnerText);
        Assert.True(VisualLineCount(rebuilt) > 1);
        Assert.InRange(border.Bounds.Height, mergedHeight - 2, mergedHeight + 2);

        // Отмена возвращает два абзаца — оба редактора снова переносят текст.
        Assert.True(undo.CanUndo);
        Assert.True(undo.Undo(document));
        author.Load(document);
        Dispatcher.UIThread.RunJobs();
        var restored = FirstCell(document).ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.Equal(2, restored.Count);
        Assert.All(restored, paragraph =>
        {
            var editor = author.EditorFor(paragraph);
            Assert.NotNull(editor);
            Assert.True(editor!.WordWrap);
        });
        Assert.True(VisualLineCount(author.EditorFor(restored[0])!) > 1);
        Assert.Equal(1, VisualLineCount(author.EditorFor(restored[1])!));
        Assert.InRange(CellBorderOf(author.EditorFor(restored[0])!).Bounds.Height,
            twoParagraphHeight - 2, twoParagraphHeight + 2);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructuralCell_EnterSplittingParagraph_RebuiltEditorKeepsWordWrap(bool simpleTable)
    {
        var (window, author, document, undo) = ShowWithUndo(Topic(simpleTable, $"<p>{LongWord}</p><p>Второй абзац</p>"));
        var cell = FirstCell(document);
        var firstEditor = author.EditorFor(cell.FirstElement("p")!)!;
        var secondEditor = author.EditorFor(cell.FirstElement("p")!.NextSibling!)!;
        Assert.True(firstEditor.WordWrap);
        Assert.True(secondEditor.WordWrap);
        Assert.True(VisualLineCount(firstEditor) > 1);
        Assert.Equal(1, VisualLineCount(secondEditor));
        var twoParagraphHeight = CellBorderOf(firstEditor).Bounds.Height;

        firstEditor.FocusEditor(5);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        var paragraphs = cell.ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.Equal(3, paragraphs.Count);
        Assert.Equal(LongWord[..5], paragraphs[0].InnerText);
        Assert.Equal(LongWord[5..], paragraphs[1].InnerText);
        Assert.Equal("Второй абзац", paragraphs[2].InnerText);
        var editors = paragraphs.Select(p => author.EditorFor(p)).ToList();
        Assert.All(editors, editor => Assert.NotNull(editor));
        Assert.All(editors, editor =>
        {
            Assert.True(editor!.WordWrap, "абзац, пересобранный разделением, сохраняет перенос");
        });
        Assert.Equal(1, VisualLineCount(editors[0]!));
        Assert.True(VisualLineCount(editors[1]!) > 1, "длинный остаток строки переносится");
        Assert.Equal(1, VisualLineCount(editors[2]!));

        var border = CellBorderOf(author.EditorFor(paragraphs[1])!);
        Assert.True(border.Bounds.Height > twoParagraphHeight + 5,
            "после разделения на абзацы высота ячейки выросла");

        Assert.True(undo.CanUndo);
        Assert.True(undo.Undo(document));
        author.Load(document);
        Dispatcher.UIThread.RunJobs();
        var restored = FirstCell(document).ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.Equal(2, restored.Count);
        Assert.All(restored, paragraph =>
        {
            var editor = author.EditorFor(paragraph);
            Assert.NotNull(editor);
            Assert.True(editor!.WordWrap);
        });
        Assert.True(VisualLineCount(author.EditorFor(restored[0])!) > 1);
        Assert.Equal(1, VisualLineCount(author.EditorFor(restored[1])!));
        window.Close();
    }

    [AvaloniaFact]
    public void DirectTextCell_EnterSplit_RebuiltParagraphEditorsKeepWordWrap()
    {
        var (window, author, document) = Show(Topic(false, LongWord));
        var cell = FirstCell(document);
        var editor = author.EditorFor(cell)!;
        Assert.True(editor.WordWrap);
        Assert.True(VisualLineCount(editor) > 1);
        editor.FocusEditor(5);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        var paragraphs = cell.ElementChildren().Where(n => n.Name == "p").ToList();
        Assert.Equal(2, paragraphs.Count);
        Assert.Equal(LongWord[..5], paragraphs[0].InnerText);
        Assert.Equal(LongWord[5..], paragraphs[1].InnerText);
        Assert.All(paragraphs, paragraph =>
        {
            var rebuilt = author.EditorFor(paragraph);
            Assert.NotNull(rebuilt);
            Assert.True(rebuilt!.WordWrap, "новый абзац ячейки, созданный при разделении, переносит текст");
        });
        Assert.True(VisualLineCount(author.EditorFor(paragraphs[1])!) > 1);
        window.Close();
    }

    private static byte[] CopyPixels(WriteableBitmap frame, PixelRect region)
    {
        using var buffer = frame.Lock();
        var rowBytes = region.Width * 4;
        var bytes = new byte[rowBytes * region.Height];
        for (var y = 0; y < region.Height; y++)
        {
            Marshal.Copy(buffer.Address + (region.Y + y) * buffer.RowBytes + region.X * 4, bytes, y * rowBytes, rowBytes);
        }

        return bytes;
    }
}
