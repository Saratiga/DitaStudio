using CommunityToolkit.Mvvm.Input;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Presentation.ViewModels;

public partial class InsertViewModel
{
    /// <summary>«Сноска»: черновик в памяти → окно → один Commit только по «Вставить».</summary>
    [RelayCommand]
    private async Task InsertFootnote()
    {
        var pane = _docs.Current;
        if (pane is null)
        {
            return;
        }

        pane.Mode = EditorMode.Author;
        var session = pane.Author.PrepareFootnote();
        if (session is null)
        {
            _shell.StatusText = Loc.T("Msg_PutCursorForFootnote");
            return;
        }

        await RunFootnoteAsync(pane, session);
    }

    /// <summary>Щелчок по существующей плашке fn открывает то же окно копией детей.</summary>
    public async Task EditFootnoteAsync(DitaNode fn)
    {
        var pane = _docs.Current;
        if (pane is null)
        {
            return;
        }

        var session = pane.Author.PrepareFootnoteEdit(fn);
        if (session is not null)
        {
            await RunFootnoteAsync(pane, session);
        }
    }

    private async Task RunFootnoteAsync(IDocumentView pane, FootnoteEditSession session)
    {
        var project = _workspace.Project;
        var file = pane.FilePath;
        CrossReferenceTransaction? xrefs = project is not null && file is not null
            ? new CrossReferenceService(project, _docs, text => _shell.StatusText = text).BeginTransaction()
            : null;
        var request = new FootnoteDialogRequest(session, project, file, xrefs);
        if (!await _ui.Dialogs.EditFootnoteAsync(request))
        {
            return;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshOutline?.Invoke();
        _shell.StatusText = Loc.T("Msg_Inserted0", "fn");
    }
}
