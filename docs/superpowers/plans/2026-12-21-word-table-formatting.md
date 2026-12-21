# Форматирование из Word в DITA и «Авторе» — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сохранить эффективное оформление текста и таблиц из HTML Word в штатных средствах DITA, показать его в «Авторе» и экспорте и не затронуть существующий текст при вставке стилизованного фрагмента в строку.

**Architecture:** Чистое ядро вычисляет наследуемое оформление простых HTML-селекторов, затем `HtmlToDita` сразу выпускает фразовые обёртки и атрибуты CALS по вычисленному, а не по исходному тегу. Новый канонический цвет текста расширяет уже существующие точки `TextFormatting`/`CustomClassCss`; поэтому HTML, DOCX, панель и «Автор» используют один класс. Перенос оформления ведущего абзаца — отдельное чистое решение, вызываемое из итогового `PasteHtmlAtCaret` после проверки контент-модели и до первой записи в документ.

**Tech Stack:** .NET 8, C# 12, xUnit и мягкие проверки `CoreChecks`, Avalonia 11.3 + Avalonia.Headless.XUnit, Open XML SDK для проверки DOCX, существующий `HtmlRenderer`/`DocxPublisher`.

**Spec:** `docs/superpowers/specs/2026-12-21-authoring-pages-footnotes-keys-design.md`, разделы «Цели и границы», «Архитектура», «3. Форматирование из Word», «Проверка → Ядро / „Автор“ / Общие ворота», «Риски и меры».

## Global Constraints

- Работа идёт после плана `author-insertion` на ветке `master`. Не переименовывать и не дублировать его общий слой вставки; публичная сигнатура `AuthorView.PasteHtml(string html)` остаётся прежней. Задача 6 встраивается в **итоговый** `PasteHtmlAtCaret` этого плана; если его содержимое уже изменено, используется эквивалентная точка после проверок и до мутации.
- Не менять существующие валидные DITA-файлы без действия пользователя и не добавлять зависимостей NuGet.
- В DITA попадают только `b`, `i`, `u`, `line-through`, `sup`, `sub`, `ph/@outputclass` с `size-*`/`color-*`, `p/@outputclass` с `align-*`, `entry/@align` и `entry/@valign`; произвольный CSS в DITA не записывается.
- Новый цвет — строго `color-rrggbb`: шесть hex-цифр в нижнем регистре. Шесть именованных `color-*` и их имена не меняются; совпавший с именованным RGB получает именованный класс.
- Разбираются только простые селекторы (тег, `.класс`, `тег.класс`, их список через запятую). Внешний CSS и URL не загружаются; неизвестное свойство или опасное значение игнорируется, текст сохраняется.
- Размеры нормализуются существующим `TextFormatting.SizeToken` в пунктах с границами 4–200 пт; целые допустимые размеры остаются `size-12`, дробные — `size-13_5`.
- Вне объёма: RTF, фон и границы ячеек, ширины таблицы и отступы таблицы, шрифты (`font-family`/`face`), повтор первой строки без `<thead>`/`<th>`.
- Ядро не знает об Avalonia. Проверки интерфейса — только headless-xUnit; новые проверки ядра пишутся через `Check(условие, сообщение)` в `partial class CoreChecks`, а не через ранний `Assert`.
- После каждой задачи — свой минимальный красный→зелёный прогон и отдельный коммит только с перечисленными файлами. Полные ворота — `dotnet build DitaStudio.sln -c Debug`, затем `dotnet test tests\DitaStudio.Tests` и `dotnet test tests\DitaStudio.Desktop.Tests`.

## Карта файлов

| Файл | Ответственность |
|---|---|
| `src/DitaStudio.Core/Publishing/TextFormatting.cs` | канонический цвет текста, разбор и CSS своего цвета |
| `src/DitaStudio.Presentation/Authoring/CaretFormatting.cs` | цвет под курсором и на панели, включая `color-rrggbb` |
| `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs`, `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs` | выбор и отмена своего цвета текста |
| `src/DitaStudio.Core/Editing/WordStyleRules.cs` | чистый каскад и наследование оформления Word |
| `src/DitaStudio.Core/Editing/HtmlToDita.cs` | вычисленные фразовые обёртки, абзацы, ячейки и CALS-шапка |
| `src/DitaStudio.Core/Editing/LeadingFormatTransfer.cs` | чистое правило переноса оформления ведущего абзаца |
| `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs` | единственный хук переноса в существующей вставке в строку |
| `tests/DitaStudio.Tests/WordFormattingChecks.cs` | проверки цвета, каскада, конвертера, таблиц и переноса |
| `tests/DitaStudio.Desktop.Tests/WordFormattingDisplayTests.cs`, `WordFormattingPasteTests.cs` | отображение ячейки и вставка без переформатирования окружения |
| `README.md`, `USAGE.md`, `docs/CSS_REFERENCE.md`, два пользовательских руководства | описание области без обещаний вне объёма |

---

### Task 1: Канонические цвета текста `color-rrggbb`

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/TextFormatting.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/CaretFormatting.cs`
- Test: `tests/DitaStudio.Tests/WordColorChecks.cs` (Create)
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (Modify)
- Test: `tests/DitaStudio.Desktop.Tests/WordColorDisplayTests.cs` (Create)

**Interfaces:**
- Consumes: существующие `TextFormatting.ColorPrefix`, `Colors`, `CustomClassCss`, `SetToken`, `ColorOf`; `HtmlRenderer.BuildClassAttr` и `DocxStyleSheet.RegisterSizeClass` уже вызывают `CustomClassCss`.
- Produces: `TextFormatting.ColorToken(string? hex) -> string?`; `TextFormatting.ParseColorToken(string token) -> string?`; `TextFormatting.IsCustomColor(string token) -> bool`; `TextFormatting.CustomColorCss(string token) -> string?`. Возвращаемый разобранный и разбираемый цвет — `#RRGGBB` в верхнем регистре, как у `Mark*.`

- [ ] **Step 1: Написать падающие проверки цвета.** Создать `tests/DitaStudio.Tests/WordColorChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void WordColorTests()
    {
        Section("Цвет текста Word: канонический color-rrggbb");
        Check(TextFormatting.ColorToken("#12aB34") == "color-12ab34" &&
              TextFormatting.ColorToken("#C00000") == "color-red" &&
              TextFormatting.ColorToken("#12") is null && TextFormatting.ColorToken("red") is null,
            "свой цвет — color-rrggbb; именованный RGB получает именованный класс; мусор — null");
        Check(TextFormatting.ParseColorToken("color-12ab34") == "#12AB34" &&
              TextFormatting.ParseColorToken("color-red") == "#C00000" &&
              TextFormatting.ParseColorToken("color-12AB34") is null &&
              TextFormatting.ParseColorToken("color-abc") is null &&
              TextFormatting.ParseColorToken("mark-12ab34") is null,
            "разбирается именованный и канонический нижний hex; верхний и неполный — не класс");
        Check(TextFormatting.IsCustomColor("color-12ab34") && !TextFormatting.IsCustomColor("color-red") &&
              TextFormatting.CustomColorCss("color-12ab34") == "color: #12AB34" &&
              TextFormatting.CustomClassCss("color-12ab34") == "color: #12AB34" &&
              TextFormatting.CustomClassCss("color-red") is null,
            "методы публикации узнают только новый цвет; именованному хватает встроенного CSS");

        var node = DitaNode.Element("ph");
        node.SetAttribute("outputclass", "color-red size-14");
        Check(TextFormatting.ColorOf(node) == "#C00000" &&
              TextFormatting.SetToken(node, TextFormatting.ColorPrefix, TextFormatting.ColorToken("#12ab34")!) &&
              TextFormatting.ColorOf(node) == "#12AB34" && TextFormatting.SizeOf(node) == 14,
            "новый класс заменяет именованный и не трогает размер");
        Check(TextFormatting.SetToken(node, TextFormatting.ColorPrefix, TextFormatting.ColorToken("#C00000")!) &&
              node.GetAttribute("outputclass") == "size-14 color-red",
            "именованный класс так же заменяет hex-класс");

        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = """
                <topic id="t"><title>Т</title><body>
                <p>Цвет: <ph outputclass="color-12ab34">свой</ph>, <ph outputclass="color-red">имя</ph>.</p>
                </body></topic>
                """,
            ["m.ditamap"] = "<map><title>М</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            var map = Path.Combine(root, "m.ditamap");
            var html = File.ReadAllText(new HtmlPublisher(project).Publish(
                map, new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true }).EntryFile);
            Check(html.Contains("color-12ab34") && html.Contains("style=\"color: #12AB34\""),
                "HTML: свой цвет остаётся классом и получает значение в style");

            var docx = Path.Combine(root, "d.docx");
            new DocxPublisher(project).Publish(map, new PublishOptions { Language = "ru" }, docx);
            CheckValidDocx(docx, "цвет текста color-rrggbb");
            using var document = WordprocessingDocument.Open(docx, false);
            var styles = document.MainDocumentPart!.StyleDefinitionsPart!.Styles!.Elements<Style>().ToList();
            var run = document.MainDocumentPart.Document.Body!.Descendants<W.Run>().First(r => r.InnerText == "свой");
            var style = styles.FirstOrDefault(s => s.StyleId?.Value == run.RunProperties?.RunStyle?.Val?.Value);
            Check(style?.StyleRunProperties?.Color?.Val?.Value == "12AB34",
                "DOCX: производный стиль знаков несёт цвет 12AB34");
        });
    }
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` рядом с `HtmlPasteTests` добавить:

```csharp
[Fact] public void WordColorTests() => Run(CoreChecks.WordColorTests);
```

Создать `tests/DitaStudio.Desktop.Tests/WordColorDisplayTests.cs` — курсор и панель читают тот же цвет:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class WordColorDisplayTests
{
    [AvaloniaFact]
    public void CustomColor_IsReadByCaretFormattingAndWholeBlockDisplay()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<p>До <ph outputclass=\"color-12ab34\">цвет</ph></p>" +
            "<p outputclass=\"color-12ab34\">Весь блок</p></conbody></concept>");
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 800, Height = 400, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var paragraphs = document.Root.Descendants().Where(n => n.Name == "p").ToList();
        var editor = author.EditorFor(paragraphs[0])!;
        editor.FocusEditor(paragraphs[0].InnerText.IndexOf("цвет") + 1);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("#12AB34", author.CurrentFormatting()!.ColorHex);
        Assert.Equal(
            Avalonia.Media.Color.Parse("#12AB34"),
            ((Avalonia.Media.SolidColorBrush)author.EditorFor(paragraphs[1])!.Foreground!).Color);
        window.Close();
    }
}
```

- [ ] **Step 2: Убедиться, что новые проверки красные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordColorTests"`
Expected: ошибка компиляции: у `TextFormatting` нет `ColorToken`, `ParseColorToken`, `IsCustomColor`, `CustomColorCss`.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordColorDisplayTests"`
Expected: после исправления компиляции ядра тест падает: `CaretFormatting` вернул `null`, у второго абзаца нет ожидаемого цвета.

- [ ] **Step 3: Реализовать цвет в `TextFormatting`.** После `MarkToken`/`ParseMarkToken` добавить:

```csharp
/// <summary>Класс своего цвета текста: color-rrggbb; совпавший с именованным — именованный класс.</summary>
public static string? ColorToken(string? hex)
{
    var digits = hex?.Trim().TrimStart('#');
    if (digits is not { Length: 6 } || !digits.All(Uri.IsHexDigit))
    {
        return null;
    }

    var upper = "#" + digits.ToUpperInvariant();
    return Colors.FirstOrDefault(c => c.Hex == upper).Token ?? ColorPrefix + digits.ToLowerInvariant();
}

/// <summary>Цвет класса color-… (#RRGGBB): именованного или канонического color-rrggbb; null — не цвет.</summary>
public static string? ParseColorToken(string token)
{
    if (!token.StartsWith(ColorPrefix, StringComparison.Ordinal))
    {
        return null;
    }

    if (Colors.FirstOrDefault(c => c.Token == token) is { Token: not null } named)
    {
        return named.Hex;
    }

    var digits = token[ColorPrefix.Length..];
    return digits.Length == 6 && digits.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')
        ? "#" + digits.ToUpperInvariant()
        : null;
}

/// <summary>Класс своего цвета текста, для которого нет правила встроенного CSS.</summary>
public static bool IsCustomColor(string token) =>
    ParseColorToken(token) is not null && !Colors.Any(c => c.Token == token);

/// <summary>Правило CSS своего цвета текста для HTML/PDF и DOCX; null — именованный цвет.</summary>
public static string? CustomColorCss(string token) =>
    IsCustomColor(token) ? $"color: {ParseColorToken(token)}" : null;
```

Заменить `ColorOf` и подключить цвет к общему пути своих классов:

```csharp
public static string? ColorOf(DitaNode node) =>
    Token(node, ColorPrefix) is { } token ? ParseColorToken(token) : null;

public static string? CustomClassCss(string token) =>
    CustomSizeCss(token) ?? CustomColorCss(token) ?? CustomMarkCss(token) ?? ParagraphFormatting.ClassCss(token);
```

В `CaretFormatting.Of` заменить вычисление `color` одной строкой:

```csharp
var color = First(TextFormatting.ColorPrefix) is { } colorToken
    ? TextFormatting.ParseColorToken(colorToken)
    : null;
```

- [ ] **Step 4: Убедиться, что ядро и отображение зелёные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordColorTests"`
Expected: PASS; HTML содержит `color-12ab34` и `style="color: #12AB34"`, DOCX проходит `CheckValidDocx` и имеет цвет `12AB34`.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordColorDisplayTests"`
Expected: PASS: панель читает `#12AB34`, редактор целого блока окрашен в тот же цвет.

- [ ] **Step 5: Закоммитить задачу.**

```powershell
git add src/DitaStudio.Core/Publishing/TextFormatting.cs src/DitaStudio.Presentation/Authoring/CaretFormatting.cs tests/DitaStudio.Tests/WordColorChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordColorDisplayTests.cs
git commit -m "feat: add canonical text color classes"
```

---

### Task 2: Свой цвет текста в панели и смена именованного класса

**Files:**
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs`
- Modify: `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs` (только новый метод в существующем классе)

**Interfaces:**
- Consumes: `TextFormatting.ColorToken`, `ParseColorToken`, `Icon`; `IUiDialogs.PickColorAsync(string title, string? initialHex) -> Task<string?>`; существующий `ApplyTextFormat(prefix, token, done)`.
- Produces: `InsertViewModel.CustomColor = "custom"`; `[RelayCommand] private async Task SetTextColor(string? token)`. Параметры `null`, именованный `color-red` и `color-rrggbb` работают как раньше; `custom` открывает существующий выбор цвета.

- [ ] **Step 1: Добавить headless-проверку выбора и отмены.** В конец класса `MainWindowTests` рядом с `ColorPalette_ColorsSelectionAndWholeBlock` поместить:

```csharp
[AvaloniaFact]
public async Task ColorPalette_MoreColorsPicksHexAndCancels()
{
    var (window, vm) = await OpenAsync();
    var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
    Dispatcher.UIThread.RunJobs();
    var p = pane.Document.Root.DescendantsAndSelf().First(n => n.Name == "p" && n.InnerText.StartsWith("Проект"));
    var editor = pane.AuthorEditor.EditorFor(p)!;
    editor.FocusEditor(0);
    editor.Select(0, "Проект".Length);

    var colorButton = window.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "ColorButton");
    var palette = (WrapPanel)colorButton.Flyout!.Content!;
    Assert.Contains(palette.Children.OfType<Button>(),
        b => b.Content as string == "Другой цвет…" &&
             ReferenceEquals(b.Command, vm.Insert.SetTextColorCommand) &&
             b.CommandParameter as string == Presentation.ViewModels.InsertViewModel.CustomColor);

    var running = vm.Insert.SetTextColorCommand.ExecuteAsync(Presentation.ViewModels.InsertViewModel.CustomColor);
    Dispatcher.UIThread.RunJobs();
    var dialog = Assert.Single(window.OwnedWindows);
    var hex = dialog.GetLogicalDescendants().OfType<TextBox>()
        .First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Код цвета");
    hex.Text = "#12ab34";
    dialog.GetLogicalDescendants().OfType<Button>().First(b => b.Content as string == "ОК")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    await running;
    pane.AuthorEditor.FlushPendingEdits();
    Assert.Contains(p.DescendantsAndSelf(),
        n => n.GetAttribute("outputclass") == "color-12ab34");

    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(p);
    editor = pane.AuthorEditor.EditorFor(p)!;
    editor.FocusEditor(0);
    editor.Select(0, editor.Text.Length);
    var cancelling = vm.Insert.SetTextColorCommand.ExecuteAsync(Presentation.ViewModels.InsertViewModel.CustomColor);
    Dispatcher.UIThread.RunJobs();
    Assert.Single(window.OwnedWindows).GetLogicalDescendants().OfType<Button>()
        .First(b => b.Content as string == "Отмена")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    await cancelling;
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(p));
    window.Close();
}
```

- [ ] **Step 2: Убедиться, что проверка красная.**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~ColorPalette_MoreColorsPicksHexAndCancels"`
Expected: ошибка компиляции: `InsertViewModel.CustomColor` отсутствует.

- [ ] **Step 3: Реализовать команду и оба входа палитры.** В `InsertViewModel.Text.cs` заменить `SetTextColor` на:

```csharp
/// <summary>Параметр команды цвета текста «Другой цвет…».</summary>
public const string CustomColor = "custom";

/// <summary>Цвет выделения/набора: именованный color-*, свой color-rrggbb, null — снять.</summary>
[RelayCommand]
private async Task SetTextColor(string? token)
{
    if (token == CustomColor)
    {
        var current = _docs.Current?.Author.CurrentNode is { } node
            ? TextFormatting.ColorOf(node)
            : null;
        var picked = await _ui.Dialogs.PickColorAsync(Loc.T("Win_TextColor"), current);
        if (picked is null || TextFormatting.ColorToken(picked) is not { } custom)
        {
            return;
        }

        token = custom;
    }

    var normalized = token is null ? null : TextFormatting.ParseColorToken(token);
    var className = normalized is null ? null : TextFormatting.ColorToken(normalized);
    var label = TextFormatting.Colors.FirstOrDefault(c => c.Token == className).Label?.ToLowerInvariant()
        ?? normalized
        ?? className
        ?? token!;
    ApplyTextFormat(TextFormatting.ColorPrefix, className,
        className is null ? Loc.T("Msg_TextColorCleared") : Loc.T("Msg_TextColor0", label));
}
```

В `MainWindow.AuthorMenu.cs` в построении `colors` заменить `Select(...).Append(new Separator())` на `Select(...).Append(new MenuItem { ... }).Append(new Separator())` со следующим пунктом; завершающий `.Append(new MenuItem { Header = Loc.T("Win_NoColor"), ... })` остаётся последним:

```csharp
.Append(new MenuItem
{
    Header = Loc.T("Win_MoreColors"),
    Command = ViewModel.Insert.SetTextColorCommand,
    CommandParameter = InsertViewModel.CustomColor
})
```

В `BuildColorPalette` после цикла именованных цветов, перед кнопкой «Без цвета», добавить:

```csharp
var custom = new Button
{
    Content = Loc.T("Win_MoreColors"),
    Margin = new Avalonia.Thickness(2, 6, 2, 2),
    Command = ViewModel.Insert.SetTextColorCommand,
    CommandParameter = InsertViewModel.CustomColor
};
custom.Click += (_, _) => ColorButton.Flyout?.Hide();
panel.Children.Add(custom);
```

- [ ] **Step 4: Проверить палитру и отсутствие регрессии именованных цветов.**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~ColorPalette_MoreColorsPicksHexAndCancels|FullyQualifiedName~ColorPalette_ColorsSelectionAndWholeBlock"`
Expected: оба теста PASS: «Другой цвет…» даёт `color-12ab34`, «Отмена» не меняет XML, старый именованный сценарий по-прежнему даёт `color-blue`.

- [ ] **Step 5: Закоммитить задачу.**

```powershell
git add src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "feat: pick custom text color in author"
```

---

### Task 3: Чистый каскад эффективного оформления Word

**Files:**
- Create: `src/DitaStudio.Core/Editing/WordStyleRules.cs`
- Test: `tests/DitaStudio.Tests/WordFormattingChecks.cs` (Create)
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (Modify)

**Interfaces:**
- Produces:
  - `public sealed record WordTextStyle(bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false, string? Vertical = null, string? Color = null, double? SizePt = null, string? Align = null)`.
  - `public sealed record WordComputedStyle(WordTextStyle Text, string? CellValign = null)`, статическое `WordComputedStyle.Default`.
  - `public sealed class WordStyleRules`: `static WordStyleRules Empty`, `static WordStyleRules Parse(string? html)`, `WordComputedStyle Resolve(string tag, string attributes, WordComputedStyle parent)`.
- Потребитель — только задача 4; наружу ядро отдаёт один и тот же `WordComputedStyle` для дочернего тега, поэтому сброс уже учтён до выпуска DITA.

- [ ] **Step 1: Написать падающие проверки каскада.** Создать `tests/DitaStudio.Tests/WordFormattingChecks.cs` с первым разделом:

```csharp
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void WordStyleRulesTests()
    {
        Section("Word HTML: каскад эффективного оформления");
        var rules = WordStyleRules.Parse("""
            <style>
            /* служебное правило Word с невыразимым шрифтом не должно ломать разбор */
            p.MsoNormal { font-family:"Arial"; font-size:11pt; color:#112233; }
            .word-bold { font-weight:bold; text-align:center; }
            span.normal { font-weight:normal; text-decoration:none; }
            p.later { color:#445566; }
            p.later { color:#778899; }
            @media print { .word-bold { color:#ff0000; } }
            </style>
            """);
        var root = WordComputedStyle.Default;
        var paragraph = rules.Resolve("p", " class=MsoNormal style='font-style:italic'", root);
        Check(paragraph.Text.Color == "#112233" && paragraph.Text.SizePt == 11 &&
              paragraph.Text.Italic && !paragraph.Text.Bold,
            "класс с тегом даёт цвет и размер, inline style дополняет курсив");
        var bold = rules.Resolve("span", " class=word-bold", paragraph);
        Check(bold.Text.Bold && bold.Text.Align == "center" && bold.Text.Color == "#112233" &&
              bold.Text.Italic && bold.Text.SizePt == 11,
            "текстовые свойства и text-align наследуются, класс применяет жирный и центр");
        var reset = rules.Resolve("span", " class=normal style='font-weight:normal'", bold);
        Check(!reset.Text.Bold && reset.Text.Italic && !reset.Text.Underline && !reset.Text.Strike,
            "font-weight:normal снимает жирный, а text-decoration:none — обе линии, наследованный курсив остаётся у предка");

        var later = rules.Resolve("p", " class=\"later\"", root);
        var important = rules.Resolve("p", " style='color:#010203 !important'", later);
        Check(later.Text.Color == "#778899" && important.Text.Color == "#010203",
            "порядок правил решает при равной специфичности, inline !important главнее");
        var listed = rules.Resolve("strong", " class=word-bold", root);
        Check(listed.Text.Bold && listed.Text.Align == "center",
            "семантический strong жирный по умолчанию, а класс с тегом учитывается");
        var comma = WordStyleRules.Parse("<style>p.first, strong.second { font-style:italic; }</style>");
        Check(comma.Resolve("p", " class=first", root).Text.Italic &&
              comma.Resolve("strong", " class=second", root).Text.Italic,
            "список простых селекторов через запятую применяется к каждому тегу с классом");

        Check(rules.Resolve("i", "", root).Text.Italic && rules.Resolve("u", "", root).Text.Underline &&
              rules.Resolve("s", "", root).Text.Strike && rules.Resolve("del", "", root).Text.Strike &&
              rules.Resolve("sup", "", root).Text.Vertical == "sup" &&
              rules.Resolve("sub", "", root).Text.Vertical == "sub",
            "дефолты semantic-тегов: i, u, s/del, sup, sub");
        var th = rules.Resolve("th", "", root);
        Check(th.Text.Bold && th.Text.Align == "center", "th по умолчанию жирный и по центру");
        var thNormal = rules.Resolve("th", " style='font-weight:normal;text-align:left'", root);
        Check(!thNormal.Text.Bold && thNormal.Text.Align == "left", "явный сброс сильнее дефолта th");

        var cell = rules.Resolve("td", " align=right valign=bottom style='font-size:13.5pt;color:rgb(10, 20, 30)'", root);
        Check(cell.Text.Align == "right" && cell.CellValign == "bottom" &&
              cell.Text.SizePt == 13.5 && cell.Text.Color == "#0A141E",
            "презентационные align/valign и CSS-единицы дают CALS-выравнивание, пункты и #RRGGBB");
        var font = rules.Resolve("font", " color='#abc' size=5", root);
        Check(font.Text.Color == "#AABBCC" && font.Text.SizePt == 18,
            "font color/size: короткий hex раскрыт, размер HTML 5 равен 18 пт");
        var ignored = rules.Resolve("span",
            " style='font-weight:bold;background-image:url(javascript:alert(1));behavior:expression(1);font-size:larger'", root);
        Check(ignored.Text.Bold && ignored.Text.SizePt is null && ignored.Text.Color is null,
            "поддерживаемое сохраняется, неизвестные и опасные свойства игнорируются");
        var noSheet = WordStyleRules.Parse("<p style='color:#123456'>x</p>");
        Check(noSheet.Resolve("p", " style='color:#123456'", root).Text.Color == "#123456",
            "без встроенного style inline-стиль всё равно работает");
        var noRules = WordStyleRules.Empty.Resolve("span", "", root);
        Check(!noRules.Text.Bold && noRules.Text.Color is null, "пустой набор правил ничего не навязывает");
    }
}
```

В `CoreTests.cs` добавить:

```csharp
[Fact] public void WordStyleRulesTests() => Run(CoreChecks.WordStyleRulesTests);
```

- [ ] **Step 2: Убедиться, что проверка красная.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordStyleRulesTests"`
Expected: ошибка компиляции: типов `WordStyleRules`, `WordComputedStyle`, `WordTextStyle` нет.

- [ ] **Step 3: Создать `WordStyleRules.cs`.** Полная реализация на одном чистом типе:

```csharp
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DitaStudio.Core.Editing;

/// <summary>Вычисленные текстовые свойства. Vertical — только sup/sub; Align — CSS-значение абзаца.</summary>
public sealed record WordTextStyle(
    bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false,
    string? Vertical = null, string? Color = null, double? SizePt = null, string? Align = null);

/// <summary>Эффективный стиль элемента: текст и вертикальное выравнивание его CALS-ячейки.</summary>
public sealed record WordComputedStyle(WordTextStyle Text, string? CellValign = null)
{
    public static WordComputedStyle Default { get; } = new(new WordTextStyle());
}

/// <summary>
/// Встроенный CSS и презентационные атрибуты одного HTML-фрагмента. Поддерживаются только простые
/// селекторы Word: тег, .класс, тег.класс и их список. Внешние таблицы стилей не загружаются.
/// </summary>
public sealed class WordStyleRules
{
    private sealed record Decl(string Name, string Value, bool Important, int Specificity, int Order);
    private sealed record Rule(string? Tag, string? Class, int Specificity, int Order, IReadOnlyList<Decl> Decls);

    private static readonly Regex StyleBlock = new(
        @"<style\b[^>]*>(.*?)</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex AtRule = new(
        @"@[^{}]+\{(?:[^{}]|\{[^{}]*\})*\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex RuleBlock = new(
        @"([^{}]+)\{([^{}]*)\}", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Selector = new(
        @"^(?<tag>[a-z][a-z0-9]*)?(?<class>\.[a-z_][a-z0-9_-]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Length = new(
        @"^(?<number>[0-9]+(?:\.[0-9]+)?)(?<unit>pt|px)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Rgb = new(
        @"^rgba?\(\s*(?<r>\d{1,3})\s*,\s*(?<g>\d{1,3})\s*,\s*(?<b>\d{1,3})(?:\s*,\s*[^)]+)?\)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] FontSizes = ["", "7.5pt", "10pt", "12pt", "13.5pt", "18pt", "24pt", "36pt"];

    private readonly List<Rule> _rules;

    private WordStyleRules(List<Rule> rules) => _rules = rules;
    public static WordStyleRules Empty { get; } = new([]);

    public static WordStyleRules Parse(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return Empty;
        }

        var css = string.Join('\n', StyleBlock.Matches(html).Cast<Match>().Select(m => m.Groups[1].Value));
        if (string.IsNullOrWhiteSpace(css))
        {
            return Empty;
        }

        css = Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        css = AtRule.Replace(css, string.Empty);
        var rules = new List<Rule>();
        var order = 0;
        foreach (Match block in RuleBlock.Matches(css))
        {
            var prelude = block.Groups[1].Value.Trim();
            if (prelude.Length == 0 || prelude.StartsWith('@'))
            {
                continue;
            }

            var declarations = ParseDeclarations(block.Groups[2].Value, 0, order);
            foreach (var part in prelude.Split(','))
            {
                var match = Selector.Match(part.Trim());
                if (!match.Success)
                {
                    continue;
                }

                var tag = match.Groups["tag"].Success ? match.Groups["tag"].Value.ToLowerInvariant() : null;
                var cls = match.Groups["class"].Success ? match.Groups["class"].Value[1..] : null;
                if (tag is null && cls is null)
                {
                    continue;
                }

                rules.Add(new Rule(tag, cls, (tag is null ? 0 : 1) + (cls is null ? 0 : 10),
                    order++, declarations));
            }
        }

        return new WordStyleRules(rules);
    }

    public WordComputedStyle Resolve(string tag, string attributes, WordComputedStyle parent)
    {
        tag = tag.ToLowerInvariant();
        var text = ApplyDefault(tag, parent.Text);
        var cellValign = parent.CellValign;
        var declarations = new List<Decl>();
        AddPresentation(declarations, tag, attributes);
        var classes = Attr(attributes, "class")?
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal)
            ?? new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in _rules)
        {
            if ((rule.Tag is null || rule.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)) &&
                (rule.Class is null || classes.Contains(rule.Class)))
            {
                declarations.AddRange(rule.Decls);
            }
        }

        if (Attr(attributes, "style") is { Length: > 0 } inline)
        {
            declarations.AddRange(ParseDeclarations(inline, 1000, int.MaxValue));
        }

        foreach (var declaration in declarations
                     .OrderBy(d => d.Important).ThenBy(d => d.Specificity).ThenBy(d => d.Order))
        {
            Apply(declaration.Name, declaration.Value, ref text, ref cellValign);
        }

        return new WordComputedStyle(text, cellValign);
    }

    private static WordTextStyle ApplyDefault(string tag, WordTextStyle text) => tag switch
    {
        "b" or "strong" => text with { Bold = true },
        "i" or "em" or "cite" => text with { Italic = true },
        "u" or "ins" => text with { Underline = true },
        "s" or "strike" or "del" => text with { Strike = true },
        "sup" => text with { Vertical = "sup" },
        "sub" => text with { Vertical = "sub" },
        "th" => text with { Bold = true, Align = "center" },
        _ => text
    };

    private static void AddPresentation(List<Decl> declarations, string tag, string attributes)
    {
        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                declarations.Add(new Decl(name, value!, false, 0, -1));
            }
        }

        Add("text-align", Attr(attributes, "align"));
        Add("vertical-align", Attr(attributes, "valign"));
        if (tag == "font")
        {
            Add("color", Attr(attributes, "color"));
            if (int.TryParse(Attr(attributes, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) &&
                size is >= 1 and <= 7)
            {
                Add("font-size", FontSizes[size]);
            }
        }
    }

    private static List<Decl> ParseDeclarations(string source, int specificity, int order)
    {
        var list = new List<Decl>();
        foreach (var part in source.Split(';'))
        {
            var colon = part.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            var important = value.EndsWith("!important", StringComparison.OrdinalIgnoreCase);
            if (important)
            {
                value = value[..^"!important".Length].TrimEnd();
            }

            if (name.Length > 0 && value.Length > 0)
            {
                list.Add(new Decl(name, value, important, specificity, order));
            }
        }

        return list;
    }

    private static void Apply(string name, string value, ref WordTextStyle text, ref string? cellValign)
    {
        var lower = value.ToLowerInvariant();
        switch (name)
        {
            case "font-weight":
                if (lower is "bold" or "bolder") text = text with { Bold = true };
                else if (lower is "normal" or "lighter") text = text with { Bold = false };
                else if (int.TryParse(lower, NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight))
                    text = text with { Bold = weight >= 600 };
                break;
            case "font-style":
                if (lower is "italic" or "oblique") text = text with { Italic = true };
                else if (lower == "normal") text = text with { Italic = false };
                break;
            case "text-decoration":
            case "text-decoration-line":
                if (lower == "none") text = text with { Underline = false, Strike = false };
                else if (lower.Contains("underline") || lower.Contains("line-through"))
                    text = text with
                    {
                        Underline = lower.Contains("underline"),
                        Strike = lower.Contains("line-through")
                    };
                break;
            case "vertical-align":
                if (lower is "super" or "sub") text = text with { Vertical = lower == "super" ? "sup" : "sub" };
                else if (lower is "baseline") text = text with { Vertical = null };
                else if (lower is "top" or "middle" or "bottom") cellValign = lower;
                else if (lower is "center") cellValign = "middle";
                break;
            case "text-align":
                var align = lower switch
                {
                    "left" or "start" => "left", "center" => "center",
                    "right" or "end" => "right", "justify" => "justify", _ => null
                };
                if (align is not null) text = text with { Align = align };
                break;
            case "color":
                if (lower == "initial") text = text with { Color = null };
                else if (ParseColor(value) is { } color) text = text with { Color = color };
                break;
            case "font-size":
                if (lower == "initial") text = text with { SizePt = null };
                else if (ParsePoints(value) is { } points) text = text with { SizePt = points };
                break;
        }
    }

    private static double? ParsePoints(string value)
    {
        var match = Length.Match(value);
        if (!match.Success ||
            !double.TryParse(match.Groups["number"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        return match.Groups["unit"].Value.Equals("px", StringComparison.OrdinalIgnoreCase)
            ? number * 0.75
            : number;
    }

    private static string? ParseColor(string value)
    {
        value = value.Trim();
        if (value.StartsWith('#'))
        {
            var digits = value[1..];
            if (digits.Length == 3 && digits.All(Uri.IsHexDigit))
            {
                digits = string.Concat(digits.Select(c => new string(c, 2)));
            }

            return digits.Length == 6 && digits.All(Uri.IsHexDigit) ? "#" + digits.ToUpperInvariant() : null;
        }

        var rgb = Rgb.Match(value);
        if (!rgb.Success)
        {
            return null;
        }

        var channels = new[] { "r", "g", "b" }
            .Select(name => int.Parse(rgb.Groups[name].Value, CultureInfo.InvariantCulture)).ToArray();
        return channels.Any(c => c is < 0 or > 255)
            ? null
            : "#" + string.Concat(channels.Select(c => c.ToString("X2", CultureInfo.InvariantCulture)));
    }

    private static string? Attr(string attributes, string name)
    {
        if (attributes.Length == 0)
        {
            return null;
        }

        var match = Regex.Match(attributes,
            @"(?:^|\s)" + Regex.Escape(name) + @"\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))",
            RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var value = match.Groups[2].Success ? match.Groups[2].Value
            : match.Groups[3].Success ? match.Groups[3].Value
            : match.Groups[4].Value;
        return WebUtility.HtmlDecode(value);
    }
}
```

- [ ] **Step 4: Проверить каскад.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordStyleRulesTests"`
Expected: PASS; в частности, правило из `@media print` не попало в результат, `strong` жирный, `th` сбрасывается inline-стилем, `font size=5` даёт 18 пт.

- [ ] **Step 5: Закоммитить задачу.**

```powershell
git add src/DitaStudio.Core/Editing/WordStyleRules.cs tests/DitaStudio.Tests/WordFormattingChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: resolve word html styles"
```

---

### Task 4: Эффективные inline-стили в `HtmlToDita`

**Files:**
- Modify: `src/DitaStudio.Core/Editing/HtmlToDita.cs`
- Test: `tests/DitaStudio.Tests/WordFormattingChecks.cs` (Modify)
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (Modify)

**Interfaces:**
- Consumes: `WordStyleRules.Parse(string?)`, `WordStyleRules.Resolve(string,string,WordComputedStyle)`, `WordTextStyle` из задачи 3; `TextFormatting.SizeToken(double)`, `ColorToken(string?)`, `SetToken`.
- Produces: поведение `HtmlToDita.Convert(string, Func<string,string?>?, HtmlToDitaOptions?) -> IReadOnlyList<DitaNode>` без изменения сигнатуры. Для каждого текстового прогона выпускается полная цепочка `b` → `i` → `u` → `line-through` → `sup|sub` → `ph[@outputclass]`; соседние прогоны с одинаковой цепочкой склеиваются.

- [ ] **Step 1: Добавить падающие проверки inline-оформления.** В `WordFormattingChecks.cs` после `WordStyleRulesTests` добавить новый раздел и зарегистрировать его в `CoreTests.cs`:

```csharp
internal static void WordInlineFormattingTests()
{
    Section("Word HTML → DITA: эффективное оформление текста");
    var styled = HtmlToDita.Convert("""
        <style>
          .WordBold { font-weight: bold; }
          .NoPrint { font-style: italic; }
        </style>
        <p class=MsoNormal style='font-weight:bold;font-style:italic;text-decoration:underline line-through;
             vertical-align:super;color:#123456;font-size:14pt'>Стиль</p>
        """).Single();
    Check(styled.Descendants().Any(n => n.Name == "b" && n.InnerText == "Стиль") &&
          styled.Descendants().Any(n => n.Name == "i" && n.InnerText == "Стиль") &&
          styled.Descendants().Any(n => n.Name == "u" && n.InnerText == "Стиль") &&
          styled.Descendants().Any(n => n.Name == "line-through" && n.InnerText == "Стиль") &&
          styled.Descendants().Any(n => n.Name == "sup" && n.InnerText == "Стиль"),
        "style на p применяется ко всему прогону: b/i/u/line-through/sup, а не только к span");
    var styledPh = styled.Descendants().First(n => n.Name == "ph" && n.InnerText == "Стиль");
    Check(TextFormatting.ColorOf(styledPh) == "#123456" && TextFormatting.SizeOf(styledPh) == 14,
        "произвольный цвет и размер с p стоят на ph прогона");

    var reset = HtmlToDita.Convert(
        "<p style='font-weight:bold;color:#112233'><span style='font-weight:normal;color:#445566'>Обычный</span> жирный</p>")[0];
    var ordinary = reset.Descendants().First(n => n.Name == "ph" && n.InnerText == "Обычный");
    Check(ordinary.Closest("b") is null && TextFormatting.ColorOf(ordinary) == "#445566",
        "font-weight:normal и цвет потомка отменяют наследование жирного и цвета");
    var boldPart = reset.Descendants().First(n => n.Name == "b" && n.InnerText == "жирный");
    Check(boldPart.Descendants().Any(n => n.Name == "ph" && TextFormatting.ColorOf(n) == "#112233"),
        "следующий за сбросом текст снова получает оформление родителя");

    var semantic = HtmlToDita.Convert(
        "<p><strong>Ж</strong> <em>К</em> <u>Ч</u> <sup>В</sup> <sub>Н</sub> <del>З</del></p>")[0];
    Check(new[] { "b", "i", "u", "sup", "sub", "line-through" }
            .All(name => semantic.Descendants().Any(n => n.Name == name)),
        "дефолты semantic-тегов дают штатные фразовые элементы DITA");

    var font = HtmlToDita.Convert(
        "<p><font color='#c00000' size=5>Имя</font> <span style='font-size:1pt'>Мало</span> " +
        "<span style='font-size:999pt'>Много</span></p>")[0];
    var named = font.Descendants().First(n => n.Name == "ph" && n.InnerText == "Имя");
    Check(named.GetAttribute("outputclass") == "size-18 color-red",
        "именованный RGB из Word остаётся color-red; font size=5 даёт size-18");
    var small = font.Descendants().First(n => n.Name == "ph" && n.InnerText == "Мало");
    var large = font.Descendants().First(n => n.Name == "ph" && n.InnerText == "Много");
    Check(TextFormatting.SizeOf(small) == TextFormatting.MinCustomSize &&
          TextFormatting.SizeOf(large) == TextFormatting.MaxCustomSize,
        "размеры вне 4–200 пт прижаты к границам без потери текста");

    var unsafeStyle = HtmlToDita.Convert(
        "<p style='position:absolute;background-image:url(javascript:alert(1));font-weight:bold'>Текст</p>")[0];
    Check(unsafeStyle.InnerText == "Текст" && unsafeStyle.Descendants().Any(n => n.Name == "b") &&
          !XmlSerializer.ToXml(unsafeStyle).Contains("javascript") &&
          !XmlSerializer.ToXml(unsafeStyle).Contains("background"),
        "опасные и неизвестные свойства не попадают в XML, поддерживаемый жирный и текст сохранены");

    var flat = HtmlToDita.Convert(
        "<ul><li><span style='font-weight:bold;color:#123456'>Пункт</span></li></ul>",
        options: new HtmlToDitaOptions(FlattenLists: true))[0];
    Check(flat.Name == "p" &&
          flat.Descendants().Any(n => n.Name == "b" && n.InnerText == "Пункт") &&
          flat.Descendants().Any(n => n.Name == "ph" && TextFormatting.ColorOf(n) == "#123456"),
        "flatten-режим разворачивает список, но не теряет эффективное оформление пункта");

    var merged = HtmlToDita.Convert("<p><b><a name=x>foo</a>bar</b></p>")[0];
    Check(merged.Descendants().Count(n => n.Name == "b") == 1 &&
          merged.Descendants().Single(n => n.Name == "b").InnerText == "foobar",
        "соседние одинаково оформленные прогоны склеиваются, как до появления каскада");
}
```

```csharp
[Fact] public void WordInlineFormattingTests() => Run(CoreChecks.WordInlineFormattingTests);
```

- [ ] **Step 2: Убедиться, что проверки красные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordInlineFormattingTests"`
Expected: FAIL: `style` на `p` всё ещё игнорируется, произвольного `ph` нет, `del` без прежнего обработчика даёт не все ожидаемые элементы.

- [ ] **Step 3: Подключить правила и заменить построение inline-обёрток на эффективные прогоны.** В `Convert` разобрать весь исходный HTML до вырезания фрагмента и передать правила в парсер:

```csharp
var rules = WordStyleRules.Parse(html);
var blocks = new Parser(Fragment(html), imageResolver, rules).Parse();
return options?.FlattenLists == true ? FlattenLists(blocks) : blocks;
```

В `Parser` изменить первичный конструктор на `Parser(string html, Func<string, string?>? imageResolver, WordStyleRules rules)`. Удалить поля `_inline`, `_spanDepth`, `_linkPushed` и методы `PushInline`, `StyledWrappers`, `PopInline`: старые обёртки выбирались до вычисления каскада и не умеют сброс. Вместо них добавить стек вычисленных свойств и буфер пропуска `<style>`/`<script>`:

```csharp
private readonly WordStyleRules _rules = rules;
private readonly Stack<(string Tag, WordComputedStyle Style, string? Href)> _styles = new();
private string? _skipRawTag;

private static readonly HashSet<string> StyledTags = new(StringComparer.Ordinal)
{
    "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "dd", "dt",
    "b", "strong", "i", "em", "cite", "u", "ins", "s", "strike", "del", "sup", "sub",
    "span", "font", "small", "big", "a", "ul", "ol", "li", "table", "thead", "tbody",
    "tr", "td", "th", "br", "img"
};

private WordComputedStyle CurrentStyle => _styles.Count > 0 ? _styles.Peek().Style : WordComputedStyle.Default;

private void PushStyle(string name, string attributes)
{
    if (!StyledTags.Contains(name))
    {
        return;
    }

    var parent = _styles.Count > 0 ? _styles.Peek().Style : WordComputedStyle.Default;
    var href = name == "a" ? Attribute(attributes, "href") : null;
    _styles.Push((name, _rules.Resolve(name, attributes, parent), string.IsNullOrEmpty(href) ? null : href));
}

private void PopStyle(string name)
{
    if (_styles.Count > 0 && _styles.Peek().Tag == name)
    {
        _styles.Pop();
    }
}

private string? CurrentHref()
{
    foreach (var (tag, _, href) in _styles)
    {
        if (tag == "a")
        {
            return href;
        }
    }

    return null;
}
```

В цикле `Parse`, до поиска очередного `<`, целиком пропускать содержимое служебного элемента:

```csharp
if (_skipRawTag is { } raw)
{
    var close = html.IndexOf("</" + raw, index, StringComparison.OrdinalIgnoreCase);
    if (close < 0)
    {
        break;
    }

    var end = html.IndexOf('>', close);
    index = end < 0 ? html.Length : end + 1;
    _skipRawTag = null;
    continue;
}
```

В начале `OpenTag`, до ветвлений по тегам, поставить:

```csharp
if (name is "style" or "script")
{
    _skipRawTag = name;
    return;
}
if (name == "span" && Regex.IsMatch(attributes, @"mso-list\s*:\s*Ignore", RegexOptions.IgnoreCase))
{
    _skipMarker = true;
    return;
}
PushStyle(name, attributes);
```

Ветку `InlineTags.Contains(name)` в `OpenTag` оставить пустой: оформление уже вычислено в стеке, а `<a href>` больше не является контейнером, который надо заранее оборачивать. Существующие `StartBlock/StartList/StartItem/StartTable/StartCell/AddImage` и обработку `mso-list` не менять.

В `Close` заменить тело методом ниже. Ветка `InlineTags` теперь только разбирает служебный маркер списка; снятие фразовых обёрток больше не выполняется, а стек вычисленных стилей снимается в `finally`:

```csharp
private void Close(string name)
{
    var tracked = StyledTags.Contains(name) && !(name == "span" && _skipMarker);
    try
    {
        if (BlockTags.Contains(name) || name == "li")
        {
            FlushBlock();
        }
        else if (InlineTags.Contains(name))
        {
            if (name == "span" && _skipMarker)
            {
                _skipMarker = false;
                return;
            }
        }
        else if (name is "ul" or "ol")
        {
            FlushBlock();
            PopUntil(Open.List);
        }
        else if (name is "td" or "th")
        {
            FlushBlock();
            _table?.EndCell();
            PopUntil(Open.Cell);
        }
        else if (name == "table")
        {
            FlushBlock();
            if (_table is { } table && table.Build() is { } node)
            {
                Attach(node, asTable: true);
            }

            _table = null;
            PopUntil(Open.Table);
        }
        else if (name == "tr")
        {
            _table?.StartRow();
        }
    }
    finally
    {
        if (tracked)
        {
            PopStyle(name);
        }
    }
}
```

Тег без `href` теперь не требует особой проверки закрытия: его кадр в стеке есть, а `CurrentHref()` вернёт `null` или ссылку внешнего `<a>`. В `Close` для `tr` пока оставить существующий вызов `_table?.StartRow()`: его заменит задача 5 вместе с секциями таблицы.

Удалить оставшиеся обращения к удалённым полям: `_inline.Count > 0 ? _inline.Peek() : _block` в `AddImage` заменяется на `_block!.Add(image);`, а `_inline.Clear()` в `FlushBlock` и `_inline` в любых других местах удаляются. Ветка `InlineTags` в `OpenTag` заменяется пустой; проверка `mso-list:Ignore` уже стоит в общем начале `OpenTag`.

Добавить построители прогона рядом с `AddText`:

```csharp
private static DitaNode Wrap(string name, DitaNode child, string? outputclass = null)
{
    var wrapper = DitaNode.Element(name);
    if (outputclass is not null)
    {
        wrapper.SetAttribute("outputclass", outputclass);
    }

    wrapper.Add(child);
    return wrapper;
}

private static DitaNode WrapRun(WordTextStyle style, DitaNode content)
{
    var node = content;
    var classes = new List<string>();
    if (style.SizePt is { } points)
    {
        classes.Add(TextFormatting.SizeToken(points));
    }
    if (style.Color is { } color && TextFormatting.ColorToken(color) is { } token)
    {
        classes.Add(token);
    }
    if (classes.Count > 0)
    {
        node = Wrap("ph", node, string.Join(' ', classes));
    }
    if (style.Vertical is "sup" or "sub")
    {
        node = Wrap(style.Vertical, node);
    }
    if (style.Strike)
    {
        node = Wrap("line-through", node);
    }
    if (style.Underline)
    {
        node = Wrap("u", node);
    }
    if (style.Italic)
    {
        node = Wrap("i", node);
    }
    if (style.Bold)
    {
        node = Wrap("b", node);
    }

    return node;
}
```

```csharp
private static bool SameShape(DitaNode left, DitaNode right)
{
    if (left.Kind != NodeKind.Element || right.Kind != NodeKind.Element ||
        left.Name != right.Name || left.Children.Count != 1 || right.Children.Count != 1)
    {
        return false;
    }

    var leftAttributes = left.Attributes.OrderBy(a => a.Name, StringComparer.Ordinal)
        .Select(a => a.Name + "=" + a.Value);
    var rightAttributes = right.Attributes.OrderBy(a => a.Name, StringComparer.Ordinal)
        .Select(a => a.Name + "=" + a.Value);
    if (!leftAttributes.SequenceEqual(rightAttributes, StringComparer.Ordinal))
    {
        return false;
    }

    var leftChild = left.Children[0];
    var rightChild = right.Children[0];
    return leftChild.Kind == NodeKind.Text && rightChild.Kind == NodeKind.Text ||
           SameShape(leftChild, rightChild);
}

private static DitaNode DeepestText(DitaNode node)
{
    while (node.Kind != NodeKind.Text)
    {
        node = node.Children[0];
    }

    return node;
}

private static void AppendRun(DitaNode block, DitaNode run)
{
    if (run.Kind == NodeKind.Text)
    {
        if (block.Children.LastOrDefault() is { Kind: NodeKind.Text } text)
        {
            text.Value += run.Value;
        }
        else
        {
            block.Add(run);
        }

        return;
    }

    if (block.Children.LastOrDefault() is { Kind: NodeKind.Element } previous && SameShape(previous, run))
    {
        DeepestText(previous).Value += DeepestText(run).Value;
        return;
    }

    block.Add(run);
}
```

Заменить финальную часть `AddText`, начиная с поиска `parent`, на выпуск целого прогона:

```csharp
var href = CurrentHref();
DitaNode content;
if (href is not null)
{
    var xref = DitaNode.Element("xref");
    xref.SetAttribute("href", href);
    if (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
        href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
    {
        xref.SetAttribute("scope", "external");
        xref.SetAttribute("format", "html");
    }
    xref.Add(DitaNode.Text(value));
    content = xref;
}
else
{
    content = DitaNode.Text(value);
}

AppendRun(block, WrapRun(CurrentStyle.Text, content));
```

`AddImage` оставить добавляющим изображение прямо в блок: картинка не становится `ph`, а её размеры в плане относятся к CSS публикации, не к шрифту Word.

- [ ] **Step 4: Проверить новые и старые проверки разбора Word.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordInlineFormattingTests|FullyQualifiedName~HtmlPasteTests|FullyQualifiedName~HtmlPasteFlattenTests"`
Expected: PASS. Старые тесты списков, ссылок, таблиц и картинок остаются зелёными; `strong/em/del/sup/sub`, `font color/size`, наследование, сброс и flatten сохраняют оформление.

- [ ] **Step 5: Закоммитить задачу.**

```powershell
git add src/DitaStudio.Core/Editing/HtmlToDita.cs tests/DitaStudio.Tests/WordFormattingChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: apply word inline formatting"
```

---

### Task 5: Абзацы, ячейки и настоящая CALS-шапка из Word

**Files:**
- Modify: `src/DitaStudio.Core/Editing/HtmlToDita.cs`
- Test: `tests/DitaStudio.Tests/WordFormattingChecks.cs` (Modify)
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (Modify)
- Test: `tests/DitaStudio.Desktop.Tests/WordFormattingDisplayTests.cs` (Create)

**Interfaces:**
- Consumes: `WordComputedStyle.Text.Align`, `WordComputedStyle.CellValign`, `TextFormatting.SetToken`, `AlignmentOf`.
- Produces: у `p` только класс `align-left|center|right|justify`; у `entry` — `@align` из CSS-значения и `@valign` из `top|middle|bottom`; `tgroup` получает `thead` перед `tbody`. Модель отображения не меняется: `AuthorView.ApplyBlockFormat` уже читает `p/@outputclass`, `entry/@align` и `entry/@valign`.

- [ ] **Step 1: Написать падающие проверки таблиц и отображения.** Добавить в `WordFormattingChecks.cs`:

```csharp
internal static void WordTableFormattingTests()
{
    Section("Word HTML → DITA: выравнивание и CALS-шапка");
    var table = HtmlToDita.Convert("""
        <style>td.CellCenter { text-align:center; vertical-align:middle; }</style>
        <table>
          <thead><tr><th>Заголовок</th></tr></thead>
          <tbody><tr><td class=CellCenter><p>Ячейка</p></td></tr></tbody>
        </table>
        """).First(n => n.Name == "table");
    var group = table.FirstElement("tgroup")!;
    var head = group.FirstElement("thead");
    var body = group.FirstElement("tbody")!;
    Check(head is not null && head.ElementChildren().Single(n => n.Name == "row").InnerText == "Заголовок" &&
          body.ElementChildren().Count(n => n.Name == "row") == 1,
        "thead из Word стал настоящим thead, строка тела осталась в tbody");
    Check(head!.Descendants().Any(n => n.Name == "b" && n.InnerText == "Заголовок"),
        "th по умолчанию даёт жирный текст шапки");
    var entry = body.Descendants().Single(n => n.Name == "entry");
    var paragraph = entry.ElementChildren().Single(n => n.Name == "p");
    Check(entry.GetAttribute("align") == "center" && entry.GetAttribute("valign") == "middle" &&
          TextFormatting.Token(paragraph, TextFormatting.AlignPrefix) is null,
        "одинаковое выравнивание всех абзацев ячейки ушло в entry/@align, вертикальное — в @valign");

    var implicitHead = HtmlToDita.Convert(
        "<table><tr><th>A</th><th>B</th></tr><tr><td>1</td><td>2</td></tr></table>")[0];
    var implicitGroup = implicitHead.FirstElement("tgroup")!;
    Check(implicitGroup.FirstElement("thead") is not null &&
          implicitGroup.FirstElement("thead")!.InnerText == "AB" &&
          implicitGroup.FirstElement("tbody")!.ElementChildren().Count(n => n.Name == "row") == 1 &&
          implicitGroup.ElementChildren().Select(n => n.Name).SequenceEqual(new[] { "colspec", "colspec", "thead", "tbody" }),
        "строка только из th стала первой строкой thead, порядок CALS colspec/thead/tbody сохранён");

    var mixed = HtmlToDita.Convert("""
        <table align=center>
        <tr>
          <td style='text-align:center'><p>Центр</p><p style='text-align:left'>Слева</p></td>
          <td style='text-align:center'><p>Весь центр</p></td>
          <td valign=bottom><p>Низ</p></td>
        </tr>
        </table>
        """)[0];
    var entries = mixed.Descendants().Where(n => n.Name == "entry").ToList();
    var mixedParagraphs = entries[0].ElementChildren().Where(n => n.Name == "p").ToList();
    Check(entries[0].GetAttribute("align") is null &&
          TextFormatting.Token(mixedParagraphs[0], TextFormatting.AlignPrefix) == "align-center" &&
          TextFormatting.Token(mixedParagraphs[1], TextFormatting.AlignPrefix) == "align-left",
        "разное выравнивание абзацев ячейки остаётся классами каждого абзаца, entry/@align не ставится");
    Check(entries[1].GetAttribute("align") == "center" &&
          entries[1].ElementChildren().Single(n => n.Name == "p").GetAttribute("outputclass") is null,
        "одинаковый центр ячейки удалён с абзаца и записан один раз в entry/@align");
    Check(entries[2].GetAttribute("valign") == "bottom" &&
          entries[2].GetAttribute("align") == "center" &&
          TextFormatting.Token(entries[2].ElementChildren().Single(n => n.Name == "p"),
              TextFormatting.AlignPrefix) is null,
        "valign=bottom даёт @valign, а наследуемый от table align=center остаётся @align");

    var onlyHeads = HtmlToDita.Convert("<table><tr><th>A</th></tr><tr><th>B</th></tr></table>")[0];
    var onlyHeadGroup = onlyHeads.FirstElement("tgroup")!;
    Check(onlyHeadGroup.FirstElement("thead")?.ElementChildren().Count(n => n.Name == "row") == 1 &&
          onlyHeadGroup.FirstElement("tbody")?.ElementChildren().Count(n => n.Name == "row") == 1,
        "если все строки размечены th, таблица остаётся валидной: последняя строка нужна tbody");
    var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody/></concept>");
    document.Root.FirstElement("conbody")!.Add(onlyHeads);
    Check(new DitaValidator { CheckStyleRules = false }.Validate(document)
            .All(i => i.Severity != IssueSeverity.Error),
        "таблица только из th проходит контент-модель DITA");
}
```

```csharp
[Fact] public void WordTableFormattingTests() => Run(CoreChecks.WordTableFormattingTests);
```

Создать headless-проверку модели и отображения `tests/DitaStudio.Desktop.Tests/WordFormattingDisplayTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class WordFormattingDisplayTests
{
    [AvaloniaFact]
    public void WordTableCell_IsBoldColoredCenteredAndMiddleAligned()
    {
        var table = HtmlToDita.Convert("""
            <table>
              <tr><th>Заголовок</th></tr>
              <tr><td style='text-align:center;vertical-align:middle'>
                <p><span style='font-weight:bold;color:#12ab34'>Текст</span></p>
              </td></tr>
            </table>
            """).Single();
        var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody/></concept>");
        document.Root.FirstElement("conbody")!.Add(table);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 600, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var entry = table.Descendants().First(n => n.Name == "entry" && n.InnerText.Contains("Текст"));
        var paragraph = entry.ElementChildren().Single(n => n.Name == "p");
        var editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(paragraph.InnerText.IndexOf("Текст") + 1);
        Dispatcher.UIThread.RunJobs();
        var formatting = author.CurrentFormatting()!;
        Assert.True(formatting.Has("b"));
        Assert.Equal("#12AB34", formatting.ColorHex);
        Assert.Equal("center", formatting.Align);
        Assert.Equal(HorizontalAlignment.Center, editor.HorizontalAlignment);
        Assert.Equal("middle", entry.GetAttribute("valign"));
        window.Close();
    }
}
```

- [ ] **Step 2: Убедиться, что новые проверки красные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordTableFormattingTests"`
Expected: FAIL: все строки пока остаются в `tbody`, у `entry` нет `@align/@valign`, выравнивание абзацев не выпускается.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordFormattingDisplayTests"`
Expected: FAIL: `formatting.Align` равен `null`, горизонтальное выравнивание редактора не `Center`, цвет не выставлен.

- [ ] **Step 3: Выпускать выравнивание абзацев и разметку секций.** В `HtmlToDita.cs` добавить `using DitaStudio.Core.Publishing;`. В конце `StartBlock` после установки класса заголовка записать наследуемое CSS-выравнивание:

```csharp
if (CurrentStyle.Text.Align is { } align &&
    TextFormatting.Alignments.Any(a => a.Css == align))
{
    TextFormatting.SetToken(_block, TextFormatting.AlignPrefix, "align-" + align);
}
```

В `OpenTag` в `switch` по структурным тегам до `tr` добавить:

```csharp
case "thead":
    _table?.StartHead();
    break;
case "tbody":
    _table?.StartBody();
    break;
```

Вызов ячейки заменить на передачу её эффективного стиля:

```csharp
StartCell(attributes, header: name == "th", style: CurrentStyle);
```

Сигнатуру сделать `StartCell(string attributes, bool header, WordComputedStyle style)`, а тело — `_table?.StartCell(Number(attributes, "colspan"), Number(attributes, "rowspan"), header, style);`.

В `Close` добавить ветку секций и исправить закрытие строки:

```csharp
else if (name is "thead" or "tbody")
{
    _table?.EndRow();
    if (name == "thead")
    {
        _table?.EndHead();
    }
}
else if (name == "tr")
{
    _table?.EndRow();
}
```

В `TableBuilder` заменить хранение строк на запись с признаком секции и стилем ячейки:

```csharp
private sealed record Cell(List<DitaNode> Blocks, int Width, int Height, bool Header, WordComputedStyle Style);

private sealed record Row(List<Cell> Cells, bool InHead)
{
    public bool IsHeader => InHead || Cells.Count > 0 && Cells.All(c => c.Header);
}

private readonly List<Row> _rows = new();
private Row? _row;
private bool _inHead;
private int _width = 1;
private int _height = 1;
private bool _header;
private WordComputedStyle _style = WordComputedStyle.Default;

public bool InCell => _blocks is not null;

public void EndRow()
{
    EndCell();
    if (_row is { } row)
    {
        _rows.Add(row);
        _row = null;
    }
}

public void StartRow()
{
    EndRow();
    _row = new Row(new List<Cell>(), _inHead);
}

public void StartHead()
{
    EndRow();
    _inHead = true;
}

public void EndHead()
{
    EndRow();
    _inHead = false;
}

public void StartBody()
{
    EndRow();
    _inHead = false;
}

public void StartCell(int width, int height, bool header, WordComputedStyle style)
{
    EndCell();
    _row ??= new Row(new List<Cell>(), _inHead);
    _blocks = new List<DitaNode>();
    _width = width;
    _height = height;
    _header = header;
    _style = style;
}

public void EndCell()
{
    if (_blocks is null)
    {
        return;
    }

    _row ??= new Row(new List<Cell>(), _inHead);
    _row.Cells.Add(new Cell(_blocks, _width, _height, _header, _style));
    _blocks = null;
}
```

В `Build` сохранить прежний расчёт `starts`, `taken`, `width` и создание `table/tgroup/colspec`, но заменить создание строк и секций. Вместо прежней строки `var tbody = DitaNode.Element("tbody");` объявить границу шапки и саму шапку:

```csharp
var headerCount = 0;
while (headerCount < rows.Count && rows[headerCount].IsHeader)
{
    headerCount++;
}
if (headerCount == rows.Count)
{
    headerCount = Math.Max(0, headerCount - 1); // tbody обязателен для DITA
}
var thead = headerCount > 0 ? DitaNode.Element("thead") : null;
```

Затем заменить прежний цикл от `var tbody = DitaNode.Element("tbody");` до ближайшего `tgroup.Add(tbody);` включительно на код ниже. Следующее за ним `table.Add(tgroup); return table;` остаётся без изменений. Ячейка и её объединения добавляются одинаково; меняются только место строки, остаток `outputclass="header"` и перенос выравнивания:

```csharp
var tbody = DitaNode.Element("tbody");
for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
{
    var row = DitaNode.Element("row");
    for (var column = 0; column < width; column++)
    {
        if (!starts.TryGetValue((rowIndex, column), out var cell))
        {
            if (!taken.Contains((rowIndex, column)))
            {
                row.Add(DitaNode.Element("entry"));
            }
            continue;
        }

        var entry = DitaNode.Element("entry");
        if (cell.Header && rowIndex >= headerCount)
        {
            entry.SetAttribute("outputclass", "header");
        }
        if (cell.Width > 1)
        {
            entry.SetAttribute("namest", "c" + (column + 1).ToString(CultureInfo.InvariantCulture));
            entry.SetAttribute("nameend", "c" + (column + cell.Width).ToString(CultureInfo.InvariantCulture));
        }
        if (cell.Height > 1)
        {
            entry.SetAttribute("morerows", (cell.Height - 1).ToString(CultureInfo.InvariantCulture));
        }

        ApplyCellFormatting(entry, cell);
        foreach (var block in cell.Blocks)
        {
            entry.Add(block);
        }
        row.Add(entry);
    }

    if (rowIndex < headerCount)
    {
        thead!.Add(row);
    }
    else
    {
        tbody.Add(row);
    }
}

if (thead is not null)
{
    tgroup.Add(thead);
}
tgroup.Add(tbody);
```

Добавить чистый перенос одинакового выравнивания на `entry`:

```csharp
private static void ApplyCellFormatting(DitaNode entry, Cell cell)
{
    if (cell.Style.CellValign is "top" or "middle" or "bottom")
    {
        entry.SetAttribute("valign", cell.Style.CellValign);
    }

    if (cell.Blocks.Count == 0 || cell.Blocks.Any(b => b.Kind != NodeKind.Element || b.Name != "p"))
    {
        return;
    }

    var tokens = cell.Blocks.Select(p => TextFormatting.Token(p, TextFormatting.AlignPrefix)).ToList();
    var token = tokens[0];
    if (token is null || tokens.Any(t => t != token) ||
        tokens.Count != cell.Blocks.Count ||
        !TextFormatting.Alignments.Any(a => a.Token == token))
    {
        return;
    }

    foreach (var paragraph in cell.Blocks)
    {
        TextFormatting.SetToken(paragraph, TextFormatting.AlignPrefix, null);
    }
    entry.SetAttribute("align", token[TextFormatting.AlignPrefix.Length..]);
}
```

`ApplyCellFormatting` вызывается до переноса блоков в `entry`; поэтому видно, что все абзацы имеют один класс. Если в ячейке список/таблица или смешаны классы, функция ничего не переносит и не теряет оформление. Для таблицы только из заголовочных строк последняя остаётся в `tbody` с `outputclass="header"` — так выполняется обязательная модель `tbody row+`.

- [ ] **Step 4: Проверить модель и отображение.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~WordTableFormattingTests"`
Expected: PASS: `thead` стоит до `tbody`, `entry/@align` только при одинаковом выравнивании абзацев, `@valign=bottom`, валидатор не находит ошибок.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordFormattingDisplayTests"`
Expected: PASS: под курсором в ячейке есть `b`, `ColorHex=#12AB34`, `Align=center`; редактор выровнен по центру.

- [ ] **Step 5: Закоммитить задачу.**

```powershell
git add src/DitaStudio.Core/Editing/HtmlToDita.cs tests/DitaStudio.Tests/WordFormattingChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordFormattingDisplayTests.cs
git commit -m "feat: map word tables to dita formatting"
```

---

### Task 6: Оформление ведущего абзаца при вставке в строку

**Files:**
- Create: `src/DitaStudio.Core/Editing/LeadingFormatTransfer.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs`
- Test: `tests/DitaStudio.Tests/WordFormattingChecks.cs` (Modify)
- Test: `tests/DitaStudio.Tests/CoreTests.cs` (Modify)
- Test: `tests/DitaStudio.Desktop.Tests/WordFormattingPasteTests.cs` (Create)

**Interfaces:**
- Produces: `public static class LeadingFormatTransfer` с `public static bool TryApply(DitaNode target, IReadOnlyList<DitaNode> leading, bool hasTextOutsideSelection)`. `true` означает, что класс выравнивания целевого абзаца действительно изменён.
- Consumes: итоговый `AuthorView.PasteHtmlAtCaret` из плана `author-insertion`; его приватная сигнатура может отличаться от HEAD, публичная `AuthorView.PasteHtml(string html)` не меняется. Используются существующие `BlockEditor.Node`, `TextArea.Selection`, `Document.TextLength`; общий слой вставки не переименовывается и не оборачивается вторым классификатором буфера.

- [ ] **Step 1: Написать проверки чистого решения и два headless-сценария.** Добавить в `WordFormattingChecks.cs`:

```csharp
internal static void LeadingFormatTransferTests()
{
    Section("Ведущий абзац Word при вставке в строку");
    static DitaNode P(string? outputclass = null)
    {
        var node = DitaNode.Element("p");
        if (outputclass is not null) node.SetAttribute("outputclass", outputclass);
        return node;
    }

    var protectedTarget = P("align-right size-14");
    Check(!LeadingFormatTransfer.TryApply(protectedTarget, new[] { P("align-center") }, hasTextOutsideSelection: true) &&
          protectedTarget.GetAttribute("outputclass") == "align-right size-14",
        "посреди строки центр вставки не переформатирует существующий абзац справа");
    var empty = P("color-red");
    Check(LeadingFormatTransfer.TryApply(empty, new[] { P("align-center") }, hasTextOutsideSelection: false) &&
          TextFormatting.Token(empty, TextFormatting.AlignPrefix) == "align-center" &&
          TextFormatting.Token(empty, TextFormatting.ColorPrefix) == "color-red",
        "пустой или полностью заменяемый абзац получает центр, прочие его классы сохраняются");
    var mixed = P();
    Check(!LeadingFormatTransfer.TryApply(mixed, new[] { P("align-center"), P("align-right") }, false) &&
          mixed.GetAttribute("outputclass") is null,
        "разные стили ведущих абзацев не выбираются наугад и не меняют целевой абзац");
    var plain = P();
    Check(!LeadingFormatTransfer.TryApply(plain, new[] { P(), P("align-center") }, false) &&
          plain.GetAttribute("outputclass") is null,
        "если хотя бы часть вставки без выравнивания, атрибут целевого абзаца не меняется");
    Check(!LeadingFormatTransfer.TryApply(P(), new[] { DitaNode.Element("ul") }, false),
        "не-абзац не участвует в переносе");
    var same = P("align-center");
    Check(!LeadingFormatTransfer.TryApply(same, new[] { P("align-center") }, true) &&
          same.GetAttribute("outputclass") == "align-center",
        "совпадающее оформление уже достигнуто и не считается изменением");
}
```

```csharp
[Fact] public void LeadingFormatTransferTests() => Run(CoreChecks.LeadingFormatTransferTests);
```

Создать `tests/DitaStudio.Desktop.Tests/WordFormattingPasteTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class WordFormattingPasteTests
{
    private static (Window Window, AuthorView Author, DitaNode Paragraph) Show(string content)
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody>" + content + "</conbody></concept>");
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 500, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document.Root.Descendants().First(n => n.Name == "p"));
    }

    [AvaloniaFact]
    public void StyledWordSentenceInMiddle_KeepsRunsInsideInsertionOnly()
    {
        var (window, author, paragraph) = Show("<p>До После</p>");
        var editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(3);
        Assert.True(author.PasteHtml(
            "<p style='text-align:center;font-weight:bold;color:#123456'>Вставка</p>"));
        author.FlushPendingEdits();

        Assert.DoesNotContain("align-center", paragraph.GetAttribute("outputclass") ?? string.Empty);
        var bold = Assert.Single(paragraph.Descendants().Where(n => n.Name == "b"));
        Assert.Equal("Вставка", bold.InnerText);
        Assert.DoesNotContain("До", bold.InnerText);
        Assert.DoesNotContain("После", bold.InnerText);
        var colored = paragraph.Descendants().Where(n => n.Name == "ph").ToList();
        Assert.Single(colored);
        Assert.Equal("Вставка", colored[0].InnerText);
        Assert.Equal("#123456", DitaStudio.Core.Publishing.TextFormatting.ColorOf(colored[0]));

        editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(paragraph.InnerText.IndexOf("До") + 1);
        Dispatcher.UIThread.RunJobs();
        Assert.False(author.CurrentFormatting()!.Has("b"));
        Assert.Null(author.CurrentFormatting()!.ColorHex);
        editor.FocusEditor(paragraph.InnerText.IndexOf("Вставка") + 1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(author.CurrentFormatting()!.Has("b"));
        Assert.Equal("#123456", author.CurrentFormatting()!.ColorHex);
        window.Close();
    }

    [AvaloniaFact]
    public void StyledWordSentenceIntoEmptyParagraph_TransfersWholeParagraphAlignment()
    {
        var (window, author, paragraph) = Show("<p></p>");
        author.EditorFor(paragraph)!.FocusEditor(0);
        Assert.True(author.PasteHtml(
            "<p style='text-align:center'><span style='font-weight:bold'>Центр</span></p>"));
        author.FlushPendingEdits();

        Assert.Equal("align-center", paragraph.GetAttribute("outputclass"));
        Assert.Contains(paragraph.Descendants(), n => n.Name == "b" && n.InnerText == "Центр");
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center,
            author.EditorFor(paragraph)!.HorizontalAlignment);
        window.Close();
    }
}
```

- [ ] **Step 2: Убедиться, что проверки красные.**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~LeadingFormatTransferTests"`
Expected: ошибка компиляции: `LeadingFormatTransfer` не существует.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordFormattingPasteTests"`
Expected: после добавления класса без подключения к `PasteHtmlAtCaret` второй тест падает: пустой абзац не получил `align-center`.

- [ ] **Step 3: Реализовать чистый перенос.** Создать `LeadingFormatTransfer.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Core.Editing;

/// <summary>
/// Абзацное оформление Word переносится на существующий p только целиком и без остатка текста вне вставки.
/// Фразовое оформление уже находится на вставляемых прогонах и от этого решения не зависит.
/// </summary>
public static class LeadingFormatTransfer
{
    public static bool TryApply(DitaNode target, IReadOnlyList<DitaNode> leading, bool hasTextOutsideSelection)
    {
        if (target.Name != "p" || leading.Count == 0 ||
            leading.Any(p => p.Kind != NodeKind.Element || p.Name != "p"))
        {
            return false;
        }

        var tokens = leading.Select(p => TextFormatting.Token(p, TextFormatting.AlignPrefix)).ToList();
        var token = tokens[0];
        if (token is null || tokens.Any(t => t != token) ||
            !TextFormatting.Alignments.Any(a => a.Token == token))
        {
            return false;
        }

        if (hasTextOutsideSelection &&
            TextFormatting.Token(target, TextFormatting.AlignPrefix) != token)
        {
            return false;
        }

        return TextFormatting.SetToken(target, TextFormatting.AlignPrefix, token);
    }
}
```

- [ ] **Step 4: Подключить перенос в итоговый `PasteHtmlAtCaret`.** После всех проверок контент-модели и `rest.Count`/`leading` (там, где неуспех уже возвращает `false` и документ ещё не изменён), но до `BeforeStructuralEdit` и первого `InsertFragment`, добавить:

```csharp
if (leading.Count > 0)
{
    var selection = editor.TextArea.Selection;
    var start = selection.IsEmpty ? editor.CaretOffset : selection.SurroundingSegment.Offset;
    var end = selection.IsEmpty ? editor.CaretOffset : start + selection.SurroundingSegment.Length;
    if (LeadingFormatTransfer.TryApply(editor.Node, leading, start > 0 || end < editor.Document.TextLength))
    {
        ApplyBlockFormat(editor, editor.Node);
    }
}
```

Это единственная новая запись в существующий метод вставки: чистый перенос плюс обновление уже существующего представления блока через `AuthorView.ApplyBlockFormat`, чтобы центр сразу применился к редактору. Не создавать нового классификатора буфера, не менять `PasteHtml` и не переносить сюда пути/списки/слоты из плана `author-insertion`. Если итоговый метод сначала строит неизменяемый план вставки, хуковый вызов выполняется для его целевого `BlockEditor` и `leading` до применения плана, с теми же тремя аргументами. Пустой `leading` и HTML без `p` ничего не меняют. Таблица идёт в `rest`, поэтому её ячейки не проходят этот перенос и сохраняют собственные атрибуты задач 4–5.

- [ ] **Step 5: Проверить перенос в ядре и «Авторе».**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~LeadingFormatTransferTests"`
Expected: PASS: все шесть решений соответствуют таблице случаев.

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~WordFormattingPasteTests"`
Expected: PASS: `b` и `ph` обнимают только «Вставка», существующие «До»/«После» не получили стиля, пустой абзац центрирован.

- [ ] **Step 6: Закоммитить задачу.**

```powershell
git add src/DitaStudio.Core/Editing/LeadingFormatTransfer.cs src/DitaStudio.Desktop/Authoring/AuthorView.Paste.cs tests/DitaStudio.Tests/WordFormattingChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/WordFormattingPasteTests.cs
git commit -m "feat: preserve leading word style on paste"
```

---

### Task 7: Документация области и общие ворота

**Files:**
- Modify: `README.md`
- Modify: `USAGE.md`
- Modify: `docs/CSS_REFERENCE.md`
- Modify: `samples/DitaStudioGuide/concepts/author-mode.dita`
- Modify: `samples/DitaStudioGuide/tasks/edit-content.dita`
- Modify: `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`
- Modify: `samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita`

**Interfaces:**
- Consumes: пользовательские названия из задач 1–6: «Оформление → Цвет текста → Другой цвет…», класс `color-rrggbb`, ограниченный перенос свойств Word.
- Produces: документация не обещает RTF, фон/границы/ширины/шрифты Word или повтор обычной первой строки; все четыре места пользовательской документации согласованы.

- [ ] **Step 1: Обновить краткое описание и справочник CSS.** В `README.md`, в абзаце «Вставка из Word», после перечисления жирного/курсива/подчёркнутого добавить:

> Из Word также переносятся зачёркивание, верхний и нижний индекс, цвет и размер, выравнивание абзацев и ячеек по горизонтали и вертикали. Учитываются inline-стили, простые классы и встроенный `<style>`, наследование и сброс; строка `<th>`/`<thead>` становится настоящей шапкой CALS. Произвольный цвет хранится классом `color-rrggbb`, который понимают «Автор», HTML, PDF и DOCX. Шрифты, фон, границы и ширины таблицы Word не переносятся.

В `docs/CSS_REFERENCE.md` в разделе «Текст» после перечня свойств добавить абзац:

> Встроенные классы текста можно задавать вручную: `color-red`, `color-orange`, `color-green`, `color-blue`, `color-purple`, `color-gray` и любой `color-rrggbb` (шесть hex-цифр нижнего регистра, например `color-12ab34`). Произвольный класс получает `color: #RRGGBB` при публикации HTML и производный стиль Word в DOCX; выбор «Оформление → Цвет текста → Другой цвет…» заменяет один класс другим. `size-12` и производные `size-N` задаются в пунктах, `align-*` — в абзацах. Эти классы не являются инструкцией вставлять CSS в DITA: в документе хранится только имя класса.

- [ ] **Step 2: Обновить руководство по вставке.** В `USAGE.md` в разделе «Вставка из Word и картинок из буфера» заменить абзац о сохраняемом оформлении на:

> Сохраняются жирный, курсив, подчёркивание, зачёркивание, над- и подстрочный текст, размер, цвет, горизонтальное выравнивание абзаца и ячейки и вертикальное выравнивание ячейки. Word может задать их на `span`, `p`, `td`, `tr`, `table`, именованным классом или во встроенном `<style>`: используется итоговое оформление с учётом наследования, явного сброса и порядка простых CSS-правил. Неизвестные свойства и ссылки на внешние таблицы стилей не загружаются. Настоящая `<thead>` или строка целиком из `<th>` становится шапкой CALS, а объединения ячеек сохраняются как прежде. Шрифты, фон, границы, ширины и отступы самой таблицы из Word не переносятся. При вставке в текущий абзац оформление вставленного текста остаётся на нём; выравнивание всего абзаца принимается только тогда, когда абзац целиком заменяется одинаково оформленным фрагментом, поэтому стиль существующего текста вне вставки не меняется.

Там же в разделе о цвете текста добавить к перечислению палитры: «Последний пункт „Другой цвет…“ открывает палитру и поле кода; выбранный `#rrggbb` записывается каноническим классом `color-rrggbb`. Следующий выбор именованного или своего цвета заменяет предыдущий класс, а „Без цвета“ снимает его.»

- [ ] **Step 3: Обновить оба руководства, не расширяя интерфейс новых снимков.** Ниже проза для DITA-исходников; имена разметки в самих файлах оформить как `<codeph>&lt;style&gt;</codeph>`, `<codeph>&lt;thead&gt;</codeph>`, `<codeph>&lt;th&gt;</codeph>` — буквальные угловые скобки внутри XML сделали бы руководство невалидным. В `samples/DitaStudioGuide/concepts/author-mode.dita`, после текста о вставке из Word, добавить предложение:

> Цвет текста можно выбрать не только из шести именованных цветов: «Оформление → Цвет текста → Другой цвет…» или кнопка палитры сохраняет выбранный цвет классом `color-rrggbb`; вставленный из Word текст сохраняет размер, цвет, начертание и выравнивание.

В `samples/DitaStudioGuide/tasks/edit-content.dita`, после описания вставки таблицы, добавить:

> Учитываются inline-стили, простые классы и встроенный `<codeph>&lt;style&gt;</codeph>` фрагмента; наследование и сброс оформления сохраняются. Явная `<codeph>&lt;thead&gt;</codeph>` или строка из `<codeph>&lt;th&gt;</codeph>` становится настоящей шапкой таблицы CALS, объединения ячеек не меняются. Шрифты, фон, границы и ширины таблицы Word не переносятся.

В `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`, в абзаце о вставке из Word, после слов о картинках и ссылках добавить:

> Жирный, курсив, подчёркивание и зачёркивание, цвет, размер, индексы и выравнивание из документа Word сохраняются; таблица с явной шапкой остаётся таблицей с шапкой.

В `samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita`, в шаге о размере/цвете/выравнивании, после слов о работе «как в Word» добавить:

> У цвета текста есть «Другой цвет…»: свой цвет хранится классом вида `color-12ab34` и виден в «Авторе», HTML, PDF и DOCX.

- [ ] **Step 4: Проверить документацию и полные ворота после всех задач.**

Run: `dotnet build DitaStudio.sln -c Debug`
Expected: 0 ошибок.

Run: `dotnet test tests\DitaStudio.Tests`
Expected: все разделы зелёные, включая `WordColorTests`, `WordStyleRulesTests`, `WordInlineFormattingTests`, `WordTableFormattingTests`, `LeadingFormatTransferTests` и прежние `HtmlPaste*`/DOCX/HTML-проверки.

Run: `dotnet test tests\DitaStudio.Desktop.Tests`
Expected: все headless-тесты зелёные, включая `WordColorDisplayTests`, `WordFormattingDisplayTests`, `WordFormattingPasteTests` и прежние тесты палитры, «Автора» и публикации.

Вручную открыть `samples\GuideSample`: в топик с таблицей вставить из Word таблицу с `<thead>`, объединёнными ячейками, центрированным жирным цветным текстом и `<td valign=middle>`; проверить «Автора», HTML и DOCX. Затем вставить стилизованный абзац в середину обычного текста и убедиться, что текст до и после не изменил начертание и выравнивание. Это ручная проверка результата, не источник автоматического PASS.

- [ ] **Step 5: Закоммитить документацию.**

```powershell
git add README.md USAGE.md docs/CSS_REFERENCE.md samples/DitaStudioGuide/concepts/author-mode.dita samples/DitaStudioGuide/tasks/edit-content.dita samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita
git commit -m "docs: document word formatting import"
```

## Self-review перед исполнением

- Покрытие спецификации: inline style и презентационные атрибуты — задачи 3–4; классы и `<style>` — 3–4; наследование, сброс и дефолты тегов — 3–4; `b/i/u/s/sup/sub`, `p/@align-*`, размер — 4–5; произвольный цвет во всех слоях — 1–2; `entry/@align`, `entry/@valign`, настоящий `thead` — 5; сохранение при вставке в курсор — 4 и 6; тесты ядра и Desktop — 1–6; документация и общие ворота — 7. RTF, фон/границы/ширины и шрифты в задачи не входят.
- Все новые публичные имена объявлены до использования: `ColorToken/ParseColorToken/IsCustomColor/CustomColorCss` (1), `CustomColor` и асинхронный `SetTextColor` (2), `WordStyleRules/WordComputedStyle/WordTextStyle` (3), `TryApply` (6). Приватные помощники `Wrap/WrapRun/SameShape/DeepestText/AppendRun/ApplyCellFormatting` находятся в той же области видимости, где вызываются.
- `HtmlToDita.Convert`, `AuthorView.PasteHtml` и существующий `BlockEditor` не меняют публичных сигнатур. Задача 6 явно опирается на итоговый `PasteHtmlAtCaret` плана `author-insertion`, не создаёт своих слотов, классификатора буфера или имён вставки.
- Красный шаг каждой кодовой задачи предшествует реализации; проверки используют мягкий `Check` в ядре и `AvaloniaFact` в Desktop. Полный прогон обоих проектов и сборка выполняются в задаче 7 после последнего изменения кода и документации.
