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
    /// Считает по одному разу каждое свойство keyref/conkeyref, если хотя бы в одной области
    /// карты оно разрешается в <paramref name="definition"/>. Документы берутся из кэша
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

            var chains = contexts.TryGetValue(full, out var found) && found.Count > 0
                ? found
                : new List<IReadOnlyList<string>> { Array.Empty<string>() };
            foreach (var node in document.Root.DescendantsAndSelf())
            {
                if (node.Kind != NodeKind.Element)
                {
                    continue;
                }

                if (References(project, node.GetAttribute("keyref"), definition, chains))
                {
                    keyrefs++;
                }

                if (References(project, node.GetAttribute("conkeyref"), definition, chains))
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

    private static Dictionary<string, List<IReadOnlyList<string>>> BuildContexts(DitaProject project)
    {
        var result = new Dictionary<string, List<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in project.Maps.ToList())
        {
            var tree = MapTree.Build(project, map.FullPath);
            foreach (var item in tree.Items)
            {
                if (item.TargetPath is null || item.IsMapRef || item.IsResourceOnly)
                {
                    continue;
                }

                var path = Path.GetFullPath(item.TargetPath);
                if (!result.TryGetValue(path, out var chains))
                {
                    result[path] = chains = new List<IReadOnlyList<string>>();
                }

                if (!chains.Any(chain => chain.SequenceEqual(item.KeyScopeChain, StringComparer.Ordinal)))
                {
                    chains.Add(item.KeyScopeChain);
                }
            }
        }

        return result;
    }
}
