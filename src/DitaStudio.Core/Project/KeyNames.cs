namespace DitaStudio.Core.Project;

/// <summary>Имя ключа из пользовательского поля и операции над токенами существующего атрибута keys.</summary>
public static class KeyNames
{
    /// <summary>Одно имя: края обрезаны, любая серия пробельных символов заменена одним «_».</summary>
    public static string Normalize(string? name) =>
        string.Join('_', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Токены @keys по правилам DITA: разделители — пробельные символы.</summary>
    public static IReadOnlyList<string> Tokens(string? keys) =>
        (keys ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Заменяет все вхождения выбранного токена; остальные имена и их порядок сохраняет.</summary>
    public static string? ReplaceToken(string? keys, string oldToken, string newName)
    {
        if (!Tokens(keys).Contains(oldToken, StringComparer.Ordinal))
        {
            return keys;
        }

        var replaced = Tokens(keys)
            .Select(token => string.Equals(token, oldToken, StringComparison.Ordinal) ? newName : token);
        return string.Join(' ', replaced);
    }

    /// <summary>Убирает токен. null — имён не осталось, атрибут keys надо удалить.</summary>
    public static string? RemoveToken(string? keys, string token)
    {
        var remaining = Tokens(keys)
            .Where(candidate => !string.Equals(candidate, token, StringComparison.Ordinal))
            .ToList();
        return remaining.Count == 0 ? null : string.Join(' ', remaining);
    }
}
