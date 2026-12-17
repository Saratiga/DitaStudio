# Ключи, «Автор» и предпросмотр всего документа — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Исправить 14 дефектов/улучшений из согласованной спецификации: ключи и их описания, надёжное переименование по заголовку, Backspace/вставку из Word/картинки, единые правила выравнивания по ширине и пропуска пустых строк, развитие предпросмотра всего документа.

**Architecture:** Эволюционный подход: точечные исправления в существующих слоях плюс чистые правила ядра (`KeyDefinition`, `TextPresentationRules`, `VisibleContent`, `HtmlToDita`) и один построитель HTML издания в памяти для всех видов предпросмотра. «Автор» получает обёртку над `TextFormatter` Avalonia для `Justify`; предпросмотр остаётся на встроенном Chromium.

**Tech Stack:** .NET 8, Avalonia 11.3.22, AvaloniaEdit 11.4.1, CommunityToolkit.Mvvm 8.4.2, CefGlue 120, Open XML SDK, xUnit + Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-17-keys-author-preview-design.md`

## Global Constraints

- Интерфейс, комментарии, сообщения и документация — на русском.
- Не менять исходные DITA-документы ради выравнивания по ширине или пропуска пустых строк: это правила отображения/конвертации.
- Явные `align-left`/`align-center`/`align-right`/`align-justify`, `@align` ячеек и явный `text-align` из пользовательского CSS/шаблона сильнее выравнивания по ширине по умолчанию.
- Вставлять из Word списки как обычные абзацы (без `ul/ol/li` и маркеров), но таблицы, изображения и ссылки сохранять соответствующими DITA-элементами.
- Писать в пользовательские файлы проекта/экспорта только через `AtomicFile`; временные файлы предпросмотра — существующим путём `Path.GetTempPath()/DitaStudioPreview`.
- Не добавлять новых NuGet-зависимостей.
- Каждую новую логику сопровождать проверкой в существующем разделе ядра/интерфейса; тесты ядра пишутся «мягким» `Check(...)` в `CoreChecks`-разделе, интерфейс — `[AvaloniaFact]`/`[Fact]`.
- `dotnet test tests\DitaStudio.Tests` и `dotnet test tests\DitaStudio.Desktop.Tests` должны оставаться зелёными; при доступном Chromium — также `CefPreviewTests`.
- После изменения интерфейса или руководств обновить `USAGE.md`, `README.md`, `docs/KEYS_GUIDE.md`, `docs/CSS_REFERENCE.md`, `samples/DitaStudioGuide`, `samples/DitaStudioBeginnerGuide` и пересобрать снимки/PDF/DOCX руководств.
- После каждой задачи — отдельный коммит только с файлами этой задачи; посторонние неотслеживаемые файлы (`DitaStudio-v0.19.0-win-x64.zip`, `samples/DitaStudioGuide/.ditastudio-products`) не добавлять.

---

## Task 1: Описание ключа в ядре и результате диалога

**Files:**
- Modify: `src/DitaStudio.Core/Project/KeyDefinition.cs`
- Modify: `src/DitaStudio.Presentation/Services/DialogModels.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs`
- Create: `tests/DitaStudio.Tests/KeyDescriptionChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Produces: `KeyDefinition.Description` (`string?`, trimmed `topicmeta/shortdesc`, пусто → `null`).
- Produces: `KeyDefinition.CreateKeydef(string keys, string? href = null, string? scope = null, string? format = null, string? keyword = null, string? navtitle = null, string? description = null)`.
- Produces: `KeyDefinition.CreateKeydef(KeyKind kind, string keys, string? href, string? text, string? mapPath, string? description = null)`.
- Produces: `KeyCreateResult(string Keys, KeyKind Kind, string? Href, string? Text, string? Description = null)`.
- Consumes: существующие вызовы `CreateKeydef` без описания остаются совместимыми.

### Task 1 Step 1: Написать падающий тест ядра

Создайте `tests/DitaStudio.Tests/KeyDescriptionChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyDescriptionTests()
    {
        Section("Ключ: описание в topicmeta/shortdesc");

        var node = KeyDefinition.CreateKeydef(
            "product", href: "product.dita", navtitle: "Продукт",
            keyword: "Изделие", description: "  Полное описание ключа  ");
        var meta = node.FirstElement("topicmeta")!;
        var order = meta.ElementChildren().Select(n => n.Name).ToArray();
        Check(order.SequenceEqual(new[] { "navtitle", "shortdesc", "keywords" }),
            "topicmeta записан в порядке контент-модели DITA: " + string.Join(",", order));
        Check(meta.FirstElement("shortdesc")?.InnerText == "Полное описание ключа",
            "shortdesc хранит обрезанное описание");

        var definition = new KeyDefinition("product", "product.dita", "product.dita", node, "map.ditamap", null, null);
        Check(definition.Description == "Полное описание ключа", "KeyDefinition.Description читает shortdesc");

        var topic = KeyDefinition.CreateKeydef(
            KeyKind.Topic, "install", "tasks/install.dita", "Установка", "map.ditamap",
            "Куда установить продукт");
        Check(topic.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Куда установить продукт",
            "KeyKind.Topic передаёт описание в shortdesc");

        var empty = KeyDefinition.CreateKeydef("x", description: "   ");
        Check(empty.FirstElement("topicmeta") is null, "пустое описание не создаёт topicmeta");
        Check(KeyDefinition.CreateKeydef("y", description: "Описание")
                .FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Описание",
            "одиночное описание создаёт topicmeta/shortdesc");
    }
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` рядом с `KeydefKindBuilderTests` добавьте:

```csharp
[Fact] public void KeyDescriptionTests() => Run(CoreChecks.KeyDescriptionTests);
```

### Task 1 Step 2: Убедиться, что тест падает по отсутствию реализации

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyDescriptionTests"`

Expected: ошибка компиляции о том, что у `KeyDefinition` нет `Description`/параметра `description` в `CreateKeydef` (или падение проверки, если сигнатуры уже добавлены). Это RED-шаг; не чинить тест.

### Task 1 Step 3: Минимально реализовать

В `KeyDefinition` добавьте свойство:

```csharp
/// <summary>Описание ключа из topicmeta/shortdesc — показывается под именем ключа.</summary>
public string? Description
{
    get
    {
        var text = Source.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }
}
```

В общем `CreateKeydef` добавьте необязательный параметр `string? description = null`, не возвращайте `keydef` раньше, чем проверите все три поля (`navtitle`, `description`, `keyword`), и собирайте `topicmeta` в порядке:

```csharp
var meta = DitaNode.Element("topicmeta");
if (!string.IsNullOrWhiteSpace(navtitle))
{
    var title = DitaNode.Element("navtitle");
    title.SetText(navtitle);
    meta.Add(title);
}
if (!string.IsNullOrWhiteSpace(description))
{
    var shortdesc = DitaNode.Element("shortdesc");
    shortdesc.SetText(description.Trim());
    meta.Add(shortdesc);
}
if (!string.IsNullOrWhiteSpace(keyword))
{
    var keywords = DitaNode.Element("keywords");
    var word = DitaNode.Element("keyword");
    word.SetText(keyword);
    keywords.Add(word);
    meta.Add(keywords);
}
if (meta.Children.Count > 0)
{
    keydef.Add(meta);
}
return keydef;
```

В `CreateKeydef(KeyKind, ...)` добавьте `string? description = null` и последним аргументом передайте `description` в общий `CreateKeydef(keys, h, scope, format, keyword, navtitle, description)`.

В `DialogModels.cs`:

```csharp
public sealed record KeyCreateResult(string Keys, KeyKind Kind, string? Href, string? Text, string? Description = null);
```

В `MapViewModel.Keys.cs` `BuildKeydef` передайте `result.Description`:

```csharp
private static DitaNode BuildKeydef(string mapPath, KeyCreateResult result) =>
    KeyDefinition.CreateKeydef(result.Kind, result.Keys, result.Href, result.Text, mapPath, result.Description);
```

### Task 1 Step 4: Убедиться, что тест зелёный

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyDescriptionTests"`

Expected: PASS. Затем `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.Keydef"` — существующие проверки `KeydefBuilderTests`/`KeydefKindBuilderTests` тоже PASS.

### Task 1 Step 5: Коммит

```powershell
git add src/DitaStudio.Core/Project/KeyDefinition.cs src/DitaStudio.Presentation/Services/DialogModels.cs src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs tests/DitaStudio.Tests/KeyDescriptionChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(core): описание ключа в topicmeta/shortdesc"
```

---

## Task 2: Форма ключа без перепривязки полей, описание в UI, иконка секции

**Files:**
- Create: `src/DitaStudio.Desktop/Services/KeyDialogForm.cs`
- Modify: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs`
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml`
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx`
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`
- Create: `tests/DitaStudio.Desktop.Tests/KeyDialogFormTests.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`

**Interfaces:**
- Produces: `public sealed class KeyDialogForm` (namespace `DitaStudio.Desktop.Services`):
  - конструктор `KeyDialogForm(DitaProject project, KeyDefinition? existing, Func<string, IReadOnlyList<FileFilter>, string, Task<string?>> pickFile)`;
  - `StackPanel Root`, `ComboBox Kind`, `TextBox NameBox`, `TextBox DescriptionBox`, `TextBlock Error`, `TextBlock GlossaryHint`;
  - `void SelectKind(KeyKind kind)`, `bool TryBuild(out KeyCreateResult? result)`;
  - у полей заданы `Name`: `KeyNameBox`, `KeyDescriptionBox`, `KeyKindBox`, `TopicPathBox`, `LinkTextBox`, `UrlBox`, `ImagePathBox`, `GlossaryPathBox`, `KeyErrorText`, `KeyGlossaryHint`.
- Consumes: `KeyCreateResult` с `Description` из Task 1.

### Task 2 Step 1: Написать падающие headless-тесты формы и иконки

Создайте `tests/DitaStudio.Desktop.Tests/KeyDialogFormTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.LogicalTree;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class KeyDialogFormTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioKeyForm", Guid.NewGuid().ToString("N"));

    public KeyDialogFormTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "map.ditamap"), """
            <map><title>К</title>
            <keydef keys="topic" href="topic.dita"><topicmeta><shortdesc>Существующее описание</shortdesc></topicmeta></keydef>
            </map>
            """);
        File.WriteAllText(Path.Combine(_root, "topic.dita"),
            "<concept id=\"t\"><title>Т</title><conbody><p>Текст</p></conbody></concept>");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [Fact]
    public void Switching_Kind_Twice_DoesNotReparentOrThrow_AndKeepsValues()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var form = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));

        form.SelectKind(KeyKind.Topic);
        var path = Named<TextBox>(form.Root, "TopicPathBox");
        path.Text = "topic.dita";
        Named<TextBox>(form.Root, "KeyNameBox").Text = "newkey";

        form.SelectKind(KeyKind.Text);
        form.SelectKind(KeyKind.Topic);

        Assert.Same(path, Named<TextBox>(form.Root, "TopicPathBox"));
        Assert.Equal("topic.dita", Named<TextBox>(form.Root, "TopicPathBox").Text);
        Assert.True(form.TryBuild(out var result));
        Assert.Equal(KeyKind.Topic, result!.Kind);
        Assert.Equal("topic.dita", result.Href);
    }

    [Fact]
    public void EditingNonTextKey_KeepsValues_Description_AndGlossaryHint()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var existing = project.ResolveKey("topic")!;
        var form = new KeyDialogForm(project, existing, (_, _, _) => Task.FromResult<string?>(null));

        form.SelectKind(KeyKind.External);
        form.SelectKind(KeyKind.Topic);
        Assert.Equal("topic.dita", Named<TextBox>(form.Root, "TopicPathBox").Text);
        Assert.Equal("Существующее описание", Named<TextBox>(form.Root, "KeyDescriptionBox").Text);

        form.SelectKind(KeyKind.Glossary);
        Assert.True(form.GlossaryHint.IsVisible);
        Assert.Contains("глоссар", form.GlossaryHint.Text, StringComparison.OrdinalIgnoreCase);
        form.SelectKind(KeyKind.Text);
        Assert.False(form.GlossaryHint.IsVisible);
    }

    [Fact]
    public void Description_IsReturnedInResult_AndEmptyDescriptionIsOmitted()
    {
        var project = new DitaProject(_root);
        var form = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(form.Root, "KeyNameBox").Text = "textkey";
        Named<TextBox>(form.Root, "KeyDescriptionBox").Text = "Пояснение";
        form.SelectKind(KeyKind.Text);
        Named<TextBox>(form.Root, "KeyValueBox").Text = "Значение";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("Пояснение", result!.Description);
    }
}
```

> Примечание для исполнителя: если в существующем диалоге поле текстового значения безымянное, дайте ему `Name="KeyValueBox"` в `KeyDialogForm`; шаблон уже использует это имя. Никаких `FindControl`-хаков: ищите по логическому дереву, как в тесте.

В `MainWindowTests.cs` добавьте тест:

```csharp
[AvaloniaFact]
public async Task SectionButton_HasVisibleIconAndTooltip()
{
    var (window, _) = await OpenAsync();
    var button = window.FindControl<Button>("InsertSectionButton")!;
    Assert.NotNull(button.Content);
    Assert.False(string.IsNullOrWhiteSpace(button.GetValue(ToolTip.TipProperty)?.ToString()));
    window.Close();
}
```

### Task 2 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeyDialogFormTests|FullyQualifiedName~SectionButton_HasVisibleIconAndTooltip"`

Expected: `KeyDialogForm` не существует / кнопка секции без `Name` и `Content` — тесты не проходят.

### Task 2 Step 3: Реализовать `KeyDialogForm`

Перенесите в новый файл построение всех полей и валидацию из `AvaloniaDialogService.Keys.CreateKeyAsync`:

- Создайте один раз: `NameBox`, `DescriptionBox`, `Kind` (`ComboBox` с `Choice<KeyKind>`; можно объявить локальный `private sealed record KindChoice(KeyKind Value, string Title)`), `ValuePanel`, `GlossaryHint`, `Error`.
- Создайте пять постоянных панелей: `textPanel` (`text`), `topicPanel` (`PickRow(project, topicPath, ...)`), `externalPanel` (`url`, `linkText`), `imagePanel` (`imagePath`), `glossaryPanel` (`glossaryPath`). Добавьте их в `ValuePanel` один раз; `SelectKind` только выставляет `IsVisible` у панелей и `GlossaryHint`.
- `PickRow` создаёт новый `DockPanel` один раз на панель; `TextBox`-ы больше никогда не переносятся в другого родителя.
- `SelectKind(KeyKind kind)` выбирает соответствующий `Kind.SelectedItem`; обработчик `Kind.SelectionChanged` вызывает только переключение видимости (без `Children.Clear()`).
- `TryBuild` повторяет текущую валидацию: непустое имя, уникальность среди `project.Keys` (для существующего ключа разрешено то же `Source`), для `Text` — непустое значение, для остальных — непустой `href`; возвращает `KeyCreateResult(keys, kind, href, value, DescriptionBox.Text?.Trim())`.
- `Error` — `TextBlock` с именем `KeyErrorText`; текст ошибок — существующие ключи `Key_NameRequired`, `Key_AlreadyExists`, `Key_NameTaken`, `Key_TextRequired`, `Key_ValueRequired`.
- `GlossaryHint` — `TextBlock` с именем `KeyGlossaryHint`, `TextWrapping=Wrap`, `FontSize=11`, серый (`TextMuted`); текст — новый ресурс `Key_GlossaryHint`:
  «Термин глоссария — отдельная статья глоссария (glossentry) с термином (glossterm) и определением (glossdef). Ключ указывает на файл такой статьи; при keyref в тексте подставляется термин.»

`AvaloniaDialogService.CreateKeyAsync` теперь:

```csharp
var form = new KeyDialogForm(project, existing,
    (title, filters, initial) => _files.OpenFileAsync(title, filters, initial));
KeyCreateResult? result = null;
var root = new StackPanel { Margin = new Thickness(16) };
root.Children.Add(form.Root);
var ok = new Button { Content = Loc.T("Dlg_OK"), Padding = new Thickness(18, 5, 18, 5), IsDefault = true };
ok.Click += (_, _) =>
{
    if (form.TryBuild(out var built))
    {
        result = built;
        window.Close(true);
    }
};
```

Кнопки «ОК»/«Отмена» и `window.Opened += (_, _) => form.NameBox.Focus()` — как сейчас. `RebuildValueFields`, повторный `RebuildValueFields()` после выбора существующего типа и локальные `TryBuild` в старом методе удалить; существующее заполнение значений при `existing` перенести в конструктор формы (или в `LoadExisting`).

### Task 2 Step 4: Иконка и доступное имя кнопки секции

В `MainWindow.axaml` замените строку

```xml
<Button Classes="tool" Command="{Binding Insert.InsertSectionCommand}" ToolTip.Tip="{loc:Tr Tip_SectionAfter}" />
```

на

```xml
<Button Classes="tool" Name="InsertSectionButton"
        Command="{Binding Insert.InsertSectionCommand}"
        ToolTip.Tip="{loc:Tr Tip_SectionAfter}"
        AutomationProperties.Name="{loc:Tr Tip_SectionAfter}">
    <Path Classes="icon" Data="M2,2 H14 V14 H2 Z M5,5 H11 M5,8 H11 M5,11 H9" />
</Button>
```

(Контур листа с тремя строками — в стиле соседних векторных иконок; `Path` уже имеет класс `icon` из стилей панели.)

В `Strings.ru.resx` и `Strings.resx` добавьте ресурсы `Key_Description`, `Key_DescriptionHint`, `Key_GlossaryHint` с русскими значениями (второй файл — тот же ресурсный ключ; значения можно оставить русскими, как в существующих ключах).

### Task 2 Step 5: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeyDialogFormTests|FullyQualifiedName~SectionButton_HasVisibleIconAndTooltip"`

Expected: PASS. Убедитесь, что старые тесты `KeyButtons_Hidden_WhenNoMapOpen`, `OpenProject_FillsTreesKeysAndStatus` не сломаны (запустите фильтром по их именам).

### Task 2 Step 6: Коммит

```powershell
git add src/DitaStudio.Desktop/Services/KeyDialogForm.cs src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs src/DitaStudio.Desktop/MainWindow.axaml src/DitaStudio.Core/Resources/Strings.ru.resx src/DitaStudio.Core/Resources/Strings.resx tests/DitaStudio.Desktop.Tests/KeyDialogFormTests.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "fix(keys): форма ключа без перепривязки полей, описание и иконка секции"
```

---

## Task 3: Серое описание под именем ключа и двойной щелчок для вставки

**Files:**
- Modify: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs`
- Modify: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.CrossReference.cs` (общий `Choice<T>` получает `Subtitle`)
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml`
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.ImagesAndLinks.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/MainViewModel.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`

**Interfaces:**
- Produces: `InsertViewModel.InsertKeyDefinition(KeyDefinition key)` (`bool`, синхронная вставка в текущий текст; выделение ключа уже сделано).
- Produces: `ProjectViewModel.InsertSelectedKeyCommand` (RelayCommand без параметров).
- Changes: `ProjectViewModel` конструктор получает `InsertViewModel insert`; `MainViewModel` создаёт `Insert = new InsertViewModel(...)` до `ProjectPanel = new ProjectViewModel(..., Insert)`.
- Changes: `Choice<T>(T Value, string Title, string? Subtitle = null)`.
- Removes behavior: двойной щелчок по ключу больше не вызывает `OpenSelectedKey`.

### Task 3 Step 1: Написать падающие тесты

В `MainWindowTests.cs` добавьте:

```csharp
[AvaloniaFact]
public async Task KeysGrid_ShowsDescriptionAndDoubleClickInsertsKeyInsteadOfOpeningFile()
{
    var (window, vm) = await OpenAsync();
    var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
    Dispatcher.UIThread.RunJobs();
    var paragraph = pane.Document.Root.Descendants().First(n => n.Name == "p" && n.InnerText.Length > 10);
    Assert.True(pane.FocusNode(paragraph));
    pane.AuthorEditor.EditorFor(paragraph)!.FocusEditor(2);
    Dispatcher.UIThread.RunJobs();

    var key = vm.ProjectPanel.Keys.First(k => k.Key == "product-name");
    vm.ProjectPanel.SelectedKey = key;
    var tabsBefore = vm.Documents.Tabs.Count;
    vm.ProjectPanel.InsertSelectedKeyCommand.Execute(null);
    pane.AuthorEditor.FlushPendingEdits();

    Assert.Equal(tabsBefore, vm.Documents.Tabs.Count);
    Assert.Contains(paragraph.Descendants(), n => n.Name == "keyword" && n.GetAttribute("keyref") == "product-name");
    Assert.Contains(key.Key, vm.StatusText);
    window.Close();
}
```

> Убедитесь, что в `OpenAsync`-проекте (`samples/GuideSample`) ключ `product-name` есть; если тест использует другую копию, замените имя на существующий текстовый ключ.

Добавьте проверку шаблона сетки ключей:

```csharp
[AvaloniaFact]
public async Task KeysGrid_FirstColumnIsTemplate_AndUsesDescription()
{
    var (window, vm) = await OpenAsync();
    var grid = window.FindControl<DataGrid>("KeysGrid")!;
    Assert.IsType<DataGridTemplateColumn>(grid.Columns[0]);
    window.Close();
}
```

### Task 3 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeysGrid_ShowsDescriptionAndDoubleClickInsertsKeyInsteadOfOpeningFile|FullyQualifiedName~KeysGrid_FirstColumnIsTemplate_AndUsesDescription"`

Expected: нет команды `InsertSelectedKeyCommand` / первая колонка — `DataGridTextColumn`.

### Task 3 Step 3: Реализовать вставку выбранного ключа

В `InsertViewModel.ImagesAndLinks.cs` вынесите тело вставки из `InsertKey` в публичный метод и вызывайте его из команды:

```csharp
[RelayCommand]
private async Task InsertKey()
{
    var project = _workspace.Project;
    if (project is null || _docs.Current is null)
    {
        return;
    }
    if (project.Keys.Count == 0)
    {
        _shell.StatusText = Loc.T("Msg_NoKeysInProject");
        return;
    }
    var key = await _ui.Dialogs.PickKeyAsync(project);
    if (key is not null)
    {
        InsertKeyDefinition(key);
    }
}

/// <summary>Вставляет keyref выбранного ключа в позицию курсора в «Авторе».</summary>
public bool InsertKeyDefinition(KeyDefinition key)
{
    var pane = _docs.Current;
    if (pane is null)
    {
        _shell.StatusText = Loc.T("Msg_NoKeysInProject");
        return false;
    }

    pane.Mode = EditorMode.Author;
    var element = DitaNode.Element(key.ReferenceElement);
    element.SetAttribute("keyref", key.Key);
    if (!pane.Author.InsertInlineNode(element))
    {
        _shell.StatusText = Loc.T("Msg_PutTheCursorInTheText");
        return false;
    }

    _docs.RefreshAllTabTitles();
    _shell.StatusText = Loc.T("Msg_KeyInserted0", key.Key);
    return true;
}
```

В `ProjectViewModel` добавьте поле `_insert`, параметр конструктора и команду:

```csharp
[RelayCommand]
private void InsertSelectedKey()
{
    if (SelectedKey is { } key)
    {
        _insert.InsertKeyDefinition(key);
    }
}
```

Удалите/переименуйте `OpenSelectedKey` и `OpenSelectedKeyCommand`; в `MainWindow.axaml.cs`:

```csharp
private void OnKeyDoubleTapped(object? sender, TappedEventArgs e) =>
    ViewModel.ProjectPanel.InsertSelectedKeyCommand.Execute(null);
```

В `MainViewModel` создайте `Insert` до `ProjectPanel` и передайте его в конструктор. Других вызовов `new ProjectViewModel(...)` в репозитории нет.

### Task 3 Step 4: Описание в таблице ключей и списке выбора

В `MainWindow.axaml` колонку `Key` замените на `DataGridTemplateColumn`:

```xml
<DataGridTemplateColumn Header="{loc:Tr Col_Key}" Width="170">
    <DataGridTemplateColumn.CellTemplate>
        <DataTemplate>
            <StackPanel Margin="4,2">
                <TextBlock Text="{Binding Key}" />
                <TextBlock Text="{Binding Description}" FontSize="10.5"
                           Foreground="{DynamicResource TextMuted}" TextWrapping="Wrap"
                           IsVisible="{Binding Description, Converter={x:Static ObjectConverters.IsNotNull}}" />
            </StackPanel>
        </DataTemplate>
    </DataGridTemplateColumn.CellTemplate>
</DataGridTemplateColumn>
```

Если привязка `IsVisible` к `string?` требует другого конвертера, используйте `IsVisible="{Binding HasDescription}"` и добавьте в `KeyDefinition` вычисляемое `public bool HasDescription => !string.IsNullOrEmpty(Description);` (без изменения модели).

В `AvaloniaDialogService.CrossReference.cs` расширьте запись:

```csharp
private sealed record Choice<T>(T Value, string Title, string? Subtitle = null);
```

В `PickKeyAsync`:

- `Title` выбора ключа — `key.Key`;
- `Subtitle` — объединение непустых `key.Description` и прежнего `DescribeKey`-значения (например, `"Описание · key — href"`);
- фильтр проверяет `Title` и `Subtitle` без учёта регистра;
- `ListBox.ItemTemplate` — `FuncDataTemplate<Choice<KeyDefinition>>`, две строки: `Title` и серая `Subtitle` (`FontSize=11`, `TextMuted`, `IsVisible` по непустой строке).

### Task 3 Step 5: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeysGrid_|FullyQualifiedName~KeyButtons_|FullyQualifiedName~InsertImageFile_"`

Expected: PASS.

### Task 3 Step 6: Коммит

```powershell
git add src/DitaStudio.Desktop/Services/AvaloniaDialogService.Keys.cs src/DitaStudio.Desktop/Services/AvaloniaDialogService.CrossReference.cs src/DitaStudio.Desktop/MainWindow.axaml src/DitaStudio.Desktop/MainWindow.axaml.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.ImagesAndLinks.cs src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs src/DitaStudio.Presentation/ViewModels/MainViewModel.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "feat(keys): описание под именем ключа и вставка двойным щелчком"
```

---

## Task 4: Правила выравнивания по ширине и экспорт HTML/DOCX

**Files:**
- Create: `src/DitaStudio.Core/Publishing/TextPresentationRules.cs`
- Modify: `src/DitaStudio.Core/Publishing/Assets.cs`
- Modify: `src/DitaStudio.Docx/Styling/DocxStyleCatalog.cs`
- Create: `tests/DitaStudio.Tests/TextPresentationChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Produces: `public static class DitaStudio.Core.Publishing.TextPresentationRules`:
  - `public static bool IsBodyText(DitaNode node)`;
  - `public static bool ShouldJustify(DitaNode node, string? explicitAlignment)`.
- Changes: базовый CSS `Assets.StyleSheet` содержит `text-align: justify` для основного текста и сброс для исключений.
- Changes: стиль `BodyText` в `DocxStyleCatalog` по умолчанию имеет `Align = "both"`.

### Task 4 Step 1: Написать падающий тест ядра

Создайте `tests/DitaStudio.Tests/TextPresentationChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void TextPresentationTests()
    {
        Section("Выравнивание по ширине: основной текст и исключения");

        var p = DitaNode.Element("p");
        var li = DitaNode.Element("li");
        var shortdesc = DitaNode.Element("shortdesc");
        var title = DitaNode.Element("title");
        var pre = DitaNode.Element("pre");
        var table = DitaNode.Element("table");
        var tgroup = DitaNode.Element("tgroup");
        var entry = DitaNode.Element("entry");
        table.Add(tgroup);
        tgroup.Add(entry);

        Check(TextPresentationRules.ShouldJustify(p, null), "p выравнивается по ширине по умолчанию");
        Check(TextPresentationRules.ShouldJustify(li, null), "li выравнивается по ширине");
        Check(TextPresentationRules.ShouldJustify(shortdesc, null), "shortdesc выравнивается по ширине");
        Check(!TextPresentationRules.ShouldJustify(title, null), "заголовок не растягивается");
        Check(!TextPresentationRules.ShouldJustify(pre, null), "код/листинг не растягивается");
        Check(!TextPresentationRules.ShouldJustify(entry, null), "ячейка таблицы не растягивается по ширине абзаца");
        Check(!TextPresentationRules.ShouldJustify(p, "align-left"), "явное align-left сильнее правила");
        Check(!TextPresentationRules.ShouldJustify(p, "align-center"), "явное align-center сильнее правила");
        Check(TextPresentationRules.ShouldJustify(p, "align-justify"), "явное align-justify оставляет выравнивание");

        Check(Assets.StyleSheet.Contains("text-align: justify", StringComparison.Ordinal),
            "базовый CSS публикации содержит выравнивание по ширине");
        Check(Assets.StyleSheet.Contains("main table", StringComparison.Ordinal),
            "базовый CSS явно исключает таблицы из общего правила");
    }
}
```

В `CoreTests.cs` добавьте:

```csharp
[Fact] public void TextPresentationTests() => Run(CoreChecks.TextPresentationTests);
```

### Task 4 Step 2: Убедиться, что тест падает

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TextPresentationTests"`

Expected: компиляция не находит `TextPresentationRules` — RED.

### Task 4 Step 3: Реализовать правила

`TextPresentationRules.IsBodyText(node)`:

- поднимается по `node` и его предкам; если встречает исключающий элемент — `false`;
- исключения: `title`, `navtitle`, `searchtitle`, `shorttitle`, `fig`, `figcaption`-подобные подписи (`title` уже покрыт), `pre`, `codeblock`, `screen`, `msgblock`, `lines`, `table`, `simpletable`, `properties`, `choicetable`, `entry`, `stentry`, `row`, `thead`, `tbody`, `tgroup`, `tfoot`, `colspec`, `topicmeta`, `prolog`, `draft-comment`, `indexterm`, `related-links`;
- основной текст: `p`, `shortdesc`, `li`, `sli`, `choice`, `cmd`, `dd`, `dt`, `glossdef`, `fn`, `stepresult`, `info`, `stepxmp`, `note`, `lq`, `section`, `div` (прямые текстовые сегменты), а также `title` внутри `table` уже исключён.
- Если узел неизвестен, но находится внутри исключённого контейнера — `false`; иначе `true`, если `DitaCatalog.Default.Get(node.Name)?.IsInline != true` и узел не является контейнером без собственного текста (для простоты: перечисленные имена + любой элемент с `Display` блочный, кроме явных исключений, если у него есть прямой текст; тесты фиксируют основные случаи).

`ShouldJustify`:

```csharp
public static bool ShouldJustify(DitaNode node, string? explicitAlignment)
{
    if (explicitAlignment is not null)
    {
        return explicitAlignment == "align-justify";
    }
    return IsBodyText(node);
}
```

### Task 4 Step 4: CSS и DOCX по умолчанию

В `Assets.BaseStyleSheet` до блока `@media print` добавьте правило, например:

```css
main p, main li, main dd, main dt, main .shortdesc, main .cmd {
  text-align: justify;
}
main h1, main h2, main h3, main h4, main h5, main h6,
main .title, main figcaption, main table, main table *,
main pre, main .codeblock, main .screen, main .msgblock,
main .toc, main .related-links, main .index-terms {
  text-align: left;
}
```

Правило находится в `Assets.StyleSheet` (базовый слой), поэтому `TextFormatting.Css` и пользовательский CSS, подключаемые позже в `LoadCustomCss`, переопределяют его; `@align` ячеек выводится inline-стилем и также сильнее.

В `DocxStyleCatalog.Build()` для `BodyText` задайте `Align = "both"`:

```csharp
new(BodyText, "Body Text", DocxStyleKind.Paragraph, Normal,
    new DocxStyleProps { Align = "both" },
    new[] { "p", ".p" }),
```

Проверка, что явный CSS/`align-left` переопределяет `BodyText`, уже идёт через `DocxStyleSheet.CssOverrides`; после изменения прогоните существующие `DocxStylingTests`, `CssCascadeDocxTests`, `HtmlPublisherMiscTests`.

### Task 4 Step 5: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.TextPresentationTests|FullyQualifiedName~CoreTests.DocxStylingTests|FullyQualifiedName~CoreTests.CssCascadeDocxTests|FullyQualifiedName~CoreTests.HtmlPublisherMiscTests"`

Expected: PASS.

### Task 4 Step 6: Коммит

```powershell
git add src/DitaStudio.Core/Publishing/TextPresentationRules.cs src/DitaStudio.Core/Publishing/Assets.cs src/DitaStudio.Docx/Styling/DocxStyleCatalog.cs tests/DitaStudio.Tests/TextPresentationChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(publishing): выравнивание по ширине по умолчанию для основного текста"
```

---

## Task 5: Пропуск пустых строк во всех рендерерах

**Files:**
- Create: `src/DitaStudio.Core/Publishing/VisibleContent.cs`
- Modify: `src/DitaStudio.Core/Publishing/HtmlRenderer.Nodes.cs`
- Modify: `src/DitaStudio.Docx/DocxRenderer.Blocks.cs`
- Create: `tests/DitaStudio.Tests/VisibleContentChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Produces: `public static class DitaStudio.Core.Publishing.VisibleContent`:
  - `public static bool HasVisibleInlineContent(DitaNode node)`;
  - `public static bool IsEmptyTextBlock(DitaNode node)`;
  - `public static bool HasRenderableContent(DitaNode node)`;
  - `public static bool IsSkippable(DitaNode node)`.
- Consumes: рендереры вызывают `IsSkippable(node)` до вывода блочного узла.

### Task 5 Step 1: Написать падающие тесты

Создайте `tests/DitaStudio.Tests/VisibleContentChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void VisibleContentTests()
    {
        Section("Пустые строки не попадают в конвертацию и предпросмотр");

        var empty = DitaNode.Element("p");
        empty.Add(DitaNode.Text("   "));
        var withImage = DitaNode.Element("p");
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "a.png");
        withImage.Add(image);
        var pre = DitaNode.Element("pre");
        pre.Add(DitaNode.Text("  \n\n  "));
        var table = DitaNode.Element("table");
        var tgroup = DitaNode.Element("tgroup");
        var tbody = DitaNode.Element("tbody");
        var row = DitaNode.Element("row");
        var cell = DitaNode.Element("entry");
        row.Add(cell);
        tbody.Add(row);
        tgroup.Add(tbody);
        table.Add(tgroup);

        Check(VisibleContent.IsEmptyTextBlock(empty), "p из пробелов — пустой текстовый блок");
        Check(!VisibleContent.IsEmptyTextBlock(withImage), "p с image не пуст");
        Check(VisibleContent.IsSkippable(empty), "пустой p пропускается рендерером");
        Check(!VisibleContent.IsSkippable(withImage), "p с картинкой не пропускается");
        Check(!VisibleContent.IsSkippable(pre), "pre с пробелами/пустыми строками кода сохраняется");
        Check(!VisibleContent.IsSkippable(table), "таблица сохраняет структуру, даже если ячейки пустые");
        Check(!VisibleContent.IsEmptyTextBlock(cell), "ячейка таблицы — не «пустая строка»");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "t.dita"), """
                <concept id="t"><title>T</title><conbody>
                <p></p><p>   </p><p><image href="a.png"/></p>
                <pre>  </pre>
                <table><tgroup cols="1"><tbody><row><entry></entry></row></tbody></tgroup></table>
                </conbody></concept>
                """);
            var project = new DitaProject(root);
            project.Scan();
            var doc = project.TryGetDocument(Path.Combine(root, "t.dita"))!;

            var html = new HtmlPublisher(project).RenderPreview(doc);
            Check(!html.Contains("<p></p>", StringComparison.Ordinal) &&
                  !html.Contains("<p>   </p>", StringComparison.Ordinal),
                "HTML-предпросмотр не выводит пустые p");
            Check(html.Contains("<pre", StringComparison.Ordinal), "HTML сохраняет pre");

            var docxPath = Path.Combine(root, "t.docx");
            File.WriteAllText(Path.Combine(root, "m.ditamap"), "<map><title>M</title><topicref href=\"t.dita\"/></map>");
            project.Scan();
            new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), new PublishOptions { Language = "ru" }, docxPath);
            using var docx = WordprocessingDocument.Open(docxPath, false);
            var paragraphs = docx.MainDocumentPart!.Document.Body!.Elements<W.Paragraph>().ToList();
            Check(paragraphs.All(p => p.InnerText.Trim().Length > 0 || p.Elements<W.PPr>().Any(x => x.SectionProperties is not null)),
                "DOCX не содержит отдельных пустых абзацев");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
```

> Если `HtmlPublisher.RenderPreview(doc)` для топика без проекта-карты требует инициализации каталога — тест уже создаёт `DitaProject(root)` и сканирует его; именно так делают существующие проверки.

В `CoreTests.cs`:

```csharp
[Fact] public void VisibleContentTests() => Run(CoreChecks.VisibleContentTests);
```

### Task 5 Step 2: Убедиться, что тест падает

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.VisibleContentTests"`

Expected: `VisibleContent` не существует — RED.

### Task 5 Step 3: Реализовать `VisibleContent` и подключить рендереры

Реализация:

- `HasVisibleInlineContent(node)`: рекурсивно по `Children`: текст с `!string.IsNullOrWhiteSpace` → true; `image`, `xref`, `fn`, `object`, `video`, `audio`, `svg-container`, `foreign`, `mathml`, `ph` с непустыми детьми → true; комментарии/PI/пустые контейнеры игнорировать.
- `IsEmptyTextBlock(node)`: `node.Kind == Element` и `node.Name` в списке текстовых блоков (`p`, `shortdesc`, `li`, `sli`, `choice`, `cmd`, `dd`, `dt`, `stepresult`, `info`, `stepxmp`, `note`, `lq`, `glossdef`) и `!HasVisibleInlineContent(node)`; при этом `pre`/`codeblock`/`screen`/`msgblock`/`lines` и `title` не входят.
- `HasRenderableContent(node)`: если `IsEmptyTextBlock(node)` → false; если есть видимый inline-контент → true; если `node.Name` — структурный/особый (`title`, `table`, `simpletable`, `properties`, `choicetable`, `tgroup`, `thead`, `tbody`, `row`, `entry`, `stentry`, `colspec`, `pre`, `codeblock`, `screen`, `msgblock`, `lines`, `image`, `object`, `draft-comment`, `indexterm`, `related-links`, `topic`, `body` и типы топиков, `map`, `topicmeta`, `prolog`) → не пустой только по правилам выше (структурные контейнеры не удаляются целиком); для контейнеров (`section`, `note`, `div`, `ul`, `ol`, `dl`, `parml`, `lq`, `fig`, `li`, `step`, `substep`, `choice`, `info` и т. п.) → `node.ElementChildren().Any(HasRenderableContent)`.
- `IsSkippable(node)`: `node.Kind == Element` && !исключённый структурный узел && (`IsEmptyTextBlock(node)` || (контейнер и !HasRenderableContent(node))). Не пропускать ничего внутри `pre`-семейства (они сами не skippable).

Подключение:

- `HtmlRenderer.RenderNode` (в `HtmlRenderer.Nodes.cs`) после `Include(node)` и до `PagePlacement`:

```csharp
if (VisibleContent.IsSkippable(node))
{
    return string.Empty;
}
```

- `DocxRenderer.RenderBlock` (в `DocxRenderer.Blocks.cs`):

```csharp
private IEnumerable<OpenXmlCompositeElement> RenderBlock(DitaNode node, int level)
{
    if (!Include(node) || VisibleContent.IsSkippable(node))
    {
        yield break;
    }
    yield return PagePlacement.Of(node) is { } place
        ? PlacedOnPage(RenderBlockCore(node, level), place)
        : (OpenXmlCompositeElement?)null;
}
```

> Здесь важно сохранить прежний поток `PagePlacement`: не возвращайте `null` в `yield`, а оформите как в текущем коде:
> ```csharp
> if (!Include(node) || VisibleContent.IsSkippable(node)) yield break;
> if (PagePlacement.Of(node) is { } place)
> {
>     foreach (var block in PlacedOnPage(RenderBlockCore(node, level), place)) yield return block;
>     yield break;
> }
> foreach (var block in RenderBlockCore(node, level)) yield return block;
> ```

### Task 5 Step 4: Убедиться, что тесты зелёные и старые экспортные не сломаны

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.VisibleContentTests|FullyQualifiedName~CoreTests.DocxTests|FullyQualifiedName~CoreTests.HtmlRenderingTests|FullyQualifiedName~CoreTests.SampleProjectsTests"`

Expected: PASS; DOCX валиден (`OpenXmlValidator` в существующих тестах).

### Task 5 Step 5: Коммит

```powershell
git add src/DitaStudio.Core/Publishing/VisibleContent.cs src/DitaStudio.Core/Publishing/HtmlRenderer.Nodes.cs src/DitaStudio.Docx/DocxRenderer.Blocks.cs tests/DitaStudio.Tests/VisibleContentChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(publishing): пустые строки не выводятся в HTML/DOCX/предпросмотре"
```

---

## Task 6: Выравнивание по ширине в «Авторе»

**Files:**
- Create: `src/DitaStudio.Desktop/Authoring/JustifyingTextFormatter.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs`
- Modify: `src/DitaStudio.Desktop/App.axaml.cs`
- Create: `tests/DitaStudio.Desktop.Tests/JustificationTests.cs`

**Interfaces:**
- Produces: `public sealed class JustifyingTextFormatter : TextFormatter`:
  - `public static void Install()` (идемпотентно подменяет `TextFormatter.Current` обёрткой через `AvaloniaLocator.CurrentMutable.Bind<TextFormatter>().ToConstant(...)`, если это ещё не обёртка);
  - `public override TextLine? FormatLine(...)`, подменяющий `TextParagraphProperties` на `JustifiedParagraphProperties` только для `ITextSource` с `TextView`, зарегистрированного за `BlockEditor` с `JustifyParagraph == true`.
- Produces: `BlockEditor.JustifyParagraph { get; set; }`; при изменении вызывает `TextArea.TextView.Redraw()`.
- Consumes: `TextPresentationRules.ShouldJustify` из Task 4.

### Task 6 Step 1: Написать падающий тест интерфейса

Создайте `tests/DitaStudio.Desktop.Tests/JustificationTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class JustificationTests
{
    [AvaloniaFact]
    public void Author_JustifiesBodyText_ButNotHeading_TableOrExplicitLeft()
    {
        JustifyingTextFormatter.Install();
        Assert.IsType<JustifyingTextFormatter>(TextFormatter.Current);

        var text = string.Join(" ", Enumerable.Repeat("длинное слово", 60));
        var document = DitaDocument.Parse(
            $"<concept id=\"c\"><title>Заголовок</title><conbody>" +
            $"<p>{text}</p><p outputclass=\"align-left\">{text}</p>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry>Ячейка</entry></row></tbody></tgroup></table>" +
            "</conbody></concept>");
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 420, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var title = document.Root.FirstElement("title")!;
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        Assert.True(author.EditorFor(paragraphs[0])!.JustifyParagraph);
        Assert.False(author.EditorFor(title)!.JustifyParagraph);
        Assert.False(author.EditorFor(paragraphs[1])!.JustifyParagraph);
        Assert.False(author.EditorFor(entry)!.JustifyParagraph);

        var view = author.EditorFor(paragraphs[0])!.TextArea.TextView;
        view.EnsureVisualLines();
        var firstLine = view.VisualLines[0].TextLines[0];
        Assert.True(firstLine.WidthIncludingTrailingWhitespace > view.Bounds.Width * 0.8,
            $"первая строка должна заполнять ширину: {firstLine.WidthIncludingTrailingWhitespace} из {view.Bounds.Width}");
        window.Close();
    }
}
```

### Task 6 Step 2: Убедиться, что тест падает

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~JustificationTests"`

Expected: `JustifyingTextFormatter`/`JustifyParagraph` не существуют — RED.

### Task 6 Step 3: Реализовать обёртку и подключить «Автор»

В `JustifyingTextFormatter.cs`:

```csharp
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Rendering;

namespace DitaStudio.Desktop.Authoring;

public sealed class JustifyingTextFormatter : TextFormatter
{
    private static readonly ConditionalWeakTable<TextView, BlockEditor> Registered = new();
    private static bool _installed;
    private readonly TextFormatter _inner;

    private JustifyingTextFormatter(TextFormatter inner) => _inner = inner;

    public static void Install()
    {
        if (_installed || TextFormatter.Current is JustifyingTextFormatter) { _installed = true; return; }
        var wrapper = new JustifyingTextFormatter(TextFormatter.Current);
        AvaloniaLocator.CurrentMutable.Bind<TextFormatter>().ToConstant(wrapper);
        _installed = true;
    }

    internal static void Register(TextView view, BlockEditor editor) => Registered.AddOrUpdate(view, editor);

    public override TextLine? FormatLine(ITextSource textSource, int firstTextSourceIndex,
        double paragraphWidth, TextParagraphProperties paragraphProperties, TextLineBreak? previousLineBreak = null)
    {
        if (ShouldJustify(textSource))
        {
            paragraphProperties = new JustifiedParagraphProperties(paragraphProperties);
        }
        return _inner.FormatLine(textSource, firstTextSourceIndex, paragraphWidth, paragraphProperties, previousLineBreak);
    }

    private static bool ShouldJustify(ITextSource textSource)
    {
        var view = textSource.GetType().GetProperty("TextView")?.GetValue(textSource) as TextView;
        return view is not null && Registered.TryGetValue(view, out var editor) && editor.JustifyParagraph;
    }

    private sealed class JustifiedParagraphProperties : TextParagraphProperties
    {
        private readonly TextParagraphProperties _source;
        public JustifiedParagraphProperties(TextParagraphProperties source) => _source = source;
        public override FlowDirection FlowDirection => _source.FlowDirection;
        public override TextAlignment TextAlignment => TextAlignment.Justify;
        public override double LineHeight => _source.LineHeight;
        public override bool FirstLineInParagraph => _source.FirstLineInParagraph;
        public override TextRunProperties DefaultTextRunProperties => _source.DefaultTextRunProperties;
        public override TextDecorationCollection? TextDecorations => _source.TextDecorations;
        public override TextWrapping TextWrapping => _source.TextWrapping;
        public override double Indent => _source.Indent;
        public override double ParagraphIndent => _source.ParagraphIndent;
        public override double DefaultIncrementalTab => _source.DefaultIncrementalTab;
        public override double LetterSpacing => _source.LetterSpacing;
    }
}
```

> `AvaloniaEdit.Rendering.TextView` имеет свойство `Tag`? Нет — используем `ConditionalWeakTable`, как в коде выше; `BlockEditor` вызывает `Register` в конструкторе после создания `TextArea`.

В `BlockEditor`:

- добавьте поле/свойство:

```csharp
private bool _justifyParagraph;
public bool JustifyParagraph
{
    get => _justifyParagraph;
    set
    {
        if (_justifyParagraph == value) return;
        _justifyParagraph = value;
        TextArea.TextView.Redraw();
    }
}
```

- в конструкторе после инициализации `TextArea` вызовите `JustifyingTextFormatter.Register(TextArea.TextView, this);`.

В `AuthorView.Building.ApplyBlockFormat` после вычисления `HorizontalAlignment`:

```csharp
var alignment = TextFormatting.AlignmentOf(aligned);
editor.JustifyParagraph = TextPresentationRules.ShouldJustify(node, alignment);
```

`HorizontalAlignment` остаётся как сейчас (`center`/`right`/`Stretch`); для `align-left` он тоже `Stretch`, но `JustifyParagraph` станет `false`.

В `App.OnFrameworkInitializationCompleted` перед созданием `MainWindow` вызовите `Authoring.JustifyingTextFormatter.Install();`.

### Task 6 Step 4: Убедиться, что тест зелёный и старые тесты «Автора» не сломаны

Run:

```powershell
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~JustificationTests|FullyQualifiedName~AuthorViewTests"
```

Expected: PASS (если ширина строки в headless-тесте зависит от шрифта/размера окна и проверка `> 0.8 * Bounds.Width` нестабильна — уменьшите окно/длину текста так, чтобы было несколько переносов, но не меняйте смысл проверки: оправданная строка должна быть шире неоправданной; сравните `justifiedWidth > leftWidth` для одинаковых текстов и ширины).

### Task 6 Step 5: Коммит

```powershell
git add src/DitaStudio.Desktop/Authoring/JustifyingTextFormatter.cs src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/App.axaml.cs tests/DitaStudio.Desktop.Tests/JustificationTests.cs
git commit -m "feat(author): выравнивание основного текста по ширине"
```

---

## Task 7: Надёжный диалог смены заголовка и очередь переименования

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs`
- Modify: `src/DitaStudio.Desktop/Views/DocumentView.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/ProjectFileOperations.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/MainViewModel.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`

**Interfaces:**
- Produces: `public void AuthorView.CommitTitleIfChanged()`: фиксирует незаписанные правки и, если нормализованный корневой `title` отличается от последнего обработанного значения, обновляет его и поднимает `RootTitleCommitted`.
- Produces: `public Task ProjectFileOperations.QueueTitleCommittedAsync(IDocumentView pane, Func<string, string, string, Task<bool>>? confirm = null)` — сериализованная очередь; тестовый `confirm` получает `(title, question, detail)`.
- Produces: `public Task ProjectFileOperations.OfferRenameByTitleAsync(IDocumentView pane, Func<string, string, string, Task<bool>>? confirm = null)` — фактическая обработка одного запроса (вызывается из очереди; в тестах можно вызывать напрямую).
- Produces: `public ProjectFileOperations MainViewModel.FileOperations { get; }`.

### Task 7 Step 1: Написать падающие тесты

В `AuthorViewTests.cs`:

```csharp
[AvaloniaFact]
public void RootTitle_CommittedOncePerCompletedChange_AndNotLostAfterRebuild()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Старый</title><conbody><p>Текст.</p></conbody></concept>");
    var events = 0;
    author.RootTitleCommitted += (_, _) => events++;
    var title = document.Root.FirstElement("title")!;
    var editor = Focus(window, author, title, title.InnerText.Length);
    window.KeyTextInput(" Новый");
    Dispatcher.UIThread.RunJobs();

    author.CommitTitleIfChanged();
    Assert.Equal(1, events);
    author.CommitTitleIfChanged();
    Assert.Equal(1, events);

    author.Rebuild(title);
    author.CommitTitleIfChanged();
    Assert.Equal(1, events); // тот же заголовок повторно не спрашиваем
    window.Close();
}
```

В `MainWindowTests.cs`:

```csharp
[AvaloniaFact]
public async Task RenameByTitle_UsesCurrentPath_UpdatesTabsAndNotifiesOnce()
{
    var (window, vm) = await OpenAsync();
    var oldFile = Path.Combine(_project, "concepts", "about.dita");
    var pane = (DocumentView)vm.OpenDocument!(oldFile)!;
    Dispatcher.UIThread.RunJobs();
    pane.Document.Root.FirstElement("title")!.SetText("Новое имя раздела");
    var calls = 0;
    Task<bool> Confirm(string title, string question, string detail)
    {
        calls++;
        return Task.FromResult(true);
    }

    await vm.FileOperations.QueueTitleCommittedAsync(pane, Confirm);
    Dispatcher.UIThread.RunJobs();

    Assert.Equal(1, calls);
    Assert.False(File.Exists(oldFile));
    Assert.True(File.Exists(pane.FilePath));
    Assert.Contains(pane.FilePath!, vm.Documents.Panes.Keys);
    Assert.DoesNotContain(oldFile, vm.Documents.Panes.Keys);
    Assert.Contains(vm.Documents.Tabs, t => string.Equals(t.FullPath, pane.FilePath, StringComparison.OrdinalIgnoreCase));

    // Повторный вызов с тем же заголовком не должен снова спрашивать/падать.
    await vm.FileOperations.QueueTitleCommittedAsync(pane, Confirm);
    Assert.Equal(1, calls);
    window.Close();
}
```

> Имя файла-кандидата зависит от `DocumentTemplates.SuggestId("Новое имя раздела", "concept")`; тест не фиксирует конкретное имя, только `pane.FilePath` и отсутствие старого. Для заголовка выберите значение, дающее имя, отличное от `about.dita` (например, `"Совсем другое название"`).

Добавьте тест отсутствующего файла (ожидается отсутствие исключения и сообщение в статусе):

```csharp
[AvaloniaFact]
public async Task RenameByTitle_MissingFile_DoesNotThrow_AndReportsStatus()
{
    var (window, vm) = await OpenAsync();
    var file = Path.Combine(_project, "concepts", "about.dita");
    var pane = (DocumentView)vm.OpenDocument!(file)!;
    pane.Document.Root.FirstElement("title")!.SetText("Новое имя без файла");
    File.Delete(file);
    var calls = 0;
    await vm.FileOperations.QueueTitleCommittedAsync(pane, (_, _, _) => { calls++; return Task.FromResult(true); });
    Assert.Equal(0, calls);
    Assert.Contains("не найден", vm.StatusText, StringComparison.OrdinalIgnoreCase);
    window.Close();
}
```

### Task 7 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RootTitle_CommittedOnce|FullyQualifiedName~RenameByTitle_"`

Expected: нет `CommitTitleIfChanged`/`QueueTitleCommittedAsync`/`FileOperations` — RED.

### Task 7 Step 3: Реализовать единый учёт заголовка

В `AuthorView`:

- поля `private DitaNode? _rootTitleNode; private string? _handledRootTitle;`
- в `Load(DitaDocument document)` перед `Rebuild()`:

```csharp
_rootTitleNode = document.Root.FirstElement("title");
_handledRootTitle = _rootTitleNode is null ? null : NormalizedTitle(_rootTitleNode);
```

- публичный метод:

```csharp
/// <summary>Фиксирует правку заголовка и сообщает о ней один раз на каждое завершённое изменение.</summary>
public void CommitTitleIfChanged()
{
    if (Document is null) return;
    FlushPendingEdits();
    if (_rootTitleNode is null || _handledRootTitle is null) return;
    var current = NormalizedTitle(_rootTitleNode);
    if (current == _handledRootTitle) return;
    _handledRootTitle = current;
    RootTitleCommitted?.Invoke(this, EventArgs.Empty);
}
```

- в `AuthorView.Building.CreateEditor` удалите локальный `titleAtFocus`/`GotFocusRecorded`-логику сравнения; в `editor.EditCommitted` для корневого `title` вызывайте `CommitTitleIfChanged()` (а не `RootTitleCommitted` напрямую).

> `NormalizedTitle` уже есть в `AuthorView.TitleBadges.cs` (private static) — используйте его.

### Task 7 Step 4: Вызывать фиксацию заголовка во всех точках завершения

В `DocumentView`:

- в `CommitPendingEdits`, ветка `Author`: после `_author.FlushPendingEdits();` вызвать `_author.CommitTitleIfChanged();`
- в `OnTabChanged`, когда уходит вкладка «Автор»: `_author.FlushPendingEdits(); _author.CommitTitleIfChanged();`
- в `ApplySourceToModel` после `_author.Rebuild();`: `_author.CommitTitleIfChanged();` (исходный текст уже в модели)
- `RaiseDirty` / `SnapshotXml` не должны вызывать `CommitTitleIfChanged` — автосохранение/снимок не завершают правку заголовка.

### Task 7 Step 5: Очередь и актуальный путь в `ProjectFileOperations`

Добавьте:

```csharp
private readonly SemaphoreSlim _titleGate = new(1, 1);

public async Task QueueTitleCommittedAsync(IDocumentView pane,
    Func<string, string, string, Task<bool>>? confirm = null)
{
    await _titleGate.WaitAsync();
    try
    {
        await OfferRenameByTitleAsync(pane, confirm);
    }
    finally
    {
        _titleGate.Release();
    }
}
```

В конструкторе подписка:

```csharp
documents.RootTitleCommitted += pane => _ = QueueTitleCommittedAsync(pane);
```

В `OfferRenameByTitleAsync(IDocumentView pane, Func<string,string,string,Task<bool>>? confirm = null)`:

1. `project = pane.FilePath is { } titlePath ? _workspace.ProjectOf(titlePath) ?? _workspace.Project : _workspace.Project;`
2. Если `project is null || pane.FilePath is not { } path || pane.Document.Root.FirstElement("title") is null || ...IsTopicType != true` → return.
3. Найдите файл и убедитесь, что он существует: `var file = project.FindFile(path); if (file is null || !File.Exists(file.FullPath)) { project.Scan(); file = project.FindFile(path); } if (file is null || !File.Exists(file.FullPath)) { _shell.StatusText = Loc.T("Core_FileNotFound0", path); return; }`. Не вызывайте диалог, если файла нет.
4. Дальнейшая логика кандидата — как сейчас (`SuggestId`, `Candidate`, `_renameDeclined`, проверка `currentName == name`/`name_N`, поиск свободного имени). Отказ: `_renameDeclined[path] = newRelative;` return.
5. Подтверждение:

```csharp
var ask = confirm ?? ((title, question, detail) => _ui.Dialogs.ConfirmAsync(title, question + detail));
var agreed = await ask(Loc.T("Msg_TopicTitle"),
    Loc.T("Msg_TheTopicTitleWasChangedRename", file.RelativePath, newRelative),
    Loc.T("Msg_ReferencesToItInTheProject"));
if (!agreed) { _renameDeclined[path] = newRelative; return; }
await MoveFileToAsync(file, newRelative);
_renameDeclined.Remove(path);
```

(Точные аргументы `Loc.T("Msg_TheTopicTitleWasChangedRename", ...)` уже используются в текущем коде; сохраните их.)

В `MoveFileToAsync`:

- перед `RefactorService.MoveFile` проверьте `File.Exists(file.FullPath)`: если нет — `project.Scan();` и попробуйте найти файл по текущему `file.FullPath`; если всё ещё нет — покажите `Loc.T("Core_FileNotFound0", file.FullPath)` и вернитесь, не трогая вкладки;
- после `RefactorService.MoveFile` если `result.ChangedDocuments.Count == 0` и исходного файла уже нет — пересканируйте проект, обновите статус и выйдите без исключения;
- остальное обновление `Panes`/`Tabs`/`ApplyRefactorResult`/`project.Scan()` сохраните; ошибки `IOException` и `UnauthorizedAccessException` показывайте через `MessageAsync` и не меняйте пути вкладок.

В `MainViewModel` сохраните `fileOps` в публичном свойстве:

```csharp
public ProjectFileOperations FileOperations { get; }
...
FileOperations = new ProjectFileOperations(context, Documents);
Map = new MapViewModel(context, Documents, Search, FileOperations);
ProjectPanel = new ProjectViewModel(context, Documents, Recovery, ExternalChanges, Map, FileOperations);
```

### Task 7 Step 6: Убедиться, что тесты зелёные, и прогнать затронутые сценарии

Run:

```powershell
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~RootTitle_|FullyQualifiedName~RenameByTitle_|FullyQualifiedName~MainWindowTests"
```

Expected: PASS. Проверьте также тесты `AuthorViewTests` на старые сценарии Backspace/Enter.

### Task 7 Step 7: Коммит

```powershell
git add src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/Views/DocumentView.cs src/DitaStudio.Presentation/ViewModels/ProjectFileOperations.cs src/DitaStudio.Presentation/ViewModels/MainViewModel.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "fix(author): надёжный диалог смены заголовка и очередь переименования"
```

---

## Task 8: Удаление опустевшего блока по Backspace

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Editing.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`

**Interfaces:**
- Produces: `StructureRequest.RemoveEmptyBlockAfterBackspace`.
- Changes: `AuthorView.OnStructureRequested` обрабатывает новый запрос; удаление не создаёт дополнительный снимок `Undo`, если текст уже удалён в текущей группе ввода.

### Task 8 Step 1: Написать падающие тесты

Добавьте в `AuthorViewTests.cs`:

```csharp
[AvaloniaFact]
public void Backspace_RemovingLastCharacter_RemovesOptionalBlock_AndFocusesPrevious()
{
    var (window, author, document, undo) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>Первый</p><p>X</p></conbody></concept>");
    var p = Paragraphs(document)[1];
    Focus(window, author, p, 1);

    Press(window, Key.Back, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();

    var only = Assert.Single(Paragraphs(document));
    Assert.Equal("Первый", only.InnerText);
    Assert.Same(only, author.CurrentNode);
    Assert.Same(author.EditorFor(only), FocusedEditor(author));
    Assert.Equal(0, undo.Count); // текст и удаление входят в шаг ввода, а не в отдельный структурный снимок
    window.Close();
}

[AvaloniaFact]
public void Backspace_DoesNotRemoveOnlyMandatoryBlock_AndDeleteDoesNotRemoveByBackspaceRule()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>X</p></conbody></concept>");
    var p = Paragraphs(document)[0];
    Focus(window, author, p, 1);
    Press(window, Key.Back, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
    Assert.Equal("", Assert.Single(Paragraphs(document)).InnerText);
    window.Close();

    (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>X</p></conbody></concept>");
    p = Paragraphs(document)[0];
    Focus(window, author, p, 0);
    Press(window, Key.Delete, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
    Assert.Equal("", Assert.Single(Paragraphs(document)).InnerText);
    window.Close();
}

[AvaloniaFact]
public void Backspace_RemovingTextSelection_DeletesNowEmptyBlock()
{
    var (window, author, document, _) = Show(
        "<concept id=\"c\"><title>Т</title><conbody><p>Первый</p><p>Целиком</p></conbody></concept>");
    var editor = Focus(window, author, Paragraphs(document)[1], 0);
    editor.Select(0, editor.Text.Length);
    Press(window, Key.Back, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
    Assert.Single(Paragraphs(document));
    window.Close();
}
```

### Task 8 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~Backspace_RemovingLastCharacter|FullyQualifiedName~Backspace_DoesNotRemoveOnlyMandatoryBlock|FullyQualifiedName~Backspace_RemovingTextSelection_DeletesNowEmptyBlock"`

Expected: после Backspace остаётся пустой `<p>` — RED.

### Task 8 Step 3: Реализовать

В `BlockEditor`:

1. Добавьте в `StructureRequest` значение `RemoveEmptyBlockAfterBackspace`.
2. В `OnKeyDownTunnel` в начале обработчика запоминайте, была ли нажата Backspace, и сбрасывайте флаг после обработки:

```csharp
private bool _backspaceEdit;
private bool _emptyBlockAfterBackspace;
```

В начале `OnKeyDownTunnel` (до `if (ctrl)`):

```csharp
_backspaceEdit = e.Key == Key.Back;
if (_backspaceEdit)
{
    _emptyBlockAfterBackspace = false;
    Dispatcher.UIThread.Post(() => _backspaceEdit = false, DispatcherPriority.Input);
}
```

3. В `OnDocumentChanged` после `_content.Replace(...)` и `_dirty = true`:

```csharp
if (_backspaceEdit && e.RemovalLength > 0 && _content.Length == 0 &&
    _content.IsFirstSegment && _content.IsLastSegment && !_emptyBlockAfterBackspace)
{
    _emptyBlockAfterBackspace = true;
    Flush();
    Dispatcher.UIThread.Post(() =>
    {
        if (_content.Length == 0 && _content.IsFirstSegment && _content.IsLastSegment)
        {
            Raise(StructureRequest.RemoveEmptyBlockAfterBackspace, 0);
        }
    }, DispatcherPriority.Background);
}
```

> Если `DispatcherPriority.Input` в Avalonia 11 называется иначе/недоступен — используйте `DispatcherPriority.Background`; главное, чтобы сброс флага происходил после синхронной обработки нажатия. Не поднимайте событие синхронно внутри `OnDocumentChanged`: это реентерабельная правка дерева.

4. В `AuthorView.Editing.OnStructureRequested` добавьте ветку:

```csharp
StructureRequest.RemoveEmptyBlockAfterBackspace => HandleRemoveEmptyBlockAfterBackspace(e.Node),
```

и метод:

```csharp
private bool HandleRemoveEmptyBlockAfterBackspace(DitaNode node)
{
    if (node.Parent is not { } parent || node.Name == "title" || !VisibleContent.IsEmptyTextBlock(node))
    {
        return false;
    }

    // Нельзя удалять единственный обязательный/последний блок: пользователю некуда будет поставить курсор.
    var previous = EditCommands.PreviousElement(node);
    var next = EditCommands.NextElement(node);
    if (previous is null && next is null)
    {
        return false;
    }

    var names = DitaCatalog.Default.ChildNames(parent).ToList();
    var index = EditCommands.ElementIndexOf(parent, node);
    var without = new List<string>(names);
    without.RemoveAt(index);
    var parentDef = DitaCatalog.Default.Get(parent.Name);
    if (parentDef is null || !parentDef.Automaton.CanInsertAt(without, index, node.Name))
    {
        return false; // удаление нарушило бы контент-модель
    }

    node.RemoveSelf();
    Modified();
    var focus = previous ?? next;
    RefreshChildren(parent, new[] { node }, focus, focus == previous ? InlineContent.FromNode(focus).Length : 0);
    return true;
}
```

> Если `DitaCatalog.ChildNames`/`ModelAutomaton.CanInsertAt` недоступны из Desktop (private/internal), используйте существующий публичный способ проверки — например, добавьте в ядро `DitaCatalog.CanDelete(DitaNode)` с той же логикой (`without` + `automaton.CanInsertAt`) и вызовите его; это предпочтительнее дублирования. Не вызывайте `BeforeStructuralEdit` в этом методе: снимок отмены уже сделан в `DocumentView.OnTextChanging` перед удалением текста, иначе получится лишний шаг отмены.

В `AuthorView.Editing.cs` уже есть using `DitaStudio.Core.Schema` и `DitaStudio.Core.Publishing` — проверьте компиляцию.

### Task 8 Step 4: Убедиться, что тесты зелёные, включая старые Backspace-сценарии

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~Backspace_|FullyQualifiedName~Shortdesc_TextErased"`

Expected: PASS. Если существующий `Backspace_AtStartOfNumberedParagraph_RemovesNumbering_ThenMerges` ломается — проверьте, что новый путь не срабатывает, когда блок ещё не пуст и Backspace обработан как структурный запрос.

### Task 8 Step 5: Коммит

```powershell
git add src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.Editing.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat(author): Backspace удаляет опустевший блок"
```

---

## Task 9: Преобразование HTML из Word со списками-абзацами

**Files:**
- Modify: `src/DitaStudio.Core/Editing/HtmlToDita.cs`
- Modify: `tests/DitaStudio.Tests/HtmlPasteChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Produces: `public sealed record HtmlToDitaOptions(bool FlattenLists = false);` (namespace `DitaStudio.Core.Editing`).
- Changes: `HtmlToDita.Convert(string html, Func<string, string?>? imageResolver = null, HtmlToDitaOptions? options = null)`.
- Diff: при `FlattenLists = true` `ul/ol/li` не попадают в результат; их элементы становятся `p`, включая вложенные списки и списки внутри ячеек таблиц; таблицы/изображения/ссылки не меняются.
- Diff: HTML-ссылка `<a href="…">текст</a>` становится `xref` с `href`; для абсолютного `http`/`https`/`mailto`-адреса дополнительно ставятся `scope="external"` и `format="html"`. Ссылка без `href` остаётся обычным текстом.

### Task 9 Step 1: Написать падающий тест

В `tests/DitaStudio.Tests/HtmlPasteChecks.cs` добавьте метод:

```csharp
internal static void HtmlPasteFlattenTests()
{
    Section("Вставка из Word: списки превращаются в обычные абзацы");

    var html = """
        <p>До списка</p>
        <ol><li>Первый <b>жирный</b></li><li>Второй<ul><li>Вложенный</li></ul></li></ol>
        <ul><li>Маркер</li></ul>
        <p>После списка</p>
        """;
    var blocks = HtmlToDita.Convert(html, options: new HtmlToDitaOptions(FlattenLists: true));
    Check(blocks.All(b => b.Name == "p"),
        "ни ul/ol/li не осталось: " + string.Join(",", blocks.Select(b => b.Name)));
    Check(blocks.Select(b => b.InnerText).SequenceEqual(new[]
        { "До списка", "Первый жирный", "Второй", "Вложенный", "Маркер", "После списка" }),
        "тексты пунктов сохранены в порядке чтения: " + string.Join(" | ", blocks.Select(b => b.InnerText)));
    Check(blocks[1].Descendants().Any(n => n.Name == "b" && n.InnerText == "жирный"),
        "оформление внутри пункта сохранено");

    var linked = HtmlToDita.Convert(
        "<p>См. <a href=\"https://example.com/docs\">документацию</a> и <a name=\"anchor\">якорь</a></p>",
        options: new HtmlToDitaOptions(FlattenLists: true))[0];
    var xref = linked.Descendants().FirstOrDefault(n => n.Name == "xref");
    Check(xref is not null && xref.GetAttribute("href") == "https://example.com/docs" &&
          xref.GetAttribute("scope") == "external" && xref.GetAttribute("format") == "html" &&
          xref.InnerText == "документацию",
        "ссылка Word становится xref с href/scope/format и текстом");
    Check(!linked.Descendants().Any(n => n.Name == "xref" && n.InnerText == "якорь"),
        "a без href остаётся обычным текстом");

    var table = HtmlToDita.Convert(
        "<table><tr><td><ul><li>В ячейке</li></ul></td></tr></table>",
        options: new HtmlToDitaOptions(FlattenLists: true))[0];
    var entry = table.Descendants().First(n => n.Name == "entry");
    Check(entry.ElementChildren().All(n => n.Name == "p") &&
          entry.ElementChildren().Single().InnerText == "В ячейке",
        "список внутри ячейки тоже стал обычным абзацем");

    var normal = HtmlToDita.Convert("<ul><li>Пункт</li></ul>");
    Check(normal.Count == 1 && normal[0].Name == "ul", "режим по умолчанию сохраняет список");
}
```

В `CoreTests.cs`:

```csharp
[Fact] public void HtmlPasteFlattenTests() => Run(CoreChecks.HtmlPasteFlattenTests);
```

### Task 9 Step 2: Убедиться, что тест падает

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.HtmlPasteFlattenTests"`

Expected: нет `HtmlToDitaOptions`/параметра `options` — RED.

### Task 9 Step 3: Реализовать

`HtmlToDita.cs`:

```csharp
/// <summary>Режим преобразования HTML из буфера (Word): списки — обычными абзацами.</summary>
public sealed record HtmlToDitaOptions(bool FlattenLists = false);

public static IReadOnlyList<DitaNode> Convert(string html,
    Func<string, string?>? imageResolver = null, HtmlToDitaOptions? options = null)
{
    var blocks = new Parser(Fragment(html), imageResolver).Parse();
    return options?.FlattenLists == true ? FlattenLists(blocks) : blocks;
}
```

`FlattenLists`:

- рекурсивно обходит результат;
- для каждого элемента с именем `ul`/`ol`: для каждого дочернего `li`/`sli`/`choice` в порядке следования создаёт `DitaNode.Element("p")`, переносит в него inline-содержимое пункта (текст, `b/i/u/codeph/xref/image/...`) до вложенного списка; затем рекурсивно разворачивает вложенные списки сразу после этого абзаца; вложенные `li` не смешиваются в текст родителя;
- для остальных контейнеров (в т.ч. `entry`, `note`, `li` в не-списке, `tgroup`, `row`, `table`) заменяет в `Children` каждый `ul`/`ol` на последовательность полученных `p` (с сохранением порядка), а затем рекурсивно обрабатывает остальных детей;
- если у `li` нет ни текста, ни inline-элементов, пустой `p` можно не создавать (пустые строки всё равно отфильтрует `VisibleContent`).

**Ссылки `<a>`.** В `Parser.PushInline` до общего списка обёрток обработайте `name == "a"`:
если `Attribute(attributes, "href")` непуст, создайте `var xref = DitaNode.Element("xref")`,
поставьте `xref.SetAttribute("href", href)`, для `http://`, `https://`, `mailto:` — также
`scope="external"` и `format="html"`, положите `xref` в текущий inline-родитель (или в новый `p`,
если `_block is null`), сделайте его текущим `_inline.Peek()` и запомните один уровень
`_spanDepth.Push(1)`, чтобы существующий `Close("a")` корректно снял его через `PopInline`.
Если `href` нет, не создавайте обёртку — текст внутри обработается как обычный.

### Task 9 Step 4: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.HtmlPasteTests|FullyQualifiedName~CoreTests.HtmlPasteFlattenTests"`

Expected: PASS; существующий `HtmlPasteTests` (режим по умолчанию) остаётся зелёным.

### Task 9 Step 5: Коммит

```powershell
git add src/DitaStudio.Core/Editing/HtmlToDita.cs tests/DitaStudio.Tests/HtmlPasteChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(core): HTML из Word со списками-абзацами"
```

---

## Task 10: Универсальная вставка картинки без нумерации

**Files:**
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.ImagesAndLinks.cs`
- Create: `tests/DitaStudio.Desktop.Tests/ImagePlacementTests.cs`

**Interfaces:**
- Produces: `IAuthorSurface.InsertUnnumberedImage(DitaNode image)` (`bool`).
- Produces: `AuthorSurfaceBase.InsertUnnumberedImage(DitaNode image)` — общий алгоритм: inline → выбранная позиция вставки → `PlaceBlock(CurrentNode, "p")` → ближайший допустимый предок; null/`false`, если места нет.
- Consumes: `AuthorSurfaceBase.InsertSlotOverride()` (уже есть), `EditCommands.InsertInto`, `PlaceBlock`, `Changed`.

### Task 10 Step 1: Написать падающие тесты

Создайте `tests/DitaStudio.Desktop.Tests/ImagePlacementTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class ImagePlacementTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private static DitaNode Image() => DitaNode.Element("image");

    [AvaloniaFact]
    public void UnnumberedImage_WhenCursorNotInText_GoesAfterCurrentBlock_InNewParagraph()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый</p><p>Второй</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var first = body.FirstElement("p")!;
        author.CurrentNode = first;
        var image = Image();
        image.SetAttribute("href", "pic.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));
        Assert.Equal(new[] { "Первый", "Второй" }, body.ElementChildren().Where(n => n.Name == "p").Select(n => n.InnerText).Take(2).ToArray());
        var inserted = body.ElementChildren().Skip(1).First();
        Assert.Equal("p", inserted.Name);
        Assert.Same(image, inserted.FirstElement("image"));
        window.Close();
    }

    [AvaloniaFact]
    public void UnnumberedImage_UsesChosenInsertPointBeforeBlock()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый</p><p>Второй</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var second = body.ElementChildren().Last(n => n.Name == "p");
        author.CurrentNode = second;
        Assert.True(author.PlaceInsertPointBefore(second));
        var image = Image();
        image.SetAttribute("href", "pic.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));
        var names = body.ElementChildren().Select(n => n.Name).ToArray();
        Assert.Equal(new[] { "p", "p", "p" }, names);
        Assert.Same(image, body.ElementChildren().ElementAt(1).FirstElement("image"));
        window.Close();
    }

    [AvaloniaFact]
    public void UnnumberedImage_WhenCursorInText_RemainsInline()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        author.EditorFor(p)!.FocusEditor(3);
        Dispatcher.UIThread.RunJobs();
        var image = Image();
        image.SetAttribute("href", "pic.png");

        Assert.True(author.Surface.InsertUnnumberedImage(image));
        author.FlushPendingEdits();
        Assert.Single(p.Descendants().Where(n => n.Name == "image"));
        Assert.Null(p.FirstElement("image")?.GetAttribute("placement"));
        Assert.Single(document.Root.Descendants().Where(n => n.Name == "p"));
        window.Close();
    }
}
```

### Task 10 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~ImagePlacementTests"`

Expected: нет `InsertUnnumberedImage` — RED.

### Task 10 Step 3: Реализовать общий алгоритм

В `IDocumentView.cs` в `IAuthorSurface`:

```csharp
/// <summary>Вставляет изображение без нумерации в строку или в допустимый блок в месте курсора/выбранной позиции.</summary>
bool InsertUnnumberedImage(DitaNode image) => false;
```

В `AuthorSurfaceBase`:

```csharp
public bool InsertUnnumberedImage(DitaNode image)
{
    if (Document is null || CurrentNode is null) return false;
    if (InsertInlineNode(image)) return true;

    var paragraph = DitaNode.Element("p");
    paragraph.Add(image);
    DitaNode? created = null;
    if (InsertSlotOverride() is var (slotParent, slotIndex) && slotParent is not null)
    {
        created = EditCommands.InsertInto(slotParent, "p", slotIndex);
    }
    created ??= PlaceBlock(CurrentNode, "p");
    if (created is null) return false;
    if (created.FirstElement("image") is null)
    {
        created.Add(image);
    }
    Changed(created, created.Parent);
    return true;
}
```

> Если `EditCommands.InsertInto` возвращает `DitaNode?` и сам создаёт пустой `p`, добавьте в него `image`. Не забудьте `FlushPendingEdits()` перед `InsertSlotOverride`/`PlaceBlock`, чтобы курсор/правки были актуальны; сохраните `BeforeStructuralEdit`-семантику через `Changed` (в базовом классе `Changed` не пушит Undo, это делает `AuthorView`? Проверьте текущие реализации `InsertFigure`/`InsertBlocks`: используйте тот же шаблон с `FlushPendingEdits` и `BeforeStructuralEdit`, чтобы вставка была одним шагом отмены; тогда добавляйте `BeforeStructuralEdit(Loc.T("Author_Insert0", "image"))` перед изменением. Для `InsertInlineNode` отмена уже обрабатывается существующим путём, поэтому не дублируйте.)

В `AuthorView.cs` `AuthorViewSurface` (реализация интерфейса) не нужен отдельный override — `AuthorSurfaceBase` уже реализует публичный метод. В `InsertViewModel.InsertImageFile` ветку `if (!numbered)` замените на:

```csharp
if (!numbered)
{
    if (!pane.Author.InsertUnnumberedImage(image))
    {
        _shell.StatusText = Loc.T("Msg_PutTheCursorInTheParagraph");
        return;
    }

    _docs.RefreshAllTabTitles();
    return;
}
```

В `AuthorView.Paste.PasteImage` после сохранения файла:

```csharp
if (Surface.InsertUnnumberedImage(image))
{
    StatusRequested?.Invoke(this, Loc.T("Author_ImagePasted0", href));
    return true;
}
return false;
```

Удалите прежние дублирующие `InsertInlineNode`/`BlockClipboard.FindInsertion` для картинки в `PasteImage`.

### Task 10 Step 4: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~ImagePlacementTests|FullyQualifiedName~PasteImage_PutsFile|FullyQualifiedName~InsertImageFile_Numbered"`

Expected: PASS.

### Task 10 Step 5: Коммит

```powershell
git add src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.ImagesAndLinks.cs tests/DitaStudio.Desktop.Tests/ImagePlacementTests.cs
git commit -m "feat(author): ненумерованная картинка вставляется в любое допустимое место"
```

---

## Task 11: Вставка текста из Word в позицию курсора

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs` — добавить `InsertBlocks(DitaNode parent, int index, IReadOnlyList<DitaNode> blocks, bool pushUndo = true)`, чтобы вставка из Word была одним шагом отмены.
- Modify: `tests/DitaStudio.Desktop.Tests/PasteFromWordTests.cs`

**Interfaces:**
- Consumes: `HtmlToDita.Convert(html, SaveImageSource, new HtmlToDitaOptions(FlattenLists: true))` из Task 9; `IAuthorSurface.InsertUnnumberedImage`/inline insertion из Task 10 для картинок.
- Produces: `PasteHtml(string html)` вставляет максимум возможного in-place в активный `BlockEditor`; при отсутствии активного редактора — прежняя блочная вставка.

### Task 11 Step 1: Написать падающие тесты

Добавьте в `PasteFromWordTests.cs`:

```csharp
[AvaloniaFact]
public void PasteHtml_FromWord_InsertsTextAndFlattenedListAtCaret_NotNewBlocks()
{
    var (window, author, document) = Show(Text, _root);
    var p = document.Root.Descendants().First(n => n.Name == "p");
    var editor = author.EditorFor(p)!;
    editor.FocusEditor("Начало.".Length);
    Dispatcher.UIThread.RunJobs();

    var html = """
        <!--StartFragment--><p>Первый <b>жирный</b></p>
        <ol><li>Раз</li><li>Два <a href="https://example.com">сайт</a></li></ol><!--EndFragment-->
        """;
    Assert.True(author.PasteHtml(html));
    author.FlushPendingEdits();

    Assert.Single(document.Root.Descendants().Where(n => n.Name == "p"));
    Assert.DoesNotContain(p.Descendants(), n => n.Name is "ol" or "ul" or "li");
    Assert.Contains(p.Descendants(), n => n.Name == "b" && n.InnerText == "жирный");
    Assert.Contains(p.Descendants(), n => n.Name == "xref" && n.GetAttribute("href") == "https://example.com");
    Assert.StartsWith("Начало.Первый жирный Раз Два", p.InnerText);
    window.Close();
}

[AvaloniaFact]
public void PasteHtml_FromWord_TableAtCaretSplitsParagraphAtCursor()
{
    var (window, author, document) = Show("<concept id=\"c\"><title>Т</title><conbody><p>До ПОСЛЕ</p></conbody></concept>", _root);
    var p = document.Root.Descendants().First(n => n.Name == "p");
    author.EditorFor(p)!.FocusEditor(3); // между «До » и «ПОСЛЕ»
    Dispatcher.UIThread.RunJobs();

    var html = "<!--StartFragment--><p>Вставка</p><table><tr><td>A</td></tr></table><!--EndFragment-->";
    Assert.True(author.PasteHtml(html));
    author.FlushPendingEdits();

    var body = document.Root.FirstElement("conbody")!;
    var children = body.ElementChildren().ToList();
    Assert.Equal(new[] { "p", "table", "p" }, children.Select(n => n.Name).ToArray());
    Assert.Contains("До Вставка", children[0].InnerText);
    Assert.Contains("A", children[1].InnerText);
    Assert.Equal("ПОСЛЕ", children[2].InnerText.Trim());
    window.Close();
}

[AvaloniaFact]
public void PasteHtml_FromWord_ImageInsideParagraph_RemainsImageAtCaret()
{
    var (window, author, document) = Show(Text, _root);
    var p = document.Root.Descendants().First(n => n.Name == "p");
    author.EditorFor(p)!.FocusEditor("Начало.".Length);
    Dispatcher.UIThread.RunJobs();
    var png = Convert.ToBase64String(Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
    var html = $"<p>Текст <img src=\"data:image/png;base64,{png}\" alt=\"Схема\"> конец</p>";
    Assert.True(author.PasteHtml(html));
    author.FlushPendingEdits();
    Assert.Single(document.Root.Descendants().Where(n => n.Name == "p"));
    Assert.Single(p.Descendants().Where(n => n.Name == "image"));
    Assert.Contains("Текст", p.InnerText);
    window.Close();
}
```

### Task 11 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PasteFromWordTests"`

Expected: старый `PasteHtml` создаёт новые блоки, оставляет `ol/li`, таблица уезжает после абзаца — RED.

### Task 11 Step 3: Реализовать вставку в позицию курсора

В `AuthorView.Paste.cs`:

1. В `PasteHtml(string html)` начните с `var blocks = HtmlToDita.Convert(html, SaveImageSource, new HtmlToDitaOptions(FlattenLists: true));` и проверки пустоты.
2. Определите активный редактор: `var editor = _activeEditor is { } active && ReferenceEquals(active.Node, CurrentNode) && _order.Contains(active) ? active : null;` (поле `_activeEditor` уже есть; если CurrentNode не совпадает, курсор не в тексте).
3. Если `editor is not null`:
   - Соберите ведущие inline-совместимые блоки: `leading = blocks.TakeWhile(b => b.Name == "p").ToList()` (Word-абзацы после `FlattenLists` — `p`; таблица и прочие блочные — нет).
   - Если `leading.Count > 0`:

```csharp
var wrapper = DitaNode.Element("ph");
for (var i = 0; i < leading.Count; i++)
{
    if (i > 0) wrapper.Add(DitaNode.Text(" "));
    foreach (var child in leading[i].Children.ToList())
    {
        leading[i].Remove(child);
        wrapper.Add(child);
    }
}
BeforeStructuralEdit?.Invoke(this, Loc.T("Menu_Paste"));
editor.InsertFragment(wrapper); // вставляет детей wrapper, не сам wrapper; заменяет выделение
editor.TextArea.Focus();
```

`BlockEditor.InsertFragment` уже заменяет выделение: при непустом `TextArea.Selection` он удаляет `SurroundingSegment` через `Document.Remove`, затем вставляет детей `wrapper` в `CaretOffset`. Не заменяйте этот путь на `InsertTyped`/`ReplaceSelectionWithText` — они потеряют разметку.

   - Оставшиеся блоки `var rest = blocks.Skip(leading.Count).ToList()`:
     - Если `rest.Count == 0`: `editor.Flush()`/`FlushPendingEdits` не обязателен; `editor.TextArea.Focus()`; `StatusRequested`; верните `true`. Модель обновится через `WriteBack` при `Flush`.
     - Если `rest.Count > 0`: после вставки ведущих абзацев сохраните `var caret = editor.CaretOffset; editor.Flush(); var head = editor.Node; var parent = head.Parent;` разделите `head` по позиции после вставленного текста: `var tail = BlockOperations.SplitBlock(head, caret);` (если `tail is null` — fallback: не вставляйте rest, верните `false`/сообщение; но ведущие уже вставлены — лучше проверить `tail` до изменения: для `rest` потребуется место; если нельзя, откажитесь от всей вставки до мутации). Перед изменением проверьте `DitaCatalog.CanInsert(parent, rest[i].Name, index + i)` для каждого `rest`; если нельзя — верните `false` с сообщением и не меняйте документ (ведущие не вставляйте).
     - Вставьте `rest` после `head` в `parent` на индекс `head.IndexInParent + 1` через `Surface.InsertBlocks(parent, index, rest)`; чтобы не было второго снимка отмены, добавьте в `AuthorSurfaceBase.InsertBlocks` необязательный параметр `bool pushUndo = true` и при вызове из `PasteHtml` передайте `pushUndo:false` (BeforeStructuralEdit уже вызван один раз перед `InsertFragment`; при `rest` без leading — вызовите его один раз перед `InsertBlocks`). `InsertBlocks` при `pushUndo:false` не вызывает `BeforeStructuralEdit`, но `FlushPendingEdits` внутри всё равно безопасен.
     - Сфокусируйтесь на первом изменённом редакторе или оставьте курсор вставленного текста; обновите статус.
4. Если `editor is null` или ведущих/rest нет — используйте прежний путь `BlockClipboard.FindInsertion(current, blocks)` + `Surface.InsertBlocks(...)` (но `blocks` уже с `FlattenLists`, так что списки станут абзацами) и `SelectSpan`.
5. Идентификаторы: если в `rest` есть узлы с `id`, вызовите `BlockClipboard.MakeIdsUnique(Document, rest)` до вставки; для inline-детей `id` обычно нет, но проверьте.
6. После успеха `SelectSpan` не вызывайте для inline-случая (иначе потеряется курсор); для блочного случая можно оставить как раньше.

> Если реализация `BlockOperations.SplitBlock` после `editor.Flush()` меняет `InlineContent`/модель так, что `editor`-ссылка устарела, после split используйте `SelectSpan`/`CurrentNode` и не обращайтесь к старому редактору. В тесте проверяется только модель/текст и валидность; для inline-only курсор должен остаться в том же блоке.

### Task 11 Step 4: Убедиться, что тесты зелёные и старые вставки работают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PasteFromWordTests|FullyQualifiedName~ImagePlacementTests"`

Expected: PASS; проверьте `DitaValidator` в тестах (нет ошибок контент-модели).

### Task 11 Step 5: Коммит

```powershell
git add src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs tests/DitaStudio.Desktop.Tests/PasteFromWordTests.cs
git commit -m "feat(author): вставка текста из Word в позицию курсора"
```

---

## Task 12: Единый построитель HTML издания в памяти

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/HtmlPublisher.cs`
- Create: `tests/DitaStudio.Tests/MapPreviewBuilderChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Produces: `public sealed record PreviewHeading(string Id, string Title, int Level);` (namespace `DitaStudio.Core.Publishing`).
- Produces: `public string HtmlPublisher.RenderMapPreviewInMemory(string mapPath, PublishOptions? options = null, string? extraCss = null)` — полный HTML издания без записи файлов и копирования картинок; картинки в нём — абсолютные `file:///`-URI (как в `RenderMapPagedParts`), поэтому браузер предпросмотра их подхватывает.
- Produces: `public IReadOnlyList<PreviewHeading> HtmlPublisher.GetMapPreviewHeadings(string mapPath, PublishOptions? options = null)` — заголовки для навигации карты: те же строки/якоря, что в оглавлении `BuildSingleFileBody` (`MapTree.PublicationOrderWithHeadings`, `TocRules.Includes`, `AnchorFor`/`head-…`).
- Produces: `public IReadOnlyList<PreviewHeading> HtmlPublisher.GetTopicPreviewHeadings(DitaDocument document)` — корневой `title` с id корня и `title` вложенных `section`/`sectiondiv`, у которых есть `id` (без id цель перехода не создать — такая строка пропускается); уровень — глубина вложенности.
- Changes: `RenderMapPreview(mapPath, outputDirectory, options)` — файловая обёртка: вызывает `RenderMapPreviewInMemory`, создаёт `outputDirectory`, пишет `index.html` (или безопасное имя) через `AtomicFile.WriteAllText`/`File.WriteAllText` temp-preview; возвращает путь. Не копирует картинки.
- Changes: `RenderMapPagedParts` использует тот же набор `RenderOptions`/построение `BuildSingleFileBody` и общие настройки, что `RenderMapPreviewInMemory`; HTML-оболочка страницы и «Страницы» не должны расходиться по составу топиков/оглавлению.

### Task 12 Step 1: Написать падающий тест

Создайте `tests/DitaStudio.Tests/MapPreviewBuilderChecks.cs`:

```csharp
using System.Text.RegularExpressions;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void MapPreviewBuilderTests()
    {
        Section("Предпросмотр карты строится из того же тела, что единый HTML");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "a.dita"),
                "<concept id=\"a\"><title>Первый</title><conbody><p>Текст A</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "b.dita"),
                "<concept id=\"b\"><title>Второй</title><conbody><p>Текст B</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "m.ditamap"),
                "<map><title>Книга</title><topicref href=\"a.dita\"/><topicref href=\"b.dita\"/></map>");
            var project = new DitaProject(root);
            project.Scan();

            var publisher = new HtmlPublisher(project);
            var preview = publisher.RenderMapPreviewInMemory(Path.Combine(root, "m.ditamap"));
            Check(preview.Contains("<title>Книга</title>", StringComparison.Ordinal), "HTML-предпросмотр содержит заголовок карты");
            Check(preview.Contains("Текст A", StringComparison.Ordinal) && preview.Contains("Текст B", StringComparison.Ordinal),
                "HTML-предпросмотр содержит все топики издания");
            Check(preview.Contains("toc-inline", StringComparison.Ordinal), "оглавление издания есть в предпросмотре");
            Check(preview.Contains("href=\"#", StringComparison.Ordinal), "ссылки оглавления — внутренние якоря");
            Check(Directory.GetFiles(root).All(f => !Path.GetFileName(f).StartsWith("style", StringComparison.OrdinalIgnoreCase)),
                "RenderMapPreviewInMemory не пишет style.css в проект");
            var headings = publisher.GetMapPreviewHeadings(Path.Combine(root, "m.ditamap"));
            Check(headings.Count >= 2 && headings.Any(h => h.Title == "Первый") &&
                  headings.All(h => !string.IsNullOrWhiteSpace(h.Id)),
                "заголовки карты для навигации содержат названия и якоря");

            var outDir = Path.Combine(root, "out");
            var exported = publisher.Publish(Path.Combine(root, "m.ditamap"),
                new PublishOptions { OutputDirectory = outDir, SingleFile = true }).EntryFile;
            var exportedHtml = File.ReadAllText(exported);
            static string Main(string html) =>
                Regex.Match(html, "<main>(.*?)</main>", RegexOptions.Singleline).Groups[1].Value;
            var previewMain = Regex.Replace(Main(preview), "src=\"[^\"]+\"", "src=\"_\"");
            var exportMain = Regex.Replace(Main(exportedHtml), "src=\"[^\"]+\"", "src=\"_\"");
            Check(previewMain == exportMain, "тело предпросмотра совпадает с телом единого HTML-экспорта");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
```

В `CoreTests.cs`:

```csharp
[Fact] public void MapPreviewBuilderTests() => Run(CoreChecks.MapPreviewBuilderTests);
```

### Task 12 Step 2: Убедиться, что тест падает

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.MapPreviewBuilderTests"`

Expected: нет `RenderMapPreviewInMemory` — RED.

### Task 12 Step 3: Реализовать построитель в памяти

В `HtmlPublisher` добавьте общий private-метод для `RenderOptions`/дерева или продублируйте настройку из `RenderMapPagedParts` в новом методе:

```csharp
public string RenderMapPreviewInMemory(string mapPath, PublishOptions? options = null, string? extraCss = null)
{
    options ??= new PublishOptions();
    var tree = MapTree.Build(_project, mapPath, node => PublishFilter.IsIncluded(node, options));
    var labels = Labels.For(options.Language ?? DocumentLanguage.ForPublication(_project.TryGetDocument(mapPath)));
    var fileNames = AssignFileNames(tree.PublicationOrder.ToList());
    var renderOptions = new RenderOptions
    {
        Labels = labels,
        ShowDraftComments = true,
        ImageSource = absolute => new Uri(absolute).AbsoluteUri,
        Filter = node => PublishFilter.IsIncluded(node, options),
        FlagRules = options.FlagConditions,
        PassthroughRules = options.PassthroughConditions,
        Numbering = new HeadingNumbering(_project.DocxLayout.NumberHeadings, _project.DocxLayout.NumberingDepth),
        NumberFiguresAndTables = _project.DocxLayout.NumberFiguresAndTables,
        CaptionSeparator = _project.DocxLayout.CaptionSeparator,
        MarkMissingImages = true,
        CrossReferences = new CrossReferenceLabels(),
        SingleFileAnchors = true,
        TopicLink = (path, id) =>
        {
            var full = Path.GetFullPath(path);
            return fileNames.ContainsKey(full)
                ? "#" + AnchorFor(full, id ?? RootIdOf(full))
                : id is null ? "#" : "#" + id;
        }
    };
    var body = BuildSingleFileBody(tree, renderOptions, labels);
    var css = LoadCustomCss(out _);
    if (!string.IsNullOrEmpty(extraCss))
    {
        css = string.IsNullOrEmpty(css) ? extraCss : css + "\n" + extraCss;
    }
    return Page(tree.Root.Title, null, body, labels, css);
}
```

`RenderMapPagedParts` перепишите так, чтобы он использовал тот же `BuildPreviewTreeOptions` helper (вынесите повторяющуюся настройку `RenderOptions` в private-метод `PreviewRenderOptions(tree, options, fileNames, includePageNumbers?)`; тогда тест совпадения тела проходит). `RenderMapPreview` замените на:

```csharp
public string RenderMapPreview(string mapPath, string outputDirectory, PublishOptions? options = null)
{
    Directory.CreateDirectory(outputDirectory);
    var html = RenderMapPreviewInMemory(mapPath, options);
    var entry = Path.Combine(outputDirectory, SafeFileName(Path.GetFileNameWithoutExtension(mapPath)) + ".html");
    File.WriteAllText(entry, html, new UTF8Encoding(false));
    return entry;
}
```

> Если существующие тесты `BrokenTopicChecks`/`ProjectChecks` ожидают конкретное имя/картинки `RenderMapPreview`, поправьте только ожидания, не ломая смысл: главное — тот же HTML и отсутствие копирования ассетов. Для `Publish` (реальный экспорт) путь `PublishSingleFile`/`ImageSource` не меняется: там картинки по-прежнему копируются в `media/`.

### Task 12 Step 4: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.MapPreviewBuilderTests|FullyQualifiedName~CoreTests.BrokenTopicTests|FullyQualifiedName~CoreTests.HtmlPublisherMiscTests|FullyQualifiedName~CoreTests.PagedPreviewTests"`

Expected: PASS.

### Task 12 Step 5: Коммит

```powershell
git add src/DitaStudio.Core/Publishing/HtmlPublisher.cs tests/DitaStudio.Tests/MapPreviewBuilderChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(publishing): единый HTML издания в памяти для предпросмотра"
```

---

## Task 13: Панель предпросмотра: навигация, масштаб, живое обновление

**Files:**
- Modify: `src/DitaStudio.Desktop/Preview/PreviewPane.cs`
- Modify: `src/DitaStudio.Desktop/Views/DocumentView.cs`
- Create: `tests/DitaStudio.Desktop.Tests/PreviewPaneTests.cs`

**Interfaces:**
- Consumes: `HtmlPublisher.RenderMapPreviewInMemory`/`RenderMapPagedParts` из Task 12; JS-API `ditaSetZoom`, `ditaGoToPage`, `ditaCurrentPage`, `ditaPageCount`, `ditaScrollToAnchor` из Task 14.
- Produces: `PreviewPane.NotifyChanged()` теперь поддерживает все форматы, использует debounce и очередь; `DocumentView.RaiseDirty` вызывает `_preview.NotifyChanged()` и `_live?.NotifyChanged()`.
- Produces: элементы панели с `Name`: `PreviewFormatBox`, `PreviewPrevPage`, `PreviewNextPage`, `PreviewPageBox`, `PreviewZoomOut`, `PreviewZoomIn`, `PreviewZoomReset`, `PreviewZoomFit`, `PreviewHeadings`, `PreviewRefresh`, `PreviewExternal`, `PreviewStatus` (для тестов/автоматизации).

### Task 13 Step 1: Написать падающие headless-тесты

Создайте `tests/DitaStudio.Desktop.Tests/PreviewPaneTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Preview;
using DitaStudio.Presentation.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class PreviewPaneTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioPreviewTests", Guid.NewGuid().ToString("N"));

    public PreviewPaneTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "t.dita"),
            "<concept id=\"t\"><title>Тема</title><conbody><p>Первый</p><p>Второй</p></conbody></concept>");
        File.WriteAllText(Path.Combine(_root, "m.ditamap"),
            "<map><title>Книга</title><topicref href=\"t.dita\"/></map>");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private sealed class NoPdf : IPdfPrinter
    {
        public Task<string?> ExportAsync(string htmlPath, string pdfPath, PdfPageDecoration decoration) =>
            Task.FromResult<string?>("нет принтера");
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task Toolbar_HidesPageControlsForHtml_AndShowsForPages()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "m.ditamap"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Html;
        await pane.RefreshAsync();
        Assert.False(Named<Button>(pane, "PreviewPrevPage").IsVisible);
        Assert.False(Named<TextBox>(pane, "PreviewPageBox").IsVisible);
        Assert.True(Named<Button>(pane, "PreviewZoomFit").IsVisible);
        Assert.True(Named<ComboBox>(pane, "PreviewFormatBox").IsVisible);

        pane.Format = PreviewFormat.Pages;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named<Button>(pane, "PreviewPrevPage").IsVisible);
        Assert.True(Named<TextBox>(pane, "PreviewPageBox").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task NotifyChanged_InHtmlMode_UpdatesVisiblePreviewFile()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var doc = project.TryGetDocument(Path.Combine(_root, "t.dita"))!;
        var pane = new PreviewPane(project, doc, () => null, new NoPdf());
        var window = new Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Html;
        var first = await pane.RefreshAsync();
        Assert.NotNull(first);
        var before = File.ReadAllText(first!);
        Assert.Contains("Первый", before);

        doc.Root.Descendants().First(n => n.Name == "p").SetText("Изменённый");
        pane.NotifyChanged();
        await Task.Delay((int)PreviewPane.LiveDelay.TotalMilliseconds + 300);
        Dispatcher.UIThread.RunJobs();
        var after = File.ReadAllText(pane.CurrentFile!);
        Assert.Contains("Изменённый", after);
        window.Close();
    }
}
```

> В тесте используется поиск контролов по `Name` через логическое дерево (`using Avalonia.LogicalTree;`), поэтому в `PreviewPane` достаточно задать `Name` элементам панели; расширять публичный API не нужно.

### Task 13 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PreviewPaneTests"`

Expected: нет элементов навигации/нового `NotifyChanged` — RED.

### Task 13 Step 3: Расширить панель

В `PreviewPane`:

- Переименуйте/назовите существующие `_format`, `_external`, `_status` (добавьте `Name` для поиска), `_status.Name = "PreviewStatus"`.
- Добавьте `_headings` (`ComboBox` с `Name="PreviewHeadings"`), `_prevPage`, `_nextPage` (`Button`, Content "◀"/"▶", имена `PreviewPrevPage`/`PreviewNextPage`), `_pageBox` (`TextBox`, `PreviewPageBox`, Width=44), `_pageTotal` (`TextBlock`), `_zoomOut`, `_zoomIn`, `_zoomReset`, `_zoomFit` (`Button`, имена `PreviewZoomOut/…`).
- Разместите элементы в панели (можно `WrapPanel` для переноса). `UpdateToolbar()` вызывается при смене формата:
  - HTML/DOCX: page controls `IsVisible=false`; zoom visible; headings visible (если есть заголовки);
  - Pages: page controls visible; zoom visible; headings visible;
  - PDF: page controls и zoom скрыты (навигация/масштаб — встроенный просмотрщик), заголовки/обновление/внешнее открытие видны.
- Заголовки: для карты берите `HtmlPublisher.GetMapPreviewHeadings(path)`, для одиночного топика — `HtmlPublisher.GetTopicPreviewHeadings(_document)` из Task 12. `ComboBox.ItemsSource` — список `PreviewHeading` (отображение `Title`); при выборе вызывайте `RunScript("document.getElementById(" + PagedPreview.JsString(heading.Id) + ")?.scrollIntoView({block:'start'})")` для HTML/DOCX или `ditaScrollToAnchor(...)` для Pages. Если список пуст — скрывайте `PreviewHeadings`.
- Кнопки масштаба:
  - HTML/DOCX: `_browser?.RunScript("document.documentElement.style.zoom=" + factor.ToString(CultureInfo.InvariantCulture) + ";")` (или `document.body.style.zoom` для `main`; выберите `main`, чтобы не менять прокрутку: `document.querySelector('main').style.zoom=...`); «По ширине» вычисляет `1`/`fit` через JS. Проще универсально: для HTML/DOCX `window.ditaPreviewSetZoom(factor|'fit')`, который добавляется в HTML предпросмотра в `PreviewPane` перед `Show` (скрипт: для `fit` — `k=Math.min(1, window.innerWidth / main.scrollWidth)` и `main.style.zoom=k`; ручной — `main.style.zoom=k`). Для PDF кнопки скрыты.
  - Pages: `ditaSetZoom(factor or 'fit')`.
  - Текущий масштаб храните в `double _zoom = 1; bool _fitZoom = true;`; отображайте `100%` на кнопке сброса.
- Навигация: `_prevPage`/`_nextPage` вызывают `RunScript("ditaGoToPage(ditaCurrentPage()-1)")` / `+1`; после действия обновите `_pageBox` (через таймер/`EvaluateAsync` или локальное состояние). `_pageBox` Enter → `ditaGoToPage(n)`; `_pageTotal.Text` из `ditaPageCount()`; если браузера нет — controls остаются, но действия no-op.
- Периодический `DispatcherTimer` (например, 300 ms) при видимой панели и режиме Pages обновляет `_pageBox`/`_pageTotal`, пока браузер есть; останавливается в `DisposeBrowser`.

### Task 13 Step 4: Живое обновление для всех форматов

В `PreviewPane`:

- Замените `NotifyChanged` условие `if (_pagedFile is null || Format != PreviewFormat.Pages) return;` на общий механизм:

```csharp
private bool _notifyPending;
private bool _refreshing;
private bool _refreshAgain;
public void NotifyChanged()
{
    _notifyPending = true;
    if (!IsEffectivelyVisible)
    {
        return; // обновим при входе на вкладку через RefreshAsync
    }
    StartLiveTimer();
}
```

- `StartLiveTimer`: interval = Format == Pdf ? `TimeSpan.FromMilliseconds(600)` : LiveDelay; if timer null create; stop/start each call (debounce).
- `OnLiveTick`: stop; if `_refreshing` { `_refreshAgain = true; return; } `_ = RefreshLiveAsync();`
- `RefreshLiveAsync`: set `_refreshing=true`; try `await RefreshAsync();` finally `_refreshing=false`; if `_refreshAgain || _notifyPending` { clear flags; StartLiveTimer(); }.
- `RefreshAsync` should also work under the same guard for manual refresh; simplest: put `SemaphoreSlim _refreshGate` and have `RefreshLiveAsync` await gate, `RefreshAsync` itself also await gate? Avoid recursive. Rename existing body to `BuildAndShowAsync`; public `RefreshAsync` acquires gate and calls BuildAndShow, checks pending after. Keep existing `_requestId` guard for stale. Ensure `NotifyChanged` no longer checks `_pagedFile` for HTML.
- `DocumentView.RaiseDirty`:

```csharp
internal void RaiseDirty()
{
    DirtyChanged?.Invoke(this, EventArgs.Empty);
    ModelChanged?.Invoke(this, EventArgs.Empty);
    _live?.NotifyChanged();
    _preview.NotifyChanged();
}
```

- `RefreshAsync` for HTML/DOCX on map use `_project`:

```csharp
if (IsMap)
{
    var extra = format == PreviewFormat.DocxApprox ? Assets.WordPreviewCss : null;
    html = new HtmlPublisher(_project).RenderMapPreviewInMemory(_document.FilePath!, extraCss: extra);
}
else
{
    html = new HtmlPublisher(_project).RenderPreview(_document, extraCss: extra);
}
```

  (для `Pages` уже используется `RenderMapPagedParts`).
- Вставьте в `html` перед `</body>` скрипт сохранения/восстановления прокрутки (см. spec) для HTML/DOCX/Pdf? PDF печатается из HTML; сохранение позиции PDF — средствами просмотрщика, скрипт не мешает.

```csharp
private const string ScrollKeeper = """
<script>
(function(){
  var key = 'ditaPreviewScroll:' + location.pathname;
  window.addEventListener('beforeunload', function(){
    try { sessionStorage.setItem(key, JSON.stringify({r: window.scrollY / Math.max(1, document.documentElement.scrollHeight - window.innerHeight)})); } catch(e){}
  });
  try {
    var saved = JSON.parse(sessionStorage.getItem(key) || 'null');
    if (saved && typeof saved.r === 'number') {
      requestAnimationFrame(function(){ window.scrollTo(0, saved.r * Math.max(0, document.documentElement.scrollHeight - window.innerHeight)); });
    }
  } catch(e){}
})();
</script>
```

  Вставляйте перед `</body>` для HTML/DOCX/Pdf-временного HTML (не для Pages, у них своё сохранение в JS). Для PDF preview: после печати `Show(shown)` идёт на PDF-файл, скрипт не участвует; позицию сохраняет просмотрщик.
- `RefreshAsync` должен сбрасывать `_notifyPending=false` после успешной сборки; при ошибке оставлять старый `CurrentFile`.

### Task 13 Step 5: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PreviewPaneTests"`

Expected: PASS. Убедитесь, что не сломаны `CefPreviewTests` (запустятся только с env) и `LivePagedPreview_Format...`.

### Task 13 Step 6: Коммит

```powershell
git add src/DitaStudio.Desktop/Preview/PreviewPane.cs src/DitaStudio.Desktop/Views/DocumentView.cs tests/DitaStudio.Desktop.Tests/PreviewPaneTests.cs
git commit -m "feat(preview): навигация, масштаб и живое обновление всех форматов"
```

---

## Task 14: JS-API страниц: масштаб, переходы, сохранение позиции

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs`
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs`

**Interfaces:**
- Produces JS: `window.ditaSetZoom(value)` (`'fit'` или число), `window.ditaGoToPage(page)`, `window.ditaCurrentPage()`, `window.ditaPageCount()`, `window.ditaScrollToAnchor(id)`.
- Changes: `window.ditaSetContent(html)` пропускает пересчёт при идентичном HTML (сравнение с последним переданным) и сохраняет верхнюю видимую страницу/смещение при переразметке.
- Changes: `fit()` учитывает ручной масштаб; `resize` пересчитывает только если режим `'fit'`.

### Task 14 Step 1: Написать падающий тест ядра

В `tests/DitaStudio.Tests/PagedPreviewChecks.cs` в `PagedPreviewTests()` добавьте проверки:

```csharp
var api = PagedPreview.Build(PageGeometry.A4, "", "T", "", "", "<p>Текст</p>");
Check(api.Contains("window.ditaSetZoom", StringComparison.Ordinal), "есть JS-API масштаба");
Check(api.Contains("window.ditaGoToPage", StringComparison.Ordinal), "есть JS-API перехода к странице");
Check(api.Contains("window.ditaCurrentPage", StringComparison.Ordinal), "есть JS-API текущей страницы");
Check(api.Contains("window.ditaPageCount", StringComparison.Ordinal), "есть JS-API числа страниц");
Check(api.Contains("window.ditaScrollToAnchor", StringComparison.Ordinal), "есть JS-API перехода к якорю");
Check(api.Contains("lastContent", StringComparison.Ordinal), "ditaSetContent пропускает неизменившееся тело");
```

### Task 14 Step 2: Убедиться, что тест падает

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"`

Expected: строки JS-API отсутствуют — RED.

### Task 14 Step 3: Реализовать JS-API

В `PagedPreview.Script` добавьте состояние/функции (внутри существующего IIFE):

```javascript
var zoomMode = 'fit', manualZoom = 1, lastContent = null;
function topPageInfo() {
  var top = window.pageYOffset + 1, best = 0, offset = 0;
  for (var i = 0; i < sheets.length; i++) {
    var s = sheets[i], y = s.offsetTop, h = s.offsetHeight;
    if (top >= y && top < y + h) { best = i; offset = (top - y) / Math.max(1, h); break; }
    if (y <= top) { best = i; offset = 0; }
  }
  return { page: best + 1, offset: offset };
}
function applyZoom() {
  if (zoomMode === 'fit') {
    pagesEl.style.zoom = 1;
    var w = sheets.length ? sheets[0].offsetWidth : 0;
    var k = w > 0 ? Math.min(1, (document.documentElement.clientWidth - 24) / w) : 1;
    pagesEl.style.zoom = k > 0.1 ? k : 0.1;
  } else {
    pagesEl.style.zoom = Math.max(0.25, Math.min(3, manualZoom));
  }
}
window.ditaSetZoom = function (value) {
  if (value === 'fit') { zoomMode = 'fit'; } else { zoomMode = 'manual'; manualZoom = Number(value) || 1; }
  applyZoom();
};
window.ditaGoToPage = function (page) {
  var n = Math.max(1, Math.min(sheets.length, Number(page) || 1));
  if (sheets.length) { window.scrollTo(0, sheets[n - 1].offsetTop); }
  return n;
};
window.ditaCurrentPage = function () { return topPageInfo().page; };
window.ditaPageCount = function () { return sheets.length; };
window.ditaScrollToAnchor = function (id) {
  var el = document.getElementById(id);
  if (!el) { return false; }
  el.scrollIntoView({ block: 'start' });
  return true;
};
```

В `fit()` замените тело на `applyZoom();` (или оставьте старую логику только для `zoomMode==='fit'`); в `paginate()`:

- до очистки `var pos = topPageInfo();` вместо `var y = window.pageYOffset;`
- после `fit()` восстановите позицию по `pos.page`/`pos.offset`:

```javascript
var target = sheets.length ? sheets[Math.min(pos.page - 1, sheets.length - 1)] : null;
if (target) { window.scrollTo(0, target.offsetTop + pos.offset * target.offsetHeight); }
```

- `window.ditaSetContent = function (html) { if (html === lastContent) { return; } lastContent = html; srcMain.innerHTML = html; footnotes = null; paginate(); };`
- `paginate()` в конце не сбрасывайте `zoomMode`/`manualZoom`; вызывайте `applyZoom()`.
- Начальный вызов: `lastContent = INITIAL; window.ditaSetContent(INITIAL);` или установить `lastContent=null` чтобы первый вызов раскладки прошёл; после первого вызова lastContent = INITIAL.

### Task 14 Step 4: Убедиться, что тесты зелёные

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"`

Expected: PASS; существующие проверки JS (tricky escaping, anchors, page options) остаются зелёными.

### Task 14 Step 5: Коммит

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs tests/DitaStudio.Tests/PagedPreviewChecks.cs
git commit -m "feat(preview): масштаб, переходы по страницам и сохранение позиции в живых страницах"
```

---

## Task 15: Инкрементальная раскладка и переиспользование листов

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs`
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs`

**Interfaces:**
- Changes: `paginate()` переиспользует DOM-листы из пула; при изменении только в одном верхнеуровневом блоке сохраняет неизменный префикс страниц и переразбивает только с страницы первого изменившегося блока; при любом сомнении — полный пересчёт.
- Consumes: `lastContent` и `ditaSetContent` из Task 14; `ditaCurrentPage`/`ditaPageCount`.

### Task 15 Step 1: Написать падающий тест (структурный JS + эталон в CEF)

В `PagedPreviewTests()` добавьте проверку наличия checkpoint-меток:

```csharp
Check(api.Contains("sourceBlocks", StringComparison.Ordinal), "раскладка хранит верхнеуровневые блоки для инкрементального префикса");
Check(api.Contains("sheetPool", StringComparison.Ordinal), "листы переиспользуются из пула");
```

В `CefPreviewTests.cs` добавьте тест (запускается только при `DITASTUDIO_CEF_TESTS=1`; использует те же `PreviewPane`, `Window`, `CefPdfPrinter` и `EvaluateAsync`, что соседние тесты файла):

```csharp
[AvaloniaFact]
public async Task LivePagedPreview_IncrementalChange_MatchesFullRelayout()
{
    if (!Enabled)
    {
        return;
    }

    var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    var file = Path.Combine(root, "one.dita");
    await File.WriteAllTextAsync(file,
        "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
    var project = new DitaProject(root);
    project.Scan();
    var document = DitaDocument.Load(file);
    var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
    var window = new Window { Width = 1000, Height = 800, Content = pane };
    window.Show();
    pane.Format = PreviewFormat.Pages;
    await pane.RefreshAsync();

    async Task<bool> WaitForAsync(string expression, Func<string?, bool> done)
    {
        for (var i = 0; i < 100; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            if (done(await pane.EvaluateAsync(expression)))
            {
                return true;
            }
        }
        return false;
    }

    var first = PagedPreview_Html(80);
    Assert.True(pane.UpdateLiveWith(first));
    Assert.True(await WaitForAsync("document.documentElement.getAttribute('data-pages')",
        value => int.TryParse(value, out var pages) && pages > 2),
        "исходный документ должен занимать несколько страниц");

    var changed = first.Replace("Абзац 40.", "ИЗМЕНЕННЫЙ_АБЗАЦ_40.");
    Assert.True(pane.UpdateLiveWith(changed));
    Assert.True(await WaitForAsync("document.getElementById('pages').innerText",
        value => value?.Contains("ИЗМЕНЕННЫЙ_АБЗАЦ_40.", StringComparison.Ordinal) == true),
        "инкрементальное обновление должно дойти до листов");
    var incrementalPages = await pane.EvaluateAsync("document.documentElement.getAttribute('data-pages')");
    var incrementalText = await pane.EvaluateAsync("document.getElementById('pages').innerText");

    // Заведомо другое промежуточное тело отключает инкрементальный путь — далее полная раскладка.
    Assert.True(pane.UpdateLiveWith("<p>ПОЛНЫЙ_СБРОС</p>"));
    Assert.True(await WaitForAsync("document.getElementById('pages').innerText",
        value => value?.Contains("ПОЛНЫЙ_СБРОС", StringComparison.Ordinal) == true),
        "промежуточный сброс должен переразложить документ");
    Assert.True(pane.UpdateLiveWith(changed));
    Assert.True(await WaitForAsync("document.getElementById('pages').innerText",
        value => value?.Contains("ИЗМЕНЕННЫЙ_АБЗАЦ_40.", StringComparison.Ordinal) == true),
        "полная раскладка должна вернуть изменённый текст");

    var fullPages = await pane.EvaluateAsync("document.documentElement.getAttribute('data-pages')");
    var fullText = await pane.EvaluateAsync("document.getElementById('pages').innerText");
    Assert.Equal(fullPages, incrementalPages);
    Assert.Equal(fullText, incrementalText);
    Assert.Equal("0", await pane.EvaluateAsync(
        "Array.from(document.querySelectorAll('.sheet .content')).filter(c => c.scrollHeight > c.clientHeight + 1).length"));
    pane.DisposeBrowser();
    window.Close();
}
```

### Task 15 Step 2: Убедиться, что тесты падают

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"` — метки отсутствуют; CEF-тест без Chromium пропускается.

### Task 15 Step 3: Реализовать пул листов и checkpoint

В `PagedPreview.Script`:

1. **Пул листов.** Вместо `pagesEl.innerHTML = ''` в `paginate()`:
   - сохраните `sheetPool` — массив существующих `.sheet` (при первом вызове пуст);
   - в `newSheetElement()` берите следующий лист из `sheetPool` (`poolIndex++`), очищайте его `content`/`head`/`foot`/классы, а если пул кончился — создавайте как раньше; после раскладки удаляйте из `pages` лишние листы (неиспользованные или сверх нового `sheets.length`). Сбрасывайте `poolIndex` перед каждой раскладкой.
2. **Checkpoint.** Храните `var lastTopBlocks = [];` — для каждого верхнеуровневого ребёнка `srcMain` объект `{ html: child.outerHTML, page: blockPages[i] }` (страница 1-based, на которой начинается блок). Во время раскладки в `placeWithHeadings(srcMain, startIndex)` перед первым `place(child)` для очередного верхнеуровневого ребёнка с индексом `i` записывайте `blockPages[i] = sheets.length` (если ещё не записано); `startIndex` по умолчанию `0`.
   - В `ditaSetContent(html)`: установите `srcMain.innerHTML = html`, получите `newBlocks = Array.from(srcMain.children)`. Если `lastTopBlocks.length !== newBlocks.length` — полный `paginate()`.
   - Сравните `newBlocks[i].outerHTML` с `lastTopBlocks[i].html`; найдите `k` и число отличий. Если отличий не ровно одно — полный `paginate()`.
   - `page = lastTopBlocks[k].page`; `fromBlock = первый i, у которого lastTopBlocks[i].page === page`; `keepPages = page - 1`. Сохраните `sheets` первые `keepPages` штук в DOM, удалите остальные листы, обнулите `stack`, `placed` и `blockPages` для индексов `>= fromBlock`. Не вызывайте полный `extractFootnotes`/`pagesEl.innerHTML=''`.
   - Вызовите `startSheet()` (открывает следующий новый лист после сохранённых) и `placeWithHeadings(srcMain, fromBlock)`; в конце `fill()`, `fillTocPages()`, восстановите `topPageInfo` из Task 14, `applyZoom()`.
   - `lastTopBlocks` обновите из новых детей и `blockPages`; для `ditaSetContent` сбрасывайте `lastTopBlocks=[]` при полном пути. `window.ditaPaginate()` (ручной полный пересчёт) всегда вызывает полный путь.
   - Если в новом HTML есть `.footnotes`, а `keepPages > 0` и раскладка инкрементальная — безопаснее пойти полным путём (сноски на сохранённых листах могли измениться).
   - **Проверка:** после инкрементальной раскладки тест CEF сравнивает число страниц и `innerText` листов с полной раскладкой; при расхождении во время разработки сначала исправьте checkpoint-условие, а не ослабляйте тест.
3. Убедитесь, что сохранение позиции из Task 14 (`topPageInfo` до/после) работает и при инкрементальной раскладке.

### Task 15 Step 4: Убедиться, что тесты зелёные, и проверить CEF (если доступен)

Run:

```powershell
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~CefPreviewTests"
# при Chromium:
$env:DITASTUDIO_CEF_TESTS = "1"; dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~CefPreviewTests"
```

Expected: core PASS; CEF без Chromium не падает; с Chromium — страницы/якоря/масштаб/позиция совпадают с полной раскладкой.

### Task 15 Step 5: Коммит

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs tests/DitaStudio.Tests/PagedPreviewChecks.cs tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs
git commit -m "perf(preview): инкрементальная раскладка и пул листов"
```

---

## Task 16: Документация, руководства и финальная проверка

**Files:**
- Modify: `USAGE.md`
- Modify: `README.md`
- Modify: `docs/KEYS_GUIDE.md`
- Modify: `docs/CSS_REFERENCE.md`
- Modify: `samples/DitaStudioGuide` (топики, где описаны ключи, «Автор», предпросмотр/экспорт)
- Modify: `samples/DitaStudioBeginnerGuide` (уроки про ключи, форматирование, предпросмотр)
- Modify (если нужно): `samples/DitaStudioPluginGuide` — только если изменился публичный API примеров/плагинов
- Regenerate: `docs/guides/*`, `images/screens/*.png` через `GuideScreenshots`/`GuideBuild` (см. `CLAUDE.md`)

**Interfaces:** документация синхронизируется с реализованным поведением; никаких новых API.

### Task 16 Step 1: Обновить пользовательские тексты

Явно описать:

- `KEYS_GUIDE.md`:
  - типы ключей, в т.ч. «Термин глоссария»: отдельная статья `glossentry` (`glossterm` + `glossdef`), ключ указывает на файл статьи, `keyref` подставляет термин;
  - необязательное «Описание» ключа, которое хранится в `topicmeta/shortdesc` и показывается серым под именем ключа;
  - двойной щелчок по строке ключа вставляет `keyword`/`xref`/`image` в текущий текст;
  - исправленное переключение типа в диалоге и редактирование нетекстовых ключей.
- `USAGE.md`:
  - раздел «Автор»: Backspace удаляет опустевший допустимый блок; вставка текста из Word — в позицию курсора, списки становятся обычными абзацами; таблицы/изображения/ссылки сохраняются; ненумерованная картинка вставляется в строку, после/перед блоком, в допустимое место;
  - выравнивание по ширине по умолчанию в «Авторе»/предпросмотре/HTML/PDF/DOCX, исключения и явные переопределения;
  - пустые строки не выводятся при конвертации/предпросмотре, исходные файлы не меняются;
  - предпросмотр всего документа: форматы, «Содержание», страницы, масштаб, живое обновление, сохранение позиции; PDF-навигация/масштаб — встроенный просмотрщик; DOCX-режим приближённый;
  - переименование по заголовку: когда спрашивается, что происходит при отказе/ошибке.
- `README.md`: обзорная строка о новых возможностях/ограничениях предпросмотра.
- `docs/CSS_REFERENCE.md`: новое правило по умолчанию `text-align: justify` для основного текста, селекторы-исключения, как переопределить (CSS проекта/класс `align-left`/`@align`).
- `samples/DitaStudioGuide`/`BeginnerGuide`: обновить соответствующие разделы простыми словами, согласованно с `USAGE.md`.

### Task 16 Step 2: Пересобрать руководства и снимки

Используйте команды из `CLAUDE.md` (переменные окружения `DITASTUDIO_GUIDE_SHOTS=1`, `DITASTUDIO_GUIDE_BUILD=1` — см. `tests/DitaStudio.Desktop.Tests/GuideScreenshots.cs` и `GuideBuild.cs`). Проверьте, что PDF/DOCX в `docs/guides` обновились, а `samples/DitaStudioGuide`, `samples/DitaStudioBeginnerGuide`, `samples/DitaStudioPluginGuide` проходят `SampleProjectsTests`.

### Task 16 Step 3: Полная проверка

```powershell
dotnet build DitaStudio.sln -c Debug
dotnet test tests\DitaStudio.Tests
dotnet test tests\DitaStudio.Desktop.Tests
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~CefPreviewTests"
```

Ожидается: сборка без ошибок; все тесты ядра зелёные; все headless-тесты зелёные; CEF-тесты (если Chromium доступен) зелёные. Если CEF недоступен в окружении, зафиксируйте это в отчёте и не считайте CEF-часть проверенной.

### Task 16 Step 4: Ручная проверка на `samples\GuideSample`

- Все типы ключей: создание, изменение, повторное переключение «Ссылка на топик» → «Текст» → «Ссылка на топик»; описание видно серым под именем; двойной щелчок вставляет ключ в текст.
- «Термин глоссария»: подсказка в диалоге и руководстве.
- Заголовок: изменение, уход фокуса/смена вкладки/сохранение — диалог; согласие переименовывает файл и ссылки; отказ не повторяет вопрос; быстрое повторное изменение не даёт «файл не найден».
- Backspace в последнем символе абзаца; отмена; Delete/замена не удаляют блок.
- Вставка из Word (скопировать из Word/WPS): абзацы/списки/ссылки/картинки/таблица; курсор в середине абзаца; таблица в позиции курсора.
- Картинка без нумерации: в строку, после абзаца, перед блоком, в пустое место раздела.
- Выравнивание по ширине в «Авторе», предпросмотре HTML/PDF/DOCX-приближение/страницы; явное выравнивание переопределяет.
- Пустые строки: добавить пустые `<p/>`/пробелы — нет в HTML/PDF/DOCX/предпросмотре; пустой код и структура таблицы сохраняются.
- Предпросмотр карты: навигация/масштаб/страницы, живое обновление при правке, сохранение позиции; PDF открывается/обновляется; внешнее открытие и ошибки.

### Task 16 Step 5: Финальный коммит

```powershell
git add USAGE.md README.md docs/KEYS_GUIDE.md docs/CSS_REFERENCE.md samples/DitaStudioGuide samples/DitaStudioBeginnerGuide samples/DitaStudioPluginGuide docs/guides images/screens
# добавьте только реально изменённые файлы из перечисленных путей; проверьте git status
git commit -m "docs: ключи, автор, выравнивание и предпросмотр всего документа"
```

---

## Порядок выполнения и зависимости

1. Task 1 → Task 2 → Task 3 (ключи и описание).
2. Task 4 → Task 5 → Task 6 (единые правила представления; Task 6 зависит от Task 4).
3. Task 7 и Task 8 независимы от 4–6, но выполняйте после Task 1–3, чтобы не смешивать коммиты.
4. Task 9 → Task 10 → Task 11 (Word/картинки; Task 11 зависит от 9 и 10).
5. Task 12 → Task 14 → Task 13 → Task 15 (предпросмотр; Task 13 использует JS-API Task 14, поэтому при желании поменяйте 14 и 13 местами; Task 15 после 14/13).
6. Task 16 — после всех.

Перед началом каждой задачи прочитайте соответствующий раздел спецификации и текущий код; если реальные сигнатуры отличаются от плана, адаптируйте шаги, сохраняя интерфейсы и поведение из спецификации. При обнаружении архитектурной проблемы (например, `TextFormatter` не подменяется или checkpoint-раскладка нестабильна) вернитесь к обсуждению с пользователем, не обходите спецификацию молча.
