# Форматирование «Автора»: выравнивание, параметры абзаца, неразрывный пробел, картинка в ячейке — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Добавить в режим «Автор» вертикальное выравнивание ячеек таблиц, диалог «Параметры абзаца» (как в Word), неразрывный пробел по Ctrl+Shift+Пробел, удобную работу с картинкой в ячейке и скрытие кнопок ключей без открытой карты.

**Architecture:** Чистая логика (запись `@valign`, разбор/сборка классов `@outputclass` для отступов/интервалов, рост столбца таблицы) — в `DitaStudio.Core` с тестами; `Presentation` — команды VM и общий интерфейс `IAuthorSurface`; `Desktop` — меню, диалоги и отрисовка. Классы отступов/интервалов проходят уже существующий путь `TextFormatting.CustomClassCss` → inline-стили HTML и классы DOCX.

**Tech Stack:** C# / .NET 8, Avalonia UI 11.3, CommunityToolkit.Mvvm, AvaloniaEdit, xUnit (ядро) + Avalonia.Headless (интерфейс). Ядро без внешних зависимостей.

## Global Constraints

- Ядро (`src/DitaStudio.Core`) не зависит от UI-фреймворков, от `Presentation`/`Desktop`.
- Строки интерфейса — только через `Loc.T("...")`; новые ключи добавлять **в оба** файла: `src/DitaStudio.Core/Resources/Strings.resx` (англ.) и `Strings.ru.resx` (рус.).
- Логику ядра сопровождать проверкой в `tests/DitaStudio.Tests` (паттерн `CoreChecks` + `[Fact]` в `CoreTests.cs`); логику `Desktop` — в `tests/DitaStudio.Desktop.Tests`.
- Не менять экспорт HTML/PDF/DOCX: `@valign` и CSS-свойства `margin-*`/`text-indent`/`line-height` уже обрабатываются существующими рендерерами.
- Записи файлов пользователя не затрагиваются (фичи правят только модель документа через существующие операции).

---

### Task 1: Неразрывный пробел по Ctrl+Shift+Пробел

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs:712-751` (OnKeyDownTunnel) и `:428-441` (после ClearFormatting)
- Modify: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs:164-182` (обновить существующий тест) + добавить новый

**Interfaces:**
- Produces: `BlockEditor.InsertNonBreakingSpace()` (private) — вставка `U+00A0` в позицию курсора или вместо выделения.

- [ ] **Step 1: Обновить тест «снять оформление» на Ctrl+Пробел**

В `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs` заменить метод `CtrlB_WrapsSelection_ShiftCtrlSpace_ClearsIt` (строки 164-182) целиком:

```csharp
    [AvaloniaFact]
    public void CtrlB_WrapsSelection_CtrlSpace_ClearsIt()
    {
        var (window, author, document, undo) = Show();
        var second = Paragraphs(document)[1];
        var editor = Focus(window, author, second, 0);

        editor.Select(0, "Второй".Length);
        Press(window, Key.B, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("<p><b>Второй</b> абзац.</p>", XmlSerializer.ToXml(second));
        Assert.Contains("Оформление <b>", undo);

        editor.Select(0, editor.Document.TextLength);
        Press(window, Key.Space, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("<p>Второй абзац.</p>", XmlSerializer.ToXml(second));
        window.Close();
    }
```

- [ ] **Step 2: Добавить тест вставки неразрывного пробела**

В тот же файл после предыдущего метода:

```csharp
    [AvaloniaFact]
    public void CtrlShiftSpace_InsertsNonBreakingSpace()
    {
        var (window, author, document, _) = Show();
        var second = Paragraphs(document)[1];
        Focus(window, author, second, 0);

        Press(window, Key.Space, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        author.FlushPendingEdits();

        Assert.Equal("\u00A0Второй абзац.", second.InnerText);
        window.Close();
    }
```

- [ ] **Step 3: Запустить тесты — оба должны упасть**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "CtrlShiftSpace_InsertsNonBreakingSpace|CtrlB_WrapsSelection_CtrlSpace_ClearsIt"`
Expected: первый FAIL (нет неразрывного пробела — вставился пустой результат/очистка), второй FAIL (Ctrl+Пробел не снимает оформление).

- [ ] **Step 4: Изменить обработку клавиш**

В `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`, в `OnKeyDownTunnel`, заменить блок:

```csharp
            if (e.Key == Key.Space && shift)
            {
                e.Handled = true;
                ClearFormatting();
                return;
            }
```

на:

```csharp
            if (e.Key == Key.Space)
            {
                e.Handled = true;
                if (shift)
                {
                    InsertNonBreakingSpace();
                }
                else
                {
                    // Ctrl+Пробел — снять фразовое оформление с выделения (как «Очистить форматирование» в Word).
                    ClearFormatting();
                }

                return;
            }
```

- [ ] **Step 5: Добавить метод InsertNonBreakingSpace**

Сразу после метода `ClearFormatting()` (заканчивается `return true; }`, строки 429-441) вставить:

```csharp
    /// <summary>Вставляет неразрывный пробел (U+00A0) в позицию курсора или вместо выделения — Ctrl+Shift+Пробел, как в Word.</summary>
    private void InsertNonBreakingSpace()
    {
        var selection = TextArea.Selection;
        int offset, length;
        if (selection.IsEmpty)
        {
            offset = CaretOffset;
            length = 0;
        }
        else
        {
            var segment = selection.SurroundingSegment;
            offset = segment.Offset;
            length = segment.Length;
        }

        TextArea.ClearSelection();
        Document.Replace(offset, length, "\u00A0");
        CaretOffset = offset + 1;
    }
```

`Document.Replace` запускает уже существующий `OnDocumentChanged` → `_content.Replace` — модель синхронизируется, как при обычном наборе.

- [ ] **Step 6: Запустить тесты — должны пройти**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "CtrlShiftSpace_InsertsNonBreakingSpace|CtrlB_WrapsSelection_CtrlSpace_ClearsIt"`
Expected: PASS.

- [ ] **Step 7: Commit**

```bash
git add src/DitaStudio.Desktop/Authoring/BlockEditor.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat(author): Ctrl+Shift+Space вставляет неразрывный пробел, Ctrl+Space снимает оформление"
```

---

### Task 2: Скрыть кнопки «Добавить ключ»/«Изменить» без открытой карты

**Files:**
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.cs:100-102`
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.Tabs.cs:90-116` (OnSelectedMapChanged)
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml:532-537`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs` (новый тест)

**Interfaces:**
- Produces: `bool MapViewModel.HasSelectedMap => SelectedMap is not null;`

- [ ] **Step 1: Добавить свойство HasSelectedMap**

В `src/DitaStudio.Presentation/ViewModels/MapViewModel.cs` после `HasStructureSelection`:

```csharp
    /// <summary>Открыта ли карта документа (выбрана вкладка/карта): без неё кнопки ключей скрываются.</summary>
    public bool HasSelectedMap => SelectedMap is not null;
```

- [ ] **Step 2: Уведомлять об изменении**

В `src/DitaStudio.Presentation/ViewModels/MapViewModel.Tabs.cs`, в начале `partial void OnSelectedMapChanged(ProjectFile? value)` добавить первую строку:

```csharp
    partial void OnSelectedMapChanged(ProjectFile? value)
    {
        OnPropertyChanged(nameof(HasSelectedMap));

        // Карту выбрали напрямую (список «Открыть карту», команды, тесты): для неё есть вкладка.
        if (!_syncingTabs && value is not null && (_workspace.ProjectOf(value.FullPath) ?? _workspace.Project) is { } owner)
```

- [ ] **Step 3: Привязать видимость кнопок**

В `src/DitaStudio.Desktop/MainWindow.axaml` (строки 533-536) добавить `IsVisible` и `Name` обеим кнопкам:

```xml
                            <Button Name="AddKeyButton" Padding="10,4" Content="{loc:Tr Btn_AddKey}" Command="{Binding ProjectPanel.CreateKeyCommand}"
                                    IsVisible="{Binding Map.HasSelectedMap, FallbackValue=False}"
                                    ToolTip.Tip="{loc:Tr Tip_AddKey}" />
                            <Button Name="EditKeyButton" Padding="10,4" Content="{loc:Tr Btn_EditKey}" Command="{Binding ProjectPanel.EditKeyCommand}"
                                    IsVisible="{Binding Map.HasSelectedMap, FallbackValue=False}"
                                    ToolTip.Tip="{loc:Tr Tip_EditKey}" />
```

- [ ] **Step 4: Написать тест видимости**

В `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs` добавить метод (класс уже копирует `samples/GuideSample` в `_project` в конструкторе и имеет `OpenAsync()`):

```csharp
    [AvaloniaFact]
    public async Task KeyButtons_Hidden_WhenNoMapOpen()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var add = window.FindControl<Button>("AddKeyButton")!;
        var edit = window.FindControl<Button>("EditKeyButton")!;
        Assert.False(add.IsVisible);
        Assert.False(edit.IsVisible);

        await window.ViewModel.ProjectPanel.LoadProjectAsync(_project);
        Dispatcher.UIThread.RunJobs();

        Assert.True(add.IsVisible);
        Assert.True(edit.IsVisible);
        window.Close();
    }
```

> Примечание для исполнителя: если `window.FindControl<Button>("AddKeyButton")` по `Name` не находит кнопку, использовать `window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "AddKeyButton")`.

- [ ] **Step 5: Запустить тест**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "KeyButtons_Hidden_WhenNoMapOpen"`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/DitaStudio.Presentation/ViewModels/MapViewModel.cs src/DitaStudio.Presentation/ViewModels/MapViewModel.Tabs.cs src/DitaStudio.Desktop/MainWindow.axaml tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "feat(keys): скрывать кнопки ключей без открытой карты"
```

---

### Task 3: Вертикальное выравнивание ячеек (@valign)

**Files:**
- Modify: `src/DitaStudio.Core/Editing/TableRanges.cs:195-209` (добавить SetValign)
- Modify: `src/DitaStudio.Core/Publishing/TextFormatting.cs:22-29` и `:227-244` (Valigns, ValignOf)
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs:225-227`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs:677-679` (после SetCurrentBlockFormat)
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs:36-54` (после SetAlignment)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs:265-273` и `:297`
- Modify: `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs:119-126` и `:175`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs:1-3` (using) и `:147-191`
- Test: `tests/DitaStudio.Tests/TableRangeChecks.cs` (новые проверки) + `tests/DitaStudio.Tests/CoreTests.cs` + `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`

**Interfaces:**
- Consumes: `TableCommands.CellOf`, `CellGrid.Of`, `FirstEditable`, `ReselectCells` (существующие).
- Produces:
  - `void TableRanges.SetValign(IEnumerable<DitaNode> entries, string? valign)`
  - `IReadOnlyList<(string Token, string Label)> TextFormatting.Valigns`
  - `string? TextFormatting.ValignOf(DitaNode node)`
  - `bool IAuthorSurface.SetCellValign(string? valign)`
  - `InsertViewModel.SetVerticalAlignmentCommand`

- [ ] **Step 1: Ядерные проверки valign**

В `tests/DitaStudio.Tests/TableRangeChecks.cs` (файл существует) добавить после `SetAlign`-проверок:

```csharp
internal static void ValignTests()
{
    Section("TableRanges.SetValign / TextFormatting.ValignOf");

    var entry = DitaNode.Element("entry");
    entry.SetAttribute("valign", "top");
    TableRanges.SetValign(new[] { entry }, "middle");
    Check(entry.GetAttribute("valign") == "middle", "SetValign middle записывает @valign=middle");
    Check(TextFormatting.ValignOf(entry) == "middle", "ValignOf читает middle");

    TableRanges.SetValign(new[] { entry }, null);
    Check(entry.GetAttribute("valign") is null, "SetValign null снимает атрибут");
    Check(TextFormatting.ValignOf(entry) is null, "ValignOf без атрибута — null");

    TableRanges.SetValign(new[] { entry }, "top");
    Check(entry.GetAttribute("valign") is null, "SetValign top — атрибут снимается (значение по умолчанию)");
    Check(TextFormatting.ValignOf(entry) is null, "top — как по умолчанию");
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` добавить строку `[Fact]`:

```csharp
    [Fact] public void ValignTests() => CoreChecks.ValignTests();
```

- [ ] **Step 2: Запустить ядерные тесты — упадут**

Run: `dotnet test tests/DitaStudio.Tests --filter "ValignTests"`
Expected: FAIL (нет `SetValign`/`Valigns`/`ValignOf`).

- [ ] **Step 3: Реализовать ядро**

В `src/DitaStudio.Core/Editing/TableRanges.cs` после `SetAlign`:

```csharp
    /// <summary>Вертикальное выравнивание содержимого ячеек CALS (<c>valign</c>: top, middle, bottom); null — снять.</summary>
    public static void SetValign(IEnumerable<DitaNode> entries, string? valign)
    {
        foreach (var entry in entries)
        {
            if (valign is null or "top")
            {
                entry.RemoveAttribute("valign");
            }
            else
            {
                entry.SetAttribute("valign", valign);
            }
        }
    }
```

В `src/DitaStudio.Core/Publishing/TextFormatting.cs` после списка `Alignments` добавить:

```csharp
    /// <summary>Вертикальное выравнивание ячейки CALS: значение @valign → подпись.</summary>
    public static IReadOnlyList<(string Token, string Label)> Valigns => new[]
    {
        ("top", Loc.T("Tip_ValignTop")),
        ("middle", Loc.T("Tip_ValignMiddle")),
        ("bottom", Loc.T("Tip_ValignBottom"))
    };
```

и после `AlignmentOf` добавить:

```csharp
    /// <summary>Вертикальное выравнивание ячейки CALS: значение @valign (top, middle, bottom); null — не задано.</summary>
    public static string? ValignOf(DitaNode node) =>
        node.Name is "entry" && node.GetAttribute("valign") is "top" or "middle" or "bottom"
            ? node.GetAttribute("valign")
            : null;
```

- [ ] **Step 4: Запустить ядерные тесты — пройдут**

Run: `dotnet test tests/DitaStudio.Tests --filter "ValignTests"`
Expected: PASS.

- [ ] **Step 5: Интерфейс IAuthorSurface**

В `src/DitaStudio.Presentation/Services/IDocumentView.cs` после `SetCurrentBlockFormat` добавить:

```csharp
    /// <summary>Вертикальное выравнивание ячейки таблицы CALS под курсором (или выделенных ячеек): top, middle, bottom; null — снять. false — курсор не в ячейке.</summary>
    bool SetCellValign(string? valign) => false;
```

- [ ] **Step 6: Реализация в AuthorSurfaceBase**

В `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs` после метода `SetCurrentBlockFormat` (перед `ToggleCurrentRev`) вставить:

```csharp
    /// <summary>Вертикальное выравнивание ячейки CALS: у выделенных ячеек — у всех сразу, иначе — у ячейки под курсором.
    /// Стандартный DITA-атрибут <c>@valign</c> (top, middle, bottom); null — снять (вернётся верх по умолчанию).</summary>
    public bool SetCellValign(string? valign)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        if (CellSelection is { } selected && CellGrid.Of(selected.Table) is { } selectedGrid)
        {
            var cells = selectedGrid.CellsIn(selected.Range).Select(c => c.Entry).ToList();
            FlushPendingEdits();
            BeforeStructuralEdit(Loc.T("Msg_CellVerticalAlignment"));
            TableRanges.SetValign(cells, valign);
            Changed(FirstEditable(cells[0]), selected.Table.Parent, selected.Table);
            ReselectCells(selected.Table, selected.Range);
            return true;
        }

        var cell = TableCommands.CellOf(CurrentNode);
        if (cell is null)
        {
            return false;
        }

        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_CellVerticalAlignment"));
        TableRanges.SetValign(new[] { cell }, valign);
        Changed(FirstEditable(CurrentNode), cell.Parent, cell);
        return true;
    }
```

- [ ] **Step 7: Команда VM**

В `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs` после `SetAlignment` добавить:

```csharp
    /// <summary>Вертикальное выравнивание ячейки таблицы: top (по умолчанию — атрибут снимается), middle, bottom.</summary>
    [RelayCommand]
    private void SetVerticalAlignment(string? token)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInATableCell2");
            return;
        }

        var value = token is null or "top" ? null : token;
        if (author.SetCellValign(value))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = Loc.T("Msg_VerticalAlignment") +
                TextFormatting.Valigns.First(a => a.Token == (value ?? "top")).Label.ToLowerInvariant() + ".";
        }
        else
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInATableCell2");
        }
    }
```

- [ ] **Step 8: Пункт меню ячейки**

В `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs` после блока `var align = ...` (заканчивается `};`, строки 265-273) вставить:

```csharp
        var valign = new MenuItem
        {
            Header = Loc.T("Author_Valign"),
            ItemsSource = TextFormatting.Valigns.Select(v => (Control)Item(v.Label, () =>
            {
                Surface.SetCellValign(v.Token);
                MenuStatus(Loc.T("Author_CellVerticalAlignment") + v.Label.ToLowerInvariant() + ".");
            })).ToList()
        };
```

и в списке `items` (строки ~296-298) заменить `align,` на:

```csharp
            align,
            valign,
```

- [ ] **Step 9: Пункт меню «Оформление»**

В `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs` после списка `align` (заканчивается `}).ToList();`, строки 119-126) вставить:

```csharp
        var cell = node is null ? null : TableCommands.CellOf(node);
        var valign = TextFormatting.Valigns.Select(v => (Control)new MenuItem
        {
            Header = v.Label,
            Command = ViewModel.Insert.SetVerticalAlignmentCommand,
            CommandParameter = v.Token,
            ToggleType = MenuItemToggleType.Radio,
            IsChecked = cell is { Name: "entry" } && (cell.GetAttribute("valign") ?? "top") == v.Token
        }).ToList();
```

и в `ItemsSource` заменить строку `new MenuItem { Header = Loc.T("Win_Alignment"), ItemsSource = align },` на две строки:

```csharp
                new MenuItem { Header = Loc.T("Win_Alignment"), ItemsSource = align },
                new MenuItem { Header = Loc.T("Win_Valign"), ItemsSource = valign, IsEnabled = cell is { Name: "entry" } },
```

- [ ] **Step 10: Отрисовка ячейки**

В `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs` добавить `using Avalonia.Layout;` (первый `using`-блок), затем заменить тело `BuildCell` (от `if (InlineContent.HasStructuralChildren(cellNode))` до конца метода) на:

```csharp
        if (InlineContent.HasStructuralChildren(cellNode))
        {
            // Ячейка из абзацев или со списком — вложенные блоки как в тексте топика.
            var container = BuildContainer(cellNode, 0, headerText: null, backgroundKey: null);
            container.VerticalAlignment = ValignOf(cellNode);
            border.Child = container;
            AttachSelection(border, cellNode);
            return border;
        }

        var editor = CreateEditor(InlineContent.FromNode(cellNode));
        editor.FontWeight = isHeader ? FontWeight.SemiBold : FontWeight.Normal;
        ApplyBlockFormat(editor, cellNode);
        // Серая (цветная у правок) пометка — и у ячейки: продукт, правка track changes, помеченные слова внутри.
        var content = AttributeNotesEnabled && AttributeNote(cellNode) is { } note
            ? WithAttributeNote(note, editor, NoteStatus(cellNode))
            : editor;
        content.VerticalAlignment = ValignOf(cellNode);
        border.Child = content;
        AttachSelection(border, cellNode);
        return border;
    }

    /// <summary>Вертикальное выравнивание содержимого ячейки CALS: @valign → Avalonia; по умолчанию — верх.</summary>
    private static VerticalAlignment ValignOf(DitaNode cellNode) => cellNode.GetAttribute("valign") switch
    {
        "middle" => VerticalAlignment.Center,
        "bottom" => VerticalAlignment.Bottom,
        _ => VerticalAlignment.Top
    };
```

- [ ] **Step 11: Строки локализации**

В **оба** файла `src/DitaStudio.Core/Resources/Strings.resx` и `Strings.ru.resx` добавить (русский / английский):

```xml
  <data name="Author_Valign" xml:space="preserve"><value>Вертикальное выравнивание</value></data>
  <data name="Author_CellVerticalAlignment" xml:space="preserve"><value>Вертикальное выравнивание ячеек: </value></data>
  <data name="Msg_CellVerticalAlignment" xml:space="preserve"><value>Вертикальное выравнивание ячеек</value></data>
  <data name="Msg_PutTheCursorInATableCell2" xml:space="preserve"><value>Поставьте курсор в ячейку таблицы.</value></data>
  <data name="Msg_VerticalAlignment" xml:space="preserve"><value>Вертикальное выравнивание: </value></data>
  <data name="Tip_ValignBottom" xml:space="preserve"><value>По нижнему краю</value></data>
  <data name="Tip_ValignMiddle" xml:space="preserve"><value>По центру</value></data>
  <data name="Tip_ValignTop" xml:space="preserve"><value>По верхнему краю</value></data>
  <data name="Win_Valign" xml:space="preserve"><value>Вертикальное выравнивание</value></data>
```

(в `Strings.resx` английские значения: "Vertical alignment", "Cell vertical alignment: ", "Cell vertical alignment", "Place the cursor in a table cell.", "Vertical alignment: ", "Bottom", "Middle", "Top".)

- [ ] **Step 12: Desktop-тест**

В `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs` добавить:

```csharp
    [AvaloniaFact]
    public void CellValign_WritesAttribute_AndCentersContent()
    {
        const string xml =
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry>Текст</entry></row></tbody></tgroup></table>" +
            "</conbody></concept>";
        var (window, author, document, undo) = Show(xml);
        var entry = document.Root.Descendants().First(n => n.Name == "entry");
        var editor = author.EditorFor(entry)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        Assert.True(author.Surface.SetCellValign("middle"));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("middle", entry.GetAttribute("valign"));
        Assert.Equal(VerticalAlignment.Center, author.EditorFor(entry)!.VerticalAlignment);
        Assert.Contains("Вертикальное выравнивание ячеек", undo);
        window.Close();
    }
```

(добавить `using Avalonia.Layout;` в этот тестовый файл, если `VerticalAlignment` ещё не виден.)

- [ ] **Step 13: Запустить тесты и сборку**

Run: `dotnet test tests/DitaStudio.Tests --filter "ValignTests"` и `dotnet test tests/DitaStudio.Desktop.Tests --filter "CellValign_WritesAttribute_AndCentersContent"`
Expected: PASS.

- [ ] **Step 14: Commit**

```bash
git add src/DitaStudio.Core/Editing/TableRanges.cs src/DitaStudio.Core/Publishing/TextFormatting.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Tests/TableRangeChecks.cs tests/DitaStudio.Tests/CoreTests.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat(author): вертикальное выравнивание ячеек таблиц (@valign)"
```

---

### Task 4: Модель «Параметров абзаца» в ядре (классы @outputclass + CSS)

**Files:**
- Create: `src/DitaStudio.Core/Publishing/ParagraphFormatting.cs`
- Modify: `src/DitaStudio.Core/Publishing/TextFormatting.cs:120-121` (CustomClassCss)
- Test: `tests/DitaStudio.Tests/FeedbackChecks.cs` (новые проверки) + `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Produces:
  - `class DitaStudio.Core.Publishing.ParagraphFormatting`:
    - константы `IndentLeftPrefix`, `IndentRightPrefix`, `FirstLinePrefix`, `SpaceBeforePrefix`, `SpaceAfterPrefix`, `LineHeightPrefix`
    - `double? IndentLeftOf(DitaNode)`, `IndentRightOf`, `FirstLineOf`, `SpaceBeforeOf`, `SpaceAfterOf`, `LineHeightOf`
    - `string MakeToken(string prefix, double value)`
    - `string? ClassCss(string token)`
  - `TextFormatting.CustomClassCss` теперь также возвращает CSS для этих префиксов.

- [ ] **Step 1: Ядерные проверки**

В `tests/DitaStudio.Tests/FeedbackChecks.cs` добавить:

```csharp
internal static void ParagraphFormattingTests()
{
    Section("ParagraphFormatting: токены и CSS");

    var p = DitaNode.Element("p");
    TextFormatting.SetToken(p, ParagraphFormatting.IndentLeftPrefix, ParagraphFormatting.MakeToken(ParagraphFormatting.IndentLeftPrefix, 20));
    TextFormatting.SetToken(p, ParagraphFormatting.LineHeightPrefix, ParagraphFormatting.MakeToken(ParagraphFormatting.LineHeightPrefix, 1.5));

    Check(ParagraphFormatting.IndentLeftOf(p) == 20, "IndentLeftOf читает 20pt");
    Check(ParagraphFormatting.LineHeightOf(p) is { } lh && Math.Abs(lh - 1.5) < 0.001, "LineHeightOf читает 1.5");
    Check(ParagraphFormatting.IndentRightOf(p) is null, "не заданный отступ справа — null");

    Check(ParagraphFormatting.ClassCss("indent-left-20") == "margin-left: 20pt", "CSS отступа слева");
    Check(ParagraphFormatting.ClassCss("space-after-6") == "margin-bottom: 6pt", "CSS интервала после");
    Check(ParagraphFormatting.ClassCss("first-line-12") == "text-indent: 12pt", "CSS первой строки");
    Check(ParagraphFormatting.ClassCss("line-height-1_5") == "line-height: 1.5", "CSS межстрочного");
    Check(ParagraphFormatting.ClassCss("size-13_5") is null, "чужой префикс — null");

    // Через TextFormatting.CustomClassCss (путь HTML/DOCX)
    Check(TextFormatting.CustomClassCss("indent-left-20") == "margin-left: 20pt", "CustomClassCss отдаёт CSS отступа");
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` добавить `[Fact]`:

```csharp
    [Fact] public void ParagraphFormattingTests() => CoreChecks.ParagraphFormattingTests();
```

- [ ] **Step 2: Запустить — упадёт**

Run: `dotnet test tests/DitaStudio.Tests --filter "ParagraphFormattingTests"`
Expected: FAIL (нет `ParagraphFormatting`).

- [ ] **Step 3: Создать ParagraphFormatting.cs**

```csharp
using System.Globalization;
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Publishing;

/// <summary>
/// Параметры абзаца без своих атрибутов DITA: отступы, интервалы и межстрочный интервал пишутся
/// классами <c>@outputclass</c> (indent-left-…, space-after-…, line-height-…) так же, как
/// выравнивание и размер шрифта в <see cref="TextFormatting"/>. Значения — пункты (pt), десятичная
/// точка в имени класса — подчёркивание; межстрочный — множитель. CSS генерируется на лету через
/// <see cref="TextFormatting.CustomClassCss"/>.
/// </summary>
public static class ParagraphFormatting
{
    public const string IndentLeftPrefix = "indent-left-";
    public const string IndentRightPrefix = "indent-right-";
    public const string FirstLinePrefix = "first-line-";
    public const string SpaceBeforePrefix = "space-before-";
    public const string SpaceAfterPrefix = "space-after-";
    public const string LineHeightPrefix = "line-height-";

    /// <summary>Число из класса вида «prefix13_5» (pt или множитель); null — это не наш класс.</summary>
    private static double? Parse(string token, string prefix)
    {
        if (!token.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        return double.TryParse(token[prefix.Length..].Replace('_', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static double? Of(DitaNode node, string prefix) =>
        TextFormatting.Token(node, prefix) is { } token ? Parse(token, prefix) : null;

    public static double? IndentLeftOf(DitaNode node) => Of(node, IndentLeftPrefix);
    public static double? IndentRightOf(DitaNode node) => Of(node, IndentRightPrefix);
    public static double? FirstLineOf(DitaNode node) => Of(node, FirstLinePrefix);
    public static double? SpaceBeforeOf(DitaNode node) => Of(node, SpaceBeforePrefix);
    public static double? SpaceAfterOf(DitaNode node) => Of(node, SpaceAfterPrefix);
    public static double? LineHeightOf(DitaNode node) => Of(node, LineHeightPrefix);

    /// <summary>Имя класса для значения: decimal-точка заменяется на «_» (в имени класса точка = разделитель).</summary>
    public static string MakeToken(string prefix, double value) =>
        prefix + value.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', '_');

    /// <summary>CSS-правило для класса этой группы; null — класс не из групп параметров абзаца.</summary>
    public static string? ClassCss(string token)
    {
        if (Parse(token, IndentLeftPrefix) is { } v) return $"margin-left: {Css(v)}pt";
        if (Parse(token, IndentRightPrefix) is { } v) return $"margin-right: {Css(v)}pt";
        if (Parse(token, FirstLinePrefix) is { } v) return $"text-indent: {Css(v)}pt";
        if (Parse(token, SpaceBeforePrefix) is { } v) return $"margin-top: {Css(v)}pt";
        if (Parse(token, SpaceAfterPrefix) is { } v) return $"margin-bottom: {Css(v)}pt";
        if (Parse(token, LineHeightPrefix) is { } v) return $"line-height: {Css(v)}";
        return null;
    }

    private static string Css(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
```

- [ ] **Step 4: Подключить к CustomClassCss**

В `src/DitaStudio.Core/Publishing/TextFormatting.cs` заменить:

```csharp
    public static string? CustomClassCss(string token) => CustomSizeCss(token) ?? CustomMarkCss(token);
```

на:

```csharp
    public static string? CustomClassCss(string token) =>
        CustomSizeCss(token) ?? CustomMarkCss(token) ?? ParagraphFormatting.ClassCss(token);
```

- [ ] **Step 5: Запустить — пройдёт**

Run: `dotnet test tests/DitaStudio.Tests --filter "ParagraphFormattingTests"`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/DitaStudio.Core/Publishing/ParagraphFormatting.cs src/DitaStudio.Core/Publishing/TextFormatting.cs tests/DitaStudio.Tests/FeedbackChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(core): параметры абзаца — классы outputclass и CSS"
```

---

### Task 5: Диалог «Параметры абзаца» и команда

**Files:**
- Modify: `src/DitaStudio.Presentation/Services/DialogModels.cs` (ParagraphSettings)
- Modify: `src/DitaStudio.Presentation/Services/IDialogService.cs` (метод)
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs` (SetBlockFormats)
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs` (SetBlockFormats)
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs` (ParagraphSettings command)
- Create: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Paragraph.cs`
- Modify: `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs` (пункт меню)
- Modify: `src/DitaStudio.Core/Resources/Strings.resx` и `Strings.ru.resx`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs` (или `InsertViewModelTests`)

**Interfaces:**
- Consumes: `ParagraphFormatting.*`, `TextFormatting.*` (Task 4).
- Produces:
  - `sealed record ParagraphSettings(string? Alignment, double? IndentLeftPt, double? IndentRightPt, double? FirstLinePt, double? SpaceBeforePt, double? SpaceAfterPt, double? LineHeight)`
  - `Task<ParagraphSettings?> IDialogService.ParagraphSettingsAsync(ParagraphSettings current)`
  - `bool IAuthorSurface.SetBlockFormats(IReadOnlyList<(string Prefix, string? Token)> groups)`
  - `InsertViewModel.ParagraphSettingsCommand`

- [ ] **Step 1: Модель результата диалога**

В `src/DitaStudio.Presentation/Services/DialogModels.cs` добавить:

```csharp
/// <summary>Параметры абзаца: null-поля = «не задано» (значение снимается). Выравнивание — токен align-…, остальные — в pt, межстрочный — множитель.</summary>
public sealed record ParagraphSettings(
    string? Alignment,
    double? IndentLeftPt,
    double? IndentRightPt,
    double? FirstLinePt,
    double? SpaceBeforePt,
    double? SpaceAfterPt,
    double? LineHeight);
```

- [ ] **Step 2: Метод диалога**

В `src/DitaStudio.Presentation/Services/IDialogService.cs` после `DocxLayoutSettingsAsync` добавить:

```csharp
    /// <summary>Диалог «Параметры абзаца»: выравнивание, отступы, интервалы, межстрочный; null — отмена.</summary>
    Task<ParagraphSettings?> ParagraphSettingsAsync(ParagraphSettings current);
```

- [ ] **Step 3: SetBlockFormats (одно действие, один шаг отмены)**

В `src/DitaStudio.Presentation/Services/IDocumentView.cs` после `SetCurrentBlockFormat` добавить:

```csharp
    /// <summary>Ставит несколько групп оформления блока за одну операцию (null-токен снимает группу). false — блока нет.</summary>
    bool SetBlockFormats(IReadOnlyList<(string Prefix, string? Token)> groups) => false;
```

В `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs` после `SetCellValign` добавить:

```csharp
    public bool SetBlockFormats(IReadOnlyList<(string Prefix, string? Token)> groups)
    {
        if (Document is null || CurrentNode is null)
        {
            return false;
        }

        var node = CurrentNode;
        FlushPendingEdits();
        BeforeStructuralEdit(Loc.T("Msg_ParagraphSettings"));
        foreach (var (prefix, token) in groups)
        {
            if (prefix == TextFormatting.AlignPrefix && node.Name == "entry")
            {
                // Выравнивание ячейки CALS — стандартным @align, а не классом.
                var value = TextFormatting.Alignments.FirstOrDefault(a => a.Token == token).Css;
                if (value is null)
                {
                    node.RemoveAttribute("align");
                }
                else
                {
                    node.SetAttribute("align", value);
                }

                TextFormatting.SetToken(node, prefix, null);
            }
            else
            {
                TextFormatting.SetToken(node, prefix, token);
            }
        }

        Changed(FirstEditable(node), node.Parent, node);
        return true;
    }
```

- [ ] **Step 4: Команда VM**

В `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs` после `SetVerticalAlignment` добавить:

```csharp
    /// <summary>Диалог «Параметры абзаца»: читает текущие значения блока, применяет выбранные одной операцией.</summary>
    [RelayCommand]
    private async Task ParagraphSettings()
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is not { } node)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph5");
            return;
        }

        var current = new ParagraphSettings(
            TextFormatting.AlignmentOf(node) is { } css ? TextFormatting.Alignments.First(a => a.Css == css).Token : null,
            ParagraphFormatting.IndentLeftOf(node),
            ParagraphFormatting.IndentRightOf(node),
            ParagraphFormatting.FirstLineOf(node),
            ParagraphFormatting.SpaceBeforeOf(node),
            ParagraphFormatting.SpaceAfterOf(node),
            ParagraphFormatting.LineHeightOf(node));

        var result = await _ui.Dialogs.ParagraphSettingsAsync(current);
        if (result is null)
        {
            return;
        }

        var groups = new List<(string, string?)>
        {
            (TextFormatting.AlignPrefix, result.Alignment is null or "align-left" ? null : result.Alignment),
            (ParagraphFormatting.IndentLeftPrefix, result.IndentLeftPt is { } v ? ParagraphFormatting.MakeToken(ParagraphFormatting.IndentLeftPrefix, v) : null),
            (ParagraphFormatting.IndentRightPrefix, result.IndentRightPt is { } v ? ParagraphFormatting.MakeToken(ParagraphFormatting.IndentRightPrefix, v) : null),
            (ParagraphFormatting.FirstLinePrefix, result.FirstLinePt is { } v ? ParagraphFormatting.MakeToken(ParagraphFormatting.FirstLinePrefix, v) : null),
            (ParagraphFormatting.SpaceBeforePrefix, result.SpaceBeforePt is { } v ? ParagraphFormatting.MakeToken(ParagraphFormatting.SpaceBeforePrefix, v) : null),
            (ParagraphFormatting.SpaceAfterPrefix, result.SpaceAfterPt is { } v ? ParagraphFormatting.MakeToken(ParagraphFormatting.SpaceAfterPrefix, v) : null),
            (ParagraphFormatting.LineHeightPrefix, result.LineHeight is { } v ? ParagraphFormatting.MakeToken(ParagraphFormatting.LineHeightPrefix, v) : null)
        };

        if (author.SetBlockFormats(groups))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = Loc.T("Msg_ParagraphSettingsApplied");
        }
    }
```

- [ ] **Step 5: Диалог Avalonia**

Создать `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Paragraph.cs`:

```csharp
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using DitaStudio.Presentation.Services;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Services;

// Диалог «Параметры абзаца»: выравнивание, отступы, интервалы, межстрочный.
public sealed partial class AvaloniaDialogService
{
    public async Task<ParagraphSettings?> ParagraphSettingsAsync(ParagraphSettings current)
    {
        var owner = _owner();
        if (owner is null)
        {
            return null;
        }

        // Выравнивание — радио-кнопки; токен запоминаем рядом с кнопкой.
        var alignOptions = DitaStudio.Core.Publishing.TextFormatting.Alignments
            .Select(a => (a.Token, Radio: new RadioButton
            {
                Content = a.Label,
                GroupName = "paragraph-align",
                IsChecked = a.Token == (current.Alignment ?? "align-left")
            }))
            .ToList();
        var alignButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var option in alignOptions)
        {
            alignButtons.Children.Add(option.Radio);
        }

        var indentLeft = Input(current.IndentLeftPt);
        var indentRight = Input(current.IndentRightPt);
        var firstLine = Input(current.FirstLinePt);
        var spaceBefore = Input(current.SpaceBeforePt);
        var spaceAfter = Input(current.SpaceAfterPt);
        var lineHeight = Input(current.LineHeight);

        var root = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(14) };
        root.Children.Add(Label(Loc.T("Dlg_Alignment")));
        root.Children.Add(alignButtons);
        root.Children.Add(Label(Loc.T("Dlg_Indent")));
        root.Children.Add(Field(Loc.T("Dlg_IndentLeft"), indentLeft));
        root.Children.Add(Field(Loc.T("Dlg_IndentRight"), indentRight));
        root.Children.Add(Field(Loc.T("Dlg_FirstLine"), firstLine));
        root.Children.Add(Label(Loc.T("Dlg_Spacing")));
        root.Children.Add(Field(Loc.T("Dlg_SpacingBefore"), spaceBefore));
        root.Children.Add(Field(Loc.T("Dlg_SpacingAfter"), spaceAfter));
        root.Children.Add(Label(Loc.T("Dlg_LineSpacing")));
        root.Children.Add(lineHeight);

        ParagraphSettings? result = null;
        var window = Shell(Loc.T("Dlg_Paragraph"), root, width: 440);
        var ok = new Button { Content = Loc.T("Dlg_OK"), Padding = new Avalonia.Thickness(18, 5, 18, 5), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) =>
        {
            var alignToken = alignOptions.First(o => o.Radio.IsChecked == true).Token;
            result = new ParagraphSettings(
                alignToken,
                Parse(indentLeft.Text, 0, 600),
                Parse(indentRight.Text, 0, 600),
                Parse(firstLine.Text, 0, 600),
                Parse(spaceBefore.Text, 0, 600),
                Parse(spaceAfter.Text, 0, 600),
                Parse(lineHeight.Text, 0.5, 5));
            window.Close(true);
        };
        var cancel = new Button { Content = Loc.T("Dlg_Cancel"), Padding = new Avalonia.Thickness(18, 5, 18, 5), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        cancel.Click += (_, _) => window.Close(false);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        return await ShowAsync(window) ? result : null;
    }

    private static StackPanel Field(string label, TextBox box)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Avalonia.Thickness(0, 2, 0, 2) };
        panel.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center });
        box.Width = 90;
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock { Text = Loc.T("Dlg_Pt"), VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(6, 0, 0, 0) });
        return panel;
    }

    private static TextBox Input(double? value) =>
        new() { Text = value?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty, Padding = new Avalonia.Thickness(4, 3, 4, 3) };

    private static double? Parse(string text, double min, double max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : null;
    }
}
```

> Примечание для исполнителя: `Input`, `Field`, `Parse` — вспомогательные методы из шага ниже (в этом же файле). Радио-кнопки выравнивания используют существующие подписи `Tip_AlignLeft/…` через `TextFormatting.Alignments`.

- [ ] **Step 6: Пункт меню**

В `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs` в `BuildFormatMenu`, в список `ItemsSource` (после пункта `Win_Valign` или перед `Win_FontSize`) добавить:

```csharp
                new MenuItem
                {
                    Header = Loc.T("Menu_ParagraphSettings"),
                    Command = ViewModel.Insert.ParagraphSettingsCommand,
                    IsEnabled = node is not null
                },
```

- [ ] **Step 7: Локализация**

В оба resx добавить (рус./англ.):

```xml
  <data name="Dlg_Alignment" xml:space="preserve"><value>Выравнивание</value></data>
  <data name="Dlg_FirstLine" xml:space="preserve"><value>Первой строки</value></data>
  <data name="Dlg_Indent" xml:space="preserve"><value>Отступ</value></data>
  <data name="Dlg_IndentLeft" xml:space="preserve"><value>Слева</value></data>
  <data name="Dlg_IndentRight" xml:space="preserve"><value>Справа</value></data>
  <data name="Dlg_LineSpacing" xml:space="preserve"><value>Межстрочный</value></data>
  <data name="Dlg_Paragraph" xml:space="preserve"><value>Параметры абзаца</value></data>
  <data name="Dlg_Pt" xml:space="preserve"><value>пт</value></data>
  <data name="Dlg_Spacing" xml:space="preserve"><value>Интервал</value></data>
  <data name="Dlg_SpacingAfter" xml:space="preserve"><value>После</value></data>
  <data name="Dlg_SpacingBefore" xml:space="preserve"><value>Перед</value></data>
  <data name="Menu_ParagraphSettings" xml:space="preserve"><value>Параметры абзаца…</value></data>
  <data name="Msg_ParagraphSettings" xml:space="preserve"><value>Параметры абзаца</value></data>
  <data name="Msg_ParagraphSettingsApplied" xml:space="preserve"><value>Параметры абзаца применены.</value></data>
  <data name="Msg_PutTheCursorInAParagraph5" xml:space="preserve"><value>Поставьте курсор в абзац.</value></data>
```

(англ.: "Alignment", "First line", "Indent", "Left", "Right", "Line spacing", "Paragraph", "pt", "Spacing", "After", "Before", "Paragraph settings…", "Paragraph settings", "Paragraph settings applied.", "Place the cursor in a paragraph.")

- [ ] **Step 8: Desktop-тест команды**

В `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs` (или отдельном файле) — проверка, что `SetBlockFormats` применяет группы к `p` за один шаг отмены:

```csharp
    [AvaloniaFact]
    public void SetBlockFormats_AppliesIndentAndSpacing_AsOneUndoStep()
    {
        var (window, author, document, undo) = Show();
        var first = Paragraphs(document)[0];
        Focus(window, author, first, 0);

        Assert.True(author.Surface.SetBlockFormats(new[]
        {
            (DitaStudio.Core.Publishing.ParagraphFormatting.IndentLeftPrefix, "indent-left-20"),
            (DitaStudio.Core.Publishing.ParagraphFormatting.SpaceAfterPrefix, "space-after-6")
        }));

        Assert.Equal("indent-left-20 space-after-6", first.GetAttribute("outputclass"));
        Assert.Single(undo);
        window.Close();
    }
```

- [ ] **Step 9: Запустить тесты и сборку**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "SetBlockFormats_AppliesIndentAndSpacing_AsOneUndoStep"`
Expected: PASS.

- [ ] **Step 10: Commit**

```bash
git add src/DitaStudio.Presentation/Services/DialogModels.cs src/DitaStudio.Presentation/Services/IDialogService.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.Text.cs src/DitaStudio.Desktop/Services/AvaloniaDialogService.Paragraph.cs src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat(author): диалог «Параметры абзаца»"
```

---

### Task 6: Картинка в ячейке таблицы

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/ResizableImage.cs` (глобальный потолок перетаскивания + признак роста)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.SpecialBlocks.cs` (BuildImageBlock, ResizeImage, GrowCellColumn)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs:457-459` (ChipFactory)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs` (BuildCell — одинокая картинка)
- Test: `tests/DitaStudio.Desktop.Tests/ImageResizeAnywhereTests.cs` + `AuthorViewTests.cs`

**Interfaces:**
- Consumes: `TableCommands.CellOf/TableOf`, `CellGrid`, `TableLayout.CalsFractions/SetCalsWidths`, `FindBlockBorder`.
- Produces: `AuthorView.GrowCellColumn(DitaNode image, double width)` (private), `ResizableImage` с параметром `growBeyondContainer`.

- [ ] **Step 1: Параметр роста у ResizableImage**

В `src/DitaStudio.Desktop/Authoring/ResizableImage.cs` сделать три правки.

**1a.** В объявлении полей класса добавить константу `Largest` и поле `_growBeyondContainer`:

```csharp
public sealed class ResizableImage : Panel
{
    private const double Smallest = 16;
    private const double Largest = 4000;
    private readonly Image _image;
    private readonly Border _thumb;
    private readonly Action<double> _resized;
    private readonly bool _growBeyondContainer;
    private readonly double _aspect;
    private Point? _dragStart;
    private double _startWidth;
```

**1b.** Сигнатуру конструктора дополнить параметром, а в его тело сразу после `_resized = resized;` добавить присваивание:

```csharp
    public ResizableImage(Bitmap bitmap, double? width, double maxWidth, double maxHeight, Action<double> resized, bool growBeyondContainer = false)
    {
        _resized = resized;
        _growBeyondContainer = growBeyondContainer;
```

(остальное тело конструктора — `var natural = bitmap.Size;` и дальше — не меняется.)

**1c.** В `OnThumbMoved` заменить clamp:

```csharp
        var delta = e.GetPosition(this) - start;
        var limit = _growBeyondContainer ? Largest : Math.Max(Smallest, AvailableWidth());
        _image.Width = Math.Clamp(_startWidth + Math.Max(delta.X, delta.Y / Math.Max(_aspect, 0.01)), Smallest, limit);
        UpdateTip();
        e.Handled = true;
```

и в `ResizeTo` заменить `4000` на `Largest`.

- [ ] **Step 2: Передавать признак роста**

В `src/DitaStudio.Desktop/Authoring/AuthorView.SpecialBlocks.cs` в `BuildImageBlock` заменить создание `ResizableImage`:

```csharp
            var picture = new ResizableImage(bitmap,
                ResizableImage.WidthFromAttributes(node.GetAttribute("width"), node.GetAttribute("height"), bitmap),
                520, 260, width => ResizeImage(node, width, null), growBeyondContainer: TableCommands.CellOf(node) is not null)
```

В `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs` в `ChipFactory` (строки 457-459):

```csharp
        editor.ChipFactory = chip => chip.Name == "image" && TryLoadImage(chip) is { } bitmap
            ? new ResizableImage(bitmap, ResizableImage.WidthFromAttributes(chip.GetAttribute("width"), chip.GetAttribute("height"), bitmap),
                480, 240, width => ResizeImage(chip, width, editor), growBeyondContainer: TableCommands.CellOf(chip) is not null)
            : null;
```

Добавить `using DitaStudio.Core.Editing;` в **оба** файла `AuthorView.SpecialBlocks.cs` и `AuthorView.Building.cs` (там используется `TableCommands`, а в этих partial-файлах такого using пока нет).

- [ ] **Step 3: Рост столбца в ResizeImage**

В `src/DitaStudio.Desktop/Authoring/AuthorView.SpecialBlocks.cs` заменить `ResizeImage`:

```csharp
    /// <summary>Размер картинки мышью: @width в px, @height снимается — пропорции сохраняются. В ячейке столбец растягивается под картинку.</summary>
    private void ResizeImage(DitaNode image, double width, BlockEditor? editor)
    {
        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_ImageSize"));
        image.SetAttribute("width", width.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "px");
        image.RemoveAttribute("height");
        GrowCellColumn(image, width);
        Modified();
        editor?.TextArea.TextView.Redraw();
    }

    /// <summary>Если картинка стала шире своей ячейки CALS — увеличивает долю столбца (colwidth) под новую ширину.</summary>
    private void GrowCellColumn(DitaNode image, double width)
    {
        var cell = TableCommands.CellOf(image);
        if (cell is not { Name: "entry" })
        {
            return;
        }

        var cellWidth = FindBlockBorder(cell)?.Bounds.Width ?? 0;
        if (cellWidth <= 0 || width <= cellWidth)
        {
            return;
        }

        var grid = CellGrid.Of(cell.Closest("tgroup")!) ?? CellGrid.Of(TableCommands.TableOf(cell)!);
        if (grid?.CellOf(cell) is not { } gridCell)
        {
            return;
        }

        var fractions = TableLayout.CalsFractions(grid.Tgroup) ?? Enumerable.Repeat(1.0 / grid.Columns, grid.Columns).ToArray();
        fractions[gridCell.Col] *= width / cellWidth;
        var total = fractions.Sum();
        for (var i = 0; i < fractions.Length; i++)
        {
            fractions[i] /= total;
        }

        TableLayout.SetCalsWidths(grid.Tgroup, fractions);
    }
```

- [ ] **Step 4: Одинокая картинка в ячейке — пустые строки над/под**

В `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs` в `BuildCell`, перед веткой `if (InlineContent.HasStructuralChildren(cellNode))` вставить:

```csharp
        if (IsLoneImageCell(cellNode))
        {
            var image = cellNode.Children[0];
            var stack = new StackPanel();
            stack.Children.Add(BuildTextBlockRow(cellNode, InlineContent.Segment(cellNode, null, image)));
            stack.Children.Add(BuildImageBlock(image));
            stack.Children.Add(BuildTextBlockRow(cellNode, InlineContent.Segment(cellNode, image, null)));
            stack.VerticalAlignment = ValignOf(cellNode);
            border.Child = stack;
            AttachSelection(border, cellNode);
            return border;
        }
```

и в конец файла (после `ValignOf`) добавить:

```csharp
    /// <summary>Содержимое ячейки — ровно одна картинка в строке (без текста): нужны пустые строки над/под ней.</summary>
    private static bool IsLoneImageCell(DitaNode cellNode) =>
        cellNode.Children.Count == 1 && cellNode.Children[0] is { Kind: NodeKind.Element, Name: "image" };
```

- [ ] **Step 5: Desktop-тесты**

В `tests/DitaStudio.Desktop.Tests/ImageResizeAnywhereTests.cs` добавить тест роста столбца:

```csharp
    [AvaloniaFact]
    public void ImageInCell_ResizedWider_GrowsColumnWidth()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJ0lEQVR4nGM8oaHBMBCAaUBsHbV41OJRi0ctHrV41OJRi0ctHhAAABx5AUDfR9jWAAAAAElFTkSuQmCC";
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioImageCellTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(png));
        var path = Path.Combine(dir, "topic.dita");
        File.WriteAllText(path, "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"1*\"/>" +
            "<tbody><row><entry><image href=\"pic.png\" width=\"20px\"/></entry><entry>справа</entry></row></tbody></tgroup></table>" +
            "</conbody></concept>");
        var document = DitaDocument.Load(path);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picture = author.GetVisualDescendants().OfType<ResizableImage>().Single();
        var image = document.Root.Descendants().First(n => n.Name == "image");

        // 800 px шире первого столбца таблицы (~половина окна) — столбец должен вырасти.
        picture.ResizeTo(800);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("800px", image.GetAttribute("width"));
        var colspecs = document.Root.Descendants().Where(n => n.Name == "colspec").ToList();
        var first = double.Parse(colspecs[0].GetAttribute("colwidth")!.TrimEnd('*'), System.Globalization.CultureInfo.InvariantCulture);
        var second = double.Parse(colspecs[1].GetAttribute("colwidth")!.TrimEnd('*'), System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(first > second, "первый столбец (с картинкой) стал шире второго");
        window.Close();
    }
```

> Примечание: тест не трогает приватный `FindBlockBorder` — рост проверяется по переписанным `colwidth` (`TableLayout.SetCalsWidths`).

В `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs` добавить тест пустых строк:

```csharp
    [AvaloniaFact]
    public void CellWithLoneImage_HasEditorsAboveAndBelow()
    {
        const string xml =
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry><image href=\"missing.png\"/></entry></row></tbody></tgroup></table>" +
            "</conbody></concept>";
        var (window, author, document, _) = Show(xml);
        var entry = document.Root.Descendants().First(n => n.Name == "entry");

        // В ячейке с одной картинкой — три редактора: пустой сверху, картинка, пустой снизу (редакторы текста над и под картинкой).
        Assert.Equal(2, author.Editors.Count(e => ReferenceEquals(e.Node, entry)));
        window.Close();
    }
```

- [ ] **Step 6: Запустить тесты и сборку**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "ImageInCell_ResizedWider_GrowsColumnWidth|CellWithLoneImage_HasEditorsAboveAndBelow"`
Expected: PASS (при необходимости уточнить счётчики/доступ по факту — это и есть TDD-проверка поведения).

- [ ] **Step 7: Commit**

```bash
git add src/DitaStudio.Desktop/Authoring/ResizableImage.cs src/DitaStudio.Desktop/Authoring/AuthorView.SpecialBlocks.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs tests/DitaStudio.Desktop.Tests/ImageResizeAnywhereTests.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat(author): картинка в ячейке — курсор над/под, снятие ограничений и рост столбца"
```

---

## Финальная проверка всего

Run: `dotnet build DitaStudio.sln -c Debug`
Run: `dotnet test tests/DitaStudio.Tests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests`
Expected: сборка и все тесты зелёные.

Ручная проверка на `samples/GuideSample`:
1. Таблица → правая кнопка в ячейке → «Вертикальное выравнивание → По центру»; текст встаёт по центру ячейки, в предпросмотре (HTML/PDF/DOCX) — тоже.
2. «Оформление → Параметры абзаца…» → отступы/интервалы; предпросмотр DOCX показывает отступы/интервалы.
3. Ctrl+Shift+Пробел — слова склеены неразрывным пробелом (в исходном коде `&#160;`).
4. Картинка в ячейке: пустые строки над/под кликабельны; при растягивании шире ячейки растёт столбец.
5. Закрыть карту → кнопки «Добавить ключ»/«Изменить» на вкладке «Ключи» исчезают.
