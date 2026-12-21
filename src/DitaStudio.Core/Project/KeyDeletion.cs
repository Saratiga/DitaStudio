using DitaStudio.Core.Model;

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
                    node.RemoveSelf();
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
}
