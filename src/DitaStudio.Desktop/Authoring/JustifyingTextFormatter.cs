using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Rendering;

namespace DitaStudio.Desktop.Authoring;

/// <summary>
/// Обёртка <see cref="TextFormatter"/>, выравнивающая по ширине основной текст блоков «Автора».
/// AvaloniaEdit размечает строки напрямую через <c>TextFormatter.FormatLine</c>, минуя
/// <see cref="TextLayout"/>, поэтому штатный <c>TextFormatterImpl</c> выравнивание по ширине
/// сам не делает: <c>TextAlignment.Justify</c> у него лишь сдвигает строку, но не растягивает
/// пробелы. Здесь для строк зарегистрированного <see cref="BlockEditor"/> с
/// <see cref="BlockEditor.JustifyParagraph"/> после разметки вызывается <c>line.Justify(...)</c>
/// тем же межсловным выравниванием (внутренний <c>InterWordJustification</c>), что и у
/// <see cref="Avalonia.Controls.TextBlock"/>.
/// </summary>
public sealed class JustifyingTextFormatter : TextFormatter
{
    private static readonly ConditionalWeakTable<TextView, BlockEditor> Registered = new();
    private static bool _installed;

    // Внутренний InterWordJustification из Avalonia.Base — то же выравнивание, что использует TextBlock.
    private static readonly ConstructorInfo? JustifierCtor =
        typeof(TextFormatter).Assembly.GetType("Avalonia.Media.TextFormatting.InterWordJustification")
            ?.GetConstructor(new[] { typeof(double) });

    private readonly TextFormatter _inner;

    private JustifyingTextFormatter(TextFormatter inner) => _inner = inner;

    /// <summary>Идемпотентно подменяет <see cref="TextFormatter.Current"/> этой обёрткой.</summary>
    public static void Install()
    {
        if (_installed || TextFormatter.Current is JustifyingTextFormatter)
        {
            _installed = true;
            return;
        }

        var wrapper = new JustifyingTextFormatter(TextFormatter.Current);

        // AvaloniaLocator помечен [PrivateApi] и в ref-сборке недоступен, поэтому регистрируем
        // обёртку через отражение: то же, что AvaloniaLocator.CurrentMutable.Bind<TextFormatter>()
        // .ToConstant(wrapper). Если внутренний API Avalonia изменился — остаёмся без выравнивания,
        // но приложение не падает.
        try
        {
            var locatorType = typeof(TextFormatter).Assembly.GetType("Avalonia.AvaloniaLocator");
            var currentMutable = locatorType?.GetProperty("CurrentMutable",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var locator = currentMutable?.GetValue(null);

            var bind = locatorType?.GetMethod("Bind")?.MakeGenericMethod(typeof(TextFormatter));
            var registration = bind?.Invoke(locator, null);
            var toConstant = registration?.GetType().GetMethod("ToConstant")
                ?.MakeGenericMethod(typeof(JustifyingTextFormatter));
            toConstant?.Invoke(registration, new object[] { wrapper });
        }
        catch (Exception)
        {
            // Изменился внутренний API Avalonia — выравнивание не включается.
        }

        // Флаг только если подмена действительно произошла: при сбое отражения повторный Install
        // попробует снова, а не молча потеряет выравнивание навсегда.
        _installed = TextFormatter.Current is JustifyingTextFormatter;
    }

    internal static void Register(TextView view, BlockEditor editor) => Registered.AddOrUpdate(view, editor);

    public override TextLine? FormatLine(ITextSource textSource, int firstTextSourceIndex,
        double paragraphWidth, TextParagraphProperties paragraphProperties, TextLineBreak? previousLineBreak = null)
    {
        var line = _inner.FormatLine(textSource, firstTextSourceIndex, paragraphWidth, paragraphProperties, previousLineBreak);

        // Растягиваются только не-последние строки абзаца (у которых есть продолжение переноса):
        // последнюю строку по ширине не выравнивают.
        if (line is not null && JustifierCtor is not null && ShouldJustify(textSource)
            && line.TextLineBreak is { TextEndOfLine: null })
        {
            try
            {
                line.Justify((JustificationProperties)JustifierCtor.Invoke(new object[] { paragraphWidth }));
            }
            catch (Exception)
            {
                // Строка остаётся неоправданной, но раскладка редактора не падает.
            }
        }

        return line;
    }

    // Свойство «TextView» у внутреннего VisualLineTextSource ищем один раз на тип источника —
    // раскладка строки идёт часто, повторное отражение на каждый вызов FormatLine ни к чему.
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> TextViewProperty = new();

    private static bool ShouldJustify(ITextSource textSource)
    {
        // VisualLineTextSource (внутренний тип AvaloniaEdit) отдаёт свой TextView публичным свойством.
        var view = TextViewProperty.GetOrAdd(textSource.GetType(), static type => type.GetProperty("TextView"))
            ?.GetValue(textSource) as TextView;
        return view is not null && Registered.TryGetValue(view, out var editor) && editor.JustifyParagraph;
    }
}
