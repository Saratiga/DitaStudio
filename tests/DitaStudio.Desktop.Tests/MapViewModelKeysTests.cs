using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Desktop.Services;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Проверки команд «Создать ключ» / «Изменить ключ» в <see cref="MapViewModel"/>: конфликт имён
/// (включая несохранённые правки модели), отсутствие отмены при отказе и сохранение данных keydef
/// при правке только имени через настоящую форму диалога.
/// </summary>
public sealed class MapViewModelKeysTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioMapKeysVm", Guid.NewGuid().ToString("N"));
    private readonly string _mapPath;
    private readonly FakeDialogs _dialogs = new();
    private readonly Workspace _workspace = new();
    private readonly DocumentsViewModel _documents;
    private readonly MapViewModel _map;

    public MapViewModelKeysTests()
    {
        Directory.CreateDirectory(_root);
        _mapPath = Path.Combine(_root, "map.ditamap");
        File.WriteAllText(_mapPath, """
            <map><title>К</title>
            <keydef keys="a b" href="topic.dita" scope="peer" format="dita" id="keep-id" product="p">
              <topicmeta>
                <navtitle>Заголовок ссылки</navtitle>
                <shortdesc>Описание</shortdesc>
                <keywords><keyword>Текст ключа</keyword></keywords>
                <linktext>Ссылка</linktext>
                <othermeta name="custom" content="keep"/>
              </topicmeta>
            </keydef>
            <keydef keys="other" href="topic.dita"><topicmeta><shortdesc>Другой</shortdesc></topicmeta></keydef>
            </map>
            """);
        File.WriteAllText(Path.Combine(_root, "topic.dita"),
            "<concept id=\"t\"><title>Т</title><conbody><p>Текст</p></conbody></concept>");

        var pdf = new NullPdfPrinter();
        var services = new UiServices(
            _dialogs,
            new NullFilePicker(),
            new AvaloniaUiPlatform(),
            pdf,
            (project, document) => new DocumentView(project, document, pdf));
        var shell = new ShellState();
        var hooks = new ShellHooks();
        var context = new ShellContext(shell, _workspace, services, hooks);
        _documents = new DocumentsViewModel(context);
        var search = new SearchViewModel(context, _documents);
        var fileOps = new ProjectFileOperations(context, _documents);
        _map = new MapViewModel(context, _documents, search, fileOps);
        hooks.RefreshMapSelector = _map.RefreshMaps;
        hooks.RefreshMapTree = _map.RebuildTree;

        var project = new DitaProject(_root);
        project.Scan();
        _workspace.Projects.Add(project);
        _workspace.ActivateProject(project);
        _map.RefreshMaps();
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose()
    {
        foreach (var pane in _documents.Panes.Values.OfType<DocumentView>())
        {
            pane.Dispose();
        }

        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task AddKeydef_Collision_ShowsMessage_AndLeavesDocumentAndUndoUnchanged()
    {
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();
        var before = pane.Document.ToXmlString();
        var dirtyBefore = pane.IsDirty;
        _dialogs.NextKey = new KeyCreateResult("other", KeyKind.Text, null, "Значение");

        await _map.AddKeydefCommand.ExecuteAsync(null);

        Assert.False(pane.Undo.CanUndo);
        Assert.Equal(before, pane.Document.ToXmlString().Replace("`n", " "));
        Assert.Equal(dirtyBefore, pane.IsDirty);
        var message = Assert.Single(_dialogs.Messages);
        Assert.Contains("other", message.Message);
    }

    [AvaloniaFact]
    public async Task EditKeydef_Collision_ShowsMessage_AndLeavesDocumentAndUndoUnchanged()
    {
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();
        var key = _workspace.Project!.ResolveKey("a")!;
        var before = pane.Document.ToXmlString();
        var dirtyBefore = pane.IsDirty;
        _dialogs.NextKey = new KeyCreateResult("other", KeyKind.Topic, "topic.dita", "Заголовок ссылки", "Описание");

        await _map.EditKeydefAsync(key);

        Assert.False(pane.Undo.CanUndo);
        Assert.Equal(before, pane.Document.ToXmlString().Replace("`n", " "));
        Assert.Equal(dirtyBefore, pane.IsDirty);
        var message = Assert.Single(_dialogs.Messages);
        Assert.Contains("other", message.Message);
    }

    [AvaloniaFact]
    public async Task EditKeydef_RenameOnlyThroughDialog_PreservesSiblingTokenAttributesAndMetadata()
    {
        var project = _workspace.Project!;
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();
        var key = project.ResolveKey("a")!;

        // Настоящая форма диалога: меняется только имя, остальные поля остаются как загрузились.
        var form = new KeyDialogForm(project, key, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(form.Root, "KeyNameBox").Text = "renamed";
        Assert.True(form.TryBuild(out var result));
        _dialogs.NextKey = result;

        await _map.EditKeydefAsync(key);

        var node = project.ResolveKey("renamed")!.Source;
        Assert.Equal("renamed b", node.GetAttribute("keys"));
        Assert.Equal("topic.dita", node.GetAttribute("href"));
        Assert.Equal("peer", node.GetAttribute("scope"));
        Assert.Equal("dita", node.GetAttribute("format"));
        Assert.Equal("keep-id", node.GetAttribute("id"));
        Assert.Equal("p", node.GetAttribute("product"));
        var meta = node.FirstElement("topicmeta")!;
        Assert.Equal("Заголовок ссылки", meta.FirstElement("navtitle")!.InnerText);
        Assert.Equal("Описание", meta.FirstElement("shortdesc")!.InnerText);
        Assert.Equal("Текст ключа", meta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText);
        Assert.Equal("Ссылка", meta.FirstElement("linktext")!.InnerText);
        Assert.Contains(meta.Descendants(), n => n.Name == "othermeta" && n.GetAttribute("content") == "keep");
        Assert.Null(project.ResolveKey("a"));
        Assert.NotNull(project.ResolveKey("renamed"));
        Assert.Empty(_dialogs.Messages);
        Assert.True(pane.Undo.CanUndo);
        Assert.Equal(Loc.T("Msg_EditKey"), pane.Undo.NextUndoDescription);
        Assert.True(pane.IsDirty);
    }

    [AvaloniaFact]
    public async Task EditKeydef_ChangedDescription_KeepsScopeFormatAndKeyword()
    {
        var project = _workspace.Project!;
        _documents.OpenDocument(_mapPath);
        Dispatcher.UIThread.RunJobs();
        var key = project.ResolveKey("a")!;
        _dialogs.NextKey = new KeyCreateResult("a", KeyKind.Topic, "topic.dita", "Заголовок ссылки", "Новое описание");

        await _map.EditKeydefAsync(key);

        var node = project.ResolveKey("a")!.Source;
        Assert.Equal("a b", node.GetAttribute("keys"));
        Assert.Equal("peer", node.GetAttribute("scope"));
        Assert.Equal("dita", node.GetAttribute("format"));
        var meta = node.FirstElement("topicmeta")!;
        Assert.Equal("Заголовок ссылки", meta.FirstElement("navtitle")!.InnerText);
        Assert.Equal("Новое описание", meta.FirstElement("shortdesc")!.InnerText);
        Assert.Equal("Текст ключа", meta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText);
        Assert.Contains(meta.Descendants(), n => n.Name == "othermeta" && n.GetAttribute("content") == "keep");
    }

    [AvaloniaFact]
    public async Task EditKeydef_ChangedLinkText_UpdatesOnlyNavTitle_KeepingKeyword()
    {
        var project = _workspace.Project!;
        _documents.OpenDocument(_mapPath);
        Dispatcher.UIThread.RunJobs();
        var key = project.ResolveKey("a")!;
        _dialogs.NextKey = new KeyCreateResult("a", KeyKind.Topic, "topic.dita", "Новый заголовок", "Описание");

        await _map.EditKeydefAsync(key);

        var node = project.ResolveKey("a")!.Source;
        var meta = node.FirstElement("topicmeta")!;
        Assert.Equal("Новый заголовок", meta.FirstElement("navtitle")!.InnerText);
        Assert.Equal("Текст ключа", meta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText);
        Assert.Equal("peer", node.GetAttribute("scope"));
        Assert.Equal("dita", node.GetAttribute("format"));
    }

    [AvaloniaFact]
    public async Task AddKeydef_SeesPendingInMemoryKeydef_AndDoesNotCreateDuplicate()
    {
        var project = _workspace.Project!;
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();

        // Правка модели без пересборки keyspace — как несохранённый ввод в исходном коде карты.
        pane.Document.Root.Add(KeyDefinition.CreateKeydef(KeyKind.Text, "pending", null, "Значение", _mapPath));
        pane.Document.IsDirty = true;
        Assert.Null(project.ResolveKey("pending"));
        var before = pane.Document.ToXmlString();
        _dialogs.NextKey = new KeyCreateResult("pending", KeyKind.Text, null, "Другое значение");

        await _map.AddKeydefCommand.ExecuteAsync(null);

        Assert.Equal(before, pane.Document.ToXmlString().Replace("`n", " "));
        Assert.False(pane.Undo.CanUndo);
        Assert.Single(pane.Document.Root.ElementChildren()
            .Where(n => n.Name == "keydef" && n.GetAttribute("keys") == "pending"));
        var message = Assert.Single(_dialogs.Messages);
        Assert.Contains("pending", message.Message);
    }

    [AvaloniaFact]
    public async Task EditKeydef_SeesPendingInMemoryKey_AndBlocksCollision()
    {
        var project = _workspace.Project!;
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();
        var key = project.ResolveKey("a")!;

        pane.Document.Root.Add(KeyDefinition.CreateKeydef(KeyKind.Text, "taken", null, "Значение", _mapPath));
        pane.Document.IsDirty = true;
        Assert.Null(project.ResolveKey("taken"));
        var before = pane.Document.ToXmlString();
        _dialogs.NextKey = new KeyCreateResult("taken", KeyKind.Topic, "topic.dita", "Заголовок ссылки", "Описание");

        await _map.EditKeydefAsync(key);

        Assert.Equal(before, pane.Document.ToXmlString().Replace("`n", " "));
        Assert.False(pane.Undo.CanUndo);
        Assert.NotNull(project.ResolveKey("a"));
        var message = Assert.Single(_dialogs.Messages);
        Assert.Contains("taken", message.Message);
    }

    [AvaloniaFact]
    public async Task EditKeydef_AfterPendingSourceReplacement_EditsFreshNodeAndKeepsData()
    {
        var project = _workspace.Project!;
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();
        var key = project.ResolveKey("a")!;

        // Как CommitPendingEdits после правки исходника карты: дерево модели заменено новым разбором.
        pane.Document.Root = DitaDocument.Parse(pane.Document.ToXmlString()).Root;
        pane.Document.IsDirty = true;
        var freshNode = pane.Document.Root.Descendants()
            .Single(n => n.Name == "keydef" && n.GetAttribute("keys") == "a b");
        Assert.NotSame(key.Source, freshNode);

        _dialogs.NextKey = new KeyCreateResult("renamed", KeyKind.Topic, "topic.dita", "Заголовок ссылки", "Описание");
        await _map.EditKeydefAsync(key);

        Assert.Equal("renamed b", freshNode.GetAttribute("keys"));
        Assert.Equal("peer", freshNode.GetAttribute("scope"));
        Assert.Equal("dita", freshNode.GetAttribute("format"));
        Assert.Equal("Заголовок ссылки", freshNode.FirstElement("topicmeta")!.FirstElement("navtitle")!.InnerText);
        Assert.Equal("Текст ключа", freshNode.FirstElement("topicmeta")!.FirstElement("keywords")!.FirstElement("keyword")!.InnerText);
        Assert.NotNull(project.ResolveKey("renamed"));
        Assert.True(pane.Undo.CanUndo);
    }

    [AvaloniaFact]
    public async Task AddKeydef_AfterPendingSourceReplacement_InsertsIntoFreshRoot()
    {
        var project = _workspace.Project!;
        var pane = (DocumentView)_documents.OpenDocument(_mapPath)!;
        Dispatcher.UIThread.RunJobs();
        _map.SelectedNode = _map.Tree.Single();
        var selectedNode = _map.SelectedNode!.Item.Node;

        // Как CommitPendingEdits после правки исходника карты: выбранный узел старого дерева устарел.
        pane.Document.Root = DitaDocument.Parse(pane.Document.ToXmlString()).Root;
        pane.Document.IsDirty = true;
        Assert.NotSame(selectedNode, pane.Document.Root);

        _dialogs.NextKey = new KeyCreateResult("fresh", KeyKind.Text, null, "Значение");
        await _map.AddKeydefCommand.ExecuteAsync(null);

        var fresh = pane.Document.Root.Descendants()
            .Single(n => n.Name == "keydef" && n.GetAttribute("keys") == "fresh");
        Assert.NotNull(fresh);
        Assert.NotNull(project.ResolveKey("fresh"));
        Assert.True(pane.Undo.CanUndo);
        Assert.Empty(_dialogs.Messages);
    }

    private sealed class ShellState : IShellState
    {
        public string StatusText { get; set; } = string.Empty;
        public string WindowTitle { get; set; } = string.Empty;
        public string ContextText { get; set; } = string.Empty;
        public int BottomTabIndex { get; set; }
    }

    private sealed class NullFilePicker : IFilePicker
    {
        public Task<string?> OpenFileAsync(string title, IReadOnlyList<FileFilter> filters, string? initialDirectory = null) =>
            Task.FromResult<string?>(null);

        public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) =>
            Task.FromResult<string?>(null);

        public Task<string?> SaveFileAsync(string title, IReadOnlyList<FileFilter> filters, string? suggestedFileName = null,
            string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    private sealed class NullPdfPrinter : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, bool showHeaderFooter, string? headerText,
            string? footerText) => Task.FromResult<string?>(null);
    }

    private sealed class FakeDialogs : IDialogService
    {
        public KeyCreateResult? NextKey { get; set; }

        public List<(string Title, string Message)> Messages { get; } = new();

        public Task<KeyCreateResult?> CreateKeyAsync(DitaProject project, KeyDefinition? existing = null) =>
            Task.FromResult(NextKey);

        public Task MessageAsync(string title, string message)
        {
            Messages.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(false);

        public Task<AskResult> AskAsync(string title, string message, AskButtons buttons, AskIcon icon = AskIcon.Question) =>
            Task.FromResult(AskResult.Cancel);

        public Task<T?> PickOneAsync<T>(string title, string prompt, IReadOnlyList<T> items, Func<T, string> display)
            where T : class => Task.FromResult<T?>(null);

        public Task AboutAsync() => Task.CompletedTask;

        public Task<NewDocumentResult?> NewDocumentAsync(string projectRoot, IEnumerable<string> folders, string? preselectedFolder) =>
            Task.FromResult<NewDocumentResult?>(null);

        public Task<TableResult?> InsertTableAsync() => Task.FromResult<TableResult?>(null);

        public Task<XrefResult?> InsertXrefAsync(DitaProject project, string? currentFile) => Task.FromResult<XrefResult?>(null);

        public Task<CrossReferenceChoice?> InsertCrossReferenceAsync(DitaProject project, string currentFile,
            Func<string, DitaStudio.Core.Model.DitaDocument?> documentFor) => Task.FromResult<CrossReferenceChoice?>(null);

        public Task<List<List<RelTableCell>>?> EditRelTableAsync(DitaProject project, List<List<RelTableCell>> initialRows) =>
            Task.FromResult<List<List<RelTableCell>>?>(null);

        public Task<string?> RenameIdAsync(string currentId) => Task.FromResult<string?>(null);

        public Task<string?> RenameFileAsync(string currentRelativePath) => Task.FromResult<string?>(null);

        public Task<ExtractToConrefResult?> ExtractToConrefAsync(DitaProject project, string suggestedId) =>
            Task.FromResult<ExtractToConrefResult?>(null);

        public Task<ConditionsResult?> PublishConditionsAsync(DitaProject project, ConditionsResult? current) =>
            Task.FromResult<ConditionsResult?>(null);

        public Task<bool> EditDitavalAsync(DitaProject project) => Task.FromResult(false);

        public Task<PdfHeaderFooterResult?> PdfHeaderFooterAsync(DitaProject project) =>
            Task.FromResult<PdfHeaderFooterResult?>(null);

        public Task CustomCssAsync(DitaProject project) => Task.CompletedTask;

        public Task<DocxLayout?> DocxLayoutSettingsAsync(DitaProject project) => Task.FromResult<DocxLayout?>(null);

        public Task<ParagraphSettings?> ParagraphSettingsAsync(ParagraphSettings current) =>
            Task.FromResult<ParagraphSettings?>(null);

        public Task ShowDiffAsync(string leftPath, string rightPath) => Task.CompletedTask;

        public Task<KeyDefinition?> PickKeyAsync(DitaProject project) => Task.FromResult<KeyDefinition?>(null);
    }
}
