using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Выделение ячеек simpletable тем же путём, что и CALS: прямоугольник, строка/столбец, снятие выделения.</summary>
public sealed class TableSelectionTests
{
    private const string SimpleTopic =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable>" +
        "<sthead><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
        "<strow><stentry>A</stentry><stentry>B</stentry></strow>" +
        "<strow><stentry>C</stentry><stentry>D</stentry></strow>" +
        "</simpletable></conbody></concept>";

    private static (Window Window, AuthorView Author, DitaDocument Document) Show()
    {
        var document = DitaDocument.Parse(SimpleTopic);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    [AvaloniaFact]
    public void SelectCellRange_OnSimpletable_SelectsTwoEntries()
    {
        var (window, author, document) = Show();
        var table = document.Root.Descendants().First(n => n.Name == "simpletable");

        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
        Assert.NotNull(author.SelectedCells);
        Assert.Equal(new CellRange(1, 1, 0, 1), author.SelectedCells!.Value.Range);
        Assert.Equal(2, author.SelectedCellEntries.Count);
        Assert.All(author.SelectedCellEntries, e => Assert.Equal("stentry", e.Name));
        Assert.Equal(new[] { "A", "B" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public void SelectCurrentColumn_OnSimpletable_SelectWholeColumn()
    {
        var (window, author, document) = Show();
        var cell = document.Root.Descendants().First(n => n.Name == "stentry" && n.InnerText == "B");
        Assert.NotNull(author.EditorFor(cell));
        author.EditorFor(cell)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        Assert.True(author.Surface.SelectCurrentColumn());
        Assert.NotNull(author.SelectedCells);
        Assert.Equal(new CellRange(0, 2, 1, 1), author.SelectedCells!.Value.Range); // весь столбец 1: H2, B, D
        Assert.Equal(3, author.SelectedCellEntries.Count);
        window.Close();
    }

    [AvaloniaFact]
    public void SelectCurrentRow_OnSimpletable_SelectWholeRow()
    {
        var (window, author, document) = Show();
        var cell = document.Root.Descendants().First(n => n.Name == "stentry" && n.InnerText == "B");
        Assert.NotNull(author.EditorFor(cell));
        author.EditorFor(cell)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        Assert.True(author.Surface.SelectCurrentRow());
        Assert.NotNull(author.SelectedCells);
        Assert.Equal(new CellRange(1, 1, 0, 1), author.SelectedCells!.Value.Range); // строка 1: A, B
        Assert.Equal(2, author.SelectedCellEntries.Count);
        window.Close();
    }

    [AvaloniaFact]
    public void Deselect_OnSimpletable_ClearsSelection()
    {
        var (window, author, document) = Show();
        var table = document.Root.Descendants().First(n => n.Name == "simpletable");
        author.SelectCellRange(table, new CellRange(1, 1, 0, 1));
        Assert.NotNull(author.SelectedCells);

        author.Deselect();
        Assert.Null(author.SelectedCells);
        Assert.Empty(author.SelectedCellEntries);
        window.Close();
    }
}
