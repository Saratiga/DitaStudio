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
}
