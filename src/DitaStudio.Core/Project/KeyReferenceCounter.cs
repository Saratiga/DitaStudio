using DitaStudio.Core.Model;

namespace DitaStudio.Core.Project;

/// <summary>Ссылки, разрешающиеся в конкретное определение ключа.</summary>
public sealed record KeyUsage(int KeyRefCount, int ConKeyRefCount)
{
    public int Total => KeyRefCount + ConKeyRefCount;
}

public static class KeyReferenceCounter
{
    /// <summary>
    /// Считает по одному разу каждое свойство keyref/conkeyref, если хотя бы в одном реальном
    /// контексте карты оно разрешается в <paramref name="definition"/>. Контекст ссылки в топике —
    /// это вхождение этого топика в карту (обычная строка, resource-only или keydef с href):
    /// область берётся у строки карты, включая mapref, вложенный в keyscope. Для узла самой карты
    /// (keyref/conkeyref в topicmeta, на topicref и т. п.) — область ближайшей содержащей его
    /// ветки карты. Топики, на которые не ссылается ни одна карта, контекста не имеют и не
    /// считаются (корневая область для них не подразумевается). Документы берутся из кэша
    /// проекта, поэтому несохранённые правки открытых вкладок уже учтены.
    /// </summary>
    public static KeyUsage Count(DitaProject project, KeyDefinition definition)
    {
        var contexts = BuildContexts(project);
        var keyrefs = 0;
        var conkeyrefs = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in project.Files)
        {
            var full = Path.GetFullPath(file.FullPath);
            if (!seen.Add(full))
            {
                continue;
            }

            var document = project.TryGetDocument(full);
            if (document is null)
            {
                continue;
            }

            var isMap = contexts.MapPaths.Contains(full);
            foreach (var node in document.Root.DescendantsAndSelf())
            {
                if (node.Kind != NodeKind.Element)
                {
                    continue;
                }

                var keyref = node.GetAttribute("keyref");
                var conkeyref = node.GetAttribute("conkeyref");
                if (string.IsNullOrWhiteSpace(keyref) && string.IsNullOrWhiteSpace(conkeyref))
                {
                    continue;
                }

                var chains = isMap
                    ? MapChainsOf(contexts, node)
                    : (contexts.TopicChains.TryGetValue(full, out var found) ? found : null);
                if (chains is null)
                {
                    continue;
                }

                if (References(project, keyref, definition, chains))
                {
                    keyrefs++;
                }

                if (References(project, conkeyref, definition, chains))
                {
                    conkeyrefs++;
                }
            }
        }

        return new KeyUsage(keyrefs, conkeyrefs);
    }

    private static bool References(DitaProject project, string? value, KeyDefinition definition,
        IReadOnlyList<IReadOnlyList<string>> chains)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var key = value!.Split('/', 2)[0].Trim();
        if (key.Length == 0)
        {
            return false;
        }

        foreach (var chain in chains)
        {
            if (ReferenceEquals(project.ResolveKey(key, chain), definition))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Реальные контексты разрешения ключей в проекте.</summary>
    private sealed class KeyContexts
    {
        /// <summary>Полные пути карт проекта.</summary>
        public HashSet<string> MapPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Топик → цепочки областей всех строк карт, которые на него ссылаются.</summary>
        public Dictionary<string, List<IReadOnlyList<string>>> TopicChains { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Узел карты (строка или корень вложенной карты) → цепочки областей, в которых он встречается.</summary>
        public Dictionary<DitaNode, List<IReadOnlyList<string>>> MapNodeChains { get; } = new();
    }

    private static KeyContexts BuildContexts(DitaProject project)
    {
        var contexts = new KeyContexts();
        foreach (var map in project.Maps.ToList())
        {
            var mapFull = Path.GetFullPath(map.FullPath);
            contexts.MapPaths.Add(mapFull);
            var tree = MapTree.Build(project, mapFull);
            foreach (var item in tree.Items)
            {
                AddChain(contexts.MapNodeChains, item.Node, item.KeyScopeChain);
                if (item.TargetPath is null)
                {
                    continue;
                }

                var target = Path.GetFullPath(item.TargetPath);
                if (item.IsMapRef)
                {
                    // Узлы верхнего уровня вложенной карты (topicmeta, title, ...) не становятся
                    // MapItem'ами, но наследуют область mapref так же, как её строки-потомки.
                    if (project.TryGetDocument(target) is { Kind: DitaDocumentKind.Map } nested)
                    {
                        AddChain(contexts.MapNodeChains, nested.Root, item.KeyScopeChain);
                    }

                    continue;
                }

                // Вхождение топика в карту — реальный контекст разрешения ключей; resource-only
                // и keydef с href тоже ссылаются на топик и учитываются.
                AddChain(contexts.TopicChains, target, item.KeyScopeChain);
            }
        }

        return contexts;
    }

    /// <summary>Область узла карты — у ближайшего содержащего его элемента-строки карты.</summary>
    private static List<IReadOnlyList<string>>? MapChainsOf(KeyContexts contexts, DitaNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (contexts.MapNodeChains.TryGetValue(current, out var chains))
            {
                return chains;
            }
        }

        return null;
    }

    private static void AddChain<TKey>(Dictionary<TKey, List<IReadOnlyList<string>>> target, TKey key,
        IReadOnlyList<string> chain)
        where TKey : notnull
    {
        if (!target.TryGetValue(key, out var chains))
        {
            target[key] = chains = new List<IReadOnlyList<string>>();
        }

        if (!chains.Any(existing => existing.SequenceEqual(chain, StringComparer.Ordinal)))
        {
            chains.Add(chain);
        }
    }
}
