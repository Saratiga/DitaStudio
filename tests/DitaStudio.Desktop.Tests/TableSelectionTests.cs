using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

/// <summary>Выделение ячеек simpletable тем же путём, что и CALS: прямоугольник, строка/столбец, снятие выделения.</summary>
public sealed class TableSelectionTests
{
    private const string SimpleTopic =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable>" +
        "<sthead><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
        "<strow><stentry>A</stentry><stentry>B</stentry></strow>" +
        "<strow><stentry>C</stentry><stentry>D</stentry></strow>" +
        "</simpletable></conbody></concept>";

    private const string NestedTopic =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable>" +
        "<strow><stentry>" +
        "<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry>x1</entry><entry>x2</entry></row>" +
        "<row><entry>x3</entry><entry>x4</entry></row>" +
        "</tbody></tgroup></table>" +
        "</stentry><stentry>outer</stentry></strow>" +
        "</simpletable></conbody></concept>";

    private const string CalsTopic =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
        "<row><entry>a</entry><entry>b</entry></row>" +
        "</tbody></tgroup></table></conbody></concept>";

    private const string SimpleInsideCalsTopic =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody><row><entry>" +
        "<simpletable><sthead><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
        "<strow><stentry>A</stentry><stentry>B</stentry></strow>" +
        "<strow><stentry>C</stentry><stentry>D</stentry></strow></simpletable>" +
        "</entry><entry>outer</entry></row></tbody></tgroup></table></conbody></concept>";

    // CALS с явными долями 1*:3*:2*:4* → 10 %, 30 %, 20 %, 40 %. Выделение колонок 1..2 даёт им по 25 %.
    private const string CalsWidthsTopic =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"4\">" +
        "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
        "<colspec colname=\"c3\" colwidth=\"2*\"/><colspec colname=\"c4\" colwidth=\"4*\"/>" +
        "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row></tbody>" +
        "</tgroup></table></conbody></concept>";

    // simpletable с долями 1*:3*:4* → 12,5 %, 37,5 %, 50 %. Выделение колонок 0..1 даёт им по 25 %.
    private const string SimpleWidthsTopic =
        "<concept id=\"c\"><title>Т</title><conbody><simpletable relcolwidth=\"1* 3* 4*\">" +
        "<strow><stentry>A</stentry><stentry>B</stentry><stentry>C</stentry></strow>" +
        "</simpletable></conbody></concept>";

    private static double StarWeight(string? width) =>
        double.TryParse((width ?? string.Empty).TrimEnd('*'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

    private static MenuItem MenuItemNamed(ContextMenu menu, string key) =>
        menu.Items.OfType<MenuItem>().First(item => (string?)item.Header == Loc.T(key));

    private static (Window Window, AuthorView Author, DitaDocument Document, UndoStack Undo, List<string> Descriptions) ShowUndoable(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var undo = new UndoStack();
        var descriptions = new List<string>();
        var author = new AuthorView();
        author.Load(document);
        author.BeforeStructuralEdit += (_, description) =>
        {
            descriptions.Add(description);
            undo.Push(document, description);
        };
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo, descriptions);
    }

    private sealed class NullPdfPrinter : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, bool showHeaderFooter, string? headerText,
            string? footerText) => Task.FromResult<string?>(null);
    }

    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml = SimpleTopic)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private static void AssertSimpleInsideCalsIntact(DitaDocument document)
    {
        var outerEntries = document.Root.Descendants().Where(n => n.Name == "entry" && n.Parent?.Name == "row").ToList();
        Assert.Equal(2, outerEntries.Count);
        Assert.Equal("outer", outerEntries[1].InnerText);
        Assert.Contains(outerEntries[0].Descendants(), n => n.Name == "simpletable");
        var simple = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.Equal(new[] { "H1", "H2", "A", "B", "C", "D" },
            simple.Descendants().Where(n => n.Name == "stentry").Select(n => n.InnerText).ToArray());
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

    [AvaloniaFact]
    public void SelectCellRange_OnCalsInsideSimpletable_SelectsInnerCalsCells()
    {
        var (window, author, document) = Show(NestedTopic);
        var outer = document.Root.Descendants().Single(n => n.Name == "simpletable");
        var inner = document.Root.Descendants().Single(n => n.Name == "table");

        // CALS внутри ячейки simpletable: выделение идёт по внутренней сетке, а не по внешней простой.
        Assert.True(author.SelectCellRange(inner, new CellRange(0, 0, 0, 1)));
        Assert.NotNull(author.SelectedCells);
        Assert.Same(inner, author.SelectedCells!.Value.Table);
        Assert.Equal(new[] { "entry", "entry" }, author.SelectedCellEntries.Select(e => e.Name).ToArray());
        Assert.Equal(new[] { "x1", "x2" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());

        // Внешняя simpletable по-прежнему выделяется своей простой сеткой.
        Assert.True(author.SelectCellRange(outer, new CellRange(0, 0, 0, 1)));
        Assert.NotNull(author.SelectedCells);
        Assert.Same(outer, author.SelectedCells!.Value.Table);
        Assert.Equal(2, author.SelectedCellEntries.Count);
        Assert.All(author.SelectedCellEntries, e => Assert.Equal("stentry", e.Name));
        Assert.Contains("x4", author.SelectedCellEntries[0].InnerText);
        Assert.Equal("outer", author.SelectedCellEntries[1].InnerText);
        window.Close();
    }

    [AvaloniaFact]
    public void Keys_OnSimpletableSelection_AreNotIntercepted_EscapeStillDeselects()
    {
        var (window, author, document) = Show();
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1), focus: true));
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.IsKeyboardFocusWithin);

        var handled = new Dictionary<(Key Key, KeyModifiers Modifiers), bool>();
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Delete or Key.Back or Key.C or Key.X or Key.V or Key.Escape)
            {
                handled[(e.Key, e.KeyModifiers)] = e.Handled;
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        var statuses = new List<string>();
        author.StatusRequested += (_, message) => statuses.Add(message);
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);

        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, null);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.X, RawInputModifiers.Control, PhysicalKey.X, null);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        Dispatcher.UIThread.RunJobs();

        // Delete/Backspace/Ctrl+C/X/V для simpletable не перехватываются и не выдают ложный успех.
        foreach (var (key, modifiers) in new[]
                 {
                     (Key.Delete, KeyModifiers.None), (Key.Back, KeyModifiers.None), (Key.C, KeyModifiers.Control),
                     (Key.X, KeyModifiers.Control), (Key.V, KeyModifiers.Control)
                 })
        {
            Assert.True(handled.TryGetValue((key, modifiers), out var isHandled), $"{key} с {modifiers} дошла до окна");
            Assert.False(isHandled, $"{key} с {modifiers} не должна перехватываться выделением simpletable");
        }

        Assert.Empty(statuses);
        Assert.Empty(undo);
        Assert.Equal(new[] { "H1", "H2", "A", "B", "C", "D" },
            table.Descendants().Where(n => n.Name == "stentry").Select(n => n.InnerText).ToArray());
        Assert.NotNull(author.SelectedCells);
        Assert.Equal(2, author.SelectedCellEntries.Count);

        // Escape по-прежнему снимает выделение.
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(handled[(Key.Escape, KeyModifiers.None)]);
        Assert.Null(author.SelectedCells);
        window.Close();
    }

    [AvaloniaFact]
    public void CellMenu_OnSimpletable_DisablesCalsOnlyActions()
    {
        var (window, author, document) = Show();
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
        var menu = author.BuildCellMenu();
        var items = menu.Items.OfType<MenuItem>().ToList();
        MenuItem Item(string key) => items.First(i => (string?)i.Header == Loc.T(key));

        // Только CALS-действия: наименование таблицы, объединение/разделение, очистка, выравнивание, границы.
        foreach (var key in new[]
                 {
                     "Menu_TableName", "Author_MergeCells", "Menu_SplitCell", "Author_ClearContents",
                     "Author_Align", "Author_Valign", "Menu_Borders"
                 })
        {
            Assert.False(Item(key).IsEnabled, $"«{Loc.T(key)}» недоступно для simpletable");
        }

        // Выделение строки/столбца, выравнивание колонок по ширине и снятие выделения работают для обеих таблиц.
        Assert.True(Item("Menu_SelectRow").IsEnabled);
        Assert.True(Item("Menu_SelectColumn").IsEnabled);
        Assert.True(Item("Author_ClearSelection").IsEnabled);
        Assert.True(Item("Author_EqualColumnWidths").IsEnabled);

        // Выделена одна строка, но два столбца: команды строки работают (TableCommands умеет simpletable),
        // а диапазонные команды столбцов отключены — иначе изменился бы только первый столбец.
        Assert.True(Item("Menu_InsertRowAbove").IsEnabled);
        Assert.True(Item("Menu_InsertRowBelow").IsEnabled);
        Assert.True(Item("Menu_DeleteRow").IsEnabled);
        Assert.False(Item("Menu_InsertColumnLeft").IsEnabled);
        Assert.False(Item("Menu_InsertColumnRight").IsEnabled);
        Assert.False(items.First(i => (string?)i.Header == Loc.T("Author_DeleteColumns0", 2)).IsEnabled);

        // Одна ячейка — и команды столбцов для simpletable снова доступны.
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 0)));
        var singleMenu = author.BuildCellMenu();
        var singleItems = singleMenu.Items.OfType<MenuItem>().ToList();
        foreach (var key in new[] { "Menu_InsertRowAbove", "Menu_InsertRowBelow", "Menu_DeleteRow",
                     "Menu_InsertColumnLeft", "Menu_InsertColumnRight", "Menu_DeleteColumn" })
        {
            Assert.True(singleItems.First(i => (string?)i.Header == Loc.T(key)).IsEnabled, $"«{Loc.T(key)}» доступно для одной ячейки simpletable");
        }

        // Одна колонка — выравнивание колонок недоступно и простой таблице.
        Assert.False(singleItems.First(i => (string?)i.Header == Loc.T("Author_EqualColumnWidths")).IsEnabled);

        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
        var currentMenu = author.BuildCellMenu();
        var clearItem = currentMenu.Items.OfType<MenuItem>().First(i => (string?)i.Header == Loc.T("Author_ClearContents"));

        // Даже программный щелчок по недоступной «Очистить содержимое» не даёт ложного успеха и не меняет ячейки.
        var statuses = new List<string>();
        author.StatusRequested += (_, message) => statuses.Add(message);
        clearItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(Loc.T("Author_CellContentsCleared"), statuses);
        Assert.Equal(new[] { "H1", "H2", "A", "B", "C", "D" },
            table.Descendants().Where(n => n.Name == "stentry").Select(n => n.InnerText).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public void CellMenu_OnCals_KeepsCalsOnlyActionsEnabled()
    {
        var (window, author, document) = Show(CalsTopic);
        var table = document.Root.Descendants().Single(n => n.Name == "table");
        Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 1)));
        var menu = author.BuildCellMenu();
        var items = menu.Items.OfType<MenuItem>().ToList();
        MenuItem Item(string key) => items.First(i => (string?)i.Header == Loc.T(key));

        foreach (var key in new[] { "Menu_TableName", "Author_ClearContents", "Author_Align", "Author_Valign", "Menu_Borders" })
        {
            Assert.True(Item(key).IsEnabled, $"«{Loc.T(key)}» доступно для CALS");
        }

        // Две колонки выделены — выравнивание по ширине доступно и в CALS.
        Assert.True(Item("Author_EqualColumnWidths").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Keys_OnSimpletableInsideCals_AreNotIntercepted_AndClearCutDoNotTouchOuterEntry()
    {
        var (window, author, document) = Show(SimpleInsideCalsTopic);
        var simple = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(simple, new CellRange(0, 0, 0, 1), focus: true));
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.IsKeyboardFocusWithin);
        Assert.Equal(new[] { "H1", "H2" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());

        var handled = new Dictionary<(Key Key, KeyModifiers Modifiers), bool>();
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Delete or Key.Back or Key.C or Key.X or Key.V or Key.Escape)
            {
                handled[(e.Key, e.KeyModifiers)] = e.Handled;
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        var statuses = new List<string>();
        author.StatusRequested += (_, message) => statuses.Add(message);
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);

        foreach (var (key, modifiers, physical) in new[]
                 {
                     (Key.Delete, RawInputModifiers.None, PhysicalKey.Delete),
                     (Key.Back, RawInputModifiers.None, PhysicalKey.Backspace),
                     (Key.C, RawInputModifiers.Control, PhysicalKey.C),
                     (Key.X, RawInputModifiers.Control, PhysicalKey.X),
                     (Key.V, RawInputModifiers.Control, PhysicalKey.V)
                 })
        {
            window.KeyPress(key, modifiers, physical, null);
            Dispatcher.UIThread.RunJobs();
        }

        // Вложенная в CALS простая таблица не считается CALS: клавиши не перехвачены, внешняя ячейка цела.
        foreach (var (key, modifiers) in new[]
                 {
                     (Key.Delete, KeyModifiers.None), (Key.Back, KeyModifiers.None), (Key.C, KeyModifiers.Control),
                     (Key.X, KeyModifiers.Control), (Key.V, KeyModifiers.Control)
                 })
        {
            Assert.True(handled.TryGetValue((key, modifiers), out var isHandled), $"{key} с {modifiers} дошла до окна");
            Assert.False(isHandled, $"{key} с {modifiers} не должна перехватываться вложенной simpletable");
        }

        Assert.Empty(statuses);
        Assert.Empty(undo);
        AssertSimpleInsideCalsIntact(document);
        Assert.Equal(new[] { "H1", "H2" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());

        // Прямые CALS-only вызовы поверхности тоже не должны попасть во внешнюю таблицу.
        var before = document.ToXmlString();
        Assert.False(author.Surface.ClearSelectedCells());
        Assert.Null(author.Surface.CopySelectedCells(cut: false));
        Assert.Null(author.Surface.CopySelectedCells(cut: true));
        Assert.False(author.Surface.SetCellValign("middle"));
        Assert.Null(author.Surface.SetCellBorders(BorderEdges.All));
        Assert.Equal(before, document.ToXmlString());
        AssertSimpleInsideCalsIntact(document);
        Assert.Empty(undo);
        Assert.Empty(statuses);

        // Escape по-прежнему снимает выделение.
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(handled[(Key.Escape, KeyModifiers.None)]);
        Assert.Null(author.SelectedCells);
        window.Close();
    }

    [AvaloniaFact]
    public void CellMenu_OnSimpletableInsideCals_DisablesCalsOnlyActions_OuterCalsStillHasThem()
    {
        var (window, author, document) = Show(SimpleInsideCalsTopic);
        var simple = document.Root.Descendants().Single(n => n.Name == "simpletable");
        var outer = document.Root.Descendants().Single(n => n.Name == "table");
        Assert.True(author.SelectCellRange(simple, new CellRange(0, 0, 0, 1)));
        var menu = author.BuildCellMenu();
        var items = menu.Items.OfType<MenuItem>().ToList();
        MenuItem Item(string key) => items.First(i => (string?)i.Header == Loc.T(key));

        foreach (var key in new[]
                 {
                     "Menu_TableName", "Author_MergeCells", "Menu_SplitCell", "Author_ClearContents",
                     "Author_Align", "Author_Valign", "Menu_Borders"
                 })
        {
            Assert.False(Item(key).IsEnabled, $"«{Loc.T(key)}» недоступно для вложенной simpletable");
        }

        Assert.True(Item("Menu_SelectRow").IsEnabled);
        Assert.True(Item("Menu_SelectColumn").IsEnabled);
        Assert.True(Item("Author_ClearSelection").IsEnabled);

        // Программный щелчок по недоступной очистке не меняет внешнюю CALS-ячейку.
        var before = document.ToXmlString();
        var statuses = new List<string>();
        author.StatusRequested += (_, message) => statuses.Add(message);
        Item("Author_ClearContents").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(Loc.T("Author_CellContentsCleared"), statuses);
        Assert.Equal(before, document.ToXmlString());
        AssertSimpleInsideCalsIntact(document);

        // Сама внешняя CALS-таблица остаётся CALS: её меню по-прежнему с CALS-пунктами.
        Assert.True(author.SelectCellRange(outer, new CellRange(0, 0, 0, 1)));
        var outerMenu = author.BuildCellMenu();
        var outerItems = outerMenu.Items.OfType<MenuItem>().ToList();
        foreach (var key in new[] { "Menu_TableName", "Author_ClearContents", "Author_Align", "Author_Valign", "Menu_Borders" })
        {
            Assert.True(outerItems.First(i => (string?)i.Header == Loc.T(key)).IsEnabled, $"«{Loc.T(key)}» доступно для внешней CALS");
        }

        window.Close();
    }

    [AvaloniaFact]
    public void ToolbarAlignment_OnSimpletableMultiCellSelection_DoesNotAlignOnlyFirstCell()
    {
        // Обычная simpletable: диапазон из двух ячеек не должен выровнять только CurrentNode/первую ячейку.
        var (window, author, document) = Show();
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
        var before = document.ToXmlString();
        Assert.False(author.Surface.SetCurrentBlockFormat(TextFormatting.AlignPrefix, "align-center"));
        Assert.Equal(before, document.ToXmlString());
        window.Close();

        // Вложенная в CALS simpletable: то же самое, и внешние entry не получают @align.
        var (window2, author2, document2) = Show(SimpleInsideCalsTopic);
        var simple = document2.Root.Descendants().Single(n => n.Name == "simpletable");
        var outer = document2.Root.Descendants().Single(n => n.Name == "table");
        Assert.True(author2.SelectCellRange(simple, new CellRange(0, 0, 0, 1)));
        var before2 = document2.ToXmlString();
        Assert.False(author2.Surface.SetCurrentBlockFormat(TextFormatting.AlignPrefix, "align-center"));
        Assert.Equal(before2, document2.ToXmlString());
        Assert.All(outer.DescendantsAndSelf().Where(n => n.Name == "entry"), e => Assert.Null(e.GetAttribute("align")));
        Assert.All(outer.DescendantsAndSelf().Where(n => n.Name == "entry"), e => Assert.Null(e.GetAttribute("outputclass")));
        window2.Close();
    }

    [AvaloniaFact]
    public void ParagraphSettingsAlignment_OnSimpletableMultiCellSelection_DoesNotPartiallyFormat()
    {
        // Обычная simpletable: «Параметры абзаца» (SetBlockFormats) не меняют только первую ячейку диапазона.
        var (window, author, document) = Show();
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        var before = document.ToXmlString();
        Assert.False(author.Surface.SetBlockFormats(new[] { (TextFormatting.AlignPrefix, "align-center") }));
        Assert.Equal(before, document.ToXmlString());
        Assert.Empty(undo);
        // Тот же отказ и для набора групп, как их передаёт ParagraphSettings (выравнивание + отступ).
        Assert.False(author.Surface.SetBlockFormats(new[]
        {
            (TextFormatting.AlignPrefix, "align-center"),
            (ParagraphFormatting.IndentLeftPrefix, "indent-left-20")
        }));
        Assert.Equal(before, document.ToXmlString());
        Assert.Empty(undo);
        window.Close();

        // Вложенная в CALS simpletable: ни её первая ячейка, ни внешние entry не меняются.
        var (window2, author2, document2) = Show(SimpleInsideCalsTopic);
        var simple = document2.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author2.SelectCellRange(simple, new CellRange(0, 0, 0, 1)));
        var undo2 = new List<string>();
        author2.BeforeStructuralEdit += (_, description) => undo2.Add(description);
        var before2 = document2.ToXmlString();
        Assert.False(author2.Surface.SetBlockFormats(new[] { (TextFormatting.AlignPrefix, "align-center") }));
        Assert.Equal(before2, document2.ToXmlString());
        Assert.Empty(undo2);
        Assert.All(document2.Root.Descendants().Where(n => n.Name == "entry"), e => Assert.Null(e.GetAttribute("align")));
        Assert.All(simple.Descendants().Where(n => n.Name == "stentry"), e => Assert.Null(e.GetAttribute("outputclass")));
        window2.Close();
    }

    [AvaloniaFact]
    public void ParagraphSettings_OnSimpletableSingleCell_StillApplies_AndCalsBehaviorUnchanged()
    {
        // Одна ячейка simpletable: прежний блочный путь работает и по-прежнему даёт одну правку.
        var (window, author, document) = Show();
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 0)));
        var cell = author.SelectedCellEntries.Single();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        Assert.True(author.Surface.SetBlockFormats(new[] { (TextFormatting.AlignPrefix, "align-center") }));
        Assert.Equal("align-center", cell.GetAttribute("outputclass"));
        Assert.Equal(new[] { Loc.T("Msg_ParagraphSettings") }, undo);
        window.Close();

        // CALS: guard не срабатывает — SetBlockFormats, как и раньше, работает через CurrentNode.
        var (window2, author2, document2) = Show(CalsTopic);
        var cals = document2.Root.Descendants().Single(n => n.Name == "table");
        Assert.True(author2.SelectCellRange(cals, new CellRange(0, 0, 0, 1)));
        var entry = author2.SelectedCellEntries[0];
        Assert.True(author2.Surface.SetBlockFormats(new[] { (TextFormatting.AlignPrefix, "align-center") }));
        Assert.Equal("center", entry.GetAttribute("align"));
        window2.Close();

        // Та же одна ячейка simpletable через SetCurrentBlockFormat — прежний блочный путь.
        var (window3, author3, document3) = Show();
        var table3 = document3.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author3.SelectCellRange(table3, new CellRange(1, 1, 0, 0)));
        var cell3 = author3.SelectedCellEntries.Single();
        Assert.True(author3.Surface.SetCurrentBlockFormat(TextFormatting.AlignPrefix, "align-center"));
        Assert.Equal("align-center", cell3.GetAttribute("outputclass"));
        window3.Close();
    }

    [AvaloniaFact]
    public void OtherFormattingPaths_OnSimpletableMultiCellSelection_DoNotPartiallyFormat()
    {
        // Форматирование остальными публичными путями поверхности не должно менять только первую ячейку диапазона.
        var (window, author, document) = Show();
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        var before = document.ToXmlString();

        Assert.False(author.Surface.ApplyTextFormat(TextFormatting.SizePrefix, "size-18"));
        Assert.False(author.Surface.ToggleCurrentInline("b"));
        Assert.False(author.Surface.WrapCurrentInline("b"));
        Assert.Null(author.Surface.ToggleCurrentOutputClass("page-break-before"));
        Assert.Equal(before, document.ToXmlString());
        Assert.Empty(undo);
        window.Close();
    }

    [AvaloniaFact]
    public void CellMenu_EqualColumnWidths_OnCals_EqualizesReselectsAndUndoes()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(CalsWidthsTopic);
        var table = document.Root.Descendants().Single(n => n.Name == "table");
        var before = document.ToXmlString();
        Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 1, 2)));
        var statuses = new List<string>();
        author.StatusRequested += (_, message) => statuses.Add(message);

        var item = MenuItemNamed(author.BuildCellMenu(), "Author_EqualColumnWidths");
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var widths = table.Descendants().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colwidth")!).ToArray();
        Assert.Equal("10*", widths[0]);
        Assert.Equal("40*", widths[3]);
        Assert.InRange(StarWeight(widths[1]), 24.99, 25.01);
        Assert.InRange(StarWeight(widths[2]), 24.99, 25.01);
        Assert.Equal(new[] { "a", "b", "c", "d" },
            table.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText).ToArray());

        Assert.Same(table, author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 1, 2), author.SelectedCells!.Value.Range);
        Assert.Equal(new[] { "b", "c" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());
        Assert.Equal(new[] { Loc.T("Msg_EqualTableColumns") }, descriptions);
        Assert.Contains(Loc.T("Author_EqualColumnWidthsDone"), statuses);

        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public void CellMenu_EqualColumnWidths_OnSimpletable_EqualizesReselectsAndUndoes()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(SimpleWidthsTopic);
        var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
        var before = document.ToXmlString();
        Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 1)));
        var statuses = new List<string>();
        author.StatusRequested += (_, message) => statuses.Add(message);

        var item = MenuItemNamed(author.BuildCellMenu(), "Author_EqualColumnWidths");
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var tokens = (table.GetAttribute("relcolwidth") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, tokens.Length);
        Assert.InRange(StarWeight(tokens[0]), 24.99, 25.01);
        Assert.InRange(StarWeight(tokens[1]), 24.99, 25.01);
        Assert.InRange(StarWeight(tokens[2]), 49.99, 50.01);
        Assert.Equal(new[] { "A", "B", "C" },
            table.Descendants().Where(n => n.Name == "stentry").Select(n => n.InnerText).ToArray());

        Assert.Same(table, author.SelectedCells!.Value.Table);
        Assert.Equal(new CellRange(0, 0, 0, 1), author.SelectedCells!.Value.Range);
        Assert.Equal(new[] { "A", "B" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());
        Assert.Equal(new[] { Loc.T("Msg_EqualTableColumns") }, descriptions);
        Assert.Contains(Loc.T("Author_EqualColumnWidthsDone"), statuses);

        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public void EqualColumnWidths_RequiresAtLeastTwoColumns_AndNoOpDoesNotPushSnapshot()
    {
        foreach (var (topic, tableName, column) in new[]
                 {
                     (CalsWidthsTopic, "table", 1),
                     (SimpleWidthsTopic, "simpletable", 0)
                 })
        {
            var (window, author, document, undo, descriptions) = ShowUndoable(topic);
            var table = document.Root.Descendants().Single(n => n.Name == tableName);
            var before = document.ToXmlString();

            // Без выделения прямой вызов — false, снимка и изменения XML нет.
            Assert.False(author.Surface.EqualizeSelectedColumns());
            Assert.Empty(descriptions);
            Assert.False(undo.CanUndo);
            Assert.Equal(before, document.ToXmlString());

            // Одна колонка: пункт меню недоступен, прямой вызов — false до снимка.
            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, column, column)));
            var item = MenuItemNamed(author.BuildCellMenu(), "Author_EqualColumnWidths");
            Assert.False(item.IsEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(author.Surface.EqualizeSelectedColumns());
            Assert.Empty(descriptions);
            Assert.False(undo.CanUndo);
            Assert.Equal(before, document.ToXmlString());
            Assert.Equal(new CellRange(0, 0, column, column), author.SelectedCells!.Value.Range);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DocumentView_EqualColumnWidths_OnSimpletable_GoesThroughSurfaceAndUndoRestores()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "DitaStudioTableEqualize", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(projectRoot);
        try
        {
            var document = DitaDocument.Parse(SimpleWidthsTopic);
            var project = new DitaProject(projectRoot);
            var pane = new DocumentView(project, document, new NullPdfPrinter());
            var window = new Window { Width = 900, Height = 700, Content = pane };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var author = pane.AuthorEditor;
            var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
            var before = document.ToXmlString();
            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 1)));

            // Тот же путь, которым команду зовёт оболочка: интерфейс вкладки и поверхность «Автора».
            IDocumentView view = pane;
            Assert.False(pane.Undo.CanUndo);
            Assert.True(view.EqualizeSelectedColumns());
            Dispatcher.UIThread.RunJobs();

            var tokens = (table.GetAttribute("relcolwidth") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.InRange(StarWeight(tokens[0]), 24.99, 25.01);
            Assert.InRange(StarWeight(tokens[1]), 24.99, 25.01);
            Assert.InRange(StarWeight(tokens[2]), 49.99, 50.01);
            Assert.Equal(new CellRange(0, 0, 0, 1), author.SelectedCells!.Value.Range);
            Assert.True(pane.Undo.CanUndo);
            Assert.Equal(Loc.T("Msg_EqualTableColumns"), pane.Undo.NextUndoDescription);

            pane.PerformUndo();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, document.ToXmlString());
            window.Close();
            pane.Dispose();
        }
        finally
        {
            try { Directory.Delete(projectRoot, true); } catch (IOException) { }
        }
    }

    [AvaloniaFact]
    public void PartialColspecs_AreVisibleToSelection_AndMenuEqualizeCompletesThem()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"4\">" +
            "<colspec colname=\"c3\" colnum=\"1\" colwidth=\"1*\"/><colspec colname=\"c4\" colnum=\"2\" colwidth=\"3*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row>" +
            "<row><entry>e</entry><entry>f</entry><entry>g</entry><entry>h</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var table = document.Root.Descendants().Single(n => n.Name == "table");

        // Отрисованная сетка «Автора» тоже строится на все четыре колонки, а не только на два colspec.
        var renderedHandles = author.GetVisualDescendants().OfType<Border>().Where(b => b.Tag is "column-handle").ToList();
        Assert.Equal(3, renderedHandles.Count);
        var renderedGrid = Assert.IsType<Grid>(renderedHandles[0].Parent);
        Assert.Equal(4, renderedGrid.ColumnDefinitions.Count);
        Assert.Equal(new[] { 0, 1, 2 }, renderedHandles.Select(Grid.GetColumn).OrderBy(column => column).ToArray());

        // Колонки 2..3 существуют только как ячейки: сетка обязана их видеть, иначе выделить и выровнять их нельзя.
        Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 2, 3)));
        Assert.Equal(new CellRange(1, 1, 2, 3), author.SelectedCells!.Value.Range);
        Assert.Equal(new[] { "g", "h" }, author.SelectedCellEntries.Select(e => e.InnerText).ToArray());

        var item = MenuItemNamed(author.BuildCellMenu(), "Author_EqualColumnWidths");
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var specs = table.Descendants().Where(n => n.Name == "colspec").ToList();
        Assert.Equal(4, specs.Count);
        var names = specs.Select(s => s.GetAttribute("colname")).ToArray();
        Assert.All(names, n => Assert.False(string.IsNullOrEmpty(n)));
        Assert.Equal(4, names.Distinct().Count());
        Assert.Equal(new[] { "c3", "c4" }, names.Take(2).ToArray());
        // Существующие доли 1* и 3* сохранены, отсутствовавшим колонкам — вес 1*; выделенные 2..3 равны.
        var percents = specs.Select(s => StarWeight(s.GetAttribute("colwidth"))).ToArray();
        Assert.InRange(percents.Sum(), 99.99, 100.01);
        Assert.InRange(percents[0], 16.65, 16.68);
        Assert.InRange(percents[1], 49.99, 50.01);
        Assert.InRange(percents[2], 16.65, 16.68);
        Assert.InRange(percents[3], 16.65, 16.68);
        Assert.Equal(new[] { "a", "b", "c", "d", "e", "f", "g", "h" },
            table.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText).ToArray());
        Assert.Equal(new CellRange(1, 1, 2, 3), author.SelectedCells!.Value.Range);
        window.Close();
    }

    private const string ProductTopic =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"3\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
        "<row product=\"Бета\"><entry product=\"Гамма\">a<b product=\"Дельта\">b</b></entry><entry>c</entry><entry>d</entry></row>" +
        "<row><entry>e</entry><entry>f</entry><entry>g</entry></row></tbody></tgroup></table></conbody></concept>";

    private const string PlainTableTopic =
        "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"3\">" +
        "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
        "<row><entry>a</entry><entry>b</entry><entry>c</entry></row>" +
        "<row><entry>d</entry><entry>e</entry><entry>f</entry></row>" +
        "</tbody></tgroup></table></conbody></concept>";

    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJ0lEQVR4nGM8oaHBMBCAaUBsHbV41OJRi0ctHrV41OJRi0ctHhAAABx5AUDfR9jWAAAAAElFTkSuQmCC";

    private static (DitaProject Project, string Root) ProductProject(params string[] products)
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTableProduct", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var project = new DitaProject(root);
        project.SetProducts(products.Select(name => new ProductInfo(name)));
        return (project, root);
    }

    private static void DeleteProject(string root)
    {
        try
        {
            Directory.Delete(root, true);
        }
        catch (IOException)
        {
        }
    }

    private static (Window Window, AuthorView Author, DitaDocument Document, UndoStack Undo, List<string> Descriptions,
        DitaProject Project, string Root) ShowWithProducts(string xml, params string[] products)
    {
        var (project, root) = ProductProject(products);
        var (window, author, document, undo, descriptions) = ShowUndoable(xml);
        author.Project = project;
        return (window, author, document, undo, descriptions, project, root);
    }

    private static PublishOptions OnlyProduct(string product)
    {
        var options = new PublishOptions();
        options.ExcludeUnlistedConditions.Add("product");
        options.IncludeConditions["product"] = new HashSet<string> { product };
        return options;
    }

    // Видимость узла при обходе дерева публикации: узел виден, только когда включён он сам и все его предки.
    private static bool VisibleFor(DitaNode node, PublishOptions options) =>
        PublishFilter.IsIncluded(node, options) && (node.Parent is null || VisibleFor(node.Parent, options));

    [AvaloniaFact]
    public void CellMenu_DoesNotOfferProductSubmenu()
    {
        var (window, author, document, _, _, _, root) = ShowWithProducts(PlainTableTopic, "Альфа", "Бета");
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 2)));
            var menu = author.BuildCellMenu();
            Assert.DoesNotContain(menu.Items.OfType<MenuItem>(),
                item => (string?)item.Header == Loc.T("Author_Product"));
        }
        finally
        {
            window.Close();
            DeleteProject(root);
        }
    }

    [AvaloniaFact]
    public void ProductAssignment_WholeRow_ShowsRowNote_AndUndoes()
    {
        var (window, author, document, undo, descriptions, _, root) = ShowWithProducts(ProductTopic, "Альфа", "Бета");
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            var before = document.ToXmlString();
            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 2)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Альфа"));
            Dispatcher.UIThread.RunJobs();

            var rows = table.Descendants().Where(n => n.Name == "row").ToList();
            Assert.Equal("Альфа", rows[0].GetAttribute("product"));
            Assert.All(rows[0].Descendants(), n => Assert.Null(n.GetAttribute("product")));
            Assert.Null(rows[1].GetAttribute("product"));
            Assert.Equal(new[] { "ab", "c", "d", "e", "f", "g" },
                table.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText).ToArray());
            Assert.Same(table, author.SelectedCells!.Value.Table);
            Assert.Equal(new CellRange(0, 0, 0, 2), author.SelectedCells!.Value.Range);
            Assert.Equal(new[] { "ab", "c", "d" }, author.SelectedCellEntries.Select(n => n.InnerText).ToArray());
            Assert.Equal(new[] { Loc.T("Msg_AssignProductToTableSelection") }, descriptions);

            // Пометка строки видна только у первой ячейки строки; у второй-третьей её нет.
            var notes = AuthorNotes.In(author);
            Assert.Single(notes);
            Assert.Equal($"product: Альфа · {Loc.T("Author_TableRow")}", notes[0]);

            Assert.True(undo.Undo(document));
            author.Load(document);
            Assert.Equal(before, document.ToXmlString());
            Assert.False(undo.CanUndo);
        }
        finally
        {
            window.Close();
            DeleteProject(root);
        }
    }

    [AvaloniaFact]
    public void SetSelectedCellsProduct_AlreadySetOnRow_ClearsNestedProduct_WithOneUndo()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row product=\"Альфа\"><entry product=\"Своя\">a</entry><entry>b</entry></row>" +
            "<row><entry>c</entry><entry>d</entry></row></tbody></tgroup></table></conbody></concept>");
        try
        {
            var tgroup = document.Root.Descendants().Single(n => n.Name == "tgroup");
            var grid = CellGrid.Of(tgroup)!;
            var before = document.ToXmlString();
            Assert.True(author.SelectCellRange(tgroup, grid.WholeRow(0)));

            Assert.True(author.Surface.SetSelectedCellsProduct("Альфа", true));
            Dispatcher.UIThread.RunJobs();

            var row = tgroup.Descendants().First(n => n.Name == "row");
            Assert.Equal("Альфа", row.GetAttribute("product"));
            Assert.All(row.Descendants(), n => Assert.Null(n.GetAttribute("product")));
            Assert.Single(descriptions);
            Assert.Equal(Loc.T("Msg_AssignProductToTableSelection"), undo.NextUndoDescription);
            Assert.True(undo.Undo(document));
            Assert.Equal(before, document.ToXmlString());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ProductAssignment_PartialSelection_AssignsCellsNotRow_AndUndoes()
    {
        var (window, author, document, undo, descriptions, _, root) = ShowWithProducts(PlainTableTopic, "Альфа", "Бета");
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            var before = document.ToXmlString();
            Assert.True(author.SelectCellRange(table, new CellRange(1, 1, 0, 1)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Бета"));
            Dispatcher.UIThread.RunJobs();

            var rows = table.Descendants().Where(n => n.Name == "row").ToList();
            Assert.Null(rows[1].GetAttribute("product"));
            Assert.Equal(new[] { "Бета", "Бета", null },
                rows[1].ElementChildren().Select(entry => entry.GetAttribute("product")).ToArray());
            Assert.All(rows[0].ElementChildren(), entry => Assert.Null(entry.GetAttribute("product")));
            Assert.Equal(new[] { "a", "b", "c", "d", "e", "f" },
                table.Descendants().Where(n => n.Name == "entry").Select(n => n.InnerText).ToArray());
            Assert.Equal(new CellRange(1, 1, 0, 1), author.SelectedCells!.Value.Range);
            Assert.Equal(new[] { "d", "e" }, author.SelectedCellEntries.Select(n => n.InnerText).ToArray());
            Assert.Equal(new[] { Loc.T("Msg_AssignProductToTableSelection") }, descriptions);

            // Ячейки показывают свой product; пометки строки нет, потому что строка не получила product.
            var notes = AuthorNotes.In(author);
            Assert.Equal(2, notes.Count);
            Assert.All(notes, note => Assert.Equal("product: Бета", note));
            Assert.DoesNotContain(notes, note => note.Contains(Loc.T("Author_TableRow")));

            Assert.True(undo.Undo(document));
            author.Load(document);
            Assert.Equal(before, document.ToXmlString());
            Assert.False(undo.CanUndo);
        }
        finally
        {
            window.Close();
            DeleteProject(root);
        }
    }

    [AvaloniaFact]
    public void ProductAssignment_OnSimpletable_AssignsHeaderCellsAndBodyRow_WithNotesAndUndo()
    {
        var (window, author, document, undo, descriptions, _, root) = ShowWithProducts(SimpleTopic, "Альфа", "Бета");
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
            var grid = TableCellGrid.Of(table)!;
            var before = document.ToXmlString();
            // Шапка simpletable: цели — ячейки, а не sthead; у ячеек своя пометка, пометки строки нет.
            Assert.True(author.SelectCellRange(table, grid.WholeRow(0)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Альфа"));
            Dispatcher.UIThread.RunJobs();
            var head = table.ElementChildren().Single(n => n.Name == "sthead");
            Assert.Null(head.GetAttribute("product"));
            Assert.All(head.ElementChildren(), entry => Assert.Equal("Альфа", entry.GetAttribute("product")));
            var headerNotes = AuthorNotes.In(author);
            Assert.Equal(2, headerNotes.Count);
            Assert.All(headerNotes, note => Assert.Equal("product: Альфа", note));
            var afterHeader = document.ToXmlString();

            // Строка тела: цель — strow, вложенный product снят; пометка строки только у первой ячейки.
            Assert.True(author.SelectCellRange(table, grid.WholeRow(1)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Бета"));
            Dispatcher.UIThread.RunJobs();
            var body = table.ElementChildren().Where(n => n.Name == "strow").ToList();
            Assert.Equal("Бета", body[0].GetAttribute("product"));
            Assert.All(body[0].ElementChildren(), entry => Assert.Null(entry.GetAttribute("product")));
            Assert.Null(body[1].GetAttribute("product"));
            Assert.All(body[1].ElementChildren(), entry => Assert.Null(entry.GetAttribute("product")));
            Assert.Equal(new[] { "H1", "H2", "A", "B", "C", "D" },
                table.Descendants().Where(n => n.Name == "stentry").Select(n => n.InnerText).ToArray());
            Assert.Equal(new CellRange(1, 1, 0, 1), author.SelectedCells!.Value.Range);
            Assert.Equal(new[] { "A", "B" }, author.SelectedCellEntries.Select(n => n.InnerText).ToArray());
            var notes = AuthorNotes.In(author);
            Assert.Equal(3, notes.Count);
            Assert.Equal(2, notes.Count(note => note == "product: Альфа"));
            Assert.Single(notes, note => note == $"product: Бета · {Loc.T("Author_TableRow")}");
            Assert.Equal(2, descriptions.Count(description => description == Loc.T("Msg_AssignProductToTableSelection")));

            Assert.True(undo.Undo(document));
            author.Load(document);
            Assert.Equal(afterHeader, document.ToXmlString());
            Assert.True(undo.CanUndo);
            Assert.True(undo.Undo(document));
            author.Load(document);
            Assert.Equal(before, document.ToXmlString());
            Assert.False(undo.CanUndo);
        }
        finally
        {
            window.Close();
            DeleteProject(root);
        }
    }

    [AvaloniaFact]
    public void ProductNote_OnMergedRow_ShownOnce_CellNoteKept_AndHeaderHasNoRowNote()
    {
        const string xml =
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
            "<row product=\"Альфа\"><entry namest=\"c1\" nameend=\"c3\" product=\"Своя\">a</entry></row>" +
            "<row product=\"Бета\"><entry product=\"Своя\">b</entry><entry>c</entry><entry>d</entry></row>" +
            "</tbody></tgroup></table>" +
            "<simpletable><sthead product=\"Шапка\"><stentry>h1</stentry><stentry>h2</stentry></sthead>" +
            "<strow product=\"Альфа\"><stentry>s1</stentry><stentry>s2</stentry></strow></simpletable>" +
            "</conbody></concept>";
        var (window, author, document) = Show(xml);
        try
        {
            var rowSuffix = Loc.T("Author_TableRow");
            var notes = AuthorNotes.In(author);
            Assert.Equal(3, notes.Count);
            // Объединённая ячейка на всю строку: её собственная пометка и одна пометка строки, без повторов по колонкам.
            Assert.Contains(notes, note => note == $"product: Своя · product: Альфа · {rowSuffix}");
            Assert.Contains(notes, note => note == $"product: Своя · product: Бета · {rowSuffix}");
            // Первая ячейка тела simpletable: одна пометка строки; sthead — контейнер шапки, а не строка.
            Assert.Contains(notes, note => note == $"product: Альфа · {rowSuffix}");
            Assert.DoesNotContain(notes, note => note.Contains("Шапка"));

            // Явная команда «Выделить строку» даже с одной объединённой ячейкой назначает цель-row; пометка не дублируется.
            var table = document.Root.Descendants().First(n => n.Name == "table");
            var grid = TableCellGrid.Of(table)!;
            Assert.True(author.SelectCellRange(table, grid.WholeRow(0), wholeRow: true));
            Assert.True(author.Surface.AssignProductToSelectedCells("Гамма"));
            Dispatcher.UIThread.RunJobs();
            var row = table.Descendants().First(n => n.Name == "row");
            Assert.Equal("Гамма", row.GetAttribute("product"));
            Assert.Null(row.ElementChildren().Single().GetAttribute("product"));
            notes = AuthorNotes.In(author);
            Assert.Equal(3, notes.Count);
            Assert.Equal(1, notes.Count(note => note.Contains("product: Гамма")));
            Assert.Contains(notes, note => note == $"product: Гамма · {rowSuffix}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Product_OnSingleFullWidthCell_GoesToCell_NotRow()
    {
        const string xml =
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"3\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/>" +
            "<tbody><row><entry namest=\"c1\" nameend=\"c3\" product=\"Старое\">a<ph>x</ph></entry></row>" +
            "</tbody></tgroup></table></conbody></concept>";
        var (window, author, document) = Show(xml);
        try
        {
            var table = document.Root.Descendants().First(n => n.Name == "table");
            var grid = TableCellGrid.Of(table)!;
            var row = table.Descendants().First(n => n.Name == "row");
            var entry = row.ElementChildren().Single(n => n.Name == "entry");
            Assert.True(author.SelectCellRange(table, grid.WholeRow(0)));
            Assert.False(author.SelectedCellsAreWholeRow);
            Assert.True(author.Surface.SetSelectedCellsProduct("Гамма", present: true));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Старое Гамма", entry.GetAttribute("product"));
            Assert.Null(row.GetAttribute("product"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductNote_OnStructuralCell_ShownOnFirstCell_KeepsCellNoteAndContent(bool simpleTable)
    {
        var xml = simpleTable
            ? "<concept id=\"c\"><title>Т</title><conbody><simpletable relcolwidth=\"1* 1*\">" +
              "<strow product=\"Альфа\"><stentry product=\"Своя\"><p>Первый абзац.</p></stentry><stentry><p>сосед</p></stentry></strow>" +
              "<strow product=\"Бета\"><stentry><p>обычный</p></stentry><stentry><p>сосед</p></stentry></strow>" +
              "</simpletable></conbody></concept>"
            : "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
              "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
              "<row product=\"Альфа\"><entry product=\"Своя\"><p>Первый абзац.</p></entry><entry><p>сосед</p></entry></row>" +
              "<row product=\"Бета\"><entry><p>обычный</p></entry><entry><p>сосед</p></entry></row>" +
              "</tbody></tgroup></table></conbody></concept>";
        var (window, author, document) = Show(xml);
        try
        {
            var rowSuffix = Loc.T("Author_TableRow");
            // entry/stentry > p — структурная ветка BuildContainer: пометка строки и своя пометка ячейки видны.
            var notes = AuthorNotes.In(author);
            Assert.Equal(2, notes.Count);
            Assert.Contains(notes, note => note == $"product: Своя · product: Альфа · {rowSuffix}");
            Assert.Contains(notes, note => note == $"product: Бета · {rowSuffix}");
            var firstParagraph = document.Root.Descendants().First(n => n.Name == "p");
            Assert.NotNull(author.EditorFor(firstParagraph));

            var table = document.Root.Descendants().First(n => n.Name == (simpleTable ? "simpletable" : "table"));
            var grid = TableCellGrid.Of(table)!;
            Assert.True(author.SelectCellRange(table, grid.WholeRow(0)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Гамма"));
            Dispatcher.UIThread.RunJobs();

            var row = document.Root.Descendants().First(n => n.Name == (simpleTable ? "strow" : "row"));
            Assert.Equal("Гамма", row.GetAttribute("product"));
            notes = AuthorNotes.In(author);
            Assert.Equal(2, notes.Count);
            Assert.Contains(notes, note => note == $"product: Гамма · {rowSuffix}");
            Assert.Contains(notes, note => note == $"product: Бета · {rowSuffix}");
            Assert.NotNull(author.EditorFor(document.Root.Descendants().First(n => n.Name == "p")));
            Assert.Equal(new CellRange(0, 0, 0, 1), author.SelectedCells!.Value.Range);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProductNote_OnLoneImageFirstCell_ShownOnFirstCell_AndImageStillRendered(bool simpleTable)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioCellProductNote", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(Png));
            var xml = simpleTable
                ? "<concept id=\"c\"><title>Т</title><conbody><simpletable relcolwidth=\"1* 1*\">" +
                  "<strow product=\"Альфа\"><stentry><image href=\"pic.png\" width=\"800px\"/></stentry><stentry>сосед</stentry></strow>" +
                  "<strow product=\"Бета\"><stentry>обычный</stentry><stentry>сосед</stentry></strow>" +
                  "</simpletable></conbody></concept>"
                : "<concept id=\"c\"><title>Т</title><conbody><table><tgroup cols=\"2\">" +
                  "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"1*\"/><tbody>" +
                  "<row product=\"Альфа\"><entry><image href=\"pic.png\" width=\"800px\"/></entry><entry>сосед</entry></row>" +
                  "<row product=\"Бета\"><entry>обычный</entry><entry>сосед</entry></row>" +
                  "</tbody></tgroup></table></conbody></concept>";
            var path = Path.Combine(dir, "topic.dita");
            File.WriteAllText(path, xml);
            var document = DitaDocument.Load(path);
            var author = new AuthorView();
            author.Load(document);
            var window = new Window { Width = 640, Height = 600, Content = author };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                // Ячейка из одной картинки — отдельная ветка BuildCell: пометка строки всё равно видна.
                var notes = AuthorNotes.In(author);
                Assert.Equal(2, notes.Count);
                Assert.Contains(notes, note => note == $"product: Альфа · {Loc.T("Author_TableRow")}");
                Assert.Contains(notes, note => note == $"product: Бета · {Loc.T("Author_TableRow")}");
                var picture = Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
                var imageCell = picture.GetVisualAncestors().OfType<Border>().First(border =>
                    border.Parent is Grid grid && grid.Children.OfType<Border>().Any(child => child.Tag is "column-handle"));
                Assert.All(imageCell.GetVisualDescendants().OfType<BlockEditor>(), editor => Assert.True(editor.WordWrap,
                    "редактор ячейки с картинкой тоже переносит текст"));
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [AvaloniaFact]
    public void ProductAssignment_FiltersCalsRowAtomically()
    {
        var (window, author, document, _, _, _, root) = ShowWithProducts(PlainTableTopic, "Альфа", "Бета");
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            var grid = TableCellGrid.Of(table)!;
            Assert.True(author.SelectCellRange(table, grid.WholeRow(1)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Альфа"));
            Dispatcher.UIThread.RunJobs();

            var rows = table.Descendants().Where(n => n.Name == "row").ToList();
            var row = rows[1];
            var entries = row.ElementChildren().ToList();
            Assert.Equal("Альфа", row.GetAttribute("product"));
            Assert.All(entries, entry => Assert.Null(entry.GetAttribute("product")));

            var alpha = OnlyProduct("Альфа");
            var beta = OnlyProduct("Бета");
            Assert.True(PublishFilter.IsIncluded(row, alpha));
            Assert.All(entries, entry => Assert.True(VisibleFor(entry, alpha)));
            // У ячеек нет своего product, поэтому для чужого продукта строка исключается целиком, а не частично.
            Assert.False(PublishFilter.IsIncluded(row, beta));
            Assert.All(entries, entry => Assert.False(VisibleFor(entry, beta)));
            Assert.All(rows[0].ElementChildren(), entry =>
            {
                Assert.True(VisibleFor(entry, alpha));
                Assert.True(VisibleFor(entry, beta));
            });
        }
        finally
        {
            window.Close();
            DeleteProject(root);
        }
    }

    [AvaloniaFact]
    public void ProductAssignment_FiltersSimpletableRowAndHeaderCells()
    {
        var (window, author, document, _, _, _, root) = ShowWithProducts(SimpleTopic, "Альфа", "Бета");
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "simpletable");
            Assert.True(author.SelectCellRange(table, TableCellGrid.Of(table)!.WholeRow(1)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Альфа"));
            Dispatcher.UIThread.RunJobs();
            Assert.True(author.SelectCellRange(table, TableCellGrid.Of(table)!.WholeRow(0)));
            Assert.True(author.Surface.AssignProductToSelectedCells("Альфа"));
            Dispatcher.UIThread.RunJobs();

            var body = table.ElementChildren().Where(n => n.Name == "strow").ToList();
            var bodyRow = body[0];
            var bodyEntries = bodyRow.ElementChildren().ToList();
            var head = table.ElementChildren().Single(n => n.Name == "sthead");
            var headerEntries = head.ElementChildren().ToList();
            Assert.Equal("Альфа", bodyRow.GetAttribute("product"));
            Assert.All(bodyEntries, entry => Assert.Null(entry.GetAttribute("product")));
            Assert.Null(head.GetAttribute("product"));
            Assert.All(headerEntries, entry => Assert.Equal("Альфа", entry.GetAttribute("product")));

            var alpha = OnlyProduct("Альфа");
            var beta = OnlyProduct("Бета");
            Assert.True(VisibleFor(bodyRow, alpha));
            Assert.All(bodyEntries, entry => Assert.True(VisibleFor(entry, alpha)));
            Assert.False(PublishFilter.IsIncluded(bodyRow, beta));
            Assert.All(bodyEntries, entry => Assert.False(VisibleFor(entry, beta)));
            Assert.All(headerEntries, entry =>
            {
                Assert.True(PublishFilter.IsIncluded(entry, alpha) && VisibleFor(entry, alpha));
                Assert.False(PublishFilter.IsIncluded(entry, beta));
                Assert.False(VisibleFor(entry, beta));
            });
            Assert.True(VisibleFor(body[1], alpha));
            Assert.True(VisibleFor(body[1], beta));
        }
        finally
        {
            window.Close();
            DeleteProject(root);
        }
    }

    [AvaloniaFact]
    public void AssignProduct_RequiresSelection_AndNonEmptyProduct_WithoutSnapshot()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(PlainTableTopic);
        try
        {
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            var before = document.ToXmlString();
            Assert.False(author.Surface.AssignProductToSelectedCells("Альфа"));
            Assert.Empty(descriptions);
            Assert.False(undo.CanUndo);
            Assert.Equal(before, document.ToXmlString());

            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 2)));
            Assert.False(author.Surface.AssignProductToSelectedCells("   "));
            Assert.False(author.Surface.AssignProductToSelectedCells(""));
            Assert.Empty(descriptions);
            Assert.False(undo.CanUndo);
            Assert.Equal(before, document.ToXmlString());
            Assert.Equal(new CellRange(0, 0, 0, 2), author.SelectedCells!.Value.Range);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SetSelectedCellsProduct_NoSelectionOrNoActualChange_DoesNotAddUndoStep()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(PlainTableTopic);
        try
        {
            var tgroup = document.Root.Descendants().Single(n => n.Name == "tgroup");
            var grid = CellGrid.Of(tgroup)!;
            var before = document.ToXmlString();
            Assert.False(author.Surface.SetSelectedCellsProduct("Альфа", true));
            Assert.Empty(descriptions);
            Assert.False(undo.CanUndo);
            Assert.Equal(before, document.ToXmlString());

            Assert.True(author.SelectCellRange(tgroup, grid.WholeRow(0)));
            Assert.False(author.Surface.SetSelectedCellsProduct("   ", true));
            Assert.False(author.Surface.SetSelectedCellsProduct("", false));
            Assert.Empty(descriptions);
            Assert.False(undo.CanUndo);

            Assert.True(author.Surface.SetSelectedCellsProduct("Альфа", true));
            Dispatcher.UIThread.RunJobs();
            var after = document.ToXmlString();
            Assert.Single(descriptions);
            Assert.False(author.Surface.SetSelectedCellsProduct("Альфа", true));
            Assert.Single(descriptions);
            Assert.Equal(after, document.ToXmlString());
            Assert.True(author.Surface.SetSelectedCellsProduct("Альфа", false));
            Assert.Equal(2, descriptions.Count);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DocumentView_AssignProductToSelectedCells_GoesThroughSurfaceAndUndoRestores()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "DitaStudioTableProductView", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(projectRoot);
        try
        {
            var document = DitaDocument.Parse(PlainTableTopic);
            var project = new DitaProject(projectRoot);
            project.SetProducts(new[] { new ProductInfo("Альфа") });
            var pane = new DocumentView(project, document, new NullPdfPrinter());
            var window = new Window { Width = 900, Height = 700, Content = pane };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var author = pane.AuthorEditor;
            var table = document.Root.Descendants().Single(n => n.Name == "table");
            var before = document.ToXmlString();
            Assert.True(author.SelectCellRange(table, new CellRange(0, 0, 0, 2)));

            // Тот же путь, которым команду зовёт оболочка: интерфейс вкладки и поверхность «Автора».
            IDocumentView view = pane;
            Assert.False(pane.Undo.CanUndo);
            Assert.True(view.AssignProductToSelectedCells("Альфа"));
            Dispatcher.UIThread.RunJobs();
            var row = table.Descendants().First(n => n.Name == "row");
            Assert.Equal("Альфа", row.GetAttribute("product"));
            Assert.All(row.Descendants(), n => Assert.Null(n.GetAttribute("product")));
            Assert.Equal(new CellRange(0, 0, 0, 2), author.SelectedCells!.Value.Range);
            Assert.True(pane.Undo.CanUndo);
            Assert.Equal(Loc.T("Msg_AssignProductToTableSelection"), pane.Undo.NextUndoDescription);

            pane.PerformUndo();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, document.ToXmlString());
            window.Close();
            pane.Dispose();
        }
        finally
        {
            DeleteProject(projectRoot);
        }
    }
}
