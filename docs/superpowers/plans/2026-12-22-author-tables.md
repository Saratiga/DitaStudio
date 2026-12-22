# Таблицы «Автора»: выделение, ширины, обрезка, маркер и продукт — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** В «Авторе» выделенные колонки обеих таблиц можно выровнять по ширине, длинный текст не перекрывает соседнюю колонку, маркер применяется к тексту ячеек, а выделенная строка/ячейки получают один продукт на весь выделенный фрагмент.

**Architecture:** Выделение таблицы становится общим адресом для чистых операций Core: существующая CALS-сетка и новая сетка simpletable реализуют один интерфейс. Раскладка и назначение продукта меняют только модель DITA; Desktop восстанавливает выделение и перестраивает представление. Обрезка — локальная граница отрисовки ячейки, без замены редактора. Форматирование идёт через существующий общий inline-путь, а не через табличные копии.

**Tech Stack:** .NET 8, C#, Avalonia 11.3.22/AvaloniaEdit, xUnit, Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-author-clipboard-dictionary-tables-hints-design.md`, раздел «3. Таблицы в режиме „Автор“».

## Global Constraints

- Выравнивание меняет только доли выделенных колонок, сохраняет их сумму и не трогает остальные колонки, содержимое, объединения и оформление. Один шаг отмены; выделение восстанавливается.
- Обрезка — только представление «Автора». DITA, HTML, PDF и DOCX, высота строк по содержимому и редактор текста не заменяются.
- Маркер и фразовые стили используют штатные `ph/@outputclass` и существующие `b/i/u`; сначала воспроизводится падающим тестом настоящая причина.
- Продукт — стандартный `@product`. Для полной строки он ставится на структурный элемент строки, у всех потомков цели `product` снимается. Частичная строка — только выделенные ячейки. Остальные условные атрибуты и невыделенные элементы не меняются.
- Операции над CALS-структурой (объединение, вставка/удаление, границы) не распространяются на simpletable. Пользовательские команды и подсказки — на русском и английском в `Strings.resx`/`Strings.ru.resx`.

---

### Task 1: Общая сетка выделения для CALS и simpletable

**Files:**
- Modify: `src/DitaStudio.Core/Editing/CellGrid.cs` (интерфейс и реализация CALS)
- Create: `src/DitaStudio.Core/Editing/SimpleCellGrid.cs` (интерфейс-фабрика и сетка simpletable)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs` (`SelectWhole`)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs`, `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`, `Services/IDocumentView.cs` — тип диапазона и восстановление выделения
- Test: `tests/DitaStudio.Tests/TableRangeChecks.cs`; создать `tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs`

**Interfaces:**
- Produces: `interface ITableCellGrid` с `DitaNode Table { get; }`, `int Rows/Columns`, `IReadOnlyList<GridCell> Cells`, `GridCell? CellOf(DitaNode entry)`, `GridCell? At(int row,int col)`, `IReadOnlyList<GridCell> CellsIn(CellRange)`, `CellRange Expand(CellRange)`, `CellRange? RangeBetween(DitaNode,DitaNode)`, `CellRange WholeRow(int)`, `CellRange WholeColumn(int)`.
- `CellGrid : ITableCellGrid`; `SimpleCellGrid.Of(DitaNode)` и фабрика `TableCellGrid.Of(DitaNode node)` возвращает CALS-сетку либо простую.
- `AuthorView.SelectCellRange(DitaNode table, CellRange range, bool focus = false)` и `Surface.SelectCurrentRow/Column()` работают с обеими.

- [ ] **Step 1: Написать падающие проверки сетки simpletable.**

В `TableSelectionTests` и `TableRangeChecks`:
```csharp
var doc = DitaDocument.Parse(
    "<concept id=\"c\"><title>T</title><conbody><simpletable>" +
    "<sthead><stentry>H1</stentry><stentry>H2</stentry></sthead>" +
    "<strow><stentry>A</stentry><stentry>B</stentry></strow>" +
    "<strow><stentry>C</stentry><stentry>D</stentry></strow>" +
    "</simpletable></conbody></concept>");
var table = doc.Root.Descendants().Single(n => n.Name == "simpletable");
var grid = TableCellGrid.Of(table);
Check(grid is not null && grid.Rows == 3 && grid.Columns == 2, "simpletable имеет сетку 3×2");
Check(grid!.At(0, 0)?.Entry.InnerText == "H1" && grid.At(2, 1)?.Entry.InnerText == "D",
    "заголовок и тело занимают свои места");
Check(grid.CellsIn(new CellRange(1, 1, 0, 1)).Count == 2 && grid.WholeColumn(1) == new CellRange(0, 2, 1, 1),
    "диапазон и целый столбец simpletable считаются как у CALS");
```
Headless-проверка: окно с такой таблицей, `author.SelectCellRange(table, new CellRange(1, 1, 0, 1))`, `SelectedCells` не null, `SelectedCellEntries` — две `stentry`; `Surface.SelectCurrentColumn()` из курсора в `stentry` выделяет весь столбец; `SelectCurrentRow()` — строку. После `Deselect` подсветка снята. CALS-проверки `TableRangeTests` и `TablePasteTests` не изменились.

- [ ] **Step 2: Запустить и увидеть отсутствие фабрики/simpletable-сетки.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableRangeTests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableSelectionTests`

Expected: FAIL компиляции на `TableCellGrid`.

- [ ] **Step 3: Вынести интерфейс и реализовать simpletable.**

`SimpleCellGrid` строит строки в порядке: заголовок (`sthead`/`prophead`/`chhead`), затем `strow`/`property`/`chrow`. Для `<simpletable>` дочерние имена ячеек — `stentry`, для `properties` — `proptype/propvalue/propdesc`, для `choicetable` — `choption/chdesc`. `GridCell.RowNode` для заголовка — сам элемент заголовка (он хранит `stentry`), для тела — строка. `RowNode` может быть не строкой: команда продукта это учитывает. `ColSpan=RowSpan=1`; `CellsIn` не возвращает повторы; `Expand` возвращает тот же диапазон в пределах сетки; `RangeBetween` использует координаты ячеек; `WholeRow/Column` — как у CALS.

`CellGrid` реализует интерфейс без изменения расчёта. В `AuthorView.CellSelection.cs` замените `CellGrid.Of` только в коде выделения/типов на `TableCellGrid.Of`; в CALS-командах (`Merge`, `InsertRows`, `CalsBorders`) оставьте `CellGrid.Of`, чтобы они не включились для simpletable. `CalsCellOf` замените на проверку `TableCellGrid.Of(TableCommands.CellOf(node)?.Closest("table"))`/`CellOf(cell)`. `TryDragCells` проверяет, что старт и цель — ячейки одной таблицы, а не только `entry`. `BuildCellMenu` получает CALS-флаги отдельно; CALS-only пункты для simpletable `IsEnabled=false` или скрыты, а выделение строки/столбца и новые команды доступны. `ReselectCells` в `AuthorSurfaceBase` продолжает вызывать `SelectCellRange`/`ClearCellSelection`; `Surface.CellSelection` возвращает раскрытый диапазон той же таблицы.

- [ ] **Step 4: Прогнать старые и новые проверки, зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableRangeTests|FullyQualifiedName~CoreTests.TableBordersTests|FullyQualifiedName~CoreTests.ValignTests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableSelectionTests|FullyQualifiedName~TablePasteTests|FullyQualifiedName~ImageResizeAnywhereTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/CellGrid.cs src/DitaStudio.Core/Editing/SimpleCellGrid.cs src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/Services/IDocumentView.cs tests/DitaStudio.Tests/TableRangeChecks.cs tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs
git commit -m "refactor: share table cell selection between CALS and simpletable"
```

### Task 2: Равные доли выделенных колонок

**Files:**
- Create: `src/DitaStudio.Core/Editing/TableColumnLayoutOperations.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs` (команда), `AuthorSurfaceBase.cs`/`IDocumentView.cs` (контракт)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs` (пункт меню), `Core/Resources/Strings*.resx`
- Test: `tests/DitaStudio.Tests/TableRangeChecks.cs`; `tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs`

**Interfaces:**
- Consumes: `ICellGrid`, `TableLayout.CalsFractions/SimpleFractions/SetCalsWidths/SetSimpleWidths`.
- Produces: `TableColumnLayoutOperations.Equalize(DitaNode table, CellRange expandedRange)`; `bool CanEqualize(DitaNode table, CellRange expandedRange)`; `AuthorSurfaceBase.EqualizeSelectedColumns()`; `IDocumentView.EqualizeSelectedColumns()` по умолчанию `false`.

- [ ] **Step 1: Написать падающие проверки долей.**

```csharp
var doc = DitaDocument.Parse(
    "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"4\">" +
    "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
    "<colspec colname=\"c3\" colwidth=\"2*\"/><colspec colname=\"c4\" colwidth=\"4*\"/>" +
    "<tbody><row><entry>a</entry><entry>b</entry><entry>c</entry><entry>d</entry></row></tbody>" +
    "</tgroup></table></conbody></concept>");
var table = doc.Root.Descendants().Single(n => n.Name == "table");
Check(TableColumnLayoutOperations.CanEqualize(table, new CellRange(0, 0, 1, 2)), "две соседние колонки можно выровнять");
Check(TableColumnLayoutOperations.Equalize(table, new CellRange(0, 0, 1, 2)), "операция сообщила об изменении");
var widths = table.Descendants().Where(n => n.Name == "colspec").Select(n => n.GetAttribute("colwidth")!).ToArray();
Check(widths[0] == "10*" && widths[3] == "40*", "крайние невыделенные доли сохранили прежние 10% и 40%");
Check(Math.Abs(double.Parse(widths[1].TrimEnd('*'), CultureInfo.InvariantCulture) - 25) < 0.01 &&
      Math.Abs(double.Parse(widths[2].TrimEnd('*'), CultureInfo.InvariantCulture) - 25) < 0.01,
    "выделенные колонки получили равные доли внутри прежней суммы 50%");
```

Добавьте примеры: CALS без `colspec`; simpletable с `relcolwidth="1* 3* 4*"` и выделением колонок 0–1; выделение одной колонки — `CanEqualize=false`, `Equalize=false` и XML не изменился; объединённая ячейка на две колонки остаётся на месте и документ проходит валидатор; `colspec` созданы с уникальными именами. Decimal парсится с `CultureInfo.InvariantCulture`; сравнение весов — с допуском 0.01, потому что `TableLayout` записывает десятые.

- [ ] **Step 2: Запустить и убедиться, что тест падает.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableRangeTests`

Expected: `TableColumnLayoutOperations` не существует.

- [ ] **Step 3: Реализовать чистую операцию.**

`CanEqualize`: получить `TableCellGrid.Of(table)` (если null — false), раскрыть `expandedRange`, вернуть `Col1 > Col0`. `Equalize`:
1. определить `grid`, колонки `[Col0..Col1]`, число `n`; для CALS взять `grid.Tgroup`.
2. Исходные доли: `TableLayout.CalsFractions(tgroup)`/`TableLayout.SimpleFractions(table, grid.Columns)`, при `null` или неверной длине — массив `1d / grid.Columns` на каждую колонку.
3. Присвоить выбранным индексам среднее `sum / n` с сохранением невыбранных; повторно нормировать только если сумма всех весов отличается от 1 более чем на `1e-9` (не должно происходить).
4. Записать `SetCalsWidths` или `SetSimpleWidths`.
`TableLayout.SetCalsWidths` сам вызывает `EditCommands.EnsureColumnNames`; проверку допустимости документа делайте после записи в тесте, а не допускайте частичных изменений при невалидной таблице.

- [ ] **Step 4: Добавить команду и меню.**

В `AuthorSurfaceBase`:
```csharp
public bool EqualizeSelectedColumns()
{
    if (Document is null || CellSelection is not { } selected ||
        !TableColumnLayoutOperations.CanEqualize(selected.Table, selected.Range))
        return false;
    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Msg_EqualTableColumns"));
    TableColumnLayoutOperations.Equalize(selected.Table, selected.Range);
    Changed(FirstEditable(selected.Table), selected.Table.Parent, selected.Table);
    ReselectCells(selected.Table, selected.Range);
    return true;
}
```
`FirstEditable` для simpletable должен находить допустимую ячейку: расширьте существующий помощник именами `stentry`, `choption`, `chdesc`, `proptype`, `propvalue`, `propdesc`. В `BuildCellMenu` добавьте пункт `Item(Loc.T("Author_EqualColumnWidths"), ..., canEqualize)`, где `canEqualize = selection is not null && TableColumnLayoutOperations.CanEqualize(selection.Table, grid.Expand(range))`. После вызова показывайте статус. В ресурсы: «Выровнять колонки по ширине» / “Equalize column widths”; «Ширины выделенных колонок выровнены.» / “Selected columns now have equal widths.”; описание отмены `Msg_EqualTableColumns`.

Headless-тест: окно, таблица из Step 1, `SelectCellRange(table, new CellRange(0,0,1,2))`, вызвать пункт меню «Выровнять…» через `BuildCellMenu`; проверить `colwidth` в модели, `SelectedCells` тот же диапазон, один `BeforeStructuralEdit`; вызвать отмену через существующий механизм и убедиться, что XML совпал с исходным. Повторить для simpletable. Для выделения одной колонки пункт `IsEnabled=false`, прямой вызов возвращает false и XML не меняется.

- [ ] **Step 5: Прогнать и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableRangeTests|FullyQualifiedName~CoreTests.TableResizeTests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableSelectionTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/TableColumnLayoutOperations.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Tests/TableRangeChecks.cs tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs
git commit -m "feat: equalize widths of selected table columns"
```

### Task 3: Обрезка содержимого ячейки по её границе

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs` (`BuildCell`)
- Test: `tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs` (или новый `TableCellLayoutTests.cs`)

**Interfaces:**
- Consumes: `AuthorView.BuildCell` для CALS и simpletable, `BlockEditor`, `AuthorView.BuildContainer`.
- Produces: у каждой ячейки ограниченная область отрисовки; модель DITA не меняется.

- [ ] **Step 1: Написать падающую геометрическую проверку.**

Создайте таблицу CALS из двух равных колонок с `table` width через окно 640 px. В первой ячейке — `ОченьДлинноеСловоБезПробелов...` (не менее 80 букв), во второй — `Сосед`. После `Show` и `Layout` получите `Border` каждой ячейки (подъём по визуальным родителям от `author.EditorFor(entry)` до `Border`, который непосредственно содержит редактор/обёртку) и их координаты в окне. Проверьте:
```csharp
Assert.True(firstBorder.Bounds.Width < 380, "первая колонка не растянулась под длинное слово");
Assert.True(secondBorder.TranslatePoint(default, window)!.Value.X >=
            firstBorder.TranslatePoint(default, window)!.Value.X + firstBorder.Bounds.Width - 1,
            "вторая колонка начинается не левее границы первой");
Assert.True(Clipped(firstBorder), "область ячейки ограничивает отрисовку содержимого");
```
`Clipped` проверяет `ClipToBounds` на самой ячейке/обёртке содержимого либо наличие `Clip` с прямоугольником не больше `Bounds.Size`. Повторите для simpletable и для многоабзацной ячейки. Проверьте, что `EditorFor(entry)` всё ещё не null, фокус и ввод в него меняют текст, а после `FocusEditor` и нажатия End длинный текст доступен. После правки ширины колонок через существующий маршрут новая ширина также обрезает текст.

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableCellLayoutTests`

Expected: FAIL: границы соседней колонки сдвинуты или `Clip` отсутствует.

- [ ] **Step 2: Реализовать ограниченную область.**

В `BuildCell` для всех веток (обычный редактор, lone image, `BuildContainer`) оберните содержимое в общий `CellViewport` — небольшой элемент/класс в `AuthorView.Tables.cs` или отдельном `CellViewport.cs`: `ClipToBounds = true`, `HorizontalAlignment = Stretch`, тот же `VerticalAlignment`, что и у содержимого. Не ставьте `ClipToBounds` только на редактор: он рисует фразовые плашки и фон маркера вне собственных строк. Не заменяйте редактор `TextBlock` и не задавайте `TextWrapping`/`MaxWidth` тексту. Если `DesiredSize` редактора всё ещё увеличивает star-колонку, ограничьте меру содержимого шириной колонки: Grid должен получить `ColumnDefinition.MinWidth = 0`, а ячейка — `HorizontalAlignment=Stretch`; проверка неизменности `secondBorder.X` обязательна до перехода дальше.

Убедитесь, что `Clip` не обрезает ручки изменения ширины: `TableResizeHandles` живут в `Grid`, а не внутри `Border` ячейки. Всплывающие меню/подсказки — отдельные popup-окна. Фон заголовка рисуется на ячейке, поэтому границу задавайте по `Bounds`/padding, не по внешнему margin.

- [ ] **Step 3: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableCellLayoutTests|FullyQualifiedName~TablePasteTests|FullyQualifiedName~ImageResizeAnywhereTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs src/DitaStudio.Desktop/Authoring/CellViewport.cs tests/DitaStudio.Desktop.Tests/TableCellLayoutTests.cs
git commit -m "fix: clip cell content to its column in Author view"
```

### Task 4: Маркер и фразовые стили в тексте таблиц

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs` (`ApplyTextFormat`, маршрут `OnMouseSelectionFinished`, активный редактор)
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs` (`CommitFormatting`, `ApplyInlineClass`) — только если причина подтвердится здесь
- Test: `tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs`

**Interfaces:**
- Consumes: `AuthorSurfaceBase.ApplyTextFormat(TextFormatting.MarkPrefix, token)`, `AuthorView.StartMarkerPen/StopMarkerPen`, `BlockEditor.Select/TextArea.Selection`, `DitaCatalog`.
- Produces: выделенный текст в ячейке получает/снимает `ph/@outputclass="mark-…"` и `b/i/u` тем же путём, что обычный абзац.

- [ ] **Step 1: Воспроизвести дефект падающим тестом, не подменяя сценарий.**

Добавьте `[AvaloniaFact] MarkerAndBold_ApplyToTextInsideTables` с параметрами-таблицами:
- CALS-ячейка с простым inline-текстом;
- CALS-ячейка `entry > p > текст` (несколько абзацев);
- simpletable `stentry > p > текст`.

Для каждой: открыть окно, получить редактор нужного блока, поставить фокус, `editor.Select(2, 4)` (если текст в `p`, редактор ключуется именно `p`), вызвать `author.Surface.ApplyTextFormat(TextFormatting.MarkPrefix, "mark-yellow")`, затем `MarkPrefix, null`, и один раз `author.Surface.ToggleCurrentInline("b")`/эквивалентный публичный путь. После каждого изменения `Dispatcher.UIThread.RunJobs()` и проверять модель: у выделенного текста есть `ph` с `mark-yellow`, исходный текст и соседние ячейки не изменились; после снятия `mark-` нет; после перестройки (снять выделение/выбрать заново) маркер остаётся. Для кисти-маркера: `StartMarkerPen("mark-green")`, протяжка мышью внутри текста ячейки (точки считаются по `TextView.GetVisualPosition` как в `AuthorViewTests.MarkerPen_PaintsMouseSelection...`), после `MouseUp` и двух `RunJobs` в DITA есть `mark-green`.

Запустите `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~MarkerAndBold_ApplyToTextInsideTables` и зафиксируйте точное падение (какой вид ячейки/способ ввода не создал `ph`). Не ослабляйте проверку: для уже проходящих комбинаций оставьте их как регрессионную защиту.

- [ ] **Step 2: Исправить общий путь.**

Проследите от нажатия/окончания выделения до `ApplyTextFormat`: активный редактор должен быть тем `BlockEditor`, который владеет выделением, а `CurrentNode` — его `Node`; нельзя позволять `ClearCellSelection`/нажатию на ячейку обнулять его до вызова. Если `MouseSelectionFinished` приходит из ячейки, `OnMouseSelectionFinished(editor)` должен применять формат к этому `editor`, а не к `_activeEditor`/`CurrentNode` из другого блока. В `ApplyTextFormat` для выделения внутри одного `BlockEditor` не используйте ветку «контейнер без редактора» и не отказывайте только из-за того, что узел — `entry`/`stentry`. Внесите минимальную правку в `AuthorView`/`BlockEditor`; не создавайте `TableMarker` и не дублируйте `ApplyInlineClass`.

Проверьте три случая отдельно: (а) выделение и вызов из панели; (б) mouse-up в режиме кисти; (в) `entry > p`. Если падение вызвано тем, что `entry` является текстовым редактором и `BlockEditor.ApplyInlineClass` неверно считает `_content.Node`, исправьте `ExactWrapper/WrapNode` в `InlineContent` на фрагмент внутри ячейки, а не обходите таблицу. Сохраните все существующие `AuthorViewTests.MarkerPen_*`, `FormatToggleTests` зелёными.

- [ ] **Step 3: Проверить представление и публикацию.**

Тест после `ApplyTextFormat` проверяет визуальный слой: получить фрагменты `InlineContent`/`VisualLineElement` или отрисованный `ph` — достаточно существующего `InlineStyles.ApplyFormatting`; убедиться, что `MarkOf(ph)` возвращает ожидаемый `#FFFF00`; после повторного `Load`/перестройки редактора маркер всё ещё в модели. Core-проверка `HtmlRenderer`/`DocxStyleSheet` уже покрывает `mark-yellow`; добавьте мягкую проверку, что для `entry > p > ph.mark-yellow` HTML/DOCX сохраняют стиль (без нового правила).

- [ ] **Step 4: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~MarkerAndBold_ApplyToTextInsideTables|FullyQualifiedName~MarkerPen_PaintsMouseSelection|FullyQualifiedName~FormatToggleTests`
Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.MarkerTests|FullyQualifiedName~CoreTests.TableCssTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/Authoring/InlineStyles.cs src/DitaStudio.Presentation/Authoring/InlineContent.cs tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs
git commit -m "fix: apply marker and inline formatting inside table cells"
```

(В `git add` перечисляются только реально изменённые файлы этого шага; не добавляйте незатронутые.)

### Task 5: Назначение продукта выделенным строкам и ячейкам

**Files:**
- Create: `src/DitaStudio.Core/Editing/TableProductAssignment.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`/`IDocumentView.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs` (подменю «Продукт»)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs`, `AuthorView.AttributeNotes.cs` (видимая пометка строки)
- Test: `tests/DitaStudio.Tests/TableRangeChecks.cs`; `tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs`

**Interfaces:**
- Produces: `IReadOnlyList<DitaNode> TableProductAssignment.Targets(DitaNode table, CellRange range)`; `int TableProductAssignment.Assign(DitaNode table, CellRange range, string product)` — число целей; `AuthorSurfaceBase.AssignProductToSelectedCells(string product)`; `IDocumentView.AssignProductToSelectedCells(string product)` по умолчанию `false`.

- [ ] **Step 1: Добавить мягкие проверки целей и модели.**

```csharp
var doc = DitaDocument.Parse(
    "<concept id=\"c\"><title>T</title><conbody><table><tgroup cols=\"3\">" +
    "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
    "<row product=\"Бета\"><entry product=\"Гамма\">a<b product=\"Дельта\">b</b></entry><entry>c</entry><entry>d</entry></row>" +
    "<row><entry>e</entry><entry>f</entry><entry>g</entry></row></tbody></tgroup></table></conbody></concept>");
var table = doc.Root.Descendants().Single(n => n.Name == "table");
var grid = TableCellGrid.Of(table)!;
Check(TableProductAssignment.Targets(table, grid.WholeRow(0)).SequenceEqual(new[] { grid.At(0, 0)!.RowNode }),
    "полная строка — одна цель-row");
Check(TableProductAssignment.Assign(table, grid.WholeRow(0), "Альфа") == 1, "назначена одна цель");
var row = table.Descendants().First(n => n.Name == "row");
Check(row.GetAttribute("product") == "Альфа" && row.Descendants().All(n => n.GetAttribute("product") is null),
    "строка принадлежит только Альфа, у вложенных product снят");
Check(row.Descendants().Single(n => n.Name == "b").GetAttribute("product") is null &&
      row.GetAttribute("audience") is null, "остальные атрибуты не получили новых значений");
var second = grid.WholeRow(1);
Check(TableProductAssignment.Targets(table, second)[0].Name == "row" && row.GetAttribute("product") == "Альфа",
    "вторая строка не затронута");
```

Добавьте: выделение двух ячеек в одной строке — цели две `entry`, не `row`; выделение всего столбца — цели — все его ячейки, строка не получает продукт; простой заголовок simpletable — цели-ячейки; тело simpletable, выделенное целиком, — цель-строка (`strow`/`property`/`chrow`); объединённая ячейка, расширенная до всей строки, — цель-row; `audience`, `platform`, `props`, `otherprops`, `deliveryTarget`, `outputclass`, `id`, href и текст остаются; после операции документ валиден. Проверьте, что у невыделенной ячейки с прежним `product` значение сохранилось.

- [ ] **Step 2: Запустить и увидеть отсутствие класса.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableRangeTests`

Expected: FAIL компиляции.

- [ ] **Step 3: Реализовать цели и очистку.**

`Targets`: получить `grid`, раскрыть диапазон. Для каждой строки `r` из диапазона собрать ячейки `grid.CellsIn(new CellRange(r,r,range.Col0,range.Col1))`; если диапазон покрывает все колонки `0..grid.Columns-1`, все строки этой строки имеют один `RowNode` и его имя входит в `row/strow/property/chrow`, добавить `RowNode` один раз. Иначе добавить уникальные ячейки этой строки. Не смешивать `entry` и строку для одной строки. `Assign`: `foreach (var target in Targets(...)) { target.SetAttribute("product", product); foreach (var descendant in target.Descendants().Where(n=>n.Kind==NodeKind.Element)) descendant.RemoveAttribute("product"); }`; вернуть число целей. Пустое имя продукта — `ArgumentException` (UI его не передаёт).

- [ ] **Step 4: Подключить поверхность, меню и видимую пометку.**

В `AuthorSurfaceBase`:
```csharp
public bool AssignProductToSelectedCells(string product)
{
    if (Document is null || CellSelection is not { } selected || string.IsNullOrWhiteSpace(product)) return false;
    FlushPendingEdits();
    BeforeStructuralEdit(Loc.T("Msg_AssignProductToTableSelection"));
    var count = TableProductAssignment.Assign(selected.Table, selected.Range, product.Trim());
    if (count == 0) return false;
    Changed(FirstEditable(selected.Table), selected.Table.Parent, selected.Table);
    ReselectCells(selected.Table, selected.Range);
    return true;
}
```
Проверяйте `Targets` до `BeforeStructuralEdit`, чтобы отказ не насоздавал пустых снимков. В `BuildCellMenu` добавьте `MenuItem { Header = Loc.T("Author_Product"), ItemsSource = products.Select(p => Item(p.Name, () => { ... })).ToList(), IsEnabled = products.Count > 0 }`; продукты берутся из `Project?.Products` (если null — пусто). В `AuthorView.Tables.cs` для строки с собственным `product` на первой ячейке этой строки добавьте видимую пометку «product: … · строка» рядом с существующей пометкой; для простой ячейки оставьте `AttributeNoteParts(cellNode)`. Учитывайте, что `RowNode` заголовка simpletable — контейнер, а не строка: не рисуйте пометку строки для него. После `Assign` `Changed` перестраивает таблицу и `AttributeNotes` обновляются.

Тексты ресурсов: `Author_Product` — «Продукт» / “Product”; `Msg_AssignProductToTableSelection` — «Пометка продуктом в таблице» / “Apply product to table selection”; статус «Продукт «{0}» назначен выделенным элементам ({1}).» / “Product “{0}” assigned to {1} selected element(s).”. В `IDocumentView` добавьте метод с реализацией по умолчанию `false`, в `AuthorViewSurface` — прокси к `AuthorView.Surface`.

- [ ] **Step 5: Headless-проверки и фильтрация.**

Тест открывает таблицу из Step 1 с `ProductList` проекта, содержащим «Альфа» и «Бета». Выделяет строку `SelectCellRange(table, rowRange)`, берёт `menu = author.BuildCellMenu()`, находит подменю «Продукт» и пункт «Альфа», поднимает `MenuItem.Click`. После `RunJobs`: у строки `product="Альфа"`, у всех потомков нет `product`, у второй строки прежний продукт, `SelectedCells` сохранился, ровно один `BeforeStructuralEdit`. Найти в визуальном дереве текст пометки с «Альфа» у первой ячейки и убедиться, что у второй ячейки той же строки её нет. Затем проверить частичное выделение (две ячейки второй строки) — `product` ставится на обе `entry`, сама строка не получает. Undo возвращает исходный XML. Убедиться, что итог фильтруется существующим `PublishFilter.IsIncluded(node, options)` механизмом: при включённой «Альфа» строка CALS видна целиком (все три `entry`), при «Бета» — исключена целиком. Для simpletable проверить строку тела и ячейки заголовка.

- [ ] **Step 6: Прогнать и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TableRangeTests|FullyQualifiedName~CoreTests.ProductListTests|FullyQualifiedName~CoreTests.VisibleContentTests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TableSelectionTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/TableProductAssignment.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.Cells.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/Services/IDocumentView.cs src/DitaStudio.Desktop/Authoring/AuthorView.CellSelection.cs src/DitaStudio.Desktop/Authoring/AuthorView.Tables.cs src/DitaStudio.Desktop/Authoring/AuthorView.AttributeNotes.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Tests/TableRangeChecks.cs tests/DitaStudio.Desktop.Tests/TableSelectionTests.cs
git commit -m "feat: assign a product to selected table rows and cells"
```

### Task 6: Руководства и общие ворота потока

**Files:**
- Modify: `USAGE.md`, `samples/DitaStudioGuide`, `samples/DitaStudioBeginnerGuide`
- Rebuild: снимки руководств через `DITASTUDIO_GUIDE_SHOTS=1` при необходимости; PDF/DOCX через `DITASTUDIO_GUIDE_BUILD=1`

- [ ] **Step 1: Дополнить пользовательскую документацию.**

Опишите в разделе о таблицах: выделить ячейки/строки/столбцы → правый щелчок → «Выровнять колонки по ширине» для двух и более выделенных колонок; узкая колонка обрезает текст, а не переносит его и не меняет публикацию; маркер и жирный доступны в тексте ячеек; подменю «Продукт» и правило целой строки/частичного выделения; отмена возвращает всё одним шагом.

- [ ] **Step 2: Полная проверка.**

Run: `dotnet build DitaStudio.sln -c Debug`
Run: `dotnet test tests/DitaStudio.Tests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests`

Expected: PASS. При наличии настоящего Chromium и необходимости проверки публикаций запустите CEF-тесты прежними флагами; новые табличные операции не должны требовать изменений пагинатора. `SampleProjectsTests` и `LocalizationChecks` зелёные. Ручной сценарий на копии `samples/GuideSample` пройден: CALS и simpletable с длинным текстом, маркер мышью/панелью, продукты строки/ячейки в HTML и DOCX.

```pwsh
git add USAGE.md samples/DitaStudioGuide samples/DitaStudioBeginnerGuide
git commit -m "docs: describe table formatting and product marking"
```
