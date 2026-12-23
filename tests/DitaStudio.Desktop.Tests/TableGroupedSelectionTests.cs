using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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

/// <summary>
/// CALS-таблица из двух tgroup: выделение во второй группе обязано адресовать команды именно ей,
/// а не первой (внешняя table — общая). Проверяем, что первая группа не меняется.
/// </summary>
public sealed class TableGroupedSelectionTests
{
    private const string TwoGroups =
        "<concept id=\"c\"><title>Т</title><conbody><table id=\"outer\">" +
        "<tgroup cols=\"1\"><colspec colname=\"a\" colwidth=\"1*\"/><tbody><row id=\"one\"><entry>ONE</entry></row></tbody></tgroup>" +
        "<tgroup cols=\"2\"><colspec colname=\"b1\" colwidth=\"1*\"/><colspec colname=\"b2\" colwidth=\"3*\"/><tbody>" +
        "<row id=\"two\"><entry>TWO_A</entry><entry>TWO_B</entry></row>" +
        "<row id=\"three\"><entry>THREE_A</entry><entry>THREE_B</entry></row></tbody></tgroup></table></conbody></concept>";

    private sealed class NullPdfPrinter : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, bool showHeaderFooter, string? headerText,
            string? footerText) => Task.FromResult<string?>(null);
    }

    private sealed record Session(Window Window, DocumentView View, DitaDocument Document, DitaProject Project,
        string Root) : IDisposable
    {
        public AuthorView Author => View.AuthorEditor;

        public void Dispose()
        {
            Window.Close();
            View.Dispose();
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }

    private static Session Show()
    {
        TableClipboard.LastCopied = null;
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTableGrouped", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var project = new DitaProject(root);
        var document = DitaDocument.Parse(TwoGroups);
        var view = new DocumentView(project, document, new NullPdfPrinter());
        var window = new Window { Width = 900, Height = 700, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return new Session(window, view, document, project, root);
    }

    private static (DitaNode Table, DitaNode[] Groups) Parts(Session s)
    {
        var table = s.Document.Root.Descendants().Single(n => n.Name == "table");
        var groups = s.Document.Root.Descendants().Where(n => n.Name == "tgroup").ToArray();
        return (table, groups);
    }

    private static string GroupXml(DitaNode group) => new DitaDocument(group.CloneDeep()).ToXmlString();

    private static string[] Texts(DitaNode row) => row.ElementChildren().Select(n => n.InnerText).ToArray();

    private static DitaNode[] Rows(DitaNode group) =>
        group.ElementChildren().Single(n => n.Name == "tbody").ElementChildren().Where(n => n.Name == "row").ToArray();

    private static DitaNode Entry(Session s, string text) =>
        s.Document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == text);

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
    public void DeleteKey_AfterDragInSecondTgroup_ClearsOnlySecondRow_AndUndoesOnce()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        var firstBefore = GroupXml(groups[0]);
        var twoA = Entry(s, "TWO_A");
        var twoB = Entry(s, "TWO_B");
        DragAcross(s, twoA, twoB); // настоящий путь пользователя: выделение мышью во второй tgroup
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        var before = s.Document.ToXmlString();

        s.Author.Focus();
        s.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(firstBefore, GroupXml(groups[0])); // первая tgroup не тронута (ONE на месте)
        var rows = Rows(groups[1]);
        Assert.Equal(new[] { "", "" }, Texts(rows[0]));
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, Texts(rows[1]));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "", "" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.True(s.Document.IsDirty);
        Assert.Equal(Loc.T("Msg_ClearCells"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void CopyAndCut_OnSecondTgroup_ReadAndClearOnlyThatGroup()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        var firstBefore = GroupXml(groups[0]);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));
        var before = s.Document.ToXmlString();

        Assert.Equal("TWO_A\tTWO_B", s.Author.Surface.CopySelectedCells(cut: false));
        Assert.Equal(before, s.Document.ToXmlString()); // копирование ничего не меняет

        Assert.Equal("TWO_A\tTWO_B", s.Author.Surface.CopySelectedCells(cut: true));
        Assert.Equal(firstBefore, GroupXml(groups[0]));
        var rows = Rows(groups[1]);
        Assert.Equal(new[] { "", "" }, Texts(rows[0]));
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, Texts(rows[1]));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "", "" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.Equal(Loc.T("Msg_ClearCells"), s.View.Undo.NextUndoDescription);
    }

    [AvaloniaFact]
    public void PasteCells_OnSecondTgroup_WritesOnlyThatGroup_AndReselectsFreshGrid()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        var grid = CellGrid.Of(groups[1])!;
        Assert.True(s.Author.SelectCellRange(groups[1], grid.WholeRow(1)));
        var selectedGrid = s.Author.SelectedCellGrid;
        var firstBefore = GroupXml(groups[0]);
        var before = s.Document.ToXmlString();

        var result = s.Author.Surface.PasteCells("X\tY\r\nZ\tW");
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(result);
        Assert.Equal(4, result!.Value.Written);
        Assert.Equal(1, result.Value.AddedRows); // недостающая строка добавлена в конец ВТОРОЙ группы
        Assert.Equal(0, result.Value.SkippedColumns);
        Assert.Equal(firstBefore, GroupXml(groups[0]));
        var rows = Rows(groups[1]);
        Assert.Equal(3, rows.Length);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, Texts(rows[0]));
        Assert.Equal(new[] { "X", "Y" }, Texts(rows[1]));
        Assert.Equal(new[] { "Z", "W" }, Texts(rows[2]));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(1, 2, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "X", "Y", "Z", "W" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.NotSame(selectedGrid, s.Author.SelectedCellGrid); // выбор восстановлен по свежей сетке
        Assert.Equal(Loc.T("Msg_PasteCells"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void MergeSelectedCells_OnSecondTgroup_MergesThatRowOnly_AndReselectsFreshGrid()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        var grid = CellGrid.Of(groups[1])!;
        Assert.True(s.Author.SelectCellRange(groups[1], grid.WholeRow(0)));
        var selectedGrid = s.Author.SelectedCellGrid;
        var firstBefore = GroupXml(groups[0]);
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.MergeSelectedCells());

        Assert.Equal(firstBefore, GroupXml(groups[0]));
        var rows = Rows(groups[1]);
        var cells = rows[0].ElementChildren().Where(n => n.Name == "entry").ToArray();
        Assert.Single(cells);
        Assert.Equal("b1", cells[0].GetAttribute("namest"));
        Assert.Equal("b2", cells[0].GetAttribute("nameend"));
        Assert.Equal("TWO_A TWO_B", cells[0].InnerText);
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, Texts(rows[1]));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Same(cells[0], Assert.Single(s.Author.SelectedCellEntries));
        Assert.NotSame(selectedGrid, s.Author.SelectedCellGrid);
        Assert.Equal(Loc.T("Msg_MergeSelectedCells"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void EditCurrentTable_DeleteRow_OnSecondTgroup_DeletesOnlyThatRow()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));
        var firstBefore = GroupXml(groups[0]);
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.EditCurrentTable(TableOperation.DeleteRow));

        Assert.Equal(firstBefore, GroupXml(groups[0]));
        var rows = Rows(groups[1]);
        Assert.Single(rows);
        Assert.Equal("three", rows[0].GetAttribute("id"));
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, Texts(rows[0]));
        Assert.Null(s.Author.SelectedCells);
        Assert.Empty(s.Author.SelectedCellEntries);
        Assert.Same(table, s.Document.Root.Descendants().Single(n => n.Name == "table"));

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void EqualizeSelectedColumns_OnSecondTgroup_ChangesOnlySecondGroupWidths()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        var grid = CellGrid.Of(groups[1])!;
        Assert.True(s.Author.SelectCellRange(groups[1], grid.WholeRow(0)));
        var firstBefore = GroupXml(groups[0]);
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.EqualizeSelectedColumns());

        Assert.Equal(firstBefore, GroupXml(groups[0]));
        Assert.Equal(new[] { "1*" }, groups[0].ElementChildren().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colwidth")).ToArray());
        Assert.Equal(new[] { "50*", "50*" }, groups[1].ElementChildren().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colwidth")).ToArray());
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.Equal(Loc.T("Msg_EqualTableColumns"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void AssignProduct_OnSecondTgroup_MarksOnlyThatRow()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));
        var firstBefore = GroupXml(groups[0]);
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.AssignProductToSelectedCells("Альфа"));

        Assert.Equal(firstBefore, GroupXml(groups[0]));
        var rows = Rows(groups[1]);
        Assert.Equal("Альфа", rows[0].GetAttribute("product"));
        Assert.Null(rows[1].GetAttribute("product"));
        Assert.Null(groups[0].Descendants().Single(n => n.GetAttribute("id") == "one").GetAttribute("product"));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
        Assert.Equal(Loc.T("Msg_AssignProductToTableSelection"), s.View.Undo.NextUndoDescription);

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void SetCellBorders_OnSecondTgroup_TouchesOnlyItsEntries()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));
        var firstBefore = GroupXml(groups[0]);
        var rows = Rows(groups[1]);
        var before = s.Document.ToXmlString();

        Assert.True(s.Author.Surface.SetCellBorders(BorderEdges.Bottom));

        Assert.Equal(firstBefore, GroupXml(groups[0]));
        Assert.All(rows[0].ElementChildren(), e => Assert.Equal("0", e.GetAttribute("rowsep")));
        Assert.All(rows[1].ElementChildren(), e => Assert.Null(e.GetAttribute("rowsep")));
        Assert.Null(groups[0].Descendants().Single(n => n.Name == "entry").GetAttribute("rowsep"));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void AlignAndValign_OnSecondTgroup_ChangeOnlySelectedCells()
    {
        using var s = Show();
        var (table, groups) = Parts(s);
        var grid = CellGrid.Of(groups[1])!;
        Assert.True(s.Author.SelectCellRange(groups[1], grid.WholeRow(0)));
        var firstBefore = GroupXml(groups[0]);
        var rows = Rows(groups[1]);

        Assert.True(s.Author.Surface.SetCurrentBlockFormat(TextFormatting.AlignPrefix, "align-center"));
        Assert.Equal(firstBefore, GroupXml(groups[0]));
        Assert.All(rows[0].ElementChildren(), e => Assert.Equal("center", e.GetAttribute("align")));
        Assert.All(rows[1].ElementChildren(), e => Assert.Null(e.GetAttribute("align")));
        Assert.Null(groups[0].Descendants().Single(n => n.Name == "entry").GetAttribute("align"));
        Assert.Same(table, s.Author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), s.Author.SelectedCells.Value.Range);
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));

        Assert.True(s.Author.Surface.SetCellValign("middle"));
        Assert.Equal(firstBefore, GroupXml(groups[0]));
        Assert.All(rows[0].ElementChildren(), e => Assert.Equal("middle", e.GetAttribute("valign")));
        Assert.All(rows[1].ElementChildren(), e => Assert.Null(e.GetAttribute("valign")));
        Assert.Null(groups[0].Descendants().Single(n => n.Name == "entry").GetAttribute("valign"));
        Assert.Equal(new[] { "TWO_A", "TWO_B" }, s.Author.SelectedCellEntries.Select(n => n.InnerText));
    }

    [AvaloniaFact]
    public void MultiCellGuards_OnSecondTgroup_DoNotFormatOnlyFirstSelectedCell()
    {
        using var s = Show();
        var (_, groups) = Parts(s);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));
        var before = s.Document.ToXmlString();

        Assert.False(s.Author.Surface.ApplyTextFormat(TextFormatting.SizePrefix, "size-18"));
        Assert.False(s.Author.Surface.ToggleCurrentInline("b"));
        Assert.False(s.Author.Surface.WrapCurrentInline("b"));
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public async Task BlockPaste_OnSecondTgroupSelection_InsertsIntoSecondCell_FirstUntouched()
    {
        using var s = Show();
        var (_, groups) = Parts(s);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));
        var firstBefore = GroupXml(groups[0]);
        var before = s.Document.ToXmlString();
        var clipboard = TopLevel.GetTopLevel(s.Author)?.Clipboard;
        Assert.NotNull(clipboard);
        await clipboard!.SetTextAsync("<p>ВСТАВКА</p>");
        s.Author.Focus();
        s.Window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        for (var i = 0; i < 40 && s.Document.ToXmlString() == before; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(firstBefore, GroupXml(groups[0]));
        var rows = Rows(groups[1]);
        Assert.Contains(rows[0].ElementChildren().First().Descendants(), n => n.Name == "p" && n.InnerText == "ВСТАВКА");
        Assert.Equal("TWO_B", Texts(rows[0])[1]);
        Assert.Equal(new[] { "THREE_A", "THREE_B" }, Texts(rows[1]));

        s.View.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, s.Document.ToXmlString());
    }

    [AvaloniaFact]
    public void CellMenu_OnSecondTgroup_UsesThatGroupsGrid()
    {
        using var s = Show();
        var (_, groups) = Parts(s);
        Assert.True(s.Author.SelectCellRange(groups[1], CellGrid.Of(groups[1])!.WholeRow(0)));

        var menu = s.Author.BuildCellMenu();
        MenuItem Item(string header) => menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == header);

        Assert.True(Item(Loc.T("Author_EqualColumnWidths")).IsEnabled);
        Assert.True(Item(Loc.T("Author_MergeCells")).IsEnabled);
        Assert.True(Item(Loc.T("Menu_DeleteRow")).IsEnabled);
        Assert.True(Item(Loc.T("Author_DeleteColumns0", 2)).IsEnabled);
    }
}
