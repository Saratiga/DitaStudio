# Переназначение выделенных блоков в «Авторе» — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** В «Авторе» выделенные соседние блоки можно переназначить в допустимый блочный тип, а несколько абзацев — в один маркированный или нумерованный список, без невалидного DITA, потери содержимого и без лишнего шага отмены.

**Architecture:** Новое чистое правило `BlockRetag` в Core по активному `DitaCatalog.Default` проверяет не отдельный элемент, а весь результат: последовательность имён у родителя, модель содержимого каждого нового элемента, обязательные атрибуты и допустимость типа. `Prepare` выполняет все проверки без изменения модели и возвращает план; `Apply` только исполняет уже проверенный план. `AuthorSurfaceBase.RetagBlocks` снимает снимок отмены после успешного `Prepare`, а Avalonia показывает найденные цели в существующем `ElementSuggestions` и восстанавливает выделение по возвращённым узлам.

**Tech Stack:** .NET 8, C#, Avalonia 11.3 / AvaloniaEdit, xUnit, Avalonia.Headless.XUnit.

**Spec:** `docs/superpowers/specs/2026-12-23-author-header-indent-paste-retag-design.md`, раздел 4 «Переназначение выделенных блоков».

## Global Constraints

- Работает только непрерывный диапазон элементов одного родителя (`BlockSpan`); пробельные текстовые узлы внутри диапазона допустимы, комментарии и значимый текст делают диапазон непригодным.
- Обычное переназначение — N → N: в позиции диапазона должна быть допустима вся последовательность из N целевых имён, а не только одно имя. Кратность 1 у родителя проверяется по итогу для всех выделенных блоков.
- Цель обычного переназначения — только `DisplayKind.Block` или `DisplayKind.Container`: не фраза, не таблица, не `Preformatted`, не `Empty`, не `Meta`, не корень карты/топика. Специализации из `DitaCatalog.Default` проверяются тем же кодом.
- Источник обычного переназначения — тоже только `DisplayKind.Block` или `DisplayKind.Container` по активному каталогу. Фразовые (`b`, `ph`), табличные (`table`, `simpletable`), `Preformatted` (`pre`), `Empty` (`image`), `Meta` (`prolog`) и корни карты/топика не меняют тип, даже если содержимое случайно подошло бы цели.
- `p → ul` и `p → ol` — особая операция: только когда все выделенные блоки — ровно `p`; получается один новый `ul`/`ol`, каждый `p` становится отдельным `li` с прежними детьми. Родитель должен принять один список вместо диапазона, модель `li` — содержимое каждого абзаца.
- Элементы с `conref` или `conkeyref` не переназначаются; если такой элемент есть в диапазоне, целевых типов для всего диапазона нет.
- При смене имени сохраняются только атрибуты нового типа, дети и их порядок, `id`. Явный `@class` заменяется на `ClassAttr` новой цели; отсутствовавший `@class` не добавляется. Новые `id` не генерируются.
- При переходе `p`/`title` в тип, не являющийся `p`/`title`, все токены `first-line-*` снимаются; прочие токены `@outputclass` сохраняются. При переназначении в `p`/`title` вызывается `ParagraphFormatting.ApplyDocumentDefaultToRetagged` из потока 2.
- `Prepare` не меняет XML, `IsDirty` и историю отмены. `BeforeStructuralEdit` вызывается только после успешного `Prepare`; успешная операция — ровно один шаг Undo с описанием «Переназначить в <{0}>».
- «Обернуть в…» и `Enter` у выделенных блоков не меняют поведение. Новый пункт контекстного меню — только «Переназначить в…»; при отсутствии целей он не добавляется.
- Новые пользовательские строки — и в `Strings.resx`, и в `Strings.ru.resx`. Тесты ядра — мягкие `Check(...)` в `CoreChecks`; UI-проверки — Avalonia headless.

---

### Task 1: Допустимые цели и план обычного переназначения

**Files:**
- Create: `src/DitaStudio.Core/Editing/BlockRetag.cs`
- Modify: `tests/DitaStudio.Tests/BlockRangeChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` (регистрация `[Fact]`)

**Interfaces:**
- Consumes: `BlockSpan.Parent/First/Last/Nodes/Blocks`, `DitaNode`, `NodeKind`, `DitaCatalog.Default`, `ElementDef`, `DisplayKind`, `ModelAutomaton.Validate/AllowsText`, `AttributeDef.Required`.
- Produces: `BlockRetag.Candidates(BlockSpan span) -> IReadOnlyList<ElementDef>`, `BlockRetag.Prepare(BlockSpan span, string targetName) -> BlockRetagPlan?`, `BlockRetagPlan.Span/Target/Blocks`, `BlockRetagPlan.Item` (internal), `BlockRetagPlan.IsGroupedList` (internal).

- [ ] **Step 1: Написать падающие проверки кандидатов.**

В `BlockRangeChecks.cs` добавить `using DitaStudio.Core.Schema;`, `using DitaStudio.Core.Validation;` и новый раздел в `CoreChecks`:

```csharp
internal static void BlockRetagTests()
{
    Section("Переназначение блоков: кандидаты и модель");

    var document = DitaDocument.Parse(
        "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p><p>Третий.</p>" +
        "<ul><li>Один</li><li>Два</li></ul></conbody></concept>");
    var body = document.Root.FirstElement("conbody")!;
    var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
    var one = RetagSpan(ps[1], ps[1]);

    var options = BlockRetag.Candidates(one).Select(d => d.Name).ToList();
    Check(options.Contains("note") && options.Contains("div") && options.Contains("section"),
        "обычный блочный тип с подходящей моделью предложен");
    Check(!options.Contains("p"), "цель, совпадающая с единственным исходным именем, ничего не изменила бы и не предложена");
    Check(!options.Contains("b") && !options.Contains("table") && !options.Contains("pre") &&
          !options.Contains("image") && !options.Contains("ph"),
        "фразовые, табличные, preformatted, пустые и мета-цели не предложены");
    Check(options.SequenceEqual(options.OrderBy(n => n, StringComparer.Ordinal)), "цели упорядочены по имени");
    var before = document.ToXmlString();
    Check(BlockRetag.Prepare(one, "b") is null && document.ToXmlString() == before,
        "недопустимая цель не меняет XML");

    var ul = body.FirstElement("ul")!;
    var listOptions = BlockRetag.Candidates(RetagSpan(ul, ul)).Select(d => d.Name).ToList();
    Check(listOptions.Contains("ol") && !listOptions.Contains("p"),
        "ul → ol допустим, а ul → p отклонён: li не входит в модель p");

    var figDocument = DitaDocument.Parse(
        "<concept id=\"f\"><title>Т</title><conbody><fig><p>Один.</p><p>Два.</p></fig></conbody></concept>");
    var fig = figDocument.Root.FirstElement("conbody")!.FirstElement("fig")!;
    var figPs = fig.ElementChildren().Where(n => n.Name == "p").ToList();
    Check(BlockRetag.Candidates(RetagSpan(figPs[0], figPs[0])).Any(d => d.Name == "title"),
        "один p в fig может стать единственным title");
    Check(BlockRetag.Candidates(RetagSpan(figPs[0], figPs[1])).All(d => d.Name != "title"),
        "два p в fig не могут стать двумя title: проверена итоговая последовательность у родителя");

    var reference = DitaDocument.Parse(
        "<concept id=\"r\"><title>Т</title><conbody><p conref=\"other.dita#t/p\">Текст.</p>" +
        "<p conkeyref=\"k\">Ещё.</p></conbody></concept>").Root.FirstElement("conbody")!;
    foreach (var block in reference.ElementChildren().Where(n => n.Name == "p"))
    {
        Check(BlockRetag.Candidates(RetagSpan(block, block)).Count == 0,
            "элемент с conref/conkeyref не переназначается");
    }

    // Исходник тоже обязан быть Block/Container: фразы, таблицы, pre, пустые и мета-элементы не меняют тип.
    var wrongKindDocument = DitaDocument.Parse(
        "<concept id=\"k\"><title>Т</title><prolog><author>Иван</author></prolog><conbody>" +
        "<p>Текст <b>жирный</b> и <ph>фраза</ph>.</p>" +
        "<table><tgroup cols=\"1\"><tbody><row><entry>Ячейка</entry></row></tbody></tgroup></table>" +
        "<pre>Код</pre><image href=\"a.png\"/></conbody></concept>");
    var wrongKindRoot = wrongKindDocument.Root;
    foreach (var forbiddenName in new[] { "b", "ph", "table", "pre", "image", "prolog" })
    {
        var forbiddenSource = wrongKindRoot.DescendantsAndSelf().First(n => n.Name == forbiddenName);
        var forbiddenSpan = RetagSpan(forbiddenSource, forbiddenSource);
        var beforeForbidden = wrongKindDocument.ToXmlString();
        Check(BlockRetag.Candidates(forbiddenSpan).Count == 0 &&
              BlockRetag.Prepare(forbiddenSpan, "note") is null &&
              wrongKindDocument.ToXmlString() == beforeForbidden,
            $"источник <{forbiddenName}> запрещённого вида не предлагает целей и не меняет XML");
    }

    Check(BlockRetag.Prepare(RetagSpan(ps[1], ps[1]), "note") is not null,
        "Block-источник p по-прежнему разрешён");
    Check(BlockRetag.Prepare(RetagSpan(ul, ul), "ol") is not null,
        "Container-источник ul по-прежнему разрешён");

    // Активный каталог и обязательный атрибут специализации.
    var pDef = DitaCatalog.Builtin.Get("p")!;
    var attributes = new Dictionary<string, AttributeDef>(pDef.Attributes)
    {
        ["label"] = new AttributeDef("label", AttrType.CData, Array.Empty<string>(), true, null, "Метка")
    };
    var callout = new ElementDef("callout", "- topic/p ", DisplayKind.Block, pDef.ModelText, attributes, "Выноска");
    var manual = new ElementDef("manual", "- topic/topic ", DisplayKind.Topic, "(p | callout)+",
        new Dictionary<string, AttributeDef>(), "Тестовая оболочка");
    DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { manual, callout }));
    try
    {
        var withLabel = DitaDocument.Parse("<manual><p label=\"ok\">Текст.</p></manual>");
        var labelledP = withLabel.Root.FirstElement("p")!;
        Check(BlockRetag.Candidates(RetagSpan(labelledP, labelledP)).Any(d => d.Name == "callout"),
            "цель из активного DTD участвует в выборе");
        Check(BlockRetag.Prepare(RetagSpan(labelledP, labelledP), "callout") is not null,
            "обязательный атрибут цели уже есть — переназначение допустимо");

        var noLabel = DitaDocument.Parse("<manual><p>Текст.</p></manual>");
        var bareP = noLabel.Root.FirstElement("p")!;
        Check(BlockRetag.Candidates(RetagSpan(bareP, bareP)).All(d => d.Name != "callout"),
            "без обязательного атрибута цели специализация не предложена");
    }
    finally
    {
        DitaCatalog.Activate(null);
    }
}

private static BlockSpan RetagSpan(DitaNode first, DitaNode last)
{
    var parent = first.Parent!;
    return ReferenceEquals(first, last)
        ? new BlockSpan(parent, first.IndexInParent, first.IndexInParent)
        : BlockRanges.Between(first, last)!;
}
```

В `CoreTests.cs` рядом с `BlockRangeTests` добавить:

```csharp
[Fact] public void BlockRetagTests() => Run(CoreChecks.BlockRetagTests);
```

- [ ] **Step 2: Убедиться, что проверки не компилируются.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.BlockRetagTests`

Expected: FAIL компиляции — тип `BlockRetag` и `BlockRetagPlan` отсутствуют.

- [ ] **Step 3: Реализовать чистую проверку кандидатов.**

Создать `BlockRetag.cs`. В этом шаге публичный `Apply` ещё не нужен; `Prepare` возвращает план только для обычного N → N.

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Editing;

public sealed class BlockRetagPlan
{
    internal BlockRetagPlan(BlockSpan span, ElementDef target, ElementDef? item, IReadOnlyList<DitaNode> blocks)
    {
        Span = span;
        Target = target;
        Item = item;
        Blocks = blocks;
    }

    public BlockSpan Span { get; }
    public ElementDef Target { get; }
    public IReadOnlyList<DitaNode> Blocks { get; }
    internal ElementDef? Item { get; }
    internal bool IsGroupedList => Item is not null;
}

public static class BlockRetag
{
    public static IReadOnlyList<ElementDef> Candidates(BlockSpan span)
    {
        var result = new List<ElementDef>();
        foreach (var def in DitaCatalog.Default.Elements.Values)
        {
            if (IsBlock(def) && Prepare(span, def.Name) is not null)
            {
                result.Add(def);
            }
        }

        return result.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
    }

    public static BlockRetagPlan? Prepare(BlockSpan span, string targetName)
    {
        if (!TryElements(span, out var elements))
        {
            return null;
        }

        var catalog = DitaCatalog.Default;
        if (catalog.Get(targetName) is not { } target || !IsBlock(target))
        {
            return null;
        }

        if (elements.All(n => n.Name == targetName) || HasReference(elements))
        {
            return null;
        }

        if (!ParentAccepts(span, elements, target, grouped: false) ||
            elements.Any(n => !AcceptsContent(n, target) ||
                              !HasRequiredAttributes(n, target) ||
                              !AttributesValid(n, target)))
        {
            return null;
        }

        return new BlockRetagPlan(span, target, null, elements);
    }

    internal static bool IsBlock(ElementDef def) =>
        def.Display is DisplayKind.Block or DisplayKind.Container;

    private static bool TryElements(BlockSpan span, out List<DitaNode> elements)
    {
        elements = new List<DitaNode>();
        var parent = span.Parent;
        if (span.First < 0 || span.Last >= parent.Children.Count || span.First > span.Last)
        {
            return false;
        }

        foreach (var child in span.Nodes)
        {
            if (child.Kind == NodeKind.Element)
            {
                if (DitaCatalog.Default.Get(child.Name) is not { } sourceDef || !IsBlock(sourceDef))
                {
                    return false; // менять тип можно только у исходников Block/Container
                }

                elements.Add(child);
            }
            else if (child.Kind != NodeKind.Text || !string.IsNullOrWhiteSpace(child.Value))
            {
                return false; // комментарий, PI или значимый текст не переназначаются
            }
        }

        return elements.Count > 0;
    }

    private static bool HasReference(IEnumerable<DitaNode> nodes) =>
        nodes.Any(n => n.GetAttribute("conref") is not null || n.GetAttribute("conkeyref") is not null);

    private static bool AcceptsContent(DitaNode source, ElementDef target)
    {
        var children = source.ElementChildren().Select(n => n.Name).ToList();
        if (!target.Automaton.Validate(children, out _, out _))
        {
            return false;
        }

        var hasText = source.Children.Any(c => c.Kind == NodeKind.Text && !string.IsNullOrWhiteSpace(c.Value));
        return !hasText || target.Automaton.AllowsText;
    }

    private static bool HasRequiredAttributes(DitaNode source, ElementDef target)
    {
        foreach (var attr in target.Attributes.Values.Where(a => a.Required))
        {
            if (source.GetAttribute(attr.Name) is null)
            {
                return false; // class тоже должен быть явно в исходнике, если он required у цели
            }
        }

        return true;
    }

    private static bool AttributesValid(DitaNode source, ElementDef target)
    {
        foreach (var attr in source.Attributes)
        {
            if (attr.Name == "class" || !target.Attributes.TryGetValue(attr.Name, out var def) ||
                def.Type != AttrType.Enumeration || def.Values.Count == 0)
            {
                continue;
            }

            if (!def.Values.Contains(attr.Value, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ParentAccepts(BlockSpan span, IReadOnlyList<DitaNode> elements, ElementDef target, bool grouped)
    {
        if (DitaCatalog.Default.Get(span.Parent.Name) is not { } parentDef)
        {
            return false;
        }

        var names = DitaCatalog.ChildNames(span.Parent);
        var before = span.Parent.Children.Take(span.First).Count(n => n.Kind == NodeKind.Element);
        var replacement = grouped ? new[] { target.Name } : elements.Select(_ => target.Name);
        var result = names.Take(before).Concat(replacement).Concat(names.Skip(before + elements.Count)).ToList();
        return parentDef.Automaton.Validate(result, out _, out _);
    }
}
```

`ChangeElementName` здесь намеренно не используется как проверка: он смотрит только один узел и не проверяет модель содержимого или кратность у родителя. `DitaCatalog.ReplacementsFor` тоже не является разрешением: он не проверяет содержимое выбранного узла.

- [ ] **Step 4: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.BlockRetagTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/BlockRetag.cs tests/DitaStudio.Tests/BlockRangeChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat: compute valid targets for block retagging"
```

---

### Task 2: Преобразование обычных блоков и абзацев в один список

**Files:**
- Modify: `src/DitaStudio.Core/Editing/BlockRetag.cs` (`Prepare`, `Apply`, `ApplyList`, `PrepareList`)
- Modify: `tests/DitaStudio.Tests/BlockRangeChecks.cs` (`BlockRetagTests`)
- No dependency on the first-line-indent task in this task except the existing `ParagraphFormatting.FirstLinePrefix` constant.

**Interfaces:**
- Consumes: `EditCommands.ChangeElementName(DitaNode,string) -> bool`, `TextFormatting.SetToken(DitaNode,string,string?) -> bool`, `ParagraphFormatting.FirstLinePrefix`, `DitaCatalog.Default.Get("li")`.
- Produces: `BlockRetag.Apply(DitaDocument document, BlockRetagPlan plan) -> IReadOnlyList<DitaNode>`; возвращает исходные узлы после смены имени либо единственный новый список для `p → ul/ol`.

- [ ] **Step 1: Добавить падающие проверки преобразования и списка.**

В `BlockRangeChecks.cs` добавить `using DitaStudio.Core.Publishing;`: тесты используют `TextFormatting` и `ParagraphFormatting`.

В конец `BlockRetagTests` после проверок Task 1 добавить разделы:

```csharp
Section("Переназначение блоков: атрибуты, дети и список");

var renameDocument = DitaDocument.Parse(
    "<concept id=\"c\"><title>Т</title><conbody>" +
    "<p id=\"p1\" class=\"- topic/p \" product=\"A\" audience=\"b\" bogus=\"x\" " +
    "outputclass=\"first-line-1_5 align-center keep\"><b>Жирный</b> и <ph>текст</ph></p>" +
    "</conbody></concept>");
var renameBody = renameDocument.Root.FirstElement("conbody")!;
var renameP = renameBody.FirstElement("p")!;
var oldChildren = renameP.Children.ToList();
var renamePlan = BlockRetag.Prepare(RetagSpan(renameP, renameP), "note");
Check(renamePlan is not null, "p с текстом и фразовым содержимым можно сделать note");
var renamed = BlockRetag.Apply(renameDocument, renamePlan!);
Check(renamed.Count == 1 && ReferenceEquals(renamed[0], renameP) && renameP.Name == "note",
    "обычное переназначение меняет имя на месте");
Check(renameP.Children.SequenceEqual(oldChildren), "дети и их порядок сохранены");
Check(renameP.GetAttribute("id") == "p1" && renameP.GetAttribute("product") == "A" &&
      renameP.GetAttribute("audience") == "b", "разрешённые атрибуты и id сохранены");
Check(renameP.GetAttribute("bogus") is null, "атрибут, недопустимый новым типом, снят");
Check(renameP.GetAttribute("class") == DitaCatalog.Default.Get("note")!.ClassAttr,
    "явный @class заменён классом нового типа");
Check(renameP.GetAttribute("outputclass") == "align-center keep",
    "first-line снят при p → note, остальные токены сохранены");
Check(!new DitaValidator { CheckStyleRules = false }.Validate(renameDocument)
    .Any(i => i.Severity == IssueSeverity.Error), "результат валиден по контейнерам DITA");

var titleDocument = DitaDocument.Parse(
    "<concept id=\"t\"><title>Т</title><conbody><section>" +
    "<title outputclass=\"first-line-3_0 keep\">Старый заголовок</title><p>Текст.</p>" +
    "</section></conbody></concept>");
var oldTitle = titleDocument.Root.FirstElement("conbody")!.FirstElement("section")!.FirstElement("title")!;
var titlePlan = BlockRetag.Prepare(RetagSpan(oldTitle, oldTitle), "note");
Check(titlePlan is not null, "title → note допустим в section");
BlockRetag.Apply(titleDocument, titlePlan!);
Check(oldTitle.Name == "note" && oldTitle.GetAttribute("outputclass") == "keep",
    "у title → note first-line тоже снимается");

var listDocument = DitaDocument.Parse("""
    <concept id="l"><title>Т</title><conbody>
    <p id="p1" class="- topic/p " product="A" rev="r1" bogus="x" outputclass="first-line-1_5 align-center keep"><b>Жирный</b> и <ph>текст</ph></p>
    <p id="p2" product="B" outputclass="first-line-3_0"><i>Курсив</i></p>
    </conbody></concept>
    """);
var listBody = listDocument.Root.FirstElement("conbody")!;
var listPs = listBody.ElementChildren().Where(n => n.Name == "p").ToList();
var listSpan = RetagSpan(listPs[0], listPs[1]);
var listCandidates = BlockRetag.Candidates(listSpan).Select(d => d.Name).ToList();
Check(listCandidates.Contains("ul") && listCandidates.Contains("ol"),
    "несколько p предлагают один ul и один ol");
var p1Children = listPs[0].Children.ToList();
var p2Children = listPs[1].Children.ToList();
var listPlan = BlockRetag.Prepare(listSpan, "ul");
Check(listPlan is not null, "два p можно превратить в один ul");
var converted = BlockRetag.Apply(listDocument, listPlan!);
Check(converted.Count == 1 && converted[0].Name == "ul" &&
      ReferenceEquals(converted[0].Parent, listBody), "на месте диапазона один новый список");
Check(listBody.ElementChildren().Select(n => n.Name).SequenceEqual(new[] { "ul" }),
    "прежние p заменены одним ul");
var list = converted[0];
var items = list.ElementChildren().ToList();
Check(items.Count == 2 && items.All(n => n.Name == "li"), "каждый p стал отдельным li");
Check(ReferenceEquals(items[0], listPs[0]) && ReferenceEquals(items[1], listPs[1]),
    "пункты используют узлы абзацев, а не создают новые id");
Check(items[0].Children.SequenceEqual(p1Children) && items[1].Children.SequenceEqual(p2Children),
    "текст, фразы и вложенные дети перенесены в том же порядке");
Check(items[0].GetAttribute("id") == "p1" && items[0].GetAttribute("product") == "A" &&
      items[0].GetAttribute("rev") == "r1" && items[1].GetAttribute("id") == "p2", "id и разрешённые атрибуты li сохранены");
Check(items[0].GetAttribute("outputclass") == "align-center keep" &&
      items[1].GetAttribute("outputclass") is null, "из outputclass li удалены только first-line-токены");
Check(items[0].GetAttribute("class") == DitaCatalog.Default.Get("li")!.ClassAttr &&
      !items[1].HasAttribute("class"), "явный class заменён, отсутствовавший не добавлен");
Check(items[0].GetAttribute("bogus") is null && !list.HasAttribute("id") && !list.HasAttribute("class"),
    "недопустимые атрибуты сняты, новый список не получил лишних id/class");
Check(listDocument.Root.DescendantsAndSelf().Where(n => n.Kind == NodeKind.Element)
    .Select(n => n.GetAttribute("id")).Where(id => id is not null).Distinct().Count() ==
      listDocument.Root.DescendantsAndSelf().Where(n => n.Kind == NodeKind.Element)
          .Select(n => n.GetAttribute("id")).Count(id => id is not null), "дублирующихся id нет");
Check(!new DitaValidator { CheckStyleRules = false }.Validate(listDocument)
    .Any(i => i.Severity == IssueSeverity.Error), "список и его пункты валидны по DITA");

var mixedDocument = DitaDocument.Parse(
    "<concept id=\"m\"><title>Т</title><conbody><p>Абзац.</p><note><p>Заметка.</p></note></conbody></concept>");
var mixedBody = mixedDocument.Root.FirstElement("conbody")!;
var mixedSpan = RetagSpan(mixedBody.FirstElement("p")!, mixedBody.FirstElement("note")!);
var mixedNames = BlockRetag.Candidates(mixedSpan).Select(d => d.Name).ToList();
Check(!mixedNames.Contains("ul") && !mixedNames.Contains("ol") && BlockRetag.Prepare(mixedSpan, "ul") is null,
    "смешанное выделение не превращается в список");

var ordered = DitaDocument.Parse(
    "<concept id=\"o\"><title>Т</title><conbody><ul compact=\"yes\" class=\"- topic/ul \">" +
    "<li id=\"i1\">Один.</li><li id=\"i2\">Два.</li></ul></conbody></concept>");
var orderedBody = ordered.Root.FirstElement("conbody")!;
var ulNode = orderedBody.FirstElement("ul")!;
var orderedChildren = ulNode.ElementChildren().ToList();
var orderedPlan = BlockRetag.Prepare(RetagSpan(ulNode, ulNode), "ol")!;
BlockRetag.Apply(ordered, orderedPlan);
Check(ulNode.Name == "ol" && ulNode.GetAttribute("compact") == "yes" &&
      ulNode.GetAttribute("class") == DitaCatalog.Default.Get("ol")!.ClassAttr &&
      ulNode.ElementChildren().SequenceEqual(orderedChildren), "ul → ol сохраняет li и разрешённые атрибуты");
var backPlan = BlockRetag.Prepare(RetagSpan(ulNode, ulNode), "ul")!;
BlockRetag.Apply(ordered, backPlan);
Check(ulNode.Name == "ul" && ulNode.GetAttribute("class") == DitaCatalog.Default.Get("ul")!.ClassAttr &&
      ulNode.ElementChildren().SequenceEqual(orderedChildren), "ol → ul сохраняет li и разрешённые атрибуты");

// Родитель, принимающий только p, не даёт преобразовать диапазон p в ul/ol.
var onlyPManual = new ElementDef("manual", "- topic/topic ", DisplayKind.Topic, "(p+)",
    new Dictionary<string, AttributeDef>(), "Тестовая оболочка");
DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { onlyPManual }));
try
{
    var onlyP = DitaDocument.Parse("<manual><p>Один.</p><p>Два.</p></manual>");
    var onlyPs = onlyP.Root.ElementChildren().Where(n => n.Name == "p").ToList();
    var onlySpan = RetagSpan(onlyPs[0], onlyPs[1]);
    Check(!BlockRetag.Candidates(onlySpan).Any(d => d.Name is "ul" or "ol") &&
          BlockRetag.Prepare(onlySpan, "ul") is null, "родитель не принимает один список");
}
finally
{
    DitaCatalog.Activate(null);
}
```

- [ ] **Step 2: Убедиться, что новые проверки падают.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.BlockRetagTests`

Expected: FAIL компиляции на `BlockRetag.Apply`; после его появления без логики списков — FAIL на `listCandidates.Contains("ul")` и `listPlan`.

- [ ] **Step 3: Реализовать преобразование и список.**

В `BlockRetag.cs` добавить `using DitaStudio.Core.Publishing;`: нужны `TextFormatting.SetToken` и `ParagraphFormatting.FirstLinePrefix`.

Групповая ветка создаёт ровно литеральные `ul`/`ol` и `li`: специальные имена пунктов из внешнего DTD не угадываются. Специализированные блочные элементы при этом участвуют в обычном N → N по своим моделям.

В `BlockRetag.Prepare` перед обычной веткой добавить:

```csharp
if (target.Name is "ul" or "ol" && elements.All(n => n.Name == "p"))
{
    return PrepareList(span, elements, target);
}
```

Добавить методы и `Apply`:

```csharp
private static BlockRetagPlan? PrepareList(BlockSpan span, IReadOnlyList<DitaNode> paragraphs, ElementDef target)
{
    var catalog = DitaCatalog.Default;
    if (target.Attributes.Values.Any(a => a.Required) || catalog.Get("li") is not { } item || !IsBlock(item))
    {
        return null;
    }

    if (!ParentAccepts(span, paragraphs, target, grouped: true) ||
        !target.Automaton.Validate(Enumerable.Repeat(item.Name, paragraphs.Count).ToList(), out _, out _))
    {
        return null;
    }

    if (paragraphs.Any(p => !AcceptsContent(p, item) ||
                            !HasRequiredAttributes(p, item) ||
                            !AttributesValid(p, item)))
    {
        return null;
    }

    return new BlockRetagPlan(span, target, item, paragraphs);
}

public static IReadOnlyList<DitaNode> Apply(DitaDocument document, BlockRetagPlan plan)
{
    if (plan.Item is not null)
    {
        return ApplyList(plan);
    }

    foreach (var node in plan.Blocks)
    {
        var oldName = node.Name;
        if (node.GetAttribute("class") is not null)
        {
            node.SetAttribute("class", plan.Target.ClassAttr);
        }

        EditCommands.ChangeElementName(node, plan.Target.Name);

        if (IsParagraph(oldName) && !IsParagraph(plan.Target.Name))
        {
            TextFormatting.SetToken(node, ParagraphFormatting.FirstLinePrefix, null);
        }
    }

    return plan.Blocks;
}

private static IReadOnlyList<DitaNode> ApplyList(BlockRetagPlan plan)
{
    var parent = plan.Span.Parent;
    var itemDef = plan.Item!;
    var list = DitaNode.Element(plan.Target.Name);

    // ChangeElementName требует, чтобы у меняемого узла был родитель, поэтому имя меняем до переноса.
    foreach (var paragraph in plan.Blocks)
    {
        if (paragraph.GetAttribute("class") is not null)
        {
            paragraph.SetAttribute("class", itemDef.ClassAttr);
        }

        EditCommands.ChangeElementName(paragraph, itemDef.Name);
        TextFormatting.SetToken(paragraph, ParagraphFormatting.FirstLinePrefix, null);
    }

    var at = plan.Span.First;
    var children = plan.Span.Nodes.ToList(); // здесь уже li, но между ними могли быть пробельные текстовые узлы
    foreach (var child in children)
    {
        parent.Remove(child);
    }

    parent.Insert(at, list);
    foreach (var child in children)
    {
        list.Add(child);
    }

    return new[] { list };
}

private static bool IsParagraph(string name) => name is "p" or "title";
```

`Apply` не проверяет заново и не может «наполовину» отказаться: все условия уже проверены в `Prepare`; `Apply` исполняет именно этот план. `ChangeElementName` удаляет атрибуты, не объявленные новым типом; `@class` и `first-line-*` обрабатываются отдельно до/после него. При `p → ul/ol` исходные `p` переиспользуются как `li`, поэтому их `id` не дублируются; новый список не получает ни `id`, ни `class`, ни атрибуты абзацев.

- [ ] **Step 4: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.BlockRetagTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Core/Editing/BlockRetag.cs tests/DitaStudio.Tests/BlockRangeChecks.cs
git commit -m "feat: retag block ranges and convert paragraphs to one list"
```

---

### Task 3: Документный отступ при переназначении в p/title

**Files:**
- Modify: `src/DitaStudio.Core/Editing/BlockRetag.cs` (`Apply`)
- Modify: `tests/DitaStudio.Tests/BlockRangeChecks.cs` (`BlockRetagTests`)
- Внешняя зависимость: `ParagraphFormatting.ApplyDocumentDefaultToRetagged(DitaDocument document, DitaNode node)` из [плана first-line-indent](2026-12-23-first-line-indent.md) (поток 2 спецификации; появляется после слияния этого плана).

**Interfaces:**
- Consumes: `ParagraphFormatting.ApplyDocumentDefaultToRetagged(DitaDocument document, DitaNode node)` — согласованный helper из плана first-line-indent. Он рассматривает **остальные** `p`/`title` документа, не считая `node`; если у всех остальных есть одно и то же **непустое** значение `first-line-*`, helper ставит или заменяет это значение у `node`. Если других `p`/`title` нет, их значения отсутствуют или неоднородны, либо общее значение пустое, helper не трогает собственный `first-line` у `node` (в том числе отсутствие токена).
- Produces: при обычном переназначении в `p` или `title` у итогового узла обновляется `first-line-*` только по правилу `ApplyDocumentDefaultToRetagged`; собственный прежний токен или его отсутствие сохраняются в остальных случаях. Всё происходит в той же операции и том же шаге Undo.

- [ ] **Step 1: Добавить падающие проверки документного отступа.**

`Tests`-раздел после проверок Task 2:

```csharp
Section("Переназначение блоков: документный first-line");

var uniform = DitaDocument.Parse(
    "<concept id=\"u\"><title outputclass=\"first-line-1_5\">Т</title><conbody>" +
    "<p outputclass=\"first-line-1_5\">Существующий.</p>" +
    "<note id=\"n1\" outputclass=\"keep\"><p outputclass=\"first-line-1_5\">Внутри.</p></note>" +
    "</conbody></concept>");
var uniformBody = uniform.Root.FirstElement("conbody")!;
var uniformNote = uniformBody.FirstElement("note")!;
var uniformPlan = BlockRetag.Prepare(RetagSpan(uniformNote, uniformNote), "p");
Check(uniformPlan is not null, "note → p допустим");
var newParagraph = BlockRetag.Apply(uniform, uniformPlan!)[0];
Check(TextFormatting.Token(newParagraph, ParagraphFormatting.FirstLinePrefix) == "first-line-1_5" &&
      newParagraph.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
    "при едином значении документа новый p получает first-line-1_5, сохраняя прочий outputclass");
Check(!new DitaValidator { CheckStyleRules = false }.Validate(uniform)
    .Any(i => i.Severity == IssueSeverity.Error), "результат с унаследованным first-line валиден");

var uniformReplaces = DitaDocument.Parse(
    "<concept id=\"v\"><title outputclass=\"first-line-1_5\">Т</title><conbody>" +
    "<p outputclass=\"first-line-1_5\">Существующий.</p>" +
    "<note outputclass=\"first-line-3_0 keep\"><p outputclass=\"first-line-1_5\">Внутри.</p></note>" +
    "</conbody></concept>");
var uniformReplacesNote = uniformReplaces.Root.FirstElement("conbody")!.FirstElement("note")!;
var uniformReplacesPlan = BlockRetag.Prepare(RetagSpan(uniformReplacesNote, uniformReplacesNote), "p")!;
var replaced = BlockRetag.Apply(uniformReplaces, uniformReplacesPlan)[0];
Check(TextFormatting.Token(replaced, ParagraphFormatting.FirstLinePrefix) == "first-line-1_5" &&
      !(replaced.GetAttribute("outputclass") ?? string.Empty).Contains("first-line-3_0", StringComparison.Ordinal),
    "uniform 1_5 у остальных p/title заменяет собственный 3_0 у переназначенного узла");

var mixedKeeps = DitaDocument.Parse(
    "<concept id=\"x\"><title>Т</title><conbody>" +
    "<p outputclass=\"first-line-1_5\">Первый.</p><p>Второй.</p>" +
    "<note outputclass=\"first-line-3_0 keep\"><p>Внутри.</p></note>" +
    "</conbody></concept>");
var mixedKeepsNote = mixedKeeps.Root.FirstElement("conbody")!.FirstElement("note")!;
var mixedKeepsPlan = BlockRetag.Prepare(RetagSpan(mixedKeepsNote, mixedKeepsNote), "p")!;
var mixedKept = BlockRetag.Apply(mixedKeeps, mixedKeepsPlan)[0];
Check(TextFormatting.Token(mixedKept, ParagraphFormatting.FirstLinePrefix) == "first-line-3_0" &&
      mixedKept.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
    "при разнородных p/title и собственном 3_0 helper сохраняет 3_0 и остальные токены");

var mixedPlain = DitaDocument.Parse(
    "<concept id=\"y\"><title>Т</title><conbody>" +
    "<p outputclass=\"first-line-1_5\">Первый.</p><p>Второй.</p>" +
    "<note outputclass=\"keep\"><p>Внутри.</p></note>" +
    "</conbody></concept>");
var mixedPlainNote = mixedPlain.Root.FirstElement("conbody")!.FirstElement("note")!;
var mixedPlainPlan = BlockRetag.Prepare(RetagSpan(mixedPlainNote, mixedPlainNote), "p")!;
var mixedPlainResult = BlockRetag.Apply(mixedPlain, mixedPlainPlan)[0];
Check(TextFormatting.Token(mixedPlainResult, ParagraphFormatting.FirstLinePrefix) is null &&
      mixedPlainResult.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
    "при разнородных p/title и отсутствии собственного first-line новый p остаётся без токена");

var noDefault = DitaDocument.Parse(
    "<concept id=\"w\"><title>Т</title><conbody><p>Первый.</p>" +
    "<note outputclass=\"first-line-3_0 keep\"><p>Внутри.</p></note></conbody></concept>");
var noDefaultNote = noDefault.Root.FirstElement("conbody")!.FirstElement("note")!;
var noDefaultPlan = BlockRetag.Prepare(RetagSpan(noDefaultNote, noDefaultNote), "p")!;
var kept = BlockRetag.Apply(noDefault, noDefaultPlan)[0];
Check(TextFormatting.Token(kept, ParagraphFormatting.FirstLinePrefix) == "first-line-3_0" &&
      (kept.GetAttribute("outputclass") ?? string.Empty).Split(' ').Contains("keep"),
    "когда у остальных p/title значения отсутствуют, собственный 3_0 и прочие токены не меняются");

// Ни одного другого p/title в документе: helper не имеет документного значения и ничего не меняет.
var retagManual = new ElementDef("manual", "- topic/topic ", DisplayKind.Topic, "(note|p)",
    new Dictionary<string, AttributeDef>(), "Тестовая оболочка");
DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { retagManual }));
try
{
    var noOtherWithToken = DitaDocument.Parse(
        "<manual><note outputclass=\"first-line-3_0 keep\">Текст.</note></manual>");
    var noOtherWithTokenNote = noOtherWithToken.Root.FirstElement("note")!;
    Check(BlockRetag.Prepare(RetagSpan(noOtherWithTokenNote, noOtherWithTokenNote), "p") is not null,
        "note → p без других p/title допустим");
    var onlyToken = BlockRetag.Apply(noOtherWithToken,
        BlockRetag.Prepare(RetagSpan(noOtherWithTokenNote, noOtherWithTokenNote), "p")!)[0];
    Check(TextFormatting.Token(onlyToken, ParagraphFormatting.FirstLinePrefix) == "first-line-3_0" &&
          onlyToken.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
        "без других p/title собственный 3_0 сохраняется");

    var noOtherPlain = DitaDocument.Parse("<manual><note outputclass=\"keep\">Текст.</note></manual>");
    var noOtherPlainNote = noOtherPlain.Root.FirstElement("note")!;
    var noOtherPlainPlan = BlockRetag.Prepare(RetagSpan(noOtherPlainNote, noOtherPlainNote), "p")!;
    var onlyPlain = BlockRetag.Apply(noOtherPlain, noOtherPlainPlan)[0];
    Check(TextFormatting.Token(onlyPlain, ParagraphFormatting.FirstLinePrefix) is null &&
          onlyPlain.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
        "без других p/title и без собственного токена новый p остаётся без first-line");
}
finally
{
    DitaCatalog.Activate(null);
}
```

- [ ] **Step 2: Убедиться, что тест падает по ожидаемой причине.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.BlockRetagTests`

Expected: если план first-line-indent уже применён, FAIL на `newParagraph` без `first-line-1_5` и на `replaced`: без helper метод `Apply` пока не обновляет документный first-line. Если helper ещё отсутствует — FAIL компиляции на `ApplyDocumentDefaultToRetagged`. Это внешняя зависимость: не создавать в этом плане собственную заглушку с тем же именем и не заменять вызов локальным форматированием.

Task 3 выполняется после слияния helper `ApplyDocumentDefaultToRetagged` из [плана first-line-indent](2026-12-23-first-line-indent.md). Если план отступа делается параллельно в другой ветке, код Task 3 можно писать одновременно по согласованной сигнатуре, но компиляцию и зелёный прогон нужно подтвердить уже с helper. Tasks 1–2 можно выполнять параллельно с ним: они не вызывают этот helper.

- [ ] **Step 3: Подключить helper в Apply.**

В цикле `Apply` после обработки снятия `first-line` добавить:

```csharp
if (IsParagraph(plan.Target.Name))
{
    // Специальный helper для уже существующего узла: он не принимает anchor и
    // меняет node только при едином непустом значении у остальных p/title.
    ParagraphFormatting.ApplyDocumentDefaultToRetagged(document, node);
}
```

Порядок важен: имя уже изменено на `p`/`title`, допустимые атрибуты уже отфильтрованы, а `p/title → не p/title` сюда не попадает, потому что у такой цели условие ложно. `ApplyDocumentDefaultToRetagged` не принимает anchor: он либо применяет единое непустое значение остальных `p`/`title` (заменяя собственный `first-line-*` узла), либо оставляет узел нетронутым. Для `p → ul/ol` helper не вызывается: `ApplyList` создаёт `li`, а не `p/title`.

- [ ] **Step 4: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Tests --filter FullyQualifiedName~CoreTests.BlockRetagTests`

Expected: PASS; дополнительно убедиться, что существующие проверки `ParagraphFormatting` из ветки first-line-indent не изменились.

```pwsh
git add src/DitaStudio.Core/Editing/BlockRetag.cs tests/DitaStudio.Tests/BlockRangeChecks.cs
git commit -m "feat: inherit document first-line indent when retagging to paragraphs"
```

---

### Task 4: Команда Presentation с одним снимком отмены

**Files:**
- Modify: `src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs` (рядом с `WrapBlocks`)
- Modify: `src/DitaStudio.Core/Resources/Strings.resx`
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx`
- Create: `tests/DitaStudio.Desktop.Tests/BlockRetagTests.cs`

**Interfaces:**
- Consumes: `AuthorSurfaceBase.Document`, `FlushPendingEdits()`, `BeforeStructuralEdit(string)`, `Changed(DitaNode?,DitaNode?,params DitaNode[])`, `FirstEditable(DitaNode)`, `BlockRetag.Prepare/Apply`.
- Produces: `AuthorSurfaceBase.RetagBlocks(BlockSpan span, string targetName) -> IReadOnlyList<DitaNode>?` (null — проверка не прошла; непустой результат — новые/переназначенные блоки для выделения).

- [ ] **Step 1: Написать падающую headless-проверку команды и отмены.**

Создать `tests/DitaStudio.Desktop.Tests/BlockRetagTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class BlockRetagTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document, UndoStack Undo, List<string> Descriptions)
        ShowUndoable(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var undo = new UndoStack();
        var descriptions = new List<string>();
        var author = new AuthorView();
        author.Load(document);
        author.BeforeStructuralEdit += (_, description) =>
        {
            descriptions.Add(description);
            undo.Push(document, description);
        };
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo, descriptions);
    }

    [AvaloniaFact]
    public void Surface_RefusesBeforeSnapshot_ThenRetagsList_WithOneUndo()
    {
        var (window, author, document, undo, descriptions) = ShowUndoable(
            "<concept id=\"c\"><title>Т</title><conbody><p id=\"p1\">Первый.</p>" +
            "<p id=\"p2\"><b>Второй</b>.</p></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
        var span = BlockRanges.Between(ps[0], ps[1])!;
        var before = document.ToXmlString();

        Assert.Null(author.Surface.RetagBlocks(span, "b"));
        Assert.Equal(before, document.ToXmlString());
        Assert.False(document.IsDirty);
        Assert.False(undo.CanUndo);
        Assert.Empty(descriptions);

        var result = author.Surface.RetagBlocks(span, "ul");
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(result);
        var list = Assert.Single(result!);
        Assert.Equal("ul", list.Name);
        Assert.Equal(new[] { "Первый.", "Второй." }, list.ElementChildren().Select(n => n.InnerText));
        Assert.True(document.IsDirty);
        Assert.Equal(new[] { Loc.T("Msg_RetagBlocks0", "ul") }, descriptions);
        Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), undo.NextUndoDescription);
        Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error));

        // UndoStack.Restore всегда ставит IsDirty = true, поэтому после Undo проверяем только XML.
        Assert.True(undo.Undo(document));
        author.Load(document);
        Assert.Equal(before, document.ToXmlString());
        window.Close();
    }
}
```

`UndoStack.Restore` намеренно ставит `IsDirty = true` после любого возврата снимка, поэтому после `Undo` проверяется только совпадение XML; требования `Assert.False(document.IsDirty)` после отмены нет и быть не должно. Для отказа **до** снимка `IsDirty` обязан остаться `false`, а история — пустой.

- [ ] **Step 2: Убедиться, что тест не компилируется.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~BlockRetagTests`

Expected: FAIL компиляции — у `AuthorSurfaceBase` нет `RetagBlocks`.

- [ ] **Step 3: Добавить команду и локализацию.**

В `AuthorSurfaceBase` после `WrapBlocks`:

```csharp
public IReadOnlyList<DitaNode>? RetagBlocks(BlockSpan span, string targetName)
{
    if (Document is null)
    {
        return null;
    }

    FlushPendingEdits();
    if (BlockRetag.Prepare(span, targetName) is not { } plan)
    {
        return null;
    }

    BeforeStructuralEdit(Loc.T("Msg_RetagBlocks0", targetName));
    var result = BlockRetag.Apply(Document, plan);
    Changed(FirstEditable(result[0]), plan.Span.Parent, result.ToArray());
    return result;
}
```

Порядок фиксирован: `FlushPendingEdits` (незаписанный текст входит в текущее состояние), затем полная проверка `Prepare`, и только после неё `BeforeStructuralEdit`. Неудачный `Prepare` не поднимает событие и не меняет `IsDirty`. `Apply` уже не может отказать; `Changed` помечает документ и перестраивает изменённых детей. Название шага — «Переназначить в <ul>» и т. п.

В `Strings.resx` рядом с `Menu_WrapIn`/`Msg_WrapIn0`:

```xml
<data name="Menu_RetagBlocks" xml:space="preserve">
  <value>Retag as…</value>
</data>
<data name="Msg_RetagBlocks0" xml:space="preserve">
  <value>Retag as &lt;{0}&gt;</value>
</data>
```

В `Strings.ru.resx`:

```xml
<data name="Menu_RetagBlocks" xml:space="preserve">
  <value>Переназначить в…</value>
</data>
<data name="Msg_RetagBlocks0" xml:space="preserve">
  <value>Переназначить в &lt;{0}&gt;</value>
</data>
```

- [ ] **Step 4: Добиться PASS и зафиксировать.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~BlockRetagTests`

Expected: PASS.

```pwsh
git add src/DitaStudio.Presentation/Authoring/AuthorSurfaceBase.cs src/DitaStudio.Core/Resources/Strings.resx src/DitaStudio.Core/Resources/Strings.ru.resx tests/DitaStudio.Desktop.Tests/BlockRetagTests.cs
git commit -m "feat: retag blocks through the author surface in one undo step"
```

---

### Task 5: Пункт меню, пикер и восстановление выделения в Avalonia

**Files:**
- Modify: `src/DitaStudio.Desktop/Authoring/AuthorView.Selection.cs`
- Modify: `tests/DitaStudio.Desktop.Tests/BlockRetagTests.cs`

**Interfaces:**
- Consumes: `AuthorView.SelectedBlocks`, `AuthorView.Surface.RetagBlocks`, `BlockRetag.Candidates`, `ElementSuggestions`/`ElementSuggestion`, `Loc.T("Menu_RetagBlocks")`, `Loc.T("Author_01Content2", ...)`, `AuthorMenus.Open`.
- Produces: `AuthorView.BuildSelectionMenu() -> ContextMenu`, `RetagOptions() -> IReadOnlyList<string>`, `RetagSelection(BlockSpan,string) -> bool`, `ShowRetagMenu() -> bool`.

- [ ] **Step 1: Добавить падающие headless-проверки меню, выделения и отказа.**

В `BlockRetagTests.cs` добавить `using Avalonia;`, `using Avalonia.Headless;`, `using Avalonia.Input;`, `using Avalonia.Interactivity;`, `using Avalonia.VisualTree;` (остальные нужные using уже есть), `using DitaStudio.Core.Schema;` и хелперы:

```csharp
private static Point InsideBlock(Window window, AuthorView author, DitaNode node) =>
    author.EditorFor(node)!.TranslatePoint(
        new Point(60, author.EditorFor(node)!.Bounds.Height / 2), window)!.Value;

private static ContextMenu OpenSelectionMenu(Window window, AuthorView author, DitaNode block)
{
    var point = InsideBlock(window, author, block);
    window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
    window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
    return Assert.IsType<ContextMenu>(AuthorMenus.Current);
}
```

Добавить проверки:

```csharp
[AvaloniaFact]
public void SelectionMenu_Retag_ShowsOnlyValidTargets_AppliesList_KeepsSelection_Undoes()
{
    var (window, author, document, undo, descriptions) = ShowUndoable(
        "<concept id=\"c\"><title>Т</title><conbody><p id=\"p1\">Первый.</p>" +
        "<p id=\"p2\"><b>Второй</b>.</p><p>Третий.</p></conbody></concept>");
    var body = document.Root.FirstElement("conbody")!;
    var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
    Assert.True(author.SelectBlocks(ps[0], ps[1]));
    var before = document.ToXmlString();

    var menu = OpenSelectionMenu(window, author, ps[0]);
    var wrap = menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_WrapIn"));
    Assert.NotNull(wrap.InputGesture);
    Assert.Equal(Key.Enter, Assert.IsType<KeyGesture>(wrap.InputGesture).Key);
    var retag = menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_RetagBlocks"));
    retag.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();

    var popup = Assert.IsType<ElementSuggestions>(author.Suggestions);
    var valid = BlockRetag.Candidates(BlockRanges.Between(ps[0], ps[1])!)
        .Select(d => d.Name).OrderBy(n => n).ToList();
    Assert.Equal(valid, popup.Visible.Select(s => s.Element!).OrderBy(n => n).ToList());
    Assert.DoesNotContain("p", popup.Visible.Select(s => s.Element));
    Assert.DoesNotContain("b", popup.Visible.Select(s => s.Element));
    Assert.DoesNotContain("table", popup.Visible.Select(s => s.Element));
    Assert.DoesNotContain("pre", popup.Visible.Select(s => s.Element));
    popup.Filter("<ul>");
    Assert.Equal("ul", popup.Visible.Single().Element);
    popup.Apply();
    Dispatcher.UIThread.RunJobs();
    Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

    var list = body.ElementChildren().Single(n => n.Name == "ul");
    Assert.Equal(new[] { "Первый.", "Второй." }, list.ElementChildren().Select(n => n.InnerText));
    Assert.Same(list, author.SelectedBlock);
    Assert.Equal(1, descriptions.Count);
    Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), descriptions[0]);
    Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), undo.NextUndoDescription);
    Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
        .Where(i => i.Severity == IssueSeverity.Error));

    Assert.True(undo.Undo(document));
    author.Load(document);
    Assert.Equal(before, document.ToXmlString());
    window.Close();
}

[AvaloniaFact]
public void SelectionMenu_RetagSingleParagraph_ToUl_SelectsOneItemList()
{
    var (window, author, document, undo, _) = ShowUndoable(
        "<concept id=\"c\"><title>Т</title><conbody><p id=\"one\">Один.</p></conbody></concept>");
    var body = document.Root.FirstElement("conbody")!;
    var p = body.FirstElement("p")!;
    var before = document.ToXmlString();
    Assert.True(author.SelectBlocks(p, p));

    var menu = OpenSelectionMenu(window, author, p);
    menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_RetagBlocks"))
        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    var popup = Assert.IsType<ElementSuggestions>(author.Suggestions);
    popup.Filter("<ul>");
    Assert.Equal("ul", popup.Visible.Single().Element);
    popup.Apply();
    Dispatcher.UIThread.RunJobs();
    Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

    var list = body.FirstElement("ul")!;
    var item = Assert.Single(list.ElementChildren());
    Assert.Equal("li", item.Name);
    Assert.Equal("Один.", item.InnerText);
    Assert.Same(list, author.SelectedBlock);
    Assert.Equal(Loc.T("Msg_RetagBlocks0", "ul"), undo.NextUndoDescription);
    Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
        .Where(i => i.Severity == IssueSeverity.Error));
    Assert.True(undo.Undo(document));
    author.Load(document);
    Assert.Equal(before, document.ToXmlString());
    window.Close();
}

[AvaloniaFact]
public void SelectionMenu_RetagRange_ToNote_ReplacesEveryBlock_SelectsAll_Undoes()
{
    var (window, author, document, undo, descriptions) = ShowUndoable(
        "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p></conbody></concept>");
    var body = document.Root.FirstElement("conbody")!;
    var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
    var before = document.ToXmlString();
    Assert.True(author.SelectBlocks(ps[0], ps[1]));

    var menu = OpenSelectionMenu(window, author, ps[0]);
    menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == Loc.T("Menu_RetagBlocks"))
        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    var popup = Assert.IsType<ElementSuggestions>(author.Suggestions);
    popup.Filter("<note>");
    Assert.Equal("note", popup.Visible.Single().Element);
    popup.Apply();
    Dispatcher.UIThread.RunJobs();
    Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);

    var notes = body.ElementChildren().Where(n => n.Name == "note").ToList();
    Assert.Equal(2, notes.Count);
    Assert.Equal(new[] { "Первый.", "Второй." }, notes.Select(n => n.InnerText));
    Assert.Equal(notes, author.SelectedBlocks);
    Assert.Equal(1, descriptions.Count);
    Assert.Equal(Loc.T("Msg_RetagBlocks0", "note"), descriptions[0]);
    Assert.Empty(new DitaValidator { CheckStyleRules = false }.Validate(document)
        .Where(i => i.Severity == IssueSeverity.Error));

    Assert.True(undo.Undo(document));
    author.Load(document);
    Assert.Equal(before, document.ToXmlString());
    window.Close();
}

[AvaloniaFact]
public void SelectionMenu_HidesRetag_WhenNoTargets_AndRefusalLeavesNoUndoOrDirty()
{
    var (window, author, document, undo, descriptions) = ShowUndoable(
        "<concept id=\"c\"><title>Т</title><conbody><p id=\"ref\" conref=\"other.dita#t/p\">Текст.</p></conbody></concept>");
    var body = document.Root.FirstElement("conbody")!;
    var p = body.FirstElement("p")!;
    Assert.True(author.SelectBlocks(p, p));
    var before = document.ToXmlString();

    var menu = author.BuildSelectionMenu();
    Assert.DoesNotContain(menu.Items.OfType<MenuItem>(),
        item => (string?)item.Header == Loc.T("Menu_RetagBlocks"));

    var span = new BlockSpan(body, p.IndexInParent, p.IndexInParent);
    Assert.Null(author.Surface.RetagBlocks(span, "note"));
    Assert.Equal(before, document.ToXmlString());
    Assert.False(document.IsDirty);
    Assert.False(undo.CanUndo);
    Assert.Empty(descriptions);
    window.Close();
}
```

- [ ] **Step 2: Выделить логику меню и убедиться, что новые тесты падают.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter FullyQualifiedName~BlockRetagTests`

Expected: FAIL компиляции — у `AuthorView` нет `BuildSelectionMenu`; без него тест отказа показывает, что пункта `Menu_RetagBlocks` нет.

- [ ] **Step 3: Реализовать меню, пикер и выделение результата.**

В `AuthorView.Selection.cs` разбить сборку меню на публичный метод (для тестов и обеих точек входа):

```csharp
public ContextMenu BuildSelectionMenu()
{
    var items = new List<Control>();
    var wrap = new MenuItem { Header = Loc.T("Menu_WrapIn"), InputGesture = new KeyGesture(Key.Enter), IsEnabled = WrapOptions().Count > 0 };
    wrap.Click += (_, _) => ShowWrapMenu();
    items.Add(wrap);
    if (RetagOptions().Count > 0)
    {
        var retag = new MenuItem { Header = Loc.T("Menu_RetagBlocks") };
        retag.Click += (_, _) => ShowRetagMenu();
        items.Add(retag);
    }

    items.Add(new Separator());
    var copy = new MenuItem { Header = Loc.T("Menu_Copy"), InputGesture = new KeyGesture(Key.C, KeyModifiers.Control) };
    copy.Click += (_, _) => _ = CopySelectedBlocksAsync();
    var cut = new MenuItem { Header = Loc.T("Menu_Cut"), InputGesture = new KeyGesture(Key.X, KeyModifiers.Control) };
    cut.Click += (_, _) => _ = CutSelectedBlocksAsync();
    var paste = new MenuItem { Header = Loc.T("Menu_PasteAfter"), InputGesture = new KeyGesture(Key.V, KeyModifiers.Control) };
    paste.Click += (_, _) => _ = PasteBlocksAsync();
    var delete = new MenuItem { Header = Loc.T("Author_DeleteSelected"), InputGesture = new KeyGesture(Key.Delete) };
    delete.Click += (_, _) => DeleteSelectedBlocks();
    var clear = new MenuItem { Header = Loc.T("Author_ClearSelection"), InputGesture = new KeyGesture(Key.Escape) };
    clear.Click += (_, _) => Deselect();
    items.AddRange(new Control[] { copy, cut, paste, new Separator(), delete, clear });
    return new ContextMenu { ItemsSource = items };
}

private void ShowSelectionMenu() => AuthorMenus.Open(BuildSelectionMenu(), this);
```

Рядом с `WrapSpan` добавить:

```csharp
private BlockSpan? RetagSpan()
{
    var nodes = SelectedBlocks;
    if (nodes.Count == 0 || nodes[0].Parent is not { } parent ||
        nodes.Any(n => !ReferenceEquals(n.Parent, parent)))
    {
        return null;
    }

    var indexes = nodes.Select(parent.IndexOf).Where(i => i >= 0).ToList();
    return indexes.Count != nodes.Count
        ? null
        : new BlockSpan(parent, indexes.Min(), indexes.Max());
}

public IReadOnlyList<string> RetagOptions() =>
    RetagSpan() is { } span
        ? BlockRetag.Candidates(span).Select(d => d.Name).ToList()
        : Array.Empty<string>();
```

`RetagSpan` намеренно не берёт `CurrentNode` без выделения: «Переназначить в…» живёт в меню **выделенных** блоков, в отличие от `WrapSpan`.

Показ пикера повторить по образцу `ShowWrapMenu`, но с собственными кандидатами и callback:

```csharp
public bool ShowRetagMenu()
{
    if (RetagSpan() is not { } span)
    {
        return false;
    }

    var candidates = BlockRetag.Candidates(span);
    if (candidates.Count == 0)
    {
        return false;
    }

    var items = candidates
        .OrderBy(d => string.IsNullOrEmpty(d.Description) ? d.Name : d.Description, StringComparer.CurrentCulture)
        .Select(d => new ElementSuggestion(d.Name, $"{Describe(d.Name)}  <{d.Name}>",
            Loc.T("Author_01Content2", d.Name, d.Description, d.ModelText)))
        .ToList();
    var first = span.Blocks.Select(FindBlockBorder).FirstOrDefault(b => b is not null);
    Control target = first ?? (Control)this;
    var rect = new Rect(0, 0, target.Bounds.Width, Math.Max(1, target.Bounds.Height));
    var popup = new ElementSuggestions(target, rect, items, chosen => RetagSelection(span, chosen.Element!));
    popup.Cancelled += (_, _) => Focus();
    popup.Closed += (_, _) =>
    {
        _root.Children.Remove(popup);
        Suggestions = null;
    };
    _root.Children.Add(popup);
    Suggestions = popup;
    popup.IsOpen = true;
    return true;
}

public bool RetagSelection(BlockSpan span, string element)
{
    if (Surface.RetagBlocks(span, element) is not { Count: > 0 } result)
    {
        return false;
    }

    return result.Count == 1
        ? SelectBlock(result[0])
        : SelectBlocks(result[0], result[^1]);
}
```

`ShowRetagMenu` не переиспользует `WrapSpan`, `WrapOptions` и `ShowWrapMenu`; `Enter` по-прежнему вызывает только `ShowWrapMenu`. После успешного `Surface.RetagBlocks` старые контуры заменяются: для списка выбирается новый `ul/ol`, для N → N — все переназначенные узлы. Если `Surface.RetagBlocks` вернул `null`, старые контуры и выделение не трогаются.

- [ ] **Step 4: Прогнать новые и защищающие проверки.**

Run: `dotnet test tests/DitaStudio.Desktop.Tests --filter "FullyQualifiedName~BlockRetagTests|FullyQualifiedName~AuthorViewTests.WrapIn"`

Expected: PASS. Старый `WrapIn_OffersOnlyValidElements_WrapsSelectedBlocks_ViaPopupAndEnter` должен остаться зелёным без изменений.

```pwsh
git add src/DitaStudio.Desktop/Authoring/AuthorView.Selection.cs tests/DitaStudio.Desktop.Tests/BlockRetagTests.cs
git commit -m "feat: offer block retagging in the author selection menu"
```

---

### Task 6: Руководства и общая проверка

**Files:**
- Modify: `USAGE.md`
- Modify: `README.md`
- Modify: `samples/DitaStudioGuide/concepts/author-mode.dita`
- Modify: `samples/DitaStudioGuide/tasks/edit-content.dita`
- Modify: `samples/DitaStudioBeginnerGuide/tasks/lesson-concept.dita`

- [ ] **Step 1: Обновить пользовательскую документацию.**

В `USAGE.md` после пункта «Обернуть в…» (около строк 435–442) добавить отдельный пункт:

```markdown
- **«Переназначить в…».** Выделенные блоки одного родителя можно превратить в другой
  допустимый блочный тип: правая кнопка по выделению → «Переназначить в…». В окне — только
  цели, для которых документ останется валидным целиком: проверяются последовательность
  блоков у родителя, содержимое и обязательные атрибуты каждого нового элемента. Несколько
  выделенных абзацев можно превратить в один `ul` или `ol` (каждый абзац станет отдельным
  `li`); один абзац — в список из одного пункта. Обычный выбор переназначает каждый блок
  N → N. Текст, вложенное оформление, `id` и допустимые атрибуты сохраняются, явный
  `@class` заменяется классом нового типа, а `first-line-*` с абзаца/заголовка снимается,
  если новый тип — не `p`/`title`. Элементы с `conref`/`conkeyref` не переназначаются.
  Если допустимых целей нет, пункта в меню нет. Успешная операция выделяет новые блоки
  (или новый список) и отменяется одним шагом «Переназначить в <тип>». Это не замена
  «Обернуть в…»: последняя по-прежнему доступна по `Enter` и помещает блоки **внутрь**
  нового контейнера.
```

В `README.md` в список возможностей режима «Автор» (после пункта про `Enter`/`Backspace`, около строк 23–26) добавить короткую строку:

```markdown
- выделенные соседние блоки можно **переназначить** в другой допустимый блочный тип через
  правую кнопку мыши → «Переназначить в…»; несколько абзацев одним действием становятся
  пунктами одного `ul`/`ol`, операция проверяет весь итог по DITA и отменяется одним шагом;
```

В `samples/DitaStudioGuide/concepts/author-mode.dita` после абзаца про «Обернуть в…» (около строк 114–119) добавить:

```dita
    <p>В меню выделенных блоков есть <uicontrol>Переназначить в…</uicontrol> — это не
      оборачивание: выбранные соседние блоки меняют тип сами. Несколько абзацев можно
      превратить в один маркированный или нумерованный список; каждый абзац станет
      отдельным пунктом. В списке целей только типы, при которых документ сохранит
      допустимую структуру DITA; текст, вложенное оформление и идентификаторы
      сохраняются. <uicontrol>Обернуть в…</uicontrol> и клавиша
      <shortcut>Enter</shortcut> по-прежнему создают контейнер вокруг выделения.</p>
```

В `samples/DitaStudioGuide/tasks/edit-content.dita` в `<info>` шага с «Обернуть в…» (около строк 150–159) добавить после описания обёрток:

```dita
          <p>Правая кнопка по выделению также содержит <uicontrol>Переназначить в…</uicontrol>:
            блоки меняют тип на месте, если новая последовательность допустима у родителя
            и модель нового элемента принимает всё содержимое. Абзацы можно превратить в
            один <codeph>ul</codeph> или <codeph>ol</codeph>; получившийся список (или все
            переназначенные блоки) остаётся выделенным, отмена одна. Если допустимых целей
            нет, пункт отсутствует.</p>
```

В `samples/DitaStudioBeginnerGuide/tasks/lesson-concept.dita` в `<info>` шага со списком (около строк 63–73) добавить:

```dita
          <p>Уже написанные абзацы можно не переписывать: выделите их протяжкой от первого
            до последнего, нажмите правую кнопку мыши и выберите
            <uicontrol>Переназначить в…</uicontrol> → <uicontrol>Маркированный список</uicontrol>.
            Получится один список, по пункту на абзац; текст и оформление сохранятся.</p>
```

- [ ] **Step 2: Прогнать общие ворота.**

Run: `dotnet build DitaStudio.sln -c Debug`

Run: `dotnet test tests\DitaStudio.Tests`

Run: `dotnet test tests\DitaStudio.Desktop.Tests`

Expected: PASS. В `tests\DitaStudio.Desktop.Tests` остаются зелёными `AuthorViewTests.WrapIn_OffersOnlyValidElements_WrapsSelectedBlocks_ViaPopupAndEnter`, `AuthorViewTests.Blocks_CopyCutPaste_WithKeys_ValidPlace_UniqueIds_AndStatus` и `AuthorMenuTests.RightClick_OpensOneMenu_ClickElsewhereCloses_SecondRightClickReplaces`. Проверки `SampleProjectsTests` проходят на обновлённых руководствах; `LocalizationChecks` не находит отсутствующих ключей. Ручной сценарий на копии `samples/GuideSample`: выделить два абзаца → контекстное меню → «Переназначить в…» → «Маркированный список»; убедиться, что в «Авторе» выделен новый список, `Ctrl+Z` одним шагом возвращает абзацы, а `Enter` на выделении по-прежнему открывает «Обернуть в…».

```pwsh
git add USAGE.md README.md samples/DitaStudioGuide/concepts/author-mode.dita samples/DitaStudioGuide/tasks/edit-content.dita samples/DitaStudioBeginnerGuide/tasks/lesson-concept.dita
git commit -m "docs: describe retagging selected author blocks"
```
