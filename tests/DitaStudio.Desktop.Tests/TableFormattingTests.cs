using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Оформление выделенного текста внутри таблиц (CALS и simpletable): маркер, жирный, снятие маркера,
/// кисть-маркер мышью. Всё идёт общим путём ApplyTextFormat/ApplyInlineClass, как в обычном абзаце.
/// </summary>
public sealed class TableFormattingTests
{
    /// <summary>CALS: ячейка с одним редактором (entry — сам редактор).</summary>
    private const string CalsPlain =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry>Раз два три четыре.</entry><entry>сосед</entry></row>" +
        "</tbody></tgroup></table></conbody></concept>";

    /// <summary>CALS: entry &gt; p — несколько абзацев в ячейке, редактор абзаца.</summary>
    private const string CalsParagraphs =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry><p>Первый абзац.</p><p>Второй абзац.</p></entry><entry><p>сосед</p></entry></row>" +
        "</tbody></tgroup></table></conbody></concept>";

    /// <summary>simpletable: stentry &gt; p.</summary>
    private const string SimpleParagraph =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable>" +
        "<strow><stentry><p>Раз два три четыре.</p></stentry><stentry><p>сосед</p></stentry></strow>" +
        "</simpletable></conbody></concept>";

    private const string CalsMultiCell =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry>Раз два три.</entry><entry>сосед</entry></row>" +
        "<row><entry>ещё</entry><entry>четыре</entry></row>" +
        "</tbody></tgroup></table></conbody></concept>";

    private const string CalsMultiCellWithBold =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry><b>жирный</b> текст</entry><entry>сосед</entry></row>" +
        "<row><entry>ещё</entry><entry>четыре</entry></row>" +
        "</tbody></tgroup></table></conbody></concept>";

    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
    }

    private static BlockEditor Focus(AuthorView author, DitaNode node, int caret = 0)
    {
        var editor = author.EditorFor(node)!;
        editor.FocusEditor(caret);
        Settle();
        Assert.Same(node, author.CurrentNode);
        return editor;
    }

    /// <summary>Узел, который редактируется: абзац в ячейке, если он есть, иначе сама ячейка.</summary>
    private static DitaNode Target(DitaDocument document, string text)
    {
        var cell = document.Root.Descendants().First(n => n.Name is "entry" or "stentry" && n.InnerText.Contains(text));
        return cell.ElementChildren().FirstOrDefault(n => n.Name == "p" && n.InnerText.Contains(text)) ?? cell;
    }

    private static List<DitaNode> Marks(DitaDocument document) =>
        document.Root.Descendants().Where(n => (n.GetAttribute("outputclass") ?? string.Empty).Contains("mark-")).ToList();

    private static string Neighbour(DitaDocument document) =>
        document.Root.Descendants().Last(n => n.Name is "entry" or "stentry" && n.InnerText.Contains("сосед")).InnerText;

    private static Point At(Window window, BlockEditor editor, int offset)
    {
        var location = editor.TextArea.TextView.GetVisualPosition(
            new AvaloniaEdit.TextViewPosition(editor.Document.GetLocation(offset)), AvaloniaEdit.Rendering.VisualYPosition.TextMiddle);
        return editor.TextArea.TextView.TranslatePoint(location - editor.TextArea.TextView.ScrollOffset, window)!.Value;
    }

    private static void Drag(Window window, BlockEditor editor, int from, int to)
    {
        window.MouseDown(At(window, editor, from), MouseButton.Left);
        window.MouseMove(At(window, editor, (from + to) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(At(window, editor, to), RawInputModifiers.LeftMouseButton);
        window.MouseUp(At(window, editor, to), MouseButton.Left);
        Settle();
    }

    private static void AssertMarkerBoldAndClear(string xml, string targetText, int start, int length, string selected, string expectedAfterClear)
    {
        var (window, author, document) = Show(xml);
        var target = Target(document, targetText);
        var selectedOffset = expectedAfterClear.IndexOf(selected, StringComparison.Ordinal);
        Assert.True(selectedOffset >= 0);

        var editor = Focus(author, target);
        editor.Select(start, length);
        Assert.True(author.Surface.HasTextSelection);

        // Маркер: выделенный текст — в ph с mark-yellow; текст и соседняя ячейка не тронуты.
        Assert.True(author.Surface.ApplyTextFormat(TextFormatting.MarkPrefix, "mark-yellow"));
        Settle();
        var mark = Assert.Single(Marks(document));
        Assert.Equal("ph", mark.Name);
        Assert.Equal("mark-yellow", mark.GetAttribute("outputclass"));
        Assert.Equal(selected, mark.InnerText);
        Assert.Equal(expectedAfterClear, target.InnerText);
        Assert.Equal("сосед", Neighbour(document));
        Assert.Equal("#FFFF00", TextFormatting.MarkOf(mark));

        // Снимаем маркер — обёртка-маркер уходит, текст остаётся на месте.
        editor = author.EditorFor(target)!;
        editor.FocusEditor(start);
        Settle();
        editor.Select(start, length);
        Assert.True(author.Surface.ApplyTextFormat(TextFormatting.MarkPrefix, null));
        Settle();
        Assert.Empty(Marks(document));
        Assert.Equal(expectedAfterClear, target.InnerText);
        Assert.Equal("сосед", Neighbour(document));

        // Жирный — тот же публичный путь переключения фразового элемента.
        editor = author.EditorFor(target)!;
        editor.FocusEditor(start);
        Settle();
        editor.Select(start, length);
        Assert.True(author.Surface.ToggleCurrentInline("b"));
        Settle();
        var bold = target.ElementChildren().Single(n => n.Name == "b");
        Assert.Equal(selected, bold.InnerText);
        Assert.Equal(expectedAfterClear, target.InnerText);
        Assert.Equal("сосед", Neighbour(document));

        // Снимаем жирный повторным переключением.
        editor = author.EditorFor(target)!;
        editor.FocusEditor(start);
        Settle();
        editor.Select(start, length);
        Assert.True(author.Surface.ToggleCurrentInline("b"));
        Settle();
        Assert.DoesNotContain(target.DescendantsAndSelf(), n => n.Name == "b");
        Assert.Equal(expectedAfterClear, target.InnerText);

        // Маркер ставится снова и остаётся в DITA после перестройки представления.
        editor = author.EditorFor(target)!;
        editor.FocusEditor(start);
        Settle();
        editor.Select(start, length);
        Assert.True(author.Surface.ApplyTextFormat(TextFormatting.MarkPrefix, "mark-yellow"));
        Settle();
        author.Rebuild();
        Settle();
        var reloadedTarget = Target(document, targetText);
        var persisted = Assert.Single(Marks(document));
        Assert.Equal("ph", persisted.Name);
        Assert.Equal("mark-yellow", persisted.GetAttribute("outputclass"));
        Assert.Equal("#FFFF00", TextFormatting.MarkOf(persisted));
        Assert.Equal(expectedAfterClear, reloadedTarget.InnerText);
        Assert.Equal("сосед", Neighbour(document));

        // Представление после перестройки тоже знает про маркер: цепочка InlineContent у выделенного текста.
        var rebuilt = author.EditorFor(reloadedTarget)!;
        Assert.Contains(rebuilt.Content.FormattingIn(selectedOffset, selected.Length), n => TextFormatting.MarkOf(n) == "#FFFF00");

        // И после повторной загрузки из XML (как при открытии файла) маркер на месте.
        var reread = DitaDocument.Parse(document.ToXmlString());
        var fresh = new AuthorView();
        fresh.Load(reread);
        var window2 = new Window { Width = 900, Height = 700, Content = fresh };
        window2.Show();
        Settle();
        var freshTarget = Target(reread, targetText);
        var freshMark = Assert.Single(Marks(reread));
        Assert.Equal("mark-yellow", freshMark.GetAttribute("outputclass"));
        Assert.Equal("#FFFF00", TextFormatting.MarkOf(freshMark));
        Assert.Equal(expectedAfterClear, freshTarget.InnerText);
        var freshEditor = fresh.EditorFor(freshTarget)!;
        Assert.Contains(freshEditor.Content.FormattingIn(selectedOffset, selected.Length), n => TextFormatting.MarkOf(n) == "#FFFF00");
        window2.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void MarkerAndBold_ApplyToTextInsideTables_CalsPlainCell() =>
        AssertMarkerBoldAndClear(CalsPlain, "Раз два", 4, 3, "два", "Раз два три четыре.");

    [AvaloniaFact]
    public void MarkerAndBold_ApplyToTextInsideTables_CalsMultiParagraphCell() =>
        AssertMarkerBoldAndClear(CalsParagraphs, "Второй", 0, 6, "Второй", "Второй абзац.");

    [AvaloniaFact]
    public void MarkerAndBold_ApplyToTextInsideTables_SimpleTableParagraph() =>
        AssertMarkerBoldAndClear(SimpleParagraph, "Раз два", 4, 3, "два", "Раз два три четыре.");

    /// <summary>Кисть-маркер: выделение мышью внутри ячейки сразу красит текст (CALS простой/многоабзацный, simpletable).</summary>
    [AvaloniaTheory]
    [InlineData("cals-plain")]
    [InlineData("cals-paragraphs")]
    [InlineData("simple-paragraph")]
    public void MarkerPen_PaintsMouseSelectionInsideTableCell(string kind)
    {
        var (xml, targetText, from, to, included, excluded) = kind switch
        {
            "cals-plain" => (CalsPlain, "Раз", 4, 11, "два", "четыре"),
            "cals-paragraphs" => (CalsParagraphs, "Второй", 0, 6, "Второй", "абзац"),
            _ => (SimpleParagraph, "Раз", 4, 11, "два", "четыре")
        };
        var (window, author, document) = Show(xml);
        var target = Target(document, targetText);
        var editor = author.EditorFor(target)!;
        Assert.True(author.Surface.StartMarkerPen("mark-green"));

        Drag(window, editor, from, to);

        var mark = Assert.Single(Marks(document));
        Assert.Equal("mark-green", mark.GetAttribute("outputclass"));
        Assert.Contains(included, mark.InnerText);
        Assert.DoesNotContain(excluded, mark.InnerText);
        Assert.Contains("сосед", Neighbour(document));
        Assert.True(author.Surface.MarkerPenActive); // кисть остаётся включённой
        window.Close();
    }

    /// <summary>Кисть-маркер-ластик мышью внутри ячейки снимает маркер.</summary>
    [AvaloniaFact]
    public void MarkerPen_Eraser_RemovesMarkerInsideTableCell()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row><entry>Раз <ph outputclass=\"mark-green\">два</ph> три четыре.</entry><entry>сосед</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var cell = document.Root.Descendants().First(n => n.Name == "entry");
        var editor = author.EditorFor(cell)!;
        Assert.True(author.Surface.StartMarkerPen(null));

        Drag(window, editor, 4, 11);

        Assert.Empty(Marks(document));
        Assert.StartsWith("Раз два", cell.InnerText);
        Assert.Equal("сосед", Neighbour(document));
        window.Close();
    }

    /// <summary>Выделение, пересекающее ячейки CALS, не становится фразовым форматированием одной (первой) ячейки:
    /// маркер не вставляет туда заготовку ph.</summary>
    [AvaloniaFact]
    public void MultiCellSelection_ApplyMarker_DoesNotFormatOnlyFirstCalsCell()
    {
        var (window, author, document) = Show(CalsMultiCell);
        var table = document.Root.Descendants().Single(n => n.Name == "table");
        Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 1)));
        Settle();
        var before = document.ToXmlString();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, d) => undo.Add(d);

        Assert.False(author.Surface.ApplyTextFormat(TextFormatting.MarkPrefix, "mark-yellow"));
        Settle();
        Assert.Equal(before, document.ToXmlString());
        Assert.Empty(undo);
        Assert.Empty(Marks(document));
        Assert.NotNull(author.SelectedCells);
        window.Close();
    }

    /// <summary>То же для размера/цвета текста: выделенные ячейки CALS не получают заготовку только в первой.</summary>
    [AvaloniaFact]
    public void MultiCellSelection_ApplySizeOrColor_DoesNotFormatOnlyFirstCalsCell()
    {
        foreach (var (prefix, token) in new[]
                 {
                     (TextFormatting.SizePrefix, "size-18"),
                     (TextFormatting.ColorPrefix, "color-red")
                 })
        {
            var (window, author, document) = Show(CalsMultiCell);
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 1)));
            Settle();
            var before = document.ToXmlString();
            Assert.False(author.Surface.ApplyTextFormat(prefix, token));
            Settle();
            Assert.Equal(before, document.ToXmlString());
            Assert.DoesNotContain(token, document.ToXmlString());
            window.Close();
        }
    }

    /// <summary>Выделенные ячейки CALS + Ctrl+B/обёртка: оформление в первой ячейке не снимается и не добавляется.</summary>
    [AvaloniaFact]
    public void MultiCellSelection_ToggleOrWrapInline_DoesNotFormatOnlyFirstCalsCell()
    {
        var (window, author, document) = Show(CalsMultiCellWithBold);
        var table = document.Root.Descendants().Single(n => n.Name == "table");
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        var editor = author.EditorFor(entry)!;
        editor.FocusEditor(2); // курсор внутри <b>жирный</b> — переключение сняло бы его в первой ячейке
        Settle();
        Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 1)));
        Settle();
        var before = document.ToXmlString();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, d) => undo.Add(d);

        Assert.False(author.Surface.ToggleCurrentInline("b"));
        Assert.False(author.Surface.WrapCurrentInline("b"));
        Settle();
        Assert.Equal(before, document.ToXmlString());
        Assert.Empty(undo);
        window.Close();
    }

    /// <summary>Команда панели «Маркер» (через InsertViewModel) после выделения текста мышью в ячейке настоящего окна:
    /// выделение не теряется при переходе к панели, команда красит текст, а не включает кисть.</summary>
    [AvaloniaFact]
    public async Task MarkerCommand_FromPanel_AppliesToMouseSelectionInsideTableCell()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTableFormattingTests", Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "TableProject");
        var recentPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "recent-projects.txt");
        var recentBackup = File.Exists(recentPath) ? File.ReadAllText(recentPath) : null;
        try
        {
            Directory.CreateDirectory(project);
            File.WriteAllText(Path.Combine(project, "t.dita"),
                "<concept id=\"c\"><title>Таблица</title><conbody><table><tgroup cols=\"2\">" +
                "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
                "<row><entry>Раз два три четыре.</entry><entry>сосед</entry></row>" +
                "</tbody></tgroup></table></conbody></concept>");
            File.WriteAllText(Path.Combine(project, "m.ditamap"), "<map><title>М</title><topicref href=\"t.dita\"/></map>");

            var window = new MainWindow();
            window.Show();
            await window.ViewModel.ProjectPanel.LoadProjectAsync(project);
            Settle();
            var vm = window.ViewModel;
            var pane = (DocumentView)vm.OpenDocument!(Path.Combine(project, "t.dita"))!;
            Settle();
            var cell = pane.Document.Root.Descendants().First(n => n.Name == "entry");
            var editor = pane.AuthorEditor.EditorFor(cell)!;

            Drag(window, editor, 4, 11);
            Assert.True(pane.Author.HasTextSelection);
            Assert.True(pane.AuthorEditor.HasTextSelection);

            await vm.Insert.SetMarkerCommand.ExecuteAsync("mark-yellow");
            Settle();
            Assert.False(pane.Author.MarkerPenActive); // с выделением — красит, а не включает кисть
            var marked = pane.Document.Root.Descendants().Where(n => n.GetAttribute("outputclass") == "mark-yellow").ToList();
            var mark = Assert.Single(marked);
            Assert.Equal("ph", mark.Name);
            Assert.Contains("два", mark.InnerText);
            Assert.Equal("сосед", pane.Document.Root.Descendants().Last(n => n.Name == "entry").InnerText);

            // Публичная команда панели «Ж» по тому же выделению в ячейке.
            editor = pane.AuthorEditor.EditorFor(cell)!;
            editor.Select(4, 3);
            vm.Insert.FormatBoldCommand.Execute(null);
            Settle();
            Assert.Contains(pane.Document.Root.Descendants(), n => n.Name == "b" && n.InnerText == "два");
            window.Close();
        }
        finally
        {
            try
            {
                if (recentBackup is null)
                {
                    File.Delete(recentPath);
                }
                else
                {
                    File.WriteAllText(recentPath, recentBackup);
                }
            }
            catch (IOException)
            {
                // список недавних не важен для проверки
            }

            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
                // временные файлы удалятся системой
            }
        }
    }
}
