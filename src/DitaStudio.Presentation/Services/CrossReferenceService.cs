using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.ViewModels;

namespace DitaStudio.Presentation.Services;

/// <summary>
/// Строит xref по выбору окна «Перекрёстная ссылка» для основного редактора и черновика сноски.
/// Немедленный Create сохраняет прежнее поведение; BeginTransaction откладывает id цели и запись
/// закрытого файла до ApplyPending, чтобы отмена окна сноски ничего не меняла.
/// </summary>
public sealed class CrossReferenceService
{
    private readonly DitaProject _project;
    private readonly IDocumentHost _docs;
    private readonly Action<string> _setStatus;

    public CrossReferenceService(DitaProject project, IDocumentHost docs, Action<string> setStatus)
    {
        _project = project;
        _docs = docs;
        _setStatus = setStatus;
    }

    public DitaDocument? DocumentFor(string path) =>
        _docs.Panes.TryGetValue(Path.GetFullPath(path), out var open) ? open.Document : _project.TryGetDocument(path);

    public CrossReferenceTransaction BeginTransaction() => new(this);

    /// <summary>Прежний немедленный путь: создать xref и сразу применить изменения цели.</summary>
    public DitaNode? Create(string sourceFile, CrossReferenceChoice choice)
    {
        var tx = BeginTransaction();
        var xref = tx.Create(sourceFile, choice);
        if (xref is not null)
        {
            tx.ApplyPending();
        }

        return xref;
    }

    internal DitaNode? Build(string sourceFile, CrossReferenceChoice choice, CrossReferenceTransaction tx)
    {
        if (choice.IsExternal)
        {
            if (XrefTargets.ExternalHref(choice.ExternalAddress) is not { } link)
            {
                return null;
            }

            var external = DitaNode.Element("xref");
            external.SetAttribute("href", link.Href);
            external.SetAttribute("scope", "external");
            external.SetAttribute("format", link.Format);
            if (!string.IsNullOrWhiteSpace(choice.Text))
            {
                external.SetText(choice.Text.Trim());
            }

            tx.Defer(() => _setStatus(Loc.T("Xref_ExternalInserted", link.Href)));
            return external;
        }

        if (choice.Target is null || DocumentFor(choice.FilePath) is not { } targetDocument)
        {
            return null;
        }

        var target = choice.Target;
        var hasId = !string.IsNullOrEmpty(target.Node.GetAttribute("id"));
        var allocated = false;
        var id = hasId ? target.Node.GetAttribute("id")! : tx.ReserveId(targetDocument, target, out allocated);
        var xref = DitaNode.Element("xref");
        xref.SetAttribute("href", XrefTargets.Href(sourceFile, choice.FilePath, target, id));
        xref.SetAttribute("format", "dita");
        if (CrossReferenceLabels.ClassOf(choice.Form) is { } formClass)
        {
            xref.SetAttribute("outputclass", formClass);
        }

        if (!string.IsNullOrWhiteSpace(choice.Text))
        {
            xref.SetText(choice.Text.Trim());
        }

        if (allocated)
        {
            tx.Defer(() =>
            {
                target.Node.SetAttribute("id", id);
                targetDocument.IsDirty = true;
                if (_docs.Panes.TryGetValue(Path.GetFullPath(choice.FilePath), out var targetPane))
                {
                    targetPane.Author.RefreshAttributeNotes(target.Node);
                }
                else
                {
                    targetDocument.Save(); // штатная атомарная запись DitaDocument
                }

                _setStatus(Loc.T("Msg_XrefTargetIdAdded", id, Path.GetFileName(choice.FilePath)));
            });
        }

        return xref;
    }
}

/// <summary>
/// Отложенные изменения целей (новые id и запись закрытых документов) для одного окна сноски.
/// Резервы уникальны внутри документа и внутри транзакции; ApplyPending идемпотентно очищает очередь.
/// </summary>
public sealed class CrossReferenceTransaction
{
    private readonly CrossReferenceService _service;
    private readonly List<Action> _pending = new();
    private readonly Dictionary<DitaNode, string> _allocated = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DitaDocument, HashSet<string>> _reserved = new(ReferenceEqualityComparer.Instance);

    internal CrossReferenceTransaction(CrossReferenceService service) => _service = service;

    public DitaDocument? DocumentFor(string path) => _service.DocumentFor(path);

    public DitaNode? Create(string sourceFile, CrossReferenceChoice choice) => _service.Build(sourceFile, choice, this);

    internal void Defer(Action action) => _pending.Add(action);

    internal string ReserveId(DitaDocument document, XrefTarget target, out bool added)
    {
        if (_allocated.TryGetValue(target.Node, out var existing))
        {
            added = false;
            return existing;
        }

        if (!_reserved.TryGetValue(document, out var used))
        {
            used = new HashSet<string>(
                document.Root.DescendantsAndSelf().Select(n => n.GetAttribute("id"))
                    .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!),
                StringComparer.Ordinal);
            _reserved[document] = used;
        }

        var prefix = XrefTargets.IdPrefix(target.Kind);
        for (var n = 1; ; n++)
        {
            var candidate = prefix + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!used.Add(candidate))
            {
                continue;
            }

            _allocated[target.Node] = candidate;
            added = true;
            return candidate;
        }
    }

    /// <summary>Применить накопленные id/сохранения; без Create или после отмены очередь пуста.</summary>
    public void ApplyPending()
    {
        var actions = _pending.ToList();
        _pending.Clear();
        foreach (var action in actions)
        {
            action();
        }
    }
}
