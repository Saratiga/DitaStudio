using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Личный словарь орфографии: атомарная запись, регистронезависимое сравнение,
/// сохранение исходного написания и поведение при ошибках записи.</summary>
public sealed class UserWordDictionaryTests
{
    private static string TempFile() => Path.Combine(
        Path.GetTempPath(), "DitaStudioDictionaryTests", Guid.NewGuid().ToString("N"), "words.txt");

    [Fact]
    public void AddedWord_SurvivesNewInstance_AndIsCaseInsensitive()
    {
        var path = TempFile();
        Assert.Equal(AddWordResult.Added, new UserWordDictionary(path).Add("документация"));
        var reopened = new UserWordDictionary(path);
        Assert.True(reopened.Contains("ДОКУМЕНТАЦИЯ"));
        Assert.Equal(AddWordResult.AlreadyExists, reopened.Add("Документация"));
        Assert.Equal("документация", File.ReadAllText(path).Trim());
    }

    [Fact]
    public void ExistingFile_KeepsOtherWords_AndSkipsBlankLines()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "Альфа\n\n  бета  \n");
        var dictionary = new UserWordDictionary(path);
        Assert.True(dictionary.Contains("альфа"));
        Assert.True(dictionary.Contains("бета"));
        Assert.Equal(AddWordResult.Failed, dictionary.Add("   "));
        Assert.Equal(AddWordResult.Added, dictionary.Add("гамма"));
        Assert.Equal(new[] { "Альфа", "бета", "гамма" }, File.ReadAllLines(path));
    }

    [Fact]
    public void WriteFailure_DoesNotMarkWordAsCorrect()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "DitaStudioDictionaryTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        // Путь указывает на каталог, а не на файл — запись должна завершиться неудачей.
        var dictionary = new UserWordDictionary(directory);
        Assert.Equal(AddWordResult.Failed, dictionary.Add("слово"));
        Assert.False(dictionary.Contains("слово"));
    }
}
