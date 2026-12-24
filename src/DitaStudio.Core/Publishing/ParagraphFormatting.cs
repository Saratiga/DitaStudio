using System.Globalization;
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Publishing;

/// <summary>
/// Параметры абзаца без своих атрибутов DITA: отступы, интервалы и межстрочный интервал пишутся
/// классами <c>@outputclass</c> (indent-left-…, space-after-…, line-height-…) так же, как
/// выравнивание и размер шрифта в <see cref="TextFormatting"/>. Значения — пункты (pt), десятичная
/// точка в имени класса — подчёркивание; межстрочный — множитель. CSS генерируется на лету через
/// <see cref="TextFormatting.CustomClassCss"/>.
/// </summary>
public static class ParagraphFormatting
{
    public const string IndentLeftPrefix = "indent-left-";
    public const string IndentRightPrefix = "indent-right-";
    public const string FirstLinePrefix = "first-line-";
    public const double FirstLine15Pt = 1.5;
    public const string FirstLine15Token = "first-line-1_5";
    public const string SpaceBeforePrefix = "space-before-";
    public const string SpaceAfterPrefix = "space-after-";
    public const string LineHeightPrefix = "line-height-";
    public const string LineHeightMinPrefix = "line-height-min-";
    public const string LineHeightExactPrefix = "line-height-exact-";

    /// <summary>Число из класса вида «prefix13_5» (pt или множитель); null — это не наш класс.</summary>
    private static double? Parse(string token, string prefix)
    {
        if (!token.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        return double.TryParse(token[prefix.Length..].Replace('_', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static double? Of(DitaNode node, string prefix) =>
        TextFormatting.Token(node, prefix) is { } token ? Parse(token, prefix) : null;

    public static double? IndentLeftOf(DitaNode node) => Of(node, IndentLeftPrefix);
    public static double? IndentRightOf(DitaNode node) => Of(node, IndentRightPrefix);
    public static double? FirstLineOf(DitaNode node) => Of(node, FirstLinePrefix);

    private static IEnumerable<string> OutputTokens(DitaNode node) =>
        (node.GetAttribute("outputclass") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string? FirstLineTokenOf(DitaNode node) =>
        FirstLineOf(node) is { } value ? MakeToken(FirstLinePrefix, value) : null;

    private static bool HasOnlyFirstLine(DitaNode node, string token)
    {
        var own = OutputTokens(node).Where(t => t.StartsWith(FirstLinePrefix, StringComparison.Ordinal)).ToList();
        return own.Count == 1 && own[0] == token;
    }

    private static string FirstLineTokenFor(double points)
    {
        if (points < 0 || double.IsNaN(points) || double.IsInfinity(points))
        {
            throw new ArgumentOutOfRangeException(nameof(points), points, "Отступ первой строки должен быть неотрицательным.");
        }

        return MakeToken(FirstLinePrefix, points);
    }

    public static IReadOnlyList<DitaNode> FirstLineTargets(DitaDocument document, double points)
    {
        var token = FirstLineTokenFor(points);
        return document.Root.DescendantsAndSelf()
            .Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title") &&
                        !HasOnlyFirstLine(n, token))
            .ToList();
    }

    public static bool ApplyFirstLineToAll(DitaDocument document, double points)
    {
        var token = FirstLineTokenFor(points);
        var targets = FirstLineTargets(document, points);
        foreach (var node in targets)
        {
            TextFormatting.SetToken(node, FirstLinePrefix, token);
        }

        return targets.Count > 0;
    }

    /// <summary>
    /// Новый <c>p</c>/<c>title</c> получает first-line-* документа: единое значение всех существующих
    /// p/title, иначе — значение явного якоря или ближайшего существующего соседа. Узел уже должен
    /// быть подключён к окончательному родителю. true — токен цели изменён.
    /// </summary>
    public static bool WithDocumentDefault(DitaDocument document, DitaNode newNode, DitaNode? anchor = null)
    {
        if (newNode.Kind != NodeKind.Element || newNode.Name is not ("p" or "title"))
        {
            return false;
        }

        return WithDocumentDefaults(document, new[] { newNode }, anchor, includeSubtree: false) > 0;
    }

    /// <summary>То же для новых корней и всех их потомков p/title; снимок существующих берётся один раз до записи.</summary>
    public static int WithDocumentDefaults(DitaDocument document, IReadOnlyList<DitaNode> newRoots,
        DitaNode? anchor = null) =>
        WithDocumentDefaults(document, newRoots, anchor, includeSubtree: true);

    private static int WithDocumentDefaults(DitaDocument document, IReadOnlyList<DitaNode> newRoots,
        DitaNode? anchor, bool includeSubtree)
    {
        var roots = newRoots.Where(n => n is not null).Distinct<DitaNode>(ReferenceEqualityComparer.Instance).ToList();
        if (roots.Count == 0)
        {
            return 0;
        }

        var newNodes = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);
        var targets = new List<DitaNode>();
        var seen = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);
        foreach (var root in roots)
        {
            foreach (var node in includeSubtree ? root.DescendantsAndSelf() : new[] { root })
            {
                newNodes.Add(node);
                if (node.Kind == NodeKind.Element && (node.Name == "p" || node.Name == "title") && seen.Add(node))
                {
                    targets.Add(node);
                }
            }
        }

        if (targets.Count == 0)
        {
            return 0;
        }

        var old = document.Root.DescendantsAndSelf()
            .Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title") &&
                        !newNodes.Contains(n))
            .ToList();
        var oldTokens = old.Select(FirstLineTokenOf).ToList();
        var uniform = oldTokens.Count > 0 && oldTokens.Skip(1).All(t => string.Equals(t, oldTokens[0], StringComparison.Ordinal));
        var explicitAnchor = anchor is not null && anchor.Kind == NodeKind.Element &&
                             (anchor.Name == "p" || anchor.Name == "title") && !newNodes.Contains(anchor) ? anchor : null;
        Dictionary<DitaNode, int>? positions = null;
        if (!uniform)
        {
            positions = new Dictionary<DitaNode, int>(ReferenceEqualityComparer.Instance);
            var index = 0;
            foreach (var node in document.Root.DescendantsAndSelf())
            {
                positions[node] = index++;
            }
        }

        var changed = 0;
        foreach (var target in targets)
        {
            string? token;
            if (uniform)
            {
                token = oldTokens[0];
            }
            else if (explicitAnchor is not null)
            {
                token = FirstLineTokenOf(explicitAnchor);
            }
            else if (positions is not null && positions.TryGetValue(target, out var position))
            {
                DitaNode? before = null;
                DitaNode? after = null;
                foreach (var candidate in old)
                {
                    if (!positions.TryGetValue(candidate, out var candidatePosition))
                    {
                        continue;
                    }

                    if (candidatePosition < position)
                    {
                        before = candidate;
                    }
                    else if (candidatePosition > position)
                    {
                        after = candidate;
                        break;
                    }
                }

                token = (before ?? after) is { } neighbor ? FirstLineTokenOf(neighbor) : null;
            }
            else
            {
                token = null;
            }

            if (token is null || HasOnlyFirstLine(target, token))
            {
                continue;
            }

            if (TextFormatting.SetToken(target, FirstLinePrefix, token))
            {
                changed++;
            }
        }

        return changed;
    }

    /// <summary>
    /// Переназначение элемента в <c>p</c>/<c>title</c> (retag): берётся только единое непустое
    /// значение остальных p/title документа, без якоря и соседей. true — токен элемента изменён.
    /// </summary>
    public static bool ApplyDocumentDefaultToRetagged(DitaDocument document, DitaNode node)
    {
        if (node.Kind != NodeKind.Element || node.Name is not ("p" or "title"))
        {
            return false;
        }

        var others = document.Root.DescendantsAndSelf()
            .Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title") &&
                        !ReferenceEquals(n, node))
            .ToList();
        if (others.Count == 0)
        {
            return false;
        }

        var tokens = others.Select(FirstLineTokenOf).ToList();
        var token = tokens[0];
        if (token is null || tokens.Skip(1).Any(t => !string.Equals(t, token, StringComparison.Ordinal)))
        {
            return false;
        }

        return !HasOnlyFirstLine(node, token) &&
               TextFormatting.SetToken(node, FirstLinePrefix, token);
    }

    public static double? SpaceBeforeOf(DitaNode node) => Of(node, SpaceBeforePrefix);
    public static double? SpaceAfterOf(DitaNode node) => Of(node, SpaceAfterPrefix);

    /// <summary>Как понимать число межстрочного интервала: множитель, минимум или точная высота в пунктах.</summary>
    public enum LineHeightRule
    {
        Multiple,
        AtLeast,
        Exact
    }

    /// <summary>Разобранный межстрочный интервал абзаца: множитель или высота в пунктах.</summary>
    public readonly record struct LineHeightSettings(LineHeightRule Rule, double Value);

    public static LineHeightSettings? LineHeightSettingsOf(DitaNode node)
    {
        foreach (var token in OutputTokens(node))
        {
            if (Parse(token, LineHeightExactPrefix) is { } exact)
            {
                return new LineHeightSettings(LineHeightRule.Exact, exact);
            }

            if (Parse(token, LineHeightMinPrefix) is { } min)
            {
                return new LineHeightSettings(LineHeightRule.AtLeast, min);
            }

            if (token.StartsWith(LineHeightPrefix, StringComparison.Ordinal) &&
                Parse(token, LineHeightPrefix) is { } multiple)
            {
                return new LineHeightSettings(LineHeightRule.Multiple, multiple);
            }
        }

        return null;
    }

    /// <summary>Множитель межстрочного интервала (прежний контракт); минимум/точно читает <see cref="LineHeightSettingsOf"/>.</summary>
    public static double? LineHeightOf(DitaNode node) =>
        LineHeightSettingsOf(node) is { Rule: LineHeightRule.Multiple } settings ? settings.Value : null;

    public static string LineHeightToken(LineHeightRule rule, double value) => rule switch
    {
        LineHeightRule.AtLeast => MakeToken(LineHeightMinPrefix, value),
        LineHeightRule.Exact => MakeToken(LineHeightExactPrefix, value),
        _ => MakeToken(LineHeightPrefix, value)
    };

    /// <summary>Имя класса для значения: decimal-точка заменяется на «_» (в имени класса точка = разделитель).</summary>
    public static string MakeToken(string prefix, double value) =>
        prefix + value.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', '_');

    /// <summary>CSS-правило для класса этой группы; null — класс не из групп параметров абзаца.</summary>
    public static string? ClassCss(string token)
    {
        if (Parse(token, IndentLeftPrefix) is { } indentLeft) return $"margin-left: {Css(indentLeft)}pt";
        if (Parse(token, IndentRightPrefix) is { } indentRight) return $"margin-right: {Css(indentRight)}pt";
        if (Parse(token, FirstLinePrefix) is { } firstLine) return $"text-indent: {Css(firstLine)}pt";
        if (Parse(token, SpaceBeforePrefix) is { } spaceBefore) return $"margin-top: {Css(spaceBefore)}pt";
        if (Parse(token, SpaceAfterPrefix) is { } spaceAfter) return $"margin-bottom: {Css(spaceAfter)}pt";
        if (Parse(token, LineHeightExactPrefix) is { } exact) return $"line-height: {Css(exact)}pt; mso-line-height-rule: exactly";
        if (Parse(token, LineHeightMinPrefix) is { } min) return $"line-height: {Css(min)}pt";
        if (Parse(token, LineHeightPrefix) is { } lineHeight) return $"line-height: {Css(lineHeight)}";
        return null;
    }

    private static string Css(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
