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

        var ownerMap = SelectedNode?.Item.MapPath ?? map.FullPath;
        var pane = OpenMapPane(mapPath: ownerMap);
        if (pane is null)
        {
            return;
        }

        // Недописанный исходник не разобрался — не открываем диалог и не меняем старую модель,
        // иначе ReloadViews перезапишет несохранённый текст пользователя.
        if (pane.CommitPendingEdits() is { } error)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_DialogTitle"), error);
            return;
        }

        project.RebuildKeySpace();
        var result = await _ui.Dialogs.CreateKeyAsync(project);
        if (result is null)
        {
            return;
        }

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
        if (project is null)
        {
            return;
        }

        var pane = OpenMapPane(mapPath: key.SourceMap);
        if (pane is null)
        {
            return;
        }

        // Диалог должен получить актуальные поля keydef после несохранённой правки исходника,
        // а не устаревший снимок дерева. Ошибка разбора исходника тоже отсекается до диалога.
        if (pane.CommitPendingEdits() is { } error)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_EditTitle"), error);
            return;
        }

        project.RebuildKeySpace();
        if (!project.Keys.TryGetValue(key.Key, out var current))
        {
            _shell.StatusText = Loc.T("Msg_KeyNotFoundInProjectMaps", key.Key);
            return;
        }

        if (current.Source.Name != "keydef")
        {
            _shell.StatusText = Loc.T("Msg_KeyNotAKeydef");
            return;
        }

        var result = await _ui.Dialogs.CreateKeyAsync(project, current);
        if (result is null)
        {
            return;
        }

        // Пока диалог был открыт, ключ могли переименовать/удалить или заменить tree в исходнике.
        // Повторно переносим отложенный ввод, разрешаем keydef заново и лишь затем проверяем конфликт.
        if (pane.CommitPendingEdits() is { } dialogError)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_EditTitle"), dialogError);
            return;
        }

        project.RebuildKeySpace();
        if (!project.Keys.TryGetValue(key.Key, out current))
        {
            _shell.StatusText = Loc.T("Msg_KeyNotFoundInProjectMaps", key.Key);
            return;
        }

        if (current.Source.Name != "keydef")
        {
            _shell.StatusText = Loc.T("Msg_KeyNotAKeydef");
            return;
        }

        if (KeyDefinitionEditor.FindConflict(project, result.Keys, current.Source, current.Key) is not null)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_EditTitle"), Loc.T("Key_NameTaken", result.Keys));
            return;
        }

        pane.PushUndo(Loc.T("Msg_EditKey"));

        KeyDefinitionEditor.ApplyDialogEdit(current, result.Keys, result.Kind, result.Href, result.Text, result.Description);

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

        // Перестройка keyspace (например, при закрытии вкладки с отказом от правок) заменяет
        // объекты KeyDefinition. Для плана, подсчёта ссылок и подтверждения нужен keydef из
        // актуального индекса, а не сохранённый вызывающим кодом прежний снимок.
        project.RebuildKeySpace();
        if (!project.Keys.TryGetValue(key.Key, out var current))
        {
            _shell.StatusText = Loc.T("Msg_KeyNotFoundInProjectMaps", key.Key);
            return;
        }

        key = current;

        if (!await RejectDirtyClosedMapsAsync(project))
        {
            return;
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
        var closedDocuments = new List<DitaDocument>();
        foreach (var document in plan.Owners.Select(owner => owner.Document).Distinct().ToList())
        {
            var pane = _documents.Panes.Values.FirstOrDefault(candidate => ReferenceEquals(candidate.Document, document));
            if (pane is not null)
            {
                openPanes[document] = pane;
            }
            else
            {
                closedDocuments.Add(document);
            }
        }

        // Сначала сохраняем закрытые карты. Если хоть одна не записалась, возвращаем к снимкам
        // все уже применённые изменения (в памяти и на диске) и не трогаем открытые карты:
        // удаление атомарно для проекта — либо ключ удалён везде, либо нигде.
        if (closedDocuments.Count > 0)
        {
            var snapshots = closedDocuments.ToDictionary(document => document,
                document => new KeyDeleteSnapshot(document.ToXmlString(), document.IsDirty));
            var closedPlan = new KeyDeletionPlan(plan.Key,
                plan.Owners.Where(owner => !openPanes.ContainsKey(owner.Document)).ToList());
            var closedResult = KeyDeletion.Apply(closedPlan);
            var saved = new List<DitaDocument>();
            foreach (var document in closedResult.ChangedDocuments)
            {
                try
                {
                    document.Save(document.FilePath!);
                    saved.Add(document);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Сначала возвращаем модели всех закрытых документов (включая несохранённые
                    // после упавшего и уже записанные), затем переписываем на диск сохранённые.
                    foreach (var changed in closedResult.ChangedDocuments)
                    {
                        RestoreKeyDeleteSnapshot(changed, snapshots[changed]);
                    }

                    var rollbackErrors = new List<string>();
                    foreach (var written in saved)
                    {
                        try
                        {
                            written.Save(written.FilePath!);
                            written.IsDirty = snapshots[written].IsDirty;
                        }
                        catch (Exception rollbackEx) when (rollbackEx is IOException or UnauthorizedAccessException)
                        {
                            rollbackErrors.Add($"{Path.GetFileName(written.FilePath)}: {rollbackEx.Message}");
                        }
                    }

                    project.RebuildKeySpace();
                    _documents.RefreshAllTabTitles();
                    _workspace.NotifyKeysChanged();
                    RebuildTree();
                    _shell.StatusText = Loc.T("Msg_DeleteKeyFailed", key.Key, ex.Message);
                    var message = rollbackErrors.Count == 0
                        ? ex.Message
                        : ex.Message + Environment.NewLine + string.Join(Environment.NewLine, rollbackErrors);
                    await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"), message);
                    return;
                }
            }
        }

        // Закрытые карты уже на диске; открытые получают один шаг отмены на карту и остаются
        // несохранёнными — теперь уже без риска частичного удаления.
        if (openPanes.Count > 0)
        {
            var openPlan = new KeyDeletionPlan(plan.Key, plan.Owners.Where(owner => openPanes.ContainsKey(owner.Document)).ToList());
            foreach (var pane in openPanes.Values)
            {
                pane.PushUndo(Loc.T("Msg_DeleteKey"));
            }

            foreach (var document in KeyDeletion.Apply(openPlan).ChangedDocuments)
            {
                document.IsDirty = true;
                openPanes[document].ReloadViews();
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

    /// <summary>XML документа и признак несохранённости до начала удаления — для отката.</summary>
    private sealed record KeyDeleteSnapshot(string Xml, bool IsDirty);

    /// <summary>
    /// У закрытой карты могут остаться законные несохранённые правки (например, «Заменить всё»
    /// меняет модель без вкладки). Отказ от правок при закрытии вкладки уже перечитал или сбросил
    /// кэш, поэтому всё, что осталось dirty без открытой вкладки, молча перечитывать нельзя:
    /// удаление отказывается работать до сохранения таких карт.
    /// </summary>
    private async Task<bool> RejectDirtyClosedMapsAsync(DitaProject project)
    {
        var dirty = new List<string>();
        foreach (var file in project.Maps.ToList())
        {
            var document = project.TryGetDocument(file.FullPath);
            if (document is null || !document.IsDirty)
            {
                continue;
            }

            if (_documents.Panes.Values.Any(pane => ReferenceEquals(pane.Document, document)))
            {
                continue;
            }

            dirty.Add(file.RelativePath);
        }

        if (dirty.Count == 0)
        {
            return true;
        }

        await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"),
            Loc.T("Msg_DeleteKeyDirtyClosedMaps", string.Join(", ", dirty)));
        return false;
    }

    /// <summary>Возвращает документ к снимку до удаления: дерево, DOCTYPE и признак несохранённости.</summary>
    private static void RestoreKeyDeleteSnapshot(DitaDocument document, KeyDeleteSnapshot snapshot)
    {
        var parsed = DitaDocument.Parse(snapshot.Xml);
        document.Root = parsed.Root;
        document.DoctypeName = parsed.DoctypeName;
        document.DoctypePublicId = parsed.DoctypePublicId;
        document.DoctypeSystemId = parsed.DoctypeSystemId;
        document.IsDirty = snapshot.IsDirty;
    }
}
