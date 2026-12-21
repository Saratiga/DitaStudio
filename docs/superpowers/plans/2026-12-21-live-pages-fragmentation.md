# Живые страницы: готовность ресурсов, сетка таблиц и явная шапка — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use `subagent-driven-development` (recommended) or `executing-plans` to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** «Страницы (живой)» перед раскладкой дожидаются шрифтов и всех картинок, после поздней загрузки один раз объединённо пересчитываются, сохраняя лист и смещение; любой текстовый блок, картинка и таблица (с `colspan`/`rowspan`, фиксированными ширинами колонок и повторяемой явной `thead`) переносятся без молчаливого обрезания, а последняя мера — увеличение листа — видна в диагностике и строке состояния.

**Architecture:** Всё делает один встроенный в `PagedPreview.Build` ES5-скрипт (без сборки и внешних библиотек): (1) ожидание ресурсов и отложенный пересчёт через `scheduleLayout`/`requestResources`; (2) безопасная раскладка блоков без `placeWhole`-вслепую, с нарезкой по смещениям текста (`cutOffsets`/`cutAt`), ужиманием картинок и последней мерой `placeOversized`; (3) отдельная модель сетки таблицы (`buildTableGrid` → строки/ячейки/занятые колонки), по которой строятся фрагменты `<table>` с `<colgroup>` одинаковых ширин, ячейками-продолжениями и явной шапкой; (4) высокие строки режутся по содержимому ячеек тем же `cutOffsets`/`cutAt`, вложенная таблица — тем же движком рекурсивно. Чистые проверки разметки — в `PagedPreviewChecks`, геометрия и поведение — в настоящем Chromium через `CefPreviewTests` (`DITASTUDIO_CEF_TESTS=1`).

**Tech Stack:** .NET 8 (`net8.0`), C# с nullable; xUnit 2.9.2; Avalonia.Headless.XUnit; CefGlue.Avalonia (встроенный Chromium); JavaScript ES5 внутри raw-string `PagedPreview.Script`; PowerShell 7 (`pwsh`); справка по ручному прогону — `docs/TESTPLAN.md`.

**Spec:** `docs/superpowers/specs/2026-12-21-authoring-pages-footnotes-keys-design.md` — раздел 4 «Страницы (живые)», подраздел «Проверка» → «Chromium», «Общие ворота и документация» и «Риски и меры». Спецификация едет вместе с планом: исполнитель читает и план, и раздел 4.

## Global Constraints

- Ветка `master`, базовый `HEAD` — `fb3492f`. Другие потоки спецификации (вставка в «Авторе», форматирование Word, сноски, ключи) не трогать: их файлы, классы и тесты вне области этого плана.
- Меняются только файлы, перечисленные в задачах: `src/DitaStudio.Core/Publishing/PagedPreview.cs`, `src/DitaStudio.Desktop/Preview/PreviewPane.cs` (только диагностика в строке состояния), `src/DitaStudio.Core/Resources/Strings.resx` и `Strings.ru.resx` (два ключа локализации), `tests/DitaStudio.Tests/PagedPreviewChecks.cs`, `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs`, `USAGE.md`, `README.md`, `docs/TESTPLAN.md`, `samples/DitaStudioGuide/concepts/preview.dita`, `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita` и пересобранные `docs/guides/*` в Task 6. `.agents/worktrees` игнорировать.
- Новых NuGet-пакетов и новых проектов нет. JS остаётся ES5-стиля (`var`, `function`, без модулей и сборки) — как весь `Script`; комментарии и тексты в коде и тестах — по-русски.
- Сохранить без изменений: нумерацию листов `data-pages`, `ditaCurrentPage`/`ditaGoToPage`/`ditaSetZoom`/`ditaScrollToAnchor`, номера страниц оглавления (`fillTocPages`/`anchorPages`), сноски (`addFootnotes`/`.fnarea`), продолжение нумерации списков (`ol[ start ]`), пул листов, инкрементальный путь (его можно только сузить/обобщить, итог обязан совпадать с полной раскладкой), масштаб и сохранение позиции.
- `overflow:hidden` у `.sheet .content` остаётся только страховкой: перед постановкой блок проверяется на `fits()` (и геометрией в тестах); нельзя «чинить» обрезание снятием `overflow:hidden`.
- Таблицы — только явная `thead` (в HTML её даёт `HtmlRenderer.Tables` для CALS-`thead`/`sthead`; заголовки из Word — чужая задача). Первая строка `<tbody>` с `<th>` шапкой **не** считается и не повторяется.
- Старый код `placeWhole` без проверки высоты, `SPLITTABLE` с `pre`/подписями вне списка, позднее назначение `entry.head = c` и повтор шапки в `startSheet` по `stack[i].head` удаляются; ссылок на них после Task 5 быть не должно.
- Команды проверки ядра (из корня репозитория):
  - `dotnet build tests\DitaStudio.Tests -c Debug` затем `dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"`.
  - Полные ворота после задачи: `dotnet build DitaStudio.sln -c Debug`, `dotnet test tests\DitaStudio.Tests -c Debug`, `dotnet test tests\DitaStudio.Desktop.Tests -c Debug`.
- CEF-тесты требуют `DITASTUDIO_CEF_TESTS=1` и настоящий Chromium (Linux — ещё X-сервер: `xvfb-run -a`, как в `.github/workflows/ci.yml`). Шаблон для Windows:
  ```powershell
  dotnet build tests\DitaStudio.Desktop.Tests -c Debug
  $env:DITASTUDIO_CEF_TESTS = "1"
  New-Item -ItemType Directory -Force TestResults | Out-Null
  $log = "TestResults\cef.log"
  dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.<Имя>" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
  Select-String -Path $log -Pattern 'CEF:RAN '
  ```
  Для CI/Linux: `DITASTUDIO_CEF_TESTS=1 xvfb-run -a dotnet test tests/DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.<Имя>" --logger "console;verbosity=detailed"`.
- **Как убедиться, что CEF-тест выполнился, а не «прошёл» вхолостую.** В xUnit 2.9.2 нет динамического `Assert.Skip` (проверено: у `Xunit.Assert` нет `Skip`, `SkipException.ForSkip` работает только в v3). Поэтому в `CefPreviewTests` прежний шаблон `if (!Enabled) { return; }` даёт `Passed` без единой проверки. Новые тесты сохраняют этот шаблон, но последней строкой после всех проверок пишут в вывод `ITestOutputHelper` маркер `CEF:RAN <имя теста>`. Конструктор класса принимает `ITestOutputHelper` (`_output`). После прогона обязательно проверить, что в логе с `--logger "console;verbosity=detailed"` есть строка `CEF:RAN <имя>` **каждого** нового теста (`Select-String`), и только тогда считать PASS доказанным. Без `DITASTUDIO_CEF_TESTS=1` те же тесты дают `Passed!`, но маркеров `CEF:RAN` нет — это и есть контроль от ложного успеха. Если Chromium недоступен (`CefHost.EnsureStarted()` вернул причину, `EvaluateAsync`/`RefreshAsync` без браузера) — тест падает/не ставит маркер; зафиксировать это в отчёте и не считать CEF-часть проверенной.
- После каждой задачи: новые CEF-тесты этой задачи — PASS и маркер; все прежние тесты (включая прежние `CefPreviewTests`, если Chromium доступен) — зелёные; предупреждений сборки не добавлять. Коммит — после зелёных тестов этой задачи.
- Ожидаемый FAIL писать явно: для мягких проверок ядра — `CoreTests.PagedPreviewTests` падает списком непрошедших `Check`; для CEF — падение `Assert` (например, `ditaLayoutReport` не определён → `EvaluateAsync` вернёт `null`) до реализации. «Зелёный» без маркера `CEF:RAN` не считается проверкой.

## Карта файлов

| Файл | Ответственность в этом плане |
|---|---|
| `src/DitaStudio.Core/Publishing/PagedPreview.cs` | Встроенный CSS и `Script`: ожидание ресурсов, пересчёт, `placeOversized`/`fitImages`/`cutOffsets`/`cutAt`, сетка таблицы, фрагментация, `thead`, `window.ditaLayoutReport()`. Публичные `PageGeometry`, `PagedPreviewOptions`, `Build`, `JsString`, `SetContentCall` не меняются. |
| `src/DitaStudio.Desktop/Preview/PreviewPane.cs` | Только `OnPageTick`: число диагностических предупреждений → текст в `_status`; поле `_layoutWarning`; сброс при новом показе. |
| `src/DitaStudio.Core/Resources/Strings.resx`, `Strings.ru.resx` | Ключ `Preview_LivePagesEnlargedSheet` для строки состояния. |
| `tests/DitaStudio.Tests/PagedPreviewChecks.cs` | Статические проверки разметки скрипта (наличие функций/маркеров) в `PagedPreviewTests()`. |
| `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs` | Настоящий Chromium: помощники `WaitAsync`, `OpenLivePagesAsync`, `AssertNoClippingAsync`, `LayoutReport`; новые тесты `LivePages_*`. |
| `USAGE.md`, `README.md`, `docs/TESTPLAN.md` | Пользовательское описание новых возможностей и ручной чек-лист. |
| `samples/DitaStudioGuide/concepts/preview.dita`, `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`, `docs/guides/*` | Руководства и пересобранные PDF/DOCX. |

---

### Task 1: Готовность ресурсов и один объединённый отложенный пересчёт

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs` — `Script`: глобальные переменные, `ditaSetContent`, `incrementalLayout(forceFrom)`, новые `requestResources`, `scheduleLayout`, `resourceChanged`, `topBlockOf`, `layoutNow`, `window.ditaLayoutReport`.
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs` — проверки в `PagedPreviewTests()`.
- Modify: `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs` — `using System.Text.Json;`, `using Xunit.Abstractions;`, конструктор с `ITestOutputHelper`, помощники `WaitAsync`/`OpenLivePagesAsync`/`GeometryProbe`/`AssertNoClippingAsync`/`Ran`, два теста.

**Interfaces:**
- Produces (JS внутри страницы): `window.ditaLayoutReport()` → `{ layouts:number, lastMs:number, pending:boolean, waitedImages:number }`; `scheduleLayout():void`; `requestResources():Promise`; `resourceChanged(img:Element|null):void`; `topBlockOf(el:Element):number`; `incrementalLayout(forceFrom?:number):boolean` (`undefined` — прежний поиск одного изменившегося блока; `>= 0` — дополнительно переразложить хвост с этого верхнеуровневого блока).
- Produces (C#, тесты): `private static async Task<bool> WaitAsync(PreviewPane pane, string expression, Func<string?, bool> done, int tries = 150)`; `private static async Task<(PreviewPane Pane, Window Window)> OpenLivePagesAsync(string root)`; `private const string GeometryProbe`; `private static async Task AssertNoClippingAsync(PreviewPane pane)`; `private void Ran(string test)`.
- Consumes: прежние `lastContent`, `paginate()`, `lastTopBlocks`, `topPageInfo`, `restorePosition`, `elementChildren`.
- `ditaSetContent(html)` сохраняет сигнатуру; после вызова раскладка становится **асинхронной** (сначала ожидание ресурсов).

- [ ] **Step 1: Написать падающие статические проверки.**

В `PagedPreviewTests()` рядом с проверками `lastContent`/`sourceBlocks` добавьте:

```csharp
        Check(api.Contains("document.fonts.ready", StringComparison.Ordinal), "раскладка ждёт готовности шрифтов");
        Check(api.Contains("function requestResources", StringComparison.Ordinal), "раскладка ждёт загрузки/ошибки всех картинок");
        Check(api.Contains("function scheduleLayout", StringComparison.Ordinal), "пересчёт отложен и объединяет события ресурсов");
        Check(api.Contains("window.ditaLayoutReport", StringComparison.Ordinal), "есть отчёт о раскладке для тестов");
        Check(api.Contains("function incrementalLayout(forceFrom)", StringComparison.Ordinal), "инкрементальный путь умеет перезапуск с блока, зависящего от ресурса");
        Check(api.Contains("loadingdone", StringComparison.Ordinal), "поздняя подгрузка шрифтов ставит пересчёт");
```

- [ ] **Step 2: Добавить CEF-помощники и два падающих Chromium-теста.**

Вверху `CefPreviewTests.cs` добавьте `using System.Text.Json;` и `using Xunit.Abstractions;`. В класс `CefPreviewTests` добавьте поле, конструктор и помощники (существующие тесты не меняются — конструктор им подставит xUnit):

```csharp
    private readonly ITestOutputHelper _output;

    public CefPreviewTests(ITestOutputHelper output) => _output = output;

    /// <summary>Маркер ставится последней строкой теста, уже выполнившего проверки в Chromium:
    /// без DITASTUDIO_CEF_TESTS=1 тест выходит раньше и маркера нет.</summary>
    private void Ran(string test) => _output.WriteLine("CEF:RAN " + test);

    private static async Task<bool> WaitAsync(PreviewPane pane, string expression, Func<string?, bool> done, int tries = 150)
    {
        for (var i = 0; i < tries; i++)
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

    /// <summary>Пустой проект с топиком «Начало», A5, формат «Страницы (живой)», готовая страница листов.</summary>
    private static async Task<(PreviewPane Pane, Window Window)> OpenLivePagesAsync(string root)
    {
        var file = Path.Combine(root, "live.dita");
        await File.WriteAllTextAsync(file, "<topic id=\"t\"><title>Тема</title><body><p>Начало</p></body></topic>");
        var project = new DitaProject(root);
        project.Scan();
        project.DocxLayout.PaperSize = "A5";
        var document = DitaDocument.Load(file);
        var pane = new PreviewPane(project, document, () => null, new CefPdfPrinter());
        var window = new Window { Width = 1000, Height = 800, Content = pane };
        window.Show();
        pane.Format = PreviewFormat.Pages;
        await pane.RefreshAsync();
        Assert.True(await WaitAsync(pane, "document.documentElement.getAttribute('data-pages')",
            value => int.TryParse(value, out var ready) && ready >= 1), "страница листов загрузилась и разложена");
        return (pane, window);
    }

    /// <summary>Геометрическое обрезание: любой видимый потомок .content должен лежать внутри его границ.
    /// Пустая строка — обрезания нет; иначе тег/класс первых виноватых элементов.</summary>
    private const string GeometryProbe =
        "(function(){var bad=[];Array.prototype.forEach.call(document.querySelectorAll('.sheet .content'),function(c){" +
        "var r=c.getBoundingClientRect();Array.prototype.forEach.call(c.querySelectorAll('*'),function(el){" +
        "var q=el.getBoundingClientRect();if(q.width<=0||q.height<=0)return;" +
        "if(q.right>r.right+1.5||q.bottom>r.bottom+1.5||q.left<r.left-1.5||q.top<r.top-1.5)bad.push(el.tagName+'.'+(el.className||''));" +
        "});});return bad.length?bad.slice(0,5).join(','):'';})()";

    private static async Task AssertNoClippingAsync(PreviewPane pane)
    {
        var bad = await pane.EvaluateAsync(GeometryProbe);
        Assert.True(string.IsNullOrEmpty(bad), "элементы выходят за область текста листа: " + bad);
    }
```

Теперь два теста (после существующих, перед `PagedPreview_Html`):

```csharp
    /// <summary>Первая раскладка ждёт load картинки (waitImages ≥ 1), картинка рисуется в натуральных
    /// пропорциях, следующий текст — после неё, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_FirstLayout_WaitsForImageLoad()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);

        Assert.Equal("sent", await pane.EvaluateAsync(
            "(function(){var svg='<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"300\"><rect width=\"200\" height=\"300\" fill=\"#36c\"/></svg>';" +
            "window.__blobUrl=URL.createObjectURL(new Blob([svg],{type:'image/svg+xml'}));" +
            "ditaSetContent('<p>ДО_КАРТИНКИ</p><p><img id=\"waited\" src=\"'+window.__blobUrl+'\" alt=\"картинка\"></p><p>ПОСЛЕ_КАРТИНКИ</p>');" +
            "return 'sent';})()"));

        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var doc = JsonDocument.Parse(value);
            var e = doc.RootElement;
            return e.GetProperty("layouts").GetInt32() > before && !e.GetProperty("pending").GetBoolean();
        }), "раскладка с новой картинкой завершилась");
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("waitedImages").GetInt32() >= 1, "раскладка ждала незагруженную картинку: " + report);

        var geom = await pane.EvaluateAsync(
            "(function(){var img=document.querySelector('#pages img#waited');if(!img)return 'нет';" +
            "var r=img.getBoundingClientRect(),c=img.closest('.content').getBoundingClientRect();" +
            "return [img.naturalWidth,img.naturalHeight,Math.round(r.width),Math.round(r.height)," +
            "Math.round(c.height),Math.round(r.height)<=Math.round(c.height)+1].join('|');})()");
        var parts = (geom ?? string.Empty).Split('|');
        Assert.Equal(6, parts.Length);
        var naturalWidth = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var naturalHeight = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var drawnWidth = int.Parse(parts[2], CultureInfo.InvariantCulture);
        var drawnHeight = int.Parse(parts[3], CultureInfo.InvariantCulture);
        Assert.True(naturalWidth > 0 && naturalHeight > 0, "картинка загружена до замера: " + geom);
        Assert.True(drawnHeight > 100 && drawnHeight <= int.Parse(parts[4], CultureInfo.InvariantCulture) + 1, "высота картинки в пределах листа: " + geom);
        Assert.True(Math.Abs((double)drawnWidth / drawnHeight - (double)naturalWidth / naturalHeight) < 0.03, "пропорции картинки сохранены: " + geom);
        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').textContent.indexOf('ДО_КАРТИНКИ') >= 0 && " +
            "document.getElementById('pages').textContent.indexOf('ДО_КАРТИНКИ') < document.getElementById('pages').textContent.indexOf('ПОСЛЕ_КАРТИНКИ'))"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_FirstLayout_WaitsForImageLoad");
    }

    /// <summary>Поздний load картинок (одна операция, две картинки) пересчитывает документ, сохраняя
    /// лист; два события, пришедшие пока пересчёт ждёт ресурсы, дают ровно один новый пересчёт.</summary>
    [AvaloniaFact]
    public async Task LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        static string Paragraphs(int from, int to) =>
            string.Concat(Enumerable.Range(from, to - from + 1).Select(i =>
                $"<p>Абзац {i}. " + string.Concat(Enumerable.Repeat("слово ", 30)) + "</p>"));
        var body = Paragraphs(1, 25) + "<p>ДО_КАРТИНКИ</p><p><img data-deferred=\"1\" alt=\"первая\"></p>" +
                   Paragraphs(26, 50) + "<p>ДО_ВТОРОЙ</p><p><img data-deferred=\"2\" alt=\"вторая\"></p>" +
                   Paragraphs(51, 80) + "<p>КОНЕЦ_ДОКУМЕНТА</p>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "исходное тело разложено");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var pages) && pages >= 3), "тело занимает несколько листов");
        await pane.EvaluateAsync("ditaSetZoom(1)");
        await pane.EvaluateAsync("ditaGoToPage(2)");
        var before = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement.GetProperty("layouts").GetInt32();

        Assert.Equal("2", await pane.EvaluateAsync(
            "(function(){var imgs=document.querySelectorAll('#src img[data-deferred]');" +
            "for(var i=0;i<imgs.length;i++){imgs[i].src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(" +
            "'<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"300\"><rect width=\"200\" height=\"300\" fill=\"#6a3\"/></svg>');}" +
            "return String(imgs.length);})()"));

        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return d.RootElement.GetProperty("layouts").GetInt32() > before && !d.RootElement.GetProperty("pending").GetBoolean();
        }), "поздняя загрузка картинок вызвала пересчёт");
        var afterLoad = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement.GetProperty("layouts").GetInt32();
        Assert.Equal("2", await pane.EvaluateAsync("ditaCurrentPage()"));
        Assert.Equal("2", await pane.EvaluateAsync("document.querySelectorAll('#pages img[data-deferred]').length"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages img[data-deferred]'),function(i){return i.getBoundingClientRect().height>50;})"));

        // Два события ресурсов в одном синхронном вызове: второе приходит, пока первый пересчёт ждёт ресурсы.
        Assert.Equal("ok", await pane.EvaluateAsync(
            "(function(){var imgs=document.querySelectorAll('#src img[data-deferred]');" +
            "imgs[0].dispatchEvent(new Event('load'));imgs[1].dispatchEvent(new Event('load'));return 'ok';})()"));
        Assert.True(await WaitAsync(pane, "ditaLayoutReport().layouts", v => int.TryParse(v, out var n) && n > afterLoad), "события ресурсов вызвали пересчёт");
        Assert.True(await WaitAsync(pane, "ditaLayoutReport().pending", v => v == "false"), "пересчёт завершён");
        await Task.Delay(700);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((afterLoad + 1).ToString(CultureInfo.InvariantCulture), await pane.EvaluateAsync("ditaLayoutReport().layouts"));
        Assert.Equal("2", await pane.EvaluateAsync("ditaCurrentPage()"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('КОНЕЦ_ДОКУМЕНТА').length - 1"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage");
    }
```

- [ ] **Step 3: Убедиться, что тесты падают.**

Run:
```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
```
Expected: FAIL — мягкие проверки «раскладка ждёт готовности шрифтов», «…ждёт загрузки/ошибки всех картинок», «…есть отчёт» и др.

```powershell
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$env:DITASTUDIO_CEF_TESTS = "1"
New-Item -ItemType Directory -Force TestResults | Out-Null
$log = "TestResults\cef-task1-fail.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_FirstLayout_WaitsForImageLoad|FullyQualifiedName~CefPreviewTests.LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Failed!|CEF:RAN '
```
Expected: FAIL — `ditaLayoutReport` не определён (первый тест), `JSON.stringify(ditaLayoutReport())` → `null`/`undefined` и т. п.; строк `CEF:RAN` нет. Если Chromium не запустился, зафиксируйте причину и продолжайте статические проверки; CEF-часть не считается проверенной.

- [ ] **Step 4: Реализовать ожидание ресурсов и отложенный пересчёт в `Script`.**

4.1. После строки глобальных переменных (`var zoomMode = 'fit', manualZoom = 1, lastContent = null, appliedZoom = 1;`) добавьте:

```js
          // Ожидание ресурсов и отложенный пересчёт. layoutPending — запланировано ожидание/раскладка;
          // invalidFrom: -1 — нет, -2 — весь документ, >= 0 — индекс первого верхнеуровневого блока,
          // зависящего от изменившегося ресурса; layoutCount/lastLayoutMs — для отчёта и тестов.
          var layoutWait = 0, layoutPending = false, layoutCount = 0, lastLayoutMs = 0;
          var invalidFrom = -1, lastWaitedImages = 0;
```

4.2. Перед `window.ditaSetContent` (после `window.addEventListener('resize', fit);`) добавьте блок:

```js
          // События картинок в #src: load/error не всплывают, но фаза захвата на предке их видит.
          srcMain.addEventListener('load', function (e) {
            if (e.target && e.target.tagName === 'IMG') { resourceChanged(e.target); }
          }, true);
          srcMain.addEventListener('error', function (e) {
            if (e.target && e.target.tagName === 'IMG') { resourceChanged(e.target); }
          }, true);
          if (document.fonts && document.fonts.addEventListener) {
            document.fonts.addEventListener('loadingdone', function () { resourceChanged(null); });
          }

          function topBlockOf(el) {
            while (el && el.parentNode !== srcMain) { el = el.parentNode; }
            if (!el || el.nodeType !== 1) { return -1; }
            return Array.prototype.indexOf.call(elementChildren(srcMain), el);
          }

          // Поздний ресурс: картинка — с её верхнеуровневого блока; шрифт/неизвестное — весь документ.
          function resourceChanged(img) {
            var k = img ? topBlockOf(img) : -1;
            if (k < 0) { invalidFrom = -2; }
            else if (invalidFrom !== -2 && (invalidFrom < 0 || k < invalidFrom)) { invalidFrom = k; }
            if (!layoutPending) { scheduleLayout(); }
          }

          // Ждём document.fonts.ready и load|error каждой ещё не готовой картинки дерева.
          // error тоже разрешает ожидание — сломанная картинка не вешает раскладку.
          function requestResources() {
            var waits = [], imgs = srcMain.querySelectorAll('img'), pending = 0;
            if (document.fonts && document.fonts.ready) { waits.push(document.fonts.ready); }
            for (var i = 0; i < imgs.length; i++) {
              if (imgs[i].complete) { continue; }
              pending++;
              waits.push(new Promise((function (img) {
                return function (resolve) {
                  function done() {
                    img.removeEventListener('load', done);
                    img.removeEventListener('error', done);
                    resolve();
                  }
                  img.addEventListener('load', done);
                  img.addEventListener('error', done);
                };
              })(imgs[i])));
            }
            if (pending > 0) { lastWaitedImages = pending; } // проход без ожидания не затирает факт ожидания
            return Promise.all(waits);
          }

          function layoutNow() {
            var from = invalidFrom;
            invalidFrom = -1;
            var started = performance.now();
            layoutCount++;
            if (from === -2 || !incrementalLayout(from >= 0 ? from : undefined)) {
              footnotes = null;
              paginate();
            }
            lastLayoutMs = Math.round(performance.now() - started);
          }

          // Один проход: дождаться ресурсов, затем разложить. Пока ждём, новые события только
          // обновляют invalidFrom (и, если нужно, ждут уже все незагруженные картинки) — это и есть
          // объединение: сколько бы событий ни пришло до раскладки, проход будет один.
          function scheduleLayout() {
            layoutPending = true;
            var generation = ++layoutWait;
            requestResources().then(function () {
              if (generation !== layoutWait) { return; } // более новый ditaSetContent отменил этот проход
              layoutPending = false;
              layoutNow();
              if (invalidFrom !== -1) { scheduleLayout(); }
            });
          }

          window.ditaLayoutReport = function () {
            return { layouts: layoutCount, lastMs: lastLayoutMs, pending: layoutPending, waitedImages: lastWaitedImages };
          };
```

4.3. Замените `window.ditaSetContent` на:

```js
          window.ditaSetContent = function (html) {
            if (html === lastContent) { return; } // неизменившееся тело — без пересчёта
            lastContent = html;
            invalidFrom = -1;
            srcMain.innerHTML = html;
            scheduleLayout();
          };
```

4.4. В `incrementalLayout` замените сигнатуру `function incrementalLayout()` на `function incrementalLayout(forceFrom)` и блок поиска отличий

```js
            var k = -1, diffs = 0;
            for (var i = 0; i < newBlocks.length; i++) {
              if (newBlocks[i].outerHTML !== lastTopBlocks[i].html) { diffs++; k = i; }
            }
            if (diffs !== 1) { return false; }
```

на:

```js
            var k = -1, diffs = 0;
            for (var i = 0; i < newBlocks.length; i++) {
              if (newBlocks[i].outerHTML !== lastTopBlocks[i].html) { diffs++; k = i; }
            }
            if (diffs > 1) { return false; }
            if (forceFrom !== undefined) {
              if (!lastTopBlocks.length || forceFrom < 0 || forceFrom >= newBlocks.length) { return false; }
              k = Math.max(k, forceFrom);
            }
            if (k < 0) { return false; }
```

Остальной код `incrementalLayout` (поиск `fromBlock`, `keepPages`, `restorePosition`) не меняется: ресурс в блоке `k` даёт перезапуск с ближайшего к нему блока, начавшего чистый лист. Пустой `lastTopBlocks` (первая раскладка) или несовпадение числа блоков уже возвращают `false` — тогда `paginate()` раскладывает всё заново. **Важно:** `ditaSetContent` больше не вызывает `incrementalLayout`/`paginate` синхронно — только `scheduleLayout()`.

4.5. Замените измерительную часть существующего CEF-теста `LivePagedPreview_SplitsTextIntoSheets_AndRecalculatesOnChange`, где время `ditaSetContent` сравнивалось с 1500 мс (после перехода на асинхронный старт это измеряло бы только постановку в очередь). Вместо блока

```csharp
        var big = PagedPreview_Html(500);
        var elapsed = await pane.EvaluateAsync("(function(){var t=performance.now();ditaSetContent(" + Core.Publishing.PagedPreview.JsString(big) + ");return Math.round(performance.now()-t);})()");
        Assert.True(int.Parse(elapsed!) < 1500, $"раскладка 500 абзацев заняла {elapsed} мс");
```

поставьте:

```csharp
        var big = PagedPreview_Html(500);
        Assert.True(pane.UpdateLiveWith(big));
        Assert.True(await WaitForAsync("'ms:' + ditaLayoutReport().lastMs", value =>
            value is not null && value.StartsWith("ms:", StringComparison.Ordinal) &&
            int.TryParse(value[3..], out var ms) && ms > 0 && ms < 1500), "раскладка 500 абзацев уложилась в 1500 мс");
```

- [ ] **Step 5: Прогнать статические и CEF-тесты — PASS с маркерами.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$env:DITASTUDIO_CEF_TESTS = "1"
$log = "TestResults\cef-task1.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_FirstLayout_WaitsForImageLoad|FullyQualifiedName~CefPreviewTests.LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Passed .*CefPreviewTests\.LivePages_|CEF:RAN |Failed!'
```
Expected: ядро PASS; оба CEF-теста PASS; в логе обе строки `CEF:RAN LivePages_FirstLayout_WaitsForImageLoad` и `CEF:RAN LivePages_LateImageLoad_RelayoutsOnce_AndKeepsPage`. Если маркера нет — тест не выполнялся.

- [ ] **Step 6: Прогнать прежние CEF-тесты живых страниц (регрессия позиции и инкрементального пути).**

```powershell
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePagedPreview_" --logger "console;verbosity=detailed"
```
Expected: PASS (асинхронный старт не сломал ожидания `WaitForAsync`/`WaitPagesAsync`; «unknown body» `UpdateLiveWith` с тем же HTML по-прежнему не пересчитывает — `lastContent`). Если какой-то прежний тест читает результат сразу после `UpdateLiveWith`, не ослаблять его, а добавить ожидание по `ditaLayoutReport().layouts`.

- [ ] **Step 7: Коммит.**

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs tests/DitaStudio.Tests/PagedPreviewChecks.cs tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs
git commit -m "feat(preview): ждать шрифты и картинки, объединять отложенный пересчёт листов"
```

---

### Task 2: Запрет молчаливого обрезания: проверка `placeWhole`, нарезка любого текста, масштаб картинок, последняя мера и диагностика

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs` — `Build` (CSS для `pre`/длинных слов), `Script`: `layoutWarnings`, `warnLayout`, `growSheetToContent`, `placeOversized`, `fitImages`, `cutOffsets`, `textPosition`, `cutAt`, новый `splittable`, новый `placeHead`, `keepsWithNext`, `place` (убрать `placeWhole`), `layoutNow` (сброс предупреждений), отчёт `overflow`.
- Modify: `src/DitaStudio.Desktop/Preview/PreviewPane.cs` — поле `_layoutWarning`, `OnPageTick` (число предупреждений → `_status`), сброс в `ShowPagesAsync`.
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`, `src/DitaStudio.Core/Resources/Strings.ru.resx` — ключ `Preview_LivePagesEnlargedSheet`.
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs`, `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs`.

**Interfaces:**
- Produces (JS): `cutOffsets(el:Element):number[]` (смещения в `textContent`, по которым режется блок); `cutAt(el:Element, offset:number, head:boolean):Element|null`; `fitImages(node:Element, maxWidth:number, maxHeight:number):Element` (исходный узел или уменьшенная копия); `placeOversized(node:Element):void`; `growSheetToContent():void`; `warnLayout(kind:string, el:Element):void`; `layoutWarnings:Array<{kind,tag,cls,text}>`; `window.ditaLayoutReport()` расширяется полем `overflow:Array<{kind,tag,cls,text}>`.
- Produces (C#): `PreviewPane.StatusText` показывает текст `Loc.T("Preview_LivePagesEnlargedSheet", warnings)` при `overflow.length > 0` (и очищается, когда предупреждений снова нет).
- Consumes: Task 1 (`layoutNow`, `ditaLayoutReport`, `layoutPending`); прежние `fits`, `host`, `placed`, `addFootnotes`, `removeFootnotes`, `noteIds`.
- `splittable` больше не ограничен `p|li|dd|dt|blockquote|h1..h6|div`: режется любой блок с текстом, кроме `IMG/SVG/CANVAS/VIDEO/AUDIO/IFRAME/OBJECT/EMBED/HR/BR`, табличных частей `TABLE/THEAD/TBODY/TFOOT/TR/TD/TH/COLGROUP/COL`, `INPUT/SELECT/TEXTAREA/BUTTON` и блока с вложенной `table`.

- [ ] **Step 1: Написать падающие статические проверки.**

После проверок Task 1 добавьте:

```csharp
        Check(api.Contains("function placeOversized", StringComparison.Ordinal), "неделимый блок не ставится вслепую: последняя мера увеличивает лист и пишет диагностику");
        Check(!api.Contains("function placeWhole", StringComparison.Ordinal), "placeWhole без проверки высоты удалён");
        Check(api.Contains("function cutOffsets", StringComparison.Ordinal) && api.Contains("function cutAt", StringComparison.Ordinal), "текстовые блоки режутся по смещениям текста с сохранением разметки");
        Check(api.Contains("function fitImages", StringComparison.Ordinal), "картинки ужимаются по полезной области с сохранением пропорций");
        Check(api.Contains("function growSheetToContent", StringComparison.Ordinal) && api.Contains("layoutWarnings", StringComparison.Ordinal), "увеличение листа и диагностика");
        Check(api.Contains("white-space:pre-wrap", StringComparison.Ordinal), "длинные строки pre переносятся, а не режутся краем");
```

- [ ] **Step 2: Написать три падающих CEF-теста Task 2.**

Добавьте в `CefPreviewTests`:

```csharp
    /// <summary>pre, подпись figure и одно длинное слово делятся между листами: весь текст на месте,
    /// у разрезанных блоков есть продолжение, ни один видимый элемент не выходит за .content.</summary>
    [AvaloniaFact]
    public async Task LivePages_PreFigcaptionAndLongWord_AreSplit_WithoutClipping()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var code = string.Concat(Enumerable.Range(1, 90).Select(i => $"СТРОКА_КОДА_{i:000} значение {i}\n")).TrimEnd();
        var caption = "ПОДПИСЬ_НАЧАЛО " + string.Concat(Enumerable.Repeat("слово подписи ", 400)) + "ПОДПИСЬ_КОНЕЦ";
        var word = "НЕРАЗРЫВНОЕ_" + new string('Ж', 900) + "_СЛОВО";
        var body = "<p>НАЧАЛО_ТЕЛА " + string.Concat(Enumerable.Repeat("вводный текст ", 40)) + "</p>" +
                   "<pre>КОД_НАЧАЛО\n" + code + "\nКОД_КОНЕЦ</pre>" +
                   "<figure><figcaption class=\"fig-title\">" + caption + "</figcaption></figure>" +
                   "<p class=\"long-word\">" + word + "</p><p>КОНЕЦ_ДОКУМЕНТА</p>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "документ разложен");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 3), "длинное содержимое занимает несколько листов");

        var text = (await pane.EvaluateAsync("document.getElementById('pages').textContent.replace(/\\s+/g,'')")) ?? string.Empty;
        Assert.Contains("КОД_НАЧАЛО", text);
        Assert.Contains("КОД_КОНЕЦ", text);
        Assert.Contains("ПОДПИСЬ_КОНЕЦ", text);
        Assert.Contains(word, text);
        Assert.Contains("КОНЕЦ_ДОКУМЕНТА", text);
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages pre').length") ?? "0") >= 2, "pre разрезан на несколько листов");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages .cont').length") ?? "0") >= 2, "у разрезанных блоков есть продолжения");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "нормальный текст не потребовал увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_PreFigcaptionAndLongWord_AreSplit_WithoutClipping");
    }

    /// <summary>Картинка выше листа масштабируется с сохранением пропорций до полезной высоты;
    /// следующий за ней текст на месте, обрезания и предупреждений нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_OversizedImage_IsScaledToContentBox()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"300\" height=\"4000\"><rect width=\"300\" height=\"4000\" fill=\"#36c\"/></svg>";
        var uri = "data:image/svg+xml;charset=utf-8," + Uri.EscapeDataString(svg);
        var body = "<p>ДО_КАРТИНКИ</p><p><img src=\"" + uri + "\" alt=\"высокая\"></p><p>ПОСЛЕ_КАРТИНКИ</p>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "тело с высокой картинкой разложено");

        var geom = await pane.EvaluateAsync(
            "(function(){var img=document.querySelector('#pages img');if(!img)return 'нет';" +
            "var r=img.getBoundingClientRect(),c=img.closest('.content').getBoundingClientRect();" +
            "return [r.width,r.height,c.height,img.naturalWidth,img.naturalHeight].join('|');})()");
        var parts = (geom ?? string.Empty).Split('|');
        Assert.Equal(5, parts.Length);
        static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var drawnWidth = D(parts[0]);
        var drawnHeight = D(parts[1]);
        var contentHeight = D(parts[2]);
        Assert.True(drawnHeight > 100 && drawnHeight <= contentHeight + 1, "высокая картинка ужата до полезной высоты: " + geom);
        Assert.True(drawnWidth > 0 && Math.Abs(drawnWidth / drawnHeight - D(parts[3]) / D(parts[4])) < 0.02, "пропорции картинки сохранены: " + geom);
        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').textContent.indexOf('ДО_КАРТИНКИ') < document.getElementById('pages').textContent.indexOf('ПОСЛЕ_КАРТИНКИ'))"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ПОСЛЕ_КАРТИНКИ').length - 1"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "ужатая картинка не считается переполнением: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_OversizedImage_IsScaledToContentBox");
    }

    /// <summary>Неделимый блок выше листа — последняя мера: лист увеличивается, содержимое не
    /// обрезается, ditaLayoutReport().overflow содержит запись об enlarged, строка состояния предупреждает.</summary>
    [AvaloniaFact]
    public async Task LivePages_UnbreakableBlock_EnlargesSheet_AndReports()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var baseHeight = double.Parse(await pane.EvaluateAsync("document.querySelector('.sheet').offsetHeight") ?? "0", CultureInfo.InvariantCulture);
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(
            "<p>ДО_ВЫСОКОГО</p><div class=\"oversize\" style=\"height:400mm\"></div><p>ПОСЛЕ_ВЫСОКОГО</p>"));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "документ разложен");
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        Assert.True(overflow.GetArrayLength() >= 1 && overflow[0].GetProperty("kind").GetString() == "enlarged",
            "диагностика сообщает об увеличении листа: " + report);
        Assert.Equal("DIV", overflow[0].GetProperty("tag").GetString());
        var height = double.Parse(await pane.EvaluateAsync("document.querySelector('.oversize').closest('.sheet').offsetHeight") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(height > baseHeight + 900, $"лист вырос под блок 400 мм ({baseHeight} → {height})");
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ПОСЛЕ_ВЫСОКОГО').length - 1"));
        await AssertNoClippingAsync(pane);
        Assert.True(await WaitStatusAsync(pane, s => s.Contains('1')), "строка состояния сообщает об увеличении листа: " + pane.StatusText);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_UnbreakableBlock_EnlargesSheet_AndReports");
    }

    private static async Task<bool> WaitStatusAsync(PreviewPane pane, Func<string, bool> done, int tries = 60)
    {
        for (var i = 0; i < tries; i++)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            if (done(pane.StatusText))
            {
                return true;
            }
        }

        return false;
    }
```

(Для `LivePages_UnbreakableBlock_EnlargesSheet_AndReports` строка состояния проверяется после тика таймера страниц ~0,3 с; сообщение — `Loc.T("Preview_LivePagesEnlargedSheet", 1)` и содержит число `1`.)

- [ ] **Step 3: Убедиться, что тесты падают.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
```
Expected: FAIL — нет `placeOversized`, `cutOffsets`, `fitImages`, `growSheetToContent`, `layoutWarnings`; `placeWhole` ещё есть.

```powershell
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$env:DITASTUDIO_CEF_TESTS = "1"
$log = "TestResults\cef-task2-fail.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_PreFigcaptionAndLongWord_AreSplit_WithoutClipping|FullyQualifiedName~CefPreviewTests.LivePages_OversizedImage_IsScaledToContentBox|FullyQualifiedName~CefPreviewTests.LivePages_UnbreakableBlock_EnlargesSheet_AndReports" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Failed!|CEF:RAN '
```
Expected: FAIL: `overflow` в отчёте ещё нет; текст/`pre`/подпись/слово обрезаются или не имеют `.cont`; высокая картинка/блок обрезаются. Маркеров нет.

- [ ] **Step 4: Заменить `placeWhole`/`SPLITTABLE` на безопасную раскладку (`Script`).**

4.1. В `Build` в блок CSS `#paged-css` (рядом со строками `.sheet .cont`/`list-style:none`) добавьте перенос длинных строк и слов только в области текста:

```csharp
          .Append(".sheet main pre,.sheet main .codeblock,.sheet main .screen,.sheet main .msgblock,.sheet main .pre{white-space:pre-wrap;overflow-wrap:anywhere;overflow:visible;}\n")
          .Append(".sheet main p,.sheet main li,.sheet main dd,.sheet main dt,.sheet main h1,.sheet main h2,.sheet main h3,.sheet main h4,.sheet main h5,.sheet main h6,.sheet main figcaption{overflow-wrap:anywhere;}\n")
```

4.2. Замените блок `SPLITTABLE = /^(P|LI|DD|DT|BLOCKQUOTE|H[1-6]|DIV)$/; ... function wordCount ... function wordStart ... function cutClone ... function placeHead ... function placeWhole` на:

```js
          // Где можно резать текстовый блок: смещения в его textContent. Для PRE — концы строк,
          // иначе — концы слов; если слово одно (длинный идентификатор/URL) — между символами.
          function cutOffsets(el) {
            var text = el.textContent, out = [], i, re, m;
            if (el.tagName === 'PRE' && text.indexOf('\n') >= 0) {
              for (i = 0; i < text.length; i++) {
                if (text.charAt(i) === '\n' && i + 1 < text.length) { out.push(i + 1); }
              }
              if (out.length) { return out; }
            }
            re = /\s+/g;
            while ((m = re.exec(text))) {
              if (m.index > 0 && re.lastIndex < text.length) { out.push(re.lastIndex); }
            }
            if (!out.length) {
              for (i = 1; i < text.length; i++) { out.push(i); }
            }
            return out;
          }

          // Текстовый узел и смещение в клоне блока для смещения в исходном textContent.
          function textPosition(root, offset) {
            var walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, null), node, seen = 0;
            while ((node = walker.nextNode())) {
              if (seen + node.data.length >= offset) { return { node: node, offset: offset - seen }; }
              seen += node.data.length;
            }
            return null;
          }

          // Первые offset символов (head) или всё после них (tail). Range сохраняет разметку
          // (b, a, span, li, ul), открытые на границе; у продолжения нет id и есть класс cont.
          function cutAt(el, offset, head) {
            var c = el.cloneNode(true), at = textPosition(c, offset);
            if (!at) { return head ? c : null; }
            var r = document.createRange();
            if (head) { r.setStart(at.node, at.offset); r.setEnd(c, c.childNodes.length); }
            else { r.setStart(c, 0); r.setEnd(at.node, at.offset); }
            r.deleteContents();
            if (!head) { c.removeAttribute('id'); c.classList.add('cont'); }
            return c;
          }

          // Любой текстовый блок (p, li, pre, подпись, dd, h1..h6, div с текстом…) режется, кроме
          // атомарных элементов и табличных частей: таблицы — отдельной моделью (placeTable).
          function splittable(el) {
            if (el.nodeType !== 1) { return false; }
            if (/^(IMG|SVG|CANVAS|VIDEO|AUDIO|IFRAME|OBJECT|EMBED|HR|BR|TABLE|THEAD|TBODY|TFOOT|TR|TD|TH|COLGROUP|COL|INPUT|SELECT|TEXTAREA|BUTTON)$/.test(el.tagName)) { return false; }
            if (el.querySelector('table')) { return false; }
            return cutOffsets(el).length > 0;
          }

          // Ставит на лист столько единиц (слов/строк/символов) блока, сколько помещается;
          // возвращает остаток (null — блок поставлен целиком, сам блок — ничего не влезло).
          function placeHead(el) {
            var cuts = cutOffsets(el), parent = host(), lo = 1, hi = cuts.length, best = 0;
            var minUnits = Math.min(cuts.length, 4); // одну-две строки внизу листа не оставляем
            while (lo <= hi) {
              var mid = (lo + hi) >> 1, part = cutAt(el, cuts[mid - 1], true);
              parent.appendChild(part);
              var notes = addFootnotes(part), ok = fits();
              removeFootnotes(notes);
              parent.removeChild(part);
              if (ok) { best = mid; lo = mid + 1; } else { hi = mid - 1; }
            }
            if (best === 0 || (best < minUnits && !(placed === 0 && best > 0))) { return el; }
            var headPart = cutAt(el, cuts[best - 1], true);
            parent.appendChild(headPart);
            addFootnotes(headPart);
            placed++;
            markBlockStart();
            noteIds(headPart, sheets.length);
            return cutAt(el, cuts[best - 1], false);
          }

          // Диагностика последней меры: что пришлось ставить с увеличением листа.
          var layoutWarnings = [];
          function warnLayout(kind, el) {
            layoutWarnings.push({ kind: kind, tag: el.tagName, cls: String(el.className || '').slice(0, 60),
              text: String(el.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 60) });
          }

          // Последняя мера: блок не делится и не уменьшается. Ставим как есть, увеличивая лист;
          // молчаливое обрезание запрещено, факт виден в ditaLayoutReport().overflow.
          function placeOversized(node) {
            var single = node.cloneNode(true);
            host().appendChild(single);
            addFootnotes(single);
            placed++;
            markBlockStart();
            noteIds(single, sheets.length);
            growSheetToContent();
            warnLayout('enlarged', node);
          }

          // Лист (и область текста) растягивается на фактический перелив, чтобы содержимое
          // осталось видимым; колонтитул снизу остаётся внутри листа.
          function growSheetToContent() {
            var need = content.scrollHeight;
            if (need <= content.clientHeight + 0.5) { return; }
            var delta = need - content.clientHeight;
            content.style.height = (content.clientHeight + delta) + 'px';
            sheet.style.height = (sheet.offsetHeight + delta) + 'px';
          }

          // Картинка (или блок с картинками) выше/шире полезной области: копия с явной шириной
          // и height:auto масштабируется с сохранением пропорций до maxWidth × maxHeight.
          function fitImages(node, maxWidth, maxHeight) {
            var isImg = node.tagName === 'IMG';
            var imgs = isImg ? [node] : Array.prototype.slice.call(node.querySelectorAll('img'));
            if (!imgs.length) { return node; }
            var copy = null;
            for (var i = 0; i < imgs.length; i++) {
              var r = imgs[i].getBoundingClientRect();
              if (!r.width || !r.height || (r.width <= maxWidth && r.height <= maxHeight)) { continue; }
              if (!copy) { copy = node.cloneNode(true); }
              var target = isImg ? copy : copy.querySelectorAll('img')[i];
              var k = Math.min(maxWidth / r.width, maxHeight / r.height, 1);
              target.style.width = Math.floor(r.width * k) + 'px';
              target.style.height = 'auto';
              target.style.maxWidth = maxWidth + 'px';
              target.style.maxHeight = maxHeight + 'px';
            }
            return copy || node;
          }
```

4.3. Замените `keepsWithNext` на вариант без `wordCount`/`cutClone`:

```js
          function keepsWithNext(heading, next) {
            var test;
            if (splittable(next)) {
              var cuts = cutOffsets(next);
              test = cutAt(next, cuts[Math.min(cuts.length, 12) - 1], true);
            } else {
              test = next.cloneNode(true);
            }
            var h = heading.cloneNode(true), p = host();
            p.appendChild(h); p.appendChild(test);
            var ok = fits();
            p.removeChild(test); p.removeChild(h);
            return ok;
          }
```

4.4. Замените `place(node)` целиком на версию без `placeWhole` (ветку `TABLE` добавит Task 3; здесь её ещё нет):

```js
          function place(node) {
            if (node.nodeType === 3) {
              if (node.textContent.trim() !== '') { host().appendChild(node.cloneNode(true)); markBlockStart(); }
              return;
            }
            if (node.nodeType !== 1) { return; }
            var tag = node.tagName;
            if (placed > 0 && breaksBefore(node)) { nextSheet(); }
            var clone = node.cloneNode(true);
            var parent = host();
            parent.appendChild(clone);
            var notes = addFootnotes(clone);
            if (fits()) { placed++; markBlockStart(); noteIds(clone, sheets.length); return; }
            removeFootnotes(notes);
            parent.removeChild(clone);

            if (CONTAINERS.test(tag) && elementChildren(node).length > 0) {
              var entry = { src: node, el: null, head: null, done: 0 };
              var w = shallow(node, entry);
              parent.appendChild(w);
              entry.el = w;
              stack.push(entry);
              noteOwnId(node, sheets.length); // обёртка без id — но цель ссылки/оглавления начинается здесь
              placeKids(node, entry);
              stack.pop();
              return;
            }

            // Слишком большая картинка / блок с ней ужимается по полезной области (ширина и высота);
            // дальше режем уже уменьшенную копию, чтобы стили не потерялись в cutAt.
            var fitted = fitImages(node, content.clientWidth, content.clientHeight);
            if (fitted !== node) {
              node = fitted;
              var fit = node.cloneNode(true);
              parent.appendChild(fit);
              var fitNotes = addFootnotes(fit);
              if (fits()) { placed++; markBlockStart(); noteIds(fit, sheets.length); return; }
              removeFootnotes(fitNotes);
              parent.removeChild(fit);
            }

            // Любой текстовый блок не обрезается краем листа: часть — на этом листе, остаток — на следующих.
            if (splittable(node)) {
              var rest = placeHead(node);
              while (rest) {
                if (rest === node && placed === 0) { placeOversized(node); break; } // даже первая единица не влезает в пустой лист
                if (rest === node) { nextSheet(); continue; }                      // в остаток листа не влезло ничего — на новый лист
                nextSheet();
                var whole = rest.cloneNode(true);
                host().appendChild(whole);
                var wholeNotes = addFootnotes(whole);
                if (fits()) { placed++; markBlockStart(); noteIds(whole, sheets.length); break; }
                removeFootnotes(wholeNotes);
                host().removeChild(whole);
                var more = placeHead(rest);
                if (more === rest) { placeOversized(rest); break; }                // на пустом листе не влезает и единица
                rest = more;
              }
              return;
            }

            if (placed > 0) { nextSheet(); }
            var single = node.cloneNode(true);
            parent = host();
            parent.appendChild(single);
            var singleNotes = addFootnotes(single);
            if (fits()) { placed++; markBlockStart(); noteIds(single, sheets.length); return; }
            removeFootnotes(singleNotes);
            parent.removeChild(single);
            placeOversized(node); // не помещается даже на пустом листе и неделим
          }
```

4.5. В `layoutNow()` (Task 1) перед `var started = performance.now();` добавьте `layoutWarnings = [];`. В `window.ditaLayoutReport` добавьте поле `overflow: layoutWarnings.slice()`.

- [ ] **Step 5: Показать диагностику в строке состояния `PreviewPane`.**

5.1. В `Strings.resx` рядом с `Preview_PagesLive` добавьте:

```xml
  <data name="Preview_LivePagesEnlargedSheet" xml:space="preserve">
    <value>Some content did not fit the page: the sheet was enlarged to fit it (items: {0}).</value>
  </data>
```
В `Strings.ru.resx` там же:

```xml
  <data name="Preview_LivePagesEnlargedSheet" xml:space="preserve">
    <value>Часть содержимого не поместилась на лист: лист увеличен под неё (элементов: {0}).</value>
  </data>
```

5.2. В `PreviewPane` рядом с `_notifyPending` добавьте `private string _layoutWarning = string.Empty;`. В `ShowPagesAsync` после `_status.Text = string.Empty;` (перед `_pagedFile = path;`) добавьте `_layoutWarning = string.Empty;`. В `OnPageTick` замените

```csharp
            var value = await EvaluateAsync("ditaCurrentPage() + '|' + ditaPageCount()");
            if (value is null)
            {
                return;
            }

            var parts = value.Split('|');
            if (parts.Length == 2)
            {
                _pageBox.Text = parts[0];
                _pageTotal.Text = " / " + parts[1];
            }
```

на:

```csharp
            var value = await EvaluateAsync("ditaCurrentPage() + '|' + ditaPageCount() + '|' + (window.ditaLayoutReport ? ditaLayoutReport().overflow.length : 0)");
            if (value is null)
            {
                return;
            }

            var parts = value.Split('|');
            if (parts.Length >= 2)
            {
                _pageBox.Text = parts[0];
                _pageTotal.Text = " / " + parts[1];
                var warnings = parts.Length == 3 && int.TryParse(parts[2], out var count) ? count : 0;
                var warning = warnings > 0 ? Loc.T("Preview_LivePagesEnlargedSheet", warnings) : string.Empty;
                if (_status.Text == _layoutWarning)
                {
                    _status.Text = warning; // не затираем ошибку сборки/печати, показываем только свою диагностику
                }
                _layoutWarning = warning;
            }
```

- [ ] **Step 6: Прогнать тесты — PASS с маркерами, затем регрессию.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$env:DITASTUDIO_CEF_TESTS = "1"
$log = "TestResults\cef-task2.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_PreFigcaptionAndLongWord_AreSplit_WithoutClipping|FullyQualifiedName~CefPreviewTests.LivePages_OversizedImage_IsScaledToContentBox|FullyQualifiedName~CefPreviewTests.LivePages_UnbreakableBlock_EnlargesSheet_AndReports" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'CEF:RAN |Passed!|Failed!'
```
Expected: PASS и три маркера `CEF:RAN`. Затем `dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePagedPreview_|FullyQualifiedName~CefPreviewTests.LivePages_"` (с `$env:DITASTUDIO_CEF_TESTS = "1"`) — все прежние живые страницы зелёные. Проверьте, что в логе нет предупреждений компилятора о новых членах.

- [ ] **Step 7: Коммит.**

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs src/DitaStudio.Desktop/Preview/PreviewPane.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Tests/PagedPreviewChecks.cs tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs
git commit -m "fix(preview): не обрезать текст и картинки, делить блоки и сообщать об увеличении листа"
```

### Task 3: Модель сетки таблицы, фиксированные ширины колонок, разрывы по строкам с ячейками-продолжениями

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs` — `Script`: `rowSection`, `buildTableGrid`, `tableColumnWidths`, `tableShell`, `tableRow`, `appendTableRows`, `finalizeTableFragment`, `startTableFragment`, `breakTableFragment`, `placeTallTableRow` (пока последняя мера), `placeTable`; ветка `TABLE` в `place`; удалить `entry.head = c` из `placeKids`.
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs`, `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs`.

**Interfaces:**
- Produces (JS):
  - `buildTableGrid(table):Model`, где `Model = { table, rows:[{tr, section:'head'|'body'|'foot', cells:Cell[]}], grid:Cell|null[][], cols, headCount, groups:[{start,end}], groupOf:number[], thead:Element|null }`; `Cell = { el, row, col, colSpan, rowSpan, section }`; `grid[r][c]` — ячейка (в том числе начатая в строке выше), занимающая колонку; `rowSpan` усечён по числу строк таблицы.
  - `tableColumnWidths(table, model):number[]` — px, один раз по полной таблице в `#src`.
  - `tableShell(src, widths):Element` — `<table>` без строк, `style.tableLayout='fixed'`, `style.width='100%'`, `<colgroup>` из долей `widths`.
  - `tableRow(state, r):Element` — строка для фрагмента (`state.start === r` — добавляет `[data-paged-cont="cell"]`-ячейки для rowspan сверху); у `tr` и ячеек есть несериализуемое свойство `__pagedRow`/`__pagedRec` для `finalizeTableFragment`.
  - `appendTableRows(state, toExclusive):boolean` — пробует добавить строки `state.next .. toExclusive-1`; при неудаче убирает их и возвращает `false`.
  - `startTableFragment(state)`, `breakTableFragment(state)`, `finalizeTableFragment(state, endRow)`; `state = { src, model, widths, next, start, fragment, tbody, fragmentCount }`.
  - `placeTable(node):void`; в `place(node)` до ветки `CONTAINERS`: `if (tag === 'TABLE') { placeTable(node); return; }`.
- Consumes: Task 2 (`placeOversized`, `growSheetToContent`, `warnLayout`, `cutOffsets`/`cutAt`), прежние `fits`, `host`, `nextSheet`, `noteIds`, `noteOwnId`, `markBlockStart`, `placed`, `sheets`.
- Поведение, которое обязано сохраниться: таблица, целиком помещающаяся в остаток листа, остаётся одним куском (быстрый путь `place` без изменений); нумерация/якоря/сноски в ячейках (Task 4 добавляет деление) не ломаются.

- [ ] **Step 1: Падающие статические проверки.**

```csharp
        Check(api.Contains("function buildTableGrid", StringComparison.Ordinal), "таблица анализируется как сетка строк/колонок с colspan/rowspan");
        Check(api.Contains("function tableColumnWidths", StringComparison.Ordinal) && api.Contains("tableLayout = 'fixed'", StringComparison.Ordinal), "ширины колонок измеряются один раз и фиксируются на фрагментах");
        Check(api.Contains("data-paged-cont", StringComparison.Ordinal), "ячейки-продолжения помечаются");
        Check(api.Contains("function placeTable", StringComparison.Ordinal), "таблица раскладывается по строкам своей моделью");
        Check(!api.Contains("entry.head = c", StringComparison.Ordinal), "шапка больше не назначается после попытки размещения строки");
```

- [ ] **Step 2: Падающие Chromium-тесты Task 3.**

Первый тест — `rowspan`+`colspan` через границу, автоширины, продолжения:

```csharp
    /// <summary>Таблица из 200 строк: ячейка rowspan=120 colspan=2 пересекает листы; продолжения
    /// занимают те же колонки, обычные ячейки не сдвигаются, границы колонок одинаковы на всех
    /// фрагментах, текст каждой строки встречается один раз, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_RowspanAndColspan_StayOnColumnsAcrossSheets()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sb = new System.Text.StringBuilder();
        sb.Append("<p>ДО_ТАБЛИЦЫ</p><table><tbody>");
        sb.Append("<tr><td rowspan=\"120\" colspan=\"2\">ДВОЙНОЙ_СПАН</td><td>КОЛ2_000</td><td>КОЛ3_000</td></tr>");
        for (var i = 1; i < 120; i++)
        {
            sb.Append($"<tr><td>КОЛ2_{i:000}</td><td>КОЛ3_{i:000}</td></tr>");
        }

        for (var i = 120; i < 200; i++)
        {
            sb.Append($"<tr><td>КОЛ0_{i:000}</td><td>КОЛ1_{i:000}</td><td>КОЛ2_{i:000}</td><td>КОЛ3_{i:000}</td></tr>");
        }

        sb.Append("</tbody></table><p>ПОСЛЕ_ТАБЛИЦЫ</p>");
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(sb.ToString()));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица разложена");
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 3), "таблица занимает несколько фрагментов");
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "return t.style.tableLayout==='fixed'&&t.querySelectorAll(':scope > colgroup > col').length===4;})"));
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages tbody tr:first-child [data-paged-cont=\"cell\"]').length") ?? "0") >= 2,
            "на каждом следующем фрагменте есть ячейка-продолжение span-ячейки");

        // Левая граница ячеек колонок 2 и 3 (относительно таблицы) одинакова на всех фрагментах и листах.
        var colsProbe =
            "(function(){var seen={};var bad=[];var tables=document.querySelectorAll('#pages table');" +
            "Array.prototype.forEach.call(tables,function(t){var base=t.getBoundingClientRect().left;" +
            "Array.prototype.forEach.call(t.querySelectorAll('td'),function(td){var m=/^(КОЛ2|КОЛ3)_/.exec(td.textContent.trim());if(!m)return;" +
            "var x=Math.round(td.getBoundingClientRect().left-base);var key=m[1];" +
            "if(!(key in seen))seen[key]=x;else if(Math.abs(seen[key]-x)>1.5)bad.push(key+':'+seen[key]+'/'+x);});});" +
            "return bad.length?bad.slice(0,5).join(','):'ok';})()";
        Assert.Equal("ok", await pane.EvaluateAsync(colsProbe));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ДВОЙНОЙ_СПАН').length - 1"));
        foreach (var marker in new[] { "КОЛ2_000", "КОЛ3_000", "КОЛ2_120", "КОЛ0_150", "КОЛ1_199", "КОЛ3_199" })
        {
            Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("true", await pane.EvaluateAsync("String(document.getElementById('pages').textContent.indexOf('ПОСЛЕ_ТАБЛИЦЫ') > document.getElementById('pages').textContent.indexOf('КОЛ3_199'))"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "таблица уложена без последней меры: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_RowspanAndColspan_StayOnColumnsAcrossSheets");
    }
```

Второй тест — автоширины и явные `<colgroup>` один раз на фрагмент:

```csharp
    /// <summary>Без colwidth (автоширины) и с явным colgroup доли колонок одинаковы на всех
    /// фрагментах таблицы; доли явного colgroup сохраняются.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_AutoAndExplicitWidths_AreFixedOnFragments()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sb = new System.Text.StringBuilder();
        sb.Append("<table><tbody>");
        for (var i = 0; i < 140; i++)
        {
            sb.Append($"<tr><td>ШИРОКАЯ_КОЛОНКА_{i:000} " + string.Concat(Enumerable.Repeat("длинный текст ", 6)) + "</td><td>УЗКАЯ</td><td>СРЕДНЯЯ_КОЛОНКА</td></tr>");
        }

        sb.Append("</tbody></table>");

        async Task<string> ColumnWidthsAsync()
        {
            return (await pane.EvaluateAsync(
                "(function(){var out=[];Array.prototype.forEach.call(document.querySelectorAll('#pages table'),function(t){" +
                "var row=Array.prototype.find.call(t.querySelectorAll('tbody tr'),function(r){return r.children.length===3;});if(!row)return;" +
                "var w=t.getBoundingClientRect().width;out.push([0,1,2].map(function(i){return (row.children[i].getBoundingClientRect().width/w).toFixed(3);}).join('/'));});" +
                "return out.join(';');})()")) ?? string.Empty;
        }

        async Task WaitLayoutAsync(int was)
        {
            Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
            {
                if (value is null) { return false; }
                using var d = JsonDocument.Parse(value);
                return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > was;
            }), "раскладка завершена");
        }

        var was = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(sb.ToString()));
        await WaitLayoutAsync(was);
        var autoAll = (await ColumnWidthsAsync()).Split(';', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(autoAll.Length >= 2, "автоширины: несколько фрагментов, ширины: " + string.Join(" | ", autoAll));
        var auto = autoAll.Distinct().ToArray();
        Assert.Single(auto);

        var explicitBody = "<table><colgroup><col style=\"width:60%\"/><col style=\"width:25%\"/><col style=\"width:15%\"/></colgroup><tbody>" +
                           string.Concat(Enumerable.Range(0, 140).Select(i => $"<tr><td>ШИРОКАЯ_КОЛОНКА_{i:000} длинный текст длинный текст</td><td>УЗКАЯ</td><td>СРЕДНЯЯ</td></tr>")) +
                           "</tbody></table>";
        was = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "0", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(explicitBody));
        await WaitLayoutAsync(was);
        var shares = (await ColumnWidthsAsync()).Split(';', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        Assert.Single(shares);
        var parts = shares[0].Split('/').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        Assert.True(Math.Abs(parts[0] - 0.60) < 0.04 && Math.Abs(parts[1] - 0.25) < 0.04 && Math.Abs(parts[2] - 0.15) < 0.04,
            "доли явного colgroup сохраняются на фрагментах: " + shares[0]);
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_AutoAndExplicitWidths_AreFixedOnFragments");
    }
```

- [ ] **Step 3: Убедиться, что тесты падают.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$log = "TestResults\cef-task3-fail.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_RowspanAndColspan_StayOnColumnsAcrossSheets|FullyQualifiedName~CefPreviewTests.LivePages_Table_AutoAndExplicitWidths_AreFixedOnFragments" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Failed!|CEF:RAN '
```
Expected: статические проверки FAIL; в CEF — `table-layout` не `fixed`/нет `colgroup`/колонки текут при разрыве rowspan (либо прежний движок роняет/обрезает строку), маркеров нет.

- [ ] **Step 4: Реализовать модель сетки и фрагментацию строк в `Script`.**

4.1. Добавьте функции (перед `placeTable`, после `fitImages`):

```js
          function rowSection(tr) {
            var p = tr.parentNode;
            return p && p.tagName === 'THEAD' ? 'head' : p && p.tagName === 'TFOOT' ? 'foot' : 'body';
          }

          // Сетка таблицы по исходной таблице из #src. table.rows — только строки этой таблицы
          // (вложенные таблицы не входят). grid[r][c] — какая ячейка занимает колонку (включая
          // rowspan, начатый выше). Группы строк, связанные общим rowspan, считаются в пределах секции.
          function buildTableGrid(table) {
            var trs = Array.prototype.slice.call(table.rows);
            var rows = [], grid = [], cols = 0, r, c;
            for (r = 0; r < trs.length; r++) {
              var tr = trs[r], section = rowSection(tr), own = [];
              grid[r] = grid[r] || [];
              c = 0;
              for (var el = tr.firstElementChild; el; el = el.nextElementSibling) {
                if (el.tagName !== 'TD' && el.tagName !== 'TH') { continue; }
                while (grid[r][c]) { c++; }
                var cs = Math.max(1, parseInt(el.getAttribute('colspan') || '1', 10) || 1);
                var rs = Math.max(1, parseInt(el.getAttribute('rowspan') || '1', 10) || 1);
                rs = Math.min(rs, trs.length - r);
                var rec = { el: el, row: r, col: c, colSpan: cs, rowSpan: rs, section: section };
                for (var dr = 0; dr < rs; dr++) {
                  var g = grid[r + dr] || (grid[r + dr] = []);
                  for (var dc = 0; dc < cs; dc++) { g[c + dc] = rec; }
                }
                own.push(rec);
                c += cs;
                if (c > cols) { cols = c; }
              }
              rows.push({ tr: tr, section: section, cells: own });
            }
            for (r = 0; r < grid.length; r++) { cols = Math.max(cols, grid[r].length); }
            var headCount = 0;
            while (headCount < rows.length && rows[headCount].section === 'head') { headCount++; }
            var parent = [];
            for (r = 0; r < rows.length; r++) { parent[r] = r; }
            function find(x) { while (parent[x] !== x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            function union(a, b) { a = find(a); b = find(b); if (a !== b) { parent[Math.max(a, b)] = Math.min(a, b); } }
            for (r = 0; r < rows.length; r++) {
              for (var i = 0; i < rows[r].cells.length; i++) {
                var span = rows[r].cells[i];
                if (span.rowSpan < 2) { continue; }
                for (var k = span.row + 1; k < span.row + span.rowSpan; k++) {
                  if (rows[k].section !== rows[span.row].section) { break; }
                  union(span.row, k);
                }
              }
            }
            var groups = [], groupOf = [];
            for (r = 0; r < rows.length; r++) {
              if (r === 0 || find(r) !== find(r - 1) || rows[r].section !== rows[r - 1].section) {
                groups.push({ start: r, end: r + 1 });
              } else {
                groups[groups.length - 1].end = r + 1;
              }
              groupOf[r] = groups.length - 1;
            }
            var thead = null;
            for (r = 0; r < table.children.length; r++) {
              if (table.children[r].tagName === 'THEAD') { thead = table.children[r]; break; }
            }
            return { table: table, rows: rows, grid: grid, cols: cols, headCount: headCount,
                     groups: groups, groupOf: groupOf, thead: headCount > 0 ? thead : null };
          }

          // Ширины колонок один раз по полной таблице в #src (она шириной в область текста):
          // одиночные ячейки дают свои колонки; colspan-ячейки — сумму колонок; итог приводится
          // к фактической ширине таблицы. Дальше доли фиксируются в tableShell на каждом фрагменте.
          function tableColumnWidths(table, model) {
            var total = table.getBoundingClientRect().width, cols = model.cols;
            var widths = [], known = [], c, r, i, k;
            for (c = 0; c < cols; c++) { widths[c] = 0; known[c] = 0; }
            for (r = 0; r < model.rows.length; r++) {
              var cells = model.rows[r].cells;
              for (i = 0; i < cells.length; i++) {
                var rec = cells[i];
                if (rec.colSpan !== 1) { continue; }
                var w = rec.el.getBoundingClientRect().width;
                if (w > 0) { widths[rec.col] += w; known[rec.col]++; }
              }
            }
            var avg = 0, n = 0;
            for (c = 0; c < cols; c++) { if (known[c]) { widths[c] /= known[c]; avg += widths[c]; n++; } }
            avg = n ? avg / n : total / Math.max(1, cols);
            for (c = 0; c < cols; c++) { if (!known[c]) { widths[c] = avg; } }
            for (r = 0; r < model.rows.length; r++) {
              for (i = 0; i < model.rows[r].cells.length; i++) {
                var span = model.rows[r].cells[i];
                if (span.colSpan < 2) { continue; }
                var got = 0, want = span.el.getBoundingClientRect().width;
                for (c = span.col; c < Math.min(cols, span.col + span.colSpan); c++) { got += widths[c]; }
                if (got > 0 && want > 0) {
                  var f = want / got;
                  for (c = span.col; c < Math.min(cols, span.col + span.colSpan); c++) { widths[c] *= f; }
                }
              }
            }
            var sum = 0;
            for (c = 0; c < cols; c++) { sum += widths[c]; }
            if (sum > 0 && total > 0) { for (c = 0; c < cols; c++) { widths[c] *= total / sum; } }
            return widths;
          }

          // Каркас фрагмента: копия <table> без строк и старого colgroup; table-layout:fixed и
          // <colgroup> из долей измеренных ширин — все фрагменты получают одну геометрию колонок.
          function tableShell(src, widths) {
            var t = src.cloneNode(false);
            t.removeAttribute('style');
            t.style.tableLayout = 'fixed';
            t.style.width = '100%';
            var cg = document.createElement('colgroup'), total = 0, c;
            for (c = 0; c < widths.length; c++) { total += widths[c]; }
            for (c = 0; c < widths.length; c++) {
              var col = document.createElement('col');
              col.style.width = (total > 0 ? widths[c] / total * 100 : 100 / widths.length) + '%';
              cg.appendChild(col);
            }
            t.appendChild(cg);
            return t;
          }

          // Новый фрагмент на текущем листе: <table> с фиксированными ширинами, шапкой (если
          // была явная thead — она снята ДО раскладки в model.thead) и пустым tbody.
          function startTableFragment(state) {
            var table = tableShell(state.src, state.widths);
            if (state.model.thead) {
              var head = state.model.thead.cloneNode(true);
              if (state.fragmentCount > 0) {
                head.setAttribute('data-paged-repeat', 'head');
                head.setAttribute('aria-hidden', 'true');
              }
              table.appendChild(head);
            }
            table.appendChild(state.tbody = document.createElement('tbody'));
            host().appendChild(table);
            if (state.fragmentCount === 0) {
              noteOwnId(state.src, sheets.length);
              markBlockStart();
              if (table.querySelector(':scope > thead')) { noteIds(table.querySelector(':scope > thead'), sheets.length); }
            }
            state.fragment = table;
            state.start = state.next;
            state.fragmentCount++;
          }

          // Строка r для фрагмента. Строки фрагмента идут подряд; в первой строке фрагмента
          // (r === state.start) rowspan-ячейки, начавшиеся выше, получают пустые
          // ячейки-продолжения в тех же колонках (та же область, оформление, colspan).
          function tableRow(state, r) {
            var model = state.model, tr = model.rows[r].tr;
            var row = document.createElement('tr');
            row.__pagedRow = r;
            for (var a = 0; a < tr.attributes.length; a++) { row.setAttribute(tr.attributes[a].name, tr.attributes[a].value); }
            var emitted = {};
            for (var c = 0; c < model.cols; c++) {
              var rec = model.grid[r][c];
              if (!rec) { continue; }
              var key = rec.row + ':' + rec.col;
              if (emitted[key]) { continue; }
              emitted[key] = true;
              if (rec.row === r) {
                var cell = rec.el.cloneNode(true);
                cell.__pagedRec = rec;
                row.appendChild(cell);
              } else if (r === state.start) {
                var cont = rec.el.cloneNode(false);
                cont.removeAttribute('id');
                cont.removeAttribute('rowspan');
                cont.setAttribute('data-paged-cont', 'cell');
                cont.__pagedRec = rec;
                row.appendChild(cont);
              }
            }
            return row;
          }

          // Пробует добавить строки state.next .. toExclusive-1 в текущий фрагмент; при переполнении
          // убирает их и ничего не фиксирует (state.next не меняется).
          function appendTableRows(state, toExclusive) {
            var added = [];
            for (var r = state.next; r < toExclusive; r++) {
              var tr = tableRow(state, r);
              state.tbody.appendChild(tr);
              added.push(tr);
            }
            if (fits()) {
              for (var i = 0; i < added.length; i++) { noteIds(added[i], sheets.length); }
              markBlockStart();
              placed++;
              return true;
            }
            for (var j = added.length - 1; j >= 0; j--) { state.tbody.removeChild(added[j]); }
            return false;
          }

          // Закрывает фрагмент: rowspan ячеек, начатых в нём, усекается до его конца; у
          // продолжений rowspan — ровно на строки этого фрагмента. Логическая строка берётся из
          // row.__pagedRow (строки-сегменты Task 4 тоже ей помечены).
          function finalizeTableFragment(state, endRow) {
            if (!state.tbody) { return; }
            var trs = Array.prototype.slice.call(state.tbody.rows);
            for (var i = 0; i < trs.length; i++) {
              var r = trs[i].__pagedRow !== undefined ? trs[i].__pagedRow : state.start + i;
              var cells = trs[i].children;
              for (var k = 0; k < cells.length; k++) {
                var cell = cells[k], rec = cell.__pagedRec;
                if (!rec) { continue; }
                var span;
                if (rec.row === r) { span = Math.min(rec.rowSpan, endRow - rec.row); }
                else { span = Math.min(rec.row + rec.rowSpan, endRow) - state.start; }
                if (span > 1) { cell.setAttribute('rowspan', String(span)); }
                else { cell.removeAttribute('rowspan'); }
              }
            }
          }

          // Закрывает текущий фрагмент и начинает новый лист с новым фрагментом. Фрагмент без
          // строк тела (на листе осталась только шапка) убирается.
          function breakTableFragment(state) {
            if (!state.fragment) { return; }
            if (state.tbody.rows.length === 0) {
              state.fragment.parentNode.removeChild(state.fragment);
              state.fragment = null; state.tbody = null;
            } else {
              finalizeTableFragment(state, state.next);
            }
            nextSheet();
            startTableFragment(state);
          }

          // Task 4 заменит это делением по содержимому. Пока — последняя мера: строка, не
          // помещающаяся на пустом листе, ставится как есть с увеличением листа и диагностикой.
          function placeTallTableRow(state, r) {
            var tr = tableRow(state, r);
            state.tbody.appendChild(tr);
            noteIds(tr, sheets.length);
            markBlockStart();
            placed++;
            growSheetToContent();
            warnLayout('enlarged', tr);
          }

          // Фрагментация таблицы по строкам. Группа строк, связанная rowspan, переносится на
          // новый лист целиком, если там помещается; иначе — разрыв с ячейками-продолжениями.
          // Строка, не влезающая и в пустой лист, уходит в placeTallTableRow.
          function placeTable(node) {
            var model = buildTableGrid(node);
            if (!model.rows.length || model.cols === 0) { placeOversized(node); return; }
            var state = { src: node, model: model, widths: tableColumnWidths(node, model),
                          next: model.headCount, start: model.headCount,
                          fragment: null, tbody: null, fragmentCount: 0 };
            if (state.next >= model.rows.length) { placeOversized(node); return; } // таблица только из шапки
            startTableFragment(state);
            while (state.next < model.rows.length) {
              var r = state.next, g = model.groups[model.groupOf[r]];
              var groupStart = g.start === r && g.end > r + 1;
              var sheetBusy = state.tbody.rows.length > 0 || placed > 0;
              if (groupStart) {
                if (appendTableRows(state, g.end)) { state.next = g.end; continue; }
                if (sheetBusy) { breakTableFragment(state); continue; }
                // Группа выше листа целиком — раскладываем её по строкам.
              }
              if (appendTableRows(state, r + 1)) { state.next = r + 1; continue; }
              if (state.tbody.rows.length > 0 || placed > 0) { breakTableFragment(state); continue; }
              placeTallTableRow(state, r);
              state.next = r + 1;
            }
            finalizeTableFragment(state, state.next);
          }
```

4.2. В `placeKids` удалите строку `if (c.tagName === 'THEAD' && container.tagName === 'TABLE') { entry.head = c; }`. В `startSheet` ветка `if (stack[i].head) { ... }` пока остаётся (никогда не срабатывает; Task 5 удалит её и поле `head` вместе с `entry`).

4.3. В `place(node)` сразу после блока, снимающего неудачную копию (`parent.removeChild(clone);`), вставьте до ветки `CONTAINERS`:

```js
            if (tag === 'TABLE') { placeTable(node); return; }
```

- [ ] **Step 5: Прогнать тесты — PASS с маркерами; прежние CEF-тесты живых страниц зелёные.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$log = "TestResults\cef-task3.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_RowspanAndColspan_StayOnColumnsAcrossSheets|FullyQualifiedName~CefPreviewTests.LivePages_Table_AutoAndExplicitWidths_AreFixedOnFragments" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'CEF:RAN |Passed!|Failed!'
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePagedPreview_|FullyQualifiedName~CefPreviewTests.LivePages_" --logger "console;verbosity=detailed"
```
Expected: PASS, оба маркера `CEF:RAN`. Прежние `LivePagedPreview_SplitsTextIntoSheets_AndRecalculatesOnChange` (счётчик `ШАПКА` = числу фрагментов) и `LivePages_Footnotes_AtSheetBottom_ManyPages_SideBySide` зелёные: у них одна строка `thead` и она повторяется на каждом фрагменте.

- [ ] **Step 6: Коммит.**

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs tests/DitaStudio.Tests/PagedPreviewChecks.cs tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs
git commit -m "feat(preview): сетка таблицы, фиксированные колонки и продолжения rowspan на фрагментах"
```

---

### Task 4: Высокие строки и ячейки, деление по содержимому, вложенные таблицы

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs` — `Script`: `splitRowShell`, `placeTallTableRow` (заменяет последнюю меру Task 3), `restFor`/`cutCellToFit` — подбор префикса ячейки; рефакторинг драйвера таблицы в `tableBegin`/`tableNextFragment` для вложенных таблиц; `placeNestedTable` (см. Step 4).
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs`, `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs` (два теста).

**Interfaces:**
- Produces (JS):
  - `splitRowShell(state, r):Element` — `<tr>` той же строки с пустыми ячейками-оболочками всех её колонок (`rec.colSpan`, без `rowspan`, `__pagedRow = r`, `cell.__pagedRec = rec`); у ячеек, пришедших rowspan'ом сверху (`rec.row < r`), — `data-paged-cont="cell"`.
  - `placeTallTableRow(state, r):void` — заменяет Task 3-версию; делит строку на сегменты по страницам; если ячейку нельзя разрезать/она не влезает — `growSheetToContent()` + `warnLayout('enlarged', ...)` (уже поставленные сегменты не повторяются).
  - `tableBegin(table):TableCtx` и `tableNextFragment(ctx, hostEl):boolean` — драйвер Task 3, выделенный без изменения поведения. `true` возвращается только для вложенной таблицы (`ctx.nested`), чей фрагмент заполнил лист: нужен новый сегмент внешней строки; верхнеуровневая таблица сама переходит на новые листы (`breakTableFragment`) и доходит до конца с `false`. `hostEl` (или `null`) — куда ставить фрагмент; `ctx.hostEl` используется в `startTableFragment` как `(state.hostEl || host())`. У `ctx` появляются `nested:false`, `hostEl:null`, `tallHeader:false`.
  - `placeNestedTable(state, cellEl, k):boolean` — ставит в ячейку `k` очередной фрагмент вложенной таблицы из `state.nested[k]` (рекурсивно через `tableNextFragment`), возвращает `true`, если вложенная таблица закончилась в этом сегменте.
- Consumes: Task 2 `cutOffsets`, `cutAt`, `growSheetToContent`, `warnLayout`; Task 3 `buildTableGrid`, `tableColumnWidths`, `tableShell`, `tableRow`, `finalizeTableFragment`, `startTableFragment`, `breakTableFragment`, `state`; `fits`, `host`, `placed`, `noteIds`.
- Свойство `__pagedRow` у `tr` и `__pagedRec` у ячеек — как в Task 3; сегменты строки помечаются `__pagedSegment = r`.

- [ ] **Step 1: Падающие статические проверки.**

```csharp
        Check(api.Contains("function splitRowShell", StringComparison.Ordinal), "высокая строка делится на сегменты-оболочки тех же колонок");
        Check(api.Contains("function tableNextFragment", StringComparison.Ordinal) && api.Contains("function tableBegin", StringComparison.Ordinal), "драйвер таблицы переиспользуется вложенной таблицей");
        Check(api.Contains("function placeNestedTable", StringComparison.Ordinal), "вложенная таблица фрагментируется рекурсивно");
        Check(!api.Contains("Task 4 заменит", StringComparison.Ordinal), "временная последняя мера Task 3 для высокой строки заменена делением");
```

- [ ] **Step 2: Падающие Chromium-тесты Task 4.**

Тест high-row с несколькими ячейками (сегмент заканчивается по самой высокой; продолжения у остальных):

```csharp
    /// <summary>Строка выше листа режется по содержимому ячеек: сегменты на нескольких листах,
    /// текст всех ячеек на месте ровно по одному разу, у ячеек есть продолжения `.cont`,
    /// без увеличения листа и геометрического обрезания.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TallRow_IsSplitByCellContent()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var tall = "ЯЧЕЙКА_БОЛЬШАЯ_НАЧАЛО " + string.Concat(Enumerable.Repeat("очень много текста в ячейке ", 500)) + " ЯЧЕЙКА_БОЛЬШАЯ_КОНЕЦ";
        var shortCell = "КОРОТКАЯ_ЯЧЕЙКА_НАЧАЛО " + string.Concat(Enumerable.Repeat("короткий текст ", 30)) + " КОРОТКАЯ_ЯЧЕЙКА_КОНЕЦ";
        var body = "<table><tbody><tr><td>ЯЧЕЙКА_ВЫСОКАЯ</td><td>" + tall + "</td><td>" + shortCell + "</td></tr>" +
                   "<tr><td>ПОСЛЕ_СТРОКИ_1</td><td>ПОСЛЕ_СТРОКИ_2</td><td>ПОСЛЕ_СТРОКИ_3</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица разложена");
        Assert.True(await WaitAsync(pane, "ditaPageCount()", v => int.TryParse(v, out var n) && n >= 3), "высокая строка занимает несколько листов");
        var text = (await pane.EvaluateAsync("document.getElementById('pages').textContent.replace(/\\s+/g,'')")) ?? string.Empty;
        Assert.Contains("ЯЧЕЙКА_БОЛЬШАЯ_КОНЕЦ", text);
        Assert.Contains("КОРОТКАЯ_ЯЧЕЙКА_КОНЕЦ", text);
        Assert.Contains("ПОСЛЕ_СТРОКИ_3", text);
        Assert.Equal("true", await pane.EvaluateAsync(
            "String(document.getElementById('pages').textContent.split('ЯЧЕЙКА_ВЫСОКАЯ').length-1===1)"));
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages td.cont, #pages td .cont').length") ?? "0") >= 2,
            "у продолжений ячеек есть пометка cont");
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0") >= 3, "таблица повторяет оболочку на листах");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "высокая строка не потребовала увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TallRow_IsSplitByCellContent");
    }
```

Тест вложенной таблицы:

```csharp
    /// <summary>Высокая ячейка с вложенной таблицей: вложенная таблица режется своим движком
    /// (строки не теряются, оболочка повторяется), внешняя строка продолжается на следующем
    /// сегменте, обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_NestedTable_IsFragmentedRecursively()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var inner = new System.Text.StringBuilder("<table><tbody>");
        for (var i = 0; i < 90; i++)
        {
            inner.Append($"<tr><td>ВНУТРЕННЯЯ_СТРОКА_{i:000}</td><td>значение {i}</td></tr>");
        }

        inner.Append("</tbody></table>");
        var body = "<table><tbody><tr><td>ВНЕШНЯЯ_ЯЧЕЙКА_НАЧАЛО</td><td>" + inner + "<p>ПОСЛЕ_ВНУТРЕННЕЙ</p></td></tr>" +
                   "<tr><td>ВНЕШНЯЯ_СТРОКА_2</td><td>КОНЕЦ_ВНЕШНЕЙ</td></tr></tbody></table>";
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "вложенная таблица разложена");
        var text = (await pane.EvaluateAsync("document.getElementById('pages').textContent")) ?? string.Empty;
        foreach (var marker in new[] { "ВНУТРЕННЯЯ_СТРОКА_000", "ВНУТРЕННЯЯ_СТРОКА_045", "ВНУТРЕННЯЯ_СТРОКА_089", "ПОСЛЕ_ВНУТРЕННЕЙ", "КОНЕЦ_ВНЕШНЕЙ" })
        {
            Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table table').length") ?? "0") >= 2,
            "фрагменты вложенной таблицы внутри внешних фрагментов");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "вложенная таблица уложена без увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_NestedTable_IsFragmentedRecursively");
    }
```

- [ ] **Step 3: Убедиться, что тесты падают.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$log = "TestResults\cef-task4-fail.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_TallRow_IsSplitByCellContent|FullyQualifiedName~CefPreviewTests.LivePages_Table_NestedTable_IsFragmentedRecursively" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Failed!|CEF:RAN '
```
Expected: FAIL — строка выше листа сейчас увеличивает лист (`overflow` не пуст) и не имеет `.cont`; вложенная таблица либо увеличивает лист, либо теряет строки; статические проверки FAIL.

- [ ] **Step 4: Реализовать деление строки по ячейкам и рекурсию вложенной таблицы.**

4.1. Добавьте `splitRowShell` и замените `placeTallTableRow` (Task 3-версию) на делящую:

```js
          // Оболочка сегмента строки r: пустые ячейки тех же колонок (colspan сохранён).
          // Сначала идут СОБСТВЕННЫЕ ячейки строки — их индекс k совпадает с индексом в
          // model.rows[r].cells и rests[k]. Потом — оболочки-продолжения колонок, занятых
          // rowspan'ом сверху. rowspan вернёт последний сегмент (см. placeTallTableRow).
          function splitRowShell(state, r) {
            var model = state.model, row = document.createElement('tr');
            var src = model.rows[r].tr, i, c;
            row.__pagedRow = r;
            row.__pagedSegment = r;
            for (var a = 0; a < src.attributes.length; a++) { row.setAttribute(src.attributes[a].name, src.attributes[a].value); }
            for (i = 0; i < model.rows[r].cells.length; i++) {
              var own = model.rows[r].cells[i];
              var cell = own.el.cloneNode(false);
              cell.removeAttribute('rowspan');
              cell.removeAttribute('id');
              cell.__pagedRec = own;
              cell.__pagedSpan = own;
              row.appendChild(cell);
            }
            var seen = {};
            for (c = 0; c < model.cols; c++) {
              var rec = model.grid[r][c];
              if (!rec || rec.row >= r) { continue; }
              var key = rec.row + ':' + rec.col;
              if (seen[key]) { continue; }
              seen[key] = true;
              var cont = rec.el.cloneNode(false);
              cont.removeAttribute('rowspan');
              cont.removeAttribute('id');
              cont.setAttribute('data-paged-cont', 'cell');
              cont.__pagedRec = null;
              cont.__pagedSpan = rec;
              row.appendChild(cont);
            }
            return row;
          }

          // Строка r не помещается даже на пустом листе: делим её содержимое на сегменты по
          // страницам. В каждом сегменте у каждой ячейки — максимальный префикс, помещающийся в
          // остаток листа (двоичный поиск по cutOffsets); высоту сегмента задаёт самая высокая
          // ячейка, остальные получают продолжение на следующем. Если ячейка неделима/не влезает
          // и после нарезки — она ставится целиком, лист увеличивается, пишется диагностика.
          // Вложенная таблица ячейки (первый её блок) идёт драйвером tableBegin/tableNextFragment.
          function placeTallTableRow(state, r) {
            var model = state.model, recs = model.rows[r].cells, i;
            var rests = [];
            for (i = 0; i < recs.length; i++) { rests.push(recs[i].el); }
            var segment = 0;
            while (true) {
              if (segment > 0) {
                finalizeTableFragment(state, state.next);
                nextSheet();
                startTableFragment(state);
              }
              var row = splitRowShell(state, r);
              state.tbody.appendChild(row);
              var wrote = 0;
              for (var k = 0; k < rests.length; k++) {
                var cell = row.children[k];
                if (state.nested[k]) {
                  // Прошлый сегмент оставил незаконченную вложенную таблицу: её продолжение.
                  placeNestedTable(state, cell, k);
                  wrote++;
                  continue;
                }
                var src = rests[k];
                if (!src) { continue; }
                if (src.querySelector('table')) {
                  // Вложенная таблица — первый блок ячейки: её куски строит драйвер таблицы.
                  // Из рабочей копии ячейки таблицу убираем; хвост после неё (если есть) уйдёт
                  // в новые сегменты, когда вложенная таблица закончится.
                  var restClone = src.cloneNode(true);
                  var innerEl = restClone.querySelector('table');
                  innerEl.parentNode.removeChild(innerEl);
                  rests[k] = restClone.textContent.trim() !== '' || restClone.querySelector('*') ? restClone : null;
                  state.nested[k] = tableBegin(src.querySelector('table'));
                  state.nested[k].nested = true;
                  placeNestedTable(state, cell, k);
                  wrote++;
                  continue;
                }
                var cuts = cutOffsets(src), best = 0;
                if (cuts.length) {
                  var lo = 1, hi = cuts.length;
                  while (lo <= hi) {
                    var mid = (lo + hi) >> 1;
                    cell.innerHTML = '';
                    cell.appendChild(cutAt(src, cuts[mid - 1], true));
                    if (fits()) { best = mid; lo = mid + 1; } else { hi = mid - 1; }
                  }
                }
                cell.innerHTML = '';
                if (best > 0) {
                  cell.appendChild(cutAt(src, cuts[best - 1], true));
                  rests[k] = cutAt(src, cuts[best - 1], false);
                  wrote++;
                } else {
                  // Нет точек разреза или даже первая единица не влезает: последняя мера для ячейки.
                  cell.appendChild(src.cloneNode(true));
                  growSheetToContent();
                  warnLayout('enlarged', src);
                  rests[k] = null;
                  wrote++;
                }
              }
              if (wrote === 0) { break; }
              noteIds(row, sheets.length);
              markBlockStart();
              placed++;
              var left = 0;
              for (i = 0; i < rests.length; i++) { if (rests[i]) { left++; } }
              if (left === 0) { break; }
              segment++;
            }

            // Сегменты — одна логическая строка r: finalize не должен пересчитывать их rowspan.
            // Последнему сегменту возвращаем исходные охваты (свои rowspan и продолжения сверху).
            var trs = Array.prototype.slice.call(state.tbody.rows), segments = [];
            for (i = 0; i < trs.length; i++) {
              if (trs[i].__pagedSegment !== r) { continue; }
              segments.push(trs[i]);
              for (var ci = 0; ci < trs[i].children.length; ci++) {
                trs[i].children[ci].__pagedRec = null; // finalize не трогает rowspan сегментов
              }
            }
            var last = segments[segments.length - 1];
            if (last) {
              for (i = 0; i < last.children.length; i++) {
                var sc = last.children[i].__pagedSpan;
                if (!sc) { continue; }
                var span = sc.row === r ? sc.rowSpan : Math.min(sc.row + sc.rowSpan, model.rows.length) - r;
                if (span > 1) { last.children[i].setAttribute('rowspan', String(span)); }
              }
            }
          }
```

4.2. Выделите драйвер таблицы для рекурсии. В Task 3 `placeTable` уже содержит всю логику; вынесите её в две функции:

```js
          // Начало таблицы: модель, ширины, состояние. Ничего не ставит на лист.
          function tableBegin(table) {
            var model = buildTableGrid(table);
            return { src: table, model: model, widths: tableColumnWidths(table, model),
                     next: model.headCount, start: model.headCount,
                     fragment: null, tbody: null, fragmentCount: 0, nested: {}, hostEl: null, tallHeader: false };
          }

          // Продолжает таблицу на ТЕКУЩЕМ листе (фрагмент открывает startTableFragment):
          // ставит строки, при заполнении листа сам зовёт breakTableFragment (закрыть фрагмент,
          // nextSheet, новый фрагмент) и продолжает. Возвращает true только для вложенной
          // таблицы (ctx.nested): её фрагмент заполнился, нужен новый сегмент внешней строки;
          // верхнеуровневая таблица доходит до конца и возвращает false. hostEl — куда ставить
          // фрагмент (ячейка для вложенной таблицы; null — обычный host()).
          function tableNextFragment(ctx, hostEl) {
            ctx.hostEl = hostEl || null;
            if (!ctx.fragment) { startTableFragment(ctx); }
            while (ctx.next < ctx.model.rows.length) {
              var r = ctx.next, g = ctx.model.groups[ctx.model.groupOf[r]];
              var groupStart = g.start === r && g.end > r + 1;
              var sheetBusy = ctx.tbody.rows.length > 0 || (!ctx.nested && placed > 0);
              if (groupStart) {
                if (appendTableRows(ctx, g.end)) { ctx.next = g.end; continue; }
                if (sheetBusy) {
                  if (ctx.nested) { finalizeTableFragment(ctx, ctx.next); return true; }
                  breakTableFragment(ctx); continue; // breakTableFragment сам открывает новый лист и фрагмент
                }
              }
              if (appendTableRows(ctx, r + 1)) { ctx.next = r + 1; continue; }
              if (sheetBusy) {
                if (ctx.nested) { finalizeTableFragment(ctx, ctx.next); return true; }
                breakTableFragment(ctx); continue;
              }
              placeTallTableRow(ctx, r);
              ctx.next = r + 1;
            }
            finalizeTableFragment(ctx, ctx.next);
            return false;
          }

          function placeTable(node) {
            var ctx = tableBegin(node);
            if (!ctx.model.rows.length || ctx.model.cols === 0 || ctx.next >= ctx.model.rows.length) { placeOversized(node); return; }
            tableNextFragment(ctx, null);
          }
```

В `startTableFragment` замените `host().appendChild(table);` на `(state.hostEl || host()).appendChild(table);` — это единственное место, где вложенная таблица отличается по месту вставки. Проверьте по CEF-тестам Task 3, что поведение верхнеуровневой таблицы не изменилось (`breakTableFragment` по-прежнему сам делает `nextSheet()`/`startTableFragment()`, поэтому после него — `continue`, а не `return`).

4.3. Вложенная таблица — `placeNestedTable(state, cellEl, k)` (k — индекс ячейки в `rests`):

```js
          // Вложенная таблица в ячейке — тот же драйвер с hostEl = ячейка. Контекст хранится в
          // state.nested[k] и переживает сегменты внешней строки. true — вложенная таблица
          // закончилась (state.nested[k] очищен); false — её фрагмент заполнил лист, внешняя
          // строка должна продолжиться новым сегментом. host()/placed внешнего листа драйвер
          // вложенной таблицы не использует: sheetBusy для неё — только её ctx.tbody.rows.
          function placeNestedTable(state, cellEl, k) {
            var inner = state.nested[k];
            if (!inner) { return true; }
            if (!inner.model.rows.length || inner.model.cols === 0) {
              cellEl.appendChild(inner.src.cloneNode(true));
              state.nested[k] = null;
              return true;
            }
            inner.fragment = null;
            inner.tbody = null;
            var more = tableNextFragment(inner, cellEl);
            if (more) { return false; }
            state.nested[k] = null;
            return true;
          }
```

Пояснения к связке с `placeTallTableRow`: при первом обнаружении вложенной таблицы её контекст создаётся (`tableBegin(...)`, `nested = true`) и `placeNestedTable` вызывается сразу в текущем сегменте; `rests[k]` заменяется копией содержимого ячейки без таблицы (хвост — например `<p>ПОСЛЕ_ВНУТРЕННЕЙ</p>`). Если `placeNestedTable` вернула `false`, контекст остаётся в `state.nested[k]`; на следующем сегменте ветка `if (state.nested[k])` зовёт `placeNestedTable` с новой ячейкой, та сбрасывает `fragment`/`tbody` и строит следующий фрагмент вложенной таблицы. Когда вложенная таблица закончилась (`state.nested[k] = null`), хвост из `rests[k]` обрабатывается обычным текстовым путём на следующем сегменте. Вложенная таблица с шапкой повторяет её через тот же `startTableFragment` (Task 5). Случай текста ДО вложенной таблицы (несколько блоков в ячейке) этой задачей не расширяется: если `querySelector('table')` стоит не первым блоком, ветка «вложенная таблица» всё равно берёт только таблицу, а ведущий текст остаётся в `rests[k]` до следующего сегмента; тест `LivePages_Table_NestedTable_IsFragmentedRecursively` покрывает ячейку «таблица + хвост».

4.4. Убедитесь, что `placeTallTableRow` больше не содержит комментария «Task 4 заменит» и `warnLayout('enlarged')` для обычного текста не вызывается.

- [ ] **Step 5: Прогнать тесты — PASS с маркерами; Task 2/3 регрессия.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$log = "TestResults\cef-task4.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_TallRow_IsSplitByCellContent|FullyQualifiedName~CefPreviewTests.LivePages_Table_NestedTable_IsFragmentedRecursively" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'CEF:RAN |Passed!|Failed!'
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_" --logger "console;verbosity=detailed"
```
Expected: PASS + оба маркера; тесты Task 3 на colspan/rowspan и ширины зелёные.

- [ ] **Step 6: Коммит.**

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs tests/DitaStudio.Tests/PagedPreviewChecks.cs tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs
git commit -m "feat(preview): делить высокие строки и ячейки таблиц по содержимому, рекурсивно вложенные таблицы"
```

### Task 5: Явная `thead` целиком повторяется на каждом фрагменте; окончательное удаление старого механизма шапки

**Files:**
- Modify: `src/DitaStudio.Core/Publishing/PagedPreview.cs` — `Script`: `startTableFragment`, `tableNextFragment`/`placeTable` (резерв шапки и случай шапки выше листа), удаление `stack[i].head`, `entry.head` и поля `head`; клоны-повторы без `id`; `data-paged-repeat="head"`/`aria-hidden="true"` только у повторов.
- Modify: `tests/DitaStudio.Tests/PagedPreviewChecks.cs`, `tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs`.

**Interfaces:**
- Produces (JS):
  - `startTableFragment(state)` — единственное место, где строится `<table>`-фрагмент и его шапка: шапка берётся только из `state.model.thead` (снята в `buildTableGrid` до раскладки), копируется целиком; при `state.fragmentCount > 0` клон помечается `data-paged-repeat="head"` и `aria-hidden="true"`, все `id` из клона удаляются; `state.tallHeader === true` — шапка не приклеивается (см. ниже).
  - `state.tallHeader:boolean` — шапка не помещается даже на пустом листе; тогда `tableNextFragment` снимает `<thead>` первого фрагмента и идёт по строкам `0..rows.length-1` как по телу (шапка сама фрагментируется дележом строк Task 4), пишет `warnLayout('header-split', thead)`; повтор такой шапки отключается.
  - Удалены: `if (stack[i].head)`, `entry.head` (и `head: null` в `place`), присваивание `entry.head = c`; поле `head` больше не существует.
- Consumes: Task 3/4: `model.thead`, `headCount`, `tableNextFragment`, `placeTallTableRow`; прежние `startSheet`, `placeKids`, `place`.
- Никаких эвристик: `thead` — только реальный `<thead>` (его создаёт `HtmlRenderer.Tables` для CALS `thead`/`sthead`); `<th>` в первой строке `<tbody>` шапкой не считается.

- [ ] **Step 1: Падающие статические проверки.**

```csharp
        Check(!api.Contains("stack[i].head", StringComparison.Ordinal), "старый повтор шапки из startSheet удалён");
        Check(!api.Contains("entry.head", StringComparison.Ordinal) && !api.Contains("head: null", StringComparison.Ordinal), "шапка больше не назначается и не хранится в stack-записи");
        Check(api.Contains("data-paged-repeat", StringComparison.Ordinal) && api.Contains("aria-hidden", StringComparison.Ordinal), "клоны шапки презентационные");
        Check(api.Contains("tallHeader", StringComparison.Ordinal), "шапка выше листа фрагментируется, а не обрезается");
        Check(api.Contains("model.thead.cloneNode(true)", StringComparison.Ordinal) || api.Contains("state.model.thead.cloneNode(true)", StringComparison.Ordinal), "шапка клонируется целиком из снятого до раскладки model.thead");
```

- [ ] **Step 2: Падающие Chromium-тесты Task 5.**

```csharp
    /// <summary>Многострочная thead (3 строки, rowspan в шапке) повторяется ЦЕЛИКОМ на каждом
    /// фрагменте таблицы; строки тела не повторяются; повторы презентационные, у первого фрагмента
    /// шапка без пометки повтора; обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_MultiRowHeader_RepeatsInFull_OnEveryFragment()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var sb = new System.Text.StringBuilder();
        sb.Append("<p>ВВОДНЫЙ_АБЗАЦ " + string.Concat(Enumerable.Repeat("слово ", 40)) + "</p><table><thead>");
        sb.Append("<tr><th rowspan=\"2\">ШАПКА_ЛЕВАЯ</th><th>ШАПКА_СТРОКА_1 " +
                  string.Concat(Enumerable.Repeat("длинный заголовок ", 8)) + "</th><th>ШАПКА_ТРЕТЬЯ_КОЛОНКА</th></tr>");
        sb.Append("<tr><th>ШАПКА_СТРОКА_2 " + string.Concat(Enumerable.Repeat("ещё заголовок ", 6)) + "</th><th>ШАПКА_ЧЕТВЁРТАЯ</th></tr>");
        sb.Append("<tr><th colspan=\"3\">ШАПКА_СТРОКА_3</th></tr></thead><tbody>");
        for (var i = 0; i < 120; i++)
        {
            sb.Append($"<tr><td>ТЕЛО_{i:000}_1</td><td>ТЕЛО_{i:000}_2</td><td>ТЕЛО_{i:000}_3</td></tr>");
        }

        sb.Append("</tbody></table>");
        var before = int.Parse(await pane.EvaluateAsync("ditaLayoutReport().layouts") ?? "-1", CultureInfo.InvariantCulture);
        Assert.True(pane.UpdateLiveWith(sb.ToString()));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() > before;
        }), "таблица с многострочной шапкой разложена");
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 3), "таблица занимает несколько фрагментов");
        var fragments = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0", CultureInfo.InvariantCulture);
        foreach (var marker in new[] { "ШАПКА_ЛЕВАЯ", "ШАПКА_СТРОКА_1", "ШАПКА_СТРОКА_2", "ШАПКА_СТРОКА_3", "ШАПКА_ТРЕТЬЯ_КОЛОНКА", "ШАПКА_ЧЕТВЁРТАЯ" })
        {
            Assert.Equal(fragments.ToString(CultureInfo.InvariantCulture),
                await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ТЕЛО_000_1').length - 1"));
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ТЕЛО_119_3').length - 1"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "var h=t.querySelector(':scope > thead');return !!h&&h.querySelectorAll(':scope > tr').length===3;})"));
        Assert.Equal("true", await pane.EvaluateAsync(
            "(function(){var ts=document.querySelectorAll('#pages table');for(var i=0;i<ts.length;i++){" +
            "var h=ts[i].querySelector(':scope > thead');var repeated=h.getAttribute('data-paged-repeat')==='head';" +
            "if(i===0&&repeated)return false;if(i>0&&(!repeated||h.getAttribute('aria-hidden')!=='true'))return false;}return true;})()"));
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages thead[id],#pages thead [id]').length"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "многострочная шапка уложена без последней меры: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_MultiRowHeader_RepeatsInFull_OnEveryFragment");
    }

    /// <summary>Первая строка tbody из th — НЕ шапка: она не повторяется и [data-paged-repeat] нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_ThInTbody_IsNotRepeatedAsHeader()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var body = "<table><tbody><tr><th>ПЕРВАЯ_СТРОКА_ТЕЛА</th><th>ВТОРОЙ_ЗАГОЛОВОК</th></tr>" +
                   string.Concat(Enumerable.Range(0, 100).Select(i => $"<tr><td>ТЕЛО_{i:000}</td><td>значение {i}</td></tr>")) +
                   "</tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 2), "таблица без thead разложена на несколько фрагментов");
        Assert.Equal("1", await pane.EvaluateAsync("document.getElementById('pages').textContent.split('ПЕРВАЯ_СТРОКА_ТЕЛА').length - 1"));
        Assert.Equal("0", await pane.EvaluateAsync("document.querySelectorAll('#pages [data-paged-repeat]').length"));
        await AssertNoClippingAsync(pane);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_ThInTbody_IsNotRepeatedAsHeader");
    }

    /// <summary>Высокая многострочная шапка (≈70 мм) не режется и не остаётся одна внизу листа:
    /// если в остатке шапка + первая строка тела не помещаются — таблица переносится на новый
    /// лист; на каждом фрагменте полная шапка и есть хотя бы одна строка тела.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_TallHeader_IsMovedWholeAndRepeated()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var filler = string.Concat(Enumerable.Repeat(
            "<p>заполнитель страницы слово слово слово слово слово слово слово слово слово слово слово слово</p>", 14));
        var header = "<thead><tr>" +
                     "<th style=\"height:38mm\">ВЫСОКАЯ_ШАПКА_1 " + string.Concat(Enumerable.Repeat("заголовок ", 10)) + "</th>" +
                     "<th style=\"height:38mm\">ВЫСОКАЯ_ШАПКА_2</th></tr>" +
                     "<tr><th colspan=\"2\" style=\"height:38mm\">ВЫСОКАЯ_ШАПКА_3 " + string.Concat(Enumerable.Repeat("подзаголовок ", 10)) + "</th></tr></thead>";
        var rows = string.Concat(Enumerable.Range(0, 80).Select(i => $"<tr><td>ТЕЛО_{i:000}_A</td><td>ТЕЛО_{i:000}_B</td></tr>"));
        Assert.True(pane.UpdateLiveWith(filler + "<table>" + header + "<tbody>" + rows + "</tbody></table>"));
        Assert.True(await WaitAsync(pane, "document.querySelectorAll('#pages table').length", v => int.TryParse(v, out var n) && n >= 3), "таблица с высокой шапкой разложена на несколько фрагментов");
        var fragments = int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0", CultureInfo.InvariantCulture);
        foreach (var marker in new[] { "ВЫСОКАЯ_ШАПКА_1", "ВЫСОКАЯ_ШАПКА_2", "ВЫСОКАЯ_ШАПКА_3" })
        {
            Assert.Equal(fragments.ToString(CultureInfo.InvariantCulture),
                await pane.EvaluateAsync("document.getElementById('pages').textContent.split('" + marker + "').length - 1"));
        }

        Assert.Equal("true", await pane.EvaluateAsync(
            "Array.prototype.every.call(document.querySelectorAll('#pages table'),function(t){" +
            "var h=t.querySelector(':scope > thead'),b=t.querySelector(':scope > tbody');" +
            "return !!h&&h.querySelectorAll(':scope > tr').length===2&&!!b&&b.rows.length>=1;})()"));
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        Assert.True(report.GetProperty("overflow").GetArrayLength() == 0, "высокая, но помещающаяся шапка не требует увеличения листа: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_TallHeader_IsMovedWholeAndRepeated");
    }

    /// <summary>Шапка выше листа: не обрезается — её строки делятся по общим правилам (Task 4),
    /// весь текст шапки и тела на месте, о фрагментации шапки сообщает overflow kind=header-split,
    /// геометрического обрезания нет.</summary>
    [AvaloniaFact]
    public async Task LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules()
    {
        if (!Enabled)
        {
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioCefTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (pane, window) = await OpenLivePagesAsync(root);
        var headerText = "ОГРОМНАЯ_ШАПКА_НАЧАЛО " + string.Concat(Enumerable.Repeat("слово шапки ", 900)) + "ОГРОМНАЯ_ШАПКА_КОНЕЦ";
        var body = "<table><thead><tr><th>" + headerText + "</th><th>ВТОРАЯ_ЯЧЕЙКА_ШАПКИ</th></tr></thead><tbody>" +
                   string.Concat(Enumerable.Range(0, 20).Select(i => $"<tr><td>ТЕЛО_{i:000}_A</td><td>ТЕЛО_{i:000}_B</td></tr>")) +
                   "</tbody></table>";
        Assert.True(pane.UpdateLiveWith(body));
        Assert.True(await WaitAsync(pane, "JSON.stringify(ditaLayoutReport())", value =>
        {
            if (value is null) { return false; }
            using var d = JsonDocument.Parse(value);
            return !d.RootElement.GetProperty("pending").GetBoolean() && d.RootElement.GetProperty("layouts").GetInt32() >= 2;
        }), "таблица с шапкой выше листа разложена");
        var text = (await pane.EvaluateAsync("document.getElementById('pages').textContent")) ?? string.Empty;
        Assert.Contains("ОГРОМНАЯ_ШАПКА_КОНЕЦ", text);
        Assert.Contains("ВТОРАЯ_ЯЧЕЙКА_ШАПКИ", text);
        Assert.Contains("ТЕЛО_019_B", text);
        Assert.True(int.Parse(await pane.EvaluateAsync("document.querySelectorAll('#pages table').length") ?? "0") >= 2, "таблица разбита на фрагменты");
        await AssertNoClippingAsync(pane);
        var report = JsonDocument.Parse((await pane.EvaluateAsync("JSON.stringify(ditaLayoutReport())"))!).RootElement;
        var overflow = report.GetProperty("overflow");
        var headerSplit = 0;
        for (var i = 0; i < overflow.GetArrayLength(); i++)
        {
            if (overflow[i].GetProperty("kind").GetString() == "header-split") { headerSplit++; }
        }

        Assert.True(headerSplit >= 1, "шапка выше листа отмечена как header-split: " + report);
        pane.DisposeBrowser();
        window.Close();
        Ran("LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules");
    }
```

- [ ] **Step 3: Убедиться, что тесты падают.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$log = "TestResults\cef-task5-fail.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_MultiRowHeader_RepeatsInFull_OnEveryFragment|FullyQualifiedName~CefPreviewTests.LivePages_Table_ThInTbody_IsNotRepeatedAsHeader|FullyQualifiedName~CefPreviewTests.LivePages_Table_TallHeader_IsMovedWholeAndRepeated|FullyQualifiedName~CefPreviewTests.LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Failed!|CEF:RAN '
```
Expected: FAIL — старые маркеры шапки (`stack[i].head`, `entry.head`) ещё есть, `data-paged-repeat`/`tallHeader` отсутствуют; высокие шапки обрезаются/шапка может оказаться без строк тела.

- [ ] **Step 4: Реализовать явную шапку и убрать старый механизм.**

4.1. В `startTableFragment` (Task 3-версия) замените блок вставки шапки на:

```js
            if (state.model.thead && !state.tallHeader) {
              var head = state.model.thead.cloneNode(true);
              if (state.fragmentCount > 0) {
                // Повтор — только представление: не попадает в доступное дерево и не дублирует id.
                head.setAttribute('data-paged-repeat', 'head');
                head.setAttribute('aria-hidden', 'true');
                head.removeAttribute('id');
                var ided = head.querySelectorAll('[id]');
                for (var h = 0; h < ided.length; h++) { ided[h].removeAttribute('id'); }
              }
              table.appendChild(head);
            }
```
4.2. Удалите старый механизм: в `startSheet` строку `if (stack[i].head) { w.appendChild(stack[i].head.cloneNode(true)); }`; в `place` создание `entry` замените на `var entry = { src: node, el: null, done: 0 };`; в `placeKids` (если ещё осталось) — присваивание `entry.head = c`. Убедитесь, что слова `head` в `stack`-записи больше нет (проверка Step 1).

4.3. В `tableNextFragment` (Task 4-версия) в самом начале после `if (!ctx.fragment) { startTableFragment(ctx); }` добавьте обработку шапки выше листа:

```js
            if (!ctx.tallHeader && ctx.model.thead && ctx.tbody.rows.length === 0 && !fits()) {
              // Шапка одна занимает больше листа: её нельзя ни повторить на каждом листе, ни
              // уместить целиком. Снимаем thead и кладём её строки 0..headCount-1 общим ходом
              // (они делятся placeTallTableRow, как высокая строка); повтор отключаем, факт — в диагностике.
              var onlyHead = ctx.fragment.querySelector(':scope > thead');
              if (onlyHead) { onlyHead.parentNode.removeChild(onlyHead); }
              ctx.tallHeader = true;
              ctx.next = 0;
              ctx.start = 0;
              warnLayout('header-split', ctx.model.thead);
            }
```

4.4. Проверьте, что резерв «шапка + хотя бы одна строка тела» работает через уже имеющийся цикл `tableNextFragment`: `appendTableRows(ctx, r + 1)` при заполненном остатке возвращает `false`, `sheetBusy` (в теле таблицы уже есть строки или `placed > 0`) ведёт в `breakTableFragment` → `nextSheet()` → новый фрагмент с шапкой. Убедитесь, что если шапка уже стоит на листе, а первая строка тела не влезла и строк тела ещё нет (`ctx.tbody.rows.length === 0`), ветка «лист пуст» не срабатывает при `placed > 0` (лист занят предыдущим содержимым) — таблица переносится на новый лист, а не режет первую строку на занятом листе. Это и есть проверка `LivePages_Table_TallHeader_IsMovedWholeAndRepeated`: `tbody.rows.length >= 1` на каждом фрагменте.

- [ ] **Step 5: Прогнать тесты — PASS с маркерами; затем ВСЕ `CefPreviewTests.LivePages_` и `LivePagedPreview_`.**

```powershell
dotnet build tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Tests -c Debug --no-build --filter "FullyQualifiedName~CoreTests.PagedPreviewTests"
$env:DITASTUDIO_CEF_TESTS = "1"
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$log = "TestResults\cef-task5.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePages_Table_MultiRowHeader_RepeatsInFull_OnEveryFragment|FullyQualifiedName~CefPreviewTests.LivePages_Table_ThInTbody_IsNotRepeatedAsHeader|FullyQualifiedName~CefPreviewTests.LivePages_Table_TallHeader_IsMovedWholeAndRepeated|FullyQualifiedName~CefPreviewTests.LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'CEF:RAN |Passed!|Failed!'
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests.LivePagedPreview_|FullyQualifiedName~CefPreviewTests.LivePages_" --logger "console;verbosity=detailed"
```
Expected: все четыре PASS и четыре маркера; прежние `LivePagedPreview_*` и `LivePages_*` зелёные; `LivePages_Footnotes...` и `LivePagedPreview_Splits...` по-прежнему считают `ШАПКА` = числу фрагментов таблицы (теперь это делает только `startTableFragment`).

- [ ] **Step 6: Коммит.**

```powershell
git add src/DitaStudio.Core/Publishing/PagedPreview.cs tests/DitaStudio.Tests/PagedPreviewChecks.cs tests/DitaStudio.Desktop.Tests/CefPreviewTests.cs
git commit -m "feat(preview): повторять явную thead целиком, презентационные клоны и фрагментация высокой шапки"
```

---

### Task 6: Документация, руководства и общие ворота

**Files:**
- Modify: `USAGE.md` (раздел «Предпросмотр» → описание «Страниц (живой)» и «Живое обновление»).
- Modify: `README.md` (абзацы о «Страницах (живой)» и об ограничениях предпросмотра).
- Modify: `samples/DitaStudioGuide/concepts/preview.dita`, `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita`.
- Modify: `docs/TESTPLAN.md` (пункты ручной проверки).
- Regenerate: `docs/guides/DitaStudio-User-Guide.pdf`, `.docx`, `DitaStudio-Beginner-Guide.pdf`, `.docx` (существующим `GuideBuild`).

**Interfaces:** только тексты; новых публичных API нет. `PagedPreview`-поведение уже зафиксировано тестами Tasks 1–5.

- [ ] **Step 1: Обновить `USAGE.md`.**

В абзаце о «Страницах (живой)» замените фразы «Блоки (абзац, пункт списка, строка таблицы) не режутся посередине… шапка таблицы (thead) — на каждом листе. Абзац (пункт списка) длиннее остатка листа не обрезается…» на точный текст:

> Блоки (абзац, пункт списка, заголовок, подпись, блок кода `pre`) при необходимости делятся по словам или строкам и продолжаются на следующем листе (`p.cont`), а не обрезаются краем листа; нумерация списка продолжается. Строка таблицы, не помещающаяся на лист, делится по содержимому ячеек; при разрыве учитываются `colspan` и `rowspan`: ячейка, начатая выше, продолжает занимать те же колонки на следующем фрагменте, обычные ячейки остаются на своих местах, а ширины колонок (измеренные один раз по полной таблице, в том числе автоматические и из `colgroup`) одинаковы на всех листах. Явная шапка `thead` (в том числе многострочная и высокая) повторяется целиком на каждом фрагменте таблицы; первая строка `<tbody>`, даже из `<th>`, шапкой не считается. Перед раскладкой браузер ждёт готовности шрифтов и загрузки/ошибки всех картинок, поэтому картинка не «прыгает» после первого показа; если картинка или шрифт загрузились позже, листы один раз пересчитываются, а текущий лист и смещение сохраняются. Слишком большая картинка ужимается по ширине и высоте полезной области с сохранением пропорций. Только если элемент нельзя ни разделить, ни уменьшить, лист увеличивается под него, а в строке состояния появляется предупреждение «Часть содержимого не поместилась на лист: лист увеличен под неё (элементов: N)».

В разделе «Живое обновление» добавьте после абзаца про серию правок:

> Пересчёт «Страниц (живой)» откладывается, пока не готовы шрифты и картинки; несколько загрузок, пришедших до раскладки, дают один пересчёт, а счётчик `ditaLayoutReport().layouts` (для разработки и тестов) показывает, сколько раскладок было на самом деле.

- [ ] **Step 2: Обновить `README.md`.**

В абзаце «Режим „Предпросмотр“» после слов про «Страницы (живой)» добавьте:

> «Страницы (живой)» ждут загрузки шрифтов и картинок, делят длинные блоки, высокие строки и ячейки таблиц, сохраняют `colspan`/`rowspan` и одинаковые ширины колонок на фрагментах, повторяют только явную `thead` (целиком, включая многострочную). Обрезание исключено: в последней мере лист увеличивается, и об этом говорит строка состояния.

В абзаце об ограничениях (там, где сказано, что разрывы «Страниц (живой)» могут немного отличаться от точной печати в PDF) добавьте:

> «Страницы (живой)» — собственный DOM-пагинатор, а не Paged.js и не печать Chromium: для очень сложных таблиц (вложенные таблицы с `rowspan`, шапка выше листа) разрывы могут отличаться от PDF; шапка выше листа фрагментируется по общим правилам без повтора, о чём сообщает диагностика.

- [ ] **Step 3: Обновить руководства (DITA).**

В `samples/DitaStudioGuide/concepts/preview.dita` в абзаце «„Страницы (живой)“ оформлены как документ Word…» добавьте после «шапка таблицы повторяется»:

> Явная шапка (<codeph>thead</codeph>, даже из нескольких строк) повторяется на каждом листе целиком, а длинные блоки, высокие строки и ячейки таблиц переносятся по содержимому; объединённые ячейки <codeph>colspan</codeph>/<codeph>rowspan</codeph> сохраняют свои колонки на всех листах, а ширины колонок не меняются от листа к листу. Слишком высокая картинка уменьшается с сохранением пропорций; если содержимое нельзя разделить, лист увеличивается, и в строке состояния появляется предупреждение. Перед раскладкой предпросмотр ждёт загрузки картинок и шрифтов.

В `samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita` в элементе `<li><b>Страницы (живой)</b>…</li>` после «сноски стоят внизу своего листа» добавьте:

> Таблицы с объединёнными ячейками сохраняют колонки и ширины на каждом листе, а явная шапка таблицы повторяется целиком; слишком высокая картинка ужимается, а не обрезается.

- [ ] **Step 4: Дополнить `docs/TESTPLAN.md`.**

В раздел о предпросмотре добавьте пункты с чекбоксами:

```markdown
- [ ] «Страницы (живой)»: таблица с `rowspan`/`colspan` через границу листа — продолжения занимают те же колонки, ширины колонок одинаковы на всех фрагментах; многострочная `thead` повторяется целиком, строки тела не повторяются; первая строка `tbody` из `<th>` не повторяется.
- [ ] «Страницы (живой)»: высокие строка/ячейка, `pre`, подпись `figcaption` и длинное слово переносятся без обрезания; картинка выше листа ужимается с сохранением пропорций; при неделимом блоке лист увеличивается и в строке состояния появляется предупреждение.
- [ ] «Страницы (живой)»: картинка с отложенной загрузкой — после `load` листы пересчитываются один раз, сохраняется лист и смещение; битая картинка не оставляет раскладку в ожидании.
```

- [ ] **Step 5: Пересобрать руководства и убедиться, что выборки DITA-руководств по-прежнему валидны.**

```powershell
dotnet build tests\DitaStudio.Desktop.Tests -c Debug
$env:DITASTUDIO_GUIDE_BUILD = "1"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~GuideBuild" --logger "console;verbosity=normal"
Remove-Item Env:DITASTUDIO_GUIDE_BUILD
git status --short docs/guides samples/DitaStudioGuide samples/DitaStudioBeginnerGuide
```
Expected: `docs/guides/DitaStudio-User-Guide.{pdf,docx}` и `DitaStudio-Beginner-Guide.{pdf,docx}` пересобраны (изменились); `docs/guides/DitaStudio-Plugin-Guide.*` не менялись. Если `GuideBuild` не пересобирает руководства без дополнительных переменных — смотреть `tests/DitaStudio.Desktop.Tests/GuideBuild.cs` (флаг `DITASTUDIO_GUIDE_BUILD=1`).

- [ ] **Step 6: Общие ворота и полный CEF-прогон с проверкой маркеров.**

```powershell
dotnet build DitaStudio.sln -c Debug
dotnet test tests\DitaStudio.Tests -c Debug
dotnet test tests\DitaStudio.Desktop.Tests -c Debug
$env:DITASTUDIO_CEF_TESTS = "1"
$log = "TestResults\cef-all.log"
dotnet test tests\DitaStudio.Desktop.Tests -c Debug --no-build --filter "FullyQualifiedName~CefPreviewTests" --logger "console;verbosity=detailed" 2>&1 | Tee-Object -FilePath $log
Select-String -Path $log -Pattern 'Failed!|Passed!|Total tests|Passed .*CefPreviewTests'
Select-String -Path $log -Pattern 'CEF:RAN '
```
Expected: сборка без ошибок; ядро и Desktop-test зелёные; CEF-прогон зелёный (или, если Chromium недоступен, зафиксировать это в отчёте). Для каждого из 13 новых `LivePages_*`-тестов в логе есть `CEF:RAN <имя>` (Task 1: 2, Task 2: 3, Task 3: 2, Task 4: 2, Task 5: 4 — итого 13); `Skipped: 0`. В CI `.github/workflows/ci.yml` уже запускает `--filter FullyQualifiedName~CefPreviewTests` с `DITASTUDIO_CEF_TESTS=1` под `xvfb-run -a`, поэтому `.github` не меняем.

- [ ] **Step 7: Ручной сценарий на `samples\GuideSample`.**

Открыть проект, вложенный топик с таблицей, картинкой и списком, включить «Предпросмотр → Страницы (живой)» и «Предпросмотр рядом с текстом (листы)»:
- таблица с объединёнными ячейками ложится на листы без сдвига колонок; на каждом листе таблицы полная шапка;
- длинный код (`pre`), подпись рисунка и длинный абзац переходят на следующий лист, а не исчезают;
- очень высокая картинка ужимается; после её загрузки лист и место чтения не меняются;
- если найти/создать блок выше листа (например, картинку без возможности уменьшения), лист увеличивается и строка состояния предупреждает; предпросмотр не зависает на битой картинке;
- оглавление и сноски по-прежнему на местах.

- [ ] **Step 8: Коммит.**

```powershell
git add USAGE.md README.md docs/TESTPLAN.md samples/DitaStudioGuide/concepts/preview.dita samples/DitaStudioBeginnerGuide/concepts/editing-modes.dita docs/guides
git commit -m "docs(preview): живые страницы — ресурсы, сетка таблиц, шапка и диагностика"
```

---

## Самопроверка плана (выполнено при составлении)

- **Покрытие раздела 4 спецификации.** Ожидание `document.fonts.ready` + `load`/`error` картинок, `waitedImages`, отложенный объединённый пересчёт, сохранение листа, сброс инкрементального кэша с блока ресурса/полностью — Task 1. Сетка `colspan`/`rowspan`, одинаковые ширины на фрагментах, `table-layout:fixed` + `colgroup`, ячейки-продолжения, сохранение поглощённых колонок, группы rowspan целиком — Task 3. Деление высокой строки/ячейки по содержимому, сегмент по самой высокой ячейке, вложенные таблицы — Task 4. Явная `thead` до раскладки, полный повтор на каждом фрагменте, резерв «шапка + строка тела», многострочная/высокая шапка, `data-paged-repeat`/`aria-hidden`, без эвристик для `tbody`, удаление старого механизма — Task 5. `placeWhole` удалён, `placeOversized` + `growSheetToContent`, нарезка любых текстовых блоков (`pre`, `figcaption`, заголовки, длинные слова), масштаб картинок, диагностика `overflow` и строка состояния — Task 2. Chromium-тесты на все перечисленные случаи и `AssertNoClippingAsync` (геометрия, а не только `scrollHeight`) — Tasks 1–5. Документация и общие ворота — Task 6.
- **Плейсхолдеры.** В плане нет TBD/TODO, «см. шаги ниже» и кода-заглушки: у каждой задачи есть конкретные сигнатуры, код JS/C# и ожидаемые результаты. `placeNestedTable` (Task 4, Step 4.3) приведена целиком и опирается только на `tableBegin`/`tableNextFragment`/`startTableFragment` из той же задачи.
- **Сигнатуры согласованы.** `incrementalLayout(forceFrom)` (Task 1) используется в `layoutNow`; `cutOffsets`/`cutAt` (Task 2) — в `placeHead`, `keepsWithNext`, `placeTallTableRow` (Task 4); `buildTableGrid`/`tableColumnWidths`/`tableShell`/`tableRow`/`appendTableRows`/`finalizeTableFragment`/`startTableFragment`/`breakTableFragment` (Task 3) — в `tableNextFragment`, `placeTallTableRow`; `tableBegin(table)`, `tableNextFragment(ctx, hostEl)`, `placeNestedTable(state, cellEl, k)` (Task 4) — в `placeTable` и ветке вложенной таблицы; поле `state` (`src, model, widths, next, start, fragment, tbody, fragmentCount`) одно и то же в задачах 3–5, `state.nested[k]`/`state.hostEl`/`state.tallHeader` добавляют задачи 4–5; `__pagedRow`/`__pagedRec`/`__pagedSpan`/`__pagedSegment` и `data-paged-cont` используются согласованно; `ditaLayoutReport()` расширяется только добавлением `overflow` (Task 2).
- **Число новых CEF-тестов:** Task 1 — 2, Task 2 — 3, Task 3 — 2, Task 4 — 2, Task 5 — 4 (всего 13). Все с маркером `CEF:RAN <имя>` и проверкой `Select-String` по логу.
- **Уточнение краевого случая спецификации.** Если `thead` не помещается даже на пустом листе, повторить её целиком на каждом листе физически нельзя; план (Task 5) переводит такую шапку в режим `tallHeader`: её строки делятся общими правилами Task 4, повтор отключается, а в `ditaLayoutReport().overflow` появляется запись `kind: "header-split"`. Многострочная и высокая, но помещающаяся на лист шапка не режется и повторяется целиком (тесты `LivePages_Table_TallHeader_IsMovedWholeAndRepeated` и `LivePages_Table_HeaderTallerThanSheet_IsFragmentedByContentRules`).
