using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Publishing;

/// <summary>
/// Маркеры маркированного списка: класс <c>marker-…</c> в <c>outputclass</c> у <c>ul</c> выбирает знак в «Авторе», в CSS
/// (HTML/PDF) и в DOCX. Набор общий для всех трёх выходов — новое значение достаточно добавить здесь.
/// </summary>
public static class ListMarkers
{
    /// <summary>Начало класса маркера.</summary>
    public const string Prefix = "marker-";

    /// <summary>
    /// Маркер: класс, ключ названия для меню, знак в тексте и вид CSS для стандартных (<c>disc</c>, <c>circle</c>, <c>square</c>);
    /// пустой знак — список без маркера.
    /// </summary>
    public sealed record Marker(string Token, string LabelKey, string Text, string? Standard = null)
    {
        /// <summary>Название для меню на языке интерфейса.</summary>
        public string Label => Loc.T(LabelKey);

        /// <summary>Правило CSS для сайта, PDF и предпросмотра: стандартный вид — <c>list-style-type</c>, свой знак — <c>::marker</c>.</summary>
        public string Css => Text.Length == 0
            ? $"ul.{Token} > li {{ list-style-type: none; }}"
            : Standard is { } standard
                ? $"ul.{Token} > li {{ list-style-type: {standard}; }}"
                : $"ul.{Token} > li::marker {{ content: \"{Text}\\00A0\"; }}";
    }

    /// <summary>Доступные маркеры — от обычного кружка до «без маркера».</summary>
    public static readonly IReadOnlyList<Marker> All = new[]
    {
        new Marker("marker-disc", "ListMarker_disc", "\u2022", "disc"),
        new Marker("marker-circle", "ListMarker_circle", "\u25CB", "circle"),
        new Marker("marker-square", "ListMarker_square", "\u25AA", "square"),
        new Marker("marker-dash", "ListMarker_dash", "\u2013"),
        new Marker("marker-arrow", "ListMarker_arrow", "\u2192"),
        new Marker("marker-check", "ListMarker_check", "\u2713"),
        new Marker("marker-star", "ListMarker_star", "\u2605"),
        new Marker("marker-triangle", "ListMarker_triangle", "\u25B8"),
        new Marker("marker-diamond", "ListMarker_diamond", "\u25C6"),
        new Marker("marker-plus", "ListMarker_plus", "+"),
        new Marker("marker-cross", "ListMarker_cross", "\u2715"),
        new Marker("marker-none", "ListMarker_none", string.Empty, "none")
    };

    /// <summary>Маркер списка по его классам; null — класс маркера не выбран.</summary>
    public static Marker? ForClasses(IEnumerable<string> classes)
    {
        var tokens = classes.ToList();
        return All.FirstOrDefault(marker => tokens.Contains(marker.Token));
    }

    /// <summary>Маркер списка <paramref name="list"/>; null — список с обычным маркером.</summary>
    public static Marker? For(DitaNode list) =>
        ForClasses((list.GetAttribute("outputclass") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Все правила CSS маркеров — добавляются к стилю публикации.</summary>
    public static string Css => string.Join("\n", All.Select(marker => marker.Css));
}
