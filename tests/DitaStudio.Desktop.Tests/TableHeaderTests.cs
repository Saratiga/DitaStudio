using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class TableHeaderTests
{
    private const string TwoGroups =
        "<concept id=\"c\"><title>Т</title><conbody><table id=\"outer\">" +
        "<tgroup cols=\"1\"><colspec colname=\"a\"/><tbody><row id=\"one\"><entry>ONE</entry></row></tbody></tgroup>" +
        "<tgroup cols=\"2\"><colspec colname=\"b1\"/><colspec colname=\"b2\"/><tbody>" +
        "<row id=\"two\"><entry>TWO_A</entry><entry>TWO_B</entry></row>" +
        "<row id=\"three\"><entry>THREE_A</entry><entry>THREE_B</entry></row></tbody></tgroup></table></conbody></concept>";

    private sealed class NullPdfPrinter : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, bool showHeaderFooter, string? headerText,
            string? footerText) => Task.FromResult<string?>(null);
    }

    private sealed record Session(Window Window, DocumentView View, DitaDocument Document, DitaProject Project,
        string Root, List<string> Descriptions) : IDisposable
    {
        public AuthorView Author => View.AuthorEditor;

        public void Dispose()
        {
            Window.Close();
            View.Dispose();
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    private static Session Show(string xml)
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTableHeader", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var project = new DitaProject(root);
        var document = DitaDocument.Parse(xml);
        var view = new DocumentView(project, document, new NullPdfPrinter());
        var window = new Window { Width = 900, Height = 700, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var descriptions = new List<string>();
        view.AuthorEditor.BeforeStructuralEdit += (_, description) => descriptions.Add(description);
        return new Session(window, view, document, project, root, descriptions);
    }

    private static Point InsideCell(Session s, DitaNode cell)
    {
        var editor = s.Author.EditorFor(cell)!;
        return editor.TranslatePoint(new Point(20, editor.Bounds.Height / 2), s.Window)!.Value;
    }

    private static void DragAcross(Session s, DitaNode from, DitaNode to)
    {
        s.Window.MouseDown(InsideCell(s, from), MouseButton.Left);
        s.Window.MouseMove(InsideCell(s, to), RawInputModifiers.LeftMouseButton);
        s.Window.MouseUp(InsideCell(s, to), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static MenuItem? HeaderMenu(ContextMenu menu) =>
        menu.Items.OfType<MenuItem>().SingleOrDefault(item => (string?)item.Header == Loc.T("Author_MakeTableHeader"));

    [AvaloniaFact]
    public void DragFromSecondCalsTgroup_MakesOnlyItsRowHeader_AndUndoesOnce()
    {
        using var s = Show(TwoGroups);
        var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
        var groups = s.Document.Root.Descendants().Where(n => n.Name == "tgroup").ToList();
        var firstBefore = new DitaDocument(groups[0].CloneDeep()).ToXmlString();
        var chosen = s.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "two");
        var from = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_A");
        var to = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_B");
        DragAcross(s, from, to); // настоящий TryDragCells: старт — ячейка второй tgroup

        Assert.Same(table, s.Author.SelectedCells!.Value.Table); // SelectedCells.Table остаётся внешней table
        Assert.Same(groups[1], Assert.IsAssignableFrom<CellGrid>(s.Author.SelectedCellGrid).Tgroup);
        var gridBefore = s.Author.SelectedCellGrid;
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.MakeSelectedTableHeader());
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new DitaDocument(groups[0].CloneDeep()).ToXmlString(), firstBefore);
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, groups[1].ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().SelectMany(row => row.ElementChildren()).Select(n => n.InnerText));
        Assert.Same(chosen, groups[1].ElementChildren().Single(n => n.Name == "thead")
            .ElementChildren().Single());
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        var gridAfter = Assert.IsAssignableFrom<CellGrid>(s.Author.SelectedCellGrid);
        Assert.Same(groups[1], gridAfter.Tgroup);
        Assert.NotSame(gridBefore, gridAfter); // выбор восстановлен по заново найденной сетке, а не по прежнему снимку
        Assert.True(s.Document.IsDirty);
        Assert.Single(s.Descriptions);
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.Descriptions[0]);
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void SelectCurrentRow_AndShiftClick_OnSecondCalsTgroup_KeepOuterTableAndThatGroup()
    {
        using var s = Show(TwoGroups);
        var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
        var groups = s.Document.Root.Descendants().Where(n => n.Name == "tgroup").ToList();
        var twoA = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_A");
        var twoB = s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "TWO_B");

        s.Author.EditorFor(twoA)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.True(s.Author.Surface.SelectCurrentRow());
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Same(groups[1], Assert.IsAssignableFrom<CellGrid>(s.Author.SelectedCellGrid).Tgroup);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        var rowGrid = s.Author.SelectedCellGrid;

        s.Author.ClearCellSelection();
        s.Author.EditorFor(twoA)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var click = InsideCell(s, twoB);
        s.Window.MouseDown(click, MouseButton.Left, RawInputModifiers.Shift);
        s.Window.MouseUp(click, MouseButton.Left, RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.Same(groups[1], Assert.IsAssignableFrom<CellGrid>(s.Author.SelectedCellGrid).Tgroup);
        Assert.NotSame(rowGrid, s.Author.SelectedCellGrid);
        Assert.Equal(new[] { "ONE" }, groups[0].ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().Select(n => n.InnerText));
    }

    [AvaloniaFact]
    public void Menu_OnWholeBodyRow_MakesHeader_SelectsNewHeader_AndUndoesOnce()
    {
        using var s = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/>" +
            "<thead id=\"old-head\"><row id=\"h1\"><entry>H1</entry><entry>H2</entry></row>" +
            "<row id=\"h2\"><entry>H3</entry><entry>H4</entry></row></thead><tbody>" +
            "<row id=\"r1\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"r2\"><entry>B1</entry><entry>B2</entry></row>" +
            "<row id=\"r3\"><entry>C1</entry><entry>C2</entry></row></tbody></tgroup></table></conbody></concept>");
        var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
        var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        var chosen = s.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "r2");
        var rowIndex = grid.CellOf(chosen.ElementChildren().First(e => e.Name == "entry"))!.Row;
        Assert.True(s.Author.SelectCellRange(tgroup, grid.WholeRow(rowIndex)));
        var before = s.Document.ToXmlString();
        var item = HeaderMenu(s.Author.BuildCellMenu());
        Assert.NotNull(item);
        Assert.True(item!.IsEnabled);

        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var head = tgroup.ElementChildren().Single(n => n.Name == "thead");
        var body = tgroup.ElementChildren().Single(n => n.Name == "tbody");
        Assert.Same(chosen, head.ElementChildren().Single());
        Assert.Equal("old-head", head.GetAttribute("id"));
        Assert.Equal(new[] { "h1", "h2", "r1", "r3" }, body.ElementChildren().Select(n => n.GetAttribute("id")));
        Assert.Equal(new[] { "H1", "H2", "H3", "H4", "A1", "A2", "C1", "C2" },
            body.ElementChildren().SelectMany(n => n.ElementChildren()).Select(n => n.InnerText));
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells!.Value.Range);
        Assert.Equal(new[] { "B1", "B2" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.True(s.Document.IsDirty);
        Assert.Single(s.Descriptions);
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.Descriptions[0]);
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void RightClick_OnSelectedBodyRow_KeepsCellMenuOpen_WithMakeHeader()
    {
        using var s = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row id=\"r1\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"r2\"><entry>B1</entry><entry>B2</entry></row></tbody></tgroup></table></conbody></concept>");
        var tgroup = s.Document.Root.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        var chosen = s.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "r2");
        var rowIndex = grid.CellOf(chosen.ElementChildren().First())!.Row;
        var entries = chosen.ElementChildren().Where(n => n.Name == "entry").ToList();
        DragAcross(s, entries[0], entries[1]);
        Assert.NotNull(s.Author.SelectedCells);
        Assert.Equal(grid.WholeRow(rowIndex), s.Author.SelectedCells!.Value.Range);
        var click = InsideCell(s, entries[1]);

        AuthorMenus.Close();
        s.Window.MouseDown(click, MouseButton.Right, RawInputModifiers.None);
        s.Window.MouseUp(click, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var menu = AuthorMenus.Current;
        Assert.NotNull(menu);
        var item = HeaderMenu(menu!);
        Assert.NotNull(item);
        Assert.True(item!.IsEnabled);

        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var head = tgroup.ElementChildren().Single(n => n.Name == "thead");
        Assert.Same(chosen, head.ElementChildren().Single());
        Assert.Equal(new[] { "A1", "A2" },
            tgroup.ElementChildren().Single(n => n.Name == "tbody").Descendants()
                .Where(n => n.Name == "entry").Select(n => n.InnerText));
        Assert.Equal(Loc.T("Msg_MakeTableHeader"), s.View.Undo.NextUndoDescription);
    }

    [AvaloniaFact]
    public void RightClick_OnSelectedBodyRow_WithUnrelatedDocumentError_StillShowsMakeHeader()
    {
        using var s = Show(
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<p><unknownElement>Ошибка в соседнем абзаце</unknownElement></p>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row id=\"r1\"><entry>A1</entry><entry>A2</entry></row>" +
            "<row id=\"r2\"><entry>B1</entry><entry>B2</entry></row></tbody></tgroup></table></conbody></concept>");
        Assert.Contains(new DitaValidator { CheckStyleRules = false }.Validate(s.Document),
            issue => issue.Severity == IssueSeverity.Error);
        var tgroup = s.Document.Root.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        var chosen = s.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "r2");
        var rowIndex = grid.CellOf(chosen.ElementChildren().First())!.Row;
        Assert.True(s.Author.SelectCellRange(tgroup, grid.WholeRow(rowIndex)));
        var click = InsideCell(s, chosen.ElementChildren().First());

        AuthorMenus.Close();
        s.Window.MouseDown(click, MouseButton.Right, RawInputModifiers.None);
        s.Window.MouseUp(click, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var item = HeaderMenu(Assert.IsType<ContextMenu>(AuthorMenus.Current));
        Assert.NotNull(item);
        item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Same(chosen, tgroup.ElementChildren().Single(n => n.Name == "thead").ElementChildren().Single());
    }

    [AvaloniaFact]
    public void Menu_OnSimpletableRow_MakesHeader_AndMovesOldHeaderToBody()
    {
        using var s = Show(
            "<concept id=\"c\"><title>Т</title><conbody><simpletable id=\"st\">" +
            "<sthead id=\"head\"><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
            "<strow id=\"r1\"><stentry>A</stentry><stentry>B</stentry></strow>" +
            "<strow id=\"r2\"><stentry>C</stentry><stentry>D</stentry></strow></simpletable></conbody></concept>");
        var table = s.Document.Root.Descendants().Single(n => n.Name == "simpletable");
        var grid = TableCellGrid.Of(table)!;
        var chosen = table.ElementChildren().Single(n => n.GetAttribute("id") == "r2");
        Assert.True(s.Author.SelectCellRange(table, grid.WholeRow(grid.CellOf(chosen.ElementChildren().First())!.Row)));
        var before = s.Document.ToXmlString();
        var item = HeaderMenu(s.Author.BuildCellMenu());
        Assert.NotNull(item);

        item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var head = table.ElementChildren().Single(n => n.Name == "sthead");
        Assert.Equal("head", head.GetAttribute("id"));
        Assert.Equal(new[] { "C", "D" }, head.ElementChildren().Select(n => n.InnerText));
        var body = table.ElementChildren().Where(n => n.Name == "strow").ToList();
        Assert.Equal(new[] { "H1", "H2", "A", "B" },
            body.SelectMany(n => n.ElementChildren()).Select(n => n.InnerText));
        Assert.Equal(new[] { "C", "D" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.True(s.Document.IsDirty);
        Assert.Single(s.Descriptions);
        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void InvalidSelections_HaveNoMenuItem_AndDoNotChangeDocUndoOrDirty()
    {
        static void AssertRejected(Session s, DitaNode scope, CellRange range)
        {
            Assert.True(s.Author.SelectCellRange(scope, range));
            var selected = s.Author.SelectedCells!.Value;
            var selectedEntries = s.Author.SelectedCellEntries.ToList();
            var before = s.Document.ToXmlString();
            Assert.Null(HeaderMenu(s.Author.BuildCellMenu()));
            Assert.False(s.Author.Surface.MakeSelectedTableHeader());
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, s.Document.ToXmlString());
            Assert.False(s.Document.IsDirty);
            Assert.False(s.View.Undo.CanUndo);
            Assert.Empty(s.Descriptions);
            Assert.Same(selected.Table, s.Author.SelectedCells!.Value.Table);
            Assert.Equal(selected.Range, s.Author.SelectedCells.Value.Range);
            Assert.Equal(selectedEntries, s.Author.SelectedCellEntries);
        }

        const string cals = "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><thead><row><entry>H1</entry><entry>H2</entry></row></thead><tbody>" +
            "<row><entry>A1</entry><entry>A2</entry></row><row><entry>B1</entry><entry>B2</entry></row></tbody></tgroup></table></conbody></concept>";
        using (var s = Show(cals))
        {
            var tgroup = s.Document.Root.Descendants().Single(n => n.Name == "tgroup");
            var grid = CellGrid.Of(tgroup)!;
            AssertRejected(s, tgroup, new CellRange(1, 1, 0, 0)); // часть строки
            AssertRejected(s, tgroup, new CellRange(1, 2, 0, 1)); // две строки
            AssertRejected(s, tgroup, grid.WholeRow(0));          // уже шапка
        }

        using (var s = Show(
            "<concept id=\"c\"><title>Т</title><conbody><simpletable><strow><stentry>ONLY</stentry></strow></simpletable></conbody></concept>"))
        {
            var table = s.Document.Root.Descendants().Single(n => n.Name == "simpletable");
            var grid = TableCellGrid.Of(table)!;
            AssertRejected(s, table, grid.WholeRow(0));           // после операции тело пустое
        }

        using (var s = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row><entry morerows=\"1\">A</entry><entry>B</entry></row><row><entry>C</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>"))
        {
            var tgroup = s.Document.Root.Descendants().Single(n => n.Name == "tgroup");
            var grid = CellGrid.Of(tgroup)!;
            AssertRejected(s, tgroup, new CellRange(0, 0, 0, 1)); // начало вертикального объединения
            AssertRejected(s, tgroup, new CellRange(1, 1, 0, 1)); // продолжение
        }
    }
}
