using System.Globalization;
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Publishing;

/// <summary>
/// Номера заголовков и нумерованных абзацев при публикации HTML/PDF — как у списка заголовков
/// Word в DOCX (ГОСТ 2.105): абзац «пункт» получает номер на уровень ниже текущего заголовка
/// (во 2-й главе, 3-м подразделе — 2.3.1) и того же уровня, что следующий подзаголовок.
/// Один счётчик ведёт всё издание по порядку карты.
/// </summary>
public sealed class HeadingNumbering
{
    /// <summary>Класс нумерованного абзаца.</summary>
    public const string NumberedClass = "numbered";

    /// <summary>Сколько уровней можно задать нумерованному абзацу (numbered-1…numbered-9).</summary>
    public const int MaxLevel = 9;

    private readonly int[] _counts = new int[10];
    private int _level;
    private int _simple;

    public HeadingNumbering(bool numberHeadings, int depth)
    {
        NumberHeadings = numberHeadings;
        Depth = Math.Clamp(depth, 1, 9);
    }

    /// <summary>Заголовки нумеруются (настройка «Нумеровать заголовки»).</summary>
    public bool NumberHeadings { get; }

    /// <summary>Сколько уровней заголовков нумеруется.</summary>
    public int Depth { get; }

    /// <summary>Токен класса нумерованного абзаца: «numbered» (номер по заголовкам) или «numbered-N» (номер на уровне N).</summary>
    public static string Token(int level) => NumberedClass + "-" + Math.Clamp(level, 1, MaxLevel);

    /// <summary>Токен нумерации у абзаца (какой именно — «numbered» или «numbered-N»); null — абзац не нумерованный.</summary>
    public static string? TokenOf(DitaNode paragraph) =>
        (paragraph.GetAttribute("outputclass") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(token => token == NumberedClass ||
                                     (token.StartsWith(NumberedClass + "-", StringComparison.Ordinal) &&
                                      int.TryParse(token[(NumberedClass.Length + 1)..], out var level) && level is >= 1 and <= MaxLevel));

    public static bool IsNumbered(DitaNode paragraph) => TokenOf(paragraph) is not null;

    /// <summary>Явный уровень нумерованного абзаца (numbered-N); null — «по заголовкам» (numbered) или абзац не нумерованный.</summary>
    public static int? LevelOf(DitaNode paragraph) =>
        TokenOf(paragraph) is { } token && token.Length > NumberedClass.Length &&
        int.TryParse(token[(NumberedClass.Length + 1)..], out var level)
            ? level
            : null;

    /// <summary>
    /// Заголовок уровня <paramref name="level"/> (1 — глава): номер «2.3» или null (заголовки не
    /// нумеруются, уровень глубже настройки или заголовок «без номера»).
    /// </summary>
    public string? Heading(int level, bool unnumbered)
    {
        _simple = 0; // простая нумерация абзацев — заново в каждом разделе
        if (!NumberHeadings || unnumbered)
        {
            return null;
        }

        level = Math.Clamp(level, 1, 9);
        if (level > Depth)
        {
            return null;
        }

        _counts[level - 1]++;
        Array.Clear(_counts, level, _counts.Length - level);
        _level = level;
        return Join(level);
    }

    /// <summary>Номер нумерованного абзаца: «2.3.1» (заголовки нумеруются) или «1», «2»… в разделе.</summary>
    /// <param name="level">Явный уровень (numbered-N): 1 — «1», 2 — «1.1»…; null — «по заголовкам».</param>
    public string Paragraph(int? level = null)
    {
        if (level is { } explicitLevel)
        {
            // Как многоуровневый список Word: номер на выбранной ступени; пустые верхние ступени считаются единицами.
            var index = Math.Clamp(explicitLevel - 1, 0, MaxLevel - 1);
            _counts[index]++;
            Array.Clear(_counts, index + 1, _counts.Length - index - 1);
            for (var i = 0; i < index; i++)
            {
                if (_counts[i] == 0)
                {
                    _counts[i] = 1;
                }
            }

            return Join(index + 1);
        }

        if (!NumberHeadings)
        {
            return (++_simple).ToString(CultureInfo.InvariantCulture);
        }

        var index2 = Math.Min(_level, 8);
        _counts[index2]++;
        Array.Clear(_counts, index2 + 1, _counts.Length - index2 - 1);
        return Join(index2 + 1);
    }

    private string Join(int count) =>
        string.Join(".", _counts.Take(count).Select(c => c.ToString(CultureInfo.InvariantCulture)));
}
