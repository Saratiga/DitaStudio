using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Project;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Presentation.ViewModels;

/// <summary>Строка панели «Правки»: правка и то, что о ней показывается.</summary>
public sealed class ChangeItem
{
    public ChangeItem(ProjectChange change)
    {
        Change = change;
    }

    public ProjectChange Change { get; }

    public string File => Change.File.RelativePath;

    public string Status => Change.Status;

    /// <summary>Подпись статуса на языке интерфейса: «новое», «изменено», «удалено».</summary>
    public string StatusLabel => Change.Status switch
    {
        "new" => Loc.T("Changes_StatusNew"),
        "deleted" => Loc.T("Changes_StatusDeleted"),
        _ => Loc.T("Changes_StatusChanged")
    };

    public string Element => "<" + Change.Element + ">";

    public bool IsNew => Change.Status == "new";

    public bool IsChanged => Change.Status == "changed";

    public bool IsDeleted => Change.Status == "deleted";

    public string Text => Change.Text.Length == 0 ? Loc.T("Changes_NoText") : Change.Text;

    /// <summary>Комментарий рецензента к правке (<c>tccomment</c>); пустая строка — комментария нет.</summary>
    public string Comment => Change.Comment;

    public bool HasComment => Change.Comment.Length > 0;

    /// <summary>Строка комментария в списке: «Комментарий: …».</summary>
    public string CommentLine => HasComment ? Loc.T("Changes_Comment", Change.Comment) : string.Empty;
}

/// <summary>
/// Панель «Правки»: блоки с пометкой <c>status</c> (new / changed / deleted) по всему активному проекту. Щелчок открывает топик и ставит курсор в
/// блок. Пока вкладка видна, список обновляется сам — по ходу правок (пометка, отмена, комментарий); при открытии вкладки и после
/// сохранения документа он собирается заново.
/// </summary>
public sealed partial class ChangesViewModel : ObservableObject
{
    private readonly IShellState _shell;
    private readonly IWorkspace _workspace;
    private readonly IDocumentHost _docs;
    private readonly IUiPlatform _platform;
    private List<ChangeItem> _all = new();
    private bool _refreshQueued;
    private bool _visible;

    public ChangesViewModel(ShellContext context, IDocumentHost docs)
    {
        _shell = context.Shell;
        _workspace = context.Workspace;
        _docs = docs;
        _platform = context.Ui.Platform;
        _docs.DocumentSettled += _ => Refresh();
        _docs.ProjectSettled += _ => Refresh();
        // Правка в любом открытом документе: на каждое событие список не собираем — один раз за проход интерфейса.
        _docs.DocumentModified += _ => ScheduleRefresh();
    }

    /// <summary>Панель видна (вкладка «Правки» открыта): только тогда список обновляется по ходу работы.</summary>
    public bool IsVisible
    {
        get => _visible;
        set
        {
            if (_visible == value)
            {
                return;
            }

            _visible = value;
            if (value)
            {
                Refresh(); // пока вкладка была закрыта, правки могли появиться в любом документе
            }
        }
    }

    /// <summary>Обновление по событию правки: сразу или в ближайшем проходе интерфейса (события идут пачкой).</summary>
    private void ScheduleRefresh()
    {
        if (!_visible || _refreshQueued)
        {
            return;
        }

        _refreshQueued = true;
        _platform.Post(() =>
        {
            _refreshQueued = false;
            if (_visible)
            {
                Refresh();
            }
        });
    }

    public ObservableCollection<ChangeItem> Items { get; } = new();

    /// <summary>Варианты фильтра: все, новые, изменённые, удалённые.</summary>
    public IReadOnlyList<string> Filters { get; } = new[] { Loc.T("Changes_FilterAll"), Loc.T("Changes_StatusNew"), Loc.T("Changes_StatusChanged"), Loc.T("Changes_StatusDeleted") };

    [ObservableProperty]
    private int filterIndex;

    [ObservableProperty]
    private string summary = string.Empty;

    [ObservableProperty]
    private ChangeItem? selectedItem;

    partial void OnFilterIndexChanged(int value) => ApplyFilter();

    partial void OnSelectedItemChanged(ChangeItem? value)
    {
        if (value is not null)
        {
            Open(value);
        }
    }

    /// <summary>Собирает правки активного проекта заново.</summary>
    public void Refresh()
    {
        if (_workspace.Project is not { } project)
        {
            _all = new List<ChangeItem>();
            ApplyFilter();
            return;
        }

        // Несохранённые правки открытых документов тоже считаются: они уже в модели, которую читает поиск.
        foreach (var pane in _docs.Panes.Values.ToList())
        {
            pane.CommitPendingEdits();
        }

        _all = ProjectChanges.Find(project).Select(c => new ChangeItem(c)).ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var status = FilterIndex switch { 1 => "new", 2 => "changed", 3 => "deleted", _ => null };
        Items.Clear();
        foreach (var item in _all.Where(i => status is null || i.Status == status))
        {
            Items.Add(item);
        }

        Summary = _all.Count == 0
            ? Loc.T("Changes_NoChanges")
            : Loc.T("Changes_Summary0123", _all.Count, _all.Count(i => i.Status == "new"), _all.Count(i => i.Status == "changed"), _all.Count(i => i.Status == "deleted"));
    }

    /// <summary>Открывает топик правки и ставит курсор в её блок.</summary>
    public void Open(ChangeItem item)
    {
        if (_docs.OpenDocument(item.Change.File.FullPath) is not { } pane)
        {
            return;
        }

        if (ProjectChanges.Resolve(pane.Document, item.Change.Path) is { } node && node.GetAttribute("status") == item.Status)
        {
            pane.FocusNode(node);
            _shell.StatusText = Loc.T("Changes_Opened01", item.Change.File.RelativePath, item.StatusLabel);
        }
        else
        {
            // Документ изменился после сбора списка — пересобираем, чтобы строки снова вели к блокам.
            _shell.StatusText = Loc.T("Changes_ListIsOutdated");
            Refresh();
        }
    }

    // ------------------------------------------------------------ комментарий к правке

    /// <summary>Правка, к которой сейчас пишется комментарий; null — поле внизу панели скрыто.</summary>
    [ObservableProperty]
    private ChangeItem? commentTarget;

    /// <summary>Текст комментария в поле внизу панели.</summary>
    [ObservableProperty]
    private string commentText = string.Empty;

    /// <summary>Поле комментария видно.</summary>
    public bool IsEditingComment => CommentTarget is not null;

    /// <summary>Подпись поля: к какой правке комментарий («&lt;p&gt; · Добавленный абзац…»).</summary>
    public string CommentTitle => CommentTarget is { } item ? Loc.T("Changes_CommentFor", item.Element, item.Text) : string.Empty;

    partial void OnCommentTargetChanged(ChangeItem? value)
    {
        OnPropertyChanged(nameof(IsEditingComment));
        OnPropertyChanged(nameof(CommentTitle));
    }

    /// <summary>Начинает писать комментарий к правке: открывает поле с уже сохранённым текстом (правка открыта, как при щелчке по строке).</summary>
    public void BeginComment(ChangeItem item)
    {
        Open(item); // топик открыт и курсор в блоке — сразу видно пометку, к которой пишется комментарий
        CommentText = item.Comment;
        CommentTarget = item;
    }

    /// <summary>Сохраняет комментарий из поля: пишет <c>tccomment</c> в документ (одним шагом отмены); пустой текст убирает комментарий.</summary>
    [RelayCommand]
    private void SaveComment()
    {
        if (CommentTarget is not { } item)
        {
            return;
        }

        var text = CommentText.Trim();
        if (text == item.Comment)
        {
            CommentTarget = null; // ничего не изменилось
            return;
        }

        if (WriteComment(item, text))
        {
            CommentTarget = null;
        }
    }

    /// <summary>Закрывает поле без записи в документ.</summary>
    [RelayCommand]
    private void CancelComment() => CommentTarget = null;

    /// <summary>Убирает комментарий у правки (из меню строки) — без открытия поля.</summary>
    public void RemoveComment(ChangeItem item) => WriteComment(item, string.Empty);

    /// <summary>
    /// Записывает комментарий правке (пустая строка — снимает): топик открывается, как щелчком по строке, правка ищется по пути,
    /// документ становится несохранённым. false — правка не нашлась (документ изменился, список пересобран).
    /// </summary>
    private bool WriteComment(ChangeItem item, string text)
    {
        if (_docs.OpenDocument(item.Change.File.FullPath) is not { } pane)
        {
            return false;
        }

        if (ProjectChanges.Resolve(pane.Document, item.Change.Path) is not { } node || node.GetAttribute("status") != item.Status)
        {
            _shell.StatusText = Loc.T("Changes_ListIsOutdated");
            Refresh();
            return false;
        }

        pane.PushUndo(Loc.T("Changes_CommentMutation"));
        TrackChanges.SetComment(node, text);
        pane.Document.IsDirty = true;
        pane.Author.RefreshAttributeNotes(node); // пометка над блоком и подсказка показывают комментарий сразу
        _docs.RefreshAllTabTitles();
        _shell.StatusText = text.Length == 0 ? Loc.T("Changes_CommentRemoved") : Loc.T("Changes_CommentSaved");
        Refresh();
        return true;
    }
}
