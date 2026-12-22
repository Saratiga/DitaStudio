using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DitaStudio.Core.Editing;

/// <summary>Вычисленные текстовые свойства. Vertical — только sup/sub; Align — CSS-значение абзаца.</summary>
public sealed record WordTextStyle(
    bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false,
    string? Vertical = null, string? Color = null, double? SizePt = null, string? Align = null);

/// <summary>Эффективный стиль элемента: текст и вертикальное выравнивание его CALS-ячейки.</summary>
public sealed record WordComputedStyle(WordTextStyle Text, string? CellValign = null)
{
    public static WordComputedStyle Default { get; } = new(new WordTextStyle());
}

/// <summary>
/// Встроенный CSS и презентационные атрибуты одного HTML-фрагмента. Поддерживаются только простые
/// селекторы Word: тег, .класс, тег.класс и их список. Внешние таблицы стилей не загружаются.
/// </summary>
public sealed class WordStyleRules
{
    private sealed record Decl(string Name, string Value, bool Important, int Specificity, int Order);
    private sealed record Rule(string? Tag, string? Class, int Specificity, int Order, IReadOnlyList<Decl> Decls);

    private static readonly Regex StyleBlock = new(
        @"<style\b[^>]*>(.*?)</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex AtRule = new(
        @"@[^{}]+\{(?:[^{}]|\{[^{}]*\})*\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex RuleBlock = new(
        @"([^{}]+)\{([^{}]*)\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Selector = new(
        @"^(?<tag>[a-z][a-z0-9]*)?(?<class>\.[a-z_][a-z0-9_-]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Length = new(
        @"^(?<number>[0-9]+(?:\.[0-9]+)?)(?<unit>pt|px)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Rgb = new(
        @"^rgba?\(\s*(?<r>\d{1,3})\s*,\s*(?<g>\d{1,3})\s*,\s*(?<b>\d{1,3})(?:\s*,\s*[^)]+)?\)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] FontSizes = ["", "7.5pt", "10pt", "12pt", "13.5pt", "18pt", "24pt", "36pt"];

    private readonly List<Rule> _rules;

    private WordStyleRules(List<Rule> rules) => _rules = rules;
    public static WordStyleRules Empty { get; } = new([]);

    public static WordStyleRules Parse(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return Empty;
        }

        var css = string.Join('\n', StyleBlock.Matches(html).Cast<Match>().Select(m => m.Groups[1].Value));
        if (string.IsNullOrWhiteSpace(css))
        {
            return Empty;
        }

        css = Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        // Классический Word заворачивает таблицу стилей в HTML-комментарий: <!-- ... -->.
        // Без снятия этих маркеров первый селектор первого правила (p.MsoNormal) не разбирается.
        css = css.Replace("<!--", string.Empty).Replace("-->", string.Empty);
        css = AtRule.Replace(css, string.Empty);
        var rules = new List<Rule>();
        var order = 0;
        foreach (Match block in RuleBlock.Matches(css))
        {
            var prelude = block.Groups[1].Value.Trim();
            if (prelude.Length == 0 || prelude.StartsWith('@'))
            {
                continue;
            }

            var declarations = ParseDeclarations(block.Groups[2].Value, 0, order);
            foreach (var part in prelude.Split(','))
            {
                var match = Selector.Match(part.Trim());
                if (!match.Success)
                {
                    continue;
                }

                var tag = match.Groups["tag"].Success ? match.Groups["tag"].Value.ToLowerInvariant() : null;
                var cls = match.Groups["class"].Success ? match.Groups["class"].Value[1..] : null;
                if (tag is null && cls is null)
                {
                    continue;
                }

                rules.Add(new Rule(tag, cls, (tag is null ? 0 : 1) + (cls is null ? 0 : 10),
                    order++, declarations));
            }
        }

        return new WordStyleRules(rules);
    }

    public WordComputedStyle Resolve(string tag, string attributes, WordComputedStyle parent)
    {
        tag = tag.ToLowerInvariant();
        var text = ApplyDefault(tag, parent.Text);
        var cellValign = parent.CellValign;
        var declarations = new List<Decl>();
        AddPresentation(declarations, tag, attributes);
        var classes = Attr(attributes, "class")?
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal)
            ?? new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in _rules)
        {
            if ((rule.Tag is null || rule.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)) &&
                (rule.Class is null || classes.Contains(rule.Class)))
            {
                // Специфичность селектора важнее порядка правил: класс сильнее тега, даже если правило тега ниже.
                declarations.AddRange(rule.Decls.Select(d => d with { Specificity = rule.Specificity }));
            }
        }

        if (Attr(attributes, "style") is { Length: > 0 } inline)
        {
            declarations.AddRange(ParseDeclarations(inline, 1000, int.MaxValue));
        }

        foreach (var declaration in declarations
                     .OrderBy(d => d.Important).ThenBy(d => d.Specificity).ThenBy(d => d.Order))
        {
            Apply(declaration.Name, declaration.Value, ref text, ref cellValign);
        }

        return new WordComputedStyle(text, cellValign);
    }

    private static WordTextStyle ApplyDefault(string tag, WordTextStyle text) => tag switch
    {
        "b" or "strong" => text with { Bold = true },
        "i" or "em" or "cite" => text with { Italic = true },
        "u" or "ins" => text with { Underline = true },
        "s" or "strike" or "del" => text with { Strike = true },
        "sup" => text with { Vertical = "sup" },
        "sub" => text with { Vertical = "sub" },
        "th" => text with { Bold = true, Align = "center" },
        _ => text
    };

    private static void AddPresentation(List<Decl> declarations, string tag, string attributes)
    {
        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                declarations.Add(new Decl(name, value!, false, 0, -1));
            }
        }

        Add("text-align", Attr(attributes, "align"));
        Add("vertical-align", Attr(attributes, "valign"));
        if (tag == "font")
        {
            Add("color", Attr(attributes, "color"));
            if (int.TryParse(Attr(attributes, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) &&
                size is >= 1 and <= 7)
            {
                Add("font-size", FontSizes[size]);
            }
        }
    }

    private static List<Decl> ParseDeclarations(string source, int specificity, int order)
    {
        var list = new List<Decl>();
        foreach (var part in source.Split(';'))
        {
            var colon = part.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            var important = value.EndsWith("!important", StringComparison.OrdinalIgnoreCase);
            if (important)
            {
                value = value[..^"!important".Length].TrimEnd();
            }

            if (name.Length > 0 && value.Length > 0)
            {
                list.Add(new Decl(name, value, important, specificity, order));
            }
        }

        return list;
    }

    private static void Apply(string name, string value, ref WordTextStyle text, ref string? cellValign)
    {
        var lower = value.ToLowerInvariant();
        switch (name)
        {
            case "font-weight":
                if (lower is "bold" or "bolder") text = text with { Bold = true };
                else if (lower is "normal" or "lighter") text = text with { Bold = false };
                else if (int.TryParse(lower, NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight))
                    text = text with { Bold = weight >= 600 };
                break;
            case "font-style":
                if (lower is "italic" or "oblique") text = text with { Italic = true };
                else if (lower == "normal") text = text with { Italic = false };
                break;
            case "text-decoration":
            case "text-decoration-line":
                if (lower == "none") text = text with { Underline = false, Strike = false };
                else if (lower.Contains("underline") || lower.Contains("line-through"))
                    text = text with
                    {
                        Underline = lower.Contains("underline"),
                        Strike = lower.Contains("line-through")
                    };
                break;
            case "vertical-align":
                if (lower is "super" or "sub") text = text with { Vertical = lower == "super" ? "sup" : "sub" };
                else if (lower is "baseline") text = text with { Vertical = null };
                else if (lower is "top" or "middle" or "bottom") cellValign = lower;
                else if (lower is "center") cellValign = "middle";
                break;
            case "text-align":
                var align = lower switch
                {
                    "left" or "start" => "left", "center" => "center",
                    "right" or "end" => "right", "justify" => "justify", _ => null
                };
                if (align is not null) text = text with { Align = align };
                break;
            case "color":
                if (lower == "initial") text = text with { Color = null };
                else if (ParseColor(value) is { } color) text = text with { Color = color };
                break;
            case "font-size":
                if (lower == "initial") text = text with { SizePt = null };
                else if (ParsePoints(value) is { } points) text = text with { SizePt = points };
                break;
        }
    }

    private static double? ParsePoints(string value)
    {
        var match = Length.Match(value);
        if (!match.Success ||
            !double.TryParse(match.Groups["number"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        return match.Groups["unit"].Value.Equals("px", StringComparison.OrdinalIgnoreCase)
            ? number * 0.75
            : number;
    }

    private static string? ParseColor(string value)
    {
        value = value.Trim();
        if (value.StartsWith('#'))
        {
            var digits = value[1..];
            if (digits.Length == 3 && digits.All(Uri.IsHexDigit))
            {
                digits = string.Concat(digits.Select(c => new string(c, 2)));
            }

            return digits.Length == 6 && digits.All(Uri.IsHexDigit) ? "#" + digits.ToUpperInvariant() : null;
        }

        var rgb = Rgb.Match(value);
        if (!rgb.Success)
        {
            return null;
        }

        var channels = new[] { "r", "g", "b" }
            .Select(name => int.Parse(rgb.Groups[name].Value, CultureInfo.InvariantCulture)).ToArray();
        return channels.Any(c => c is < 0 or > 255)
            ? null
            : "#" + string.Concat(channels.Select(c => c.ToString("X2", CultureInfo.InvariantCulture)));
    }

    private static string? Attr(string attributes, string name)
    {
        if (attributes.Length == 0)
        {
            return null;
        }

        var match = Regex.Match(attributes,
            @"(?:^|\s)" + Regex.Escape(name) + @"\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))",
            RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var value = match.Groups[2].Success ? match.Groups[2].Value
            : match.Groups[3].Success ? match.Groups[3].Value
            : match.Groups[4].Value;
        return WebUtility.HtmlDecode(value);
    }
}
