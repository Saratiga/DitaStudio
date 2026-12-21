using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;
using DitaStudio.Core.Localization;

namespace DitaStudio.Core.Project;

/// <summary>Разобранная ссылка DITA: путь к файлу, идентификатор топика и элемента.</summary>
public readonly struct DitaReference
{
    public DitaReference(string? path, string? topicId, string? elementId, string raw)
    {
        Path = path;
        TopicId = topicId;
        ElementId = elementId;
        Raw = raw;
    }

    public string? Path { get; }

    public string? TopicId { get; }

    public string? ElementId { get; }

    public string Raw { get; }

    public bool IsLocalFragment => Path is null && TopicId is not null;

    public override string ToString() => Raw;
}

/// <summary>
/// Разрешение ссылок: href, conref, conkeyref, keyref. Работает по правилам DITA:
/// «файл#идентификатор_топика/идентификатор_элемента».
/// </summary>
public static class RefResolver
{
    public static bool IsExternal(string href) =>
        href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);

    public static DitaReference Parse(string baseFile, string href)
    {
        var raw = href;
        string? filePart = href;
        string? fragment = null;

        var hash = href.IndexOf('#');
        if (hash >= 0)
        {
            filePart = hash == 0 ? null : href[..hash];
            fragment = href[(hash + 1)..];
        }

        string? topicId = null;
        string? elementId = null;
        if (!string.IsNullOrEmpty(fragment))
        {
            var slash = fragment!.IndexOf('/');
            if (slash >= 0)
            {
                topicId = fragment[..slash];
                elementId = fragment[(slash + 1)..];
            }
            else
            {
                topicId = fragment;
            }
        }

        string? resolved = null;
        if (!string.IsNullOrEmpty(filePart) && !IsExternal(filePart!))
        {
            resolved = ResolvePath(baseFile, filePart!);
        }

        return new DitaReference(resolved, topicId, elementId, raw);
    }

    /// <summary>Абсолютный путь к цели относительно файла-источника.</summary>
    public static string? ResolvePath(string baseFile, string href)
    {
        if (string.IsNullOrWhiteSpace(href) || IsExternal(href))
        {
            return null;
        }

        var filePart = href;
        var hash = href.IndexOf('#');
        if (hash >= 0)
        {
            if (hash == 0)
            {
                return System.IO.Path.GetFullPath(baseFile);
            }

            filePart = href[..hash];
        }

        filePart = Uri.UnescapeDataString(filePart);

        try
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(baseFile));
            return dir is null
                ? System.IO.Path.GetFullPath(filePart)
                : System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, filePart));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Относительная ссылка от одного файла к другому (в стиле href).</summary>
    public static string MakeRelative(string fromFile, string toFile)
    {
        var fromDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(fromFile)) ?? string.Empty;
        var relative = System.IO.Path.GetRelativePath(fromDir, System.IO.Path.GetFullPath(toFile));
        return relative.Replace('\\', '/');
    }

    // ------------------------------------------------------------ поиск цели

    /// <summary>Находит элемент по разобранной ссылке.</summary>
    public static DitaNode? FindTarget(DitaProject project, DitaDocument sourceDoc, DitaReference reference)
    {
        DitaDocument? doc;
        if (reference.Path is null)
        {
            doc = sourceDoc;
        }
        else
        {
            if (!File.Exists(reference.Path))
            {
                return null;
            }

            doc = project.TryGetDocument(reference.Path);
        }

        if (doc is null)
        {
            return null;
        }

        if (reference.TopicId is null)
        {
            return doc.Root;
        }

        var topic = FindById(doc.Root, reference.TopicId);
        if (topic is null)
        {
            return null;
        }

        if (reference.ElementId is null)
        {
            return topic;
        }

        return FindById(topic, reference.ElementId);
    }

    public static DitaNode? FindById(DitaNode scope, string id)
    {
        foreach (var node in scope.DescendantsAndSelf())
        {
            if (node.Kind == NodeKind.Element && node.GetAttribute("id") == id)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>Разрешает conref / conkeyref в исходный элемент.</summary>
    public static DitaNode? ResolveConref(DitaProject project, DitaDocument sourceDoc, DitaNode node) =>
        ResolveConrefTarget(project, sourceDoc, node, out _);

    /// <summary>
    /// Разрешает conref / conkeyref и сообщает документ, из которого взят элемент:
    /// он нужен, чтобы пересчитать относительные пути изображений при раскрытии.
    /// </summary>
    public static DitaNode? ResolveConrefTarget(
        DitaProject project, DitaDocument sourceDoc, DitaNode node, out DitaDocument? targetDoc)
    {
        targetDoc = null;
        var conref = node.GetAttribute("conref");
        if (!string.IsNullOrWhiteSpace(conref))
        {
            var reference = Parse(sourceDoc.FilePath ?? project.RootPath, conref!);
            if (reference.Path is null)
            {
                targetDoc = sourceDoc;
                return FindTarget(project, sourceDoc, reference);
            }

            if (!File.Exists(reference.Path))
            {
                return null;
            }

            targetDoc = project.TryGetDocument(reference.Path);
            if (targetDoc is null)
            {
                return null;
            }

            return FindTarget(project, sourceDoc, reference);
        }

        var conkeyref = node.GetAttribute("conkeyref");
        if (string.IsNullOrWhiteSpace(conkeyref))
        {
            return null;
        }

        var parts = conkeyref!.Split('/', 2);
        var keyDef = project.ResolveKey(parts[0]);
        if (keyDef?.ResolvedPath is null || !File.Exists(keyDef.ResolvedPath))
        {
            return null;
        }

        targetDoc = project.TryGetDocument(keyDef.ResolvedPath);
        if (targetDoc is null)
        {
            return null;
        }

        if (parts.Length == 1)
        {
            return targetDoc.Root;
        }

        return FindById(targetDoc.Root, parts[1]);
    }

    /// <summary>
    /// Возвращает копию документа с раскрытыми conref/conkeyref — используется при публикации.
    /// </summary>
    public static DitaDocument ExpandConrefs(DitaProject project, DitaDocument document, int depth = 0)
    {
        var clone = new DitaDocument(document.Root.CloneDeep())
        {
            FilePath = document.FilePath,
            DoctypeName = document.DoctypeName,
            DoctypePublicId = document.DoctypePublicId,
            DoctypeSystemId = document.DoctypeSystemId
        };

        ExpandIn(project, document, clone.Root, clone, depth);
        return clone;
    }

    private static void ExpandIn(DitaProject project, DitaDocument sourceDoc, DitaNode node,
        DitaDocument recipient, int depth)
    {
        if (depth > 12)
        {
            return;
        }

        foreach (var child in node.Children.ToList())
        {
            if (child.Kind != NodeKind.Element)
            {
                continue;
            }

            if (child.HasAttribute("conref") || child.HasAttribute("conkeyref"))
            {
                var target = ResolveConrefTarget(project, sourceDoc, child, out var targetDoc);
                if (target is not null)
                {
                    var replacement = target.CloneDeep();
                    replacement.RemoveAttribute("id");

                    // Сначала пересчитываем пути заимствованных картинок от targetDoc к получателю:
                    // локальные атрибуты ниже уже написаны относительно документа-получателя.
                    if (targetDoc?.FilePath is { } from)
                    {
                        RebaseImages(replacement, from, recipient.FilePath, project.RootPath);
                    }

                    // Атрибуты локального элемента имеют приоритет над заимствованными.
                    foreach (var attr in child.Attributes)
                    {
                        if (attr.Name is "conref" or "conkeyref" or "conrefend" or "conaction")
                        {
                            continue;
                        }

                        replacement.SetAttribute(attr.Name, attr.Value);
                    }

                    child.ReplaceWith(replacement);
                    ExpandIn(project, targetDoc ?? sourceDoc, replacement, recipient, depth + 1);
                    continue;
                }
            }

            ExpandIn(project, sourceDoc, child, recipient, depth);
        }
    }

    /// <summary>
    /// Пересчитывает href картинок заимствованного фрагмента от документа-источника к получателю.
    /// Вызывается для ещё не раскрытых вложенных conref — их картинки пересчитает свой вызов.
    /// </summary>
    private static void RebaseImages(DitaNode replacement, string from, string? to, string root)
    {
        if (to is null || Path.GetFullPath(from).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var image in replacement.DescendantsAndSelf().Where(n => n.Name == "image"))
        {
            if (image.GetAttribute("href") is { Length: > 0 } href)
            {
                image.SetAttribute("href", ImagePaths.Rebase(href, from, to, root));
            }
        }
    }

    // ---------------------------------------------------------- проверка ссылок

    public static IReadOnlyList<ValidationIssue> ValidateReferences(DitaProject project, DitaDocument document)
    {
        var issues = new List<ValidationIssue>();
        var baseFile = document.FilePath;
        if (baseFile is null)
        {
            return issues;
        }

        foreach (var node in document.Root.DescendantsAndSelf())
        {
            if (node.Kind != NodeKind.Element)
            {
                continue;
            }

            CheckHref(project, document, node, "href", baseFile, issues);
            CheckHref(project, document, node, "conref", baseFile, issues);

            var keyref = node.GetAttribute("keyref");
            if (!string.IsNullOrWhiteSpace(keyref))
            {
                var key = keyref!.Split('/')[0];
                if (!project.KeyExistsAnywhere(key))
                {
                    issues.Add(new ValidationIssue(
                        IssueSeverity.Error,
                        Loc.T("Core_TheKey0IsNotDeclared", key),
                        node,
                        baseFile));
                }
            }

            var conkeyref = node.GetAttribute("conkeyref");
            if (!string.IsNullOrWhiteSpace(conkeyref))
            {
                if (ResolveConref(project, document, node) is null)
                {
                    issues.Add(new ValidationIssue(
                        IssueSeverity.Error,
                        Loc.T("Core_CouldNotResolveConkeyref0", conkeyref),
                        node,
                        baseFile));
                }
            }
        }

        return issues;
    }

    private static void CheckHref(
        DitaProject project,
        DitaDocument document,
        DitaNode node,
        string attribute,
        string baseFile,
        List<ValidationIssue> issues)
    {
        var href = node.GetAttribute(attribute);
        if (string.IsNullOrWhiteSpace(href))
        {
            return;
        }

        if (IsExternal(href!) || node.GetAttribute("scope") is "external" or "peer")
        {
            return;
        }

        if (node.Name == "image" && attribute == "href")
        {
            var resolved = ImagePaths.Resolve(document.FilePath, project.RootPath, href!);
            if (resolved is null && IsNonLocalImageUri(href!))
            {
                return; // data:, file: и прочие абсолютные URI не проверяем как отсутствующий файл
            }

            if (resolved is null || !File.Exists(resolved))
            {
                issues.Add(new ValidationIssue(
                    IssueSeverity.Error,
                    Loc.T("Core_TheFileForTheReference0", attribute, href, resolved ?? href),
                    node,
                    baseFile));
            }

            return;
        }

        var reference = Parse(baseFile, href!);
        if (reference.Path is not null && !File.Exists(reference.Path))
        {
            issues.Add(new ValidationIssue(
                IssueSeverity.Error,
                Loc.T("Core_TheFileForTheReference0", attribute, href, reference.Path),
                node,
                baseFile));
            return;
        }

        var format = node.GetAttribute("format");
        if (format is not null && format is not ("dita" or "ditamap"))
        {
            return; // изображения, PDF и прочие ресурсы по фрагментам не проверяем
        }

        if (reference.TopicId is null)
        {
            return;
        }

        if (FindTarget(project, document, reference) is null)
        {
            issues.Add(new ValidationIssue(
                IssueSeverity.Warning,
                Loc.T("Core_TheTargetElementOfTheReference", attribute, href),
                node,
                baseFile));
        }
    }

    /// <summary>
    /// Источник картинки — URI нелокальной схемы (<c>data:</c>, <c>file:</c>, <c>urn:</c> и т. п.),
    /// а не путь файловой системы. Абсолютный локальный путь (например <c>C:\...</c>) сюда не относится:
    /// для отсутствующего файла по нему проверка по-прежнему сообщает об ошибке.
    /// </summary>
    private static bool IsNonLocalImageUri(string href) =>
        href.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
        (!System.IO.Path.IsPathRooted(href) && Uri.TryCreate(href, UriKind.Absolute, out _));
}
