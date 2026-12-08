# Key Authoring (создание/редактирование ключей, видимость текста, выбор ключа) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сделать ключи полноценно доступными в режиме «Автор»: редактировать созданные ключи, видеть подставляемый текст ключа у пустого `keyref`, выбирать существующие ключи выпадающим списком в панели «Атрибуты», а также внести исправления из ревью.

**Architecture:** Вся чистая логика «тип ключа → узел `keydef`» и «разрешение текста ключа» живёт в ядре (`DitaStudio.Core`) и покрыта тестами; UI (диалог, панели, чипы «Автора») — тонкая обвязка над ней. Диалог создания ключа переиспользуется и для редактирования (с предзаполнением и проверкой дубликатов).

**Tech Stack:** C# / .NET 8, Avalonia UI 11.3, CommunityToolkit.Mvvm, xUnit (ядро) + Avalonia.Headless (интерфейс). Ядро без внешних зависимостей.

## Global Constraints

- Ядро (`src/DitaStudio.Core`) не должно зависеть от UI-фреймворков и от `DitaStudio.Presentation`/`Desktop`.
- Строки интерфейса — только через `Loc.T("...")`; новые ключи добавлять **в оба** файла: `src/DitaStudio.Core/Resources/Strings.resx` (англ.) и `Strings.ru.resx` (рус.).
- Новую логику ядра сопровождать проверкой в `tests/DitaStudio.Tests` (паттерн `CoreChecks` + `[Fact]` в `CoreTests.cs`); логику `Presentation`/`Desktop` — в `tests/DitaStudio.Desktop.Tests`.
- Команды вкладки «Карта» и «Ключей» работают с кэшированным документом проекта (`DitaProject.TryGetDocument`), как существующие `AddTopicref`/`AddTopichead`.
- Ключи в списках — корневая область (`project.Keys`), как на вкладке «Ключи»; вложенные `keyscope` и проекты-источники не перечисляются.
- Не вводить зависимости NuGet без необходимости.

---

### Task 1: Вынести маппинг «тип ключа → keydef» в ядро (исправление ревью №2)

**Files:**
- Modify: `src/DitaStudio.Core/Project/KeyDefinition.cs`
- Modify: `src/DitaStudio.Presentation/Services/DialogModels.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs`
- Test: `tests/DitaStudio.Tests/KeysAndMapsChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Consumes: существующий `KeyDefinition.CreateKeydef(string keys, string? href = null, string? scope = null, string? format = null, string? keyword = null, string? navtitle = null)` (уже в коде).
- Produces:
  - `enum DitaStudio.Core.Project.KeyKind { Text, Topic, External, Image, Glossary }`
  - `DitaStudio.Core.Project.KeyDefinition.CreateKeydef(KeyKind kind, string keys, string? href, string? text, string? mapPath)` → `DitaNode`
  - `KeyCreateResult.Kind` теперь имеет тип `DitaStudio.Core.Project.KeyKind` (перемещён из Presentation).

- [ ] **Step 1: Написать падающий тест маппинга**

В `tests/DitaStudio.Tests/KeysAndMapsChecks.cs`, после `KeydefBuilderTests`, добавить:

```csharp
internal static void KeydefKindBuilderTests()
{
    Section("KeyDefinition.CreateKeydef(KeyKind, ...): маппинг типа в узел keydef");

    var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    var map = Path.Combine(root, "map.ditamap");

    try
    {
        var text = KeyDefinition.CreateKeydef(KeyKind.Text, "product", null, "СЕ207 R7", map);
        Check(text.FirstElement("topicmeta")?.FirstElement("keywords")?.FirstElement("keyword")?.InnerText == "СЕ207 R7",
            "текстовый ключ: значение в keywords/keyword");
        Check(text.GetAttribute("href") is null, "текстовый ключ без href");

        var topic = KeyDefinition.CreateKeydef(KeyKind.Topic, "install", Path.Combine(root, "tasks", "install.dita"), "Установка", map);
        Check(topic.GetAttribute("href") == "tasks/install.dita", "ссылка на топик: абсолютный путь пересчитан относительно карты");
        Check(topic.FirstElement("topicmeta")?.FirstElement("navtitle")?.InnerText == "Установка", "заголовок ссылки в navtitle");

        var topicRelative = KeyDefinition.CreateKeydef(KeyKind.Topic, "install2", "tasks/install.dita", null, map);
        Check(topicRelative.GetAttribute("href") == "tasks/install.dita", "уже относительный href не пересчитывается (режим редактирования)");

        var external = KeyDefinition.CreateKeydef(KeyKind.External, "site", "https://example.com", "сайт", map);
        Check(external.GetAttribute("href") == "https://example.com" &&
              external.GetAttribute("scope") == "external" && external.GetAttribute("format") == "html",
            "внешний адрес: href/scope/format");

        var image = KeyDefinition.CreateKeydef(KeyKind.Image, "logo", Path.Combine(root, "images", "logo.png"), null, map);
        Check(image.GetAttribute("href") == "images/logo.png" && image.GetAttribute("format") == "png",
            "изображение: относительный путь и format из расширения");

        var glossary = KeyDefinition.CreateKeydef(KeyKind.Glossary, "plc", Path.Combine(root, "glossary", "plc.dita"), null, map);
        Check(glossary.GetAttribute("href") == "glossary/plc.dita" && glossary.GetAttribute("format") is null,
            "глоссарий: href без format");
    }
    finally
    {
        try { Directory.Delete(root, true); } catch { }
    }
}
```

Зарегистрировать тест в `tests/DitaStudio.Tests/CoreTests.cs` (после `KeydefBuilderTests`):

```csharp
    [Fact] public void KeydefKindBuilderTests() => Run(CoreChecks.KeydefKindBuilderTests);
```

- [ ] **Step 2: Запустить тест — он должен упасть**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~KeydefKindBuilderTests`
Expected: FAIL — `KeyKind` не существует в `DitaStudio.Core.Project` (CS0103) / нет перегрузки `CreateKeydef(KeyKind, ...)`.

- [ ] **Step 3: Реализовать `KeyKind` и перегрузку в ядре**

В `src/DitaStudio.Core/Project/KeyDefinition.cs` добавить enum перед классом и перегрузку после существующего `CreateKeydef`:

```csharp
/// <summary>Тип ключа — что стоит за именем в <c>keydef</c>.</summary>
public enum KeyKind
{
    Text,
    Topic,
    External,
    Image,
    Glossary
}
```

```csharp
    /// <summary>
    /// Собирает <c>keydef</c> по типу ключа. <paramref name="href"/> — путь файла («Топик»/«Изображение»/
    /// «Глоссарий», пересчитывается относительно <paramref name="mapPath"/>, если задан абсолютным) или внешний адрес;
    /// <paramref name="text"/> — текст ключа («Текст»), заголовок ссылки («Топик») или текст внешней ссылки.
    /// </summary>
    public static DitaNode CreateKeydef(KeyKind kind, string keys, string? href, string? text, string? mapPath)
    {
        string? h = null, scope = null, format = null, keyword = null, navtitle = null;
        switch (kind)
        {
            case KeyKind.Text:
                keyword = text;
                break;
            case KeyKind.Topic:
                h = Relativize(mapPath, href);
                navtitle = EmptyToNull(text);
                break;
            case KeyKind.External:
                h = href;
                scope = "external";
                format = "html";
                keyword = EmptyToNull(text);
                break;
            case KeyKind.Image:
                h = Relativize(mapPath, href);
                format = ImageFormatOf(href);
                break;
            case KeyKind.Glossary:
                h = Relativize(mapPath, href);
                break;
        }

        return CreateKeydef(keys, h, scope, format, keyword, navtitle);
    }

    private static string? Relativize(string? mapPath, string? href)
    {
        if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(mapPath) || RefResolver.IsExternal(href))
        {
            return href;
        }

        return System.IO.Path.IsPathRooted(href) ? RefResolver.MakeRelative(mapPath, href) : href;
    }

    private static string? EmptyToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static string? ImageFormatOf(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        var ext = System.IO.Path.GetExtension(href).TrimStart('.').ToLowerInvariant();
        return ext is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp" ? ext : null;
    }
```

- [ ] **Step 4: Убрать дублирующий enum из Presentation**

В `src/DitaStudio.Presentation/Services/DialogModels.cs` удалить блок:

```csharp
/// <summary>Тип создаваемого ключа — что будет стоять за именем в <c>keydef</c>.</summary>
public enum KeyKind
{
    Text,
    Topic,
    External,
    Image,
    Glossary
}
```

(`KeyCreateResult.Kind` продолжит ссылаться на `KeyKind` из `DitaStudio.Core.Project` — файл уже имеет `using DitaStudio.Core.Project;`.)

- [ ] **Step 5: Упростить `BuildKeydef` в MapViewModel**

В `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs` заменить тело `BuildKeydef` и удалить `ImageFormatOf`:

```csharp
    /// <summary>Превращает результат диалога в узел <c>keydef</c>; пути файлов пересчитываются относительно карты в ядре.</summary>
    private static DitaNode BuildKeydef(string mapPath, KeyCreateResult result) =>
        KeyDefinition.CreateKeydef(result.Kind, result.Keys, result.Href, result.Text, mapPath);
```

- [ ] **Step 6: Запустить тесты ядра — должны пройти**

Run: `dotnet test tests/DitaStudio.Tests --filter "FullyQualifiedName~KeydefKindBuilderTests|FullyQualifiedName~KeydefBuilderTests"`
Expected: PASS (оба раздела).

- [ ] **Step 7: Сборка решения**

Run: `dotnet build DitaStudio.sln -c Debug`
Expected: 0 ошибок (предупреждения, не относящиеся к правкам, допустимы).

- [ ] **Step 8: Commit**

```bash
git add src/DitaStudio.Core/Project/KeyDefinition.cs src/DitaStudio.Presentation/Services/DialogModels.cs src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs tests/DitaStudio.Tests/KeysAndMapsChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "refactor: move key kind mapping into Core KeyDefinition"
```

---

### Task 2: Выпадающий список ключей для `keyref`/`conkeyref` в панели «Атрибуты»

**Files:**
- Modify: `src/DitaStudio.Presentation/ViewModels/SidePanelsViewModel.cs`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`

**Interfaces:**
- Consumes: `SidePanelsViewModel._workspace` (`IWorkspace.Project` → `DitaProject.Keys`).
- Produces: `public IReadOnlyList<string> SidePanelsViewModel.KeyNames`; `AttributeRowViewModel.Values` для `keyref`/`conkeyref` — список имён ключей (существующий editable ComboBox `IsEnumeration` показывает его автоматически).

- [ ] **Step 1: Написать падающий headless-тест**

В `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs` добавить (файл уже имеет `using` для `DitaStudio.Core.Model` и `DitaStudio.Desktop.Views`):

```csharp
[AvaloniaFact]
public async Task KeyrefAttribute_OffersExistingKeys()
{
    var (window, vm) = await OpenAsync();
    var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;

    var keyword = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "keyword");
    Assert.True(pane.FocusNode(keyword));
    vm.SidePanels.RefreshAttributes();

    vm.SidePanels.AddAttribute("keyref");
    var row = vm.SidePanels.Attributes.First(a => a.Name == "keyref");
    Assert.True(row.IsEnumeration, "keyref показывается выпадающим списком, а не только полем ввода");
    Assert.Contains("product-name", row.Values);
    window.Close();
}
```

- [ ] **Step 2: Запустить тест — должен упасть**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~KeyrefAttribute_OffersExistingKeys`
Expected: FAIL — `row.IsEnumeration` false (список `Values` пуст).

- [ ] **Step 3: Добавить `KeyNames` в SidePanelsViewModel**

В `src/DitaStudio.Presentation/ViewModels/SidePanelsViewModel.cs` после `HasProject` добавить:

```csharp
    /// <summary>Имена ключей активного проекта — для выпадающего списка @keyref/@conkeyref.</summary>
    public IReadOnlyList<string> KeyNames => _workspace.Project is { } project
        ? project.Keys.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList()
        : Array.Empty<string>();
```

- [ ] **Step 4: Направить `keyref`/`conkeyref` на список ключей**

В том же файле, в конструкторе `AttributeRowViewModel`, заменить строку:

```csharp
        Values = def is { Type: AttrType.Enumeration } ? def.Values : Array.Empty<string>();
```

на:

```csharp
        Values = name is "keyref" or "conkeyref"
            ? owner.KeyNames
            : def is { Type: AttrType.Enumeration } ? def.Values : Array.Empty<string>();
```

- [ ] **Step 5: Запустить тест — должен пройти**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~KeyrefAttribute_OffersExistingKeys`
Expected: PASS.

- [ ] **Step 6: Прогон всего набора интерфейсных тестов**

Run: `dotnet test tests/DitaStudio.Desktop.Tests`
Expected: PASS (все существующие + новый).

- [ ] **Step 7: Commit**

```bash
git add src/DitaStudio.Presentation/ViewModels/SidePanelsViewModel.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "feat: offer existing keys in the keyref/conkeyref attribute field"
```

---

### Task 3: Показывать текст ключа у пустого `keyref` в «Авторе»

**Files:**
- Modify: `src/DitaStudio.Presentation/Authoring/InlineContent.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs`
- Modify: `src/DitaStudio.Desktop/Views/DocumentView.cs`
- Test: create `tests/DitaStudio.Desktop.Tests/KeyChipLabelTests.cs`

**Interfaces:**
- Consumes: `DitaProject.ResolveKey(string)?.KeyText`.
- Produces:
  - `InlineContent.DescribeChip(DitaNode node, Func<string, string?>? resolveKeyText = null)`
  - `BlockEditor.KeyTextResolver` (`Func<string, string?>?`) — разрешает имя ключа в текст.
  - `AuthorView.Project` (`DitaProject?`).

- [ ] **Step 1: Написать падающий тест подписи плашки**

Создать `tests/DitaStudio.Desktop.Tests/KeyChipLabelTests.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class KeyChipLabelTests
{
    [Fact]
    public void DescribeChip_ResolvesEmptyKeyrefText()
    {
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-model");

        Assert.Equal("СЕ207 R7", InlineContent.DescribeChip(keyword, key => "СЕ207 R7"));
    }

    [Fact]
    public void DescribeChip_UnresolvedKeyrefShowsKeyName()
    {
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "no-such-key");

        Assert.Equal("◆ no-such-key", InlineContent.DescribeChip(keyword, _ => null));
    }

    [Fact]
    public void DescribeChip_NonEmptyElementKeepsItsText()
    {
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-model");
        keyword.SetText("Свой текст");

        var label = InlineContent.DescribeChip(keyword, key => "СЕ207 R7");
        Assert.Contains("Свой текст", label);
    }
}
```

- [ ] **Step 2: Запустить тест — должен упасть**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~KeyChipLabelTests`
Expected: FAIL — `DescribeChip` не принимает второй аргумент (CS1501).

- [ ] **Step 3: Добавить резолвер в `DescribeChip`**

В `src/DitaStudio.Presentation/Authoring/InlineContent.cs` изменить сигнатуру и хвост метода:

```csharp
    public static string DescribeChip(DitaNode node, Func<string, string?>? resolveKeyText = null)
```

Заменить хвост (после проверки `conref`/`conkeyref`, перед `var text = node.InnerText.Trim();`):

```csharp
        if (resolveKeyText is not null && node.Children.Count == 0 &&
            node.GetAttribute("keyref") is { Length: > 0 } keyref)
        {
            var resolved = resolveKeyText(keyref);
            return resolved is { Length: > 0 } ? resolved : $"◆ {keyref}";
        }
```

(существующий блок `if (node.HasAttribute("conref") || node.HasAttribute("conkeyref")) { return $"⇗ {node.Name}"; }` остаётся выше — он побеждает для `conkeyref`.)

- [ ] **Step 4: Передать резолвер через BlockEditor**

В `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`, рядом со `ChipFactory` (строка ~1273) добавить:

```csharp
    /// <summary>Разрешает имя ключа в его текст — для подписи плашки пустого keyref. null — не разрешать.</summary>
    public Func<string, string?>? KeyTextResolver { get; set; }
```

В `CreateChip` заменить строку:

```csharp
        var label = node is null ? "?" : InlineContent.DescribeChip(node);
```

на:

```csharp
        var label = node is null ? "?" : InlineContent.DescribeChip(node, KeyTextResolver);
```

- [ ] **Step 5: Связать AuthorView с проектом**

В `src/DitaStudio.Desktop/Authoring/AuthorView.cs` добавить свойство (и `using DitaStudio.Core.Project;`, если его ещё нет):

```csharp
    /// <summary>Проект документа — для разрешения текста ключей в подписях плашек. Выставляет DocumentView.</summary>
    public DitaProject? Project { get; set; }
```

В `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs`, сразу после строки `editor.ChipFactory = chip => ...` (строка ~457-460) добавить:

```csharp
        editor.KeyTextResolver = key => Project is { } p ? p.ResolveKey(key)?.KeyText : null;
```

- [ ] **Step 6: Выставить проект из DocumentView**

В `src/DitaStudio.Desktop/Views/DocumentView.cs`, после `_author.Load(document);` (строка ~45) добавить:

```csharp
        _author.Project = project;
```

- [ ] **Step 7: Запустить тест — должен пройти**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~KeyChipLabelTests`
Expected: PASS.

- [ ] **Step 8: Прогон всего набора интерфейсных тестов**

Run: `dotnet test tests/DitaStudio.Desktop.Tests`
Expected: PASS.

- [ ] **Step 9: Ручная проверка на CE207R7**

Открыть `samples/CE207R7`, топик `reference/abbreviations.dita` — пустой `<keyword keyref="product-model"/>` в «Авторе» должен показывать плашку «СЕ207 R7» (а не `<keyword/>`).

- [ ] **Step 10: Commit**

```bash
git add src/DitaStudio.Presentation/Authoring/InlineContent.cs src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/Views/DocumentView.cs tests/DitaStudio.Desktop.Tests/KeyChipLabelTests.cs
git commit -m "feat: show resolved key text for empty keyref chips in Author mode"
```

---

### Task 4: Редактирование ключа + предупреждение о дубликате + правки ревью №1/№3/№4

**Files:**
- Modify: `src/DitaStudio.Presentation/Services/IDialogService.cs`
- Modify: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs`
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml`
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`, `Strings.ru.resx`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`

**Interfaces:**
- Consumes: `KeyDefinition.Source` (узел `keydef`), `KeyDefinition.SourceMap`, `KeyDefinition.KeyText`; `KeyDefinition.CreateKeydef(KeyKind, ...)` (Task 1); `MapViewModel.OpenMapPane/AfterMapEdit/FirstKey` (уже есть).
- Produces:
  - `Task<KeyCreateResult?> IDialogService.CreateKeyAsync(DitaProject project, KeyDefinition? existing = null)`
  - `Task MapViewModel.EditKeydefAsync(KeyDefinition key)`
  - `IAsyncRelayCommand ProjectViewModel.EditKeyCommand`

- [ ] **Step 1: Написать падающий headless-тест редактирования**

В `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs` добавить:

```csharp
[AvaloniaFact]
public async Task EditKey_UpdatesKeydefAndRefreshesKeys()
{
    var (window, vm) = await OpenAsync();
    var key = vm.ProjectPanel.Keys.First(k => k.Key == "product-name");
    var oldText = key.KeyText;

    // Прямая проверка обновления узла без диалога: та же механика, что вызывает EditKeydefAsync после ОК.
    var map = key.SourceMap;
    var pane = (DocumentView)vm.OpenDocument!(map)!;
    pane.CommitPendingEdits();
    pane.PushUndo("Изменение ключа");
    var replacement = DitaStudio.Core.Project.KeyDefinition.CreateKeydef(
        DitaStudio.Core.Project.KeyKind.Text, "product-name", null, "Новое имя", map);
    var parent = key.Source.Parent!;
    var index = key.Source.IndexInParent;
    key.Source.RemoveSelf();
    parent.Insert(index, replacement);
    pane.Document.IsDirty = true;
    pane.ReloadViews();

    vm.Project!.RebuildKeySpace();
    vm.Workspace.NotifyKeysChanged();

    Assert.Equal("Новое имя", vm.Project.ResolveKey("product-name")?.KeyText);
    Assert.NotEqual(oldText, vm.Project.ResolveKey("product-name")?.KeyText);
    window.Close();
}
```

(Тест не открывает диалог — проверяет ту же запись в модель, что делает `EditKeydefAsync` после диалога. Если `product-name` в GuideSample отсутствует — заменить на первый ключ из `vm.ProjectPanel.Keys`.)

- [ ] **Step 2: Запустить тест — он уже должен проходить (механика есть), либо упасть на сборке**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~EditKey_UpdatesKeydefAndRefreshesKeys`
Expected: PASS (это фиксация существующей механики записи; диалог подключается ниже).

- [ ] **Step 3: Расширить интерфейс диалога**

В `src/DitaStudio.Presentation/Services/IDialogService.cs` заменить:

```csharp
    Task<KeyCreateResult?> CreateKeyAsync(DitaProject project);
```

на:

```csharp
    /// <summary>Окно «Создать ключ» (или «Изменить ключ» при <paramref name="existing"/>): имя, тип и значение keydef; null — отмена.</summary>
    Task<KeyCreateResult?> CreateKeyAsync(DitaProject project, KeyDefinition? existing = null);
```

- [ ] **Step 4: Предзаполнение и проверка дубликатов в диалоге**

В `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs`:

1. Изменить сигнатуру на `public async Task<KeyCreateResult?> CreateKeyAsync(DitaProject project, KeyDefinition? existing = null)`.
2. После `RebuildValueFields();` (до создания `root`) вставить предзаполнение:

```csharp
        if (existing is not null)
        {
            name.Text = existing.Key;
            var initialKind = DetectKind(existing);
            kind.SelectedItem = kinds.First(c => c.Value == initialKind);
            RebuildValueFields();
            switch (initialKind)
            {
                case KeyKind.Text:
                    text.Text = existing.KeyText ?? string.Empty;
                    break;
                case KeyKind.Topic:
                    topicPath.Text = existing.Href ?? string.Empty;
                    linkText.Text = existing.KeyText ?? string.Empty;
                    break;
                case KeyKind.External:
                    url.Text = existing.Href ?? string.Empty;
                    linkText.Text = existing.KeyText ?? string.Empty;
                    break;
                case KeyKind.Image:
                    imagePath.Text = existing.Href ?? string.Empty;
                    break;
                case KeyKind.Glossary:
                    glossaryPath.Text = existing.Href ?? string.Empty;
                    break;
            }
        }
```

3. Добавить приватный статический метод `DetectKind` в этот же partial:

```csharp
    private static KeyKind DetectKind(KeyDefinition key)
    {
        if (string.IsNullOrEmpty(key.Href))
        {
            return KeyKind.Text;
        }

        if (key.Scope == "external")
        {
            return KeyKind.External;
        }

        if (key.Format is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp")
        {
            return KeyKind.Image;
        }

        return KeyKind.Topic; // глоссарий без format неотличим — редактируется как «Ссылка на топик»
    }
```

4. В начале `bool TryBuild()` добавить сброс ошибки и проверку дубликата (после `var keys = name.Text?.Trim();`):

```csharp
            error.IsVisible = false;
            var keyKind = (kind.SelectedItem as Choice<KeyKind>)?.Value ?? KeyKind.Text;
            var firstName = (keys ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            if (firstName.Length > 0 && project.Keys.TryGetValue(firstName, out var found))
            {
                if (existing is null || !ReferenceEquals(found.Source, existing.Source))
                {
                    error.Text = Loc.T(existing is null ? "Key_AlreadyExists" : "Key_NameTaken", firstName);
                    error.IsVisible = true;
                    return false;
                }
            }
```

(Переменная `keyKind` уже объявлялась ниже — удалить дублирующее объявление `var keyKind = ...` в теле `TryBuild`, оставив объявление выше.)

5. Заголовок окна:

```csharp
        var window = Shell(existing is null ? Loc.T("Key_DialogTitle") : Loc.T("Key_EditTitle"), root, 520);
```

- [ ] **Step 5: Добавить `EditKeydefAsync` в MapViewModel**

В `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs` после `AddKeydef` добавить:

```csharp
    /// <summary>Изменить существующий ключ: тот же диалог, но с текущими значениями; узел заменяется в его карте.</summary>
    public async Task EditKeydefAsync(KeyDefinition key)
    {
        var project = _workspace.Project;
        if (project is null || key.Source.Parent is null)
        {
            return;
        }

        var result = await _ui.Dialogs.CreateKeyAsync(project, key);
        if (result is null)
        {
            return;
        }

        var pane = OpenMapPane(mapPath: key.SourceMap);
        if (pane is null)
        {
            return;
        }

        pane.CommitPendingEdits();
        pane.PushUndo(Loc.T("Msg_EditKey"));

        var replacement = KeyDefinition.CreateKeydef(result.Kind, result.Keys, result.Href, result.Text, key.SourceMap);
        var parent = key.Source.Parent;
        var index = key.Source.IndexInParent;
        key.Source.RemoveSelf();
        parent.Insert(index, replacement);

        AfterMapEdit(pane);
        project.RebuildKeySpace();
        _workspace.NotifyKeysChanged();
        _shell.StatusText = Loc.T("Msg_Key0Updated", FirstKey(result.Keys));
    }
```

В `AddKeydef`, сразу после `var pane = OpenMapPane(mapPath: ownerMap);` и проверки `if (pane is null) return;` добавить `pane.CommitPendingEdits();` (исправление ревью №3).

- [ ] **Step 6: Команда редактирования в ProjectViewModel**

В `src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs` после `CreateKey` добавить:

```csharp
    /// <summary>«Изменить ключ» со вкладки «Ключи» — тот же диалог с текущими значениями выбранного ключа.</summary>
    [RelayCommand]
    private async Task EditKey()
    {
        if (SelectedKey is { } key)
        {
            await _map.EditKeydefAsync(key);
        }
    }
```

- [ ] **Step 7: Кнопка «Изменить…» на вкладке «Ключи»**

В `src/DitaStudio.Desktop/MainWindow.axaml` заменить одиночную кнопку «Создать ключ…» на горизонтальную панель из двух кнопок:

```xml
                        <StackPanel DockPanel.Dock="Top" Orientation="Horizontal" Margin="8,6,8,6" Spacing="6">
                            <Button Padding="10,4" Content="{loc:Tr Btn_AddKey}" Command="{Binding ProjectPanel.CreateKeyCommand}"
                                    ToolTip.Tip="{loc:Tr Tip_AddKey}" />
                            <Button Padding="10,4" Content="{loc:Tr Btn_EditKey}" Command="{Binding ProjectPanel.EditKeyCommand}"
                                    ToolTip.Tip="{loc:Tr Tip_EditKey}" />
                        </StackPanel>
```

- [ ] **Step 8: Строки локализации**

Добавить в конец обоих `Strings.resx` и `Strings.ru.resx` (перед `</root>`):

```xml
  <data name="Btn_EditKey" xml:space="preserve">
    <value>Edit…</value>
  </data>
  <data name="Tip_EditKey" xml:space="preserve">
    <value>Edit the selected key</value>
  </data>
  <data name="Key_EditTitle" xml:space="preserve">
    <value>Edit key</value>
  </data>
  <data name="Key_AlreadyExists" xml:space="preserve">
    <value>Key “{0}” already exists — edit it instead of creating a new one.</value>
  </data>
  <data name="Key_NameTaken" xml:space="preserve">
    <value>The name “{0}” is already used by another key.</value>
  </data>
  <data name="Msg_EditKey" xml:space="preserve">
    <value>Edit key</value>
  </data>
  <data name="Msg_Key0Updated" xml:space="preserve">
    <value>Key “{0}” updated</value>
  </data>
```

В `Strings.ru.resx` — русские значения:

```xml
  <data name="Btn_EditKey" xml:space="preserve">
    <value>Изменить…</value>
  </data>
  <data name="Tip_EditKey" xml:space="preserve">
    <value>Изменить выбранный ключ</value>
  </data>
  <data name="Key_EditTitle" xml:space="preserve">
    <value>Изменить ключ</value>
  </data>
  <data name="Key_AlreadyExists" xml:space="preserve">
    <value>Ключ «{0}» уже существует — отредактируйте его, а не создавайте заново.</value>
  </data>
  <data name="Key_NameTaken" xml:space="preserve">
    <value>Имя «{0}» уже занято другим ключом.</value>
  </data>
  <data name="Msg_EditKey" xml:space="preserve">
    <value>Изменение ключа</value>
  </data>
  <data name="Msg_Key0Updated" xml:space="preserve">
    <value>Ключ «{0}» изменён</value>
  </data>
```

- [ ] **Step 9: Сборка и полные тесты**

Run: `dotnet build DitaStudio.sln -c Debug` → 0 ошибок.
Run: `dotnet test tests/DitaStudio.Tests` → PASS.
Run: `dotnet test tests/DitaStudio.Desktop.Tests` → PASS.

- [ ] **Step 10: Ручная проверка**

На `samples/CE207R7`: вкладка «Ключи» → выбрать ключ → «Изменить…» → поменять текст → ОК → текст ключа обновился в списке и в предпросмотре; повторный «Создать ключ…» с занятым именем показывает предупреждение.

- [ ] **Step 11: Commit**

```bash
git add src/DitaStudio.Presentation/Services/IDialogService.cs src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs src/DitaStudio.Desktop/MainWindow.axaml src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "feat: edit existing keys and warn on duplicate key names"
```
