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
            return new FootnoteEditSession(
                atSlot,
                () => CommitNewFootnoteAtSlot(slot, atSlot),
                () => ValidateNewFootnoteAtSlot(slot, atSlot));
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

        return new FootnoteEditSession(
            draft,
            () => CommitNewFootnote(editor, offset, length, draft),
            () => ValidateNewFootnote(editor, offset, length, draft));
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

        return new FootnoteEditSession(
            draft,
            () => CommitFootnoteEdit(fn, draft),
            () => ValidateFootnoteEdit(fn, draft));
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
        var error = ValidateNewFootnoteAtSlot(slot, draft);
        if (error is not null)
        {
            return error;
        }

        return Surface.InsertInlineNode(draft) ? null : Loc.T("Msg_FootnoteNotAllowed");
    }

    private string? ValidateNewFootnoteAtSlot(InsertPoint slot, DitaNode draft)
    {
        if (Document is null || CurrentInsertPoint is not { } current || !current.Equals(slot) ||
            !DraftFitsFn(draft) || !Surface.CanInsertInlineAtInsertPoint(draft.Name))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        return null;
    }

    private string? CommitNewFootnote(BlockEditor editor, int offset, int length, DitaNode draft)
    {
        var error = ValidateNewFootnote(editor, offset, length, draft);
        if (error is not null)
        {
            return error;
        }

        var content = editor.Content;
        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_Insert0", "fn"));
        content.Replace(offset, length, string.Empty);
        content.InsertChip(offset, draft);
        content.WriteBack();
        Modified();
        RebuildAround(editor.Node, editor.Node, offset + 1);
        return null;
    }

    private string? ValidateNewFootnote(BlockEditor editor, int offset, int length, DitaNode draft)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, editor.Node)))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        var content = editor.Content;
        if (offset < 0 || length < 0 || offset + length > content.Length ||
            !ContentModelAllows(content, offset, length, draft))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        return null;
    }

    private string? CommitFootnoteEdit(DitaNode original, DitaNode draft)
    {
        var error = ValidateFootnoteEdit(original, draft);
        if (error is not null)
        {
            return error;
        }

        if (SameChildren(original, draft))
        {
            return null; // «Вставить» без правок — не повод помечать документ и плодить отмену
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

    private static bool SameChildren(DitaNode left, DitaNode right)
    {
        if (left.Children.Count != right.Children.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Children.Count; i++)
        {
            if (XmlSerializer.ToXml(left.Children[i]) != XmlSerializer.ToXml(right.Children[i]))
            {
                return false;
            }
        }

        return true;
    }

    private string? ValidateFootnoteEdit(DitaNode original, DitaNode draft)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, original)) ||
            !DraftFitsFn(draft))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        return null;
    }

    /// <summary>
    /// Проверяет контент-модель будущего дерева в точке курсора: фразовые предки внутри абзаца
    /// (keyword, tm, synph…) могут не допускать fn, хотя сам абзац его разрешает. Пробная замена
    /// и вставка идут в отдельной копии участка, исходный черновик и документ не меняются.
    /// </summary>
    private static bool ContentModelAllows(InlineContent content, int offset, int length, DitaNode draft)
    {
        if (DitaCatalog.Default.Get(content.Node.Name) is not { IsMixed: true } || !DraftFitsFn(draft))
        {
            return false;
        }

        var afterIndex = content.After is null ? -1 : content.Node.IndexOf(content.After);
        var beforeIndex = content.Before is null ? -1 : content.Node.IndexOf(content.Before);
        if (content.After is not null && afterIndex < 0 || content.Before is not null && beforeIndex < 0)
        {
            return false;
        }

        var host = content.Node.CloneDeep();
        var probe = InlineContent.Segment(
            host,
            afterIndex >= 0 ? host.Children[afterIndex] : null,
            beforeIndex >= 0 ? host.Children[beforeIndex] : null);
        probe.Replace(offset, length, string.Empty);
        probe.InsertChip(offset, draft.CloneDeep());
        probe.WriteBack();
        return IsValidTree(host);
    }

    private static bool IsValidTree(DitaNode node)
    {
        if (node.Kind != NodeKind.Element)
        {
            return true;
        }

        if (DitaCatalog.Default.Get(node.Name) is not { } def ||
            !def.Automaton.Validate(DitaCatalog.ChildNames(node), out _, out _))
        {
            return false;
        }

        return node.ElementChildren().All(IsValidTree);
    }

    private static bool DraftFitsFn(DitaNode draft)
    {
        var def = DitaCatalog.Default.Get(draft.Name);
        return draft.Name == "fn" && def is not null &&
               def.Automaton.Validate(DitaCatalog.ChildNames(draft), out _, out _);
    }
}
