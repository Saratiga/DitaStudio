using System.Text;
using DitaStudio.Core.IO;

namespace DitaStudio.Presentation.Authoring;

/// <summary>Итог попытки добавить слово в личный словарь.</summary>
public enum AddWordResult { Added, AlreadyExists, Failed }

/// <summary>
/// Личный словарь орфографии: одно слово в строке UTF-8, общий для всех проектов и
/// сохраняемый между запусками. Сравнение — без учёта регистра, исходное написание
/// сохраняется. Файл пишется только через <see cref="AtomicFile"/>, поэтому неудачная
/// запись не обрезает словарь и не помечает слово «правильным». Встроенные словари
/// не затрагиваются.
/// </summary>
public sealed class UserWordDictionary
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private readonly string _path;
    private readonly object _gate = new();
    private HashSet<string> _words;

    public static UserWordDictionary Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "user-dictionary.txt"));

    public UserWordDictionary(string path)
    {
        _path = Path.GetFullPath(path);
        _words = Load();
    }

    public bool Contains(string word)
    {
        var normalized = Normalize(word);
        lock (_gate) return normalized.Length > 0 && _words.Contains(normalized);
    }

    public AddWordResult Add(string word)
    {
        var normalized = Normalize(word);
        if (normalized.Length == 0) return AddWordResult.Failed;
        lock (_gate)
        {
            if (_words.Contains(normalized)) return AddWordResult.AlreadyExists;
            var next = new HashSet<string>(_words, StringComparer.OrdinalIgnoreCase) { normalized };
            try
            {
                var text = string.Join(Environment.NewLine,
                    next.OrderBy(w => w, StringComparer.OrdinalIgnoreCase)) + Environment.NewLine;
                AtomicFile.WriteAllText(_path, text, Utf8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return AddWordResult.Failed;
            }
            _words = next;
            return AddWordResult.Added;
        }
    }

    private HashSet<string> Load()
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(_path))
                foreach (var line in File.ReadLines(_path, Utf8))
                {
                    var value = Normalize(line);
                    if (value.Length > 0) words.Add(value);
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Нечитаемый личный словарь — пустой набор; встроенная орфография продолжает работать.
        }
        return words;
    }

    private static string Normalize(string? word) => (word ?? string.Empty).Trim();
}
