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

        var keydef = BuildKeydef(ownerMap, result);
        pane.PushUndo(Loc.T("Msg_AddKey"));

        var target = SelectedNode?.Item.Node ?? pane.Document.Root;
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

    /// <summary>Изменить существующий ключ: тот же диалог, но с текущими значениями; узел заменяется в его карте.</summary>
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
        pane.PushUndo(Loc.T("Msg_EditKey"));

        var replacement = KeyDefinition.CreateKeydef(result.Kind, result.Keys, result.Href, result.Text, key.SourceMap,
            result.Description);
        var parent = key.Source.Parent;
        var index = key.Source.IndexInParent;
        key.Source.RemoveSelf();
        parent.Insert(index, replacement);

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
