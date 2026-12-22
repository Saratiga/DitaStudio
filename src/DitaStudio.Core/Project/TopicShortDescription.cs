using System.Text;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Project;

/// <summary>
/// Читает краткое описание (<c>shortdesc</c>) топика для подсказки: чистый текст без
/// фразовой разметки и комментариев, с пробелом на границах блочных элементов и
/// нормализованными пробелами. Пустой результат равен отсутствию описания — <c>null</c>.
/// </summary>
public static class TopicShortDescription
{
    /// <summary>
    /// Топик по <paramref name="topicId"/> (первый потомок с таким id, включая корень).
    /// Без id — корень, если он топик, иначе первый найденный топик. Нет — <c>null</c>.
    /// </summary>
    public static DitaNode? FindTopic(DitaNode root, string? topicId)
    {
        if (!string.IsNullOrEmpty(topicId))
        {
            foreach (var node in root.DescendantsAndSelf())
            {
                if (node.Kind == NodeKind.Element && IsTopic(node) && node.GetAttribute("id") == topicId)
                {
                    return node;
                }
            }

            return null;
        }

        if (IsTopic(root))
        {
            return root;
        }

        return root.Descendants().FirstOrDefault(n => n.Kind == NodeKind.Element && IsTopic(n));
    }

    /// <summary>Нормализованный текст <c>shortdesc</c> топика; описания нет — <c>null</c>.</summary>
    public static string? Read(DitaNode root, string? topicId = null)
    {
        var topic = FindTopic(root, topicId);
        var shortdesc = topic?.FirstElement("shortdesc");
        if (shortdesc is null)
        {
            return null;
        }

        var sb = new StringBuilder();
        AppendChildren(shortdesc, sb);
        return Normalize(sb);
    }

    /// <summary>Нормализованный текст <c>shortdesc</c> топика документа; описания нет — <c>null</c>.</summary>
    public static string? Read(DitaDocument document, string? topicId = null) => Read(document.Root, topicId);

    private static bool IsTopic(DitaNode node) => DitaCatalog.Default.Get(node.Name)?.IsTopicType == true;

    /// <summary>Текст только текстовых узлов; вокруг блочных элементов — пробел; комментарии и PI пропускаются.</summary>
    private static void AppendChildren(DitaNode node, StringBuilder sb)
    {
        foreach (var child in node.Children)
        {
            if (child.Kind == NodeKind.Text)
            {
                sb.Append(child.Value);
                continue;
            }

            if (child.Kind is NodeKind.Comment or NodeKind.ProcessingInstruction)
            {
                continue;
            }

            // Границы абзацев/блоков становятся пробелами; фразовые элементы разворачиваются без них.
            var block = DitaCatalog.Default.Get(child.Name)?.Display != DisplayKind.Inline;
            if (block)
            {
                sb.Append(' ');
            }

            AppendChildren(child, sb);

            if (block)
            {
                sb.Append(' ');
            }
        }
    }

    /// <summary>Серии пробельных символов — в один пробел, края обрезаны; пусто — <c>null</c>.</summary>
    private static string? Normalize(StringBuilder sb)
    {
        var result = new StringBuilder(sb.Length);
        var pendingSpace = false;
        foreach (var ch in sb.ToString())
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && result.Length > 0)
            {
                result.Append(' ');
            }

            pendingSpace = false;
            result.Append(ch);
        }

        return result.Length == 0 ? null : result.ToString();
    }
}
