# Редактор сноски в модальном окне — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Заменить синхронную вставку `fn` с текстовой заглушкой на черновой редактор сноски в отдельном модальном окне, открываемый и командой вставки, и щелчком по существующей плашке, с перекрёстными ссылками, отложенной записью в документ и фоновой подсказкой вместо настоящего текста.

**Architecture:** У сноски два представления, но один документ: модальное окно и нижняя область «Сноски» работают с одним `BlockEditor`/`InlineContent`-представлением своих узлов, а окно получает отдельный `DitaNode`-черновик. `IAuthorSurface` готовит черновик без изменения модели и отдаёт `FootnoteEditSession.Commit`, который вызывается только кнопкой «Вставить». Общий `CrossReferenceService` строит `xref` и для основного редактора, и для окна сноски; внутри черновика изменения цели (новый `id`, запись закрытого файла) копятся в `CrossReferenceTransaction` и применяются только после успешной записи `fn`. Подсказка — `BlockEditor`-рендерер, а не узел DOM.

**Tech Stack:** .NET 8, Avalonia 11.3, AvaloniaEdit 11.4.1, CommunityToolkit.Mvvm 8.4.2, xUnit и Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-21-authoring-pages-footnotes-keys-design.md` — раздел 5 «Сноски», раздел «Проверка → Диалоги», общие ворота и риски.

## Global Constraints

- Интерфейс, комментарии, сообщения и документация — на русском; новые строки добавляются в `Strings.ru.resx` и в английский `Strings.resx`.
- Работа только в потоке сносок: не менять вставку из Word, живую пагинацию, ключи и правила вставки из соседних планов. Не менять публикацию HTML/DOCX: имена `fn` и `xref` остаются прежними.
- Существующие валидные DITA-документы не переписываются без действия пользователя. Атрибуты, `id`, `callout` и прочие атрибуты существующего `fn` сохраняются при правке.
- До «Вставить» не меняются ни модель, ни `UndoStack`, ни файлы. «Отмена» не оставляет `fn`, черновика в дереве или служебного текста. «Вставить» для новой/существующей сноски — один шаг отмены.
- `fn` не получает литерал «Текст сноски» и вообще не получает служебный текстовый ребёнок. Подсказка — только рисуемый фон `BlockEditor`, не текст `TextDocument`, не `TextBlock` в содержимом и не значение `fn`.
- Ссылка на цель создаётся тем же выбором, что и «Вставка → Перекрёстная ссылка…»: `XrefTargets`/`Export`-форматы не дублируются. Вложенное окно выбора имеет владельца — окно сноски, а не главное окно.
- Для пользовательских файлов используется только существующий атомарный путь `DitaDocument.Save`/`AtomicFile`; новых зависимостей NuGet не добавляется.
- Тесты ядра — `[Fact]` с мягкими `Check` только там, где проверяется чистое правило. Интерфейс и диалоги — `[AvaloniaFact]` в `tests\DitaStudio.Desktop.Tests`; `Dispatcher.UIThread.RunJobs()` обязателен после действий с окнами.
- После каждой задачи — отдельный коммит только с её файлами. Посторонние `DitaStudio-v0.19.0-win-x64.zip` и `samples/DitaStudioGuide/.ditastudio-products` не добавлять.
- После всех задач: `dotnet build DitaStudio.sln -c Debug`, `dotnet test tests\DitaStudio.Tests`, `dotnet test tests\DitaStudio.Desktop.Tests`; для изменений руководств — пересборка снимков/PDF/DOCX по флагам из `CLAUDE.md`.

---

### Task 1: Отделённая копия выделения и контракт черновика сноски

**Files:**
- Modify: `src/DitaStudio.Presentation/Authoring/InlineContent.cs`
- Create: `src/DitaStudio.Presentation/Services/FootnoteEdit.cs`
- Test: `tests/DitaStudio.Desktop.Tests/InlineContentTests.cs`
- Test/Create: `tests/DitaStudio.Desktop.Tests/FootnoteEditSessionTests.cs`

**Interfaces:**
- Consumes: `InlineContent.BuildNodes(int start, int end)`, `DitaNode.CloneDeep()`, `InlineContent.ChipChar`.
- Produces: `public List<DitaNode> InlineContent.CopyNodes(int start, int end)`.
- Produces: `public sealed class FootnoteEditSession` с `FootnoteEditSession(DitaNode draft, Func<string?> commit)`, `DitaNode Draft { get; }` и `string? Commit()`. `Commit()` возвращает `null` при успехе и готовый текст ошибки для окна при отказе по контент-модели; сам модель не трогает.

- [ ] **Step 1: Написать падающие тесты на отделённую копию**

В `tests\DitaStudio.Desktop.Tests\InlineContentTests.cs` добавьте рядом с `RoundTrip_KeepsNestedInlineElementsAndChips`:

```csharp
[Fact]
public void CopyNodes_ClonesChips_AndLeavesSourceTreeIntact()
{
    var p = Block("<p>До <b>жир<xref href=\"a.dita\"/>ный</b> после.</p>");
    var content = InlineContent.FromNode(p);
    var before = Xml(p);
    var start = content.Text.IndexOf("жир", StringComparison.Ordinal);
    var end = content.Text.IndexOf("ный", StringComparison.Ordinal) + "ный".Length;

    var copy = content.CopyNodes(start, end);

    Assert.Equal(before, Xml(p)); // выборка не вынула ни текст, ни плашки из абзаца
    var fn = DitaNode.Element("fn");
    foreach (var node in copy)
    {
        fn.Add(node);
    }

    Assert.Equal("<fn><b>жир<xref href=\"a.dita\"/>ный</b></fn>", Xml(fn));
    var originalXref = p.Descendants().Single(n => n.Name == "xref");
    var copiedXref = fn.Descendants().Single(n => n.Name == "xref");
    Assert.NotSame(originalXref, copiedXref);
    copiedXref.SetAttribute("href", "b.dita");
    Assert.Equal(before, Xml(p));
    Assert.Same(p, originalXref.Parent!.Parent);
}
```

Создайте `tests\DitaStudio.Desktop.Tests\FootnoteEditSessionTests.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Presentation.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class FootnoteEditSessionTests
{
    [Fact]
    public void Commit_IsDeferred_AndSurfacesTheErrorMessage()
    {
        var draft = DitaNode.Element("fn");
        draft.SetText("Текст");
        var calls = 0;
        var session = new FootnoteEditSession(draft, () =>
        {
            calls++;
            return calls == 1 ? "fn здесь не допускается" : null;
        });

        Assert.Same(draft, session.Draft);
        Assert.Equal(0, calls);
        Assert.Equal("fn здесь не допускается", session.Commit());
        Assert.Equal(1, calls);
        Assert.Null(session.Commit());
        Assert.Equal(2, calls);
        Assert.Equal("Текст", draft.InnerText);
    }
}
```

- [ ] **Step 2: Убедиться, что тест падает**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~InlineContentTests.CopyNodes_ClonesChips_AndLeavesSourceTreeIntact|FullyQualifiedName~FootnoteEditSessionTests"`
Expected: FAIL компиляции: у `InlineContent` нет `CopyNodes`, у `FootnoteEditSession` нет конструктора.

- [ ] **Step 3: Добавить копирующий обход `InlineContent`**

В `InlineContent.cs` замените публичный `BuildNodes` (строки 751–847) на полный код ниже:

```csharp
/// <summary>Узлы DITA для участка [start, end); плашки переносятся по ссылке (как раньше).</summary>
public List<DitaNode> BuildNodes(int start, int end) => BuildNodes(start, end, copyChips: false);

/// <summary>
/// Отделённая копия узлов участка [start, end) для черновика: фразовые элементы и плашки
/// клонируются, поэтому правка копии не отнимает узлы у документа.
/// </summary>
public List<DitaNode> CopyNodes(int start, int end) => BuildNodes(start, end, copyChips: true);

private List<DitaNode> BuildNodes(int start, int end, bool copyChips)
{
    var roots = new List<DitaNode>();
    var originalPath = new List<DitaNode>();
    var builtPath = new List<DitaNode>();

    void Append(DitaNode child)
    {
        if (builtPath.Count > 0)
        {
            builtPath[^1].Add(child);
        }
        else
        {
            roots.Add(child);
        }
    }

    void Descend(IReadOnlyList<DitaNode> chain)
    {
        var common = 0;
        while (common < originalPath.Count && common < chain.Count && ReferenceEquals(originalPath[common], chain[common]))
        {
            common++;
        }

        originalPath.RemoveRange(common, originalPath.Count - common);
        builtPath.RemoveRange(common, builtPath.Count - common);

        for (var i = common; i < chain.Count; i++)
        {
            var source = chain[i];
            var clone = DitaNode.Element(source.Name);
            foreach (var attr in source.Attributes)
            {
                clone.SetAttribute(attr.Name, attr.Value);
            }

            Append(clone);
            originalPath.Add(source);
            builtPath.Add(clone);
        }
    }

    start = Math.Clamp(start, 0, _text.Length);
    end = Math.Clamp(end, start, _text.Length);
    var text = new StringBuilder();
    IReadOnlyList<DitaNode>? textChain = null;
    var usedChips = new HashSet<DitaNode>(ReferenceEqualityComparer.Instance);

    void FlushText()
    {
        if (text.Length > 0 && textChain is not null)
        {
            Descend(textChain);
            Append(DitaNode.Text(text.ToString()));
        }

        text.Clear();
        textChain = null;
    }

    for (var i = start; i < end; i++)
    {
        var chain = _chains[i];
        if (chain.Chip is { } chip)
        {
            FlushText();
            Descend(chain.Nodes);
            // Для BuildNodes плашка переносится по ссылке; для CopyNodes — всегда копией,
            // чтобы черновик не менял источник. Повтор той же плашки — тоже копией.
            var append = copyChips || !usedChips.Add(chip) ? chip.CloneDeep() : chip;
            Append(append);
            continue;
        }

        if (_text[i] == ChipChar)
        {
            // Символ-заместитель без плашки (например, вставлен из буфера) — не текст.
            continue;
        }

        if (textChain is not null && !SameNodes(textChain, chain.Nodes))
        {
            FlushText();
        }

        textChain = chain.Nodes;
        text.Append(_text[i]);
    }

    FlushText();
    return roots;
}
```

Ключевая строка — `var append = copyChips || !usedChips.Add(chip) ? chip.CloneDeep() : chip;`: нельзя оставлять старый `Append(usedChips.Add(chip) ? chip : chip.CloneDeep())`, иначе `CopyNodes` по-прежнему перемещает исходную плашку `xref` из документа в черновик.

- [ ] **Step 4: Добавить `FootnoteEditSession`**

Создайте `src\DitaStudio.Presentation\Services\FootnoteEdit.cs`:

```csharp
using DitaStudio.Core.Model;

namespace DitaStudio.Presentation.Services;

/// <summary>
/// Черновик сноски. Редактор меняет только <see cref="Draft"/>; <see cref="Commit"/> —
/// единственная дверь к документу. Возвращает текст ошибки для окна либо null при успехе.
/// </summary>
public sealed class FootnoteEditSession
{
    private readonly Func<string?> _commit;

    public FootnoteEditSession(DitaNode draft, Func<string?> commit)
    {
        Draft = draft;
        _commit = commit;
    }

    /// <summary>Корневой <c>fn</c> в памяти; атрибуты существующего fn в черновик не копируются.</summary>
    public DitaNode Draft { get; }

    public string? Commit() => _commit();
}
```

- [ ] **Step 5: Прогнать новый и соседние файлы**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~InlineContentTests|FullyQualifiedName~FootnoteEditSessionTests"`
Expected: PASS. В частности, прежний `RoundTrip_KeepsNestedInlineElementsAndChips` и широкие замены с `fn` не сломаны.

- [ ] **Step 6: Закоммитить**

```pwsh
git add src/DitaStudio.Presentation/Authoring/InlineContent.cs src/DitaStudio.Presentation/Services/FootnoteEdit.cs tests/DitaStudio.Desktop.Tests/InlineContentTests.cs tests/DitaStudio.Desktop.Tests/FootnoteEditSessionTests.cs
git commit -m "feat: add detached footnote draft capture"
```

---

### Task 2: Общий сервис перекрёстных ссылок с транзакцией цели

**Files:**
- Create: `src/DitaStudio.Presentation/Services/CrossReferenceService.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.ImagesAndLinks.cs`
- Create: `tests/DitaStudio.Desktop.Tests/CrossReferenceServiceTests.cs`

**Interfaces:**
- Consumes: `IDocumentHost.Current/Panes`, `DitaProject.TryGetDocument(string)`, `XrefTargets.In(DitaDocument, XrefTargetKind)`, `XrefTargets.IdPrefix`, `XrefTargets.Href`, `XrefTargets.ExternalHref`, `CrossReferenceLabels.ClassOf`, `CrossReferenceChoice`.
- Produces:
  - `public CrossReferenceService(DitaProject project, IDocumentHost docs, Action<string> setStatus)`;
  - `public DitaDocument? CrossReferenceService.DocumentFor(string path)`;
  - `public CrossReferenceTransaction CrossReferenceService.BeginTransaction()`;
  - `public DitaNode? CrossReferenceService.Create(string sourceFile, CrossReferenceChoice choice)` — немедленное применение для прежних вызовов;
  - `public sealed class CrossReferenceTransaction`: `DitaDocument? DocumentFor(string path)`, `DitaNode? Create(string sourceFile, CrossReferenceChoice choice)`, `void ApplyPending()`;
  - `public static CrossReferenceTransaction.BeginTransaction()` не нужен: транзакцию создаёт только сервис. `Create` возвращает `null` только для пустого внешнего адреса или исчезнувшей цели; при этом ничего не меняет.

- [ ] **Step 1: Написать падающие тесты отложенного применения**

Создайте `tests\DitaStudio.Desktop.Tests\CrossReferenceServiceTests.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class CrossReferenceServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioXrefTests", Guid.NewGuid().ToString("N"));

    public CrossReferenceServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class Host : IDocumentHost
    {
        public IDocumentView? Current => null;
        public Dictionary<string, IDocumentView> Panes { get; } = new();
        public IDocumentView? OpenDocument(string path) => null;
        public void RefreshAllTabTitles() { }
        public void ApplyRefactorResult(DitaStudio.Core.Editing.RefactorResult result) { }
        public event Action<string>? DocumentSettled { add { } remove { } }
    }

    private (DitaProject Project, CrossReferenceService Service, string TargetPath, DitaDocument Target, XrefTarget[] Figures) Arrange()
    {
        var targetPath = Path.Combine(_root, "target.dita");
        File.WriteAllText(targetPath,
            "<concept id=\"t\"><title>Цель</title><conbody>" +
            "<fig><title>Схема 1</title></fig><fig><title>Схема 2</title></fig>" +
            "</conbody></concept>");
        var project = new DitaProject(_root);
        var service = new CrossReferenceService(project, new Host(), _ => { });
        var target = service.DocumentFor(targetPath)!;
        return (project, service, targetPath, target, XrefTargets.In(target, XrefTargetKind.Figure).ToArray());
    }

    [Fact]
    public void DraftTransaction_DefersIdsAndSave_ReusesReservation_AndLeavesFileUntilApply()
    {
        var (_, service, targetPath, target, figures) = Arrange();
        var before = File.ReadAllText(targetPath);
        var source = Path.Combine(_root, "source.dita");
        var tx = service.BeginTransaction();

        var first = tx.Create(source, new CrossReferenceChoice(targetPath, figures[0], XrefForm.Default, ""));
        var again = tx.Create(source, new CrossReferenceChoice(targetPath, figures[0], XrefForm.Default, ""));
        var second = tx.Create(source, new CrossReferenceChoice(targetPath, figures[1], XrefForm.Default, ""));

        Assert.NotNull(first);
        Assert.NotNull(again);
        Assert.NotNull(second);
        Assert.Equal(first!.GetAttribute("href"), again!.GetAttribute("href"));
        Assert.EndsWith("#t/fig_1", first.GetAttribute("href"));
        Assert.EndsWith("#t/fig_2", second!.GetAttribute("href"));
        Assert.Null(figures[0].Node.GetAttribute("id"));
        Assert.Null(figures[1].Node.GetAttribute("id"));
        Assert.Equal(before, File.ReadAllText(targetPath));

        tx.ApplyPending();

        Assert.Equal("fig_1", figures[0].Node.GetAttribute("id"));
        Assert.Equal("fig_2", figures[1].Node.GetAttribute("id"));
        Assert.Contains("id=\"fig_1\"", File.ReadAllText(targetPath));
        Assert.True(target.IsDirty);
    }

    [Fact]
    public void ImmediateCreate_StillWritesTargetIdAndRetainsTextAndFormat()
    {
        var (_, service, targetPath, _, figures) = Arrange();
        var xref = service.Create(Path.Combine(_root, "source.dita"),
            new CrossReferenceChoice(targetPath, figures[0], XrefForm.Full, "  См. схему  "));

        Assert.NotNull(xref);
        Assert.Equal("dita", xref!.GetAttribute("format"));
        Assert.Equal("xref-full", xref.GetAttribute("outputclass"));
        Assert.Equal("См. схему", xref.InnerText);
        Assert.Equal("fig_1", figures[0].Node.GetAttribute("id"));
        Assert.Contains("id=\"fig_1\"", File.ReadAllText(targetPath));
    }
}
```

- [ ] **Step 2: Убедиться, что тесты падают**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~CrossReferenceServiceTests"`
Expected: FAIL компиляции: типа `CrossReferenceService` и `CrossReferenceTransaction` ещё нет.

- [ ] **Step 3: Реализовать сервис и транзакцию**

Создайте `src\DitaStudio.Presentation\Services\CrossReferenceService.cs`:

```csharp
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.ViewModels;

namespace DitaStudio.Presentation.Services;

/// <summary>
/// Строит xref по выбору окна «Перекрёстная ссылка» для основного редактора и черновика сноски.
/// Немедленный Create сохраняет прежнее поведение; BeginTransaction откладывает id цели и запись
/// закрытого файла до ApplyPending, чтобы отмена окна сноски ничего не меняла.
/// </summary>
public sealed class CrossReferenceService
{
    private readonly DitaProject _project;
    private readonly IDocumentHost _docs;
    private readonly Action<string> _setStatus;

    public CrossReferenceService(DitaProject project, IDocumentHost docs, Action<string> setStatus)
    {
        _project = project;
        _docs = docs;
        _setStatus = setStatus;
    }

    public DitaDocument? DocumentFor(string path) =>
        _docs.Panes.TryGetValue(Path.GetFullPath(path), out var open) ? open.Document : _project.TryGetDocument(path);

    public CrossReferenceTransaction BeginTransaction() => new(this);

    /// <summary>Прежний немедленный путь: создать xref и сразу применить изменения цели.</summary>
    public DitaNode? Create(string sourceFile, CrossReferenceChoice choice)
    {
        var tx = BeginTransaction();
        var xref = tx.Create(sourceFile, choice);
        if (xref is not null)
        {
            tx.ApplyPending();
        }

        return xref;
    }

    internal DitaNode? Build(string sourceFile, CrossReferenceChoice choice, CrossReferenceTransaction tx)
    {
        if (choice.IsExternal)
        {
            if (XrefTargets.ExternalHref(choice.ExternalAddress) is not { } link)
            {
                return null;
            }

            var external = DitaNode.Element("xref");
            external.SetAttribute("href", link.Href);
            external.SetAttribute("scope", "external");
            external.SetAttribute("format", link.Format);
            if (!string.IsNullOrWhiteSpace(choice.Text))
            {
                external.SetText(choice.Text.Trim());
            }

            tx.Defer(() => _setStatus(Loc.T("Xref_ExternalInserted", link.Href)));
            return external;
        }

        if (choice.Target is null || DocumentFor(choice.FilePath) is not { } targetDocument)
        {
            return null;
        }

        var target = choice.Target;
        var hasId = !string.IsNullOrEmpty(target.Node.GetAttribute("id"));
        var allocated = false;
        var id = hasId ? target.Node.GetAttribute("id")! : tx.ReserveId(targetDocument, target, out allocated);
        var xref = DitaNode.Element("xref");
        xref.SetAttribute("href", XrefTargets.Href(sourceFile, choice.FilePath, target, id));
        xref.SetAttribute("format", "dita");
        if (CrossReferenceLabels.ClassOf(choice.Form) is { } formClass)
        {
            xref.SetAttribute("outputclass", formClass);
        }

        if (!string.IsNullOrWhiteSpace(choice.Text))
        {
            xref.SetText(choice.Text.Trim());
        }

        if (allocated)
        {
            tx.Defer(() =>
            {
                target.Node.SetAttribute("id", id);
                targetDocument.IsDirty = true;
                if (_docs.Panes.TryGetValue(Path.GetFullPath(choice.FilePath), out var targetPane))
                {
                    targetPane.Author.RefreshAttributeNotes(target.Node);
                }
                else
                {
                    targetDocument.Save(); // штатная атомарная запись DitaDocument
                }

                _setStatus(Loc.T("Msg_XrefTargetIdAdded", id, Path.GetFileName(choice.FilePath)));
            });
        }

        return xref;
    }
}

/// <summary>
/// Отложенные изменения целей (новые id и запись закрытых документов) для одного окна сноски.
/// Резервы уникальны внутри документа и внутри транзакции; ApplyPending идемпотентно очищает очередь.
/// </summary>
public sealed class CrossReferenceTransaction
{
    private readonly CrossReferenceService _service;
    private readonly List<Action> _pending = new();
    private readonly Dictionary<DitaNode, string> _allocated = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DitaDocument, HashSet<string>> _reserved = new(ReferenceEqualityComparer.Instance);

    internal CrossReferenceTransaction(CrossReferenceService service) => _service = service;

    public DitaDocument? DocumentFor(string path) => _service.DocumentFor(path);

    public DitaNode? Create(string sourceFile, CrossReferenceChoice choice) => _service.Build(sourceFile, choice, this);

    internal void Defer(Action action) => _pending.Add(action);

    internal string ReserveId(DitaDocument document, XrefTarget target, out bool added)
    {
        if (_allocated.TryGetValue(target.Node, out var existing))
        {
            added = false;
            return existing;
        }

        if (!_reserved.TryGetValue(document, out var used))
        {
            used = new HashSet<string>(
                document.Root.DescendantsAndSelf().Select(n => n.GetAttribute("id"))
                    .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!),
                StringComparer.Ordinal);
            _reserved[document] = used;
        }

        var prefix = XrefTargets.IdPrefix(target.Kind);
        for (var n = 1; ; n++)
        {
            var candidate = prefix + "_" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!used.Add(candidate))
            {
                continue;
            }

            _allocated[target.Node] = candidate;
            added = true;
            return candidate;
        }
    }

    /// <summary>Применить накопленные id/сохранения; без Create или после отмены очередь пуста.</summary>
    public void ApplyPending()
    {
        var actions = _pending.ToList();
        _pending.Clear();
        foreach (var action in actions)
        {
            action();
        }
    }
}
```

`XrefTargets.EnsureId` неделим: он сразу пишет `id` и помечает `IsDirty`. Поэтому ту же семантику выдачи уникального `id` для отложенного пути выполняет `ReserveId`, а не вызов `EnsureId` из окна сноски; немедленный `CrossReferenceService.Create` по-прежнему применяет id до вставки, как раньше. `Save()` вызывается только при `ApplyPending` для закрытого документа и проходит штатный атомарный путь `DitaDocument`.

Удалите в сервисе прежний код ручной сборки `xref` и `InsertExternalLink` из `InsertViewModel.ImagesAndLinks.cs`: после этого `InsertExternalLink` больше не нужен.

- [ ] **Step 4: Переписать `InsertViewModel.InsertXref` на общий сервис**

Замените тело команды `InsertXref` и удалите приватный `InsertExternalLink`:

```csharp
[RelayCommand]
private async Task InsertXref()
{
    var pane = _docs.Current;
    var project = _workspace.Project;
    if (project is null || pane is null || pane.FilePath is null)
    {
        return;
    }

    pane.CommitPendingEdits();
    var service = new CrossReferenceService(project, _docs, text => _shell.StatusText = text);
    var tx = service.BeginTransaction();
    var choice = await _ui.Dialogs.InsertCrossReferenceAsync(project, pane.FilePath, tx.DocumentFor);
    if (choice is null)
    {
        return;
    }

    var xref = tx.Create(pane.FilePath, choice);
    if (xref is null)
    {
        if (choice.IsExternal)
        {
            _shell.StatusText = Loc.T("Xref_ExternalAddressEmpty");
        }

        return;
    }

    tx.ApplyPending(); // для основного редактора — как прежний EnsureId до вставки
    if (!pane.Author.InsertInlineNode(xref))
    {
        _shell.StatusText = Loc.T("Msg_PutTheCursorInTheText");
        return;
    }

    _docs.RefreshAllTabTitles();
}
```

- [ ] **Step 5: Прогнать новые тесты и существующий сценарий диалога**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~CrossReferenceServiceTests|FullyQualifiedName~CrossReferenceDialog_InsertsXrefToFigure_AddingId"`
Expected: PASS. В частности, старый сценарий по-прежнему получает `#x/fig_1`, `xref-full` и не создаёт `outputclass` для формы по умолчанию; внешняя ссылка сохраняет `scope="external"`.

- [ ] **Step 6: Закоммитить**

```pwsh
git add src/DitaStudio.Presentation/Services/CrossReferenceService.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.ImagesAndLinks.cs tests/DitaStudio.Desktop.Tests/CrossReferenceServiceTests.cs
git commit -m "refactor: centralize cross-reference creation"
```

---

### Task 3: Фоновый placeholder в `BlockEditor`

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`
- Create: `tests/DitaStudio.Desktop.Tests/BlockEditorPlaceholderTests.cs`

**Interfaces:**
- Consumes: `BlockEditor.Document` (`AvaloniaEdit.TextDocument`), `_content.Length`, `TextView.BackgroundRenderers`, `KnownLayer.Background`, ресурс темы `TextMuted`.
- Produces: `public string? BlockEditor.PlaceholderText { get; set; }`, `public bool BlockEditor.IsPlaceholderVisible { get; }`, `public IBrush? BlockEditor.PlaceholderBrush { get; }`.
- `PlaceholderText = null` или пустая строка отключает отрисовку. Фон рисуется только при пустом `Document` и пустом `InlineContent`; узел `fn` при этом остаётся `<fn/>` без текстовых детей.

- [ ] **Step 1: Написать падающий headless-тест**

Создайте `tests\DitaStudio.Desktop.Tests\BlockEditorPlaceholderTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class BlockEditorPlaceholderTests
{
    private const string Hint = "Текст сноски";

    private static (Window Window, BlockEditor Editor, DitaNode Fn) Show()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><p>Текст<fn/></p></conbody></concept>");
        var fn = document.Root.Descendants().Single(n => n.Name == "fn");
        var editor = new BlockEditor(InlineContent.FromNode(fn)) { PlaceholderText = Hint };
        var window = new Window { Width = 500, Height = 120, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, editor, fn);
    }

    [AvaloniaFact]
    public void Placeholder_IsBackgroundOnly_AndReturnsAfterClearing()
    {
        var (window, editor, fn) = Show();

        Assert.Equal(string.Empty, editor.Text);
        Assert.True(editor.IsPlaceholderVisible);
        Assert.Equal("<fn/>", XmlSerializer.ToXml(fn));
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == Hint);
        Assert.True(window.TryFindResource("TextMuted", window.ActualThemeVariant, out var muted));
        Assert.Equal(((ISolidColorBrush)muted!).Color, ((ISolidColorBrush)editor.PlaceholderBrush!).Color);

        // Подсказка не является текстом документа: выделить и скопировать её нельзя.
        editor.SelectAll();
        Assert.Equal(string.Empty, editor.SelectedText);

        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("Пояснение");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Пояснение", editor.Text);
        Assert.False(editor.IsPlaceholderVisible);
        editor.Flush();
        Assert.Equal("Пояснение", fn.InnerText);

        editor.Select(0, editor.Text.Length);
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Dispatcher.UIThread.RunJobs();
        editor.Flush();

        Assert.Equal(string.Empty, editor.Text);
        Assert.True(editor.IsPlaceholderVisible);
        Assert.Empty(fn.Children);
        window.Close();
    }
}
```

- [ ] **Step 2: Убедиться, что тест падает**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~BlockEditorPlaceholderTests"`
Expected: FAIL компиляции: у `BlockEditor` нет `PlaceholderText`, `IsPlaceholderVisible` и `PlaceholderBrush`.

- [ ] **Step 3: Добавить свойство, слой и фоновый рендерер**

В `BlockEditor.cs` добавьте `using System.Globalization;`. Рядом с полем `_misspellings`:

```csharp
private string? _placeholderText;
```

После свойства `Content` (до событий) добавьте:

```csharp
/// <summary>Необязательная фоновая подсказка пустого редактора; в документ и буфер она не входит.</summary>
public string? PlaceholderText
{
    get => _placeholderText;
    set
    {
        if (_placeholderText == value)
        {
            return;
        }

        _placeholderText = value;
        TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }
}

/// <summary>Рисуется ли сейчас фоновая подсказка (её нет в TextDocument и в InlineContent).</summary>
public bool IsPlaceholderVisible =>
    !string.IsNullOrEmpty(_placeholderText) && Document.TextLength == 0 && _content.Length == 0;

/// <summary>Кисть подсказки — та же muted-кисть темы, что у второстепенных подписей.</summary>
public IBrush? PlaceholderBrush => ThemeBrush("TextMuted");
```

В конструкторе рядом с `new SelectionRenderer(this)` зарегистрируйте слой:

```csharp
TextArea.TextView.BackgroundRenderers.Add(new PlaceholderRenderer(this));
```

В `OnDocumentChanged`, после `_content.Replace(...)`, добавьте сброс слоя, чтобы вход и полное удаление текста сразу скрывали/возвращали подсказку:

```csharp
if (!string.IsNullOrEmpty(_placeholderText))
{
    TextArea.TextView.InvalidateLayer(KnownLayer.Background);
}
```

Рядом с `SelectionRenderer` добавьте:

```csharp
/// <summary>Фоновая подсказка пустого редактора: рисуется ниже текста и не является узлом документа.</summary>
private sealed class PlaceholderRenderer : IBackgroundRenderer
{
    private readonly BlockEditor _editor;

    public PlaceholderRenderer(BlockEditor editor) => _editor = editor;

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!_editor.IsPlaceholderVisible || textView.VisualLines.Count == 0)
        {
            return;
        }

        var text = new FormattedText(
            _editor.PlaceholderText!,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(_editor.FontFamily, _editor.FontStyle, _editor.FontWeight),
            _editor.FontSize,
            _editor.PlaceholderBrush ?? Brushes.Gray);
        var line = textView.VisualLines[0];
        var y = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.TextTop) -
                textView.ScrollOffset.Y;
        drawingContext.DrawText(text, new Point(-textView.ScrollOffset.X, y));
    }
}
```

`ThemeBrush("TextMuted")` в это время уже возвращает кисть темы; переключение темы вызывает `ActualThemeVariantChanged → Redraw`, поэтому отдельная привязка не нужна. Никакого `TextBlock` для подсказки не создаётся.

- [ ] **Step 4: Прогнать тест**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~BlockEditorPlaceholderTests"`
Expected: PASS: после ввода `IsPlaceholderVisible == false`, `fn.InnerText == "Пояснение"`; после полного удаления `fn.Children` пусты, подсказка снова активна.

- [ ] **Step 5: Закоммитить**

```pwsh
git add src/DitaStudio.Desktop/Authoring/BlockEditor.cs tests/DitaStudio.Desktop.Tests/BlockEditorPlaceholderTests.cs
git commit -m "feat: draw a background placeholder for empty block editors"
```

---

### Task 4: Модальное окно «Сноска», вложенный выбор xref и замена выделения

**Files:**
- Create: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.Footnotes.cs`
- Modify: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.cs`
- Modify: `src/DitaStudio.Desktop/Services/AvaloniaDialogService.CrossReference.cs`
- Modify: `src/DitaStudio.Presentation/Services/IDialogService.cs`
- Modify: `src/DitaStudio.Presentation/Services/FootnoteEdit.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/BlockEditor.cs`
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`
- Test: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`

**Interfaces:**
- Consumes: `FootnoteEditSession`, `CrossReferenceTransaction`, `DitaProject`, `AvaloniaDialogService.Shell`, `AvaloniaDialogService.ShowAsync`, `BlockEditor.InsertInlineNode`, `InlineContent.FromNode`.
- Produces: `public sealed record FootnoteDialogRequest(FootnoteEditSession Session, DitaProject? Project, string? SourceFile, CrossReferenceTransaction? CrossReferences)`.
- Produces: `IDialogService.EditFootnoteAsync(FootnoteDialogRequest request)` (default `Task.FromResult(false)` для оболочек без окна).
- Produces: приватные `AvaloniaDialogService.ShowAsync(Window window, Window? owner = null)` и `PickCrossReferenceAsync(..., Window? owner)`; публичный `InsertCrossReferenceAsync` остаётся с прежней сигнатурой.
- `BlockEditor.InsertInlineNode(DitaNode node)` теперь заменяет непустое выделение (а не только вставляет в его начало); это используют и основная команда xref, и окно сноски.

- [ ] **Step 1: Написать падающий тест окна и вложенного выбора**

В `MainWindowTests.cs` добавьте импорты `Avalonia.Input`, `DitaStudio.Desktop.Authoring`, `DitaStudio.Presentation.Services`. В конец класса, перед `OpenAsync`, добавьте помощники:

```csharp
private static async Task WaitForAsync(Func<bool> condition)
{
    for (var i = 0; i < 200 && !condition(); i++)
    {
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(10);
    }

    Dispatcher.UIThread.RunJobs();
    Assert.True(condition());
}

private static async Task AddFootnoteReferenceAsync(Window footnote, string targetTitle)
{
    var add = footnote.GetLogicalDescendants().OfType<Button>()
        .Single(b => b.Content as string == "Вставить перекрёстную ссылку…");
    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    await WaitForAsync(() => footnote.OwnedWindows.Count > 0);

    var picker = Assert.Single(footnote.OwnedWindows); // вложенное окно принадлежит сноске
    ComboBox Combo(string name) => picker.GetLogicalDescendants().OfType<ComboBox>()
        .First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);
    var kinds = Combo("Тип ссылки:");
    kinds.SelectedItem = kinds.Items.Cast<object>().First(i => i.ToString() == "Рисунок");
    Dispatcher.UIThread.RunJobs();
    var targets = picker.GetLogicalDescendants().OfType<ListBox>().First();
    targets.SelectedItem = targets.Items.Cast<object>().First(i => i.ToString() == targetTitle);
    var forms = Combo("Вставить ссылку на:");
    forms.SelectedItem = forms.Items.Cast<object>().First(i => i.ToString() == "Название целиком");
    picker.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    await WaitForAsync(() => footnote.OwnedWindows.Count == 0);
    await Task.Delay(20);
    Dispatcher.UIThread.RunJobs();
}
```

Добавьте тест:

```csharp
[AvaloniaFact]
public async Task FootnoteDialog_EditsDraftWithSeveralXrefs_AndAppliesTargetsOnlyOnInsert()
{
    var (window, vm) = await OpenAsync();
    var path = Path.Combine(_project, "concepts", "footnote-dialog.dita");
    File.WriteAllText(path,
        "<concept id=\"fd\"><title>Сноски</title><conbody><p>Основной текст.</p>" +
        "<fig><title>Первая схема</title></fig><fig><title>Вторая схема</title></fig>" +
        "</conbody></concept>");
    var pane = (DocumentView)vm.OpenDocument!(path)!;
    Dispatcher.UIThread.RunJobs();
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
    var draft = DitaNode.Element("fn");
    var commits = 0;
    var session = new FootnoteEditSession(draft, () =>
    {
        commits++;
        return null;
    });
    var xrefs = new CrossReferenceService(vm.Project!, vm.Documents, text => vm.StatusText = text).BeginTransaction();
    var running = vm.Dialogs.EditFootnoteAsync(new FootnoteDialogRequest(session, vm.Project, pane.FilePath, xrefs));
    Dispatcher.UIThread.RunJobs();
    var dialog = Assert.Single(window.OwnedWindows);
    Assert.Equal("Сноска", dialog.Title);
    Assert.Contains(dialog.GetLogicalDescendants().OfType<Button>(),
        b => b.Content as string == "Вставить перекрёстную ссылку…");
    var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
    note.FocusEditor(0);
    Dispatcher.UIThread.RunJobs();
    dialog.KeyTextInput("Пояснение ");
    Dispatcher.UIThread.RunJobs();
    await AddFootnoteReferenceAsync(dialog, "Рисунок 1. Первая схема");
    note.FocusEditor(note.Text.Length);
    Dispatcher.UIThread.RunJobs();
    dialog.KeyTextInput(" и ");
    Dispatcher.UIThread.RunJobs();
    await AddFootnoteReferenceAsync(dialog, "Рисунок 2. Вторая схема");

    Assert.Equal(2, draft.Descendants().Count(n => n.Name == "xref"));
    Assert.Contains("Пояснение", draft.InnerText);
    Assert.Contains(" и ", draft.InnerText);
    Assert.All(pane.Document.Root.Descendants().Where(n => n.Name == "fig"),
        f => Assert.Null(f.GetAttribute("id")));
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
    Assert.Equal(0, commits);

    dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    var accepted = await running;
    Dispatcher.UIThread.RunJobs();

    Assert.True(accepted);
    Assert.Equal(1, commits);
    Assert.Empty(window.OwnedWindows);
    Assert.Equal(new[] { "fig_1", "fig_2" }, pane.Document.Root.Descendants()
        .Where(n => n.Name == "fig").Select(f => f.GetAttribute("id")).ToArray());
    window.Close();
}
```

В `AuthorViewTests.cs` добавьте проверку замены выделения (рядом с `InsertInlineNode_AddsChipAtCaret`):

```csharp
[AvaloniaFact]
public void InsertInlineNode_ReplacesSelection()
{
    var (window, author, document, _) = Show();
    var second = Paragraphs(document)[1];
    var editor = Focus(window, author, second, 0);
    editor.Select("Второй".Length, " абзац".Length);
    var xref = DitaNode.Element("xref");
    xref.SetAttribute("href", "other.dita");
    Assert.True(author.Surface.InsertInlineNode(xref));
    Assert.Equal("<p>Второй<xref href=\"other.dita\"/>.</p>", DitaStudio.Core.Model.XmlSerializer.ToXml(second));
    window.Close();
}
```

- [ ] **Step 2: Убедиться, что новые тесты падают**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FootnoteDialog_EditsDraftWithSeveralXrefs_AndAppliesTargetsOnlyOnInsert|FullyQualifiedName~InsertInlineNode_ReplacesSelection"`
Expected: FAIL компиляции: нет `FootnoteDialogRequest`, `IDialogService.EditFootnoteAsync`, `CrossReferenceService`.

- [ ] **Step 3: Добавить контракт запроса и метод сервиса диалогов**

В конец `FootnoteEdit.cs` добавьте:

```csharp
/// <summary>Запрос окна сноски: черновик, проект/файл для xref и транзакция целей (может быть null вне проекта).</summary>
public sealed record FootnoteDialogRequest(
    FootnoteEditSession Session,
    DitaStudio.Core.Project.DitaProject? Project,
    string? SourceFile,
    CrossReferenceTransaction? CrossReferences);
```

В `IDialogService.cs` после `InsertCrossReferenceAsync` добавьте:

```csharp
/// <summary>Модальное окно сноски: редактирует черновик и вызывает Commit только по «Вставить».</summary>
Task<bool> EditFootnoteAsync(FootnoteDialogRequest request) => Task.FromResult(false);
```

Новые строки в обоих `Strings*.resx` (ключ — русское/английское значение):

```xml
<data name="Btn_InsertCrossReference" xml:space="preserve"><value>Вставить перекрёстную ссылку…</value></data>
<data name="Msg_FootnoteNotAllowed" xml:space="preserve"><value>Сноску нельзя вставить в это место: контент-модель DITA не допускает fn здесь. Документ не изменён.</value></data>
<data name="Msg_PutCursorForFootnote" xml:space="preserve"><value>Поставьте курсор в текст, куда вставить сноску.</value></data>
<data name="Msg_FootnoteCrossReferenceFailed" xml:space="preserve"><value>Не удалось создать перекрёстную ссылку: выберите цель внутри проекта или укажите адрес внешнего ресурса.</value></data>
<data name="Author_EditFootnote" xml:space="preserve"><value>Изменение сноски</value></data>
```

Для `Strings.resx` те же ключи по-английски: `Insert Cross-Reference…`, `A footnote cannot be inserted here: the DITA content model does not allow fn. The document was not changed.`, `Put the cursor in the text where the footnote should be inserted.`, `Could not create the cross-reference: choose a project target or enter an external address.`, `Edit footnote`.

- [ ] **Step 4: Сделать `ShowAsync` владельцем и вынести общий выбор xref**

В `AvaloniaDialogService.cs` замените `ShowAsync` на:

```csharp
private async Task<bool> ShowAsync(Window window, Window? owner = null)
{
    owner ??= _owner();
    if (owner is null)
    {
        return false;
    }

    return await window.ShowDialog<bool?>(owner) == true;
}
```

В `AvaloniaDialogService.CrossReference.cs` оставьте публичную сигнатуру, но делегируйте её приватному методу с владельцем. Переименуйте существующий метод в `private async Task<CrossReferenceChoice?> PickCrossReferenceAsync(DitaProject project, string currentFile, Func<string, DitaDocument?> documentFor, Window? owner)` и в конце замените `return await ShowAsync(window) ? result : null;` на `return await ShowAsync(window, owner) ? result : null;`. Добавьте обёртку:

```csharp
public Task<CrossReferenceChoice?> InsertCrossReferenceAsync(
    DitaProject project, string currentFile, Func<string, DitaDocument?> documentFor) =>
    PickCrossReferenceAsync(project, currentFile, documentFor, owner: null);
```

При вызове из окна сноски передаётся именованный аргумент `owner: window`; `ShowDialog<bool?>` получает владельца-сноску, и выбор оказывается поверх неё.

- [ ] **Step 5: Реализовать окно сноски**

Создайте `src\DitaStudio.Desktop\Services\AvaloniaDialogService.Footnotes.cs`:

```csharp
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DitaStudio.Core.Localization;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Desktop.Services;

public sealed partial class AvaloniaDialogService
{
    public async Task<bool> EditFootnoteAsync(FootnoteDialogRequest request)
    {
        var editor = new BlockEditor(InlineContent.FromNode(request.Session.Draft))
        {
            PlaceholderText = Loc.T("Msg_FootnoteText"),
            Height = 150,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        AutomationProperties.SetName(editor, Loc.T("Msg_FootnoteText"));
        var error = WithBrush(Wrapped(string.Empty, 0), "Danger");
        error.IsVisible = false;
        var crossReference = new Button
        {
            Content = Loc.T("Btn_InsertCrossReference"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = request.CrossReferences is not null && request.Project is not null && request.SourceFile is not null
        };
        var cancel = new Button { Content = Loc.T("Dlg_Cancel"), Padding = new Thickness(18, 5, 18, 5), IsCancel = true };
        var insert = new Button { Content = Loc.T("Author_Paste"), Padding = new Thickness(18, 5, 18, 5) };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0)
        };
        actions.Children.Add(cancel);
        actions.Children.Add(insert);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        bottom.Children.Add(error);
        bottom.Children.Add(crossReference);
        bottom.Children.Add(actions);
        var frame = new Border
        {
            Child = editor,
            Padding = new Thickness(6),
            BorderThickness = new Thickness(1),
            MinHeight = 150,
            Margin = new Thickness(0, 4, 0, 0)
        };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("Surface"));
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Line"));
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(frame);
        var window = Shell(Loc.T("Menu_Footnote"), root, 560, 420, autoHeight: false);

        crossReference.Click += async (_, _) =>
        {
            if (request.CrossReferences is null || request.Project is null || request.SourceFile is null)
            {
                return;
            }

            var choice = await PickCrossReferenceAsync(
                request.Project, request.SourceFile, request.CrossReferences.DocumentFor, owner: window);
            if (choice is null)
            {
                return;
            }

            var xref = request.CrossReferences.Create(request.SourceFile, choice);
            if (xref is null)
            {
                error.Text = Loc.T("Msg_FootnoteCrossReferenceFailed");
                error.IsVisible = true;
                return;
            }

            editor.InsertInlineNode(xref);
            error.IsVisible = false;
            editor.TextArea.Focus();
        };
        cancel.Click += (_, _) => window.Close(false);
        insert.Click += (_, _) =>
        {
            editor.Flush(); // текст и xref-плашки сначала попадают в Draft, не в документ
            var message = request.Session.Commit();
            if (message is not null)
            {
                error.Text = message;
                error.IsVisible = true;
                editor.TextArea.Focus();
                return;
            }

            // Цель могла не иметь id; она получает зарезервированный id только после успешного Commit.
            request.CrossReferences?.ApplyPending();
            window.Close(true);
        };
        window.Opened += (_, _) => editor.FocusEditor(0);
        return await ShowAsync(window);
    }
}
```

В `BlockEditor.InsertInlineNode` в самом начале замените вычисление `offset` на:

```csharp
if (!TextArea.Selection.IsEmpty)
{
    var selected = TextArea.Selection.SurroundingSegment;
    Document.Remove(selected.Offset, selected.Length);
    CaretOffset = selected.Offset;
}

var offset = CaretOffset;
```

Остальные ветки (`xref` с текстом и пустой chip) уже используют `offset`; поэтому и вставка ссылки в основной редактор, и в черновик заменяют выделенный текст, а не дописывают его.

- [ ] **Step 6: Прогнать новые тесты и соседний выбор xref**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FootnoteDialog_EditsDraftWithSeveralXrefs_AndAppliesTargetsOnlyOnInsert|FullyQualifiedName~InsertInlineNode_ReplacesSelection|FullyQualifiedName~CrossReferenceDialog_InsertsXrefToFigure_AddingId"`
Expected: PASS. Окно сноски одно у главного окна, выбор — одно у окна сноски; до «Вставить» у цели нет `id`, после — `fig_1`/`fig_2`; существующий выбор xref работает как раньше.

- [ ] **Step 7: Закоммитить**

```pwsh
git add src/DitaStudio.Desktop/Services/AvaloniaDialogService.Footnotes.cs src/DitaStudio.Desktop/Services/AvaloniaDialogService.cs src/DitaStudio.Desktop/Services/AvaloniaDialogService.CrossReference.cs src/DitaStudio.Presentation/Services/IDialogService.cs src/DitaStudio.Presentation/Services/FootnoteEdit.cs src/DitaStudio.Desktop/Authoring/BlockEditor.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Desktop.Tests/MainWindowTests.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat: add modal footnote editor with nested cross references"
```

---

### Task 5: Черновик и отложенная запись в `AuthorView`

**Files:**
- Create: `src/DitaStudio.Desktop/Authoring/AuthorView.Footnotes.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs`
- Modify: `src/DitaStudio.Presentation/Services/IDocumentView.cs`
- Test: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`

**Interfaces:**
- Consumes: `InlineContent.CopyNodes`, `FootnoteEditSession`, `DitaCatalog.CanInsert`, `DitaCatalog.ChildNames`, `ModelAutomaton.Validate`, `AuthorView.BeforeStructuralEdit/DocumentModified/Modified/RebuildAround`.
- Produces в `IAuthorSurface`:
  - `FootnoteEditSession? PrepareFootnote() => null;`
  - `FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn) => null;`
- Produces в `AuthorView`: `FootnoteEditSession? PrepareFootnote()`, `FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn)`, `void ReloadFootnote(DitaNode fn)`, `event EventHandler<DitaNode>? FootnoteEditRequested`.
- Новый `fn` вставляется в `editor.Content` через `CopyNodes` только в `CommitNewFootnote`; существующий получает клонированных детей, его атрибуты и сам узел остаются. При отказе контент-модели `Commit()` возвращает русский текст `Msg_FootnoteNotAllowed`, не вызывая `BeforeStructuralEdit`.

- [ ] **Step 1: Написать падающие headless-тесты модели и сессии**

В `AuthorViewTests.cs` добавьте три теста (рядом с `Footnotes_AreChipsInText_EditedInFootnotesArea`):

```csharp
[AvaloniaFact]
public void PrepareFootnote_CapturesSelectionWithoutMutation_ThenCommitsInOneUndo()
{
    var (window, author, document, undo) = Show(
        "<concept id=\"c\"><title>Сноски</title><conbody>" +
        "<p>До <b>выделено</b> после.</p></conbody></concept>");
    var p = Paragraphs(document)[0];
    var editor = Focus(window, author, p, 0);
    editor.Select("До ".Length, "выделено".Length);
    Dispatcher.UIThread.RunJobs();
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root);

    var session = author.Surface.PrepareFootnote();

    Assert.NotNull(session);
    Assert.Equal("<fn><b>выделено</b></fn>", DitaStudio.Core.Model.XmlSerializer.ToXml(session!.Draft));
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
    Assert.Empty(undo);
    Assert.False(document.IsDirty);

    session.Draft.Add(DitaNode.Text("!"));
    Assert.Null(session.Commit());

    Assert.Equal("<p>До <fn><b>выделено</b>!</fn> после.</p>",
        DitaStudio.Core.Model.XmlSerializer.ToXml(p));
    Assert.Single(undo);
    Assert.Contains("Вставка <fn>", undo[0]);
    Assert.True(document.IsDirty);
    window.Close();
}

[AvaloniaFact]
public void PrepareFootnoteEdit_PreservesAttrs_AndReloadsTheLowerEditor()
{
    var (window, author, document, undo) = Show(
        "<concept id=\"c\"><title>Сноски</title><conbody>" +
        "<p>Текст<fn id=\"f1\" callout=\"a\">Старый текст.</fn>.</p></conbody></concept>");
    var p = Paragraphs(document)[0];
    var fn = p.FirstElement("fn")!;
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root);

    var session = author.Surface.PrepareFootnoteEdit(fn);

    Assert.NotNull(session);
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
    Assert.Empty(undo);
    foreach (var child in session!.Draft.Children.ToList())
    {
        child.RemoveSelf();
    }

    session.Draft.Add(DitaNode.Text("Новый текст."));
    Assert.Null(session.Commit());

    Assert.Same(fn, p.FirstElement("fn"));
    Assert.Equal("f1", fn.GetAttribute("id"));
    Assert.Equal("a", fn.GetAttribute("callout"));
    Assert.Equal("Новый текст.", fn.InnerText);
    Assert.Equal("Новый текст.", author.EditorFor(fn)!.Text); // нижняя область перечитала тот же узел
    Assert.Single(undo);
    window.Close();
}

[AvaloniaFact]
public void PrepareFootnote_ModelRejectsFn_ReturnsMessageWithoutMutation()
{
    var constrained = DitaCatalog.Builtin.WithElements(new[]
    {
        new ElementDef("p", "- topic/p ", DisplayKind.Block, "(#PCDATA)*",
            new Dictionary<string, AttributeDef>(), "Абзац только с текстом")
    });
    DitaCatalog.Activate(constrained);
    try
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Без сносок</title><conbody><p>Текст</p></conbody></concept>");
        var p = Paragraphs(document)[0];
        Focus(window, author, p, 2);
        var before = DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root);

        var session = author.Surface.PrepareFootnote();

        Assert.NotNull(session);
        var error = session!.Commit();
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Contains("контент-модель", error);
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(document.Root));
        Assert.Empty(undo);
        Assert.False(document.IsDirty);
        window.Close();
    }
    finally
    {
        DitaCatalog.Activate(null);
    }
}
```

- [ ] **Step 2: Убедиться, что тесты падают**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PrepareFootnote_CapturesSelectionWithoutMutation|FullyQualifiedName~PrepareFootnoteEdit_PreservesAttrs|FullyQualifiedName~PrepareFootnote_ModelRejectsFn"`
Expected: FAIL компиляции: у `IAuthorSurface` нет `PrepareFootnote`/`PrepareFootnoteEdit`.

- [ ] **Step 3: Расширить контракт `IAuthorSurface`**

В `IDocumentView.cs` внутри `IAuthorSurface` после `InsertElement` добавьте:

```csharp
/// <summary>Черновик новой сноски у курсора/поверх выделения; документ и отмена не меняются.</summary>
FootnoteEditSession? PrepareFootnote() => null;

/// <summary>Черновик существующей сноски; Commit заменяет детей, сохраняя атрибуты fn.</summary>
FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn) => null;
```

- [ ] **Step 4: Реализовать сессию в `AuthorView`**

Создайте `src\DitaStudio.Desktop\Authoring\AuthorView.Footnotes.cs`:

```csharp
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Desktop.Authoring;

public sealed partial class AuthorView
{
    /// <summary>Щелчок по плашке fn: окно открывает ViewModel через команду/подписчика.</summary>
    public event EventHandler<DitaNode>? FootnoteEditRequested;

    /// <summary>Готовит отдельный fn из выделения; ни fn, ни снимок отмены не создаются до Commit.</summary>
    public FootnoteEditSession? PrepareFootnote()
    {
        if (CurrentNode is null || ActiveEditorFor(CurrentNode) is not { } editor)
        {
            return null;
        }

        FlushPendingEdits(); // ввод до открытия окна уже является правкой пользователя, не текстом сноски
        var selection = editor.TextArea.Selection;
        var offset = selection.IsEmpty ? editor.CaretOffset : selection.SurroundingSegment.Offset;
        var length = selection.IsEmpty ? 0 : selection.SurroundingSegment.Length;
        var draft = DitaNode.Element("fn");
        foreach (var node in editor.Content.CopyNodes(offset, offset + length))
        {
            draft.Add(node);
        }

        return new FootnoteEditSession(draft, () => CommitNewFootnote(editor, offset, length, draft));
    }

    /// <summary>Копия детей существующего fn для окна; атрибуты остаются на исходном узле.</summary>
    public FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, fn)))
        {
            return null;
        }

        FlushPendingEdits();
        var draft = DitaNode.Element("fn");
        foreach (var child in fn.Children)
        {
            draft.Add(child.CloneDeep());
        }

        return new FootnoteEditSession(draft, () => CommitFootnoteEdit(fn, draft));
    }

    /// <summary>После записи из окна нижняя область должна перечитать тот же узел, а не остаться со старым Text.</summary>
    public void ReloadFootnote(DitaNode fn)
    {
        RefreshFootnotes();
        if (_editors.TryGetValue(fn, out var editor))
        {
            editor.Reload();
            editor.TextArea.TextView.Redraw();
        }

        foreach (var each in _order)
        {
            each.TextArea.TextView.Redraw();
        }
    }

    private string? CommitNewFootnote(BlockEditor editor, int offset, int length, DitaNode draft)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, editor.Node)))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        var content = editor.Content;
        if (!ContentModelAllows(editor.Node, draft, out var error) ||
            offset < 0 || length < 0 || offset + length > content.Length)
        {
            return error ?? Loc.T("Msg_FootnoteNotAllowed");
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_Insert0", "fn"));
        content.Replace(offset, length, string.Empty);
        content.InsertChip(offset, draft);
        content.WriteBack();
        Modified();
        RebuildAround(editor.Node, editor.Node, offset + 1);
        return null;
    }

    private string? CommitFootnoteEdit(DitaNode original, DitaNode draft)
    {
        if (Document is null || !Document.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, original)))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        if (!DraftFitsFn(draft))
        {
            return Loc.T("Msg_FootnoteNotAllowed");
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_EditFootnote"));
        foreach (var child in original.Children.ToList())
        {
            original.Remove(child);
        }

        foreach (var child in draft.Children)
        {
            original.Add(child.CloneDeep());
        }

        Modified();
        ReloadFootnote(original);
        return null;
    }

    private static bool ContentModelAllows(DitaNode host, DitaNode draft, out string? error)
    {
        error = null;
        if (!DraftFitsFn(draft))
        {
            error = Loc.T("Msg_FootnoteNotAllowed");
            return false;
        }

        var hostDef = DitaCatalog.Default.Get(host.Name);
        if (hostDef is null || !hostDef.IsMixed ||
            !DitaCatalog.Default.CanInsert(host, "fn", DitaCatalog.ChildNames(host).Count))
        {
            error = Loc.T("Msg_FootnoteNotAllowed");
            return false;
        }

        return true;
    }

    private static bool DraftFitsFn(DitaNode draft)
    {
        var def = DitaCatalog.Default.Get(draft.Name);
        return def is not null &&
               def.Automaton.Validate(DitaCatalog.ChildNames(draft), out _, out _);
    }
}
```

В `AuthorView.cs` добавьте `using DitaStudio.Presentation.Services;`. В конце существующего `private sealed class AuthorViewSurface` (перед `InsertInlineElement`) добавьте:

```csharp
public override FootnoteEditSession? PrepareFootnote() => _view.PrepareFootnote();

public override FootnoteEditSession? PrepareFootnoteEdit(DitaNode fn) => _view.PrepareFootnoteEdit(fn);
```

- [ ] **Step 5: Отрисовать подсказку в fn и направить щелчок по плашке в событие**

В `AuthorView.Building.cs` в `CreateEditor`, сразу после `var editor = new BlockEditor(content);`, добавьте:

```csharp
if (node.Name == "fn")
{
    // Подсказка — фон BlockEditor, а не текст fn (нижняя область и будущее окно).
    editor.PlaceholderText = Loc.T("Msg_FootnoteText");
}
```

В том же методе замените обработчик `editor.ChipClicked`:

```csharp
editor.ChipClicked += (_, e) =>
{
    if (e.Node.Name == "fn")
    {
        FootnoteEditRequested?.Invoke(this, e.Node);
    }
    else
    {
        EditChip(e.Node, e.Control, editor);
    }
};
```

`ChipEdit.CanEdit("fn")` остаётся `false`: fn не открывает старое всплывающее окно атрибутов.

- [ ] **Step 6: Прогнать новые тесты и существующие сноски**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~PrepareFootnote_CapturesSelectionWithoutMutation|FullyQualifiedName~PrepareFootnoteEdit_PreservesAttrs|FullyQualifiedName~PrepareFootnote_ModelRejectsFn|FullyQualifiedName~Footnotes_AreChipsInText_EditedInFootnotesArea"`
Expected: PASS. После `Commit` новый `fn` — один шаг отмены; старый `fn` сохраняет `id`/`callout`; нижний `BlockEditor.Text` совпадает с новым `InnerText`; ограниченная модель не меняет документ.

- [ ] **Step 7: Закоммитить**

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.Footnotes.cs src/DitaStudio.Desktop/Authoring/AuthorView.Building.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Presentation/Services/IDocumentView.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs
git commit -m "feat: prepare and commit footnote drafts from the author view"
```

---

### Task 6: Подключить команду и щелчок по плашке, удалить литерал-заглушку

**Files:**
- Create: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.Footnotes.cs`
- Modify: `src/DitaStudio.Presentation/ViewModels/InsertViewModel.cs`
- Modify: `src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs`
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs`
- Modify: `src/DitaStudio.Presentation/Authoring/InlineContent.cs` (только устаревшие комментарии про «текст правится в области»)
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.cs` (комментарий области «Сноски» и удалённая ветка `fn`)
- Test: `tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs`
- Test: `tests/DitaStudio.Desktop.Tests/MainWindowTests.cs`

**Interfaces:**
- Consumes: `IAuthorSurface.PrepareFootnote/PrepareFootnoteEdit`, `FootnoteDialogRequest`, `IDialogService.EditFootnoteAsync`, `CrossReferenceService.BeginTransaction`, `AuthorView.FootnoteEditRequested`, `AuthorView.ReloadFootnote`.
- Produces: `public Task InsertViewModel.EditFootnoteAsync(DitaNode fn)` (вход щелчка по плашке), команда `InsertFootnoteCommand` типа `IAsyncRelayCommand`, и публичный `InsertElementCommand` по-прежнему синхронный, но для имени `"fn"` запускает асинхронную команду и сразу возвращается.
- Produces: `AuthorSurfaceBase.InsertElement("fn")` и `AuthorViewSurface.InsertInlineElement(fn, …)` всегда `false` — единственный путь нового `fn` теперь `InsertFootnoteCommand → PrepareFootnote → EditFootnoteAsync → Commit`; `PlaceholderFor` больше не знает `"fn"`.

- [ ] **Step 1: Написать падающие интеграционные тесты команды, плашки и ошибки модели**

В `MainWindowTests.cs` добавьте `using DitaStudio.Core.Schema;` и `using Avalonia.VisualTree;` (если второго нет), затем в класс:

```csharp
private static void Click(Window window, Visual target)
{
    window.CaptureRenderedFrame();
    var point = target.TranslatePoint(new Point(4, 4), window)!.Value;
    window.MouseMove(point, RawInputModifiers.None);
    window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
    window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
}

[AvaloniaFact]
public async Task FootnoteCommand_SelectedTextAndTwoXrefs_AreOneUndoOperation()
{
    var (window, vm) = await OpenAsync();
    var path = Path.Combine(_project, "concepts", "footnote-command.dita");
    File.WriteAllText(path,
        "<concept id=\"fncmd\"><title>Сноски</title><conbody>" +
        "<p>Основной текст с выделением.</p>" +
        "<fig><title>Первая схема</title></fig><fig><title>Вторая схема</title></fig>" +
        "</conbody></concept>");
    var pane = (DocumentView)vm.OpenDocument!(path)!;
    Dispatcher.UIThread.RunJobs();
    var p = pane.Document.Root.Descendants().First(n => n.Name == "p");
    var editor = pane.AuthorEditor.EditorFor(p)!;
    var start = editor.Text.IndexOf("выделением", StringComparison.Ordinal);
    editor.FocusEditor(start);
    editor.Select(start, "выделением".Length);
    Dispatcher.UIThread.RunJobs();
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);

    var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
    Dispatcher.UIThread.RunJobs();
    var dialog = Assert.Single(window.OwnedWindows);
    Assert.Equal("Сноска", dialog.Title);
    var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
    Assert.Equal("выделением", note.Text);
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));

    note.FocusEditor(note.Text.Length);
    Dispatcher.UIThread.RunJobs();
    dialog.KeyTextInput(" — см. ");
    Dispatcher.UIThread.RunJobs();
    await AddFootnoteReferenceAsync(dialog, "Рисунок 1. Первая схема");
    note.FocusEditor(note.Text.Length);
    Dispatcher.UIThread.RunJobs();
    dialog.KeyTextInput(" и ");
    Dispatcher.UIThread.RunJobs();
    await AddFootnoteReferenceAsync(dialog, "Рисунок 2. Вторая схема");

    var draft = note.Node;
    Assert.Equal(2, draft.Descendants().Count(n => n.Name == "xref"));
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
    Assert.All(pane.Document.Root.Descendants().Where(n => n.Name == "fig"),
        f => Assert.Null(f.GetAttribute("id")));

    dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Assert.True(await running);
    Dispatcher.UIThread.RunJobs();

    var after = pane.Document.Root.Descendants().First(n => n.Name == "p");
    var fn = after.FirstElement("fn");
    Assert.NotNull(fn);
    Assert.StartsWith("выделением — см. ", fn!.InnerText);
    Assert.Equal(2, fn.Descendants().Count(n => n.Name == "xref"));
    Assert.DoesNotContain("выделением",
        string.Concat(after.Children.Where(c => c.Kind == NodeKind.Text).Select(c => c.Value)));
    Assert.Equal(new[] { "fig_1", "fig_2" }, pane.Document.Root.Descendants()
        .Where(n => n.Name == "fig").Select(f => f.GetAttribute("id")).ToArray());
    Assert.Equal("выделением — см. ", pane.AuthorEditor.EditorFor(fn)!.Text[.."выделением — см. ".Length]);
    Assert.Contains("fn", pane.Undo.NextUndoDescription);

    pane.PerformUndo();
    Dispatcher.UIThread.RunJobs();
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
    Assert.Null(pane.Document.Root.Descendants().First(n => n.Name == "p").FirstElement("fn"));
    window.Close();
}

[AvaloniaFact]
public async Task FootnoteChipClick_CancelKeepsModel_OkReloadsLowerEditorAndKeepsAttrs()
{
    var (window, vm) = await OpenAsync();
    var path = Path.Combine(_project, "concepts", "footnote-chip.dita");
    File.WriteAllText(path,
        "<concept id=\"fnchip\"><title>Сноски</title><conbody>" +
        "<p>Вступление<fn id=\"f1\" callout=\"a\">Исходный текст.</fn>.</p>" +
        "</conbody></concept>");
    var pane = (DocumentView)vm.OpenDocument!(path)!;
    Dispatcher.UIThread.RunJobs();
    var p = pane.Document.Root.Descendants().First(n => n.Name == "p");
    var fn = p.FirstElement("fn")!;
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
    var undoBefore = pane.Undo.NextUndoDescription;

    window.CaptureRenderedFrame();
    Dispatcher.UIThread.RunJobs();
    var chip = pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>()
        .First(t => t.Text?.StartsWith("сноска 1") == true);
    Click(window, chip);
    await WaitForAsync(() => window.OwnedWindows.Count > 0);
    var dialog = Assert.Single(window.OwnedWindows);
    var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
    Assert.Equal("Исходный текст.", note.Text);
    note.FocusEditor(note.Text.Length);
    Dispatcher.UIThread.RunJobs();
    dialog.KeyTextInput(" Уточнение.");
    Dispatcher.UIThread.RunJobs();
    dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Отмена")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    await WaitForAsync(() => window.OwnedWindows.Count == 0);
    await Task.Delay(20);
    Dispatcher.UIThread.RunJobs();
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
    Assert.Equal(undoBefore, pane.Undo.NextUndoDescription);
    Assert.Equal("Исходный текст.", pane.AuthorEditor.EditorFor(fn)!.Text);

    chip = pane.AuthorEditor.GetVisualDescendants().OfType<TextBlock>()
        .First(t => t.Text?.StartsWith("сноска 1") == true);
    Click(window, chip);
    await WaitForAsync(() => window.OwnedWindows.Count > 0);
    dialog = Assert.Single(window.OwnedWindows);
    note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
    Assert.Equal("Исходный текст.", note.Text);
    note.FocusEditor(note.Text.Length);
    Dispatcher.UIThread.RunJobs();
    dialog.KeyTextInput(" Уточнение.");
    dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    await WaitForAsync(() => window.OwnedWindows.Count == 0 &&
                             fn.InnerText == "Исходный текст. Уточнение.");

    Assert.Same(fn, pane.Document.Root.Descendants().First(n => n.Name == "p").FirstElement("fn"));
    Assert.Equal("f1", fn.GetAttribute("id"));
    Assert.Equal("a", fn.GetAttribute("callout"));
    Assert.Equal("Исходный текст. Уточнение.", fn.InnerText);
    Assert.Equal("Исходный текст. Уточнение.", pane.AuthorEditor.EditorFor(fn)!.Text);
    Assert.NotEqual(undoBefore, pane.Undo.NextUndoDescription);
    window.Close();
}

[AvaloniaFact]
public async Task FootnoteDialog_ContentModelError_StaysOpen_ThenCancelLeavesNoTrace()
{
    var (window, vm) = await OpenAsync();
    var pane = (DocumentView)vm.OpenDocument!(Path.Combine(_project, "concepts", "about.dita"))!;
    Dispatcher.UIThread.RunJobs();
    var p = pane.Document.Root.Descendants().First(n => n.Name == "p" && n.InnerText.Length > 10);
    pane.AuthorEditor.EditorFor(p)!.FocusEditor(1);
    Dispatcher.UIThread.RunJobs();
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root);
    var undoBefore = pane.Undo.NextUndoDescription;

    // Специализация с текстовым абзацем без фразовых элементов: fn здесь запрещён автоматом.
    DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[]
    {
        new ElementDef("p", "- topic/p ", DisplayKind.Block, "(#PCDATA)*",
            new Dictionary<string, AttributeDef>(), "Абзац только с текстом")
    }));
    try
    {
        var running = vm.Insert.InsertFootnoteCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var note = Assert.Single(dialog.GetLogicalDescendants().OfType<BlockEditor>());
        note.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        dialog.KeyTextInput("Пояснение");
        Dispatcher.UIThread.RunJobs();
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Вставить")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(20);
        Dispatcher.UIThread.RunJobs();

        Assert.False(running.IsCompleted);
        Assert.Same(dialog, Assert.Single(window.OwnedWindows));
        Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
            t => t.IsVisible && (t.Text ?? string.Empty).Contains("контент-модель"));
        Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(pane.Document.Root));
        Assert.Equal(undoBefore, pane.Undo.NextUndoDescription);

        dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Отмена")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(await running);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows);
    }
    finally
    {
        DitaCatalog.Activate(null);
    }

    window.Close();
}
```

- [ ] **Step 2: Убедиться, что новые тесты падают**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FootnoteCommand_SelectedTextAndTwoXrefs|FullyQualifiedName~FootnoteChipClick_CancelKeepsModel|FullyQualifiedName~FootnoteDialog_ContentModelError"`
Expected: FAIL: `InsertFootnoteCommand` пока синхронно создаёт `<fn>Текст сноски</fn>` (Headless падает на ожидании окна), а у `AuthorView` ещё нет `FootnoteEditRequested`.

- [ ] **Step 3: Добавить асинхронный сценарий в ViewModel**

Создайте `src\DitaStudio.Presentation\ViewModels\InsertViewModel.Footnotes.cs`:

```csharp
using CommunityToolkit.Mvvm.Input;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Presentation.ViewModels;

public partial class InsertViewModel
{
    /// <summary>«Сноска»: черновик в памяти → окно → один Commit только по «Вставить».</summary>
    [RelayCommand]
    private async Task InsertFootnote()
    {
        var pane = _docs.Current;
        if (pane is null)
        {
            return;
        }

        pane.Mode = EditorMode.Author;
        var session = pane.Author.PrepareFootnote();
        if (session is null)
        {
            _shell.StatusText = Loc.T("Msg_PutCursorForFootnote");
            return;
        }

        await RunFootnoteAsync(pane, session);
    }

    /// <summary>Щелчок по существующей плашке fn открывает то же окно копией детей.</summary>
    public async Task EditFootnoteAsync(DitaNode fn)
    {
        var pane = _docs.Current;
        if (pane is null)
        {
            return;
        }

        var session = pane.Author.PrepareFootnoteEdit(fn);
        if (session is not null)
        {
            await RunFootnoteAsync(pane, session);
        }
    }

    private async Task RunFootnoteAsync(IDocumentView pane, FootnoteEditSession session)
    {
        var project = _workspace.Project;
        var file = pane.FilePath;
        CrossReferenceTransaction? xrefs = project is not null && file is not null
            ? new CrossReferenceService(project, _docs, text => _shell.StatusText = text).BeginTransaction()
            : null;
        var request = new FootnoteDialogRequest(session, project, file, xrefs);
        if (!await _ui.Dialogs.EditFootnoteAsync(request))
        {
            return;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshOutline?.Invoke();
        _shell.StatusText = Loc.T("Msg_Inserted0", "fn");
    }
}
```

В `InsertViewModel.cs` удалите старую строку `private void InsertFootnote() => InsertElement("fn");`. В начало `InsertElement(string name)`, до `var pane = _docs.Current`, добавьте:

```csharp
if (name == "fn")
{
    InsertFootnoteCommand.Execute(null);
    return;
}
```

Так палитра (`SidePanelsViewModel` → `InsertElementCommand.Execute("fn")`) тоже попадает в асинхронный сценарий; остальные имена идут прежним путём.

- [ ] **Step 4: Подключить щелчок по плашке в главном окне**

В `MainWindow.AuthorMenu.cs` в `CreateDocumentView`, сразу после `var view = new DocumentView(project, document, pdfPrinter);`, добавьте:

```csharp
view.AuthorEditor.FootnoteEditRequested += (_, fn) => _ = ViewModel.Insert.EditFootnoteAsync(fn);
```

- [ ] **Step 5: Убрать синхронную вставку и литерал «Текст сноски»**

В `AuthorSurfaceBase.cs` в начале `InsertElement`:

```csharp
if (name == "fn")
{
    return false; // новая сноска — только через модальное окно; старый синхронный путь удалён
}
```

В `PlaceholderFor` удалите строку `"fn" => Loc.T("Msg_FootnoteText"),`. В `TryInsertInline` дополнительно оставьте охрану `if (name == "fn") return false;`, чтобы `fn` не мог обойти окно через другой вызов.

В `AuthorView.cs` в `AuthorViewSurface.InsertInlineElement` замените начало на:

```csharp
if (element.Name == "fn" || CurrentNode is null || _view.ActiveEditorFor(CurrentNode) is not { } editor)
{
    return false;
}

_view.BeforeStructuralEdit?.Invoke(_view, Loc.T("Author_Insert0", element.Name));
editor.InsertInlineElement(element, placeholder);
editor.TextArea.Focus();
return true;
```

Вся ветка, которая раньше брала `selected`/`placeholder`, добавляла текст в `element` и звала `_view.FocusFootnote`, удаляется. `FocusFootnote` можно оставить как публичный помощник нижней области, но из вставки он больше не вызывается. Комментарий у `_footnotes` в начале `AuthorView.cs` замените на: «Область „Сноски“ внизу топика — быстрое редактирование; то же окно открывается по щелчку плашки и командой. Текст правится здесь, а не литералом-заглушкой». Аналогичный комментарий у `InlineContent` про «fn всегда плашка, текст в области» дополните словами «или в модальном окне».

В `AuthorViewTests.cs` полностью замените старый тест `InsertElement_InlineGoesToCaret_BlockGoesAfter` на этот (старый путь `fn` отключён, прежние проверки `term`/`image`/`note` сохранены):

```csharp
[AvaloniaFact]
public void InsertElement_InlineGoesToCaret_BlockGoesAfter()
{
    // Старый синхронный InsertElement("fn") больше не пишет литерал: сноска идёт через окно.
    var (window, author, document, undo) = Show();
    var second = Paragraphs(document)[1];
    var editor = Focus(window, author, second, "Второй".Length);
    var before = DitaStudio.Core.Model.XmlSerializer.ToXml(second);
    Assert.False(author.Surface.InsertElement("fn"));
    Assert.Equal(before, DitaStudio.Core.Model.XmlSerializer.ToXml(second));
    Assert.Empty(undo);

    // Выделенный текст оборачивается целиком.
    var first = Paragraphs(document)[0];
    editor = Focus(window, author, first, 0);
    editor.Select(0, "Первый".Length);
    Assert.True(author.Surface.InsertElement("term"));
    Assert.Equal("<p><term>Первый</term> <b>жирный</b> абзац.</p>",
        DitaStudio.Core.Model.XmlSerializer.ToXml(first));

    // Картинка из палитры — плашкой у курсора, у конца полужирного — рядом с ним.
    Focus(window, author, first, "Первый жирный".Length);
    Assert.True(author.Surface.InsertElement("image"));
    Assert.Equal("<p><term>Первый</term> <b>жирный</b><image/> абзац.</p>",
        DitaStudio.Core.Model.XmlSerializer.ToXml(first));

    // Блочный элемент — по-прежнему после текущего абзаца.
    Focus(window, author, first, 2);
    Assert.True(author.Surface.InsertElement("note"));
    Assert.Equal("note", EditCommands.NextElement(first)!.Name);
    window.Close();
}
```

Остальные тесты с уже готовыми непустыми `fn` (`Footnotes_AreChipsInText_EditedInFootnotesArea`) не переписывайте: они должны пройти с новым placeholder — при непустом `fn` его `IsPlaceholderVisible == false`.

- [ ] **Step 6: Прогнать интеграционные сценарии и полный Desktop-проект**

Run: `dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~FootnoteCommand_SelectedTextAndTwoXrefs|FullyQualifiedName~FootnoteChipClick_CancelKeepsModel|FullyQualifiedName~FootnoteDialog_ContentModelError|FullyQualifiedName~InsertElement_InlineGoesToCaret_BlockGoesAfter|FullyQualifiedName~Footnotes_AreChipsInText_EditedInFootnotesArea"`
Expected: PASS. В частности, после «Отмена» XML и `NextUndoDescription` те же; после «Вставить» нижний редактор показывает новый текст; один `PerformUndo()` убирает и `fn`, и назначенные цели `fig_1/fig_2`; ошибка модели оставляет окно открытым.

Run: `dotnet test tests\DitaStudio.Desktop.Tests`
Expected: PASS полностью. Затем `dotnet test tests\DitaStudio.Tests` — PASS (соседние экспортные и sample-тесты не затронуты).

- [ ] **Step 7: Закоммитить**

```pwsh
git add src/DitaStudio.Presentation/ViewModels/InsertViewModel.Footnotes.cs src/DitaStudio.Presentation/ViewModels/InsertViewModel.cs src/DitaStudio.Desktop/MainWindow.AuthorMenu.cs src/DitaStudio.Desktop/Authoring/AuthorView.cs src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Presentation/Authoring/InlineContent.cs tests/DitaStudio.Desktop.Tests/AuthorViewTests.cs tests/DitaStudio.Desktop.Tests/MainWindowTests.cs
git commit -m "feat: open modal footnote editor from command and chip"
```

---

### Task 7: Документация, руководства и общие ворота

**Files:**
- Modify: `README.md`
- Modify: `USAGE.md`
- Modify: `CLAUDE.md`
- Modify: `samples/DitaStudioGuide/concepts/author-mode.dita`
- Modify: `samples/DitaStudioGuide/reference/author-mode-limits.dita`
- Modify: `samples/DitaStudioGuide/tasks/insert-elements.dita`
- Modify: `samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita`
- Regenerate: `images/screens/*.png`, `docs/guides/*` (существующими тестовыми флагами)

**Interfaces:**
- Consumes: итоговый UX из задач 1–6 и существующие `GuideScreenshots`/`GuideBuild` (`DITASTUDIO_GUIDE_SHOTS=1`, `DITASTUDIO_GUIDE_BUILD=1`).
- Produces: пользовательское описание нового окна и отсутствие устаревшего обещания «Текст сноски» в документе; ни одного нового публичного API этот шаг не добавляет.

- [ ] **Step 1: Обновить два абзаца в `USAGE.md`**

Вместо текста у строк 260–264 про «сам текст каждой сноски правится в области» оставьте:

```markdown
  с подписью — именем элемента и классом `outputclass`, если он задан. Сноски (`fn`) не
  разрывают текст: в строке на их месте плашка «сноска 1», «сноска 2»… Текст каждой сноски
  правится в области **Сноски** внизу топика или в модальном окне: команда «Вставка → Сноска»
  и щелчок по плашке открывают одно и то же окно «Сноска» с редактором и кнопками
  «Вставить перекрёстную ссылку…», «Вставить», «Отмена». Пока окно открыто, документ и
  история отмены не меняются; `Enter` в нижнем редакторе ничего не делает: сноска — один абзац.
  Удалите плашку из текста — сноска уйдёт и из области. Подписи отдельных строк (`p`, `li`, `title`…)
  слева включаются и выключаются…
```

Вместо старого пункта «Сноска» у строк 946–951 вставьте:

```markdown
- **Сноска** («Вставка → Сноска») — открывает модальное окно «Сноска» с редактором текста
  сноски. Если перед командой был выделен текст, он уже находится в редакторе; сам документ
  до нажатия «Вставить» не меняется, «Отмена» не оставляет сноски и не создаёт шага отмены.
  Кнопка «Вставить перекрёстную ссылку…» открывает поверх окна обычный выбор перекрёстной
  ссылки; выбранная ссылка встаёт в черновик на место курсора или выделения, можно вставить
  несколько ссылок и набрать текст вокруг них. «Вставить» создаёт или обновляет `fn` одной
  операцией отмены и закрывает окно; если контент-модель не принимает `fn` в этом месте,
  окно показывает ошибку и остаётся открытым. Пустой редактор показывает серую фоновую
  подсказку «Текст сноски»: это не текст документа, она исчезает при первом вводе и
  возвращается после полной очистки. После подтверждения текст доступен и в области
  «Сноски» внизу топика — она перечитывает изменённый узел. Щелчок по готовой плашке
  открывает то же окно с копией текста сноски; атрибуты `fn` сохраняются. Сноска печатается
  на той же странице сайта, где стоит ссылка на неё, а в DOCX становится настоящей сноской Word
  на своей физической странице; в предпросмотре «Страницы (живой)» — внизу того листа, где на неё ссылаются.
```

- [ ] **Step 2: Обновить `README.md` и `CLAUDE.md`**

В `README.md` замените абзац о сносках в списке возможностей «Автора» на:

```markdown
  сноска (`fn`) вставляется через «Вставка → Сноска» на месте курсора (выделенный текст
  становится начальным содержимым): команда открывает модальное окно «Сноска» с редактором,
  кнопками «Вставить перекрёстную ссылку…», «Вставить», «Отмена»; в тексте — плашка
  «сноска N», а тот же текст можно быстро править в области «Сноски» внизу топика. Щелчок
  по готовой плашке открывает то же окно. Пустой редактор показывает только серую фоновую
  подсказку «Текст сноски» — её нет в XML, она не выделяется и не копируется;
  печатается сноска на той же странице сайта, где стоит ссылка на неё, а в DOCX — как
  настоящая сноска Word;
```

В разделе «Ограничения текущей версии» удалите `сноска` из перечня нередактируемых щелчком плашек (`conref`, комментарии, термин указателя остаются), а в `CLAUDE.md` в разделе «Что осталось незакрытым» замените начало пункта про `ChipEdit` на: «Правка плашек „Автора“ щелчком (`ChipEdit`, `ChipEditPopup`) — только изображение и пустая ссылка; сноска открывает отдельное модальное окно, а `conref`, комментарии и термины указателя по-прежнему правятся в исходном коде.»

- [ ] **Step 3: Обновить четыре топика руководств**

В `samples\DitaStudioGuide\concepts\author-mode.dita` замените фразу про нижнюю область на:

```xml
      показываются как оформленный текст прямо внутри абзаца. Сноски (<codeph>fn</codeph>) не
      разрывают текст: в строке — плашка «сноска 1», а текст сноски правится в окне
      <uicontrol>Сноска</uicontrol> по команде или щелчку по плашке; нижняя область
      <uicontrol>Сноски</uicontrol> остаётся для быстрой правки. Блоки-обёртки — <codeph>div</codeph>,
```

В `samples\DitaStudioGuide\reference\author-mode-limits.dita` замените текст третьей колонки строки 60–61 на:

```xml
              «Сноска N»; текст правится в области «Сноски» внизу топика или в модальном окне,
              которое открывают команда и щелчок по плашке.</entry>
```

В `samples\DitaStudioGuide\tasks\insert-elements.dita` замените шаг 121–129 (команду и пояснение) на:

```xml
      <step>
        <cmd>Сноска (<codeph>fn</codeph>): выберите <menucascade><uicontrol>Вставка</uicontrol>
          <uicontrol>Сноска</uicontrol></menucascade> — откроется модальное окно
          <uicontrol>Сноска</uicontrol>. Выделенный перед командой текст уже находится в
          редакторе; наберите дополнение и нажмите <uicontrol>Вставить</uicontrol>.
          <uicontrol>Вставить перекрёстную ссылку…</uicontrol> открывает выбор ссылки поверх
          окна и вставляет её в черновик; <uicontrol>Отмена</uicontrol> ничего не меняет.
          После подтверждения у курсора появится плашка сноски, а её текст и атрибуты
          сохранятся; ту же операцию можно повторить щелчком по плашке.</cmd>
        <info><p>Пустой редактор показывает серую подсказку «Текст сноски» только как фон, а не
          как текст документа. На сайте сноски печатаются в конце того топика, где они
          поставлены; в DOCX это настоящие сноски Word на своей странице, в предпросмотре
          «Страницы (живой)» — внизу того листа, где на них ссылаются.</p></info>
      </step>
```

В `samples\DitaStudioBeginnerGuide\tasks\lesson-formatting.dita` замените `<info>` шага 62–64 на:

```xml
        <info><p>Откроется окно «Сноска» с редактором; если выделить текст заранее, он окажется
          там сразу. Наберите текст и нажмите «Вставить» — на месте курсора появится плашка
          «сноска 1». Кнопка «Вставить перекрёстную ссылку…» добавляет ссылку прямо в текст
          сноски. В поле без текста видна только серая подсказка «Текст сноски». Та же сноска
          доступна для быстрой правки в области «Сноски» внизу топика. В Word сноска станет
          настоящей сноской внизу страницы.</p></info>
```

- [ ] **Step 4: Проверить DITA-руководства и пересобрать их артефакты**

Run: `dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.SampleProjectsTests"`
Expected: PASS: три учебных проекта без ошибок и предупреждений валидации; изменённые топики — валидные DITA.

Run:

```pwsh
$env:DITASTUDIO_GUIDE_SHOTS='1'
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~GuideScreenshots"
Remove-Item Env:DITASTUDIO_GUIDE_SHOTS
$env:DITASTUDIO_GUIDE_BUILD='1'
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~GuideBuild"
Remove-Item Env:DITASTUDIO_GUIDE_BUILD
```

Expected: PASS; обновлённые `images/screens/*.png` и `docs/guides/*.pdf/*.docx` не содержат старого текста о заготовке в XML. Если генератор не меняет файл (снимок окна без сносок не затронут), не подменяйте его вручную и не добавляйте пустой диф.

- [ ] **Step 5: Общие ворота**

```pwsh
dotnet build DitaStudio.sln -c Debug
dotnet test tests\DitaStudio.Tests
dotnet test tests\DitaStudio.Desktop.Tests
```

Expected: оба набора PASS. Дополнительно вручную на `samples\GuideSample`: открыть проект и топик, выделить фразу, выполнить «Вставка → Сноска», убедиться, что до подтверждения нет `fn` и шага отмены; вставить две перекрёстные ссылки и текст вокруг, нажать «Вставить», увидеть плашку и ту же сноску внизу, нажать «Отмена» в повторно открытом окне и убедиться, что ничего не изменилось; очистить текст сноски и увидеть возврат серой подсказки. CEF-флаги для этого плана не требуются: живые страницы не менялись.

- [ ] **Step 6: Закоммитить документацию и артефакты**

```pwsh
git add README.md USAGE.md CLAUDE.md samples/DitaStudioGuide/concepts/author-mode.dita samples/DitaStudioGuide/reference/author-mode-limits.dita samples/DitaStudioGuide/tasks/insert-elements.dita samples/DitaStudioBeginnerGuide/tasks/lesson-formatting.dita images/screens docs/guides
git commit -m "docs: describe the modal footnote editor"
```

---

## Проверка полноты перед сдачей плана

- Спецификация, раздел 5: новое модальное окно — Task 4/6; async-команда, выделение как начальный черновик — Task 5/6; отмена без следа и один шаг отмены — Task 5/6; ошибка модели без закрытия — Task 5/6; щелчок по плашке и обновление нижней области — Task 5/6; общий сервис xref и вложенный владелец — Task 2/4/6; несколько xref и текст вокруг — Task 4/6; отсутствие DOM-заглушки, фон, ввод/очистка, `PlaceholderFor` — Task 3/5/6; документация — Task 7.
- Точные имена, используемые между задачами: `InlineContent.CopyNodes(int start, int end)`; `FootnoteEditSession(DitaNode draft, Func<string?> commit)`; `CrossReferenceService.BeginTransaction()`; `CrossReferenceTransaction.DocumentFor/Create/ApplyPending`; `FootnoteDialogRequest(FootnoteEditSession Session, DitaProject? Project, string? SourceFile, CrossReferenceTransaction? CrossReferences)`; `IDialogService.EditFootnoteAsync(FootnoteDialogRequest)`; `IAuthorSurface.PrepareFootnote()`/`PrepareFootnoteEdit(DitaNode fn)`; `AuthorView.FootnoteEditRequested` и `ReloadFootnote(DitaNode fn)`.
- `ApplyPending` вызывается только после успешного `Session.Commit`; до этого транзакция лишь резервирует `id` и не трогает узел/файл. Для основного xref `ApplyPending` вызывается до вставки, как прежний `EnsureId`.
- Каждый шаг содержит конкретное действие, код или команду; отсылок «сделать аналогично» и незаполненных мест нет. Слова `Placeholder`, `PlaceholderFor`, `PlaceholderText` — имена реального API и элемент требований, а не заглушки плана.
