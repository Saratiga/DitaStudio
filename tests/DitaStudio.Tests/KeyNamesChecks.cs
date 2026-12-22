using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyNamesTests()
    {
        Section("Ключи: нормализация пользовательского имени и токены @keys");

        Check(KeyNames.Normalize("  мой   ключ\t2  ") == "мой_ключ_2",
            "края обрезаны, серия пробельных символов стала одним подчёркиванием");
        Check(KeyNames.Normalize("Мой-Ключ") == "Мой-Ключ",
            "регистр, кириллица и дефис сохраняются");
        Check(KeyNames.Normalize("a__b") == "a__b",
            "существующие подчёркивания не схлопываются");
        Check(KeyNames.Normalize(" \t\r\n ") == string.Empty,
            "имя только из пробельных символов нормализуется в пустое");
        Check(KeyNames.Tokens("alpha  beta\tКлюч").SequenceEqual(new[] { "alpha", "beta", "Ключ" }),
            "существующий @keys читается как отдельные токены");
        Check(KeyNames.ReplaceToken("alpha beta gamma", "beta", "мой_ключ") == "alpha мой_ключ gamma",
            "заменяется только выбранный токен, порядок остальных сохраняется");
        Check(KeyNames.ReplaceToken("alpha beta", "BETA", "x") == "alpha beta",
            "сравнение токенов регистрозависимое: отсутствующий токен не меняется");
        Check(KeyNames.RemoveToken("alpha beta gamma", "beta") == "alpha gamma",
            "удаляется только один токен");
        Check(KeyNames.RemoveToken("alpha", "alpha") is null,
            "null означает, что атрибут keys исчерпан и должен быть удалён");
        Check(KeyNames.RemoveToken("alpha beta", "gamma") == "alpha beta",
            "отсутствующий токен не меняет атрибут");
    }
}
