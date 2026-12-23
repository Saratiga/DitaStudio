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
}
