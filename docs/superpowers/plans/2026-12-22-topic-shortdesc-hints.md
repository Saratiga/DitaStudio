# Подсказка краткого описания топика — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** При наведении на обычный топик в дереве «Карты» и в оглавлении «Автора» показывается текст его `shortdesc`; пустое описание подсказки не создаёт, а ошибка битой ссылки сохраняет приоритет.

**Architecture:** Чистый читатель Core извлекает нормализованный `shortdesc` выбранного топика. Общий поставщик Presentation получает `MapItem`, проверяет вид строки и читает открытый документ проекта (поэтому несохранённые правки видны), иначе использует кэш проекта. Desktop запрашивает подсказку у поставщика в момент наведения в обеих панелях.

**Tech Stack:** .NET 8, C#, Avalonia 11.3.22 `ToolTip`, xUnit, Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-author-clipboard-dictionary-tables-hints-design.md`, раздел «4. Подсказка краткого описания в левых панелях».

## Global Constraints

- Источник — только `shortdesc` целевого топика. Для файла с несколькими топиками учитывается `TargetTopicId`; `navtitle`, описание ключа и вложенные топики не подставляются.
- Для битой ссылки возвращается существующая причина ошибки. Для `topichead`, `keydef`, `mapref`, resource-only/keyref и иных строк без обычного целевого топика подсказки с описанием нет.
- Несохранённые правки видны без сохранения; отсутствие/нечитаемость файла не ломает панель. Повторное наведение не перечитывает закрытый неизменённый файл с диска.
- Только штатная всплывающая подсказка Avalonia; стили, цвет и перенос длинного текста не заменяются самодельным popup.

---

### Task 1: Чистое чтение и нормализация shortdesc

**Files:**
- Create: `src/DitaStudio.Core/Project/TopicShortDescription.cs`
- Test: `tests/DitaStudio.Tests/TopicShortDescriptionChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs`

**Interfaces:**
- Consumes: `DitaNode.Children`, `NodeKind`, `DitaDocument.Root`, `DitaDocument.Parse`.
- Produces: `public static class TopicShortDescription` с `DitaNode? FindTopic(DitaNode root, string? topicId)`, `string? Read(DitaNode root, string? topicId = null)`, `string? Read(DitaDocument document, string? topicId = null)`.

- [ ] **Step 1: Написать падающий мягкий раздел.**

```csharp
internal static partial class CoreChecks
{
    internal static void TopicShortDescriptionTests()
    {
        Section("Краткое описание топика для подсказки");
        var doc = DitaDocument.Parse(
            "<concept id=\"first\"><title>Первый</title><shortdesc>Описание <b>первого</b>.</shortdesc>" +
            "<conbody><p>x</p></conbody>" +
            "<concept id=\"second\"><title>Второй</title><shortdesc>Второе <i>описание</i>.</shortdesc>" +
            "<conbody><p>y</p></conbody></concept></concept>");
        Check(TopicShortDescription.Read(doc, "first") == "Описание первого.",
            "фразовая разметка снята, пробел между словами сохранён");
        Check(TopicShortDescription.Read(doc, "second") == "Второе описание.",
            "выбран топик по TargetTopicId, а не первый");
        Check(TopicShortDescription.Read(doc) == "Описание первого.",
            "без id берётся корневой топик");
        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc>  строка\n\t вторая  </shortdesc><conbody><p>x</p></conbody></concept>"))
            == "строка вторая", "пробелы и переносы нормализованы");
        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc> </shortdesc><conbody><p>x</p></conbody></concept>")) is null,
            "пробельное описание равно отсутствию");
    }
}
```

Добавьте `[Fact] public void TopicShortDescriptionTests() => Run(CoreChecks.TopicShortDescriptionTests);` в `CoreTests.cs` и `using DitaStudio.Core.Project;` в файл проверок.

Дополнительно проверьте: несколько `shortdesc` у топика — берётся первый; `shortdesc` у вложенного топика не используется для родителя без описания; текст дочерних абзацев/элементов раздела разделён пробелом; комментарий XML не попадает в результат; топик с id, которого нет, возвращает `null`.

- [ ] **Step 2: Запустить и увидеть ошибку компиляции.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TopicShortDescriptionTests`

Expected: FAIL: `TopicShortDescription` не найден.

- [ ] **Step 3: Реализовать читатель.**

`FindTopic(root, topicId)`: если `topicId` не пуст — первый элемент-потомок (включая корень) с именем `topic/concept/task/reference/glossentry` и `id == topicId`; иначе корень, если он топик, или первый найденный топик. `Read`: взять первый дочерний элемент `shortdesc` (не рекурсивно по вложенным топикам); собрать текст рекурсивным обходом только текстовых узлов. Перед и после дочернего элемента-абзаца/блока (`DitaCatalog.Default.Get(n.Name)?.Display != DisplayKind.Inline`) добавлять пробел; сам `shortdesc` не включать в вывод. Схлопнуть все последовательности `char.IsWhiteSpace` в один пробел, обрезать края, пустой результат — `null`. Не использовать `InnerText` напрямую, если он склеивает абзацы без пробела.

- [ ] **Step 4: PASS и коммит.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.TopicShortDescriptionTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Project/TopicShortDescription.cs tests/DitaStudio.Tests/TopicShortDescriptionChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: extract normalized topic short description"
```

### Task 2: Общий поставщик подсказки для строки карты

**Files:**
- Create: `src/DitaStudio.Presentation/Authoring/TopicHintProvider.cs`
- Test: `tests/DitaStudio.Desktop.Tests/TopicHintTests.cs`

**Interfaces:**
- Consumes: `DitaProject.TryGetDocument(string)`, `MapItem.TargetPath/TargetTopicId/IsBroken/BrokenReason/IsMapRef/IsResourceOnly`, `TopicShortDescription.Read`.
- Produces: `public sealed class TopicHintProvider(DitaProject project)` с `public string? HintFor(MapItem item)`.

- [ ] **Step 1: Написать тесты поставщика на временном проекте.**

Создайте helper:
```csharp
private static (DitaProject Project, MapItem Topic) ProjectWith(params (string File, string Xml)[] files)
{
    var root = Path.Combine(Path.GetTempPath(), "DitaStudioHintTests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(root, "topics"));
    foreach (var (file, xml) in files) File.WriteAllText(Path.Combine(root, file), xml);
    var project = new DitaProject(root);
    var map = MapTree.Build(project, Path.Combine(root, "map.ditamap"));
    var item = map.Items.First(i => i.TargetPath is not null);
    return (project, item);
}
```
Мапа должна быть записана как `map.ditamap` до `Build`: `<map><title>M</title><topicref href="topics/a.dita"/></map>`. Топик: `<concept id="a">...<shortdesc>Исходное описание.</shortdesc>...`. Проверьте:
1. `new TopicHintProvider(project).HintFor(item) == "Исходное описание."`.
2. `var doc = project.GetDocument(item.TargetPath!);` заменить текст `shortdesc` без сохранения на `Новое описание.`; тот же вызов поставщика возвращает `Новое описание.` (открытая модель имеет приоритет).
3. `shortdesc` удалить — `HintFor` возвращает `null`, а не пустую строку.
4. `item` битый (`MapTree.Build` для map с `href="topics/missing.dita"`) — результат содержит причину `BrokenReason` и не пытается читать файл.
5. `topichead`/`keydef`/`mapref` (без обычного `TargetPath` или с `IsMapRef`) — `null`.
6. Файл с двумя топиками и картой, ссылающейся на второй через `href="topics/multi.dita#second"`, возвращает описание второго. `MapTree.Build` записывает id без `#` в `TargetTopicId`; поставщик передаёт это значение читателю без ручной подмены.

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TopicHintTests`

Expected: FAIL из-за отсутствующего `TopicHintProvider`.

- [ ] **Step 2: Реализовать поставщика.**

```csharp
public sealed class TopicHintProvider(DitaProject project)
{
    public string? HintFor(MapItem item)
    {
        if (item.IsBroken)
            return string.IsNullOrWhiteSpace(item.BrokenReason) ? null : item.BrokenReason;
        if (item.TargetPath is not { Length: > 0 } path || item.IsResourceOnly || item.IsMapRef)
            return null;
        var document = project.TryGetDocument(path);
        return document is null ? null : TopicShortDescription.Read(document, item.TargetTopicId);
    }
}
```
`TryGetDocument` уже не бросает при ошибке чтения и возвращает открытый экземпляр из кэша проекта, поэтому несохранённые правки видны. Не создавайте второй кэш текста, который мог бы устареть: чтение `shortdesc` из уже загруженной модели дёшево; для закрытого файла `DitaProject` загрузит его один раз и повторно отдаст тот же документ. Если закрытый файл изменился на диске, существующая инвалидация проекта отвечает за обновление кэша.

- [ ] **Step 3: Прогнать и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TopicHintTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Presentation/Authoring/TopicHintProvider.cs tests/DitaStudio.Desktop.Tests/TopicHintTests.cs
git commit -m "feat: resolve topic short descriptions for map rows"
```

### Task 3: Динамическая подсказка в оглавлении «Автора»

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/MapOutlineView.cs`
- Test: `tests/DitaStudio.Desktop.Tests/TopicHintTests.cs`

**Interfaces:**
- Consumes: `TopicHintProvider`, `MapOutlineView.BuildRow(MapTreeNode, INameScope)`.
- Produces: при наведении на строку `MapTreeNode` у её контрола `ToolTip.Tip` обновляется из текущей модели.

- [ ] **Step 1: Добавить headless-проверку оглавления.**

Откройте временную карту в `MapOutlineView(project, doc)` внутри `Window`, `Dispatcher.UIThread.RunJobs`. Найдите строку первого топика: `outline.Roots[0].Children[0]`, для неё «TextBlock» с `DataContext` этим узлом (или пройдите `outline.GetVisualDescendants().OfType<StackPanel>().First(p => ReferenceEquals(p.DataContext, node))`). Переместите указатель на её `TranslatePoint(new Point(5,5), window)` через `window.MouseMove(..., RawInputModifiers.None)` и `RunJobs`. Проверьте `ToolTip.GetTip(row) == "Исходное описание."`. Затем измените `shortdesc` в `project.GetDocument(...)` без сохранения и снова наведите (сначала на пустое место, потом на строку) — tip содержит новый текст. Для строки без `shortdesc` tip null. Для битой — `BrokenReason`.

- [ ] **Step 2: Убедиться, что тест падает (подсказка отсутствует/старая).**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~MapOutline_ShowsLiveShortDescription`

Expected: FAIL.

- [ ] **Step 3: Подключить поставщика.**

В `MapOutlineView` создайте `var hints = new TopicHintProvider(project);` (поле). `BuildRow` перестаёт быть статическим либо получает `hints`. Удалите старую установку `ToolTip.SetTip(row, reason)` из конца метода. После сборки `row`:
```csharp
void RefreshTip() => ToolTip.SetTip(row, hints.HintFor(node.Item));
row.PointerEntered += (_, _) => RefreshTip();
row.PointerMoved += (_, _) => RefreshTip();
```
При `Refresh()` новые строки создаются заново с тем же обработчиком, поэтому смена карты и модели не требует отдельной подписки. Ошибка чтения уже обработана поставщиком; `Refresh` карты не меняется. Убедитесь, что `ToolTip.SetTip` получает `null`, когда описания нет (а не старую строку), и что всплывающая подсказка не перехватывает двойной щелчок.

- [ ] **Step 4: PASS и коммит.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~TopicHintTests|FullyQualifiedName~MainWindowTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Desktop/Authoring/MapOutlineView.cs tests/DitaStudio.Desktop.Tests/TopicHintTests.cs
git commit -m "feat: show topic short description on hover in Author map outline"
```

### Task 4: Та же подсказка в дереве вкладки «Карта»

**Files:**
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.cs` (метод `HintFor(MapTreeNode)`)
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml` (убрать статическую привязку `ToolTip.Tip` у заголовка)
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml.cs` (`OnMapPointerMoved` или отдельный `PointerMoved` handler)
- Test: `tests/DitaStudio.Desktop.Tests/TopicHintTests.cs`

**Interfaces:**
- Consumes: `MapViewModel` имеет `_workspace.Project`; `MapTreeView` и `MapNodeAt`/`DataContext` строки `MapTreeNode`; `TopicHintProvider`.
- Produces: `public string? HintFor(MapTreeNode? node)` на `MapViewModel`; hover в `MapTreeView` обновляет `ToolTip.Tip` строки тем же правилом.

- [ ] **Step 1: Добавить падающую headless-проверку дерева «Карты».**

Используйте существующий помощник `MainWindowTests` для окна с проектом/картой. Откройте карту, дождитесь построения `ViewModel.Map.Tree`. Найдите заголовочный `TextBlock` строки топика (его `DataContext` — `MapTreeNode`, `Text == node.Title`) и переместите указатель в его центр. `ToolTip.GetTip(title)` должен равняться описанию. Проверьте пустое описание (null), битую строку (причина), затем измените `shortdesc` в открытом документе без сохранения — после ухода и повторного наведения подсказка новая. Для `topichead`/`keydef` — null. Убедитесь, что подсказка не показывается на корне карты.

- [ ] **Step 2: Запустить и увидеть FAIL.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~MapTree_ShowsLiveShortDescription`

Expected: tip null/старая причина.

- [ ] **Step 3: Реализовать общий запрос и обновление.**

В `MapViewModel` добавьте:
```csharp
public string? HintFor(MapTreeNode? node) =>
    node is not null && _workspace.Project is { } project
        ? new TopicHintProvider(project).HintFor(node.Item)
        : null;
```
Поставщик дешёвый: он не копирует документы. В `MainWindow.axaml` уберите `ToolTip.Tip="{Binding ToolTip}"` у `TextBlock` заголовка карты (иначе статическая привязка перекроет обновление). В `MainWindow.axaml.cs` на уже существующем обработчике `PointerMovedEvent` в `Tunnel` для `MapTreeView` **до** проверки перетаскивания найдите от `e.Source` ближайший `StackPanel` с `DataContext is MapTreeNode node`, а внутри него — `TextBlock` заголовка (у него `Text == node.Title` и тот же `DataContext`). Если строка или текст подсказки изменились, вызовите `ToolTip.SetTip(title, ViewModel.Map.HintFor(node))`. Не ставьте новый обработчик, дублирующий уже существующий, и не начинайте drag для этого обновления. Поиск строки можно вынести в helper рядом с `MapNodeAt` и вызывать для любого `PointerMoved`, а не только при зажатой кнопке. Покидание строки не обязано очищать tip: при следующем наведении он пересчитается; для строки без описания tip станет null. Тест должен проверять `ToolTip.GetTip(title)` на том же заголовочном `TextBlock`.

- [ ] **Step 4: PASS и коммит.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~MapTree_ShowsLiveShortDescription|FullyQualifiedName~MainWindowTests`

Expected: PASS; операции карты (перетаскивание, выбор, двойной щелчок) не изменились.

```pwsh
git add src/DitaStudio.Presentation/ViewModels/MapViewModel.cs src/DitaStudio.Desktop/MainWindow.axaml src/DitaStudio.Desktop/MainWindow.axaml.cs tests/DitaStudio.Desktop.Tests/TopicHintTests.cs
git commit -m "feat: show topic short description on hover in Map tree"
```

### Task 5: Документация и общие ворота

**Files:**
- Modify: `USAGE.md`, `samples/DitaStudioGuide`, `samples/DitaStudioBeginnerGuide`

- [ ] **Step 1: Описать подсказку.**

В разделах о карте и режиме «Автор» добавьте: «Если у топика заполнено краткое описание (shortdesc), оно показывается при наведении на топик в дереве вкладки „Карта“ и в оглавлении „Автора“. Несохранённые правки описания видны сразу. Для отсутствующего файла показывается причина ошибки». Не обещайте показ для разделов/ключей.

- [ ] **Step 2: Проверить всё.**

Run: `dotnet build DitaStudio.sln -c Debug`
Run: `dotnet test tests/DitaStudio.Tests`
Run: `dotnet test tests/DitaStudio.Desktop.Tests`

Expected: PASS, включая `SampleProjectsTests` и `LocalizationChecks`. Ручная проверка на копии `samples/GuideSample`: навести на топик с shortdesc в обеих панелях, изменить описание без сохранения, снова навести; проверить отсутствие подсказки у пустого описания и строки-раздела.

```pwsh
git add USAGE.md samples/DitaStudioGuide samples/DitaStudioBeginnerGuide
git commit -m "docs: describe topic short description tooltips"
```
