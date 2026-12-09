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
    public const string SpaceBeforePrefix = "space-before-";
    public const string SpaceAfterPrefix = "space-after-";
    public const string LineHeightPrefix = "line-height-";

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
    public static double? SpaceBeforeOf(DitaNode node) => Of(node, SpaceBeforePrefix);
    public static double? SpaceAfterOf(DitaNode node) => Of(node, SpaceAfterPrefix);
    public static double? LineHeightOf(DitaNode node) => Of(node, LineHeightPrefix);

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
        if (Parse(token, LineHeightPrefix) is { } lineHeight) return $"line-height: {Css(lineHeight)}";
        return null;
    }

    private static string Css(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
