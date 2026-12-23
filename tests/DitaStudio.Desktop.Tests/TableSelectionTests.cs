using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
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

        // Выделение строки/столбца и снятие выделения работают для обеих таблиц.
        Assert.True(Item("Menu_SelectRow").IsEnabled);
        Assert.True(Item("Menu_SelectColumn").IsEnabled);
        Assert.True(Item("Author_ClearSelection").IsEnabled);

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
}
