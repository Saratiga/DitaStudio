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

    private static string FirstKey(string keys) =>
        keys.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? keys;

    /// <summary>Превращает результат диалога в узел <c>keydef</c>; пути файлов пересчитываются относительно карты.</summary>
    private static DitaNode BuildKeydef(string mapPath, KeyCreateResult result)
    {
        string? href = null;
        string? scope = null;
        string? format = null;
        string? keyword = null;
        string? navtitle = null;

        switch (result.Kind)
        {
            case KeyKind.Text:
                keyword = result.Text;
                break;
            case KeyKind.Topic:
                href = RefResolver.MakeRelative(mapPath, result.Href!);
                navtitle = string.IsNullOrWhiteSpace(result.Text) ? null : result.Text;
                break;
            case KeyKind.External:
                href = result.Href;
                scope = "external";
                format = "html";
                keyword = string.IsNullOrWhiteSpace(result.Text) ? null : result.Text;
                break;
            case KeyKind.Image:
                href = RefResolver.MakeRelative(mapPath, result.Href!);
                format = ImageFormatOf(result.Href!);
                break;
            case KeyKind.Glossary:
                href = RefResolver.MakeRelative(mapPath, result.Href!);
                break;
        }

        return KeyDefinition.CreateKeydef(result.Keys, href, scope, format, keyword, navtitle);
    }

    private static string? ImageFormatOf(string href)
    {
        var ext = Path.GetExtension(href).TrimStart('.').ToLowerInvariant();
        return ext is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp" ? ext : null;
    }
}
