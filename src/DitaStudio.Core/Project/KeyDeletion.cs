using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Project;

/// <summary>Снимок владельцев имени до подтверждения пользователя.</summary>
public sealed record KeyDeletionPlan(string Key, IReadOnlyList<KeyOwner> Owners);

/// <summary>Изменённые документы и счётчики для сообщения/отмены.</summary>
public sealed record KeyDeletionResult(
    IReadOnlyList<DitaDocument> ChangedDocuments, int RemovedTokens, int RemovedDefinitions);

/// <summary>Удаляет имя ключа из всех карт текущего проекта, не трогая ссылки.</summary>
public static class KeyDeletion
{
    public static KeyDeletionPlan Plan(DitaProject project, string key) =>
        new(key, KeyDefinitionEditor.FindOwners(project, key));

    public static KeyDeletionResult Apply(KeyDeletionPlan plan)
    {
        var changed = new List<DitaDocument>();
        var removedTokens = 0;
        var removedDefinitions = 0;
        foreach (var group in plan.Owners.GroupBy(owner => owner.Document))
        {
            var any = false;
            // Сначала вложенные узлы: если удаляется опустевший keydef, его потомки уже обработаны.
            foreach (var owner in group.OrderByDescending(owner => owner.Node.Ancestors().Count()).ToList())
            {
                var node = owner.Node;
                if (node.Parent is null)
                {
                    continue;
                }

                var keys = node.GetAttribute("keys");
                if (keys is null || !KeyNames.Tokens(keys).Contains(plan.Key, StringComparer.Ordinal))
                {
                    continue;
                }

                var remaining = KeyNames.RemoveToken(keys, plan.Key);
                removedTokens++;
                any = true;
                if (remaining is not null)
                {
                    node.SetAttribute("keys", remaining);
                }
                else if (node.Name == "keydef")
                {
                    RemoveEmptyKeydef(node);
                    removedDefinitions++;
                }
                else
                {
                    node.RemoveAttribute("keys");
                }
            }

            if (any)
            {
                changed.Add(group.Key);
            }
        }

        return new KeyDeletionResult(changed, removedTokens, removedDefinitions);
    }

    /// <summary>
    /// Убирает опустевший keydef, поднимая вложенные map-ref в родителя на его место:
    /// это самостоятельные определения и строки карты, терять их вместе с контейнером нельзя.
    /// topicmeta, data и прочие метаданные удаляемого keydef остаются с ним.
    /// </summary>
    private static void RemoveEmptyKeydef(DitaNode node)
    {
        var parent = node.Parent!;
        var index = node.IndexInParent;
        foreach (var child in node.Children.Where(IsMapRef).ToList())
        {
            parent.Insert(++index, child);
        }

        node.RemoveSelf();
    }

    /// <summary>Элемент из группы DITA map.refs (включая специализации из подключённого DTD).</summary>
    private static bool IsMapRef(DitaNode child)
    {
        if (child.Kind != NodeKind.Element || child.Name == "topicmeta")
        {
            return false;
        }

        var def = DitaCatalog.Builtin.Get(child.Name) ?? DitaCatalog.Default.Get(child.Name);
        if (def is null)
        {
            return false;
        }

        if (def.Domain == "map")
        {
            return true;
        }

        return def.ClassAttr.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(token => token.StartsWith("map/", StringComparison.Ordinal));
    }
}
