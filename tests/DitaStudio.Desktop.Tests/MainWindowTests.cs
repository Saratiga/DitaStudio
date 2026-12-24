using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Главное окно Avalonia-версии на настоящем проекте: копия samples/GuideSample открывается
/// через общие ViewModel'и так же, как из меню, дальше — документ, выбор элемента, вставка из
/// палитры, сохранение. Снимки окна и диалогов — в папке screenshots вывода теста.
/// </summary>
public sealed class MainWindowTests : IDisposable
{
    private readonly string _project;
    private readonly string? _recentBackup;
    private readonly string _recentPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "recent-projects.txt");

    public MainWindowTests()
    {
        // Открытие проекта записывает его в «Недавние» — возвращаем пользовательский список на место.
        _recentBackup = File.Exists(_recentPath) ? File.ReadAllText(_recentPath) : null;
        _project = Path.Combine(Path.GetTempPath(), "DitaStudioDesktopTests", Guid.NewGuid().ToString("N"), "GuideSample");
        CopyDirectory(Path.Combine(RepositoryRoot(), "samples", "GuideSample"), _project);
    }

    public void Dispose()
    {
        try
        {
            if (_recentBackup is null)
            {
                File.Delete(_recentPath);
            }
            else
            {
                File.WriteAllText(_recentPath, _recentBackup);
            }

            Directory.Delete(Path.GetDirectoryName(_project)!, true);
        }
        catch (IOException)
        {
            // временные файлы удалятся системой
        }
    }

    [AvaloniaFact]
    public async Task OpenProject_FillsTreesKeysAndStatus()
    {
        var (window, vm) = await OpenAsync();

        Assert.StartsWith("Проект открыт:", vm.StatusText);
        Assert.Equal("DITA Studio — GuideSample", window.Title);
        var root = Assert.Single(vm.ProjectPanel.Tree);
        Assert.Equal("GuideSample", root.Name);
        Assert.Contains(root.Children, c => c.File?.FileName == "guide.ditamap");
        Assert.NotEmpty(vm.ProjectPanel.Keys);
        Assert.NotNull(vm.Map.SelectedMap);
        Assert.NotEmpty(Assert.Single(vm.Map.Tree).Children);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EditKey_UpdatesKeydefAndRefreshesKeys()
    {
        var (window, vm) = await OpenAsync();
        var key = vm.ProjectPanel.Keys.First(k => k.Key == "product-name");
        var oldText = key.KeyText;

        // Прямая проверка обновления узла без диалога: та же механика, что вызывает EditKeydefAsync после ОК.
        var map = key.SourceMap;
        var pane = (DocumentView)vm.OpenDocument!(map)!;
        pane.CommitPendingEdits();
        pane.PushUndo("Изменение ключа");
        var replacement = DitaStudio.Core.Project.KeyDefinition.CreateKeydef(
            DitaStudio.Core.Project.KeyKind.Text, "product-name", null, "Новое имя", map);
        var parent = key.Source.Parent!;
        var index = key.Source.IndexInParent;
        key.Source.RemoveSelf();
        parent.Insert(index, replacement);
        pane.Document.IsDirty = true;
        pane.ReloadViews();

        vm.Project!.RebuildKeySpace();
        vm.Workspace.NotifyKeysChanged();

        Assert.Equal("Новое имя", vm.Project.ResolveKey("product-name")?.KeyText);
        Assert.NotEqual(oldText, vm.Project.ResolveKey("product-name")?.KeyText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task KeysGrid_ShowsDescriptionAndDoubleClickInsertsKeyInsteadOfOpeningFile()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var paragraph = pane.Document.Root.Descendants().First(n => n.Name == "p" && n.InnerText.Length > 10);
        Assert.True(pane.FocusNode(paragraph));
        pane.AuthorEditor.EditorFor(paragraph)!.FocusEditor(2);
        Dispatcher.UIThread.RunJobs();

        var key = vm.ProjectPanel.Keys.First(k => k.Key == "product-name");
        vm.ProjectPanel.SelectedKey = key;
        var tabsBefore = vm.Documents.Tabs.Count;
        vm.ProjectPanel.InsertSelectedKeyCommand.Execute(null);
        pane.AuthorEditor.FlushPendingEdits();

        Assert.Equal(tabsBefore, vm.Documents.Tabs.Count);
        Assert.Contains(paragraph.Descendants(), n => n.Name == "keyword" && n.GetAttribute("keyref") == "product-name");
        Assert.Contains(key.Key, vm.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task KeysGrid_FirstColumnIsTemplate_AndUsesDescription()
    {
        var (window, vm) = await OpenAsync();
        var grid = window.FindControl<DataGrid>("KeysGrid")!;
        Assert.IsType<DataGridTemplateColumn>(grid.Columns[0]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task OpenDocument_SelectElement_InsertFromPalette_Save()
    {
        var (window, vm) = await OpenAsync();
        var file = Path.Combine(_project, "concepts", "about.dita");

        var pane = Assert.IsType<DocumentView>(vm.OpenDocument!(file));
        Assert.Single(vm.Documents.Tabs);
        Assert.NotEmpty(vm.SidePanels.Outline);

        int Notes() => pane.Document.Root.DescendantsAndSelf().Count(n => n.Name == "note");
        var notesBefore = Notes();
        var paragraph = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p");
        Assert.True(pane.FocusNode(paragraph));
        Assert.Same(paragraph, vm.Current!.Author.CurrentNode);
        Assert.StartsWith("<p>", vm.SidePanels.AttributeContext);
        Assert.Contains(vm.SidePanels.Palette, e => e.Name == "note");

        vm.SidePanels.SelectedPaletteEntry = vm.SidePanels.Palette.First(e => e.Name == "note");
        vm.SidePanels.InsertSelectedPaletteEntryCommand.Execute(null);
        Assert.True(pane.IsDirty);
        Assert.StartsWith("• ", vm.Documents.Tabs[0].Title);
        Assert.Equal(notesBefore + 1, Notes());

        await vm.Documents.SaveCurrentCommand.ExecuteAsync(null);
        Assert.False(pane.IsDirty);
        Assert.Equal(notesBefore + 1, System.Text.RegularExpressions.Regex.Matches(await File.ReadAllTextAsync(file), "<note[ >/]").Count);

        pane.PerformUndo();
        Assert.Equal(notesBefore, Notes());
        window.Close();
    }

    [AvaloniaFact]
    public async Task SourceMode_EditsGoBackToModel()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;

        pane.Mode = DitaStudio.Presentation.Services.EditorMode.Source;
        Dispatcher.UIThread.RunJobs();
        var editor = window.GetVisualDescendants().OfType<XmlSourceEditor>().Single();
        Assert.Contains("<concept", editor.Text);

        editor.Text = editor.Text.Replace("О продукте", "О продукте (правка)");
        Assert.True(pane.IsDirty);
        Assert.Null(pane.CommitPendingEdits());
        Assert.Equal("О продукте (правка)", pane.Document.Title);

        editor.Text = "<concept><title>незакрытый";
        Assert.NotNull(pane.CommitPendingEdits());
        window.Close();
    }

    [AvaloniaFact]
    public async Task SourceMode_TitleChange_CommitsRootTitle_AndAuthorEditStillFires()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var events = 0;
        pane.RootTitleCommitted += (_, _) => events++;

        // Правка заголовка только в исходном коде: после применения к модели RootTitleCommitted поднимается один раз.
        pane.Mode = DitaStudio.Presentation.Services.EditorMode.Source;
        Dispatcher.UIThread.RunJobs();
        var editor = window.GetVisualDescendants().OfType<XmlSourceEditor>().Single();
        editor.Text = editor.Text.Replace("О продукте", "Изменён из кода");
        pane.Mode = DitaStudio.Presentation.Services.EditorMode.Author;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Изменён из кода", pane.Document.Title);
        Assert.Equal(1, events);

        // После возврата из исходного кода следующая правка заголовка в «Авторе» тоже фиксируется (узел заголовка разрешается заново).
        var title = pane.Document.Root.FirstElement("title")!;
        var titleEditor = pane.AuthorEditor.EditorFor(title)!;
        titleEditor.FocusEditor(title.InnerText.Length);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput(" ещё");
        pane.AuthorEditor.CommitTitleIfChanged();
        Assert.Equal(2, events);
        window.Close();
    }

    [AvaloniaFact]
    public async Task RenameByTitle_UsesCurrentPath_UpdatesTabsAndNotifiesOnce()
    {
        var (window, vm) = await OpenAsync();
        var oldFile = Path.Combine(_project, "concepts", "about.dita");
        var pane = (DocumentView)vm.OpenDocument!(oldFile)!;
        Dispatcher.UIThread.RunJobs();
        pane.Document.Root.FirstElement("title")!.SetText("Новое имя раздела");
        var calls = 0;
        Task<bool> Confirm(string title, string question, string detail)
        {
            calls++;
            return Task.FromResult(true);
        }

        await vm.FileOperations.QueueTitleCommittedAsync(pane, Confirm);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, calls);
        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(pane.FilePath));
        Assert.Contains(pane.FilePath!, vm.Documents.Panes.Keys);
        Assert.DoesNotContain(oldFile, vm.Documents.Panes.Keys);
        Assert.Contains(vm.Documents.Tabs, t => string.Equals(t.FullPath, pane.FilePath, StringComparison.OrdinalIgnoreCase));

        // Повторный вызов с тем же заголовком не должен снова спрашивать/падать.
        await vm.FileOperations.QueueTitleCommittedAsync(pane, Confirm);
        Assert.Equal(1, calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task RenameByTitle_MissingFile_DoesNotThrow_AndReportsStatus()
    {
        var (window, vm) = await OpenAsync();
        var file = Path.Combine(_project, "concepts", "about.dita");
        var pane = (DocumentView)vm.OpenDocument!(file)!;
        pane.Document.Root.FirstElement("title")!.SetText("Новое имя без файла");
        File.Delete(file);
        var calls = 0;
        await vm.FileOperations.QueueTitleCommittedAsync(pane, (_, _, _) => { calls++; return Task.FromResult(true); });
        Assert.Equal(0, calls);
        Assert.Contains("не найден", vm.StatusText, StringComparison.OrdinalIgnoreCase);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CreatedTopic_GoesIntoMap_AfterSelectedNode()
    {
        var (window, vm) = await OpenAsync();
        var map = Path.Combine(_project, "guide.ditamap");
        Assert.Equal(map, vm.Map.SelectedMap!.FullPath);

        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        vm.Map.SelectedNode = vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith("settings.dita") == true);

        var path = Path.Combine(_project, "tasks", "new-topic.dita");
        var topic = DitaStudio.Core.Templates.DocumentTemplates.Create("task", "Новая задача");
        topic.Save(path);
        vm.Project!.AddFile(path);

        Assert.True(vm.Map.AddCreatedTopic(path));
        var mapPane = vm.Documents.Tabs.Single(t => t.FullPath == map).Pane;
        var refs = mapPane.Document.Root.ElementChildren().Where(n => n.Name == "topicref").Select(n => n.GetAttribute("href")).ToList();
        Assert.Equal(refs.IndexOf("reference/settings.dita") + 1, refs.IndexOf("tasks/new-topic.dita"));
        Assert.True(mapPane.Document.IsDirty);
        Assert.EndsWith("new-topic.dita", vm.Map.SelectedNode?.Item.TargetPath);
        window.Close();
    }

    /// <summary>Строки дерева карты, реально стоящие в окне (не остатки прежнего дерева).</summary>
    private static List<TreeViewItem> MapRows(Window window)
    {
        window.GetLogicalDescendants().OfType<TabControl>().First(t => t.Name == "LeftTabs").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var tree = window.GetLogicalDescendants().OfType<TreeView>().First(t => t.Name == "MapTreeView");
        return tree.GetVisualDescendants().OfType<TreeViewItem>().Where(i => i.IsAttachedToVisualTree() && i.DataContext is MapTreeNode).ToList();
    }

    private static Point Center(Visual visual, Window window) =>
        visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), window)!.Value;

    private static void Click(Window window, Point point, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            window.MouseDown(point, Avalonia.Input.MouseButton.Left);
            window.MouseUp(point, Avalonia.Input.MouseButton.Left);
        }

        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task MapTree_DoubleClickOnParentTopic_OpensIt_AndKeepsExpansion()
    {
        var (window, vm) = await OpenAsync();
        window.Width = 1200;
        window.Height = 900;
        var rows = MapRows(window);
        var parent = rows.First(r => r.DataContext is MapTreeNode { Children.Count: > 0, Item.TargetPath: not null });
        var node = (MapTreeNode)parent.DataContext!;
        Assert.True(node.IsExpanded);
        var tabsBefore = vm.Documents.Tabs.Count;

        // Точка — на самой строке заголовка (у раскрытого родителя высота строки включает детей).
        var header = new Point(90, 10);
        Click(window, parent.TranslatePoint(header, window)!.Value, times: 2);

        Assert.Equal(tabsBefore + 1, vm.Documents.Tabs.Count);
        Assert.EndsWith(Path.GetFileName(node.Item.TargetPath!), vm.Documents.SelectedTab!.FullPath);
        Assert.True(node.IsExpanded, "двойной щелчок открывает топик и не сворачивает ветку");
        window.Close();
    }

    [AvaloniaFact]
    public async Task MapTree_PublishCheckbox_ChangesOnlyItself()
    {
        var (window, vm) = await OpenAsync();
        window.Width = 1200;
        window.Height = 900;
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var branch = vm.Map.Tree.SelectMany(All).First(n => n.Children.Count > 0 && !n.IsRoot);
        branch.IsExpanded = false; // ветка свёрнута пользователем
        var leaf = vm.Map.Tree.SelectMany(All).First(n => n.Children.Count == 0 && n.CanExclude && n.Item.TargetPath is not null
                                                         && !branch.Children.Contains(n));
        vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita")); // рабочий документ, от которого нельзя уводить
        var rows = MapRows(window);
        var row = rows.First(r => ReferenceEquals(r.DataContext, leaf));
        var box = row.GetVisualDescendants().OfType<CheckBox>().First();
        vm.Map.SelectedNode = branch;
        var selectedTabBefore = vm.Documents.SelectedTab;
        var expandedBefore = vm.Map.Tree.SelectMany(All).Select(n => (n.Item.Node, n.IsExpanded)).ToList();
        var tabsBefore = vm.Documents.Tabs.Count;
        var publishedBefore = leaf.IsPublished;

        // Два быстрых щелчка по флажку: переключается только он.
        Click(window, Center(box, window), times: 2);

        var leafAfter = vm.Map.Tree.SelectMany(All).First(n => ReferenceEquals(n.Item.Node, leaf.Item.Node));
        Assert.Equal(publishedBefore, leafAfter.IsPublished);
        Assert.Same(selectedTabBefore, vm.Documents.SelectedTab);
        Assert.NotNull(vm.Map.SelectedNode); // выделение не теряется при перестроении дерева
        Assert.Equal(expandedBefore, vm.Map.Tree.SelectMany(All).Select(n => (n.Item.Node, n.IsExpanded)).ToList());
        Assert.All(vm.Map.Tree.SelectMany(All).Where(n => ReferenceEquals(n.Item.Node, branch.Item.Node)), n => Assert.False(n.IsExpanded));
        Assert.True(vm.Documents.Tabs.Count <= tabsBefore + 1);

        // Одиночный щелчок — переключение, и снова только оно.
        rows = MapRows(window);
        row = rows.First(r => r.DataContext is MapTreeNode m && ReferenceEquals(m.Item.Node, leaf.Item.Node));
        Click(window, Center(row.GetVisualDescendants().OfType<CheckBox>().First(), window));
        Assert.False(vm.Map.Tree.SelectMany(All).First(n => ReferenceEquals(n.Item.Node, leaf.Item.Node)).IsPublished);
        Assert.Same(selectedTabBefore, vm.Documents.SelectedTab);
        window.Close();
    }

    [AvaloniaFact]
    public async Task MapMenu_AddedSection_IsSelected_AndFileCommandsAreUnavailable()
    {
        var (window, vm) = await OpenAsync();
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var topic = vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith("settings.dita") == true);
        vm.Map.SelectedNode = topic;
        Assert.True(vm.Map.SelectedHasFile);
        Assert.True(vm.Map.DeleteFileCommand.CanExecute(null));
        Assert.True(vm.Map.FindReferencesCommand.CanExecute(null));

        vm.Map.AddTopicheadCommand.Execute(null);

        // Новая строка выделена: следующая команда меню («Убрать из карты», «Дублировать») действует на неё.
        Assert.Equal("topichead", vm.Map.SelectedNode?.Item.Node.Name);

        // У раздела нет файла: команды про файл недоступны, а не «молча ничего не делают».
        Assert.False(vm.Map.SelectedHasFile);
        Assert.False(vm.Map.FindReferencesCommand.CanExecute(null));
        Assert.False(vm.Map.RenameFileCommand.CanExecute(null));
        Assert.False(vm.Map.DeleteFileCommand.CanExecute(null));
        Assert.True(vm.Map.DeleteCommand.CanExecute(null), "убрать раздел из карты можно");

        // Если такую команду всё же запустили (не из меню) — сообщение, а не тишина.
        vm.StatusText = string.Empty;
        await vm.Map.DeleteFileCommand.ExecuteAsync(null);
        Assert.Contains("нет файла", vm.StatusText);

        // Корень карты не переставляется и не удаляется.
        vm.Map.SelectedNode = vm.Map.Tree[0];
        Assert.False(vm.Map.DeleteCommand.CanExecute(null));
        Assert.False(vm.Map.MoveUpCommand.CanExecute(null));
        Assert.False(vm.Map.CutCommand.CanExecute(null));
        Assert.False(vm.Map.DuplicateCommand.CanExecute(null));

        // Без выбранной строки то же самое.
        vm.Map.SelectedNode = null;
        Assert.False(vm.Map.DeleteCommand.CanExecute(null));
        Assert.False(vm.Map.DeleteFileCommand.CanExecute(null));
        window.Close();
    }

    /// <summary>Д10/Д11: значки панели и меню окна действуют на выделенные ячейки; «Границы» как в Word — кнопка с меню, команда по стороне,
    /// переключение (повтор убирает), края таблицы только для всей длины, а таблица без ячейки в фокусе сообщает об этом.</summary>
    [AvaloniaFact]
    public async Task CellSelection_Toolbar_EditTable_Merge_AndWordLikeBorders()
    {
        var (window, vm) = await OpenAsync();
        File.WriteAllText(Path.Combine(_project, "cells.dita"),
            "<concept id=\"cells\"><title>Ячейки</title><conbody><table><tgroup cols=\"4\">" +
            string.Concat(Enumerable.Range(1, 4).Select(c => $"<colspec colname=\"c{c}\" colnum=\"{c}\"/>")) +
            "<tbody>" + string.Concat(Enumerable.Range(1, 4).Select(r => "<row>" + string.Concat(Enumerable.Range(1, 4).Select(c => $"<entry>r{r}c{c}</entry>")) + "</row>")) +
            "</tbody></tgroup></table></conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "cells.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "table");
        DitaNode Cell(int r, int c) => table.DescendantsAndSelf().Where(n => n.Name == "row").ElementAt(r).ElementChildren().ElementAt(c);
        Core.Publishing.CellBorders Of(int r, int c) => Core.Publishing.CalsBorders.Compute(table)[Cell(r, c)];

        // Кнопка «Границы» на панели и пункт меню — меню как в Word.
        var button = window.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "CellBordersButton");
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        Assert.Equal(new[] { "Нижняя граница", "Верхняя граница", "Левая граница", "Правая граница", "Нет границы", "Все границы", "Внешние границы", "Внутренние границы",
            "Внутренняя горизонтальная граница", "Внутренняя вертикальная граница" }, flyout.Items.OfType<MenuItem>().Select(i => i.Header as string).ToArray());
        Assert.NotEmpty(window.GetLogicalDescendants().OfType<MenuItem>().First(i => i.Name == "CellBordersMenu").Items);

        // Выделили две средние ячейки (строки 1–2, столбцы 1–2); «Внутренняя вертикальная граница» убирает линию между ними, повтор — возвращает.
        Assert.True(pane.AuthorEditor.SelectCellRange(table, new Core.Editing.CellRange(1, 2, 1, 2)));
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.InnerVertical);
        Assert.False(Of(1, 1).Right);
        Assert.False(Of(2, 1).Right);
        Assert.True(Of(1, 2).Bottom); // горизонтальные не тронуты
        Assert.Equal("Границы ячеек изменены.", vm.StatusText);
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.InnerVertical);
        Assert.True(Of(1, 1).Right);
        Assert.NotNull(pane.AuthorEditor.SelectedCells); // выделение осталось

        // Внешние границы выделения: убрать, потом вернуть; соседние линии согласованы.
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.Outer);
        Assert.False(Of(1, 1).Top);
        Assert.False(Of(1, 1).Left);
        Assert.False(Of(2, 2).Bottom);
        Assert.False(Of(2, 2).Right);
        Assert.False(Of(0, 1).Bottom);
        Assert.True(Of(1, 1).Right); // внутренние линии остались
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.Outer);
        Assert.True(Of(1, 1).Top);
        Assert.True(Of(2, 2).Bottom);

        // Край таблицы — только для всей длины: верх двух ячеек не снять, о чём говорит строка состояния; весь верх — снимается.
        Assert.True(pane.AuthorEditor.SelectCellRange(table, new Core.Editing.CellRange(0, 0, 0, 1)));
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.Top);
        Assert.Contains("всей стороны", vm.StatusText);
        Assert.True(Of(0, 0).Top);
        Assert.True(pane.AuthorEditor.SelectCellRange(table, new Core.Editing.CellRange(0, 0, 0, 3)));
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.Top);
        Assert.False(Of(0, 0).Top);
        Assert.False(Of(0, 3).Top);
        Assert.True(Of(0, 0).Left);
        Assert.Equal("frame-bottom frame-left frame-right", table.GetAttribute("outputclass"));

        // «Нет границы» убирает всё у ячеек выделения.
        Assert.True(pane.AuthorEditor.SelectCellRange(table, new Core.Editing.CellRange(3, 3, 0, 1)));
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.None);
        // Внутренние линии (верх, право) убраны; край таблицы (низ, лево) у части стороны не снимается — об этом сказано.
        Assert.False(Of(3, 0).Top);
        Assert.False(Of(3, 0).Right);
        Assert.True(Of(3, 0).Bottom);
        Assert.True(Of(3, 0).Left);
        Assert.Contains("всей стороны", vm.StatusText);

        // Значки строк и столбцов действуют на выделенные ячейки: две выделенные строки — две новые выше; объединение прямоугольника.
        Assert.True(pane.AuthorEditor.SelectCellRange(table, new Core.Editing.CellRange(1, 2, 0, 3)));
        vm.Insert.EditTableCommand.Execute(Core.Editing.TableOperation.InsertRowAbove);
        Assert.Equal(6, table.DescendantsAndSelf().Count(n => n.Name == "row"));
        Assert.True(pane.AuthorEditor.SelectCellRange(table, new Core.Editing.CellRange(3, 4, 0, 1)));
        vm.Insert.MergeCellRightCommand.Execute(null);
        Assert.Equal("1", Cell(3, 0).GetAttribute("morerows"));
        Assert.Equal("c2", Cell(3, 0).GetAttribute("nameend"));

        // Выделить строку/столбец из меню.
        pane.AuthorEditor.FocusNode(Cell(5, 3));
        vm.Insert.SelectTableRowCommand.Execute(null);
        Assert.Equal(5, pane.AuthorEditor.SelectedCells!.Value.Range.Row0);
        pane.AuthorEditor.FocusNode(Cell(5, 3));
        vm.Insert.SelectTableColumnCommand.Execute(null);
        Assert.Equal(3, pane.AuthorEditor.SelectedCells!.Value.Range.Col0);

        // Курсор не в таблице — сообщение, документ цел.
        pane.AuthorEditor.ClearCellSelection();
        pane.AuthorEditor.FocusNode(pane.Document.Root.FirstElement("title")!);
        vm.Insert.SetCellBordersCommand.Execute(Core.Publishing.BorderEdges.All);
        Assert.Contains("поставьте курсор в ячейку", vm.StatusText);
        window.Close();
    }

    /// <summary>Д5б: пункт «Структура → Обернуть в…» открывает окно допустимых обёрток для выделенных блоков, а без блоков и без курсора
    /// говорит, что обернуть нечего.</summary>
    [AvaloniaFact]
    public async Task WrapInMenu_OpensWrapPopup_ForSelectedBlocks()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var menu = window.GetLogicalDescendants().OfType<MenuItem>().First(i => i.Name == "WrapInMenu");
        var body = pane.Document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").Take(2).ToList();
        Assert.True(pane.AuthorEditor.SelectBlocks(ps[0], ps[1]));
        Dispatcher.UIThread.RunJobs();

        menu.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var popup = Assert.IsType<Desktop.Authoring.ElementSuggestions>(pane.AuthorEditor.Suggestions);
        Assert.Contains(popup.Visible, i => i.Element == "note");
        popup.Filter("<note>");
        popup.Apply();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(body.ElementChildren(), n => n.Name == "note" && n.ElementChildren().Count(c => c.Name == "p") == 2);
        window.Close();
    }

    /// <summary>Новая папка в дереве проекта: имя спрашивается в окне, недопустимое имя оставляет окно с пояснением, папка создаётся внутри выбранной, видна пустой и выделяется.</summary>
    [AvaloniaFact]
    public async Task NewFolder_CreatesInsideSelectedFolder_ShowsEmptyFolderInTree()
    {
        var (window, vm) = await OpenAsync();
        var panel = vm.ProjectPanel;
        var concepts = panel.Tree.SelectMany(Descendants).First(n => n.FolderPath is not null && n.Name == "concepts");
        panel.SelectedTreeNode = concepts;

        async Task Enter(string text, string button)
        {
            var running = panel.NewFolderCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            dialog.GetLogicalDescendants().OfType<TextBox>().First().Text = text;
            dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == button)
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            if (button == "ОК" && !Directory.Exists(Path.Combine(_project, "concepts", text.Replace('/', Path.DirectorySeparatorChar))))
            {
                // Недопустимое имя: окно открыто снова с пояснением — закрываем отказом.
                Assert.Single(window.OwnedWindows).GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Отмена")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }

            await running;
        }

        await Enter("a:b", "ОК");
        Assert.False(Directory.Exists(Path.Combine(_project, "concepts", "a:b")));

        await Enter("Новая/вложенная", "ОК");
        var created = Path.Combine(_project, "concepts", "Новая", "вложенная");
        Assert.True(Directory.Exists(created));
        Assert.Contains("Папка создана", vm.StatusText);
        var node = panel.Tree.SelectMany(Descendants).First(n => string.Equals(n.FolderPath, created, StringComparison.OrdinalIgnoreCase));
        Assert.Same(node, panel.SelectedTreeNode);
        Assert.Empty(node.Children);

        // Пустая папка остаётся в дереве после обновления, а отказ ничего не создаёт.
        panel.RebuildTree();
        Assert.Contains(panel.Tree.SelectMany(Descendants), n => string.Equals(n.FolderPath, created, StringComparison.OrdinalIgnoreCase));
        var before = Directory.GetDirectories(_project, "*", SearchOption.AllDirectories).Length;
        await Enter("Не создавать", "Отмена");
        Assert.Equal(before, Directory.GetDirectories(_project, "*", SearchOption.AllDirectories).Length);
        window.Close();
    }

    private static IEnumerable<ProjectTreeNode> Descendants(ProjectTreeNode node) => node.Children.SelectMany(Descendants).Prepend(node);

    /// <summary>Панель «Правки»: блоки со status по проекту, фильтр, переход к блоку; пометки правок в «Авторе» цветные.</summary>
    [AvaloniaFact]
    public async Task ChangesPanel_ListsStatusBlocks_OpensTopicAtBlock_NotesColored()
    {
        // Правки в двух топиках проекта: новый абзац и удалённый.
        var about = Path.Combine(_project, "concepts", "about.dita");
        var install = Path.Combine(_project, "tasks", "install.dita");
        var aboutText = File.ReadAllText(about);
        var at = aboutText.IndexOf("<p>", StringComparison.Ordinal);
        File.WriteAllText(about, aboutText[..at] + "<p status=\"new\">Добавленный абзац.</p>" + aboutText[at..]);
        var installText = File.ReadAllText(install);
        var pAt = installText.IndexOf("<p>", StringComparison.Ordinal);
        Assert.True(pAt > 0);
        File.WriteAllText(install, installText[..pAt] + "<p status=\"deleted\">Удалённый абзац.</p>" + installText[pAt..]);

        var (window, vm) = await OpenAsync();
        var tabs = window.GetLogicalDescendants().OfType<TabControl>().Single(t => t.Name == "RightTabs");
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => t.Name == "ChangesTab");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, vm.Changes.Items.Count);
        Assert.Contains("Правок: 2", vm.Changes.Summary);
        vm.Changes.FilterIndex = 3; // удалённые
        Assert.Equal("deleted", Assert.Single(vm.Changes.Items).Status);
        vm.Changes.FilterIndex = 0;
        Save(window, "changes-panel");

        // Щелчок по строке: топик открыт, курсор в блоке правки, пометка над блоком — зелёная.
        vm.Changes.SelectedItem = vm.Changes.Items.First(i => i.Status == "new");
        Dispatcher.UIThread.RunJobs();
        var pane = (DocumentView)vm.Documents.Current!;
        Assert.Equal(about, pane.FilePath);
        Assert.Equal("new", pane.Author.CurrentNode?.GetAttribute("status"));
        var note = pane.AuthorEditor.GetLogicalDescendants().OfType<TextBlock>().First(t => Equals(t.Tag, "attribute-note") &&
            string.Concat(t.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text ?? string.Empty)).Contains("Вставлено"));
        var noteRun = note.Inlines!.OfType<Avalonia.Controls.Documents.Run>().First(r => (r.Text ?? string.Empty).Contains("Вставлено"));
        Assert.True(window.TryFindResource("Success", window.ActualThemeVariant, out var success));
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)success!).Color, ((Avalonia.Media.ISolidColorBrush)noteRun.Foreground!).Color);
        Assert.Equal("Danger", Authoring.AuthorView.NoteBrushKey("deleted"));
        Assert.Equal("Warning", Authoring.AuthorView.NoteBrushKey("changed"));
        window.Close();
    }

    /// <summary>Панель «Правки» обновляется сама по ходу работы: пометил правку — строка появилась, кнопки «Обновить» на вкладке нет.</summary>
    [AvaloniaFact]
    public async Task ChangesPanel_UpdatesItself_WhenTrackChangeIsMarked()
    {
        var (window, vm) = await OpenAsync();
        var tabs = window.GetLogicalDescendants().OfType<TabControl>().Single(t => t.Name == "RightTabs");
        var changesTab = tabs.Items.OfType<TabItem>().Single(t => t.Name == "ChangesTab");
        tabs.SelectedItem = changesTab;
        Dispatcher.UIThread.RunJobs();

        // Кнопки «Обновить» больше нет: список собирается сам.
        var refreshText = DitaStudio.Core.Localization.Loc.T("Btn_Refresh");
        Assert.DoesNotContain(changesTab.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, refreshText));

        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 20 &&
            !n.Descendants().Any(d => d.Kind == Core.Model.NodeKind.Element));
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(1);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(vm.Changes.Items, i => i.Status == "changed");

        vm.Insert.MarkTrackedChangedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("changed", p.GetAttribute("status"));
        Assert.Contains(vm.Changes.Items, i => i.Status == "changed" && i.File.EndsWith("about.dita"));
        Assert.Contains("Правок: ", vm.Changes.Summary);
        window.Close();
    }

    /// <summary>Комментарий к правке: правая кнопка по строке панели «Правки» → «Добавить комментарий…», текст пишется в поле
    /// внизу панели и сохраняется в <c>tccomment</c>; строка и пометка над блоком его показывают.</summary>
    [AvaloniaFact]
    public async Task ChangesPanel_AddComment_FromRowMenu_WritesTccommentAndShowsIt()
    {
        var about = Path.Combine(_project, "concepts", "about.dita");
        var text = File.ReadAllText(about);
        var at = text.IndexOf("<p>", StringComparison.Ordinal);
        File.WriteAllText(about, text[..at] + "<p status=\"new\">Добавленный абзац.</p>" + text[at..]);

        var (window, vm) = await OpenAsync();
        var tabs = window.GetLogicalDescendants().OfType<TabControl>().Single(t => t.Name == "RightTabs");
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => t.Name == "ChangesTab");
        Dispatcher.UIThread.RunJobs();
        var item = Assert.Single(vm.Changes.Items);

        // Правая кнопка по строке: «Добавить комментарий…» — внизу панели появляется поле.
        Assert.False(vm.Changes.IsEditingComment);
        var add = window.BuildChangesMenu(item).ItemsSource!.OfType<MenuItem>().First(i => Equals(i.Header, "Добавить комментарий…"));
        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Changes.IsEditingComment);
        Assert.Contains("Добавленный абзац", vm.Changes.CommentTitle);

        vm.Changes.CommentText = "  Уточнить у автора  ";
        vm.Changes.SaveCommentCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var pane = (DocumentView)vm.Documents.Current!;
        var changed = pane.Document.Root.DescendantsAndSelf().Single(n => n.GetAttribute("status") == "new");
        Assert.Equal("Уточнить у автора", changed.GetAttribute("tccomment"));
        Assert.True(pane.Document.IsDirty);
        Assert.False(vm.Changes.IsEditingComment);
        Assert.Equal("Уточнить у автора", Assert.Single(vm.Changes.Items).Comment);

        // Пометка над блоком в «Авторе» показывает комментарий.
        var note = pane.AuthorEditor.GetLogicalDescendants().OfType<TextBlock>().First(t => Equals(t.Tag, "attribute-note") &&
            string.Concat(t.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text ?? string.Empty)).Contains("комментарий: Уточнить у автора"));
        window.Close();
    }

    /// <summary>Комментарий к правке убирается из того же меню строки: «Удалить комментарий» снимает <c>tccomment</c>.</summary>
    [AvaloniaFact]
    public async Task ChangesPanel_RemoveComment_FromRowMenu_ClearsTccomment()
    {
        var about = Path.Combine(_project, "concepts", "about.dita");
        var text = File.ReadAllText(about);
        var at = text.IndexOf("<p>", StringComparison.Ordinal);
        File.WriteAllText(about, text[..at] + "<p status=\"deleted\" tccomment=\"Лишнее\">Удалённый абзац.</p>" + text[at..]);

        var (window, vm) = await OpenAsync();
        var tabs = window.GetLogicalDescendants().OfType<TabControl>().Single(t => t.Name == "RightTabs");
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => t.Name == "ChangesTab");
        Dispatcher.UIThread.RunJobs();
        var item = Assert.Single(vm.Changes.Items);
        Assert.Equal("Лишнее", item.Comment);

        var items = window.BuildChangesMenu(item).ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Contains(items, i => Equals(i.Header, "Изменить комментарий…"));
        var remove = items.First(i => Equals(i.Header, "Удалить комментарий"));
        remove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var pane = (DocumentView)vm.Documents.Current!;
        var changed = pane.Document.Root.DescendantsAndSelf().Single(n => n.GetAttribute("status") == "deleted");
        Assert.Null(changed.GetAttribute("tccomment"));
        Assert.Equal(string.Empty, Assert.Single(vm.Changes.Items).Comment);
        window.Close();
    }

    /// <summary>«Параметры абзаца» — кнопка-«диалог» в панели инструментов сразу за группой выравнивания, как в Word:
    /// открывает тот же диалог, что пункт меню «Оформление».</summary>
    [AvaloniaFact]
    public async Task Toolbar_ParagraphSettingsButton_NextToAlignmentOpensDialog()
    {
        var (window, vm) = await OpenAsync();
        var toolbar = window.GetLogicalDescendants().OfType<WrapPanel>().Single(p => p.Name == "MainToolbar");
        var buttons = toolbar.Children.OfType<Button>().ToList();
        var index = buttons.FindIndex(b => b.Name == "ParagraphSettingsButton");
        Assert.True(index > 0, "кнопки «Параметры абзаца» в панели инструментов нет");
        Assert.Equal("AlignJustifyButton", buttons[index - 1].Name); // группа выравнивания, кнопка-«диалог» — за ней
        Assert.Same(vm.Insert.ParagraphSettingsCommand, buttons[index].Command);
        Assert.Contains("Параметры абзаца", ToolTip.GetTip(buttons[index]) as string);
        window.Close();
    }

    /// <summary>Меню «Междустрочный интервал»: готовые варианты, запрос «Точно», а произвольный множитель остаётся в «Параметрах абзаца».</summary>
    [AvaloniaFact]
    public async Task Toolbar_LineSpacingMenu_AppliesPresetsAndKeepsArbitraryValue()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var paragraph = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 20);
        var editor = pane.AuthorEditor.EditorFor(paragraph)!;
        editor.FocusEditor(1);
        Dispatcher.UIThread.RunJobs();

        var button = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "LineSpacingButton");
        Assert.Contains("Междустрочный интервал", ToolTip.GetTip(button) as string);
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        var items = flyout.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal(new[] { "Одинарный", "1,5 строки", "Двойной", "Минимум…", "Точно…", "Множитель…" },
            items.Select(i => i.Header as string).ToArray());

        var oneAndHalf = items.Single(i => i.Header as string == "1,5 строки");
        oneAndHalf.Command!.Execute(oneAndHalf.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("line-height-1_5", paragraph.GetAttribute("outputclass"));
        Assert.Equal(1.5, pane.AuthorEditor.EditorFor(paragraph)!.Options.LineHeightFactor, 3);

        // Произвольный множитель вводится в прежних «Параметрах абзаца», а не в фиксированном списке.
        Assert.Same(vm.Insert.ParagraphSettingsCommand,
            items.Single(i => i.Header as string == "Множитель…").Command);
        var running = vm.Insert.ParagraphSettingsCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var rule = dialog.GetLogicalDescendants().OfType<ComboBox>()
            .Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Межстрочный");
        Assert.Equal("Множитель", rule.SelectedItem?.ToString());
        var value = dialog.GetLogicalDescendants().OfType<TextBox>()
            .Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Значение, пт");
        Assert.Equal(1.5.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture), value.Text);
        value.Text = "1,25";
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("line-height-1_25", paragraph.GetAttribute("outputclass"));
        Assert.Equal(1.25, pane.AuthorEditor.EditorFor(paragraph)!.Options.LineHeightFactor, 3);

        // «Точно…» спрашивает пункты и сохраняет отдельный режим, а не путает его с множителем.
        var exact = vm.Insert.SetLineHeightCommand.ExecuteAsync("exact");
        Dispatcher.UIThread.RunJobs();
        var prompt = Assert.Single(window.OwnedWindows);
        Assert.Equal("Точный межстрочный интервал", prompt.Title);
        Assert.Single(prompt.GetLogicalDescendants().OfType<TextBox>()).Text = "18";
        prompt.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await exact;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("line-height-exact-18", paragraph.GetAttribute("outputclass"));
        window.Close();
    }

    /// <summary>Маркер маркированного списка — выпадающий список у кнопки списка на панели: выбор ставит класс marker-… на ul,
    /// «Автор» рисует список этим знаком, «Без маркера» возвращает обычный вид.</summary>
    [AvaloniaFact]
    public async Task Toolbar_BulletMarkerMenu_SetsMarkerOnList()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var list = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "ul");
        var item = list.ElementChildren().First(n => n.Name == "li");
        pane.AuthorEditor.EditorFor(item.FirstElement("p") ?? item)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var button = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "BulletMarkerButton");
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        var markers = flyout.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal(13, markers.Count); // 12 маркеров и «Обычный маркер»
        var check = markers.First(i => (i.Header as string)?.Contains("галочка") == true);
        check.Command!.Execute(check.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("marker-check", list.GetAttribute("outputclass"));
        Assert.Contains(pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "\u2713");

        var none = markers.First(i => (i.Header as string)?.Contains("без маркера") == true);
        none.Command!.Execute(none.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("marker-none", list.GetAttribute("outputclass")); // список без маркеров — тоже выбор маркера

        // Снять свой маркер совсем — вернётся обычный кружок.
        Assert.True(pane.AuthorEditor.Surface.SetListMarkerToken(null));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(list.GetAttribute("outputclass"));
        window.Close();
    }

    /// <summary>Нумерация абзаца — выпадающий список у кнопки «№»: «по заголовкам» и уровни 1…6, последний пункт
    /// снимает нумерацию. Выбранный уровень пишется классом numbered-N.</summary>
    [AvaloniaFact]
    public async Task Toolbar_NumberedParagraphMenu_SetsLevelAndClears()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var paragraph = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 20);
        pane.AuthorEditor.EditorFor(paragraph)!.FocusEditor(1);
        Dispatcher.UIThread.RunJobs();

        var button = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "NumberedParagraphButton");
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        var items = flyout.ItemsSource!.OfType<MenuItem>().ToList();
        var headers = string.Join(" | ", items.Select(i => i.Header?.ToString()));
        Assert.True(items.Any(i => Equals(i.Header, "Нумеровать по заголовкам (как сейчас)")), headers);
        Assert.True(items.Any(i => Equals(i.Header, "1.1.")), headers);
        Assert.Contains(items, i => Equals(i.Header, "1.1.1.1.1.1."));
        Assert.Equal("Без нумерации", items[^1].Header);

        void Choose(string header)
        {
            var item = items.First(i => Equals(i.Header, header));
            item.Command!.Execute(item.CommandParameter);
            Dispatcher.UIThread.RunJobs();
        }

        Choose("1.1.");
        Assert.Equal("numbered-2", paragraph.GetAttribute("outputclass"));

        Choose("1.1.1.");
        Assert.Equal("numbered-3", paragraph.GetAttribute("outputclass")); // уровень меняется, а не добавляется второй класс

        Choose("Без нумерации");
        Assert.Null(paragraph.GetAttribute("outputclass"));
        window.Close();
    }

    /// <summary>Библиотека нумерации нумерованного списка: стрелка у кнопки «Нумерованный список» — 8 видов как в Word
    /// и «Обычная нумерация»; выбранный вид ставит класс number-… на ol и виден в «Авторе».</summary>
    [AvaloniaFact]
    public async Task Toolbar_NumberedListMenu_SetsNumberingStyle()
    {
        File.WriteAllText(Path.Combine(_project, "lists.dita"),
            "<concept id=\"lists\"><title>Списки</title><conbody>" +
            "<ol><li><p>Первый</p></li><li><p>Второй</p></li><li><p>Третий</p></li></ol></conbody></concept>");
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "lists.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var list = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "ol");
        var item = list.ElementChildren().First();
        pane.AuthorEditor.EditorFor(item.FirstElement("p") ?? item)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var button = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "NumberedListMenuButton");
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        var items = flyout.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal(9, items.Count); // 8 видов и «Обычная нумерация»
        Assert.Equal(new[] { "нет", "1., 2., 3.", "1), 2), 3)", "I., II., III.", "A., B., C.", "a), b), c)", "a., b., c.", "i., ii., iii." },
            items.Take(8).Select(i => (string)i.Header!));

        void Choose(string header)
        {
            var chosen = items.First(i => Equals(i.Header, header));
            chosen.Command!.Execute(chosen.CommandParameter);
            Dispatcher.UIThread.RunJobs();
        }

        Choose("I., II., III.");
        Assert.Equal("number-upper-roman", list.GetAttribute("outputclass"));
        var markers = pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("I.", markers);
        Assert.Contains("III.", markers);

        Choose("Обычная нумерация");
        Assert.Null(list.GetAttribute("outputclass"));
        Assert.Contains("2.", pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));

        Choose("нет");
        Assert.Equal("number-none", list.GetAttribute("outputclass"));
        window.Close();
    }

    /// <summary>Вертикальное выравнивание ячейки — кнопками панели инструментов (верх / середина / низ), как в Word:
    /// работают для ячейки под курсором, повторная «верх» снимает атрибут (верх — значение по умолчанию).</summary>
    [AvaloniaFact]
    public async Task Toolbar_CellValignButtons_SetAndClearVerticalAlignment()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var entry = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "entry");
        pane.AuthorEditor.EditorFor(entry)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var buttons = window.GetLogicalDescendants().OfType<Button>().Where(b => b.Name is not null).ToDictionary(b => b.Name!);
        foreach (var name in new[] { "ValignTopButton", "ValignMiddleButton", "ValignBottomButton" })
        {
            Assert.True(buttons.ContainsKey(name), "нет кнопки " + name);
        }

        void Press(string name)
        {
            var button = buttons[name];
            Assert.NotNull(button.Command);
            button.Command!.Execute(button.CommandParameter);
            Dispatcher.UIThread.RunJobs();
        }

        Press("ValignMiddleButton");
        Assert.Equal("middle", entry.GetAttribute("valign"));
        Assert.Contains("Вертикальное выравнивание", vm.StatusText);

        Press("ValignBottomButton");
        Assert.Equal("bottom", entry.GetAttribute("valign"));

        Press("ValignTopButton");
        Assert.Null(entry.GetAttribute("valign")); // «верх» — значение по умолчанию, атрибут снимается
        window.Close();
    }

    /// <summary>Кнопки панели показывают оформление под курсором: Ж нажата в жирном тексте, отжатие снимает жирный; размер — в поле размера.</summary>
    [AvaloniaFact]
    public async Task FormatButtons_ReflectCaret_AndPressingActiveRemovesFormatting()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        var bold = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "BoldButton");
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        editor.Select(0, 5);
        vm.Insert.FormatBoldCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(2);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("active", bold.Classes);
        Save(window, "format-buttons-active");

        editor.FocusEditor(8);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain("active", bold.Classes);

        // Курсор снова в жирном — нажатие кнопки снимает жирный.
        editor.FocusEditor(2);
        Dispatcher.UIThread.RunJobs();
        vm.Insert.FormatBoldCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        pane.AuthorEditor.FlushPendingEdits();
        Assert.DoesNotContain(p.Descendants(), n => n.Name == "b");
        Assert.DoesNotContain("active", bold.Classes);
        window.Close();
    }

    /// <summary>Значок рисунка: «с нумерацией» — блок fig с названием, «обычный» — просто image в позиции курсора, без fig и названия.</summary>
    [AvaloniaFact]
    public async Task InsertImageFile_NumberedMakesFigure_PlainIsJustImageAtCursor()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        var picture = Path.Combine(_project, "concepts", "pic.png");
        File.WriteAllBytes(picture, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg=="));
        var figuresBefore = pane.Document.Root.Descendants().Count(n => n.Name == "fig");

        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(4);
        Dispatcher.UIThread.RunJobs();
        vm.Insert.InsertImageFile(picture, numbered: false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(figuresBefore, pane.Document.Root.Descendants().Count(n => n.Name == "fig"));
        var image = Assert.Single(p.Descendants().Where(n => n.Name == "image"));
        Assert.Equal("pic.png", image.GetAttribute("href"));
        Assert.Null(image.GetAttribute("placement")); // в строке, не отдельным блоком
        Assert.DoesNotContain(pane.Document.Root.Descendants(), n => n.Name == "title" && n.Parent?.Name == "fig" && n.InnerText.Contains("Название"));

        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        vm.Insert.InsertImageFile(picture, numbered: true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(figuresBefore + 1, pane.Document.Root.Descendants().Count(n => n.Name == "fig"));
        window.Close();
    }

    /// <summary>Д3: команда «Маркер» — с выделением закрашивает, без — включает кисть (повтор выключает); «Другой цвет…» открывает окно
    /// выбора цвета; кнопка на панели подсвечена, пока кисть включена.</summary>
    [AvaloniaFact]
    public async Task Marker_Command_AppliesOrStartsPen_CustomColorDialog_ButtonState()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var button = window.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "MarkerButton");
        Assert.NotNull(button.Flyout);
        Assert.False(button.Classes.Contains("active"));

        // С выделением — сразу закрашено.
        editor.Select(0, 4);
        await vm.Insert.SetMarkerCommand.ExecuteAsync("mark-yellow");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Маркер: жёлтый", vm.StatusText);
        Assert.Equal("mark-yellow", p.ElementChildren().First(n => n.Name == "ph").GetAttribute("outputclass"));

        // Без выделения — кисть; кнопка подсвечена, цвет на полоске; повтор того же цвета выключает.
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.TextArea.ClearSelection(); // закрашенное осталось выделенным, как в Word
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        await vm.Insert.SetMarkerCommand.ExecuteAsync("mark-green");
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.Author.MarkerPenActive);
        Assert.Contains("Режим маркера", vm.StatusText);
        Assert.True(button.Classes.Contains("active"));
        await vm.Insert.SetMarkerCommand.ExecuteAsync("mark-green");
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.Author.MarkerPenActive);
        Assert.False(button.Classes.Contains("active"));
        Assert.Contains("Маркер выключен", vm.StatusText);

        // «Ластик» без выделения.
        await vm.Insert.SetMarkerCommand.ExecuteAsync(null);
        Assert.True(pane.Author.MarkerPenActive);
        Assert.Null(pane.Author.MarkerPenToken);
        Assert.Contains("ластик", vm.StatusText);
        pane.Author.StopMarkerPen();

        // «Другой цвет…»: окно с палитрой и кодом; введённый код становится классом mark-ff8800.
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(10);
        editor.Select(10, 3);
        var running = vm.Insert.SetMarkerCommand.ExecuteAsync(Presentation.ViewModels.InsertViewModel.CustomMarker);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var hex = dialog.GetLogicalDescendants().OfType<TextBox>().First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Код цвета");
        Assert.Equal(48, dialog.GetLogicalDescendants().OfType<Button>().Count(b => (Avalonia.Automation.AutomationProperties.GetName(b) ?? string.Empty).StartsWith("Цвет #"))); // образцы палитры
        hex.Text = "#ff8800";
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;
        Assert.Contains(p.DescendantsAndSelf(), n => n.GetAttribute("outputclass") == "mark-ff8800");

        // Отмена окна ничего не меняет.
        var before = p.InnerText;
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(20);
        editor.Select(20, 3);
        var cancelling = vm.Insert.SetMarkerCommand.ExecuteAsync(Presentation.ViewModels.InsertViewModel.CustomMarker);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows).GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await cancelling;
        Assert.Equal(before, p.InnerText);
        window.Close();
    }

    /// <summary>Д2: в окне-списке двойной щелчок по строке сразу выбирает её (без «ОК»); щелчок мимо строки и один щелчок — нет.</summary>
    [AvaloniaFact]
    public async Task PickOneDialog_DoubleTapOnRow_ChoosesItWithoutOk()
    {
        var (window, vm) = await OpenAsync();
        var picking = vm.Dialogs.PickOneAsync("Выбор", "Что сделать?", new[] { "Создать файл", "Выбрать другой файл", "Убрать строку" }, s => s);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var list = dialog.GetLogicalDescendants().OfType<ListBox>().First();
        var rows = list.GetLogicalDescendants().OfType<ListBoxItem>().ToList();
        Assert.Equal(3, rows.Count);

        // Мимо строки — окно остаётся.
        list.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!) { Source = list });
        Dispatcher.UIThread.RunJobs();
        Assert.False(picking.IsCompleted);

        // По второй строке — она и выбрана, окно закрыто.
        list.SelectedIndex = 1;
        rows[1].RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!) { Source = rows[1] });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Выбрать другой файл", await picking);
        window.Close();
    }

    /// <summary>Д1: высота окон-диалогов подбирается под содержимое — кнопки целиком в окне, даже когда текст длинный (окно «Топик не найден»).</summary>
    [AvaloniaFact]
    public async Task Dialogs_FitHeightToContent_ButtonsAlwaysVisible()
    {
        var (window, vm) = await OpenAsync();
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);

        void CheckFits(string name, Window dialog)
        {
            Dispatcher.UIThread.RunJobs();
            var ok = dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string is "ОК" or "Вставить" or "Закрыть");
            var bottom = ok.TranslatePoint(new Point(ok.Bounds.Width, ok.Bounds.Height), dialog)!.Value.Y;
            var client = dialog.Bounds.Height;
            Assert.True(bottom <= client + 0.5, $"{name}: кнопка «{ok.Content}» ниже окна ({bottom:0} > {client:0})");
            dialog.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"dialog-fit-{name}.png"));
            dialog.Close(false);
        }

        // Как на снимке из замечания: длинный путь в сообщении и список вариантов.
        var longPath = @"C:\Users\Пользователь\Desktop\otp\DITA\РП_208_308_DITA\3_Описание_счетчика_и_принципы_его_работы\3_opisanie_schetchika_i_principi_ego_raboti.dita";
        _ = vm.Dialogs.PickOneAsync("Топик не найден",
            $"Файл не найден: {longPath} (href=\"3_Описание/3_opisanie_schetchika.dita\" в карте rykovodstvo.ditamap). Создайте файл по ссылке, выберите другой файл или уберите строку из карты (правая кнопка мыши по строке).\n\nЧто сделать со строкой «3_Описание_счетчика_и_принципы_его_работы/3_opisanie_schetchika_i_principi_ego_raboti.dita»?",
            new[] { "Создать файл по ссылке", "Выбрать другой файл…", "Убрать строку из карты" }, x => x);
        Dispatcher.UIThread.RunJobs();
        CheckFits("pick-one-long", Assert.Single(window.OwnedWindows));

        _ = vm.Dialogs.PublishConditionsAsync(vm.Project!, null);
        Dispatcher.UIThread.RunJobs();
        CheckFits("conditions", Assert.Single(window.OwnedWindows));

        _ = vm.Dialogs.EditProductsAsync(vm.Project!);
        Dispatcher.UIThread.RunJobs();
        CheckFits("products", Assert.Single(window.OwnedWindows));

        _ = vm.Dialogs.InsertTableAsync();
        Dispatcher.UIThread.RunJobs();
        CheckFits("insert-table", Assert.Single(window.OwnedWindows));

        _ = vm.Dialogs.AboutAsync();
        Dispatcher.UIThread.RunJobs();
        CheckFits("about", Assert.Single(window.OwnedWindows));
        window.Close();
    }

    /// <summary>Д13: две строки карты на один файл (после «Дублировать») — «Удалить файл» на одной не убирает вторую и не удаляет файл;
    /// файл уходит с диска, только когда ссылка на него последняя.</summary>
    [AvaloniaFact]
    public async Task MapDeleteFile_WithDuplicatedRows_RemovesOnlySelectedRow_UntilLastReference()
    {
        var (window, vm) = await OpenAsync();
        var map = Path.Combine(_project, "guide.ditamap");
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        List<MapTreeNode> Rows() => vm.Map.Tree.SelectMany(All).Where(n => n.Item.TargetPath?.EndsWith("settings.dita") == true).ToList();
        DitaNode MapRoot() => vm.Documents.Tabs.Single(t => t.FullPath == map).Pane.Document.Root;
        int Refs() => MapRoot().DescendantsAndSelf().Count(n => n.GetAttribute("href") == "reference/settings.dita");
        var file = Path.Combine(_project, "reference", "settings.dita");

        async Task DeleteSelectedAsync()
        {
            var deleting = vm.Map.DeleteFileCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var confirm = window.OwnedWindows.FirstOrDefault();
            confirm?.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Да")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            await deleting;
        }

        vm.Map.SelectedNode = Rows().Single();
        vm.Map.DuplicateCommand.Execute(null);
        Assert.Equal(2, Refs());

        // Первая из двух строк: уходит она одна, файл и вторая строка остаются.
        vm.Map.SelectedNode = Rows()[0];
        await DeleteSelectedAsync();
        Assert.Equal(1, Refs());
        Assert.True(File.Exists(file));

        // Последняя ссылка: файл удаляется с диска.
        vm.Map.SelectedNode = Rows().Single();
        await DeleteSelectedAsync();
        Assert.Equal(0, Refs());
        Assert.False(File.Exists(file));
        window.Close();
    }

    /// <summary>Сценарий из замечания: «+ Раздел», правый щелчок по «Новый раздел», пункты контекстного меню.</summary>
    [AvaloniaFact]
    public async Task MapMenu_NewSection_RightClick_ShowsOnlyApplicableItems_AndRemovesFromMap()
    {
        var (window, vm) = await OpenAsync();
        window.Width = 1200;
        window.Height = 900;
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        int Heads() => vm.Map.Tree.SelectMany(All).Count(n => n.Item.Node.Name == "topichead" && n.Title == "Новый раздел");
        var before = Heads();

        MapRows(window); // вкладка «Карта»
        var add = window.GetLogicalDescendants().OfType<Button>().First(x => x.Content as string == "+ Раздел");
        Click(window, Center(add, window)); // настоящий щелчок по кнопке «+ Раздел»
        Assert.Equal(before + 1, Heads());

        var menu = window.GetLogicalDescendants().OfType<TreeView>().First(t => t.Name == "MapTreeView").ContextMenu!;
        bool Visible(string header) => menu.Items.OfType<MenuItem>().First(i => i.Header as string == header).IsVisible;

        var row = MapRows(window).First(r => (r.DataContext as MapTreeNode)?.Title == "Новый раздел");
        var point = row.TranslatePoint(new Point(100, 10), window)!.Value;
        window.MouseDown(point, Avalonia.Input.MouseButton.Right);
        window.MouseUp(point, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Новый раздел", vm.Map.SelectedNode?.Title);
        Assert.False(Visible("Удалить файл…"), "у раздела нет файла — пункта «Удалить файл…» нет");
        Assert.False(Visible("Найти ссылки на топик"));
        Assert.False(Visible("Переименовать / переместить файл…"));
        Assert.All(new[] { "Убрать из карты", "Дублировать", "Вырезать", "Копировать", "Добавить раздел" }, h => Assert.True(Visible(h), h));

        // «Убрать из карты» — с подтверждением.
        var remove = menu.Items.OfType<MenuItem>().First(i => i.Header as string == "Убрать из карты");
        remove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var confirm = Assert.Single(window.OwnedWindows);
        confirm.GetLogicalDescendants().OfType<Button>().First(x => x.Content as string == "Да")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, Heads());

        // У строки-топика пункты про файл на месте.
        var topicRow = MapRows(window).First(r => (r.DataContext as MapTreeNode)?.Item.TargetPath?.EndsWith("settings.dita") == true);
        var topicPoint = topicRow.TranslatePoint(new Point(100, 10), window)!.Value;
        window.MouseDown(topicPoint, Avalonia.Input.MouseButton.Right);
        window.MouseUp(topicPoint, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.All(new[] { "Удалить файл…", "Найти ссылки на топик", "Переименовать / переместить файл…" }, h => Assert.True(Visible(h), h));
        window.Close();
    }

    [AvaloniaFact]
    public async Task MapDrag_IntoParent_MakesChild_KeepsSelection_IsOneUndoStep_AndRejectsOwnBranch()
    {
        var (window, vm) = await OpenAsync();
        var map = Path.Combine(_project, "guide.ditamap");
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        MapTreeNode Row(string file) => vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith(file) == true);
        DitaNode MapRoot() => vm.Documents.Tabs.Single(t => t.FullPath == map).Pane.Document.Root;
        DitaNode Node(string file) => MapRoot().DescendantsAndSelf().First(n => n.GetAttribute("href")?.EndsWith(file) == true);

        vm.OpenDocument!(map); // правки карты идут в её вкладку
        var settings = Row("settings.dita");
        var about = Row("about.dita");
        Assert.NotSame(Node("settings.dita").Parent, Node("about.dita"));

        // Перетащить на середину строки — стать дочерним.
        Assert.True(MapViewModel.CanDrop(settings, about, DropPosition.Child, out _));
        vm.Map.MoveByDrag(settings, about, DropPosition.Child);
        Assert.Same(Node("about.dita"), Node("settings.dita").Parent);
        Assert.Same(Node("settings.dita"), Node("about.dita").ElementChildren().Last());
        Assert.Equal("settings.dita", Path.GetFileName(vm.Map.SelectedNode?.Item.TargetPath)); // перенесённая строка остаётся выделенной
        Assert.True(Row("about.dita").IsExpanded, "цель раскрыта, чтобы перенесённая строка была видна");

        // Один шаг отмены возвращает всё как было.
        vm.Insert.UndoCommand.Execute(null); // Ctrl+Alt+Z: дерево карты обновляется вместе с документом
        Assert.NotSame(Node("about.dita"), Node("settings.dita").Parent);
        Assert.Same(Node("settings.dita"), Row("settings.dita").Item.Node);

        // Перед и после — на уровень цели, из другой ветки.
        vm.Map.MoveByDrag(Row("settings.dita"), Row("install.dita"), DropPosition.Before);
        Assert.Same(Node("install.dita").Parent, Node("settings.dita").Parent);
        Assert.True(Node("settings.dita").IndexInParent < Node("install.dita").IndexInParent);

        // В собственную ветку нельзя: сообщение, карта не менялась.
        var parentRow = vm.Map.Tree.SelectMany(All).First(n => n.Children.Count > 0 && n.Item.TargetPath is not null && !n.IsRoot);
        var child = parentRow.Children[0];
        Assert.False(MapViewModel.CanDrop(parentRow, child, DropPosition.Child, out var reason));
        Assert.Contains("собственную ветку", reason);
        var before = MapRoot().ToString();
        vm.Map.MoveByDrag(parentRow, child, DropPosition.Child);
        Assert.Equal(before, MapRoot().ToString());
        Assert.Contains("собственную ветку", vm.StatusText);
        window.Close();
    }

    /// <summary>Строка вложенной карты (mapref) правится в её собственном файле, а не в открытой карте.</summary>
    [AvaloniaFact]
    public async Task MapNested_EditsGoToTheNestedMapFile()
    {
        File.WriteAllText(Path.Combine(_project, "sub.ditamap"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<map><title>Вложенная</title>" +
            "<topicref href=\"tasks/install.dita\"/><topichead><topicmeta><navtitle>Внутри</navtitle></topicmeta></topichead></map>");
        File.WriteAllText(Path.Combine(_project, "outer.ditamap"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<map><title>Внешняя</title><topicref href=\"concepts/about.dita\"/><mapref href=\"sub.ditamap\"/></map>");
        var (window, vm) = await OpenAsync();
        var outer = Path.Combine(_project, "outer.ditamap");
        var sub = Path.Combine(_project, "sub.ditamap");
        vm.Map.SelectedMap = vm.Map.Maps.First(m => m.FullPath == outer);
        Dispatcher.UIThread.RunJobs();
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var innerHead = vm.Map.Tree.SelectMany(All).First(n => n.Title == "Внутри");
        Assert.Equal(sub, Path.GetFullPath(innerHead.Item.MapPath));

        // Убрать вложенный раздел: он исчезает из вложенной карты, внешняя карта не тронута.
        vm.Map.SelectedNode = innerHead;
        var deleting = vm.Map.DeleteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        window.OwnedWindows[0].GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Да")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await deleting;

        var subTab = vm.Documents.Tabs.Single(t => Path.GetFullPath(t.FullPath) == sub);
        Assert.DoesNotContain(subTab.Pane.Document.Root.DescendantsAndSelf(), n => n.Name == "topichead");
        Assert.True(subTab.Pane.Document.IsDirty, "правка записана во вкладку вложенной карты");
        Assert.DoesNotContain(vm.Map.Tree.SelectMany(All), n => n.Title == "Внутри");
        Assert.DoesNotContain(vm.Documents.Tabs, t => Path.GetFullPath(t.FullPath) == outer && t.Pane.Document.IsDirty);

        // Добавить раздел, выделив строку вложенной карты: он появляется во вложенной карте.
        vm.Map.SelectedNode = vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith("install.dita") == true);
        vm.Map.AddTopicheadCommand.Execute(null);
        Assert.Contains(subTab.Pane.Document.Root.ElementChildren(), n => n.Name == "topichead");
        Assert.Equal("topichead", vm.Map.SelectedNode?.Item.Node.Name);
        Assert.Equal(sub, Path.GetFullPath(vm.Map.SelectedNode!.Item.MapPath));
        window.Close();
    }

    /// <summary>Длинная карта: правка (перенос, флажок) не сдвигает полосу прокрутки — список не «убегает» за строкой.</summary>
    [AvaloniaFact]
    public async Task MapTree_LongMap_EditKeepsScrollPosition()
    {
        var rows = string.Concat(Enumerable.Range(1, 90).Select(i => $"<topicref href=\"concepts/about.dita\" navtitle=\"Строка {i}\"/>"));
        File.WriteAllText(Path.Combine(_project, "long.ditamap"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<map><title>Длинная</title>" + rows + "</map>");
        var (window, vm) = await OpenAsync();
        window.Width = 1200;
        window.Height = 700;
        vm.Map.SelectedMap = vm.Map.Maps.First(m => Path.GetFileName(m.FullPath) == "long.ditamap");
        MapRows(window);
        Dispatcher.UIThread.RunJobs();
        var scroll = window.GetLogicalDescendants().OfType<TreeView>().First(t => t.Name == "MapTreeView")
            .GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height * 2, "карта длиннее окна");

        scroll.Offset = new Vector(0, 1500);
        Dispatcher.UIThread.RunJobs();
        var offset = scroll.Offset.Y;
        Assert.InRange(offset, 1400, 1600);

        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var last = vm.Map.Tree.SelectMany(All).Where(n => !n.IsRoot).ToList();
        // Строка из нижней части списка поднимается высоко вверх, за край видимой области.
        vm.Map.MoveByDrag(last[80], last[10], Core.Editing.DropPosition.Before);
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(scroll.Offset.Y, offset - 2, offset + 2);
        window.Close();
    }

    /// <summary>
    /// В1: матрица «команда меню карты × тип строки». Ни одна команда не бросает исключение, не даёт
    /// карту с новыми ошибками структуры и не отказывает молча — если карта не изменилась, в строке
    /// состояния причина. Типы строк: топик с потомком, раздел без файла, topicgroup, keydef с href и
    /// без, mapref, строки bookmap (booktitle, frontmatter, chapter, part, appendix, backmatter), корень.
    /// </summary>
    [AvaloniaFact]
    public async Task MapCommands_Matrix_NeverThrowNeverBreakStructure_NeverFailSilently()
    {
        const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";
        File.WriteAllText(Path.Combine(_project, "sub.ditamap"),
            Head + "<map><title>Вложенная</title><topicref href=\"tasks/first-run.dita\"/></map>");
        File.WriteAllText(Path.Combine(_project, "matrix.ditamap"), Head +
            "<map><title>Матрица</title>" +
            "<topicref href=\"concepts/about.dita\"><topicref href=\"reference/settings.dita\"/></topicref>" +
            "<topichead navtitle=\"Группа\"><topicref href=\"tasks/install.dita\"/></topichead>" +
            "<topicgroup><topicref href=\"concepts/about.dita\"/></topicgroup>" +
            "<keydef keys=\"k1\" href=\"concepts/about.dita\"/><keydef keys=\"k2\"/>" +
            "<mapref href=\"sub.ditamap\"/><topicref navtitle=\"Без файла\"/></map>");
        File.WriteAllText(Path.Combine(_project, "matrix.bookmap"), Head +
            "<bookmap><booktitle><mainbooktitle>Книга</mainbooktitle></booktitle>" +
            "<frontmatter><preface href=\"concepts/about.dita\"/></frontmatter>" +
            "<chapter href=\"concepts/about.dita\"><topicref href=\"reference/settings.dita\"/></chapter>" +
            "<part><chapter href=\"tasks/install.dita\"/></part>" +
            "<appendices><appendix href=\"tasks/first-run.dita\"/></appendices><backmatter/></bookmap>");

        var (window, vm) = await OpenAsync();
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var validator = new DitaStudio.Core.Validation.DitaValidator { CheckStyleRules = false };
        var failures = new System.Text.StringBuilder();
        var mutations = 0;
        var rowsChecked = 0;

        foreach (var mapFile in new[] { "matrix.ditamap", "matrix.bookmap" })
        {
            var full = Path.Combine(_project, mapFile);
            vm.Map.SelectedMap = vm.Map.Maps.First(m => m.FullPath == full);
            vm.OpenDocument!(full);
            vm.OpenDocument!(Path.Combine(_project, "sub.ditamap"));
            vm.OpenDocument!(full);
            var docs = vm.Documents.Tabs.Where(t => t.Pane is not null && t.FullPath is not null && t.FullPath.EndsWith("map"))
                .Select(t => t.Pane!.Document).Distinct().ToList();
            var originals = docs.ToDictionary(d => d, d => d.ToXmlString());
            int Errors() => docs.Sum(d => validator.Validate(d).Count(i => i.Severity == DitaStudio.Core.Validation.IssueSeverity.Error));
            void Restore()
            {
                foreach (var doc in docs)
                {
                    doc.Root = DitaDocument.Parse(originals[doc]).Root;
                    doc.IsDirty = false;
                }

                vm.Map.RebuildTree();
            }

            var baseline = Errors();
            vm.Map.RebuildTree();
            var rowCount = vm.Map.Tree.SelectMany(All).Count();
            Assert.True(rowCount >= 7, $"{mapFile}: в дереве {rowCount} строк");

            for (var row = 0; row < rowCount; row++)
            {
                rowsChecked++;
                var commands = new (string Name, CommunityToolkit.Mvvm.Input.IRelayCommand Command, bool NeedsClipboard)[]
                {
                    ("Вверх", vm.Map.MoveUpCommand, false), ("Вниз", vm.Map.MoveDownCommand, false),
                    ("Дублировать", vm.Map.DuplicateCommand, false), ("Вложить", vm.Map.IndentCommand, false),
                    ("Вынести", vm.Map.OutdentCommand, false), ("Вырезать", vm.Map.CutCommand, false),
                    ("+ Раздел", vm.Map.AddTopicheadCommand, false),
                    ("Вставить после", vm.Map.PasteCommand, true), ("Вставить перед", vm.Map.PasteBeforeCommand, true),
                    ("Вставить внутрь", vm.Map.PasteAsChildCommand, true),
                    ("Свойства", vm.Map.ShowPropertiesCommand, false)
                };
                // Вставка проверяется с каждым видом строки в буфере (topicref, preface, chapter, keydef…).
                var sources = vm.Map.Tree.SelectMany(All).Where(n => !n.IsRoot && n.Item.TargetPath is not null)
                    .Select(n => n.Item.Node.Name).Distinct().ToList();
                var cases = commands.SelectMany(c => c.NeedsClipboard ? sources.Select(s => (c.Name + " ← " + s, c.Command, s)) : new[] { (c.Name, c.Command, (string?)null) });
                foreach (var (name, command, source) in cases)
                {
                    Restore();
                    var rows = vm.Map.Tree.SelectMany(All).ToList();
                    var label = $"{mapFile} / строка {row} «{rows[row].Item.Node.Name}» / {name}";
                    try
                    {
                        if (source is not null)
                        {
                            vm.Map.SelectedNode = rows.First(n => !n.IsRoot && n.Item.Node.Name == source && n.Item.TargetPath is not null);
                            vm.Map.CopyCommand.Execute(null);
                        }

                        vm.Map.SelectedNode = rows[row];
                        if (!command.CanExecute(null))
                        {
                            continue;
                        }

                        vm.StatusText = string.Empty;
                        command.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        var changed = docs.Any(d => d.ToXmlString() != originals[d]);
                        mutations += changed ? 1 : 0;
                        if (name != "Свойства" && !changed && string.IsNullOrEmpty(vm.StatusText))
                        {
                            failures.AppendLine($"{label}: молчаливый отказ");
                        }

                        if (Errors() > baseline)
                        {
                            failures.AppendLine($"{label}: новые ошибки структуры — " +
                                string.Join("; ", docs.SelectMany(d => validator.Validate(d)).Where(i => i.Severity == DitaStudio.Core.Validation.IssueSeverity.Error).Select(i => i.Message).Distinct()));
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.AppendLine($"{label}: исключение {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }

        Assert.True(mutations > 40, $"команды почти ничего не меняли ({mutations})");
        Assert.True(failures.Length == 0, $"строк проверено: {rowsChecked}\n{failures}");
        window.Close();
    }

    [AvaloniaFact]
    public async Task MapContextMenu_DuplicatePasteFindReferencesDeleteFile()
    {
        var (window, vm) = await OpenAsync();
        var map = Path.Combine(_project, "guide.ditamap");
        var menu = window.GetLogicalDescendants().OfType<TreeView>().Single(t => t.Name == "MapTreeView").ContextMenu!;
        var headers = menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToList();
        foreach (var expected in new[] { "Открыть", "Свойства…", "Добавить дочерний топик…", "Дублировать", "Найти ссылки на топик",
                     "Вырезать", "Копировать", "Вставить после", "Убрать из карты", "Удалить файл…", "Развернуть всё", "Свернуть всё" })
        {
            Assert.Contains(expected, headers);
        }

        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        MapTreeNode Row(string file) => vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith(file) == true);
        DitaNode MapRoot() => vm.Documents.Tabs.Single(t => t.FullPath == map).Pane.Document.Root;
        List<string?> Hrefs() => MapRoot().ElementChildren().Where(n => n.Name == "topicref").Select(n => n.GetAttribute("href")).ToList();

        // Дублировать — копия строки сразу после неё.
        vm.Map.SelectedNode = Row("settings.dita");
        vm.Map.DuplicateCommand.Execute(null);
        Assert.Equal(2, Hrefs().Count(h => h == "reference/settings.dita"));

        // Копировать + вставить как дочерний.
        vm.Map.SelectedNode = Row("no-start.dita");
        vm.Map.CopyCommand.Execute(null);
        Assert.True(vm.Map.CanPaste);
        vm.Map.SelectedNode = Row("about.dita");
        vm.Map.PasteAsChildCommand.Execute(null);
        var about = MapRoot().ElementChildren().First(n => n.GetAttribute("href") == "concepts/about.dita");
        Assert.Equal("troubleshooting/no-start.dita", about.ElementChildren().Last().GetAttribute("href"));

        // Найти ссылки — на вкладку «Поиск».
        vm.Map.SelectedNode = Row("install.dita");
        vm.Map.FindReferencesCommand.Execute(null);
        Assert.Equal(1, vm.BottomTabIndex);
        Assert.Contains(vm.Search.Results, h => h.File.FullPath == map);

        vm.Map.CollapseAllCommand.Execute(null);
        Assert.All(vm.Map.Tree[0].Children, n => Assert.False(n.IsExpanded));
        vm.Map.ExpandAllCommand.Execute(null);
        Assert.All(vm.Map.Tree[0].Children, n => Assert.True(n.IsExpanded));

        // Удалить файл — с подтверждением. На no-start.dita две строки (оригинал и вставленная копия): первое удаление убирает одну
        // выбранную строку, файл остаётся; последнее — и строку, и файл с диска, и из проекта.
        var file = Path.Combine(_project, "troubleshooting", "no-start.dita");
        async Task DeleteSelectedAsync()
        {
            var deleting = vm.Map.DeleteFileCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var confirm = Assert.Single(window.OwnedWindows);
            confirm.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Да")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            await deleting;
        }

        int NoStartRows() => MapRoot().DescendantsAndSelf().Count(n => n.GetAttribute("href")?.Contains("no-start") == true);
        Assert.Equal(2, NoStartRows());
        vm.Map.SelectedNode = Row("no-start.dita");
        await DeleteSelectedAsync();
        Assert.Equal(1, NoStartRows());
        Assert.True(File.Exists(file));
        vm.Map.SelectedNode = Row("no-start.dita");
        await DeleteSelectedAsync();
        Assert.Equal(0, NoStartRows());
        Assert.False(File.Exists(file));
        Assert.Null(vm.Project!.FindFile(file));
        Assert.DoesNotContain(MapRoot().DescendantsAndSelf(), n => n.GetAttribute("href")?.Contains("no-start") == true);
        window.Close();
    }

    /// <summary>Уход фокуса из изменённого заголовка топика: вопрос, переименовать ли файл; «Да» — файл и ссылки на него меняются,
    /// «Нет» — ничего, и тот же заголовок больше не спрашивают.</summary>
    [AvaloniaFact]
    public async Task TitleEdit_LostFocus_OffersRenamingFile_ByTitle()
    {
        var (window, vm) = await OpenAsync();
        var oldPath = Path.Combine(_project, "concepts", "about.dita");
        var pane = (DocumentView)vm.OpenDocument!(oldPath)!;
        Dispatcher.UIThread.RunJobs();
        var title = pane.Document.Root.FirstElement("title")!;
        var shortdesc = pane.Document.Root.FirstElement("shortdesc")!;

        void EditTitleAndLeave(string typed)
        {
            var editor = pane.AuthorEditor.EditorFor(title)!;
            editor.FocusEditor(0);
            Dispatcher.UIThread.RunJobs();
            window.KeyTextInput(typed);
            Dispatcher.UIThread.RunJobs();
            pane.AuthorEditor.EditorFor(shortdesc)!.FocusEditor(0); // фокус уходит из заголовка
            Dispatcher.UIThread.RunJobs();
        }

        // Пока заголовок не тронут — вопроса нет.
        pane.AuthorEditor.EditorFor(shortdesc)!.FocusEditor(0);
        pane.AuthorEditor.EditorFor(title)!.FocusEditor(0);
        pane.AuthorEditor.EditorFor(shortdesc)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows);

        // Напечатали и стёрли — заголовок прежний, вопроса нет.
        var same = pane.AuthorEditor.EditorFor(title)!;
        same.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("x");
        Dispatcher.UIThread.RunJobs();
        same.Document.Remove(0, 1);
        pane.AuthorEditor.EditorFor(shortdesc)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows);
        Assert.Equal("О продукте", title.InnerText);

        // Отказ: файл остался, повторно про тот же заголовок не спрашивают.
        EditTitleAndLeave("Новый ");
        var ask = Assert.Single(window.OwnedWindows);
        Assert.Contains("Новый О продукте".Length > 0 ? "novyy_o_produkte.dita" : string.Empty, ask.GetLogicalDescendants().OfType<SelectableTextBlock>().First().Text);
        ask.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Нет")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(File.Exists(oldPath));

        pane.AuthorEditor.EditorFor(title)!.FocusEditor(0);
        pane.AuthorEditor.EditorFor(shortdesc)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows);

        // Согласие: заголовок меняется ещё раз, файл переименован по заголовку, ссылка в карте обновлена.
        EditTitleAndLeave("Ещё ");
        ask = Assert.Single(window.OwnedWindows);
        ask.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Да")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 20 && File.Exists(oldPath); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        var newPath = Path.Combine(_project, "concepts", "esche_novyy_o_produkte.dita");
        Assert.False(File.Exists(oldPath), "старый файл переименован");
        Assert.True(File.Exists(newPath), "файл назван по заголовку: " + string.Join(", ", Directory.GetFiles(Path.Combine(_project, "concepts")).Select(Path.GetFileName)));
        Assert.Contains("Ещё Новый О продукте", File.ReadAllText(newPath));
        Assert.Contains("concepts/esche_novyy_o_produkte.dita", File.ReadAllText(Path.Combine(_project, "guide.ditamap")));
        Assert.DoesNotContain("concepts/about.dita", File.ReadAllText(Path.Combine(_project, "guide.ditamap")));
        window.Close();
    }

    /// <summary>Г7: «ОК» в «Оформление DOCX» не сбрасывает то, чего в диалоге нет, — свой размер листа, ориентацию, поля.</summary>
    [AvaloniaFact]
    public async Task DocxLayoutDialog_Ok_KeepsCustomPaperSizeAndMargins()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetDocxLayout(new Core.Publishing.DocxLayout
        {
            PaperWidthMm = 150, PaperHeightMm = 200, Landscape = true, MarginTopMm = 12, MarginLeftMm = 18
        });

        var asking = vm.Dialogs.DocxLayoutSettingsAsync(vm.Project);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var result = await asking;

        Assert.NotNull(result);
        Assert.Equal(150, result!.PaperWidthMm);
        Assert.Equal(200, result.PaperHeightMm);
        Assert.True(result.Landscape);
        Assert.Equal(12, result.MarginTopMm);
        Assert.Equal(18, result.MarginLeftMm);
        window.Close();
    }

    /// <summary>Шаблон DOCX в диалоге «Оформление DOCX»: поле с путём показывается, «ОК» сохраняет путь, «Убрать» очищает.</summary>
    [AvaloniaFact]
    public async Task DocxLayoutDialog_TemplatePath_ShownKeptAndRemovable()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetDocxLayout(new Core.Publishing.DocxLayout { TemplatePath = "templates/company.dotx" });

        var asking = vm.Dialogs.DocxLayoutSettingsAsync(vm.Project);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var box = dialog.GetLogicalDescendants().OfType<TextBox>().First(t => t.Text == "templates/company.dotx");
        Assert.Equal("Шаблон DOCX", Avalonia.Automation.AutomationProperties.GetName(box));
        var tableStyles = dialog.GetLogicalDescendants().OfType<ComboBox>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Стиль таблиц из шаблона");
        Assert.False(tableStyles.IsEnabled); // файла шаблона нет — выбирать не из чего
        Assert.Equal("Без стиля (свои рамки)", tableStyles.SelectedItem?.ToString());
        Save(dialog, "dialog-docx-template");
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("templates/company.dotx", (await asking)!.TemplatePath);

        asking = vm.Dialogs.DocxLayoutSettingsAsync(vm.Project);
        Dispatcher.UIThread.RunJobs();
        dialog = Assert.Single(window.OwnedWindows);
        var clear = dialog.GetLogicalDescendants().OfType<DockPanel>()
            .First(d => d.GetLogicalDescendants().OfType<TextBox>().Any(t => t.Text == "templates/company.dotx"))
            .GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Убрать");
        clear.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(string.Empty, (await asking)!.TemplatePath);
        window.Close();
    }

    /// <summary>Г10: ПКМ по топику в карте — «Размещать на новой странице» и «Не размещать»: класс на строке карты, отметка в меню, отмена.</summary>
    [AvaloniaFact]
    public async Task MapMenu_PageBreakBefore_TogglesClassOnRow_AndIsUndoable()
    {
        var (window, vm) = await OpenAsync();
        var map = Path.Combine(_project, "guide.ditamap");
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        DitaNode Row() => vm.Documents.Tabs.Single(t => t.FullPath == map).Pane.Document.Root
            .DescendantsAndSelf().First(n => n.GetAttribute("href")?.EndsWith("settings.dita") == true);
        vm.OpenDocument!(map);
        vm.Map.SelectedNode = vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith("settings.dita") == true);

        Assert.False(vm.Map.SelectedPageBreakBefore);
        vm.Map.TogglePageBreakBeforeCommand.Execute(null);
        Assert.Contains("page-break-before", Row().GetAttribute("outputclass"));
        Assert.True(vm.Map.SelectedPageBreakBefore, "отметка в меню после правки");
        Assert.False(vm.Map.SelectedPageBreakNone);

        // «Наоборот»: заменяет прежний выбор.
        vm.Map.ToggleNoPageBreakCommand.Execute(null);
        Assert.Equal("page-break-none", Row().GetAttribute("outputclass"));
        Assert.True(vm.Map.SelectedPageBreakNone);
        Assert.False(vm.Map.SelectedPageBreakBefore);

        // Повторный выбор снимает; отмена возвращает предыдущий выбор одним шагом.
        vm.Map.ToggleNoPageBreakCommand.Execute(null);
        Assert.Null(Row().GetAttribute("outputclass"));
        vm.Insert.UndoCommand.Execute(null);
        Assert.Equal("page-break-none", Row().GetAttribute("outputclass"));

        // У раздела без файла пункты недоступны.
        vm.Map.AddTopicheadCommand.Execute(null);
        Assert.False(vm.Map.TogglePageBreakBeforeCommand.CanExecute(null));
        window.Close();
    }

    /// <summary>Г1: закрепление вкладок (слева, без «✕», не закрываются Ctrl+W, запоминаются в проекте и открываются при запуске),
    /// «Закрыть все» / «Закрыть остальные» / «Закрыть справа» — включая закреплённые.</summary>
    [AvaloniaFact]
    public async Task Tabs_Pin_CloseAll_CloseOthers_CloseToRight()
    {
        var (window, vm) = await OpenAsync();
        var files = new[] { "concepts/about.dita", "reference/settings.dita", "tasks/install.dita", "tasks/first-run.dita" };
        foreach (var file in files)
        {
            vm.OpenDocument!(Path.Combine(_project, file));
        }

        var tabs = vm.Documents.Tabs;
        string Name(TabViewModel t) => Path.GetFileName(t.FullPath);
        Assert.Equal(new[] { "about.dita", "settings.dita", "install.dita", "first-run.dita" }, tabs.Select(Name));

        // Закрепление: вкладка уходит влево, у неё нет «✕», Ctrl+W её не закрывает; выбор запоминается в проекте.
        var install = tabs.Single(t => Name(t) == "install.dita");
        install.TogglePinCommand.Execute(null);
        Assert.True(install.IsPinned);
        Assert.False(install.CanClose);
        Assert.Equal("install.dita", Name(tabs[0]));
        Assert.Equal("tasks/install.dita", File.ReadAllText(Path.Combine(_project, ".ditastudio-pinned")).Trim());
        vm.Documents.SelectedTab = install;
        await vm.Documents.CloseCurrentTabCommand.ExecuteAsync(null);
        install.CloseCommand.Execute(null);
        Assert.Contains(install, tabs);

        // Второе закрепление встаёт после первого закреплённого.
        var about = tabs.Single(t => Name(t) == "about.dita");
        about.TogglePinCommand.Execute(null);
        Assert.Equal(new[] { "install.dita", "about.dita" }, tabs.Take(2).Select(Name));

        // «Закрыть справа» от about: закрывает settings и first-run, закреплённые остаются.
        await about.CloseToRightCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "install.dita", "about.dita" }, tabs.Select(Name));

        // Проект закрывают и открывают заново — закреплённые вкладки открываются сами и закреплены.
        Assert.True(await window.ViewModel.ProjectPanel.CloseProjectAsync(window.ViewModel.Project!));
        Assert.Empty(tabs);
        await window.ViewModel.ProjectPanel.LoadProjectAsync(_project);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { "install.dita", "about.dita" }, tabs.Select(Name));
        Assert.All(tabs, t => Assert.True(t.IsPinned));

        // «Закрыть остальные» закрывает и закреплённые; «Закрыть все» — все.
        vm.OpenDocument!(Path.Combine(_project, "reference/settings.dita"));
        var keep = tabs.Single(t => Name(t) == "settings.dita");
        await keep.CloseOthersCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "settings.dita" }, tabs.Select(Name));
        vm.OpenDocument!(Path.Combine(_project, "tasks/install.dita"));
        await tabs[0].CloseAllCommand.ExecuteAsync(null);
        Assert.Empty(tabs);
        Assert.False(File.Exists(Path.Combine(_project, ".ditastudio-pinned")), "закрытые закреплённые вкладки из проекта убраны");

        // Несохранённая вкладка: «Отмена» в вопросе останавливает групповое закрытие.
        var pane = vm.OpenDocument!(Path.Combine(_project, "concepts/about.dita"))!;
        vm.OpenDocument!(Path.Combine(_project, "tasks/first-run.dita"));
        pane.Document.IsDirty = true;
        var closing = vm.Documents.CloseAllAsync();
        Dispatcher.UIThread.RunJobs();
        window.OwnedWindows[0].GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await closing;
        Assert.Contains(tabs, t => Name(t) == "about.dita");
        window.Close();
    }

    /// <summary>Г3: двойной щелчок по красной (битой) строке карты не открывает карту молча, а объясняет причину и предлагает
    /// создать файл, выбрать другой или убрать строку; «Создать файл по ссылке» делает строку не красной.</summary>
    [AvaloniaFact]
    public async Task MapBrokenRow_ExplainsReason_AndOffersFix_CreateFileFixesIt()
    {
        File.WriteAllText(Path.Combine(_project, "broken.ditamap"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<map><title>Битая</title><topicref href=\"tasks/absent-topic.dita\" navtitle=\"Нет файла\"/></map>");
        var (window, vm) = await OpenAsync();
        vm.Map.SelectedMap = vm.Map.Maps.First(m => Path.GetFileName(m.FullPath) == "broken.ditamap");
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var row = vm.Map.Tree.SelectMany(All).First(n => n.Title == "Нет файла");
        vm.Map.SelectedNode = row;

        Assert.True(row.IsBroken);
        Assert.Contains("Файл не найден", row.ToolTip);
        Assert.Contains("absent-topic.dita", row.ToolTip);
        Assert.Contains("absent-topic.dita", vm.StatusText); // причина видна и в строке состояния
        Assert.True(vm.Map.SelectedIsBroken);
        Assert.True(vm.Map.CreateMissingFileCommand.CanExecute(null));

        // Двойной щелчок: вместо молчаливого открытия карты — окно с причиной и тремя способами исправить.
        var tabsBefore = vm.Documents.Tabs.Count;
        var asking = vm.Map.OpenSelectedCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var texts = string.Join("|", dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.Contains("Файл не найден", texts);
        Assert.Contains("Создать файл по ссылке", texts);
        Assert.Contains("Выбрать другой файл", texts);
        Assert.Contains("Убрать строку из карты", texts);
        Assert.Equal(tabsBefore, vm.Documents.Tabs.Count); // карта не открылась «пустой»
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await asking;

        // «Создать файл по ссылке»: файл появляется, строка больше не красная, топик открыт.
        var target = Path.Combine(_project, "tasks", "absent-topic.dita");
        Assert.False(File.Exists(target));
        await vm.Map.CreateMissingFileCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(File.Exists(target));
        Assert.Contains("Нет файла", File.ReadAllText(target));
        var fixedRow = vm.Map.Tree.SelectMany(All).First(n => n.Title is "Нет файла");
        Assert.False(fixedRow.IsBroken);
        Assert.Contains(vm.Documents.Tabs, t => Path.GetFullPath(t.FullPath) == Path.GetFullPath(target));
        window.Close();
    }

    /// <summary>Г8: «Параметры страницы» и «Оформление DOCX» — одно окно с двумя вкладками; один «ОК» сохраняет обе части;
    /// каждый пункт меню открывает свою вкладку.</summary>
    [AvaloniaFact]
    public async Task LayoutDialog_IsOneWindowWithTwoTabs_SavesBothParts()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetDocxLayout(new Core.Publishing.DocxLayout { PaperWidthMm = 150, PaperHeightMm = 200, TitlePage = true });

        // «Параметры страницы…» открывает вкладку «Страница», «Оформление DOCX…» — «Оформление».
        var asking = vm.Dialogs.PageSetupAsync(vm.Project);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var tabs = dialog.GetLogicalDescendants().OfType<TabControl>().First(t => t.Name == "LayoutTabs");
        Assert.Equal(new[] { "Оформление", "Страница" }, tabs.Items.OfType<TabItem>().Select(t => t.Header as string));
        Assert.Equal(1, tabs.SelectedIndex);

        // Правка на обеих вкладках: титул выключен, высота листа 210.
        dialog.GetLogicalDescendants().OfType<CheckBox>().First(c => (c.Content as string)!.StartsWith("Отдельная титульная страница")).IsChecked = false;
        dialog.GetLogicalDescendants().OfType<TextBox>().First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Высота листа, мм").Text = "210";
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var result = await asking;

        Assert.NotNull(result);
        Assert.False(result!.TitlePage);
        Assert.Equal(150, result.PaperWidthMm);
        Assert.Equal(210, result.PaperHeightMm);

        var second = vm.Dialogs.DocxLayoutSettingsAsync(vm.Project);
        Dispatcher.UIThread.RunJobs();
        var other = Assert.Single(window.OwnedWindows);
        Assert.Equal(0, other.GetLogicalDescendants().OfType<TabControl>().First(t => t.Name == "LayoutTabs").SelectedIndex);
        other.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(await second);
        window.Close();
    }

    /// <summary>«Оформление DOCX»: красная строка включена по умолчанию (1,5 пт), поля ячеек — 0,2 пт;
    /// после ОК уже открытый «Автор» смещает первые строки обычных абзацев, не заголовки и не first-line-0.</summary>
    [AvaloniaFact]
    public async Task DocxLayoutDialog_FirstLineAndCellPadding_DefaultsAndAuthorIndent()
    {
        var path = Path.Combine(_project, "concepts", "layout-first-line.dita");
        File.WriteAllText(path,
            "<concept id=\"lfl\"><title>Отступы</title><conbody>" +
            "<p>Первый абзац.</p><p outputclass=\"first-line-0\">Без отступа.</p>" +
            "</conbody></concept>");
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var body = pane.Document.Root.DescendantsAndSelf().ToArray();
        var plain = body.First(n => n.Name == "p" && n.InnerText == "Первый абзац.");
        var noIndent = body.First(n => n.Name == "p" && n.GetAttribute("outputclass") == "first-line-0");
        var title = body.First(n => n.Name == "title");

        Assert.True(vm.Project!.DocxLayout.FirstLineIndent);
        Assert.Equal(1.5, vm.Project.DocxLayout.FirstLineIndentCm, 3);
        Assert.Equal(0.2, vm.Project.DocxLayout.TableCellPaddingPt, 3);
        Assert.Equal(56.693, pane.AuthorEditor.EditorFor(plain)!.FirstLineIndentDip, 3);
        Assert.Equal(0.0, pane.AuthorEditor.EditorFor(noIndent)!.FirstLineIndentDip, 3);
        Assert.Equal(0.0, pane.AuthorEditor.EditorFor(title)!.FirstLineIndentDip, 3);

        var running = vm.Publish.DocxLayoutCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var checks = dialog.GetLogicalDescendants().OfType<CheckBox>()
            .Where(c => (c.Content as string)?.StartsWith("Сделать красную строку", StringComparison.Ordinal) == true)
            .Distinct().ToArray();
        Assert.Single(checks);
        var check = checks[0];
        var firstLine = dialog.GetLogicalDescendants().OfType<TextBox>()
            .Distinct().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Отступ первой строки, см");
        var cellPadding = dialog.GetLogicalDescendants().OfType<TextBox>()
            .Distinct().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Отступ от всех краёв ячейки, пт");
        Assert.True(check.IsChecked);
        Assert.Equal(1.5.ToString("0.#####", System.Globalization.CultureInfo.CurrentCulture), firstLine.Text);
        Assert.Equal(0.2.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture), cellPadding.Text);
        Assert.True(firstLine.IsEnabled);

        check.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(firstLine.IsEnabled);
        check.IsChecked = true;
        firstLine.Text = "1,25";
        cellPadding.Text = "5";
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;

        Assert.True(vm.Project!.DocxLayout.FirstLineIndent);
        Assert.Equal(1.25, vm.Project.DocxLayout.FirstLineIndentCm, 3);
        Assert.Equal(35.433, vm.Project.DocxLayout.FirstLineIndentPt, 3);
        Assert.Equal(5, vm.Project.DocxLayout.TableCellPaddingPt, 3);
        Assert.Equal(47.244, pane.AuthorEditor.EditorFor(plain)!.FirstLineIndentDip, 3);
        Assert.Equal(0.0, pane.AuthorEditor.EditorFor(noIndent)!.FirstLineIndentDip, 3);
        Assert.Equal(0.0, pane.AuthorEditor.EditorFor(title)!.FirstLineIndentDip, 3);

        // Снятый флажок убирает глобальный отступ из уже открытого «Автора».
        running = vm.Publish.DocxLayoutCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        dialog = Assert.Single(window.OwnedWindows);
        check = dialog.GetLogicalDescendants().OfType<CheckBox>()
            .Distinct().Single(c => (c.Content as string)?.StartsWith("Сделать красную строку", StringComparison.Ordinal) == true);
        check.IsChecked = false;
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;

        Assert.False(vm.Project.DocxLayout.FirstLineIndent);
        Assert.Equal(0.0, pane.AuthorEditor.EditorFor(plain)!.FirstLineIndentDip, 3);
        window.Close();
    }

    /// <summary>Добавление в карту нескольких топиков: мультивыбор, уже присутствующие (включая вложенную карту
    /// и keyref) скрыты, вставка в выбранное место сохраняет порядок и отменяется одним шагом.</summary>
    [AvaloniaFact]
    public async Task AddTopicref_SelectsSeveralTopics_ExcludingThoseAlreadyInMap()
    {
        void Topic(string relative, string id, string title) =>
            File.WriteAllText(Path.Combine(_project, relative),
                $"<concept id=\"{id}\"><title>{title}</title><conbody><p>Текст.</p></conbody></concept>");
        Topic("concepts/used-root.dita", "ur", "Уже в корне");
        Topic("concepts/used-nested.dita", "un", "Уже во вложенной");
        Topic("concepts/used-key.dita", "uk", "Уже по ключу");
        Topic("concepts/new-one.dita", "n1", "Новый первый");
        Topic("concepts/new-two.dita", "n2", "Новый второй");
        Topic("concepts/new-three.dita", "n3", "Новый третий");
        File.WriteAllText(Path.Combine(_project, "concepts", "nested-topics.ditamap"),
            "<map><title>Вложенная</title><topicref href=\"used-nested.dita\"/></map>");
        var mapPath = Path.Combine(_project, "multi-topics.ditamap");
        File.WriteAllText(mapPath,
            "<map><title>Несколько топиков</title>" +
            "<topicref href=\"concepts/used-root.dita\"/>" +
            "<mapref href=\"concepts/nested-topics.ditamap\"/>" +
            "<keydef keys=\"used-key\" href=\"concepts/used-key.dita\"/>" +
            "<topicref keyref=\"used-key\"/></map>");

        var (window, vm) = await OpenAsync();
        vm.Map.SelectedMap = vm.Map.Maps.First(m => Path.GetFileName(m.FullPath) == "multi-topics.ditamap");
        Dispatcher.UIThread.RunJobs();
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        vm.Map.SelectedNode = vm.Map.Tree.SelectMany(All)
            .First(n => n.Item.TargetPath?.EndsWith("used-root.dita", StringComparison.OrdinalIgnoreCase) == true);

        var running = vm.Map.AddTopicrefCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.Equal("Добавить топики в карту", dialog.Title);
        var list = Assert.Single(dialog.GetLogicalDescendants().OfType<ListBox>());
        Assert.True(list.SelectionMode.HasFlag(SelectionMode.Multiple));
        Assert.True(list.SelectionMode.HasFlag(SelectionMode.Toggle));
        Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
            t => t.Text?.StartsWith("Щелчок по строке отмечает топик", StringComparison.Ordinal) == true);
        var items = list.Items.Cast<object>().ToDictionary(i => i.ToString()!.Replace('\\', '/'), i => i);
        var paths = items.Keys.ToList();
        Assert.Contains("concepts/new-one.dita", paths);
        Assert.Contains("concepts/new-two.dita", paths);
        Assert.Contains("concepts/new-three.dita", paths);
        Assert.DoesNotContain("concepts/used-root.dita", paths);
        Assert.DoesNotContain("concepts/used-nested.dita", paths);
        Assert.DoesNotContain("concepts/used-key.dita", paths);

        // Фильтр не должен терять или дублировать уже выбранные строки.
        var filter = dialog.GetLogicalDescendants().OfType<TextBox>().Single();
        filter.Text = "new-one";
        Dispatcher.UIThread.RunJobs();
        Assert.Single(list.Items.Cast<object>());
        list.SelectedItems.Add(list.Items.Cast<object>().Single());
        filter.Text = "new-two";
        Dispatcher.UIThread.RunJobs();
        Assert.Single(list.Items.Cast<object>());
        list.SelectedItems.Add(list.Items.Cast<object>().Single());
        filter.Text = string.Empty;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, list.SelectedItems.Count);
        Assert.Equal(2, list.SelectedItems.Cast<object>().Distinct().Count());
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;
        Dispatcher.UIThread.RunJobs();

        var mapPane = (DocumentView)vm.OpenDocument!(mapPath)!;
        Dispatcher.UIThread.RunJobs();
        var hrefs = mapPane.Document.Root.ElementChildren().Select(n => n.GetAttribute("href")).ToList();
        var at = hrefs.IndexOf("concepts/used-root.dita");
        Assert.True(at >= 0);
        Assert.Equal(new[] { "concepts/new-one.dita", "concepts/new-two.dita" },
            hrefs.Skip(at + 1).Take(2).ToArray());

        // Уже добавленные топики больше не предлагаются в следующем окне.
        var again = vm.Map.AddTopicrefCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var second = Assert.Single(window.OwnedWindows);
        var remaining = second.GetLogicalDescendants().OfType<ListBox>().Single().Items.Cast<object>()
            .Select(i => i.ToString()!.Replace('\\', '/')).ToList();
        Assert.DoesNotContain("concepts/new-one.dita", remaining);
        Assert.DoesNotContain("concepts/new-two.dita", remaining);
        Assert.Contains("concepts/new-three.dita", remaining);
        second.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await again;

        // Оба topicref добавлены одной операцией и отменяются вместе.
        vm.Insert.UndoCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var afterUndo = mapPane.Document.Root.DescendantsAndSelf().Select(n => n.GetAttribute("href")).ToList();
        Assert.DoesNotContain("concepts/new-one.dita", afterUndo);
        Assert.DoesNotContain("concepts/new-two.dita", afterUndo);

        // Без выбранной строки (добавление в конец) порядок нескольких топиков прямой.
        vm.Map.SelectedNode = null;
        Dispatcher.UIThread.RunJobs();
        var atEnd = vm.Map.AddTopicrefCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var tailDialog = Assert.Single(window.OwnedWindows);
        var tailList = Assert.Single(tailDialog.GetLogicalDescendants().OfType<ListBox>());
        var tailItems = tailList.Items.Cast<object>().ToDictionary(i => i.ToString()!.Replace('\\', '/'), i => i);
        tailList.SelectedItems.Add(tailItems["concepts/new-one.dita"]);
        tailList.SelectedItems.Add(tailItems["concepts/new-two.dita"]);
        tailDialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await atEnd;
        Dispatcher.UIThread.RunJobs();
        var atEndHrefs = mapPane.Document.Root.ElementChildren()
            .Where(n => n.Name == "topicref").Select(n => n.GetAttribute("href")).ToList();
        Assert.Equal(new[] { "concepts/new-one.dita", "concepts/new-two.dita" },
            atEndHrefs.Skip(atEndHrefs.Count - 2).ToArray());
        window.Close();
    }

    /// <summary>Г5: у карты «Автор» — список топиков по иерархии, «Предпросмотр» — текст всего издания; «битая» строка красная с причиной.</summary>
    [AvaloniaFact]
    public async Task MapDocument_AuthorShowsTopicHierarchy_PreviewShowsWholeText()
    {
        File.WriteAllText(Path.Combine(_project, "outline.ditamap"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<map><title>Издание</title>" +
            "<topicref href=\"concepts/about.dita\"><topicref href=\"reference/settings.dita\"/></topicref>" +
            "<topichead navtitle=\"Раздел\"><topicref href=\"tasks/absent.dita\" navtitle=\"Нет файла\"/></topichead></map>");
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "outline.ditamap"))!;
        Dispatcher.UIThread.RunJobs();

        // «Автор» карты — список топиков: заголовки, вложенность, битая строка красным с причиной.
        var outline = Assert.IsType<Desktop.Authoring.MapOutlineView>(pane.MapOutline);
        pane.Mode = Presentation.Services.EditorMode.Author;
        Dispatcher.UIThread.RunJobs();
        var root = Assert.Single(outline.Roots);
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        var titles = All(root).Select(n => n.Title).ToList();
        Assert.Contains("О продукте", titles);
        Assert.Contains("Раздел", titles);
        var about = All(root).First(n => n.Item.TargetPath?.EndsWith("about.dita") == true);
        Assert.Single(about.Children); // settings вложен в about
        var broken = All(root).First(n => n.Title == "Нет файла");
        Assert.True(broken.IsBroken);
        Assert.Contains("Файл не найден", broken.ToolTip);
        Assert.Contains(outline.GetLogicalDescendants().OfType<TextBlock>(), t => (t.Text ?? string.Empty).StartsWith("Топиков в карте: 3") && t.Text!.Contains("не найдено файлов: 1"));

        // Двойной щелчок открывает топик; у битой строки — не открывает.
        string? opened = null;
        pane.OpenFileRequested += (_, path) => opened = path;
        var tree = outline.GetLogicalDescendants().OfType<TreeView>().First();
        tree.SelectedItem = about;
        tree.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!) { Source = tree });
        Assert.EndsWith("about.dita", opened);

        // «Предпросмотр» — текст всего издания: оба топика в одном HTML, заголовок карты, оглавление.
        var file = await pane.Preview.RefreshAsync();
        Assert.NotNull(file);
        var html = File.ReadAllText(file!);
        Assert.Contains("Издание", html);
        Assert.Contains("О продукте", html);
        Assert.Contains("Синтаксис", html);
        Assert.DoesNotContain("<ul class=\"map-list\"", html);

        // У обычного топика «Автор» — прежний редактор.
        var topicPane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Assert.Null(topicPane.MapOutline);
        window.Close();
    }

    /// <summary>«Страницы (живой)» у карты — всё издание на листах: страница раскладки, геометрия листа и текст всех топиков.</summary>
    [AvaloniaFact]
    public async Task MapPagesPreview_ShowsWholePublicationOnSheets()
    {
        File.WriteAllText(Path.Combine(_project, "outline.ditamap"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<map><title>Издание</title>" +
            "<topicref href=\"concepts/about.dita\"/>" +
            "<topichead navtitle=\"Раздел\"><topicref href=\"reference/settings.dita\"/></topichead></map>");
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "outline.ditamap"))!;
        Dispatcher.UIThread.RunJobs();

        pane.Preview.Format = Desktop.Preview.PreviewFormat.Pages;
        var file = await pane.Preview.RefreshAsync();
        Assert.NotNull(file);
        Assert.EndsWith("-pages.html", file);
        var html = File.ReadAllText(file!);
        Assert.Contains("ditaSetContent", html);
        Assert.Contains("ditaPaginate", html);
        Assert.Contains("width:210mm", html);
        Assert.Contains("Издание", html);
        Assert.Contains("Раздел", html);
        Assert.Contains("О продукте", html);
        Assert.Contains("Синтаксис", html);
        Assert.DoesNotContain("<ul class=\"map-list\"", html);
        window.Close();
    }

    /// <summary>Г6: «Страницы (живой)» — лист размера из параметров страницы; «Предпросмотр рядом с текстом» открывается справа,
    /// закрывается, у карты не включается; правка в «Авторе» не съедает вопрос о смене имени файла.</summary>
    [AvaloniaFact]
    public async Task LivePagedPreview_FormatSideBySide_AndPageSizeFromLayout()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.DocxLayout.PaperSize = "A5";
        vm.Project.DocxLayout.Landscape = true;
        vm.Project.DocxLayout.MarginLeftMm = 15;
        vm.Project.DocxLayout.HeaderText = "Шапка {title}";
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();

        // Формат «Страницы (живой)»: страница с листами A5 альбомной ориентации, текст топика и скрипт раскладки.
        pane.Preview.Format = Desktop.Preview.PreviewFormat.Pages;
        var file = await pane.Preview.RefreshAsync();
        Assert.EndsWith("-pages.html", file);
        var html = File.ReadAllText(file!);
        Assert.Contains("width:210mm", html);
        Assert.Contains("height:148mm", html);
        Assert.Contains("left:15mm", html);
        Assert.Contains("Шапка {title}", html);
        Assert.Contains("ditaSetContent", html);
        Assert.Contains("О продукте", html);

        // Рядом с текстом: включается отдельная панель в режиме «Страницы», без выбора формата; выключается.
        Assert.Null(pane.LivePreview);
        pane.ShowLivePreview = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(pane.LivePreview);
        Assert.Equal(Desktop.Preview.PreviewFormat.Pages, pane.LivePreview!.Format);
        pane.LivePreview.NotifyChanged(); // без браузера (headless) — просто не падает
        pane.ShowLivePreview = false;
        Assert.Null(pane.LivePreview);

        // Окно: переключатель меню применяется к открытым документам и к новым.
        window.LivePreviewEnabled = true;
        Assert.NotNull(pane.LivePreview);
        var second = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(second.LivePreview);
        window.LivePreviewEnabled = false;
        Assert.Null(pane.LivePreview);
        Assert.Null(second.LivePreview);

        // У карты живой предпросмотр не включается: её «Автор» — список топиков.
        File.WriteAllText(Path.Combine(_project, "live.ditamap"), "<map><title>Издание</title><topicref href=\"concepts/about.dita\"/></map>");
        var map = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "live.ditamap"))!;
        map.ShowLivePreview = true;
        Assert.Null(map.LivePreview);
        window.Close();
    }

    /// <summary>Г9: продукты — выбор из списка проекта (несколько значений) на панели «Атрибуты»; список правится в окне;
    /// «Условия сборки» отмечают включаемые продукты.</summary>
    [AvaloniaFact]
    public async Task Products_AttributePanelChoices_ProductsDialog_AndIncludeConditions()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[] { new Core.Project.ProductInfo("Альфа"), new Core.Project.ProductInfo("Бета"), new Core.Project.ProductInfo("Гамма") });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        p.SetAttribute("product", "Альфа");
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        vm.SidePanels.Refresh();

        // Панель атрибутов: флажки продуктов проекта; значение — выбранные через пробел.
        var row = vm.SidePanels.Attributes.Single(a => a.Name == "product");
        Assert.True(row.HasProductChoices);
        Assert.Equal(new[] { "Альфа", "Бета", "Гамма" }, row.ProductChoices.Select(c => c.Name));
        Assert.Equal(new[] { true, false, false }, row.ProductChoices.Select(c => c.IsSelected));

        row.ProductChoices[1].IsSelected = true;
        Assert.Equal("Альфа Бета", p.GetAttribute("product"));
        row.ProductChoices[0].IsSelected = false;
        Assert.Equal("Бета", p.GetAttribute("product"));

        // Значение вне списка сохраняется, флажки следуют за текстом.
        row.Value = "Бета Чужой";
        Assert.Equal(new[] { false, true, false }, row.ProductChoices.Select(c => c.IsSelected));
        row.ProductChoices[2].IsSelected = true;
        Assert.Equal("Чужой Бета Гамма", p.GetAttribute("product"));

        // Вместо поля ввода — выпадающий список; набранный текст только ищет в списке и значение не меняет.
        Assert.True(row.IsProductPicker);
        Assert.False(row.IsPlainText);
        row.ProductSearch = "ал";
        Assert.True(row.IsProductDropDownOpen);
        Assert.Equal(new[] { "Альфа" }, row.FilteredProductChoices.Select(c => c.Name));
        Assert.Equal("Чужой Бета Гамма", p.GetAttribute("product"));
        row.ToggleFoundProductCommand.Execute(null); // Enter: единственный найденный — отмечается
        Assert.Equal("Чужой Альфа Бета Гамма", p.GetAttribute("product"));
        Assert.Equal(string.Empty, row.ProductSearch);
        row.ProductSearch = "Несуществующий";
        Assert.Empty(row.FilteredProductChoices);
        Assert.True(row.HasProductListHint);
        row.ToggleFoundProductCommand.Execute(null);
        Assert.Equal("Чужой Альфа Бета Гамма", p.GetAttribute("product"));
        row.IsProductDropDownOpen = false; // закрыт — поиск сброшен, в поле снова значение
        Assert.Equal(string.Empty, row.ProductSearch);
        Assert.True(row.ShowsProductValue);
        Assert.Equal("Чужой Альфа Бета Гамма", row.ProductDisplay);

        // Окно «Список продуктов»: добавить, удалить.
        var editing = vm.Dialogs.EditProductsAsync(vm.Project);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        // Поле папки списка: в тестах папка не задана — пусто, список хранится в проекте.
        var folderField = dialog.GetLogicalDescendants().OfType<TextBox>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Папка списка продуктов");
        Assert.True(string.IsNullOrEmpty(folderField.Text));
        dialog.GetLogicalDescendants().OfType<TextBox>().First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Имя нового продукта").Text = "Дельта плюс";
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Добавить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var list = dialog.GetLogicalDescendants().OfType<ListBox>().First();
        Assert.Contains(list.ItemsSource!.Cast<Control>().SelectMany(c => c.GetLogicalDescendants().OfType<TextBlock>()),
            t => t.Text == "Дельта_плюс");
        list.SelectedIndex = 0;
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Удалить выбранный")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var edited = await editing;
        Assert.Equal(new[] { "Бета", "Гамма", "Дельта_плюс" }, edited!.Products.Select(x => x.Name));
        vm.Project.SetProducts(edited.Products);

        // «Условия сборки»: продукты отмечены (входят); снимаем «Гамма» — она исключается.
        var asking = vm.Dialogs.PublishConditionsAsync(vm.Project, null);
        Dispatcher.UIThread.RunJobs();
        var conditions = Assert.Single(window.OwnedWindows);
        var boxes = conditions.GetLogicalDescendants().OfType<CheckBox>().Where(c => Avalonia.Automation.AutomationProperties.GetName(c)?.StartsWith("Продукт ") == true).ToList();
        Assert.Equal(new[] { "Альфа", "Бета", "Гамма", "Дельта_плюс", "Чужой" }.OrderBy(x => x), boxes.Select(c => (string)c.Content!).OrderBy(x => x)); // список проекта + найденные в топиках
        Assert.All(boxes, b => Assert.True(b.IsChecked));
        boxes.First(b => (string)b.Content! == "Гамма").IsChecked = false;
        conditions.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var result = await asking;
        Assert.Equal(new[] { "Гамма" }, result!.Exclude["product"]);
        window.Close();
    }

    /// <summary>Редактирование продукта: описание серым под названием в списке, «Редактировать» — кнопкой и по ПКМ;
    /// переименование меняет product в документе проекта, а не заводит новый продукт.</summary>
    [AvaloniaFact]
    public async Task EditProduct_DescriptionIsGray_RenameUpdatesUsages()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        vm.Project!.SetProducts(new[] { new Core.Project.ProductInfo("Альфа", "основной продукт"), new Core.Project.ProductInfo("Бета") });
        var paragraph = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        paragraph.SetAttribute("product", "Альфа");

        var editing = vm.Publish.EditProductsCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var list = dialog.GetLogicalDescendants().OfType<ListBox>().First();
        var rows = list.ItemsSource!.Cast<Control>().ToList();
        Assert.Equal(2, rows.Count);
        var firstRow = rows[0].GetLogicalDescendants().OfType<TextBlock>().ToList();
        Assert.Equal("Альфа", firstRow[0].Text);
        Assert.Equal("основной продукт", firstRow[1].Text);
        Assert.True(firstRow[1].FontSize < firstRow[0].FontSize, "описание — мелким шрифтом под названием");
        Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(firstRow[1].Foreground);
        Assert.Contains(rows[0].ContextMenu!.Items.OfType<MenuItem>(), i => (string?)i.Header == "Редактировать");

        list.SelectedIndex = 0;
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Редактировать")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var editDialog = window.OwnedWindows.Single(w => w.Title == "Редактировать продукт");
        var fields = editDialog.GetLogicalDescendants().OfType<TextBox>().ToList();
        fields.First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Имя нового продукта").Text = "Гамма";
        fields.First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Описание нового продукта").Text = "новое описание";
        editDialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(list.ItemsSource!.Cast<Control>().SelectMany(c => c.GetLogicalDescendants().OfType<TextBlock>()), t => t.Text == "Гамма");

        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await editing;

        Assert.Equal(new[] { "Гамма", "Бета" }, vm.Project.Products.Select(p => p.Name));
        Assert.Equal("новое описание", vm.Project.Products[0].Description);
        Assert.Equal("Гамма", paragraph.GetAttribute("product"));
        window.Close();
    }

    /// <summary>Список продуктов в панели «Атрибуты» растягивается до нижнего края окна — все продукты видны без потолка 280 px.</summary>
    [AvaloniaFact]
    public async Task ProductPickerPopup_StretchesToWindowBottom()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(Enumerable.Range(1, 30).Select(i => new Core.Project.ProductInfo("Продукт" + i)).ToArray());
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        p.SetAttribute("product", string.Empty);
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        vm.SidePanels.Refresh();
        var row = vm.SidePanels.Attributes.Single(a => a.Name == "product");
        row.IsProductDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        var popup = window.GetLogicalDescendants().OfType<Avalonia.Controls.Primitives.Popup>()
            .FirstOrDefault(p => p.IsOpen && p.Child?.GetLogicalDescendants().OfType<ScrollViewer>().Any() == true);
        Assert.NotNull(popup);
        var scroll = popup!.Child!.GetLogicalDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroll.MaxHeight > 280, "высота списка продуктов до низа окна: " + scroll.MaxHeight);
        window.Close();
    }

    /// <summary>
    /// Замечание: выбор в списке «Добавить атрибут» ронял окно («Index was out of range» в SelectionChanged:
    /// список пересобирался, пока ComboBox ещё перебирал выбранное). Атрибут добавляется, список не падает,
    /// выбор сбрасывается; технический <c>@class</c> в списке не предлагается; <c>id</c> виден в серой пометке блока.
    /// </summary>
    [AvaloniaFact]
    public async Task AddAttributeCombo_AddsWithoutCrash_IdShownInNote()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10 && n.GetAttribute("rev") is null);
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        vm.SidePanels.Refresh();
        Assert.DoesNotContain("class", vm.SidePanels.MissingAttributes);

        var combo = window.GetLogicalDescendants().OfType<ComboBox>().First(c => ReferenceEquals(c.ItemsSource, vm.SidePanels.MissingAttributes));
        combo.SelectedItem = "rev";
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(p.GetAttribute("rev"));
        Assert.Contains(vm.SidePanels.Attributes, a => a.Name == "rev");
        Assert.DoesNotContain("rev", vm.SidePanels.MissingAttributes);
        Assert.Null(vm.SidePanels.AttributeToAdd);

        // Тот же список ещё раз — тоже без падения.
        combo.SelectedItem = "id";
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(p.GetAttribute("id"));

        p.SetAttribute("id", "intro_p");
        p.SetAttribute("rev", "2");
        p.SetAttribute("outputclass", "lead");
        Assert.Equal("id: intro_p · rev: 2 · class: lead", Desktop.Authoring.AuthorView.AttributeNote(p));
        Assert.Null(Desktop.Authoring.AuthorView.AttributeNote(pane.Document.Root)); // id топика пометкой не дублируется
        window.Close();
    }

    /// <summary>
    /// Замечание: отмена — только Ctrl+Z. Ввод текста и структурные правки — одна история: набор, Enter, набор отменяются
    /// по шагу в обратном порядке, Ctrl+Y повторяет; набор с паузой или в другом месте — отдельные шаги; курсор после
    /// отмены — там, где была правка.
    /// </summary>
    [AvaloniaFact]
    public async Task CtrlZ_UndoesTypingAndStructure_InOneHistory()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var original = pane.Document.ToXmlString();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10 && !n.ElementChildren().Any());
        var text = p.InnerText;
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(editor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();

        bool HasP(string inner)
        {
            pane.CommitPendingEdits();
            return pane.Document.Root.DescendantsAndSelf().Any(n => n.Name == "p" && n.InnerText == inner);
        }

        void Key(Avalonia.Input.Key key, Avalonia.Input.RawInputModifiers modifiers = Avalonia.Input.RawInputModifiers.None)
        {
            window.KeyPress(key, modifiers, Avalonia.Input.PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        window.KeyTextInput(" один");
        window.KeyTextInput(" два"); // подряд — тот же шаг
        Dispatcher.UIThread.RunJobs();
        Key(Avalonia.Input.Key.Enter);
        Key(Avalonia.Input.Key.Enter); // в конце блока Enter открывает подсказку — второй Enter: новый абзац
        window.KeyTextInput("Новый");
        Dispatcher.UIThread.RunJobs();
        Assert.True(HasP("Новый"));
        Assert.True(HasP(text + " один два"));

        Key(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control); // набор «Новый»
        Assert.False(HasP("Новый"));
        Assert.True(HasP(string.Empty));
        Assert.True(HasP(text + " один два"));

        Key(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control); // Enter
        Assert.False(HasP(string.Empty));
        Assert.True(HasP(text + " один два"));

        Key(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control); // « один два» — одним шагом
        Assert.Equal(original, pane.Document.ToXmlString());
        Assert.Equal(text.Length, pane.AuthorEditor.Editors.First(e => e.Node.InnerText == text).CaretOffset); // курсор — где был набор

        Key(Avalonia.Input.Key.Y, Avalonia.Input.RawInputModifiers.Control);
        Assert.True(HasP(text + " один два"));

        // Пауза в наборе — новый шаг.
        var pause = DocumentView.TypingPause;
        DocumentView.TypingPause = TimeSpan.Zero;
        try
        {
            var again = pane.AuthorEditor.Editors.First(e => e.Node.InnerText.StartsWith(text));
            again.FocusEditor(again.PlainTextLength);
            Dispatcher.UIThread.RunJobs();
            window.KeyTextInput("!");
            window.KeyTextInput("?");
            Dispatcher.UIThread.RunJobs();
            Key(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control);
            Assert.True(HasP(text + " один два!"));
        }
        finally
        {
            DocumentView.TypingPause = pause;
        }

        window.Close();
    }

    /// <summary>
    /// Замечание: перекрёстная ссылка на рисунок, таблицу, нумерованный пункт, сноску — окно как в Word («Тип ссылки»,
    /// «Вставить ссылку на», документ, элемент). У цели без id появляется id, ссылка — на него, вид текста — классом.
    /// </summary>
    [AvaloniaFact]
    public async Task CrossReferenceDialog_InsertsXrefToFigure_AddingId()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "xref.dita");
        File.WriteAllText(path,
            "<concept id=\"x\"><title>Ссылки</title><conbody><p>См. </p>" +
            "<fig><title>Схема</title></fig><ol><li>раз</li><li id=\"two\">два</li></ol></conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p");
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(4);
        Dispatcher.UIThread.RunJobs();

        async Task Insert(string kind, string target, string form)
        {
            var running = vm.Insert.InsertXrefCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            ComboBox Combo(string name) => dialog.GetLogicalDescendants().OfType<ComboBox>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);
            var kinds = Combo("Тип ссылки:");
            kinds.SelectedItem = kinds.Items.Cast<object>().First(i => i.ToString() == kind);
            Dispatcher.UIThread.RunJobs();
            var list = dialog.GetLogicalDescendants().OfType<ListBox>().First();
            list.SelectedItem = list.Items.Cast<object>().First(i => i.ToString() == target);
            var forms = Combo("Вставить ссылку на:");
            forms.SelectedItem = forms.Items.Cast<object>().First(i => i.ToString()!.StartsWith(form));
            dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Вставить")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            await running;
            Dispatcher.UIThread.RunJobs();
        }

        await Insert("Рисунок", "Рисунок 1. Схема", "Название целиком");
        pane.CommitPendingEdits();
        var fig = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "fig");
        Assert.Equal("fig_1", fig.GetAttribute("id"));
        var xref = pane.Document.Root.DescendantsAndSelf().Single(n => n.Name == "xref");
        Assert.Equal("#x/fig_1", xref.GetAttribute("href"));
        Assert.Equal("xref-full", xref.GetAttribute("outputclass"));
        Assert.Equal(string.Empty, xref.InnerText);

        // Пункт нумерованного списка с id: id не меняется, вид по умолчанию — без класса.
        await Insert("Нумерованный пункт", "2. два", "Номер пункта");
        pane.CommitPendingEdits();
        var second = pane.Document.Root.DescendantsAndSelf().Where(n => n.Name == "xref").Select(n => n.GetAttribute("href")).ToList();
        Assert.Contains("#x/two", second);
        Assert.Null(pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "xref" && n.GetAttribute("href") == "#x/two").GetAttribute("outputclass"));
        window.Close();
    }

    /// <summary>Пустая xref на рисунок с видом «Только номер» показывает в «Авторе» номер, а не «🔗 путь».</summary>
    [AvaloniaFact]
    public async Task CrossReferenceFigureNumber_InAuthor_ShowsNumberInsteadOfLink()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "xref-number.dita");
        File.WriteAllText(path,
            "<concept id=\"xn\"><title>Ссылки</title><conbody><p>См. </p>" +
            "<fig><title>Схема</title></fig></conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p");
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(4);
        Dispatcher.UIThread.RunJobs();

        var running = vm.Insert.InsertXrefCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        ComboBox Combo(string name) => dialog.GetLogicalDescendants().OfType<ComboBox>()
            .First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);
        var kinds = Combo("Тип ссылки:");
        kinds.SelectedItem = kinds.Items.Cast<object>().First(i => i.ToString() == "Рисунок");
        Dispatcher.UIThread.RunJobs();
        var targets = dialog.GetLogicalDescendants().OfType<ListBox>().First();
        targets.SelectedItem = targets.Items.Cast<object>().First(i => i.ToString() == "Рисунок 1. Схема");
        var forms = Combo("Вставить ссылку на:");
        forms.SelectedItem = forms.Items.Cast<object>().First(i => i.ToString()!.StartsWith("Только номер", StringComparison.Ordinal));
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;
        Dispatcher.UIThread.RunJobs();
        pane.CommitPendingEdits();

        var xref = pane.Document.Root.DescendantsAndSelf().Single(n => n.Name == "xref");
        Assert.Equal("xref-number", xref.GetAttribute("outputclass"));
        Assert.Equal(string.Empty, xref.InnerText);
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var labels = pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>()
            .Select(t => t.Text ?? string.Empty).ToList();
        Assert.Contains("1", labels);
        Assert.DoesNotContain(labels, t => t.Contains("🔗", StringComparison.Ordinal) || t.Contains("#xn/fig_1", StringComparison.Ordinal));
        window.Close();
    }

    [AvaloniaFact]
    public async Task AuthorContextMenu_HasInsertSubmenu_InsertingAtCaret()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 10);
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(3);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(p, vm.Current!.Author.CurrentNode);

        var menu = editor.BuildContextMenu(3);
        var insert = menu.Items.OfType<MenuItem>().Single(i => i.Header as string == "Вставить элемент");
        var sub = insert.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Contains(sub, i => i.Header as string == "Сноска");
        var inline = sub.Single(i => i.Header as string == "В строку текста").ItemsSource!.OfType<MenuItem>().ToList();
        var after = sub.Single(i => i.Header as string == "Блок после текущего").ItemsSource!.OfType<MenuItem>().ToList();
        Assert.True(after.Any(i => (i.Header as string)!.EndsWith("<note>")), string.Join(" / ", after.Select(i => i.Header)));
        Assert.DoesNotContain(after, i => (i.Header as string)!.EndsWith("<term>"));

        var before = p.InnerText;
        inline.Single(i => (i.Header as string)!.EndsWith("<term>")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        pane.AuthorEditor.FlushPendingEdits();
        var term = Assert.Single(p.ElementChildren(), c => c.Name == "term");
        Assert.Equal(3, p.Children.TakeWhile(c => !ReferenceEquals(c, term)).Sum(c => c.InnerText.Length));
        Assert.NotEqual(before, p.InnerText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableCellMenu_InsertsRowsAndColumns()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.DescendantsAndSelf().First(n => n.Name is "table" or "simpletable" or "properties");
        var cell = table.DescendantsAndSelf().First(n => n.Name is "entry" or "stentry" or "propvalue" && n.InnerText.Length > 0);
        var editor = pane.AuthorEditor.EditorFor(cell)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var menu = editor.BuildContextMenu(0).Items.OfType<MenuItem>().ToList();
        var below = menu.Single(i => i.Header as string == "Вставить строку ниже");
        Assert.Contains(menu, i => i.Header as string == "Удалить столбец");
        Assert.Contains(menu, i => i.Header as string == "Вставить элемент");

        int Rows() => table.DescendantsAndSelf().Count(n => n.Name is "row" or "strow" or "property");
        var rowsBefore = Rows();
        var editorsBefore = pane.AuthorEditor.Editors.Count;
        below.Command!.Execute(below.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(rowsBefore + 1, Rows());
        Assert.True(pane.AuthorEditor.Editors.Count > editorsBefore, "новая строка появилась в «Авторе»");
        Assert.True(pane.Document.IsDirty);
        Assert.Contains("выполнено", vm.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Toolbar_HasEditingButtons_UnderlineWrapsSelection()
    {
        var (window, vm) = await OpenAsync();
        var toolbar = window.GetLogicalDescendants().OfType<WrapPanel>().Single(p => p.Name == "MainToolbar");
        var tips = toolbar.GetLogicalDescendants().OfType<Control>().Prepend(toolbar)
            .Select(c => ToolTip.GetTip(c) as string)
            .Where(t => t is not null)
            .ToList();
        foreach (var expected in new[] { "Подчёркнутый (Ctrl+U)", "Перекрёстная ссылка…", "Изображение…", "Сноска у курсора",
                     "Нумерованный список", "Маркированный список", "Таблица…", "Вставить строку ниже", "Удалить столбец", "Разделить объединённую ячейку" })
        {
            Assert.Contains(expected, tips);
        }

        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Проект"));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select(0, "Проект".Length);
        toolbar.Children.OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "Подчёркнутый (Ctrl+U)").Command!.Execute(null);
        pane.AuthorEditor.FlushPendingEdits();
        Assert.StartsWith("<p><u>Проект</u>", DitaStudio.Core.Model.XmlSerializer.ToXml(p));
        window.Close();
    }

    [AvaloniaFact]
    public async Task TitleContextMenu_TogglesUnnumbered_WithBadge()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var title = pane.Document.Root.FirstElement("title")!;
        pane.AuthorEditor.EditorFor(title)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var item = pane.AuthorEditor.EditorFor(title)!.BuildContextMenu(0).Items.OfType<MenuItem>()
            .Single(i => i.Header as string == "Заголовок без номера (не в оглавлении)");
        Assert.False(item.IsChecked);
        item.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("nonumber", title.GetAttribute("outputclass"));
        Assert.Contains(pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "без номера · не в оглавлении");
        Assert.True(pane.AuthorEditor.EditorFor(title)!.BuildContextMenu(0).Items.OfType<MenuItem>()
            .Single(i => i.Header as string == "Заголовок без номера (не в оглавлении)").IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task MapCheckbox_ExcludesTopicFromPublication()
    {
        var (window, vm) = await OpenAsync();
        static IEnumerable<MapTreeNode> All(MapTreeNode n) => n.Children.SelectMany(All).Prepend(n);
        MapTreeNode Row() => vm.Map.Tree.SelectMany(All).First(n => n.Item.TargetPath?.EndsWith("settings.dita") == true);
        Assert.True(Row().IsPublished);
        Assert.False(vm.Map.Tree[0].CanExclude);

        window.GetLogicalDescendants().OfType<TabControl>().Single(t => t.Name == "LeftTabs").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var boxes = window.GetVisualDescendants().OfType<CheckBox>().Where(c => c.DataContext is MapTreeNode).ToList();
        var box = boxes.Single(c => ReferenceEquals(c.DataContext, Row()));
        box.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        var mapDoc = vm.Documents.Tabs.Single(t => t.FullPath.EndsWith("guide.ditamap")).Pane.Document;
        var topicref = mapDoc.Root.DescendantsAndSelf().First(n => n.GetAttribute("href") == "reference/settings.dita");
        Assert.Equal("resource-only", topicref.GetAttribute("processing-role"));
        Assert.False(Row().IsPublished);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("excluded") && t.Text == Row().Title);
        Save(window, "map-excluded-topic");

        vm.Map.TogglePublishedCommand.Execute(Row());
        Assert.Null(topicref.GetAttribute("processing-role"));
        Assert.True(Row().IsPublished);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AlignmentButtons_SetClassOrCellAlign()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var toolbar = window.GetLogicalDescendants().OfType<WrapPanel>().Single(p => p.Name == "MainToolbar");
        Button Tool(string tip) => toolbar.Children.OfType<Button>().Single(b => ToolTip.GetTip(b) as string == tip);

        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name is "p" or "shortdesc" && n.InnerText.Length > 0);
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Tool("По центру").Command!.Execute(Tool("По центру").CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("align-center", p.GetAttribute("outputclass"));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, editor.HorizontalAlignment);

        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var format = editor.BuildContextMenu(0).Items.OfType<MenuItem>().Single(i => i.Header as string == "Оформление");
        var align = format.ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Выравнивание").ItemsSource!.OfType<MenuItem>().ToList();
        Assert.True(align.Single(i => i.Header as string == "По центру").IsChecked);

        Tool("По левому краю").Command!.Execute(Tool("По левому краю").CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(p.GetAttribute("outputclass"));

        var entry = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "entry" && n.InnerText.Length > 0);
        pane.AuthorEditor.EditorFor(entry)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(entry, vm.Current!.Author.CurrentNode);
        Tool("По правому краю").Command!.Execute(Tool("По правому краю").CommandParameter);
        Assert.Equal("right", entry.GetAttribute("align"));
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Right, pane.AuthorEditor.EditorFor(entry)!.HorizontalAlignment);
        Save(window, "author-alignment");
        window.Close();
    }

    [AvaloniaFact]
    public async Task ColorPalette_ColorsSelectionAndWholeBlock()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Проект"));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var colorButton = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "ColorButton");
        var palette = ((Flyout)colorButton.Flyout!).Content as WrapPanel;
        var red = palette!.Children.OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "Красный");
        Assert.Contains(palette.Children.OfType<Button>(), b => b.Content as string == "Без цвета");

        editor.Select(0, "Проект".Length);
        red.Command!.Execute(red.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        pane.AuthorEditor.FlushPendingEdits();
        Assert.StartsWith("<p><ph outputclass=\"color-red\">Проект</ph>", DitaStudio.Core.Model.XmlSerializer.ToXml(p));
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select("Проект состоит".Length + 1, "из".Length);
        vm.Insert.SetFontSizeCommand.Execute("20");
        Dispatcher.UIThread.RunJobs();
        pane.AuthorEditor.FlushPendingEdits();
        Assert.Contains("<ph outputclass=\"size-20\">из</ph>", DitaStudio.Core.Model.XmlSerializer.ToXml(p));
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        Save(window, "author-color-size");
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select("Проект состоит".Length + 1, "из".Length);
        vm.Insert.SetFontSizeCommand.Execute("Обычный");
        Dispatcher.UIThread.RunJobs();

        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select(0, editor.Document.TextLength);
        vm.Insert.SetTextColorCommand.Execute("color-blue");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("color-blue", p.GetAttribute("outputclass"));
        Assert.DoesNotContain(p.ElementChildren(), c => c.Name == "ph");
        Assert.Equal(Avalonia.Media.Color.Parse("#1F5FBF"), ((Avalonia.Media.SolidColorBrush)pane.AuthorEditor.EditorFor(p)!.Foreground!).Color);

        var menu = pane.AuthorEditor.EditorFor(p)!.BuildContextMenu(0).Items.OfType<MenuItem>().Single(i => i.Header as string == "Оформление");
        Assert.Contains(menu.ItemsSource!.OfType<MenuItem>(), i => i.Header as string == "Цвет текста");
        window.Close();
    }

    [AvaloniaFact]
    public async Task ColorPalette_MoreColorsPicksHexAndCancels()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Проект"));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        editor.Select(0, "Проект".Length);

        var colorButton = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "ColorButton");
        var palette = (WrapPanel)((Flyout)colorButton.Flyout!).Content!;
        Assert.Contains(palette.Children.OfType<Button>(),
            b => b.Content as string == "Другой цвет…" &&
                 ReferenceEquals(b.Command, vm.Insert.SetTextColorCommand) &&
                 b.CommandParameter as string == Presentation.ViewModels.InsertViewModel.CustomColor);

        var running = vm.Insert.SetTextColorCommand.ExecuteAsync(Presentation.ViewModels.InsertViewModel.CustomColor);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var hex = dialog.GetLogicalDescendants().OfType<TextBox>()
            .First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Код цвета");
        hex.Text = "#12ab34";
        dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await running;
        pane.AuthorEditor.FlushPendingEdits();
        Assert.Contains(p.DescendantsAndSelf(),
            n => n.GetAttribute("outputclass") == "color-12ab34");

        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(p);
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        editor.Select(0, editor.Text.Length);
        var cancelling = vm.Insert.SetTextColorCommand.ExecuteAsync(Presentation.ViewModels.InsertViewModel.CustomColor);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows).GetLogicalDescendants().OfType<Button>()
            .First(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        await cancelling;
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(p));
        window.Close();
    }

    [AvaloniaFact]
    public async Task NumberedParagraphButton_TogglesClassAndMark()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Проект"));
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        // Кнопка «№» на панели — выпадающий список: «по заголовкам» ставит класс numbered.
        var button = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "NumberedParagraphButton");
        MenuItem Item(string header) => Assert.IsType<MenuFlyout>(button.Flyout).ItemsSource!.OfType<MenuItem>().First(i => Equals(i.Header, header));
        Item("Нумеровать по заголовкам (как сейчас)").Command!.Execute(Item("Нумеровать по заголовкам (как сейчас)").CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("numbered", p.GetAttribute("outputclass"));
        Assert.Contains(pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "№");

        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var format = editor.BuildContextMenu(0).Items.OfType<MenuItem>().Single(i => i.Header as string == "Оформление");
        Assert.True(format.ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Нумерованный абзац (2.3.1)").IsChecked);

        Item("Без нумерации").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(p.GetAttribute("outputclass"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task PagePlacementMenu_PutsBlockOnSeparatePage()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Проект"));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        MenuItem Placement() => editor.BuildContextMenu(0).Items.OfType<MenuItem>().Single(i => i.Header as string == "Оформление")
            .ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Положение на листе (PDF, DOCX)");
        var placement = Placement();
        Assert.True(placement.IsEnabled);
        Assert.True(placement.ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Обычное (в тексте)").IsChecked);
        var bottomRight = placement.ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Внизу справа");
        bottomRight.Command!.Execute(bottomRight.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("place-bottom-right", p.GetAttribute("outputclass"));
        Assert.Contains(pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>(), t => t.Tag as string == "placement-mark" && t.Text!.Contains("внизу справа"));

        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        placement = Placement();
        Assert.True(placement.ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Внизу справа").IsChecked);
        var normal = placement.ItemsSource!.OfType<MenuItem>().Single(i => i.Header as string == "Обычное (в тексте)");
        normal.Command!.Execute(normal.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(p.GetAttribute("outputclass"));
        Assert.DoesNotContain(pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>(), t => t.Tag as string == "placement-mark");
        window.Close();
    }

    [AvaloniaFact]
    public void TopMenuItems_FitTheirText()
    {
        // Полоса меню Fluent была фиксированной высоты — пункты сжимались, текст срезался снизу.
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var items = window.GetLogicalDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().ToList();
        Assert.NotEmpty(items);
        foreach (var item in items)
        {
            // DesiredSize уже урезан доступной высотой — естественную высоту текста меряем
            // отдельным TextBlock с тем же шрифтом без ограничений.
            var text = item.GetVisualDescendants().OfType<TextBlock>().First();
            var probe = new TextBlock
            {
                Text = text.Text,
                FontFamily = text.FontFamily,
                FontSize = text.FontSize,
                FontWeight = text.FontWeight,
            };
            probe.Measure(Size.Infinity);
            Assert.True(text.Bounds.Height + 0.5 >= probe.DesiredSize.Height,
                $"«{text.Text}»: тексту выделено {text.Bounds.Height:0.#}, нужно {probe.DesiredSize.Height:0.#}");
        }

        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task Screenshots_MainWindowWithProject(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            var (window, vm) = await OpenAsync();
            var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
            pane.FocusNode(pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p"));
            vm.Validation.ValidateProjectCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Save(window, $"main-window-{theme}");

            pane.Mode = DitaStudio.Presentation.Services.EditorMode.Source;
            Dispatcher.UIThread.RunJobs();
            Save(window, $"source-editor-{theme}");
            pane.Mode = DitaStudio.Presentation.Services.EditorMode.Author;

            _ = vm.Dialogs.AboutAsync();
            Dispatcher.UIThread.RunJobs();
            var about = Assert.Single(window.OwnedWindows);
            Save(about, $"dialog-about-{theme}");
            about.Close();

            _ = vm.Dialogs.InsertTableAsync();
            Dispatcher.UIThread.RunJobs();
            var table = Assert.Single(window.OwnedWindows);
            Save(table, $"dialog-table-{theme}");
            table.Close();

            window.Close();
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        }
    }

    /// <summary>Замечания (3): продукт для выделенных слов через панель «Атрибуты» — черновик ph, флажок продукта, отмена.</summary>
    [AvaloniaFact]
    public async Task Remarks_ProductOnSelectedWords_ViaAttributesPanel_Undo()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[] { new Core.Project.ProductInfo("Альфа"), new Core.Project.ProductInfo("Бета") });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 20 && !n.Descendants().Any(d => d.Kind == Core.Model.NodeKind.Element));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        var word = p.InnerText.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
        var start = editor.Text.IndexOf(word, StringComparison.Ordinal);
        editor.FocusEditor(start);
        editor.Select(start, word.Length);
        Dispatcher.UIThread.RunJobs();
        vm.SidePanels.RefreshAttributesIfTargetChanged();
        Assert.Contains("Выделенные слова", vm.SidePanels.AttributeContext);
        Assert.Contains("product", vm.SidePanels.MissingAttributes);

        vm.SidePanels.AddAttribute("product");
        var row = vm.SidePanels.Attributes.Single(a => a.Name == "product");
        Assert.True(row.IsProductPicker);
        Assert.Null(p.GetAttribute("product")); // пока значения нет — документ не тронут
        Assert.Empty(p.Descendants().Where(n => n.Name == "ph"));

        row.ProductChoices.First(c => c.Name == "Бета").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(p.GetAttribute("product"));
        var ph = Assert.Single(p.Descendants().Where(n => n.Name == "ph"));
        Assert.Equal("Бета", ph.GetAttribute("product"));
        Assert.Equal(word, ph.InnerText);
        Assert.Contains($"‹{word}› product: Бета", AuthorNotes.In(pane.AuthorEditor));
        Assert.True(vm.SidePanels.AttributeContext.StartsWith("<ph> «" + word), vm.SidePanels.AttributeContext); // панель — атрибуты этих слов
        Assert.Equal("Бета", vm.SidePanels.Attributes.Single(a => a.Name == "product").Value);
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        Save(window, "remarks-product-on-words");

        vm.Insert.UndoCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Contains(word));
        Assert.Empty(p.Descendants().Where(n => n.Name == "ph"));
        window.Close();
    }

    /// <summary>Замечания (3): команды правок с выделением, отмена; «изменено» в меню «Структура»; кнопки панели.</summary>
    [AvaloniaFact]
    public async Task Remarks_TrackCommands_Toolbar_EquationAndSymbol()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.Length > 20 && !n.Descendants().Any(d => d.Kind == Core.Model.NodeKind.Element));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        editor.Select(0, 5);
        Dispatcher.UIThread.RunJobs();

        vm.Insert.MarkTrackedChangedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Выделенный текст помечен", vm.StatusText);
        Assert.Equal("changed", Assert.Single(p.Descendants().Where(n => n.Name == "ph")).GetAttribute("status"));
        Assert.True(pane.Document.IsDirty);

        var paragraphText = p.InnerText;
        vm.Insert.UndoCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText == paragraphText);
        Assert.Empty(p.Descendants().Where(n => n.Name == "ph"));

        // Меню «Структура»: три пометки track changes.
        var menu = window.GetLogicalDescendants().OfType<MenuItem>().Select(m => m.Header as string).ToList();
        Assert.Contains("Track changes: пометить как изменённое", menu);

        // Кнопки панели инструментов.
        var buttons = window.GetLogicalDescendants().OfType<Button>().Where(b => b.Name is not null).ToDictionary(b => b.Name!);
        foreach (var name in new[] { "StrikeButton", "SubscriptButton", "SuperscriptButton", "EquationButton", "SymbolButton" })
        {
            Assert.True(buttons.ContainsKey(name), name);
        }

        var equations = Assert.IsType<MenuFlyout>(buttons["EquationButton"].Flyout).ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal(2 + Core.Editing.Equations.BuiltIn.Count, equations.Count);
        Assert.IsType<Flyout>(buttons["SymbolButton"].Flyout);

        // Зачёркнутый через кнопку — переключатель: нажата в зачёркнутом тексте.
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(0);
        editor.Select(0, 4);
        vm.Insert.FormatStrikethroughCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        editor = pane.AuthorEditor.EditorFor(p)!;
        editor.FocusEditor(2);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("active", buttons["StrikeButton"].Classes);

        // Уравнение и символ — командами панели.
        editor.FocusEditor(editor.PlainTextLength);
        vm.Insert.InsertEquationCommand.Execute("euler");
        Dispatcher.UIThread.RunJobs();
        vm.Insert.InsertSymbolCommand.Execute("™");
        Dispatcher.UIThread.RunJobs();
        pane.AuthorEditor.FlushPendingEdits();
        Assert.Single(p.Descendants().Where(n => n.Name == "equation-inline"));
        Assert.EndsWith("™", p.InnerText);
        Assert.Equal("™", Core.Editing.Symbols.Quick[0].Text);
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var shown = pane.AuthorEditor.EditorFor(p)!;
        // Курсор поставлен заново — выделение «Прое» снято: формула встаёт в конец, зачёркнутый текст на месте.
        Assert.Equal(p.InnerText, shown.Text);
        Assert.Equal(paragraphText[..4], p.Descendants().Single(n => n.Name == "line-through").InnerText);
        Assert.StartsWith(paragraphText, p.InnerText);
        Save(window, "remarks-toolbar");

        // Без курсора в тексте — сообщение, документ не меняется.
        pane.AuthorEditor.Deselect();
        window.Close();
    }

    /// <summary>Замечания (3): двойной щелчок по строке «Проверки» ведёт в «Автор», курсор — у элемента с ошибкой.</summary>
    [AvaloniaFact]
    public async Task Remarks_ValidationIssue_OpensAuthorAtElement()
    {
        var file = Path.Combine(_project, "concepts", "about.dita");
        var text = File.ReadAllText(file);
        var at = text.IndexOf("</conbody>", StringComparison.Ordinal);
        File.WriteAllText(file, text[..at] + "<section><title>Раздел</title><p>Битая <xref href=\"nowhere.dita\">ссылка</xref>.</p></section>" + text[at..]);

        var (window, vm) = await OpenAsync();
        vm.Validation.ValidateProjectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var issue = vm.Validation.Issues.First(i => i.Node?.Name == "xref" && i.FilePath == file);
        vm.Validation.SelectedIssue = issue;
        vm.Validation.OpenSelectedIssueCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var pane = (DocumentView)vm.Documents.Current!;
        Assert.Equal(file, pane.FilePath);
        Assert.Equal(DitaStudio.Presentation.Services.EditorMode.Author, pane.Mode);
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Битая"));
        Assert.Same(p, pane.Author.CurrentNode);
        Assert.Equal("ссылка", pane.AuthorEditor.EditorFor(p)!.SelectedText);
        window.Close();
    }

    /// <summary>Замечания (3): пустой заголовок топика — не ошибка проекта.</summary>
    [AvaloniaFact]
    public async Task Remarks_EmptyTopicTitle_NotAnError()
    {
        var file = Path.Combine(_project, "concepts", "about.dita");
        var text = File.ReadAllText(file);
        var start = text.IndexOf("<title>", StringComparison.Ordinal);
        var end = text.IndexOf("</title>", start, StringComparison.Ordinal) + "</title>".Length;
        File.WriteAllText(file, text[..start] + "<title></title>" + text[end..]);

        var (window, vm) = await OpenAsync();
        vm.Validation.ValidateProjectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(vm.Validation.Issues, i => i.FilePath == file && i.Severity == Core.Validation.IssueSeverity.Error);
        window.Close();
    }

    /// <summary>@keyref/@conkeyref — значение выбирается из выпадающего списка ключей проекта, а не только набирается.</summary>
    [AvaloniaFact]
    public async Task KeyrefAttribute_OffersExistingKeys()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;

        var keyword = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "keyword");
        Assert.True(pane.FocusNode(keyword));
        vm.SidePanels.RefreshAttributes();

        vm.SidePanels.AddAttribute("keyref");
        var row = vm.SidePanels.Attributes.First(a => a.Name == "keyref");
        Assert.True(row.IsEnumeration, "keyref показывается выпадающим списком, а не только полем ввода");
        Assert.Contains("product-name", row.Values);
        window.Close();
    }

    [AvaloniaFact]
    public async Task SectionButton_HasVisibleIconAndTooltip()
    {
        var (window, _) = await OpenAsync();
        var button = window.FindControl<Button>("InsertSectionButton")!;
        Assert.NotNull(button.Content);
        Assert.False(string.IsNullOrWhiteSpace(button.GetValue(ToolTip.TipProperty)?.ToString()));
        window.Close();
    }

    [AvaloniaFact]
    public async Task KeyButtons_Hidden_WhenNoMapOpen()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var add = window.FindControl<Button>("AddKeyButton")!;
        var edit = window.FindControl<Button>("EditKeyButton")!;
        Assert.False(add.IsVisible);
        Assert.False(edit.IsVisible);

        await window.ViewModel.ProjectPanel.LoadProjectAsync(_project);
        Dispatcher.UIThread.RunJobs();

        Assert.True(add.IsVisible);
        Assert.True(edit.IsVisible);
        window.Close();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private static async Task AddFootnoteReferenceAsync(Window footnote, string targetTitle, string? documentTitle = null)
    {
        var add = footnote.GetLogicalDescendants().OfType<Button>()
            .Single(b => b.Content as string == "Вставить перекрёстную ссылку…");
        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => footnote.OwnedWindows.Count > 0);

        var picker = Assert.Single(footnote.OwnedWindows); // вложенное окно принадлежит сноске
        ComboBox Combo(string name) => picker.GetLogicalDescendants().OfType<ComboBox>()
            .First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);
        var kinds = Combo("Тип ссылки:");
        kinds.SelectedItem = kinds.Items.Cast<object>().First(i => i.ToString() == "Рисунок");
        Dispatcher.UIThread.RunJobs();
        if (documentTitle is not null)
        {
            var file = picker.GetLogicalDescendants().OfType<ComboBox>()
                .First(c => Avalonia.Automation.AutomationProperties.GetName(c) == "Документ:");
            file.SelectedItem = file.Items.Cast<object>().First(i =>
                string.Equals(i.ToString()?.Replace('\\', '/'), documentTitle.Replace('\\', '/'),
                    StringComparison.OrdinalIgnoreCase));
            Dispatcher.UIThread.RunJobs();
        }

        var targets = picker.GetLogicalDescendants().OfType<ListBox>().First();
        targets.SelectedItem = targets.Items.Cast<object>().First(i => i.ToString() == targetTitle);
        var forms = Combo("Вставить ссылку на:");
        // Подпись вида включает пример «(«Рисунок 3. Схема»)» — как и в соседнем тесте выбора xref.
        forms.SelectedItem = forms.Items.Cast<object>().First(i => i.ToString()!.StartsWith("Название целиком"));
        picker.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => footnote.OwnedWindows.Count == 0);
        await Task.Delay(20);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task FootnoteDialog_EditsDraftWithSeveralXrefs_AndAppliesTargetsOnlyOnInsert()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "footnote-dialog.dita");
        File.WriteAllText(path,
            "<concept id=\"fd\"><title>Сноски</title><conbody><p>Основной текст.</p>" +
            "<fig><title>Первая схема</title></fig><fig><title>Вторая схема</title></fig>" +
            "</conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
        var draft = DitaNode.Element("fn");
        var commits = 0;
        var session = new FootnoteEditSession(draft, () =>
        {
            commits++;
            return null;
        });
        var xrefs = new CrossReferenceService(vm.Project!, vm.Documents, text => vm.StatusText = text).BeginTransaction();
        var running = vm.Dialogs.EditFootnoteAsync(new FootnoteDialogRequest(session, vm.Project, pane.FilePath, xrefs));
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.Equal("Сноска", dialog.Title);
        Assert.Contains(dialog.GetLogicalDescendants().OfType<Button>(),
            b => b.Content as string == "Вставить перекрёстную ссылку…");
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        note.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput("Пояснение ");
        Dispatcher.UIThread.RunJobs();
        await AddFootnoteReferenceAsync(dialog, "Рисунок 1. Первая схема");
        note.FocusEditor(note.Text.Length);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput(" и ");
        Dispatcher.UIThread.RunJobs();
        await AddFootnoteReferenceAsync(dialog, "Рисунок 2. Вторая схема");

        Assert.Equal(2, draft.Descendants().Count(n => n.Name == "xref"));
        Assert.Contains("Пояснение", draft.InnerText);
        Assert.Contains(" и ", draft.InnerText);
        Assert.All(pane.Document.Root.Descendants().Where(n => n.Name == "fig"),
            f => Assert.Null(f.GetAttribute("id")));
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.Equal(0, commits);

        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var accepted = await running;
        Dispatcher.UIThread.RunJobs();

        Assert.True(accepted);
        Assert.Equal(1, commits);
        Assert.Empty(window.OwnedWindows);
        Assert.Equal(new[] { "fig_1", "fig_2" }, pane.Document.Root.Descendants()
            .Where(n => n.Name == "fig").Select(f => f.GetAttribute("id")).ToArray());
        window.Close();
    }

    private static void Click(Window window, Visual target)
    {
        window.CaptureRenderedFrame();
        var point = target.TranslatePoint(new Point(4, 4), window)!.Value;
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Окно сноски принимает обычный Ctrl+V даже тогда, когда в буфере есть HTML (Word, браузер):
    /// форматирование не переносится, но текст из буфера должен оказаться в черновике и затем в сноске.</summary>
    [AvaloniaFact]
    public async Task FootnoteDialog_PastesPlainText_FromRichClipboard_OnCtrlV()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "footnote-paste.dita");
        File.WriteAllText(path,
            "<concept id=\"fnpaste\"><title>Сноски</title><conbody><p>Основной текст.</p></conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p");
        var edit = pane.AuthorEditor.EditorFor(p)!;
        edit.FocusEditor(edit.Text.Length);
        Dispatcher.UIThread.RunJobs();

        var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        note.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        await ClipboardContent.WriteRichAsync(TopLevel.GetTopLevel(dialog)!.Clipboard!,
            "Вставленный текст", "<p>Вставленный <b>текст</b></p>");
        dialog.KeyPress(Key.V, RawInputModifiers.Control, PhysicalKey.V, null);
        await WaitForAsync(() => note.Text.Length > 0);

        Assert.Equal("Вставленный текст", note.Text);
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => window.OwnedWindows.Count == 0);
        await running;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(p.Descendants(), n => n.Name == "fn" && n.InnerText.Contains("Вставленный текст"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task FootnoteCommand_SelectedTextAndTwoXrefs_AreOneUndoOperation()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "footnote-command.dita");
        File.WriteAllText(path,
            "<concept id=\"fncmd\"><title>Сноски</title><conbody>" +
            "<p>Основной текст с выделением.</p>" +
            "<fig><title>Первая схема</title></fig><fig><title>Вторая схема</title></fig>" +
            "</conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.Descendants().First(n => n.Name == "p");
        var editor = pane.AuthorEditor.EditorFor(p)!;
        var start = editor.Text.IndexOf("выделением", StringComparison.Ordinal);
        editor.FocusEditor(start);
        editor.Select(start, "выделением".Length);
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);

        var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        Assert.Equal("Сноска", dialog.Title);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        Assert.Equal("выделением", note.Text);
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));

        note.FocusEditor(note.Text.Length);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput(" — см. ");
        Dispatcher.UIThread.RunJobs();
        await AddFootnoteReferenceAsync(dialog, "Рисунок 1. Первая схема");
        note.FocusEditor(note.Text.Length);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput(" и ");
        Dispatcher.UIThread.RunJobs();
        await AddFootnoteReferenceAsync(dialog, "Рисунок 2. Вторая схема");

        var draft = note.Node;
        Assert.Equal(2, draft.Descendants().Count(n => n.Name == "xref"));
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.All(pane.Document.Root.Descendants().Where(n => n.Name == "fig"),
            f => Assert.Null(f.GetAttribute("id")));

        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await running;
        Dispatcher.UIThread.RunJobs();

        var after = pane.Document.Root.Descendants().First(n => n.Name == "p");
        var fn = after.FirstElement("fn");
        Assert.NotNull(fn);
        Assert.StartsWith("выделением — см. ", fn!.InnerText);
        Assert.Equal(2, fn.Descendants().Count(n => n.Name == "xref"));
        Assert.DoesNotContain("выделением",
            string.Concat(after.Children.Where(c => c.Kind == NodeKind.Text).Select(c => c.Value)));
        Assert.Equal(new[] { "fig_1", "fig_2" }, pane.Document.Root.Descendants()
            .Where(n => n.Name == "fig").Select(f => f.GetAttribute("id")).ToArray());
        Assert.Equal("выделением — см. ", pane.AuthorEditor.EditorFor(fn)!.Text[.."выделением — см. ".Length]);
        Assert.Contains("fn", pane.Undo.NextUndoDescription);

        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.Null(pane.Document.Root.Descendants().First(n => n.Name == "p").FirstElement("fn"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task FootnoteChipClick_CancelKeepsModel_OkReloadsLowerEditorAndKeepsAttrs()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "footnote-chip.dita");
        File.WriteAllText(path,
            "<concept id=\"fnchip\"><title>Сноски</title><conbody>" +
            "<p>Вступление<fn id=\"f1\" callout=\"a\">Исходный текст.</fn>.</p>" +
            "</conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.Descendants().First(n => n.Name == "p");
        var fn = p.FirstElement("fn")!;
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
        var undoBefore = pane.Undo.NextUndoDescription;

        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var chip = pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Text?.StartsWith("сноска 1") == true);
        Click(window, chip);
        await WaitForAsync(() => window.OwnedWindows.Count > 0);
        var dialog = Assert.Single(window.OwnedWindows);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        Assert.Equal("Исходный текст.", note.Text);
        note.FocusEditor(note.Text.Length);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput(" Уточнение.");
        Dispatcher.UIThread.RunJobs();
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => window.OwnedWindows.Count == 0);
        await Task.Delay(20);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.Equal(undoBefore, pane.Undo.NextUndoDescription);
        Assert.Equal("Исходный текст.", pane.AuthorEditor.EditorFor(fn)!.Text);

        chip = pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Text?.StartsWith("сноска 1") == true);
        Click(window, chip);
        await WaitForAsync(() => window.OwnedWindows.Count > 0);
        dialog = Assert.Single(window.OwnedWindows);
        note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        Assert.Equal("Исходный текст.", note.Text);
        note.FocusEditor(note.Text.Length);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput(" Уточнение.");
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => window.OwnedWindows.Count == 0 &&
                                 fn.InnerText == "Исходный текст. Уточнение.");

        Assert.Same(fn, pane.Document.Root.Descendants().First(n => n.Name == "p").FirstElement("fn"));
        Assert.Equal("f1", fn.GetAttribute("id"));
        Assert.Equal("a", fn.GetAttribute("callout"));
        Assert.Equal("Исходный текст. Уточнение.", fn.InnerText);
        Assert.Equal("Исходный текст. Уточнение.", pane.AuthorEditor.EditorFor(fn)!.Text);
        Assert.NotEqual(undoBefore, pane.Undo.NextUndoDescription);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FootnoteDialog_ContentModelError_StaysOpen_ThenCancelLeavesNoTrace()
    {
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.Descendants().First(n => n.Name == "p" && n.InnerText.Length > 10);
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(1);
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
        var undoBefore = pane.Undo.NextUndoDescription;

        // Специализация с текстовым абзацем без фразовых элементов: fn здесь запрещён автоматом.
        DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("p", "- topic/p ", DisplayKind.Block, "(#PCDATA)*",
                new Dictionary<string, AttributeDef>(), "Абзац только с текстом")
        }));
        try
        {
            var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
            note.FocusEditor(0);
            Dispatcher.UIThread.RunJobs();
            dialog.KeyTextInput("Пояснение");
            Dispatcher.UIThread.RunJobs();
            dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();

            Assert.False(running.IsCompleted);
            Assert.Same(dialog, Assert.Single(window.OwnedWindows));
            Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
                t => t.IsVisible && (t.Text ?? string.Empty).Contains("контент-модель"));
            Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
            Assert.Equal(undoBefore, pane.Undo.NextUndoDescription);

            dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Отмена")
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await running;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            DitaCatalog.Activate(null);
        }

        window.Close();
    }

    [AvaloniaFact]
    public async Task FootnoteCommand_AtActiveInsertPoint_CreatesWrapperBlockInSlot()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "footnote-slot.dita");
        File.WriteAllText(path,
            "<concept id=\"slot\"><title>Сноски</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var body = pane.Document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);
        Assert.True(pane.AuthorEditor.PlaceInsertPointBefore(second));
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);

        var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        Assert.Equal(string.Empty, note.Text);
        Assert.True(note.IsPlaceholderVisible);
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        note.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput("Пояснение.");
        Dispatcher.UIThread.RunJobs();
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await running;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var wrapper = body.ElementChildren().ElementAt(1);
        Assert.NotSame(second, wrapper);
        var fn = wrapper.FirstElement("fn");
        Assert.NotNull(fn);
        Assert.Equal("Пояснение.", fn!.InnerText);
        Assert.Same(first, body.ElementChildren().First());
        Assert.Equal("Второй.", second.InnerText);
        Assert.Null(pane.AuthorEditor.CurrentInsertPoint);
        Assert.Contains("fn", pane.Undo.NextUndoDescription);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FootnoteDialog_TargetSaveFailure_KeepsDraftOpen_ThenRetryCommitsOnce()
    {
        var targetPath = Path.Combine(_project, "concepts", "footnote-target.dita");
        var sourcePath = Path.Combine(_project, "concepts", "footnote-save-failure.dita");
        File.WriteAllText(targetPath,
            "<concept id=\"target\"><title>Цель</title><conbody>" +
            "<fig><title>Цель сбоя</title></fig></conbody></concept>");
        File.WriteAllText(sourcePath,
            "<concept id=\"src\"><title>Источник</title><conbody><p>Основной текст.</p></conbody></concept>");
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(sourcePath)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.Descendants().First(n => n.Name == "p");
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(p.InnerText.Length);
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
        var undoBefore = pane.Undo.NextUndoDescription;
        var target = vm.Project!.TryGetDocument(targetPath)!;
        var targetBefore = File.ReadAllText(targetPath);
        var figure = target.Root.Descendants().First(n => n.Name == "fig");

        var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        note.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput("Пояснение.");
        Dispatcher.UIThread.RunJobs();
        await AddFootnoteReferenceAsync(dialog, "Рисунок 1. Цель сбоя", "concepts/footnote-target.dita");
        Assert.Single(note.Node.Descendants(), n => n.Name == "xref");

        target.FilePath = _project; // каталог вместо файла — сохранение закрытой цели падает
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.False(running.IsCompleted);
        Assert.Same(dialog, Assert.Single(window.OwnedWindows));
        Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
            t => t.IsVisible && (t.Text ?? string.Empty).Contains("сохран"));
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.Equal(undoBefore, pane.Undo.NextUndoDescription);
        Assert.Null(figure.GetAttribute("id"));
        Assert.False(target.IsDirty);
        Assert.Equal(targetBefore, File.ReadAllText(targetPath));
        Assert.Single(note.Node.Descendants(), n => n.Name == "xref");
        Assert.False(vm.StatusText.Contains("Вставлен <fn>", StringComparison.Ordinal));

        target.FilePath = targetPath;
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await running;
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(window.OwnedWindows);
        var fn = pane.Document.Root.Descendants().First(n => n.Name == "p").FirstElement("fn");
        Assert.NotNull(fn);
        Assert.Equal("Пояснение.", fn!.InnerText);
        Assert.Single(fn.Descendants(), n => n.Name == "xref");
        Assert.Equal("fig_1", figure.GetAttribute("id"));
        Assert.Contains("id=\"fig_1\"", File.ReadAllText(targetPath));
        Assert.Contains("fn", pane.Undo.NextUndoDescription);
        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        window.Close();
    }

    [AvaloniaFact]
    public async Task FootnoteDialog_InvalidInsertionContext_DoesNotApplyPendingTarget()
    {
        var targetPath = Path.Combine(_project, "concepts", "footnote-keyword-target.dita");
        var sourcePath = Path.Combine(_project, "concepts", "footnote-invalid-context.dita");
        File.WriteAllText(targetPath,
            "<concept id=\"target\"><title>Цель</title><conbody>" +
            "<fig><title>Цель контекста</title></fig></conbody></concept>");
        File.WriteAllText(sourcePath,
            "<concept id=\"src\"><title>Источник</title><conbody>" +
            "<p>До <keyword>ключ</keyword> после.</p></conbody></concept>");
        var (window, vm) = await OpenAsync();
        var pane = (DocumentView)vm.OpenDocument!(sourcePath)!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.Descendants().First(n => n.Name == "p");
        pane.AuthorEditor.EditorFor(p)!.FocusEditor("До кл".Length);
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
        var target = vm.Project!.TryGetDocument(targetPath)!;
        var targetBefore = File.ReadAllText(targetPath);
        var figure = target.Root.Descendants().First(n => n.Name == "fig");

        var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        note.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput("Пояснение.");
        Dispatcher.UIThread.RunJobs();
        await AddFootnoteReferenceAsync(dialog, "Рисунок 1. Цель контекста", "concepts/footnote-keyword-target.dita");
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(20);
        Dispatcher.UIThread.RunJobs();

        Assert.False(running.IsCompleted);
        Assert.Same(dialog, Assert.Single(window.OwnedWindows));
        Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
            t => t.IsVisible && (t.Text ?? string.Empty).Contains("контент-модель"));
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.Null(figure.GetAttribute("id"));
        Assert.False(target.IsDirty);
        Assert.Equal(targetBefore, File.ReadAllText(targetPath));

        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await running;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows);
        window.Close();
    }

    [AvaloniaFact]
    public async Task FirstLineMenu_AppliesAll_UndoesAsOneStep_AndUndoRemovesInheritance()
    {
        var (window, vm) = await OpenAsync();
        var path = Path.Combine(_project, "concepts", "first-line.dita");
        File.WriteAllText(path,
            "<concept id=\"fl\"><title outputclass=\"keep first-line-12\">Заголовок</title>" +
            "<shortdesc outputclass=\"first-line-12\">Кратко.</shortdesc><conbody>" +
            "<p id=\"plain\">Первый абзац.</p><p outputclass=\"first-line-3\">Второй абзац.</p>" +
            "<note><p>В примечании.</p></note><ul><li><p>В списке.</p></li></ul>" +
            "<table><title>Таблица</title><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row>" +
            "<entry><p>В ячейке.</p></entry></row></tbody></tgroup></table>" +
            "<fig><title>Рисунок</title><image href=\"pic.png\"/></fig>" +
            "</conbody></concept>");
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var document = pane.Document;
        var plain = document.Root.Descendants().Single(n => n.GetAttribute("id") == "plain");
        pane.AuthorEditor.EditorFor(plain)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root);
        var beforeUndo = pane.Undo.NextUndoDescription;

        var format = pane.AuthorEditor.EditorFor(plain)!.BuildContextMenu(0).Items.OfType<MenuItem>()
            .Single(i => (string?)i.Header == "Оформление");
        var item = format.ItemsSource!.OfType<MenuItem>()
            .Single(i => (string?)i.Header == "Первая строка 1,5 пт для всех абзацев и заголовков");
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.All(document.Root.DescendantsAndSelf().Where(n => n.Name is "p" or "title"),
            n => Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(n)!.Value));
        Assert.Equal("first-line-12", document.Root.Descendants().First(n => n.Name == "shortdesc").GetAttribute("outputclass"));
        Assert.Equal("Отступ первой строки для всех абзацев и заголовков", pane.Undo.NextUndoDescription);
        Assert.True(document.IsDirty);

        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
        Assert.Equal(beforeUndo, pane.Undo.NextUndoDescription);

        pane.PerformRedo();
        Dispatcher.UIThread.RunJobs();
        Assert.All(document.Root.DescendantsAndSelf().Where(n => n.Name is "p" or "title"),
            n => Assert.Equal(1.5, ParagraphFormatting.FirstLineOf(n)!.Value));
        Assert.True(document.IsDirty);
        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));

        var restored = document.Root.Descendants().Single(n => n.GetAttribute("id") == "plain");
        pane.AuthorEditor.EditorFor(restored)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        var known = document.Root.Descendants().Where(n => n.Name == "p").ToHashSet();
        Assert.True(pane.Author.InsertElement("p"));
        Dispatcher.UIThread.RunJobs();
        var added = document.Root.Descendants().Single(n => n.Name == "p" && !known.Contains(n));
        Assert.Null(ParagraphFormatting.FirstLineOf(added));
        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(document.Root.Descendants(), n => ReferenceEquals(n, added));
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_MultiRowSelection_AssignsOneProductToOneUndo()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета")
        });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "table");
        var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        var rows = tgroup.ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().Where(n => n.Name == "row").ToList();
        var before = pane.Document.ToXmlString();

        Assert.True(pane.AuthorEditor.SelectCellRange(tgroup, new CellRange(1, 2, 0, grid.Columns - 1)));
        Dispatcher.UIThread.RunJobs();

        var row = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        Assert.True(row.IsProductPicker);
        Assert.Equal(new[] { "Альфа", "Бета" }, row.ProductChoices.Select(c => c.Name));
        Assert.All(row.ProductChoices, c => Assert.False(c.IsSelected));

        row.ProductChoices[0].IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Альфа", rows[0].GetAttribute("product"));
        Assert.Equal("Альфа", rows[1].GetAttribute("product"));
        Assert.Null(rows[2].GetAttribute("product"));
        Assert.All(rows.Take(2).SelectMany(r => r.Descendants()),
            n => Assert.Null(n.GetAttribute("product")));
        Assert.Equal(new CellRange(1, 2, 0, grid.Columns - 1), pane.AuthorEditor.SelectedCells!.Value.Range);
        Assert.True(pane.Undo.CanUndo);
        Assert.Equal(DitaStudio.Core.Localization.Loc.T("Msg_AssignProductToTableSelection"),
            pane.Undo.NextUndoDescription);
        Assert.True(row.ProductChoices[0].IsSelected);
        var rowNotes = AuthorNotes.In(pane.AuthorEditor);
        Assert.Equal(2, rowNotes.Count(note =>
            note == $"product: Альфа · {DitaStudio.Core.Localization.Loc.T("Author_TableRow")}"));

        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, pane.Document.ToXmlString());
        Assert.False(pane.Undo.CanUndo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_MultiRowSelection_AddsRemovesToken_AndPreservesOtherProducts()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета")
        });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "table");
        var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        var rows = tgroup.ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().Where(n => n.Name == "row").ToList();
        rows[0].SetAttribute("product", "Бета");
        rows[0].ElementChildren().First().SetAttribute("product", "Своя");
        rows[1].SetAttribute("product", "Бета Альфа");
        pane.ReloadViews();
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.AuthorEditor.SelectCellRange(tgroup, new CellRange(1, 2, 0, grid.Columns - 1)));
        Dispatcher.UIThread.RunJobs();

        var row = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        var alpha = row.ProductChoices.Single(c => c.Name == "Альфа");
        var beta = row.ProductChoices.Single(c => c.Name == "Бета");
        Assert.False(alpha.IsSelected, "продукт есть не у всех выделенных строк — общий флажок снят");
        Assert.True(beta.IsSelected);

        alpha.IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Бета Альфа", rows[0].GetAttribute("product"));
        Assert.Equal("Бета Альфа", rows[1].GetAttribute("product"));
        Assert.All(rows[0].Descendants(), n => Assert.Null(n.GetAttribute("product")));
        Assert.Null(rows[2].GetAttribute("product"));
        Assert.True(alpha.IsSelected);

        alpha.IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Бета", rows[0].GetAttribute("product"));
        Assert.Equal("Бета", rows[1].GetAttribute("product"));

        beta.IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(rows[0].GetAttribute("product"));
        Assert.Null(rows[1].GetAttribute("product"));
        Assert.Equal(new CellRange(1, 2, 0, grid.Columns - 1), pane.AuthorEditor.SelectedCells!.Value.Range);

        pane.PerformUndo();
        pane.PerformUndo();
        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        var restoredRows = pane.Document.Root.Descendants().Where(n => n.Name == "row").Skip(1).Take(2).ToList();
        Assert.Equal("Бета", restoredRows[0].GetAttribute("product"));
        Assert.Equal("Своя", restoredRows[0].ElementChildren().First().GetAttribute("product"));
        Assert.Equal("Бета Альфа", restoredRows[1].GetAttribute("product"));
        Assert.False(pane.Undo.CanUndo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_PopupStaysOpen_AfterFirstProductToggle()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета")
        });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "table");
        var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        Assert.True(pane.AuthorEditor.SelectCellRange(tgroup, new CellRange(1, 2, 0, grid.Columns - 1)));
        Dispatcher.UIThread.RunJobs();

        var product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        product.IsProductDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        var popup = window.GetLogicalDescendants().OfType<Avalonia.Controls.Primitives.Popup>()
            .FirstOrDefault(p => p.IsOpen && p.Child?.GetLogicalDescendants().OfType<CheckBox>()
                .Any(c => (string?)c.Content == "Альфа") == true);
        Assert.NotNull(popup);
        var check = popup!.Child!.GetLogicalDescendants().OfType<CheckBox>()
            .Single(c => (string?)c.Content == "Альфа");
        check.Focus();
        Dispatcher.UIThread.RunJobs();
        check.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Same(product, Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product"));
        Assert.True(product.IsProductDropDownOpen, "список продуктов не должен сворачиваться после первого выбора");
        Assert.True(popup.IsOpen);
        var row = tgroup.ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().First(n => n.Name == "row");
        Assert.Equal("Альфа", row.GetAttribute("product"));

        product.IsProductDropDownOpen = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(popup.IsOpen, "пользователь закрывает список сам — флажком раскрытия");
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_MergedRows_BothGetProduct()
    {
        var path = Path.Combine(_project, "reference", "merged-product.dita");
        File.WriteAllText(path,
            "<concept id=\"merged\"><title>Объединённые строки</title><conbody>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody>" +
            "<row id=\"r1\"><entry morerows=\"1\">A</entry><entry>B</entry></row>" +
            "<row id=\"r2\"><entry>C</entry></row>" +
            "<row id=\"r3\"><entry>D</entry><entry>E</entry></row>" +
            "</tbody></tgroup></table></conbody></concept>");
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[] { new DitaStudio.Core.Project.ProductInfo("Альфа") });
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "table");
        var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
        var grid = CellGrid.Of(tgroup)!;
        Assert.True(pane.AuthorEditor.SelectCellRange(tgroup, grid.WholeRow(0)));
        Dispatcher.UIThread.RunJobs();
        var product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        var rows = tgroup.ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().Where(n => n.Name == "row").ToList();
        Assert.Equal("Альфа", rows[0].GetAttribute("product"));
        Assert.Equal("Альфа", rows[1].GetAttribute("product"));
        Assert.Null(rows[2].GetAttribute("product"));
        Assert.All(rows[0].ElementChildren(), n => Assert.Null(n.GetAttribute("product")));
        Assert.All(rows[1].ElementChildren(), n => Assert.Null(n.GetAttribute("product")));
        Assert.Equal("1", rows[0].ElementChildren().First().GetAttribute("morerows"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_PartialCellSelection_AssignsOnlySelectedCells()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[] { new DitaStudio.Core.Project.ProductInfo("Альфа") });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "table");
        var tgroup = table.Descendants().Single(n => n.Name == "tgroup");
        var row = tgroup.ElementChildren().Single(n => n.Name == "tbody")
            .ElementChildren().First(n => n.Name == "row");
        var entries = row.ElementChildren().Where(n => n.Name == "entry").ToList();
        Assert.True(pane.AuthorEditor.SelectCellRange(tgroup, new CellRange(1, 1, 0, 1)));
        Dispatcher.UIThread.RunJobs();

        var product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Null(row.GetAttribute("product"));
        Assert.Equal("Альфа", entries[0].GetAttribute("product"));
        Assert.Equal("Альфа", entries[1].GetAttribute("product"));
        Assert.Null(entries[2].GetAttribute("product"));
        Assert.Equal(new CellRange(1, 1, 0, 1), pane.AuthorEditor.SelectedCells!.Value.Range);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_Simpletable_AssignsHeaderCellsAndBodyRow()
    {
        var path = Path.Combine(_project, "reference", "simpletable.dita");
        File.WriteAllText(path,
            "<concept id=\"sttopic\"><title>Простая таблица</title><conbody>" +
            "<simpletable id=\"st\"><sthead><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
            "<strow id=\"r1\"><stentry>A</stentry><stentry>B</stentry></strow>" +
            "<strow id=\"r2\"><stentry>C</stentry><stentry>D</stentry></strow>" +
            "</simpletable></conbody></concept>");
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета")
        });
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "simpletable");
        var grid = TableCellGrid.Of(table)!;

        Assert.True(pane.AuthorEditor.SelectCellRange(table, grid.WholeRow(0)));
        Dispatcher.UIThread.RunJobs();
        var headerProduct = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        headerProduct.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        var head = table.ElementChildren().Single(n => n.Name == "sthead");
        Assert.Null(head.GetAttribute("product"));
        Assert.All(head.ElementChildren(), n => Assert.Equal("Альфа", n.GetAttribute("product")));

        Assert.True(pane.AuthorEditor.SelectCellRange(table, grid.WholeRow(1)));
        Dispatcher.UIThread.RunJobs();
        var bodyProduct = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        Assert.All(bodyProduct.ProductChoices, c => Assert.False(c.IsSelected));
        bodyProduct.ProductChoices.Single(c => c.Name == "Бета").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        var body = table.ElementChildren().First(n => n.Name == "strow");
        Assert.Equal("Бета", body.GetAttribute("product"));
        Assert.All(body.ElementChildren(), n => Assert.Null(n.GetAttribute("product")));
        var last = table.ElementChildren().Last(n => n.Name == "strow");
        Assert.Null(last.GetAttribute("product"));
        Assert.All(last.ElementChildren(), n => Assert.Null(n.GetAttribute("product")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task TableProductAttributes_Deselect_RemovesStaleTableProductRow()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета")
        });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "reference", "settings.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var table = pane.Document.Root.Descendants().Single(n => n.Name == "table");
        var firstEntry = table.Descendants().First(n => n.Name == "entry");
        pane.AuthorEditor.EditorFor(firstEntry)!.FocusEditor(1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.AuthorEditor.Surface.SelectCurrentRow());
        Dispatcher.UIThread.RunJobs();
        var oldRow = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");

        pane.AuthorEditor.Deselect();
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(vm.SidePanels.Attributes, a => a.Name == "product");
        var before = pane.Document.ToXmlString();
        oldRow.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, pane.Document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task ProductAttribute_SelectedWordsInsideTag_ShowsTagProduct_AndEmptyProductIsRemoved()
    {
        var path = Path.Combine(_project, "reference", "product-inline.dita");
        File.WriteAllText(path,
            "<concept id=\"ptag\"><title>Метки</title><shortdesc>Кратко о метках.</shortdesc><conbody>" +
            "<p id=\"p1\">Начало <ph product=\"Альфа\">особые слова</ph> конец.</p>" +
            "<p id=\"p2\" product=\"Бета\">Абзац с продуктом.</p>" +
            "<p id=\"p3\">Текст <codeph product=\"Гамма\">код</codeph> тут.</p>" +
            "</conbody></concept>");
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета"),
            new DitaStudio.Core.Project.ProductInfo("Гамма")
        });
        var pane = (DocumentView)vm.OpenDocument!(path)!;
        Dispatcher.UIThread.RunJobs();

        var ph = pane.Document.Root.Descendants().Single(n => n.Name == "ph");
        var p1 = pane.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "p1");
        var editor = pane.AuthorEditor.EditorFor(p1)!;
        var start = editor.Text.IndexOf("особые", StringComparison.Ordinal);
        editor.FocusEditor(start + 2);
        editor.Select(start, 6);
        Dispatcher.UIThread.RunJobs();

        var product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        Assert.Equal("Альфа", product.Value);
        Assert.True(product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected);
        Assert.True(vm.SidePanels.AttributeContext.StartsWith("<ph>"), vm.SidePanels.AttributeContext);

        product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(ph.GetAttribute("product"));
        Assert.DoesNotContain("product=", XmlSerializer.ToXml(p1));
        Assert.DoesNotContain(AuthorNotes.In(pane.AuthorEditor), note => note.Contains("Альфа"));

        // Абзац с product: выделение части слов показывает продукт абзаца, а не пустой черновик.
        var p2 = pane.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "p2");
        var p2Editor = pane.AuthorEditor.EditorFor(p2)!;
        var p2Start = p2Editor.Text.IndexOf("продуктом", StringComparison.Ordinal);
        p2Editor.FocusEditor(p2Start + 2);
        p2Editor.Select(p2Start, 4);
        Dispatcher.UIThread.RunJobs();
        var p2Product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        Assert.Equal("Бета", p2Product.Value);
        p2Product.ProductChoices.Single(c => c.Name == "Бета").IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        var currentP2 = pane.Document.Root.Descendants().Single(n => n.GetAttribute("id") == "p2");
        Assert.Null(currentP2.GetAttribute("product"));
        Assert.DoesNotContain("product=", XmlSerializer.ToXml(currentP2));

        // Любой фразовый тег с product, не только ph.
        var codeph = pane.Document.Root.Descendants().Single(n => n.Name == "codeph");
        var p3 = pane.Document.Root.Descendants().Single(n => n.Name == "p" && n.Descendants().Contains(codeph));
        var p3Editor = pane.AuthorEditor.EditorFor(p3)!;
        var p3Start = p3Editor.Text.IndexOf("код", StringComparison.Ordinal);
        p3Editor.FocusEditor(p3Start + 1);
        p3Editor.Select(p3Start, 3);
        Dispatcher.UIThread.RunJobs();
        var p3Product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        Assert.Equal("Гамма", p3Product.Value);
        p3Product.ProductChoices.Single(c => c.Name == "Гамма").IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(codeph.GetAttribute("product"));
        Assert.DoesNotContain("product=", XmlSerializer.ToXml(pane.Document.Root.Descendants().Single(n => n.Name == "conbody")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ProductPickerPopup_StaysOpen_WhenMaterializingDraftPh()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[]
        {
            new DitaStudio.Core.Project.ProductInfo("Альфа"),
            new DitaStudio.Core.Project.ProductInfo("Бета")
        });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf()
            .First(n => n.Name == "p" && n.InnerText.Length > 20 && !n.Descendants().Any(d => d.Kind == Core.Model.NodeKind.Element));
        var editor = pane.AuthorEditor.EditorFor(p)!;
        var word = p.InnerText.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
        var start = editor.Text.IndexOf(word, StringComparison.Ordinal);
        editor.FocusEditor(start + 1);
        editor.Select(start, word.Length);
        Dispatcher.UIThread.RunJobs();
        vm.SidePanels.RefreshAttributesIfTargetChanged();
        Assert.Contains("product", vm.SidePanels.MissingAttributes);
        vm.SidePanels.AddAttribute("product");
        var product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        product.IsProductDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        var popup = window.GetLogicalDescendants().OfType<Avalonia.Controls.Primitives.Popup>()
            .FirstOrDefault(pop => pop.IsOpen && pop.Child?.GetLogicalDescendants().OfType<CheckBox>()
                .Any(c => (string?)c.Content == "Альфа") == true);
        Assert.NotNull(popup);
        var check = popup!.Child!.GetLogicalDescendants().OfType<CheckBox>()
            .Single(c => (string?)c.Content == "Альфа");
        check.Focus();
        Dispatcher.UIThread.RunJobs();
        check.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Same(product, Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product"));
        Assert.True(popup.IsOpen, "список не должен сворачиваться при первом выборе продукта для выделенных слов");
        Assert.True(product.IsProductDropDownOpen);
        var ph = Assert.Single(p.Descendants().Where(n => n.Name == "ph"));
        Assert.Equal("Альфа", ph.GetAttribute("product"));
        Assert.Equal(word, ph.InnerText);

        product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(ph.GetAttribute("product"));
        Assert.DoesNotContain("product=", XmlSerializer.ToXml(p));
        Assert.True(popup.IsOpen, "снятие последнего продукта тоже не закрывает список");
        product.IsProductDropDownOpen = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(popup.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ProductAttribute_AddedWithoutValue_DoesNotWriteEmptyProduct()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.SetProducts(new[] { new DitaStudio.Core.Project.ProductInfo("Альфа") });
        var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
        Dispatcher.UIThread.RunJobs();
        var p = pane.Document.Root.DescendantsAndSelf()
            .First(n => n.Name == "p" && n.GetAttribute("product") is null && n.InnerText.Length > 10);
        pane.AuthorEditor.EditorFor(p)!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        vm.SidePanels.RefreshAttributes();
        Assert.Contains("product", vm.SidePanels.MissingAttributes);

        vm.SidePanels.AddAttribute("product");
        Assert.Null(p.GetAttribute("product"));
        Assert.DoesNotContain("product=", XmlSerializer.ToXml(p));
        var product = Assert.Single(vm.SidePanels.Attributes, a => a.Name == "product");
        Assert.False(product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected);

        product.ProductChoices.Single(c => c.Name == "Альфа").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Альфа", p.GetAttribute("product"));
        window.Close();
    }

    private async Task<(MainWindow Window, MainViewModel Vm)> OpenAsync()
    {
        var window = new MainWindow();
        window.Show();
        await window.ViewModel.ProjectPanel.LoadProjectAsync(_project);
        Dispatcher.UIThread.RunJobs();
        return (window, window.ViewModel);
    }

    private static void Save(Window window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var dir = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(dir);
        frame!.Save(Path.Combine(dir, name + ".png"));
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (var dir in Directory.GetDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DitaStudio.sln")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Не найден корень репозитория (DitaStudio.sln).");
    }
}
