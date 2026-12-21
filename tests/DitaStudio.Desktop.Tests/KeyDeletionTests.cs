using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class KeyDeletionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioKeyDelete", Guid.NewGuid().ToString("N"));
    private readonly string _main;
    private readonly string _shared;
    private readonly string _map1;
    private readonly string _map2;
    private readonly string? _recentBackup;
    private readonly string _recentPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "recent-projects.txt");

    public KeyDeletionTests()
    {
        _recentBackup = File.Exists(_recentPath) ? File.ReadAllText(_recentPath) : null;
        _main = Path.Combine(_root, "Main");
        _shared = Path.Combine(_root, "Shared");
        Directory.CreateDirectory(_main);
        Directory.CreateDirectory(_shared);
        _map1 = Path.Combine(_main, "one.ditamap");
        _map2 = Path.Combine(_main, "two.ditamap");
        File.WriteAllText(_map1, """
            <map><title>Один</title>
            <keydef keys="shared other" href="topic.dita">
              <topicmeta><shortdesc>Описание</shortdesc></topicmeta>
            </keydef>
            <topicref keys="shared nav" href="topic.dita"/>
            </map>
            """);
        File.WriteAllText(_map2, """
            <map><title>Два</title><keydef keys="shared"/></map>
            """);
        File.WriteAllText(Path.Combine(_main, "topic.dita"),
            "<concept id=\"topic\"><title>Тема</title><conbody><p><keyword keyref=\"shared\"/> и <ph conkeyref=\"shared/body\"/></p></conbody></concept>");
        File.WriteAllText(Path.Combine(_shared, "shared.ditamap"), """
            <map><title>Общий</title>
            <keydef keys="shared" href="shared-topic.dita">
              <topicmeta><keywords><keyword>Общее</keyword></keywords></topicmeta>
            </keydef>
            </map>
            """);
        File.WriteAllText(Path.Combine(_shared, "shared-topic.dita"),
            "<concept id=\"s\"><title>S</title><conbody><p>Общее</p></conbody></concept>");
    }

    public void Dispose()
    {
        try
        {
            if (_recentBackup is null) File.Delete(_recentPath);
            else File.WriteAllText(_recentPath, _recentBackup);
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // временные файлы удалятся системой
        }
    }

    private async Task<(MainWindow Window, MainViewModel Vm)> OpenAsync()
    {
        var window = new MainWindow();
        window.Show();
        await window.ViewModel.ProjectPanel.LoadProjectAsync(_main);
        Dispatcher.UIThread.RunJobs();
        return (window, window.ViewModel);
    }

    private static void ClickFirst(Window window, string buttonText)
    {
        var dialog = Assert.Single(window.OwnedWindows);
        dialog.GetLogicalDescendants().OfType<Button>()
            .First(button => button.Content as string == buttonText)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitUntilIdleAsync(MainViewModel vm)
    {
        for (var i = 0; i < 200 && vm.ProjectPanel.DeleteKeyCommand.IsRunning; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }

        Assert.False(vm.ProjectPanel.DeleteKeyCommand.IsRunning);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task DeleteKey_RemovesFromAllMaps_ShowsCount_KeepsTopicrefAndUndoesOpenMap()
    {
        var (window, vm) = await OpenAsync();
        vm.OpenDocument!(_map1);
        Dispatcher.UIThread.RunJobs();
        var pane = vm.Documents.Panes[Path.GetFullPath(_map1)];
        var shared = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");
        vm.ProjectPanel.SelectedKey = shared;

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var confirm = Assert.Single(window.OwnedWindows);
        Assert.Contains(confirm.GetLogicalDescendants().OfType<TextBlock>(),
            block => (block.Text ?? string.Empty).Contains("2", StringComparison.Ordinal));
        ClickFirst(window, "Да");
        await deleting;

        Assert.DoesNotContain(vm.ProjectPanel.Keys, key => key.Key == "shared");
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "other");
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "nav");
        Assert.True(pane.Document.IsDirty);
        Assert.Contains("shared other", File.ReadAllText(_map1));
        var keydef = pane.Document.Root.Descendants().Single(n => n.Name == "keydef");
        Assert.Equal("other", keydef.GetAttribute("keys"));
        Assert.Equal("Описание", keydef.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText);
        var row = pane.Document.Root.Descendants().Single(n => n.Name == "topicref");
        Assert.Equal("nav", row.GetAttribute("keys"));
        Assert.Equal("topic.dita", row.GetAttribute("href"));
        Assert.DoesNotContain("shared", File.ReadAllText(_map2));
        var topicText = File.ReadAllText(Path.Combine(_main, "topic.dita"));
        Assert.Contains("keyref=\"shared\"", topicText);
        Assert.Contains("conkeyref=\"shared/body\"", topicText);
        Assert.Contains("удалён", vm.StatusText, StringComparison.OrdinalIgnoreCase);

        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("shared other", pane.Document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_ReportsRemainingSource_AndDoesNotEditConnectedProject()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.AddReferencedProject(_shared);
        vm.ProjectPanel.RefreshKeysList();
        var sharedFile = Path.Combine(_shared, "shared.ditamap");
        var sharedBefore = File.ReadAllText(sharedFile);
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        ClickFirst(window, "Да");
        await deleting;

        Assert.Equal(sharedBefore, File.ReadAllText(sharedFile));
        Assert.Contains(sharedFile, vm.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Общее", vm.Project.ResolveKey("shared")?.KeyText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteConnectedKey_ShowsWhereItIsDefined_AndChangesNothing()
    {
        var (window, vm) = await OpenAsync();
        var connectedProject = new DitaProject(_shared);
        connectedProject.Scan();
        var connected = connectedProject.Keys["shared"];
        var mapBefore = File.ReadAllText(_map1);

        var deleting = vm.Map.DeleteKeyAsync(connected);
        Dispatcher.UIThread.RunJobs();
        var message = Assert.Single(window.OwnedWindows);
        Assert.Contains(message.GetLogicalDescendants().OfType<TextBlock>(),
            block => (block.Text ?? string.Empty).Contains(Path.Combine(_shared, "shared.ditamap")));
        ClickFirst(window, "ОК");
        await deleting;

        Assert.Equal(mapBefore, File.ReadAllText(_map1));
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_Confirm_ReportsMapsAndUsageCounts()
    {
        var (window, vm) = await OpenAsync();
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var confirm = Assert.Single(window.OwnedWindows);
        Assert.Equal(Loc.T("Msg_DeleteKey"), confirm.Title);
        var text = string.Join("\n", confirm.GetLogicalDescendants().OfType<TextBlock>()
            .Select(block => block.Text ?? string.Empty));
        Assert.Contains("картах проекта: 2", text);
        Assert.Contains("ссылаются 2 (keyref — 1, conkeyref — 1)", text);
        ClickFirst(window, "Нет");
        await deleting;
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_WhenCancelled_LeavesDocumentsCleanAndKeepsKeys()
    {
        var (window, vm) = await OpenAsync();
        var pane = Assert.IsType<DocumentView>(vm.OpenDocument!(_map1));
        Dispatcher.UIThread.RunJobs();
        var map1Before = File.ReadAllText(_map1);
        var map2Before = File.ReadAllText(_map2);
        var statusBefore = vm.StatusText;
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows);
        ClickFirst(window, "Нет");
        await deleting;

        Assert.False(pane.Document.IsDirty);
        Assert.False(pane.Undo.CanUndo);
        Assert.Equal(map1Before, File.ReadAllText(_map1));
        Assert.Equal(map2Before, File.ReadAllText(_map2));
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "shared");
        Assert.Contains("shared other", pane.Document.Root.Descendants()
            .Single(node => node.Name == "keydef").GetAttribute("keys"));
        Assert.Equal(statusBefore, vm.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_WithUnparsablePendingSourceEdits_ShowsError_AndMakesNoChanges()
    {
        var (window, vm) = await OpenAsync();
        var pane = Assert.IsType<DocumentView>(vm.OpenDocument!(_map1));
        Dispatcher.UIThread.RunJobs();
        pane.Mode = EditorMode.Source;
        Dispatcher.UIThread.RunJobs();
        var editor = window.GetVisualDescendants().OfType<XmlSourceEditor>().Single();
        editor.Text = "<map><title>Один</title><keydef keys=\"shared other\"></map>";
        Dispatcher.UIThread.RunJobs();

        var modelBefore = pane.Document.ToXmlString();
        var map1Before = File.ReadAllText(_map1);
        var map2Before = File.ReadAllText(_map2);
        var dirtyBefore = pane.Document.IsDirty;
        var statusBefore = vm.StatusText;
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var message = Assert.Single(window.OwnedWindows);
        Assert.Equal(Loc.T("Msg_DeleteKey"), message.Title);
        Assert.Contains(message.GetLogicalDescendants().OfType<TextBlock>(),
            block => !string.IsNullOrWhiteSpace(block.Text));
        Assert.Contains(message.GetLogicalDescendants().OfType<Button>(),
            button => button.Content as string == "ОК");
        Assert.DoesNotContain(message.GetLogicalDescendants().OfType<Button>(),
            button => button.Content as string == "Да");
        ClickFirst(window, "ОК");
        await deleting;

        Assert.Equal(modelBefore, pane.Document.ToXmlString());
        Assert.Equal(map1Before, File.ReadAllText(_map1));
        Assert.Equal(map2Before, File.ReadAllText(_map2));
        Assert.Equal(dirtyBefore, pane.Document.IsDirty);
        Assert.False(pane.Undo.CanUndo);
        Assert.Contains("shared other", pane.Document.Root.Descendants()
            .Single(node => node.Name == "keydef").GetAttribute("keys"));
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "shared");
        Assert.Equal(statusBefore, vm.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_WithBothMapsOpen_PushesOneUndoStepPerOpenMap()
    {
        var (window, vm) = await OpenAsync();
        var pane1 = Assert.IsType<DocumentView>(vm.OpenDocument!(_map1));
        var pane2 = Assert.IsType<DocumentView>(vm.OpenDocument!(_map2));
        Dispatcher.UIThread.RunJobs();
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        ClickFirst(window, "Да");
        await deleting;

        Assert.True(pane1.Document.IsDirty);
        Assert.True(pane2.Document.IsDirty);
        Assert.Equal(Loc.T("Msg_DeleteKey"), pane1.Undo.NextUndoDescription);
        Assert.Equal(Loc.T("Msg_DeleteKey"), pane2.Undo.NextUndoDescription);
        Assert.DoesNotContain(pane1.Document.Root.DescendantsAndSelf(),
            node => (node.GetAttribute("keys") ?? string.Empty).Split(' ').Contains("shared"));
        Assert.DoesNotContain(pane2.Document.Root.DescendantsAndSelf(),
            node => (node.GetAttribute("keys") ?? string.Empty).Split(' ').Contains("shared"));
        Assert.Null(vm.Project!.ResolveKey("shared"));
        Assert.Contains("shared", File.ReadAllText(_map2));

        pane1.PerformUndo();
        pane2.PerformUndo();
        Assert.Contains("shared other", pane1.Document.ToXmlString());
        Assert.Contains("keys=\"shared\"", pane2.Document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_ReplansAfterConfirm_RemovesOwnerAddedWhileDialogWasOpen()
    {
        var (window, vm) = await OpenAsync();
        var pane = Assert.IsType<DocumentView>(vm.OpenDocument!(_map1));
        Dispatcher.UIThread.RunJobs();
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows);

        // Пока пользователь читает подтверждение, в карте появилось ещё одно определение ключа.
        var added = DitaNode.Element("keydef");
        added.SetAttribute("keys", "shared");
        pane.Document.Root.Add(added);

        ClickFirst(window, "Да");
        await deleting;

        Assert.DoesNotContain(pane.Document.Root.DescendantsAndSelf(),
            node => (node.GetAttribute("keys") ?? string.Empty).Split(' ').Contains("shared"));
        Assert.Null(vm.Project!.ResolveKey("shared"));
        Assert.Contains("удалён", vm.StatusText, StringComparison.OrdinalIgnoreCase);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_SelectionCleared_AndButtonDisabled_AfterSuccess()
    {
        var (window, vm) = await OpenAsync();
        var button = window.FindControl<Button>("DeleteKeyButton");
        Assert.NotNull(button);
        Assert.False(button!.IsEnabled);
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.IsEnabled);

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        ClickFirst(window, "Да");
        await deleting;
        Dispatcher.UIThread.RunJobs();

        Assert.Null(vm.ProjectPanel.SelectedKey);
        Assert.False(button.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_ButtonMenuAndDeleteKey_AreWiredToTheCommand()
    {
        var (window, vm) = await OpenAsync();
        var button = window.FindControl<Button>("DeleteKeyButton");
        Assert.NotNull(button);
        Assert.Equal(Loc.T("Btn_DeleteKey"), button!.Content);
        Assert.Same(vm.ProjectPanel.DeleteKeyCommand, button.Command);
        Assert.False(button.IsEnabled);

        var grid = window.FindControl<DataGrid>("KeysGrid");
        Assert.NotNull(grid);
        var menu = Assert.IsType<ContextMenu>(grid!.ContextMenu);
        var item = Assert.Single(menu.Items.OfType<MenuItem>());
        Assert.Equal("DeleteKeyMenuItem", item.Name);
        Assert.Equal(Loc.T("Btn_DeleteKey"), item.Header);

        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.IsEnabled);

        // Пункт контекстного меню и клавиша Delete запускают ту же команду, что и кнопка.
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows);
        ClickFirst(window, "Нет");
        await WaitUntilIdleAsync(vm);
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "shared");

        var keysEvent = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete };
        grid.RaiseEvent(keysEvent);
        Assert.True(keysEvent.Handled);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.OwnedWindows);
        ClickFirst(window, "Нет");
        await WaitUntilIdleAsync(vm);
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "shared");
        window.Close();
    }
}
