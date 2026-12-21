using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Project;

/// <summary>Владелец одного имени в атрибуте keys карты текущего проекта.</summary>
public sealed record KeyOwner(DitaDocument Document, DitaNode Node, string Key);

/// <summary>Поиск определений, проверка коллизий и изменение keydef без пересоздания узла.</summary>
public static class KeyDefinitionEditor
{
    public static bool IsInProject(DitaProject project, string path)
    {
        var root = Path.GetFullPath(project.RootPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
        return !Path.IsPathRooted(relative)
               && relative != ".."
               && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Тип ключа, с которым keydef открывается в диалоге правки (по его атрибутам).</summary>
    public static KeyKind KindOf(KeyDefinition key)
    {
        if (string.IsNullOrEmpty(key.Href))
        {
            return KeyKind.Text;
        }

        if (key.Scope == "external")
        {
            return KeyKind.External;
        }

        if (key.Format is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp")
        {
            return KeyKind.Image;
        }

        return KeyKind.Topic;
    }

    /// <summary>Все узлы карт текущего проекта, в @keys которых есть точный токен.</summary>
    public static IReadOnlyList<KeyOwner> FindOwners(DitaProject project, string key)
    {
        var result = new List<KeyOwner>();
        foreach (var file in project.Maps.ToList())
        {
            var doc = project.TryGetDocument(file.FullPath);
            if (doc is null)
            {
                continue;
            }

            foreach (var node in doc.Root.DescendantsAndSelf())
            {
                if (node.Kind == NodeKind.Element
                    && KeyNames.Tokens(node.GetAttribute("keys")).Contains(key, StringComparer.Ordinal))
                {
                    result.Add(new KeyOwner(doc, node, key));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Первое видимое определение с таким именем. Для изменения передайте заменяемый узел и его
    /// прежнее имя (тот же keydef с тем же именем конфликтом не считается); для создания в
    /// конкретном месте — родителя будущего узла, чтобы учесть его keyscope и родительские области.
    /// </summary>
    public static KeyDefinition? FindConflict(DitaProject project, string normalizedName,
        DitaNode? replacingNode = null, string? replacingKey = null, DitaNode? insertionParent = null)
    {
        var location = replacingNode ?? insertionParent;
        IReadOnlyList<string> chain = location is null
            ? Array.Empty<string>()
            : project.KeyScopeChainOf(location);
        var existing = project.ResolveKey(normalizedName, chain);
        if (existing is not null && replacingNode is not null
            && ReferenceEquals(existing.Source, replacingNode)
            && string.Equals(existing.Key, replacingKey, StringComparison.Ordinal))
        {
            return null;
        }

        return existing;
    }

    /// <summary>Меняет только выбранный токен в @keys, не трогая остальные имена и атрибуты узла.</summary>
    public static bool RenameToken(DitaNode node, string oldKey, string newKey)
    {
        if (string.Equals(oldKey, newKey, StringComparison.Ordinal))
        {
            return false;
        }

        var keys = node.GetAttribute("keys");
        if (keys is null || !KeyNames.Tokens(keys).Contains(oldKey, StringComparer.Ordinal))
        {
            return false;
        }

        node.SetAttribute("keys", KeyNames.ReplaceToken(keys, oldKey, newKey));
        return true;
    }

    /// <summary>
    /// Переименовывает выбранный токен; если старого токена нет, а имя действительно меняется,
    /// бросает исключение до любых изменений узла. Совпадение старого и нового имени — законный no-op.
    /// </summary>
    private static void EnsureTokenRenamed(DitaNode node, string oldKey, string normalized)
    {
        if (!RenameToken(node, oldKey, normalized)
            && !string.Equals(oldKey, normalized, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"В @keys узла нет прежнего имени ключа «{oldKey}».");
        }
    }

    /// <summary>
    /// Применяет результат диалога к тому же keydef: имя меняет только свой токен, поля типа
    /// обновляют href/scope/format, navtitle/shortdesc/keyword — соответствующие листья topicmeta.
    /// keyscope, id, linktext, othermeta и прочие данные не удаляются.
    /// </summary>
    public static void ApplyEdit(DitaNode node, string mapPath, string oldKey, string newKey,
        KeyKind kind, string? href, string? text, string? description)
    {
        var normalized = KeyNames.Normalize(newKey);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Имя ключа пустое после нормализации.", nameof(newKey));
        }

        EnsureTokenRenamed(node, oldKey, normalized);
        var desired = KeyDefinition.CreateKeydef(kind, normalized, href, text, mapPath, description);
        foreach (var attribute in new[] { "href", "scope", "format" })
        {
            node.SetAttribute(attribute, desired.GetAttribute(attribute));
        }

        MergeTopicMeta(node, desired.FirstElement("topicmeta"));
    }

    /// <summary>
    /// Правка существующего keydef из диалога. Если тип ключа не менялся, меняются только
    /// реально изменённые поля: имя — свой токен @keys, href — при смене значения, navtitle
    /// («Заголовок ссылки» топика), keyword (текст/внешняя ссылка) и shortdesc — только если
    /// пользователь изменил соответствующее значение. scope/format, прочие атрибуты, неизвестные
    /// метаданные и второй из листьев navtitle/keyword сохраняются. Смена типа собирает keydef
    /// заново по правилам типа (<see cref="ApplyEdit"/>).
    /// </summary>
    public static void ApplyDialogEdit(KeyDefinition key, string newKey, KeyKind kind,
        string? href, string? text, string? description)
    {
        var normalized = KeyNames.Normalize(newKey);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Имя ключа пустое после нормализации.", nameof(newKey));
        }

        if (kind != KindOf(key))
        {
            ApplyEdit(key.Source, key.SourceMap, key.Key, normalized, kind, href, text, description);
            return;
        }

        var node = key.Source;
        EnsureTokenRenamed(node, key.Key, normalized);
        var desired = KeyDefinition.CreateKeydef(kind, normalized, href, text, key.SourceMap, description);
        var desiredMeta = desired.FirstElement("topicmeta");
        if (kind != KeyKind.Text && !SameText(key.Href, href))
        {
            node.SetAttribute("href", desired.GetAttribute("href"));
            if (kind == KeyKind.Image)
            {
                node.SetAttribute("format", desired.GetAttribute("format"));
            }
        }

        // Для топика «текст ссылки» — navtitle, и KeyDefinition.KeyText для ссылки на топик тоже
        // предпочитает navtitle: сравниваем ровно тот видимый текст, который загрузил диалог.
        var textChanged = kind switch
        {
            KeyKind.Topic or KeyKind.Text or KeyKind.External => !SameText(key.KeyText, text),
            _ => false
        };
        var descriptionChanged = !SameText(key.Description, description);
        if (!textChanged && !descriptionChanged)
        {
            return;
        }

        var meta = EnsureTopicMeta(node);
        if (textChanged)
        {
            if (kind == KeyKind.Topic)
            {
                MergeLeaf(meta, desiredMeta, "navtitle");
            }
            else
            {
                MergeKeyword(meta, desiredMeta);
            }
        }

        if (descriptionChanged)
        {
            MergeLeaf(meta, desiredMeta, "shortdesc");
        }

        if (meta.Children.Count == 0 && meta.Attributes.Count == 0)
        {
            meta.RemoveSelf();
        }
    }

    private static bool SameText(string? left, string? right) =>
        string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(), StringComparison.Ordinal);

    private static DitaNode EnsureTopicMeta(DitaNode node)
    {
        var meta = node.FirstElement("topicmeta");
        if (meta is not null)
        {
            return meta;
        }

        meta = DitaNode.Element("topicmeta");
        node.Insert(0, meta);
        return meta;
    }

    private static void MergeTopicMeta(DitaNode node, DitaNode? desired)
    {
        var meta = node.FirstElement("topicmeta");
        if (meta is null)
        {
            if (desired is null)
            {
                return;
            }

            meta = DitaNode.Element("topicmeta");
            node.Insert(0, meta);
        }

        MergeLeaf(meta, desired, "navtitle");
        MergeLeaf(meta, desired, "shortdesc");
        MergeKeyword(meta, desired);
        if (meta.Children.Count == 0 && meta.Attributes.Count == 0)
        {
            meta.RemoveSelf();
        }
    }

    /// <summary>Вставляет новый лист topicmeta в позицию, допустимую упорядоченной моделью DITA.</summary>
    private static void InsertInOrder(DitaNode meta, DitaNode child)
    {
        var names = DitaCatalog.ChildNames(meta);
        for (var elementIndex = 0; elementIndex <= names.Count; elementIndex++)
        {
            if (!DitaCatalog.Builtin.CanInsert(meta, child.Name, elementIndex))
            {
                continue;
            }

            var seen = 0;
            for (var i = 0; i < meta.Children.Count; i++)
            {
                if (meta.Children[i].Kind != NodeKind.Element)
                {
                    continue;
                }

                if (seen == elementIndex)
                {
                    meta.Insert(i, child);
                    return;
                }

                seen++;
            }

            meta.Add(child);
            return;
        }

        meta.Add(child);
    }

    private static void MergeLeaf(DitaNode meta, DitaNode? desired, string name)
    {
        var target = meta.FirstElement(name);
        var source = desired?.FirstElement(name);
        if (source is null)
        {
            target?.RemoveSelf();
            return;
        }

        if (target is null)
        {
            target = DitaNode.Element(name);
            InsertInOrder(meta, target);
        }

        target.SetText(source.InnerText.Trim());
    }

    private static void MergeKeyword(DitaNode meta, DitaNode? desired)
    {
        var keywords = meta.FirstElement("keywords");
        var target = keywords?.FirstElement("keyword");
        var source = desired?.FirstElement("keywords")?.FirstElement("keyword");
        if (source is null)
        {
            target?.RemoveSelf();
            if (keywords is { Children.Count: 0, Attributes.Count: 0 })
            {
                keywords.RemoveSelf();
            }

            return;
        }

        if (keywords is null)
        {
            keywords = DitaNode.Element("keywords");
            InsertInOrder(meta, keywords);
        }

        if (target is null)
        {
            target = DitaNode.Element("keyword");
            keywords.Add(target);
        }

        target.SetText(source.InnerText);
    }
}
