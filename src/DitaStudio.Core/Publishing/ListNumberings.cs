using System.Globalization;
using System.Text;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Publishing;

/// <summary>Формат номеров нумерованного списка — общий для CSS и Word.</summary>
public enum ListNumberingKind
{
    None,
    Decimal,
    LowerLetter,
    UpperLetter,
    LowerRoman,
    UpperRoman
}

/// <summary>
/// Вид нумерации нумерованного списка: класс <c>number-…</c> в <c>outputclass</c> у <c>ol</c> выбирает формат номеров
/// в «Авторе», в CSS (HTML/PDF) и в DOCX. Набор — библиотека нумерации Word: нет, 1., 1), I., A., a), a., i.
/// </summary>
public static class ListNumberings
{
    /// <summary>Начало класса нумерации.</summary>
    public const string Prefix = "number-";

    /// <summary>Вариант нумерации: класс, ключ названия для меню, образец, формат, суффикс после числа и, для скобочных
    /// видов, имя своего счётчика CSS.</summary>
    public sealed record Style(string Token, string LabelKey, string Text, ListNumberingKind Kind, string Suffix, string CssType,
        string? CounterName = null)
    {
        /// <summary>Название для меню на языке интерфейса.</summary>
        public string Label => Loc.T(LabelKey);

        /// <summary>«Нет» — список без номеров.</summary>
        public bool None => Kind == ListNumberingKind.None;

        /// <summary>Правило CSS для сайта, PDF и предпросмотра.</summary>
        public string Css
        {
            get
            {
                if (None)
                {
                    return $"ol.{Token} > li {{ list-style-type: none; }}";
                }

                var rule = $"ol.{Token} > li {{ list-style-type: {CounterName ?? CssType}; }}";
                return CounterName is null
                    ? rule
                    : $"@counter-style {CounterName} {{ system: extends {CssType}; suffix: \"{Suffix} \"; }}\n{rule}";
            }
        }
    }

    /// <summary>Доступные виды нумерации — в порядке книжной библиотеки Word.</summary>
    public static readonly IReadOnlyList<Style> All = new[]
    {
        new Style("number-none", "Numbering_none", string.Empty, ListNumberingKind.None, string.Empty, "none"),
        new Style("number-decimal", "Numbering_decimal", "1.", ListNumberingKind.Decimal, ".", "decimal"),
        new Style("number-decimal-paren", "Numbering_decimalParen", "1)", ListNumberingKind.Decimal, ")", "decimal", "dita-decimal-paren"),
        new Style("number-upper-roman", "Numbering_upperRoman", "I.", ListNumberingKind.UpperRoman, ".", "upper-roman"),
        new Style("number-upper-alpha", "Numbering_upperAlpha", "A.", ListNumberingKind.UpperLetter, ".", "upper-alpha"),
        new Style("number-lower-alpha-paren", "Numbering_lowerAlphaParen", "a)", ListNumberingKind.LowerLetter, ")", "lower-alpha", "dita-lower-alpha-paren"),
        new Style("number-lower-alpha", "Numbering_lowerAlpha", "a.", ListNumberingKind.LowerLetter, ".", "lower-alpha"),
        new Style("number-lower-roman", "Numbering_lowerRoman", "i.", ListNumberingKind.LowerRoman, ".", "lower-roman")
    };

    /// <summary>Вид нумерации по классам списка; null — класс нумерации не выбран (обычная).</summary>
    public static Style? ForClasses(IEnumerable<string> classes)
    {
        var tokens = classes.ToList();
        return All.FirstOrDefault(style => tokens.Contains(style.Token));
    }

    /// <summary>Вид нумерации списка <paramref name="list"/>; null — обычная нумерация.</summary>
    public static Style? For(DitaNode list) =>
        ForClasses((list.GetAttribute("outputclass") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Все правила CSS нумерации — добавляются к стилю публикации.</summary>
    public static string Css => string.Join("\n", All.Select(style => style.Css));

    /// <summary>Номер для «Автора»: «3.», «III.», «c)»; пусто — «нет»; без класса — «3.». Нумерация с единицы.</summary>
    public static string FormatNumber(int number, Style? style)
    {
        if (style is null)
        {
            return number.ToString(CultureInfo.InvariantCulture) + ".";
        }

        if (style.None)
        {
            return string.Empty;
        }

        var text = style.Kind switch
        {
            ListNumberingKind.Decimal => number.ToString(CultureInfo.InvariantCulture),
            ListNumberingKind.LowerLetter => Alpha(number).ToLowerInvariant(),
            ListNumberingKind.UpperLetter => Alpha(number),
            ListNumberingKind.LowerRoman => Roman(number).ToLowerInvariant(),
            ListNumberingKind.UpperRoman => Roman(number),
            _ => number.ToString(CultureInfo.InvariantCulture)
        };
        return text + style.Suffix;
    }

    /// <summary>Текст номера пункта списка <paramref name="list"/> с порядковым номером <paramref name="number"/>.</summary>
    public static string TextFor(DitaNode list, int number) => FormatNumber(number, For(list));

    private static string Alpha(int number)
    {
        if (number <= 0)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        var builder = new StringBuilder();
        for (var n = number; n > 0; n = (n - 1) / 26)
        {
            builder.Insert(0, (char)('A' + (n - 1) % 26));
        }

        return builder.ToString();
    }

    private static string Roman(int number)
    {
        if (number <= 0)
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        var values = new (int Value, string Text)[]
        {
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
            (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")
        };
        var builder = new StringBuilder();
        foreach (var (value, text) in values)
        {
            while (number >= value)
            {
                builder.Append(text);
                number -= value;
            }
        }

        return builder.ToString();
    }
}
