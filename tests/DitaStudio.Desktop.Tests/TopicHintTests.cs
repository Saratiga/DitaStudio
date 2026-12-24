using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Общий поставщик подсказки для строки карты: причина «битой» ссылки или
/// краткое описание целевого топика. Проверяется на временном проекте,
/// собранном реальным <c>MapTree.Build</c>.
/// </summary>
public sealed class TopicHintTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioHintTests", Guid.NewGuid().ToString("N"));
    private readonly string _recentPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "recent-projects.txt");
    private readonly string? _recentBackup;

    public TopicHintTests()
    {
        // Открытие проекта записывает его в «Недавние» — возвращаем пользовательский список на место.
        _recentBackup = File.Exists(_recentPath) ? File.ReadAllText(_recentPath) : null;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // временные файлы удалятся системой
        }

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
        }
        catch (IOException)
        {
            // список недавних проектов восстановится при следующем открытии
        }
    }

    private (DitaProject Project, MapTree Tree) Build(string mapXml, params (string File, string Xml)[] files)
    {
        Directory.CreateDirectory(_root);
        foreach (var (file, xml) in files)
        {
            var full = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, xml);
        }

        File.WriteAllText(Path.Combine(_root, "map.ditamap"), mapXml);
        var project = new DitaProject(_root);
        var tree = MapTree.Build(project, Path.Combine(_root, "map.ditamap"));
        return (project, tree);
    }

    private static MapItem Topic(MapTree tree, string suffix) =>
        tree.Items.Single(i => i.TargetPath?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true);

    private (Window Window, MapOutlineView Outline, DitaProject Project) ShowOutline(
        string mapXml, params (string File, string Xml)[] files)
    {
        var (project, _) = Build(mapXml, files);
        var document = project.GetDocument(Path.Combine(_root, "map.ditamap"));
        var outline = new MapOutlineView(project, document);
        var window = new Window { Width = 800, Height = 400, Content = outline };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        ExpandAll(outline);
        window.CaptureRenderedFrame();
        return (window, outline, project);
    }

    private static void ExpandAll(MapOutlineView outline)
    {
        for (var pass = 0; pass < 8; pass++)
        {
            var collapsed = outline.GetVisualDescendants().OfType<TreeViewItem>().Where(item => !item.IsExpanded).ToList();
            if (collapsed.Count == 0)
            {
                return;
            }

            foreach (var item in collapsed)
            {
                item.IsExpanded = true;
            }

            Dispatcher.UIThread.RunJobs();
        }
    }

    private static StackPanel RowFor(MapOutlineView outline, MapTreeNode node) =>
        outline.GetVisualDescendants().OfType<StackPanel>()
            .FirstOrDefault(panel => ReferenceEquals(panel.DataContext, node) &&
                                     panel.Children.OfType<TextBlock>().Any(text => text.Text == node.Title))
        ?? throw new InvalidOperationException("Не найдена строка оглавления для узла «" + node.Title + "».");

    private static object? Hover(Window window, Control row)
    {
        // Сначала уводим указатель со строки, затем наводим на неё заново — так проверяется
        // именно повторное наведение после правки модели, без сохранения и переоткрытия карты.
        window.MouseMove(new Point(window.ClientSize.Width - 4, window.ClientSize.Height - 4), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var point = row.TranslatePoint(new Point(5, 5), window)
                    ?? throw new InvalidOperationException("Строка оглавления не привязана к окну.");
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseMove(point + new Vector(1, 1), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return ToolTip.GetTip(row);
    }

    private async Task<(MainWindow Window, MainViewModel Vm)> OpenWindowAsync(
        string mapXml, params (string File, string Xml)[] files)
    {
        Directory.CreateDirectory(_root);
        foreach (var (file, xml) in files)
        {
            var full = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, xml);
        }

        File.WriteAllText(Path.Combine(_root, "map.ditamap"), mapXml);
        var window = new MainWindow();
        window.Show();
        await window.ViewModel.ProjectPanel.LoadProjectAsync(_root);
        window.Width = 1200;
        window.Height = 900;
        var tabs = window.GetLogicalDescendants().OfType<TabControl>().First(t => t.Name == "LeftTabs");
        tabs.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        return (window, window.ViewModel);
    }

    private static TextBlock TitleFor(Window window, MapTreeNode node)
    {
        var tree = window.GetLogicalDescendants().OfType<TreeView>().First(t => t.Name == "MapTreeView");
        return tree.GetVisualDescendants().OfType<TextBlock>()
                   .FirstOrDefault(text => ReferenceEquals(text.DataContext, node) && text.Text == node.Title)
               ?? throw new InvalidOperationException("Не найден заголовок строки дерева карты «" + node.Title + "».");
    }

    private static object? HoverTitle(Window window, TextBlock title)
    {
        window.MouseMove(new Point(window.ClientSize.Width - 4, window.ClientSize.Height - 4), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var point = title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), window)
                    ?? throw new InvalidOperationException("Заголовок строки карты не привязан к окну.");
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseMove(point + new Vector(1, 1), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return ToolTip.GetTip(title);
    }

    private static StackPanel ProjectRowFor(Window window, ProjectTreeNode node)
    {
        var tree = window.GetLogicalDescendants().OfType<TreeView>().First(t => t.Name == "ProjectTree");
        return tree.GetVisualDescendants().OfType<StackPanel>()
                   .FirstOrDefault(row => ReferenceEquals(row.DataContext, node) &&
                                          row.Children.OfType<TextBlock>().Any(text => text.Text == node.Name))
               ?? throw new InvalidOperationException("Не найдена строка дерева проекта для «" + node.Name + "».");
    }

    private static object? HoverProjectRow(Window window, StackPanel row)
    {
        window.MouseMove(new Point(window.ClientSize.Width - 4, window.ClientSize.Height - 4), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var point = row.TranslatePoint(new Point(5, 5), window)
                    ?? throw new InvalidOperationException("Строка дерева проекта не привязана к окну.");
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseMove(point + new Vector(1, 1), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return ToolTip.GetTip(row);
    }

    [AvaloniaFact]
    public async Task MapTree_ShowsLiveShortDescription()
    {
        var (window, vm) = await OpenWindowAsync(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));
        try
        {
            var node = Assert.Single(vm.Map.Tree).Children[0];
            var title = TitleFor(window, node);
            Assert.Equal("Исходное описание.", HoverTitle(window, title));

            var document = vm.Project!.GetDocument(node.Item.TargetPath!);
            document.Root.FirstElement("shortdesc")!.SetText("Новое описание.");
            Assert.Contains("Исходное описание.", File.ReadAllText(node.Item.TargetPath!)); // правка ещё не сохранена

            Assert.Equal("Новое описание.", HoverTitle(window, title));

            document.Root.FirstElement("shortdesc")!.RemoveSelf();
            Assert.Null(HoverTitle(window, title));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MapTree_ShowsBrokenReasonButNoHintForRootOrServiceRows()
    {
        var (window, vm) = await OpenWindowAsync(
            "<map><title>M</title>" +
            "<topicref href=\"topics/missing.dita\"/>" +
            "<topichead navtitle=\"Раздел\"><topicref href=\"topics/a.dita\"/></topichead>" +
            "<keydef keys=\"k\" href=\"topics/a.dita\"/>" +
            "</map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Описание раздела.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));
        try
        {
            var root = Assert.Single(vm.Map.Tree);
            var children = root.Children;
            var broken = children.Single(node => node.IsBroken);
            var heading = children.Single(node => node.Item.ElementName == "topichead");
            var keydef = children.Single(node => node.Item.ElementName == "keydef");

            Assert.Null(HoverTitle(window, TitleFor(window, root)));
            Assert.Equal(broken.Item.BrokenReason, HoverTitle(window, TitleFor(window, broken)));
            Assert.Null(HoverTitle(window, TitleFor(window, heading)));
            Assert.Null(HoverTitle(window, TitleFor(window, keydef)));
            Assert.Equal("Описание раздела.", HoverTitle(window, TitleFor(window, heading.Children.Single())));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ProjectTree_ShowsLiveShortDescriptionForTopicFile()
    {
        var (window, vm) = await OpenWindowAsync(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita",
                "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));
        try
        {
            var leftTabs = window.GetLogicalDescendants().OfType<TabControl>().First(t => t.Name == "LeftTabs");
            leftTabs.SelectedIndex = 0; // вкладка «Проект»
            Dispatcher.UIThread.RunJobs();
            ProjectTreeNode[] Flatten(ProjectTreeNode node) => node.Children.SelectMany(Flatten).Prepend(node).ToArray();
            var node = vm.ProjectPanel.Tree.SelectMany(Flatten)
                .Single(n => n.File?.RelativePath.EndsWith("a.dita", StringComparison.OrdinalIgnoreCase) == true);
            var row = ProjectRowFor(window, node);
            Assert.Equal("Исходное описание.", HoverProjectRow(window, row));

            var document = vm.Project!.GetDocument(node.File!.FullPath);
            document.Root.FirstElement("shortdesc")!.SetText("Новое описание.");
            Assert.Equal("Новое описание.", HoverProjectRow(window, row));

            document.Root.FirstElement("shortdesc")!.RemoveSelf();
            Assert.Equal(node.ToolTip, HoverProjectRow(window, row));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MapOutline_ShowsLiveShortDescription()
    {
        var (window, outline, project) = ShowOutline(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));
        try
        {
            var node = outline.Roots[0].Children[0];
            var row = RowFor(outline, node);
            Assert.Equal("Исходное описание.", Hover(window, row));

            var document = project.GetDocument(node.Item.TargetPath!);
            document.Root.FirstElement("shortdesc")!.SetText("Новое описание.");
            Assert.Contains("Исходное описание.", File.ReadAllText(node.Item.TargetPath!)); // правка ещё не сохранена

            Assert.Equal("Новое описание.", Hover(window, row));

            document.Root.FirstElement("shortdesc")!.RemoveSelf();
            Assert.Null(Hover(window, row));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MapOutline_ShowsBrokenReasonButNoHintForServiceRows()
    {
        var (window, outline, _) = ShowOutline(
            "<map><title>M</title>" +
            "<topicref href=\"topics/missing.dita\"/>" +
            "<topichead navtitle=\"Раздел\"><topicref href=\"topics/a.dita\"/></topichead>" +
            "</map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Описание раздела.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));
        try
        {
            var children = outline.Roots[0].Children;
            var broken = children.Single(node => node.IsBroken);
            var heading = children.Single(node => node.Item.ElementName == "topichead");

            Assert.Equal(broken.Item.BrokenReason, Hover(window, RowFor(outline, broken)));
            Assert.Null(Hover(window, RowFor(outline, heading)));
            Assert.Equal("Описание раздела.", Hover(window, RowFor(outline, heading.Children.Single())));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void HintFor_ReturnsShortDescOfTargetTopic()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        Assert.Equal("Исходное описание.", new TopicHintProvider(project).HintFor(item));
    }

    [Fact]
    public void HintFor_SeesUnsavedShortDescEdit()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        var provider = new TopicHintProvider(project);

        var doc = project.GetDocument(item.TargetPath!);
        doc.Root.FirstElement("shortdesc")!.SetText("Новое описание.");

        Assert.Equal("Новое описание.", provider.HintFor(item));
    }

    [Fact]
    public void HintFor_RemovedShortDesc_ReturnsNull()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        var provider = new TopicHintProvider(project);

        project.GetDocument(item.TargetPath!).Root.FirstElement("shortdesc")!.RemoveSelf();

        Assert.Null(provider.HintFor(item));
    }

    [Fact]
    public void HintFor_WhitespaceOnlyShortDesc_ReturnsNull()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>   \n  </shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        Assert.Null(new TopicHintProvider(project).HintFor(item));
    }

    [Fact]
    public void HintFor_BrokenItem_ReturnsBrokenReason()
    {
        var (project, tree) = Build("<map><title>M</title><topicref href=\"topics/missing.dita\"/></map>");

        var item = tree.Items.Single(i => i.Href == "topics/missing.dita");
        Assert.True(item.IsBroken);

        var hint = new TopicHintProvider(project).HintFor(item);
        Assert.Equal(item.BrokenReason, hint);
        Assert.Contains("missing.dita", hint);
    }

    [Fact]
    public void HintFor_NonTopicRows_ReturnNull()
    {
        var (project, tree) = Build(
            "<map><title>M</title>" +
            "<topichead navtitle=\"Раздел\"><topicref href=\"topics/a.dita\"/></topichead>" +
            "<keydef keys=\"k\" href=\"topics/a.dita\"/>" +
            "<mapref href=\"sub.ditamap\"/>" +
            "</map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"),
            ("sub.ditamap", "<map><title>Sub</title><topicref href=\"topics/a.dita\"/></map>"));

        var provider = new TopicHintProvider(project);

        Assert.Null(provider.HintFor(tree.Items.Single(i => i.ElementName == "topichead")));
        Assert.Null(provider.HintFor(tree.Items.Single(i => i.ElementName == "keydef")));
        Assert.Null(provider.HintFor(tree.Items.Single(i => i.ElementName == "mapref")));
    }

    [Fact]
    public void HintFor_MultiTopicFragment_ReturnsSecondTopicShortDesc()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/multi.dita#second\"/></map>",
            ("topics/multi.dita",
                "<concept id=\"first\"><title>Первый</title><shortdesc>Первое описание.</shortdesc><conbody>" +
                "<concept id=\"second\"><title>Второй</title><shortdesc>Второе описание.</shortdesc><conbody><p>x</p></conbody></concept>" +
                "</conbody></concept>"));

        var item = tree.Items.Single(i => i.Href == "topics/multi.dita#second");
        Assert.Equal("second", item.TargetTopicId);
        Assert.Equal("Второе описание.", new TopicHintProvider(project).HintFor(item));
    }
}
