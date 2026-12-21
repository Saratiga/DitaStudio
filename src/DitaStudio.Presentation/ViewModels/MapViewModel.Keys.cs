using CommunityToolkit.Mvvm.Input;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Localization;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Presentation.ViewModels;

// Создание ключей (keydef) из интерфейса — без правки XML карты.
public partial class MapViewModel
{
    /// <summary>
    /// «Создать ключ»: окно с именем, типом и значением, затем <c>keydef</c> записывается в карту
    /// (выбранную на вкладке «Карта», после выбранной строки или в конец). Ключи перестраиваются
    /// сразу — новый ключ виден на вкладке «Ключи» ещё до сохранения карты.
    /// </summary>
    [RelayCommand]
    private async Task AddKeydef()
    {
        var project = _workspace.Project;
        if (project is null || SelectedMap is not { } map)
        {
            _shell.StatusText = Loc.T("Msg_OpenAProjectAndSelectAMap");
            return;
        }

        var result = await _ui.Dialogs.CreateKeyAsync(project);
        if (result is null)
        {
            return;
        }

        var ownerMap = SelectedNode?.Item.MapPath ?? map.FullPath;
        var pane = OpenMapPane(mapPath: ownerMap);
        if (pane is null)
        {
            return;
        }

        pane.CommitPendingEdits();
        project.RebuildKeySpace();

        var selected = SelectedNode?.Item.Node;
        // Несохранённая правка исходника могла заменить дерево модели — старый выбранный узел уже не в документе.
        var target = selected is not null && pane.Document.Root.DescendantsAndSelf().Contains(selected)
            ? selected
            : pane.Document.Root;
        var insertionParent = IsMapRoot(target, pane) ? target : target.Parent ?? target;
        if (KeyDefinitionEditor.FindConflict(project, result.Keys, insertionParent: insertionParent) is not null)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_DialogTitle"), Loc.T("Key_AlreadyExists", result.Keys));
            return;
        }

        var keydef = BuildKeydef(ownerMap, result);
        pane.PushUndo(Loc.T("Msg_AddKey"));

        if (IsMapRoot(target, pane))
        {
            target.Add(keydef);
        }
        else
        {
            target.Parent?.Insert(target.IndexInParent + 1, keydef);
        }

        AfterMapEdit(pane);
        project.RebuildKeySpace();
        _workspace.NotifyKeysChanged();

        Select(keydef, reveal: true);
        _shell.StatusText = Loc.T("Msg_Key0CreatedIn1", FirstKey(result.Keys), Path.GetFileName(ownerMap));
    }

    /// <summary>Изменить существующий ключ: тот же диалог, но с текущими значениями; меняется тот же keydef,
    /// его выбранный токен keys и поля, остальные имена и данные узла сохраняются.</summary>
    public async Task EditKeydefAsync(KeyDefinition key)
    {
        var project = _workspace.Project;
        if (project is null || key.Source.Parent is null)
        {
            return;
        }

        if (key.Source.Name != "keydef")
        {
            _shell.StatusText = Loc.T("Msg_KeyNotAKeydef");
            return;
        }

        var result = await _ui.Dialogs.CreateKeyAsync(project, key);
        if (result is null)
        {
            return;
        }

        var pane = OpenMapPane(mapPath: key.SourceMap);
        if (pane is null)
        {
            return;
        }

        pane.CommitPendingEdits();
        project.RebuildKeySpace();
        if (project.Keys.TryGetValue(key.Key, out var current) && !ReferenceEquals(current.Source, key.Source))
        {
            // Несохранённая правка исходника могла заменить дерево модели — правим актуальный keydef.
            key = current;
            if (key.Source.Name != "keydef")
            {
                _shell.StatusText = Loc.T("Msg_KeyNotAKeydef");
                return;
            }
        }

        if (KeyDefinitionEditor.FindConflict(project, result.Keys, key.Source, key.Key) is not null)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_EditTitle"), Loc.T("Key_NameTaken", result.Keys));
            return;
        }

        pane.PushUndo(Loc.T("Msg_EditKey"));

        KeyDefinitionEditor.ApplyDialogEdit(key, result.Keys, result.Kind, result.Href, result.Text, result.Description);

        AfterMapEdit(pane);
        project.RebuildKeySpace();
        _workspace.NotifyKeysChanged();
        _shell.StatusText = Loc.T("Msg_Key0Updated", FirstKey(result.Keys));
    }

    private static string FirstKey(string keys) =>
        keys.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? keys;

    /// <summary>Превращает результат диалога в узел <c>keydef</c>; пути файлов пересчитываются относительно карты в ядре.</summary>
    private static DitaNode BuildKeydef(string mapPath, KeyCreateResult result) =>
        KeyDefinition.CreateKeydef(result.Kind, result.Keys, result.Href, result.Text, mapPath, result.Description);

    /// <summary>
    /// Удаляет выбранное имя из всех карт текущего проекта. Подключённые источники не правятся;
    /// ссылки не переписываются. Открытые карты получают шаг отмены и остаются несохранёнными,
    /// закрытые пишутся сразу. Индекс ключей перечитывается без сохранения.
    /// </summary>
    public async Task DeleteKeyAsync(KeyDefinition key)
    {
        var project = _workspace.Project;
        if (project is null)
        {
            return;
        }

        if (!KeyDefinitionEditor.IsInProject(project, key.SourceMap))
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"),
                Loc.T("Msg_KeyDefinedInConnectedProject", key.Key, key.SourceMap));
            return;
        }

        foreach (var pane in _documents.Panes.Values.ToList())
        {
            if (pane.FilePath is { } path && KeyDefinitionEditor.IsInProject(project, path))
            {
                // Недописанный исходник не разобрался — не удаляем ключи из старой модели,
                // иначе ReloadViews перезапишет несохранённый текст пользователя.
                if (pane.CommitPendingEdits() is { } error)
                {
                    await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"), error);
                    return;
                }
            }
        }

        var plan = KeyDeletion.Plan(project, key.Key);
        if (plan.Owners.Count == 0)
        {
            _shell.StatusText = Loc.T("Msg_KeyNotFoundInProjectMaps", key.Key);
            return;
        }

        var usage = KeyReferenceCounter.Count(project, key);
        var maps = plan.Owners.Select(owner => owner.Document).Distinct().Count();
        var confirmed = await _ui.Dialogs.ConfirmAsync(Loc.T("Msg_DeleteKey"),
            Loc.T("Msg_DeleteKeyConfirm", key.Key, maps, usage.Total, usage.KeyRefCount, usage.ConKeyRefCount));
        if (!confirmed)
        {
            return;
        }

        // Пока пользователь читал подтверждение, карты могли измениться (например, правка модели
        // без перестройки keyspace): применяем только свежий снимок владельцев.
        plan = KeyDeletion.Plan(project, key.Key);
        if (plan.Owners.Count == 0)
        {
            _shell.StatusText = Loc.T("Msg_KeyNotFoundInProjectMaps", key.Key);
            return;
        }

        var openPanes = new Dictionary<DitaDocument, IDocumentView>();
        foreach (var document in plan.Owners.Select(owner => owner.Document).Distinct().ToList())
        {
            var pane = _documents.Panes.Values.FirstOrDefault(candidate => ReferenceEquals(candidate.Document, document));
            if (pane is null)
            {
                continue;
            }

            pane.PushUndo(Loc.T("Msg_DeleteKey"));
            openPanes[document] = pane;
        }

        var result = KeyDeletion.Apply(plan);
        foreach (var document in result.ChangedDocuments)
        {
            if (openPanes.TryGetValue(document, out var pane))
            {
                document.IsDirty = true;
                pane.ReloadViews();
            }
            else if (document.FilePath is { } path)
            {
                try
                {
                    document.Save(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"), ex.Message);
                }
            }
        }

        project.RebuildKeySpace();
        _documents.RefreshAllTabTitles();
        _workspace.NotifyKeysChanged();
        RebuildTree();
        var remaining = project.ResolveKey(key.Key);
        _shell.StatusText = remaining is not null
            ? Loc.T("Msg_Key0StillDefinedIn1", key.Key, remaining.SourceMap)
            : Loc.T("Msg_Key0Deleted", key.Key);
    }
}
