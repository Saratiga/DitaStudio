# Личный словарь орфографии — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Красное подчёркивание ошибочного слова получает команду «Добавить в словарь», которая сохраняет слово в личном словаре пользователя и сразу убирает подчёркивание во всех редакторах.

**Architecture:** `UserWordDictionary` отвечает только за атомарное хранение личного набора слов. `SpellChecker` объединяет его со встроенными Hunspell-словарями; `BlockEditor` даёт команду в контекстном меню. Для тестов оба объекта внедряются в `AuthorView`, поэтому тест не пишет в реальный профиль пользователя.

**Tech Stack:** .NET 8, C#, xUnit, Avalonia.Headless.XUnit, WeCantSpell.Hunspell.

**Spec:** `docs/superpowers/specs/2026-12-22-author-clipboard-dictionary-tables-hints-design.md`, раздел «2. Личный словарь орфографии».

## Global Constraints

- Слово сохраняется между запусками и действует во всех проектах; встроенные словари в `Desktop/Dictionaries` не изменяются.
- Файл пользователя пишется только через `DitaStudio.Core.IO.AtomicFile`; каталог создаётся атомарной записью.
- До успешной записи слово не считается правильным; ошибка записи не роняет приложение и показывается пользователю.
- «Пропустить» остаётся отдельным исключением до конца сеанса. Удаления слов, импорта/экспорта и редактора словаря нет.
- Проверка регистронезависима, исходное написание сохраняется. Новые строки интерфейса добавляются в `src/DitaStudio.Core/Resources/Strings.resx` и `Strings.ru.resx`.

---

### Task 1: Атомарный личный словарь

**Files:**
- Create: `src/DitaStudio.Presentation/Authoring/UserWordDictionary.cs`
- Test: `tests/DitaStudio.Desktop.Tests/UserWordDictionaryTests.cs`

**Interfaces:**
- Consumes: `AtomicFile.WriteAllText(string path, string text, Encoding encoding)`.
- Produces: `enum AddWordResult { Added, AlreadyExists, Failed }`; `UserWordDictionary(string path)`; `bool Contains(string word)`; `AddWordResult Add(string word)`; `static UserWordDictionary Default { get; }`.

- [ ] **Step 1: Написать падающие проверки хранилища.**

```csharp
public sealed class UserWordDictionaryTests
{
    private static string TempFile() => Path.Combine(
        Path.GetTempPath(), "DitaStudioDictionaryTests", Guid.NewGuid().ToString("N"), "words.txt");

    [Fact]
    public void AddedWord_SurvivesNewInstance_AndIsCaseInsensitive()
    {
        var path = TempFile();
        Assert.Equal(AddWordResult.Added, new UserWordDictionary(path).Add("документацыя"));
        var reopened = new UserWordDictionary(path);
        Assert.True(reopened.Contains("ДОКУМЕНТАЦЫЯ"));
        Assert.Equal(AddWordResult.AlreadyExists, reopened.Add("Документацыя"));
        Assert.Equal("документацыя", File.ReadAllText(path).Trim());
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
}
```

- [ ] **Step 2: Убедиться, что тесты падают из-за отсутствующего типа.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~UserWordDictionaryTests`

Expected: `CS0246`, тип `UserWordDictionary` не найден.

- [ ] **Step 3: Реализовать хранилище.**

```csharp
namespace DitaStudio.Presentation.Authoring;

public enum AddWordResult { Added, AlreadyExists, Failed }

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
```

Добавьте `using System.Text; using DitaStudio.Core.IO;` в начало файла. Если `Add` должен возвращать `Failed` при `ArgumentException`/`PathTooLongException`, включите их в фильтр; проверьте это отдельным тестом с путём, указывающим на существующий каталог вместо файла, и проверьте, что `Contains` остаётся `false`.

- [ ] **Step 4: Добиться зелёного результата и зафиксировать задачу.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~UserWordDictionaryTests`

Expected: все проверки нового класса PASS.

```pwsh
git add src/DitaStudio.Presentation/Authoring/UserWordDictionary.cs tests/DitaStudio.Desktop.Tests/UserWordDictionaryTests.cs
git commit -m "feat: add atomic personal spelling dictionary"
```

### Task 2: Подключить личный словарь к SpellChecker

**Files:**
- Modify: `src/DitaStudio.Presentation/Authoring/SpellChecker.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/SpellCheckerTests.cs`

**Interfaces:**
- Consumes: `UserWordDictionary.Contains`, `UserWordDictionary.Add`.
- Produces: `SpellChecker(string directory, UserWordDictionary? userWords = null)`; `AddWordResult TryAddUserWord(string word)`; `bool IsUserWord(string word)`. `Changed` возникает только после изменения набора, пригодного для проверки.

- [ ] **Step 1: Написать тесты интеграции.**

```csharp
[Fact]
public void AddedUserWord_IsAcceptedByACheckerLoadedAgain()
{
    var dir = Path.Combine(AppContext.BaseDirectory, "Dictionaries");
    var path = Path.Combine(Path.GetTempPath(), "DitaStudioDictionaryTests",
        Guid.NewGuid().ToString("N") + ".txt");
    var first = new SpellChecker(dir, new UserWordDictionary(path));
    first.EnsureLoadedAsync().Wait(TimeSpan.FromSeconds(60));
    Assert.False(first.Check("документацыя"));
    Assert.Equal(AddWordResult.Added, first.TryAddUserWord("документацыя"));
    Assert.True(first.Check("документацыя"));
    Assert.True(first.Check("Документацыя"));

    var second = new SpellChecker(dir, new UserWordDictionary(path));
    second.EnsureLoadedAsync().Wait(TimeSpan.FromSeconds(60));
    Assert.True(second.Check("документацыя"));
}

[Fact]
public void FailedUserWordWrite_DoesNotMakeWordCorrect()
{
    var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir); // путь словаря — каталог, запись файла невозможна
    var checker = new SpellChecker(Path.Combine(AppContext.BaseDirectory, "Dictionaries"),
        new UserWordDictionary(dir));
    checker.EnsureLoadedAsync().Wait(TimeSpan.FromSeconds(60));
    Assert.Equal(AddWordResult.Failed, checker.TryAddUserWord("документацыя"));
    Assert.False(checker.Check("документацыя"));
}
```

- [ ] **Step 2: Запустить тесты и увидеть отсутствие нового конструктора/метода.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~AddedUserWord_IsAcceptedByACheckerLoadedAgain|FullyQualifiedName~FailedUserWordWrite`

Expected: FAIL компиляции на `TryAddUserWord`/новом конструкторе.

- [ ] **Step 3: Внести минимальные изменения в `SpellChecker`.**

Добавьте поле `private readonly UserWordDictionary _userWords;`. Существующий конструктор `public SpellChecker(string directory)` делегирует в `this(directory, UserWordDictionary.Default)`. В `Check` после проверки включённости и готовности, но до `_ignored`/встроенного словаря, верните `true`, если `_userWords.Contains(word)`. `TryAddUserWord`:

```csharp
public AddWordResult TryAddUserWord(string word)
{
    var result = _userWords.Add(word);
    if (result != AddWordResult.Failed)
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }
    return result;
}
```

Существующий `Ignore` и `_ignored` не объединяйте с личным словарём. `Default` инициализируется с `UserWordDictionary.Default`.

- [ ] **Step 4: Прогнать весь раздел орфографии.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~SpellCheckerTests`

Expected: старые и новые тесты PASS, встроенные словари не изменились.

```pwsh
git add src/DitaStudio.Presentation/Authoring/SpellChecker.cs tests/DitaStudio.Desktop.Tests/SpellCheckerTests.cs
git commit -m "feat: teach spell checker the persistent user dictionary"
```

### Task 3: Команда в меню и внедряемый checker для UI-теста

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs` (конструктор, `BuildContextMenu`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs` (свойство `SpellChecker`, проброс в CreateEditor)
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`, `Strings.ru.resx`
- Test: `tests/DitaStudio.Desktop.Tests/SpellCheckerTests.cs`

**Interfaces:**
- Consumes: `SpellChecker.TryAddUserWord`, `BlockEditor(BuildContextMenu)`, `AuthorView.CreateEditor`.
- Produces: `public SpellChecker Spelling { get; set; } = SpellChecker.Default` на `AuthorView`; `BlockEditor(InlineContent content, SpellChecker? spellChecker = null)`; `event EventHandler<string>? StatusMessage` на `BlockEditor`; пункт «Добавить в словарь» в меню только при найденном `Misspelling`.

- [ ] **Step 1: Добавить headless-проверку полного сценария.**

```csharp
[AvaloniaFact]
public void AddToDictionary_RemovesUnderlineInEveryOpenEditor_AndPersists()
{
    var path = Path.Combine(Path.GetTempPath(), "DitaStudioDictionaryTests",
        Guid.NewGuid().ToString("N") + ".txt");
    var user = new UserWordDictionary(path);
    var checker = new SpellChecker(Path.Combine(AppContext.BaseDirectory, "Dictionaries"), user);
    checker.EnsureLoadedAsync().Wait(TimeSpan.FromSeconds(60));
    var document = DitaDocument.Parse(
        "<concept id=\"c\"><title>T</title><conbody><p>документацыя</p><p>документацыя</p></conbody></concept>");
    var author = new AuthorView { Spelling = checker };
    author.Load(document);
    var window = new Window { Width = 800, Height = 400, Content = author };
    window.Show();
    Dispatcher.UIThread.RunJobs();

    var editors = document.Root.Descendants().Where(n => n.Name == "p").Select(p => author.EditorFor(p)!).ToList();
    Assert.All(editors, e => Assert.NotEmpty(e.Misspellings));
    var menu = editors[0].BuildContextMenu(2);
    var add = menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Добавить в словарь");
    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
    editors[0].Flush();
    Dispatcher.UIThread.RunJobs();

    Assert.Empty(editors[0].Misspellings);
    Assert.Empty(editors[1].Misspellings);
    Assert.True(new UserWordDictionary(path).Contains("документацыя"));
    window.Close();
}
```

Не используйте `SpellChecker.Default` в этом тесте.

- [ ] **Step 2: Убедиться, что тест падает: пункта нет.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~AddToDictionary_RemovesUnderlineInEveryOpenEditor`

Expected: `Single` не находит пункт «Добавить в словарь».

- [ ] **Step 3: Пробросить checker и добавить команду.**

В `BlockEditor` замените чтения `SpellChecker.Default` на поле, переданное конструктором. В `AuthorView` добавьте свойство `Spelling` и передайте его в `new BlockEditor(content, Spelling)`; диалог сносок может оставить значение по умолчанию. В `BuildContextMenu` после `ignore`:

```csharp
var addToDictionary = new MenuItem { Header = Loc.T("Author_AddToDictionary") };
addToDictionary.Click += (_, _) =>
{
    switch (SpellChecker.TryAddUserWord(text))
    {
        case AddWordResult.Added:
            StatusMessage?.Invoke(this, Loc.T("Author_WordAddedToDictionary", text));
            break;
        case AddWordResult.AlreadyExists:
            StatusMessage?.Invoke(this, Loc.T("Author_WordAlreadyInDictionary", text));
            break;
        case AddWordResult.Failed:
            StatusMessage?.Invoke(this, Loc.T("Author_WordDictionaryWriteFailed"));
            break;
    }
};
items.Add(addToDictionary);
```

Тексты ресурсов: `Author_AddToDictionary` — «Добавить в словарь» / “Add to dictionary”; `Author_WordAddedToDictionary` — «Слово „{0}“ добавлено в словарь.» / “The word “{0}” was added to the dictionary.”; `Author_WordAlreadyInDictionary` — «Слово уже есть в словаре.»; `Author_WordDictionaryWriteFailed` — «Не удалось сохранить личный словарь; слово не добавлено.». В `AuthorView.CreateEditor` подпишитесь на `editor.StatusMessage += (_, message) => StatusRequested?.Invoke(this, message);`.

- [ ] **Step 4: Проверить успех, ошибку записи и повтор.**

Добавьте в тот же тестовый класс два факта: после добавления того же слова пункт сообщает «уже есть» и файл не дублирует строку; при пути словаря, указывающем на каталог, `Misspellings` остаётся непустым и приходит сообщение об ошибке. Запустите:

`dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~SpellCheckerTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Desktop.Tests/SpellCheckerTests.cs
git commit -m "feat: add spell-checked word to personal dictionary from editor menu"
```

### Task 4: Руководство и итоговая проверка потока

**Files:**
- Modify: `USAGE.md`, `samples/DitaStudioGuide` и `samples/DitaStudioBeginnerGuide` в месте раздела об орфографии
- Verify: весь `DitaStudio.sln`

- [ ] **Step 1: Описать команду там, где уже описана проверка орфографии.**

Укажите: правый щелчок по красному подчёркиванию → «Добавить в словарь»; слово действует во всех проектах и после перезапуска; «Пропустить» действует только до конца сеанса; личный словарь хранится отдельно от проекта. Не обещайте удаление или просмотр словаря.

- [ ] **Step 2: Собрать и прогнать все затронутые проверки.**

Run: `dotnet build DitaStudio.sln -c Debug`

Expected: 0 ошибок.

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~SpellCheckerTests|FullyQualifiedName~UserWordDictionaryTests`

Expected: PASS.

Run: `dotnet test tests/DitaStudio.Tests`

Expected: PASS; `LocalizationChecks` подтверждает наличие новых ключей в обоих языках и `SampleProjectsTests` — руководства.

```pwsh
git add USAGE.md samples/DitaStudioGuide samples/DitaStudioBeginnerGuide
git commit -m "docs: explain the personal spelling dictionary"
```
