using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Desktop.Authoring;

public sealed partial class AuthorView
{
    /// <summary>Щелчок по плашке fn: окно открывает ViewModel через команду/подписчика.</summary>
    public event EventHandler<DitaNode>? FootnoteEditRequested;

    /// <summary>Готовит отдельный fn из выделения; ни fn, ни снимок отмены не создаются до Commit.</summary>
    public FootnoteEditSession? PrepareFootnote()
    {
        if (CurrentInsertPoint is { } slot)
        {
            // Черта между блоками: сноска получит новый допустимый текстовый блок ровно в этом
            // слоте (p, cmd шага…) только по «Вставить» — тем же путём, что прочие фразовые элементы.
            FlushPendingEdits();
            var atSlot = DitaNode.Element("fn");
            return new FootnoteEditSession(atSlot, () => CommitNewFootnoteAtSlot(slot, atSlot));
        }

        if (CurrentNode is null || ActiveEditorFor(CurrentNode) is not { } editor)
        {
            return null;
        }

        FlushPendingEdits(); // ввод до открытия окна уже является правкой пользователя, не текстом сноски
        var selection = editor.TextArea.Selection;
        var offset = selection.IsEmpty ? editor.CaretOffset : selection.SurroundingSegment.Offset;
        var length = selection.IsEmpty ? 0 : selection.SurroundingSegment.Length;
        var draft = DitaNode.Element("fn");
        foreach (var node in editor.Content.CopyNodes(offset, offset + length))
        {
            draft.Add(node);
        }

        return new FootnoteEditSession(draft, () => CommitNewFootnote(editor, offset, length, draft));
    }

    /// <summary>Копия детей существующего fn для окна; атрибуты остаются на исходном узле.</summary>
    public FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, fn)))
        {
            return null;
        }

        FlushPendingEdits();
        var draft = DitaNode.Element("fn");
        foreach (var child in fn.Children)
        {
            draft.Add(child.CloneDeep());
        }

        return new FootnoteEditSession(draft, () => CommitFootnoteEdit(fn, draft));
    }

    /// <summary>После записи из окна нижняя область должна перечитать тот же узел, а не остаться со старым Text.</summary>
    public void ReloadFootnote(DitaNode fn)
    {
        RefreshFootnotes();
        if (_editors.TryGetValue(fn, out var editor))
        {
            editor.Reload();
            editor.TextArea.TextView.Redraw();
        }

        foreach (var each in _order)
        {
            each.TextArea.TextView.Redraw();
        }
    }

    private string? CommitNewFootnoteAtSlot(InsertPoint slot, DitaNode draft)
    {
        if (Document is null || CurrentInsertPoint is not { } current || !current.Equals(slot) || !DraftFitsFn(draft))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        return Surface.InsertInlineNode(draft) ? null : Loc.T("Msg_FootnoteNotAllowed");
    }

    private string? CommitNewFootnote(BlockEditor editor, int offset, int length, DitaNode draft)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, editor.Node)))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        var content = editor.Content;
        if (!ContentModelAllows(editor.Node, draft, out var error) ||
            offset < 0 || length < 0 || offset + length > content.Length)
        {
            return error ?? Loc.T("Msg_FootnoteNotAllowed");
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_Insert0", "fn"));
        content.Replace(offset, length, string.Empty);
        content.InsertChip(offset, draft);
        content.WriteBack();
        Modified();
        RebuildAround(editor.Node, editor.Node, offset + 1);
        return null;
    }

    private string? CommitFootnoteEdit(DitaNode original, DitaNode draft)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, original)))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        if (!DraftFitsFn(draft))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_EditFootnote"));
        foreach (var child in original.Children.ToList())
        {
            original.Remove(child);
        }

        foreach (var child in draft.Children)
        {
            original.Add(child.CloneDeep());
        }

        Modified();
        ReloadFootnote(original);
        return null;
    }

    private static bool ContentModelAllows(DitaNode host, DitaNode draft, out string? error)
    {
        error = null;
        if (!DraftFitsFn(draft))
        {
            error = Loc.T("Msg_FootnoteNotAllowed");
            return false;
        }

        var hostDef = DitaCatalog.Default.Get(host.Name);
        if (hostDef is null || !hostDef.IsMixed ||
            !DitaCatalog.Default.CanInsert(host, "fn", DitaCatalog.ChildNames(host).Count))
        {
            error = Loc.T("Msg_FootnoteNotAllowed");
            return false;
        }

        return true;
    }

    private static bool DraftFitsFn(DitaNode draft)
    {
        var def = DitaCatalog.Default.Get(draft.Name);
        return def is not null &&
               def.Automaton.Validate(DitaCatalog.ChildNames(draft), out _, out _);
    }
}
