# Keys Delete Normalize Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use the `subagent-driven-development` skill (recommended) or the `executing-plans` skill to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Сделать имя пользовательского ключа одним нормализованным именем и добавить удаление определений ключа из всех карт текущего проекта с подсчётом ссылок, сохранением чужих данных и немедленным обновлением индекса.

**Architecture:** Чистые операции над `@keys` и нормализация имени живут в `DitaStudio.Core.Project` (`KeyNames`, `KeyDefinitionEditor`). Подсчёт ссылок и удаление — отдельные сервисы ядра над штатными `DitaDocument`/`DitaNode`; Presentation только собирает подтверждение, вызывает `PushUndo`, помечает открытые карты несохранёнными и сохраняет закрытые через `DitaDocument.Save`. Desktop добавляет тонкую обвязку вкладки «Ключи»: кнопку, контекстное меню и клавишу Delete.

**Tech Stack:** .NET 8, C# 12, DITA DOM `DitaNode`/`DitaDocument`, xUnit с мягкими `Check(...)` в `CoreChecks`, Avalonia 11.3 Headless (`[AvaloniaFact]`), CommunityToolkit.Mvvm (`[RelayCommand]`), `.resx`-локализация `Loc.T`.

**Spec:** `docs/superpowers/specs/2026-12-21-authoring-pages-footnotes-keys-design.md` (раздел 6 «Ключи», «Проверка», «Риски и меры»).

## Global Constraints

- Работать в `C:\WibeProjects\DitaStudio`, ветка `master`, исходная точка `HEAD fb3492f`. Не трогать `.agents/worktrees`.
- Выполнять только область ключей из пятого потока: нормализация имени, создание/изменение, удаление определения, подсчёт ссылок, обновление индекса, UI-команды, тесты и документация. Не менять валидацию, публикацию, форматирование Word, сноски и живые страницы.
- Нормализация: `Trim` по всем пробельным символам; каждая непустая серия пробельных символов внутри заменяется одним `_`; регистр, кириллица, цифры, дефис и уже существующие `_` сохраняются. Пустая строка недопустима. Нормализуется только пользовательский ввод нового/изменяемого имени, а не уже лежащие в XML `@keys`.
- Поле имени в диалоге означает **одно** имя. Никакого разделения ввода на синонимы. Существующий многоимённый `keys="a b"` по-прежнему означает два ключа; переименование выбранного ключа заменяет только его токен и сохраняет остальные токены.
- Коллизия нормализованного имени с видимым именем в области создания/изменения — ошибка до изменения документа. Чужой ключ не перезаписывается.
- Удаляются только определения в картах текущего проекта. Проекты-источники из `ReferencedProjectPaths` не редактируются. У `topicref`/`glossref`/другого не-`keydef` при исчерпании имён удаляется только атрибут `keys`; сам узел, `href`, `keyscope`, `topicmeta` и прочие атрибуты остаются. Пустой после удаления токена `keydef` удаляется целиком.
- `keyref`/`conkeyref` в топиках и картах не переписываются. Число ссылок считается по документам из кэша проекта, то есть включает несохранённые правки открытых вкладок.
- Открытые карты меняются в памяти, получают один шаг `PushUndo` на карту и остаются несохранёнными. Закрытые карты сохраняются сразу через `DitaDocument.Save` (внутри — `AtomicFile`). После операции вызываются `RebuildKeySpace()` и `NotifyKeysChanged()` — без сохранения и без переоткрытия проекта.
- Каждая задача завершается собственным FAIL→PASS-циклом и коммитом. Не оставлять `TODO`, `TBD`, заглушек и ссылок «сделать по аналогии».
- Пользовательские строки добавляются и в `Strings.ru.resx`, и в `Strings.resx`. Комментарии и сообщения — на русском.

---

### Task 1: Чистая нормализация имени и операции над токенами `@keys`

**Files:**
- Create: `src/DitaStudio.Core/Project/KeyNames.cs`
- Create: `tests/DitaStudio.Tests/KeyNamesChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` (рядом с `KeyScopeTests`, строка 57)

**Interfaces:**
- Consumes: `string.Join`, `StringComparer.Ordinal`; существующий стиль разделов `CoreChecks` и `Section(...)`.
- Produces:
  - `public static string KeyNames.Normalize(string? name)`
  - `public static IReadOnlyList<string> KeyNames.Tokens(string? keys)`
  - `public static string? KeyNames.ReplaceToken(string? keys, string oldToken, string newName)`
  - `public static string? KeyNames.RemoveToken(string? keys, string token)`

- [ ] **Step 1: Написать падающий раздел ядра.**

Создайте `tests/DitaStudio.Tests/KeyNamesChecks.cs`:

```csharp
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyNamesTests()
    {
        Section("Ключи: нормализация пользовательского имени и токены @keys");

        Check(KeyNames.Normalize("  мой   ключ\t2  ") == "мой_ключ_2",
            "края обрезаны, серия пробельных символов стала одним подчёркиванием");
        Check(KeyNames.Normalize("Мой-Ключ") == "Мой-Ключ",
            "регистр, кириллица и дефис сохраняются");
        Check(KeyNames.Normalize("a__b") == "a__b",
            "существующие подчёркивания не схлопываются");
        Check(KeyNames.Normalize(" \t\r\n ") == string.Empty,
            "имя только из пробельных символов нормализуется в пустое");
        Check(KeyNames.Tokens("alpha  beta\tКлюч").SequenceEqual(new[] { "alpha", "beta", "Ключ" }),
            "существующий @keys читается как отдельные токены");
        Check(KeyNames.ReplaceToken("alpha beta gamma", "beta", "мой_ключ") == "alpha мой_ключ gamma",
            "заменяется только выбранный токен, порядок остальных сохраняется");
        Check(KeyNames.ReplaceToken("alpha beta", "BETA", "x") == "alpha beta",
            "сравнение токенов регистрозависимое: отсутствующий токен не меняется");
        Check(KeyNames.RemoveToken("alpha beta gamma", "beta") == "alpha gamma",
            "удаляется только один токен");
        Check(KeyNames.RemoveToken("alpha", "alpha") is null,
            "null означает, что атрибут keys исчерпан и должен быть удалён");
        Check(KeyNames.RemoveToken("alpha beta", "gamma") == "alpha beta",
            "отсутствующий токен не меняет атрибут");
    }
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` сразу после `KeyScopeTests` добавьте:

```csharp
    [Fact] public void KeyNamesTests() => Run(CoreChecks.KeyNamesTests);
```

- [ ] **Step 2: Убедиться, что тест падает.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyNamesTests"
```

Expected: FAIL компиляции — тип `KeyNames` ещё не существует.

- [ ] **Step 3: Реализовать минимальную чистую функцию.**

Создайте `src/DitaStudio.Core/Project/KeyNames.cs`:

```csharp
namespace DitaStudio.Core.Project;

/// <summary>Имя ключа из пользовательского поля и операции над токенами существующего атрибута keys.</summary>
public static class KeyNames
{
    /// <summary>Одно имя: края обрезаны, любая серия пробельных символов заменена одним «_».</summary>
    public static string Normalize(string? name) =>
        string.Join('_', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Токены @keys по правилам DITA: разделители — пробельные символы.</summary>
    public static IReadOnlyList<string> Tokens(string? keys) =>
        (keys ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Заменяет все вхождения выбранного токена; остальные имена и их порядок сохраняет.</summary>
    public static string? ReplaceToken(string? keys, string oldToken, string newName)
    {
        if (!Tokens(keys).Contains(oldToken, StringComparer.Ordinal))
        {
            return keys;
        }

        var replaced = Tokens(keys)
            .Select(token => string.Equals(token, oldToken, StringComparison.Ordinal) ? newName : token);
        return string.Join(' ', replaced);
    }

    /// <summary>Убирает токен. null — имён не осталось, атрибут keys надо удалить.</summary>
    public static string? RemoveToken(string? keys, string token)
    {
        var remaining = Tokens(keys)
            .Where(candidate => !string.Equals(candidate, token, StringComparison.Ordinal))
            .ToList();
        return remaining.Count == 0 ? null : string.Join(' ', remaining);
    }
}
```

- [ ] **Step 4: Прогнать тест до зелёного.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyNamesTests"
```

Expected: PASS.

- [ ] **Step 5: Закоммитить.**

```pwsh
git add src/DitaStudio.Core/Project/KeyNames.cs tests/DitaStudio.Tests/KeyNamesChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(keys): нормализовать имя и редактировать токены keys"
```

---

### Task 2: Редактирование keydef на месте, конфликты имени и поиск владельцев

**Files:**
- Modify: `src/DitaStudio.Core/Project/DitaProject.Keys.cs` (после `KeyExistsAnywhere`, перед разделом проектов-источников)
- Create: `src/DitaStudio.Core/Project/KeyDefinitionEditor.cs`
- Create: `tests/DitaStudio.Tests/KeyDefinitionEditorChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` (рядом с `KeyNamesTests`)

**Interfaces:**
- Consumes: `KeyNames.Normalize/ReplaceToken/Tokens` из Task 1; `DitaProject.ResolveKey(string, IReadOnlyList<string>?)`, `DitaProject.TryGetDocument`, `DitaProject.Maps`; `DitaNode.GetAttribute/SetAttribute/RemoveAttribute/Insert/RemoveSelf/FirstElement/SetText/DescendantsAndSelf`; `DitaDocument`; `KeyDefinition.CreateKeydef(KeyKind, ...)`.
- Produces:
  - `public IReadOnlyList<string> DitaProject.KeyScopeChainOf(DitaNode node)`
  - `public sealed record KeyOwner(DitaDocument Document, DitaNode Node, string Key)`
  - `public static bool KeyDefinitionEditor.IsInProject(DitaProject project, string path)`
  - `public static IReadOnlyList<KeyOwner> KeyDefinitionEditor.FindOwners(DitaProject project, string key)`
  - `public static KeyDefinition? KeyDefinitionEditor.FindConflict(DitaProject project, string normalizedName, DitaNode? replacingNode = null, string? replacingKey = null, DitaNode? insertionParent = null)`
  - `public static bool KeyDefinitionEditor.RenameToken(DitaNode node, string oldKey, string newKey)`
  - `public static void KeyDefinitionEditor.ApplyEdit(DitaNode node, string mapPath, string oldKey, string newKey, KeyKind kind, string? href, string? text, string? description)`

- [ ] **Step 1: Написать падающие проверки ядра.**

Создайте `tests/DitaStudio.Tests/KeyDefinitionEditorChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyDefinitionEditorTests()
    {
        Section("Ключи: редактирование keydef на месте, keyscope и конфликты");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var mapPath = Path.Combine(root, "map.ditamap");
            File.WriteAllText(mapPath, """
                <map><title>Тест</title>
                <keydef keys="alpha" id="alpha-id" product="p" href="old.dita" scope="external" format="html">
                  <topicmeta>
                    <navtitle>Старое имя</navtitle>
                    <shortdesc>Старое описание</shortdesc>
                    <keywords><keyword>Старый текст</keyword></keywords>
                    <linktext>Сохранить ссылку</linktext>
                    <othermeta name="custom" content="keep"/>
                  </topicmeta>
                </keydef>
                <keydef keys="beta gamma" id="multi">
                  <topicmeta><shortdesc>Описание</shortdesc><othermeta name="custom" content="keep"/></topicmeta>
                </keydef>
                <topicref keys="one two" href="topic.dita"/>
                <topicref keyscope="branch">
                  <keydef keys="edition"/>
                  <topicref href="topic.dita"/>
                </topicref>
                </map>
                """);
            File.WriteAllText(Path.Combine(root, "topic.dita"),
                "<concept id=\"t\"><title>Т</title><conbody><p>Текст</p></conbody></concept>");

            var project = new DitaProject(root);
            project.Scan();
            var doc = project.TryGetDocument(mapPath)!;
            var alpha = project.Keys["alpha"].Source;
            var multi = doc.Root.Descendants().Single(n => n.Name == "keydef" && n.GetAttribute("keys") == "beta gamma");
            var topicref = doc.Root.Descendants().Single(n => n.Name == "topicref" && n.GetAttribute("keys") == "one two");
            var branch = doc.Root.Descendants().Single(n => n.Name == "topicref" && n.GetAttribute("keyscope") == "branch");

            Check(KeyDefinitionEditor.IsInProject(project, mapPath), "карта проекта считается своей");
            Check(!KeyDefinitionEditor.IsInProject(project, Path.Combine(Path.GetTempPath(), "other", "map.ditamap")),
                "карта вне корня проекта не считается своей");
            Check(KeyDefinitionEditor.FindOwners(project, "alpha").Single().Node == alpha,
                "владелец @keys найден по точному токену");

            Check(KeyDefinitionEditor.FindConflict(project, "alpha") is not null,
                "занятое имя в корневой области — конфликт");
            Check(KeyDefinitionEditor.FindConflict(project, "alpha", alpha, "alpha") is null,
                "то же имя того же keydef при редактировании не конфликт");
            Check(KeyDefinitionEditor.FindConflict(project, "новый", alpha, "alpha") is null,
                "свободное имя при редактировании не конфликт");
            Check(KeyDefinitionEditor.FindConflict(project, "edition") is null,
                "ключ вложенного keyscope не виден как корневой");
            Check(KeyDefinitionEditor.FindConflict(project, "edition", insertionParent: branch) is not null,
                "в области branch имя edition уже занято");
            Check(KeyDefinitionEditor.FindConflict(project, "alpha", insertionParent: branch) is not null,
                "родительская область учитывается при создании во вложенной");

            Check(KeyDefinitionEditor.RenameToken(topicref, "one", "black_key"), "выбранный токен найден и переименован");
            Check(topicref.GetAttribute("keys") == "black_key two",
                "остальные токены topicref и их порядок сохранены");
            Check(topicref.GetAttribute("href") == "topic.dita", "атрибуты topicref не затронуты");

            KeyDefinitionEditor.ApplyEdit(multi, mapPath, "beta", " мой   ключ ",
                KeyKind.Text, null, "Новый текст", "Новое описание");
            Check(multi.GetAttribute("keys") == "мой_ключ gamma",
                "нормализованное имя заменило только выбранный токен");
            Check(ReferenceEquals(multi, doc.Root.Descendants().Single(n => n.GetAttribute("id") == "multi")),
                "узел keydef не заменялся новым экземпляром");
            Check(multi.GetAttribute("id") == "multi", "id keydef сохранён");
            Check(multi.Descendants().Any(n => n.Name == "othermeta" && n.GetAttribute("content") == "keep"),
                "неизвестные метаданные keydef сохранены");
            Check(multi.FirstElement("topicmeta")!.FirstElement("shortdesc")!.InnerText == "Новое описание",
                "описание обновлено в существующем shortdesc");
            Check(multi.FirstElement("topicmeta")!.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Новый текст",
                "текст ключа обновлён в существующем keyword");

            KeyDefinitionEditor.ApplyEdit(alpha, mapPath, "alpha", "alpha",
                KeyKind.Text, null, "Текст", "Описание");
            Check(alpha.GetAttribute("id") == "alpha-id" && alpha.GetAttribute("product") == "p",
                "id и пользовательские атрибуты keydef сохранены");
            Check(alpha.GetAttribute("href") is null && alpha.GetAttribute("scope") is null && alpha.GetAttribute("format") is null,
                "атрибуты цели сняты при переходе на текстовый ключ");
            Check(alpha.FirstElement("topicmeta")!.FirstElement("linktext")?.InnerText == "Сохранить ссылку",
                "linktext сохранён");
            Check(alpha.Descendants().Any(n => n.Name == "othermeta" && n.GetAttribute("content") == "keep"),
                "othermeta сохранён после смены типа");
            Check(alpha.FirstElement("topicmeta")!.FirstElement("navtitle") is null,
                "navtitle прежнего типа удалён, а не продублирован");
            Check(alpha.FirstElement("topicmeta")!.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Текст",
                "новый keyword записан в существующий topicmeta");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` добавьте:

```csharp
    [Fact] public void KeyDefinitionEditorTests() => Run(CoreChecks.KeyDefinitionEditorTests);
```

- [ ] **Step 2: Убедиться, что тест падает.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyDefinitionEditorTests"
```

Expected: FAIL компиляции — `KeyDefinitionEditor` и `KeyOwner` ещё не существуют.

- [ ] **Step 3: Добавить область узла в `DitaProject.Keys.cs`.**

В `src/DitaStudio.Core/Project/DitaProject.Keys.cs` перед комментарием `// ------------------------------------------------- проекты-источники ключей` добавьте:

```csharp
    /// <summary>Имена keyscope от корня к узлу включительно — по первому имени с каждого уровня.</summary>
    public IReadOnlyList<string> KeyScopeChainOf(DitaNode node)
    {
        var names = new List<string>();
        for (var current = node; current is not null; current = current.Parent)
        {
            var scope = current.GetAttribute("keyscope");
            if (string.IsNullOrWhiteSpace(scope))
            {
                continue;
            }

            var first = scope!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first is not null)
            {
                names.Add(first);
            }
        }

        names.Reverse();
        return names;
    }
```

- [ ] **Step 4: Реализовать `KeyDefinitionEditor`.**

Создайте `src/DitaStudio.Core/Project/KeyDefinitionEditor.cs`:

```csharp
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Project;

/// <summary>Владелец одного имени в атрибуте keys карты текущего проекта.</summary>
public sealed record KeyOwner(DitaDocument Document, DitaNode Node, string Key);

/// <summary>Поиск определений, проверка коллизий и изменение keydef без пересоздания узла.</summary>
public static class KeyDefinitionEditor
{
    public static bool IsInProject(DitaProject project, string path)
    {
        var root = Path.GetFullPath(project.RootPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
        return !Path.IsPathRooted(relative)
               && relative != ".."
               && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Все узлы карт текущего проекта, в @keys которых есть точный токен.</summary>
    public static IReadOnlyList<KeyOwner> FindOwners(DitaProject project, string key)
    {
        var result = new List<KeyOwner>();
        foreach (var file in project.Maps.ToList())
        {
            var doc = project.TryGetDocument(file.FullPath);
            if (doc is null)
            {
                continue;
            }

            foreach (var node in doc.Root.DescendantsAndSelf())
            {
                if (node.Kind == NodeKind.Element
                    && KeyNames.Tokens(node.GetAttribute("keys")).Contains(key, StringComparer.Ordinal))
                {
                    result.Add(new KeyOwner(doc, node, key));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Первое видимое определение с таким именем. Для изменения передайте заменяемый узел и его
    /// прежнее имя (тот же keydef с тем же именем конфликтом не считается); для создания в
    /// конкретном месте — родителя будущего узла, чтобы учесть его keyscope и родительские области.
    /// </summary>
    public static KeyDefinition? FindConflict(DitaProject project, string normalizedName,
        DitaNode? replacingNode = null, string? replacingKey = null, DitaNode? insertionParent = null)
    {
        var location = replacingNode ?? insertionParent;
        IReadOnlyList<string> chain = location is null
            ? Array.Empty<string>()
            : project.KeyScopeChainOf(location);
        var existing = project.ResolveKey(normalizedName, chain);
        if (existing is not null && replacingNode is not null
            && ReferenceEquals(existing.Source, replacingNode)
            && string.Equals(existing.Key, replacingKey, StringComparison.Ordinal))
        {
            return null;
        }

        return existing;
    }

    /// <summary>Меняет только выбранный токен в @keys, не трогая остальные имена и атрибуты узла.</summary>
    public static bool RenameToken(DitaNode node, string oldKey, string newKey)
    {
        if (string.Equals(oldKey, newKey, StringComparison.Ordinal))
        {
            return false;
        }

        var keys = node.GetAttribute("keys");
        if (keys is null || !KeyNames.Tokens(keys).Contains(oldKey, StringComparer.Ordinal))
        {
            return false;
        }

        node.SetAttribute("keys", KeyNames.ReplaceToken(keys, oldKey, newKey));
        return true;
    }

    /// <summary>
    /// Применяет результат диалога к тому же keydef: имя меняет только свой токен, поля типа
    /// обновляют href/scope/format, navtitle/shortdesc/keyword — соответствующие листья topicmeta.
    /// keyscope, id, linktext, othermeta и прочие данные не удаляются.
    /// </summary>
    public static void ApplyEdit(DitaNode node, string mapPath, string oldKey, string newKey,
        KeyKind kind, string? href, string? text, string? description)
    {
        var normalized = KeyNames.Normalize(newKey);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Имя ключа пустое после нормализации.", nameof(newKey));
        }

        RenameToken(node, oldKey, normalized);
        var desired = KeyDefinition.CreateKeydef(kind, normalized, href, text, mapPath, description);
        foreach (var attribute in new[] { "href", "scope", "format" })
        {
            node.SetAttribute(attribute, desired.GetAttribute(attribute));
        }

        MergeTopicMeta(node, desired.FirstElement("topicmeta"));
    }

    private static void MergeTopicMeta(DitaNode node, DitaNode? desired)
    {
        var meta = node.FirstElement("topicmeta");
        if (meta is null)
        {
            if (desired is null)
            {
                return;
            }

            meta = DitaNode.Element("topicmeta");
            node.Insert(0, meta);
        }

        MergeLeaf(meta, desired, "navtitle");
        MergeLeaf(meta, desired, "shortdesc");
        MergeKeyword(meta, desired);
        if (meta.Children.Count == 0 && meta.Attributes.Count == 0)
        {
            meta.RemoveSelf();
        }
    }

    private static void MergeLeaf(DitaNode meta, DitaNode? desired, string name)
    {
        var target = meta.FirstElement(name);
        var source = desired?.FirstElement(name);
        if (source is null)
        {
            target?.RemoveSelf();
            return;
        }

        if (target is null)
        {
            target = DitaNode.Element(name);
            meta.Add(target);
        }

        target.SetText(source.InnerText.Trim());
    }

    private static void MergeKeyword(DitaNode meta, DitaNode? desired)
    {
        var keywords = meta.FirstElement("keywords");
        var target = keywords?.FirstElement("keyword");
        var source = desired?.FirstElement("keywords")?.FirstElement("keyword");
        if (source is null)
        {
            target?.RemoveSelf();
            if (keywords is { Children.Count: 0, Attributes.Count: 0 })
            {
                keywords.RemoveSelf();
            }

            return;
        }

        if (keywords is null)
        {
            keywords = DitaNode.Element("keywords");
            meta.Add(keywords);
        }

        if (target is null)
        {
            target = DitaNode.Element("keyword");
            keywords.Add(target);
        }

        target.SetText(source.InnerText);
    }
}
```

Проверьте, что `using System.Collections.Generic` не нужен (проект использует implicit usings); `DitaNode`, `DitaDocument`, `NodeKind`, `KeyKind` доступны в пространстве `DitaStudio.Core.Project`/`Model`.

- [ ] **Step 5: Прогнать тест до зелёного.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyDefinitionEditorTests"
```

Expected: PASS.

- [ ] **Step 6: Закоммитить.**

```pwsh
git add src/DitaStudio.Core/Project/DitaProject.Keys.cs src/DitaStudio.Core/Project/KeyDefinitionEditor.cs tests/DitaStudio.Tests/KeyDefinitionEditorChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(keys): править keydef на месте и проверять коллизии области"
```

---

### Task 3: Нормализованное создание/изменение в диалоге и `MapViewModel`

**Files:**
- Modify: `src/DitaStudio.Desktop/Services/KeyDialogForm.cs` (`TryBuild`, строки 169–236)
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs` (`AddKeydef`, `EditKeydefAsync`, строки 18–104)
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx` (подсказка `Key_NameHint`)
- Modify: `src/DitaStudio.Core/Resources/Strings.resx` (подсказка `Key_NameHint`)
- Modify: `tests/DitaStudio.Desktop.Tests/KeyDialogFormTests.cs`

**Interfaces:**
- Consumes: `KeyNames.Normalize` из Task 1; `KeyDefinitionEditor.FindConflict/ApplyEdit` из Task 2; существующие `KeyCreateResult`, `IDialogService.CreateKeyAsync`, `_ui.Dialogs.MessageAsync`, `_documents`, `pane.PushUndo`, `AfterMapEdit`.
- Produces: `KeyCreateResult.Keys` всегда одно нормализованное имя; `MapViewModel.DeleteKeyAsync` здесь ещё не добавляется; `KeyDialogForm.TryBuild` для существующего keydef вызывает `ApplyEdit` через `MapViewModel.EditKeydefAsync`.

- [ ] **Step 1: Добавить падающие headless-проверки формы.**

В `tests/DitaStudio.Desktop.Tests/KeyDialogFormTests.cs` добавьте:

```csharp
    [AvaloniaFact]
    public void Name_NormalizesWhitespaceToOneName_AndShowsCollision()
    {
        var project = new DitaProject(_root);
        project.Scan();

        var form = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(form.Root, "KeyNameBox").Text = "  Мой   ключ  ";
        form.SelectKind(KeyKind.Text);
        Named<TextBox>(form.Root, "KeyValueBox").Text = "Значение";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("Мой_ключ", result!.Keys);
        Assert.Equal("Мой_ключ", Named<TextBox>(form.Root, "KeyNameBox").Text);

        var collision = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(collision.Root, "KeyNameBox").Text = "  topic  ";
        collision.SelectKind(KeyKind.Text);
        Named<TextBox>(collision.Root, "KeyValueBox").Text = "Значение";
        Assert.False(collision.TryBuild(out var blocked));
        Assert.Null(blocked);
        Assert.True(collision.Error.IsVisible);
        Assert.Contains("topic", collision.Error.Text);

        var empty = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(empty.Root, "KeyNameBox").Text = " \t ";
        Assert.False(empty.TryBuild(out _));
        Assert.True(empty.Error.IsVisible);
    }

    [AvaloniaFact]
    public void ExistingKey_MayKeepItsNormalizedName()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var existing = project.ResolveKey("topic")!;
        var form = new KeyDialogForm(project, existing, (_, _, _) => Task.FromResult<string?>(null));

        Named<TextBox>(form.Root, "KeyNameBox").Text = "  topic  ";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("topic", result!.Keys);
        Assert.Equal("topic.dita", result.Href);
    }
```

- [ ] **Step 2: Убедиться, что тест падает.**

Run:

```pwsh
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeyDialogFormTests"
```

Expected: FAIL — `result.Keys` пока равно `"Мой   ключ"` (пробелы не нормализованы); поле всё ещё допускает несколько имён.

- [ ] **Step 3: Исправить `KeyDialogForm.TryBuild`.**

Замените начало и создание результата в `src/DitaStudio.Desktop/Services/KeyDialogForm.cs` на:

```csharp
    public bool TryBuild(out KeyCreateResult? result)
    {
        var keys = KeyNames.Normalize(NameBox.Text);
        NameBox.Text = keys;
        Error.IsVisible = false;
        if (keys.Length == 0)
        {
            Error.Text = Loc.T("Key_NameRequired");
            Error.IsVisible = true;
            result = null;
            return false;
        }

        var conflict = KeyDefinitionEditor.FindConflict(_project, keys, _existing?.Source, _existing?.Key);
        if (conflict is not null)
        {
            Error.Text = Loc.T(_existing is null ? "Key_AlreadyExists" : "Key_NameTaken", keys);
            Error.IsVisible = true;
            result = null;
            return false;
        }

        var keyKind = (Kind.SelectedItem as KindChoice)?.Value ?? KeyKind.Text;
```

Остальную часть валидации `keyKind`/`href`/`value` сохраните; последняя строка должна быть:

```csharp
        result = new KeyCreateResult(keys, keyKind, href, value, DescriptionBox.Text?.Trim());
        return true;
    }
```

Удалите старые строки с `Split(' ', ...)` и `firstName`; поле больше не разделяет ввод.

- [ ] **Step 4: Исправить создание и изменение в `MapViewModel.Keys.cs`.**

В `AddKeydef` после `pane.CommitPendingEdits();` вычислите место вставки и проверьте конфликт **до** `PushUndo` и `keydef`:

```csharp
        var target = SelectedNode?.Item.Node ?? pane.Document.Root;
        var insertionParent = IsMapRoot(target, pane) ? target : target.Parent ?? target;
        if (KeyDefinitionEditor.FindConflict(project, result.Keys, insertionParent: insertionParent) is not null)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_DialogTitle"), Loc.T("Key_AlreadyExists", result.Keys));
            return;
        }

        pane.PushUndo(Loc.T("Msg_AddKey"));
```

Итоговый порядок в `AddKeydef`: `CommitPendingEdits` → вычисление `target` и
`insertionParent` → `FindConflict` → `BuildKeydef` → `PushUndo` → вставка. Используйте уже
вычисленный `target` (удалите повторное объявление):

```csharp
        if (IsMapRoot(target, pane))
        {
            target.Add(keydef);
        }
        else
        {
            target.Parent?.Insert(target.IndexInParent + 1, keydef);
        }
```

В `EditKeydefAsync` после `pane.CommitPendingEdits();` и до `pane.PushUndo(...)` добавьте повторную проверку (защищает от изменения модели между диалогом и применением):

```csharp
        if (KeyDefinitionEditor.FindConflict(project, result.Keys, key.Source, key.Key) is not null)
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Key_EditTitle"), Loc.T("Key_NameTaken", result.Keys));
            return;
        }

        pane.PushUndo(Loc.T("Msg_EditKey"));
```

Замените блок `var replacement = ...; ... parent.Insert(index, replacement);` на:

```csharp
        KeyDefinitionEditor.ApplyEdit(key.Source, key.SourceMap, key.Key, result.Keys,
            result.Kind, result.Href, result.Text, result.Description);
```

`AfterMapEdit(pane); project.RebuildKeySpace(); _workspace.NotifyKeysChanged();` и сообщение `Msg_Key0Updated` оставьте. Для не-`keydef` сохраните существующую ветку с `Msg_KeyNotAKeydef`.

- [ ] **Step 5: Обновить подсказку имени в обоих `.resx`.**

В `src/DitaStudio.Core/Resources/Strings.ru.resx` замените значение `Key_NameHint` на `Одно имя; пробелы заменяются на «_»`, в `Strings.resx` — на `One name; whitespace becomes “_”`. Старую фразу «Одно имя или несколько через пробел» / `One name, or several separated by spaces` больше не оставляйте.

- [ ] **Step 6: Прогнать desktop-тест формы и core-тесты ключей.**

Run:

```pwsh
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeyDialogFormTests"
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyNamesTests|FullyQualifiedName~CoreTests.KeyDefinitionEditorTests"
```

Expected: PASS. (Во втором фильтре xUnit понимает `|` как OR; если ваша оболочка его съедает — запустите дважды с одним `~`.)

- [ ] **Step 7: Закоммитить.**

```pwsh
git add src/DitaStudio.Desktop/Services/KeyDialogForm.cs src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs src/DitaStudio.Core/Resources/Strings.ru.resx src/DitaStudio.Core/Resources/Strings.resx tests/DitaStudio.Desktop.Tests/KeyDialogFormTests.cs
git commit -m "feat(keys): нормализовать имя в диалоге и сохранять keydef при правке"
```

---

### Task 4: Подсчёт `keyref`/`conkeyref` с областями и несохранёнными документами

**Files:**
- Create: `src/DitaStudio.Core/Project/KeyReferenceCounter.cs`
- Create: `tests/DitaStudio.Tests/KeyReferenceCounterChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` (рядом с `KeyDefinitionEditorTests`)

**Interfaces:**
- Consumes: `DitaProject.Files`, `TryGetDocument`, `Maps`, `ResolveKey(string, IReadOnlyList<string>?)`; `MapTree.Build(project, mapPath)` и `MapItem.TargetPath`/`KeyScopeChain`/`IsMapRef`/`IsResourceOnly`; `DitaNode.GetAttribute`; `KeyDefinition` из `project.Keys`.
- Produces:
  - `public sealed record KeyUsage(int KeyRefCount, int ConKeyRefCount) { public int Total => KeyRefCount + ConKeyRefCount; }`
  - `public static KeyUsage KeyReferenceCounter.Count(DitaProject project, KeyDefinition definition)`

- [ ] **Step 1: Написать падающие проверки ядра.**

Создайте `tests/DitaStudio.Tests/KeyReferenceCounterChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyReferenceCounterTests()
    {
        Section("Ключи: подсчёт keyref/conkeyref с keyscope и несохранёнными правками");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            File.WriteAllText(Path.Combine(root, "root.dita"),
                "<concept id=\"r\"><title>R</title><conbody><p><keyword keyref=\"edition\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "root2.dita"),
                "<concept id=\"r2\"><title>R2</title><conbody><p conkeyref=\"edition/body\"/></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "plain.dita"),
                "<concept id=\"p\"><title>P</title><conbody><p><keyword keyref=\"edition\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "branch.dita"),
                "<concept id=\"b\"><title>B</title><conbody><p><keyword keyref=\"edition\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "map.ditamap"), """
                <map><title>Области</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Корень</keyword></keywords></topicmeta></keydef>
                <topicref href="root.dita"/>
                <topicref href="root2.dita"/>
                <topicref href="plain.dita"/>
                <topicref keyscope="branch" href="branch.dita">
                  <keydef keys="edition"><topicmeta><keywords><keyword>Ветка</keyword></keywords></topicmeta></keydef>
                </topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var rootDefinition = project.Keys["edition"];
            var rootUsage = KeyReferenceCounter.Count(project, rootDefinition);
            Check(rootUsage.KeyRefCount == 2, $"корневой keyref найден в root.dita и plain.dita: {rootUsage.KeyRefCount}");
            Check(rootUsage.ConKeyRefCount == 1, $"корневой conkeyref найден в root2.dita: {rootUsage.ConKeyRefCount}");
            Check(rootUsage.Total == 3, $"всего ссылок на корневое определение: {rootUsage.Total}");

            var branchDefinition = project.ResolveKey("branch.edition")!;
            var branchUsage = KeyReferenceCounter.Count(project, branchDefinition);
            Check(branchUsage.KeyRefCount == 1 && branchUsage.ConKeyRefCount == 0,
                $"ссылка в branch.dita разрешается в ключ ветки: {branchUsage.KeyRefCount}/{branchUsage.ConKeyRefCount}");

            // Несохранённая правка: документ уже в кэше проекта, файл на диске не меняем.
            var plain = project.TryGetDocument(Path.Combine(root, "plain.dita"))!;
            var body = plain.Root.FirstElement("conbody")!;
            var added = DitaNode.Element("p");
            var keyword = DitaNode.Element("keyword");
            keyword.SetAttribute("keyref", "edition");
            added.Add(keyword);
            body.Add(added);
            var after = KeyReferenceCounter.Count(project, rootDefinition);
            Check(after.KeyRefCount == 3 && after.Total == 4,
                $"несохранённая ссылка учтена без записи файла: {after.KeyRefCount}/{after.Total}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` добавьте:

```csharp
    [Fact] public void KeyReferenceCounterTests() => Run(CoreChecks.KeyReferenceCounterTests);
```

- [ ] **Step 2: Убедиться, что тест падает.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyReferenceCounterTests"
```

Expected: FAIL компиляции — `KeyReferenceCounter`/`KeyUsage` ещё не существуют.

- [ ] **Step 3: Реализовать счётчик.**

Создайте `src/DitaStudio.Core/Project/KeyReferenceCounter.cs`:

```csharp
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Project;

/// <summary>Ссылки, разрешающиеся в конкретное определение ключа.</summary>
public sealed record KeyUsage(int KeyRefCount, int ConKeyRefCount)
{
    public int Total => KeyRefCount + ConKeyRefCount;
}

public static class KeyReferenceCounter
{
    /// <summary>
    /// Считает по одному разу каждое свойство keyref/conkeyref, если хотя бы в одной области
    /// карты оно разрешается в <paramref name="definition"/>. Документы берутся из кэша
    /// проекта, поэтому несохранённые правки открытых вкладок уже учтены.
    /// </summary>
    public static KeyUsage Count(DitaProject project, KeyDefinition definition)
    {
        var contexts = BuildContexts(project);
        var keyrefs = 0;
        var conkeyrefs = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in project.Files)
        {
            var full = Path.GetFullPath(file.FullPath);
            if (!seen.Add(full))
            {
                continue;
            }

            var document = project.TryGetDocument(full);
            if (document is null)
            {
                continue;
            }

            var chains = contexts.TryGetValue(full, out var found) && found.Count > 0
                ? found
                : new List<IReadOnlyList<string>> { Array.Empty<string>() };
            foreach (var node in document.Root.DescendantsAndSelf())
            {
                if (node.Kind != NodeKind.Element)
                {
                    continue;
                }

                if (References(project, node.GetAttribute("keyref"), definition, chains))
                {
                    keyrefs++;
                }

                if (References(project, node.GetAttribute("conkeyref"), definition, chains))
                {
                    conkeyrefs++;
                }
            }
        }

        return new KeyUsage(keyrefs, conkeyrefs);
    }

    private static bool References(DitaProject project, string? value, KeyDefinition definition,
        IReadOnlyList<IReadOnlyList<string>> chains)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var key = value!.Split('/', 2)[0].Trim();
        if (key.Length == 0)
        {
            return false;
        }

        foreach (var chain in chains)
        {
            if (ReferenceEquals(project.ResolveKey(key, chain), definition))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, List<IReadOnlyList<string>>> BuildContexts(DitaProject project)
    {
        var result = new Dictionary<string, List<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in project.Maps.ToList())
        {
            var tree = MapTree.Build(project, map.FullPath);
            foreach (var item in tree.Items)
            {
                if (item.TargetPath is null || item.IsMapRef || item.IsResourceOnly)
                {
                    continue;
                }

                var path = Path.GetFullPath(item.TargetPath);
                if (!result.TryGetValue(path, out var chains))
                {
                    result[path] = chains = new List<IReadOnlyList<string>>();
                }

                if (!chains.Any(chain => chain.SequenceEqual(item.KeyScopeChain, StringComparer.Ordinal)))
                {
                    chains.Add(item.KeyScopeChain);
                }
            }
        }

        return result;
    }
}
```

- [ ] **Step 4: Прогнать тест до зелёного.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyReferenceCounterTests"
```

Expected: PASS.

- [ ] **Step 5: Закоммитить.**

```pwsh
git add src/DitaStudio.Core/Project/KeyReferenceCounter.cs tests/DitaStudio.Tests/KeyReferenceCounterChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(keys): считать keyref и conkeyref с учётом keyscope"
```

---

### Task 5: Чистое удаление токена из всех карт текущего проекта

**Files:**
- Create: `src/DitaStudio.Core/Project/KeyDeletion.cs`
- Create: `tests/DitaStudio.Tests/KeyDeletionChecks.cs`
- Modify: `tests/DitaStudio.Tests/CoreTests.cs` (рядом с `KeyReferenceCounterTests`)

**Interfaces:**
- Consumes: `KeyDefinitionEditor.FindOwners/IsInProject` из Task 2; `KeyNames.RemoveToken/Tokens` из Task 1; `DitaDocument.Root`, `DitaNode.RemoveSelf/RemoveAttribute/SetAttribute/Ancestors`.
- Produces:
  - `public sealed record KeyDeletionPlan(string Key, IReadOnlyList<KeyOwner> Owners)`
  - `public sealed record KeyDeletionResult(IReadOnlyList<DitaDocument> ChangedDocuments, int RemovedTokens, int RemovedDefinitions)`
  - `public static KeyDeletionPlan KeyDeletion.Plan(DitaProject project, string key)`
  - `public static KeyDeletionResult KeyDeletion.Apply(KeyDeletionPlan plan)`

- [ ] **Step 1: Написать падающие проверки ядра.**

Создайте `tests/DitaStudio.Tests/KeyDeletionChecks.cs`:

```csharp
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyDeletionTests()
    {
        Section("Ключи: удаление имени из всех карт текущего проекта");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        var mainRoot = Path.Combine(root, "Main");
        var sharedRoot = Path.Combine(root, "Shared");
        Directory.CreateDirectory(mainRoot);
        Directory.CreateDirectory(sharedRoot);

        try
        {
            var map1 = Path.Combine(mainRoot, "one.ditamap");
            var map2 = Path.Combine(mainRoot, "two.ditamap");
            var sharedMap = Path.Combine(sharedRoot, "shared.ditamap");
            File.WriteAllText(sharedMap, """
                <map><title>Источник</title><keydef keys="shared" href="topic.dita"/></map>
                """);
            File.WriteAllText(Path.Combine(sharedRoot, "topic.dita"),
                "<concept id=\"s\"><title>S</title><conbody><p>Общее</p></conbody></concept>");
            File.WriteAllText(map1, """
                <map><title>Один</title>
                <keydef keys="shared other" id="multi" keyscope="inner" href="topic.dita">
                  <topicmeta><navtitle>Заголовок</navtitle><linktext>Текст ссылки</linktext></topicmeta>
                </keydef>
                <topicref keys="keep shared" href="topic.dita" outputclass="row">
                  <topicmeta><shortdesc>Строка карты</shortdesc></topicmeta>
                </topicref>
                <keydef keys="shared"><topicmeta><keywords><keyword>Удалить</keyword></keywords></topicmeta></keydef>
                <keydef keys="sharedly"><topicmeta><linktext>Не тот ключ</linktext></topicmeta></keydef>
                <topicref keys="shared" href="topic.dita" id="solo">
                  <topicmeta><linktext>Одинокий topicref</linktext></topicmeta>
                </topicref>
                </map>
                """);
            File.WriteAllText(map2, """
                <map><title>Два</title><keydef keys="shared extra" href="topic.dita"/></map>
                """);
            var topicPath = Path.Combine(mainRoot, "topic.dita");
            var topicText = """
                <concept id="t"><title>Т</title><conbody><p><keyword keyref="shared"/><ph conkeyref="shared/body"/></p></conbody></concept>
                """;
            File.WriteAllText(topicPath, topicText);

            var project = new DitaProject(mainRoot);
            project.Scan();
            project.AddReferencedProject(sharedRoot);

            var plan = KeyDeletion.Plan(project, "shared");
            Check(plan.Owners.Count == 5, $"в текущем проекте найдено пять узлов-владельцев: {plan.Owners.Count}");
            Check(plan.Owners.All(owner => !string.Equals(owner.Document.FilePath, sharedMap, StringComparison.OrdinalIgnoreCase)),
                "определение подключённого проекта в план не входит");
            var map1Doc = project.TryGetDocument(map1)!;
            Check(map1Doc.Root.Descendants().First(n => n.GetAttribute("id") == "multi").GetAttribute("keys") == "shared other",
                "Plan не меняет документ");
            var sharedBefore = File.ReadAllText(sharedMap);

            var result = KeyDeletion.Apply(plan);
            Check(result.ChangedDocuments.Count == 2, $"изменены обе карты текущего проекта: {result.ChangedDocuments.Count}");
            Check(result.RemovedTokens == 5, $"удалено пять вхождений токена: {result.RemovedTokens}");
            Check(result.RemovedDefinitions == 1, $"удалён один опустевший keydef: {result.RemovedDefinitions}");

            var multi = map1Doc.Root.Descendants().First(n => n.GetAttribute("id") == "multi");
            Check(multi.GetAttribute("keys") == "other", "у многоимённого keydef остался только other");
            Check(multi.GetAttribute("href") == "topic.dita" && multi.GetAttribute("keyscope") == "inner",
                "href и keyscope keydef сохранены");
            Check(multi.FirstElement("topicmeta")?.FirstElement("navtitle")?.InnerText == "Заголовок"
                  && multi.FirstElement("topicmeta")?.FirstElement("linktext")?.InnerText == "Текст ссылки",
                "метаданные keydef сохранены");

            var row = map1Doc.Root.Descendants().First(n => n.Name == "topicref" && n.GetAttribute("outputclass") == "row");
            Check(row.GetAttribute("keys") == "keep" && row.GetAttribute("href") == "topic.dita",
                "у topicref сохранены узел, href и оставшийся токен");
            Check(row.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Строка карты",
                "topicmeta topicref сохранён");

            var solo = map1Doc.Root.Descendants().First(n => n.GetAttribute("id") == "solo");
            Check(solo.GetAttribute("keys") is null && solo.GetAttribute("href") == "topic.dita",
                "у не-keydef с последним именем удалён только атрибут keys, узел остался");
            Check(solo.FirstElement("topicmeta")?.FirstElement("linktext")?.InnerText == "Одинокий topicref",
                "метаданные не-keydef сохранены");
            Check(map1Doc.Root.Descendants().Any(n => n.Name == "keydef" && n.GetAttribute("keys") == "sharedly"),
                "похожее имя sharedly не задето");
            Check(!map1Doc.Root.Descendants().Any(n => n.Name == "keydef" && n.GetAttribute("keys") is null),
                "опустевший keydef удалён целиком");

            var map2Doc = project.TryGetDocument(map2)!;
            Check(map2Doc.Root.FirstElement("keydef")?.GetAttribute("keys") == "extra",
                "во второй карте осталось extra");
            Check(File.ReadAllText(topicPath) == topicText,
                "ссылки keyref/conkeyref в топике не переписаны");
            Check(File.ReadAllText(sharedMap) == sharedBefore,
                "карта подключённого проекта не изменена");

            var again = KeyDeletion.Apply(plan);
            Check(again.ChangedDocuments.Count == 0 && again.RemovedTokens == 0 && again.RemovedDefinitions == 0,
                "повторное применение того же плана — no-op");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
```

В `tests/DitaStudio.Tests/CoreTests.cs` добавьте:

```csharp
    [Fact] public void KeyDeletionTests() => Run(CoreChecks.KeyDeletionTests);
```

- [ ] **Step 2: Убедиться, что тест падает.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyDeletionTests"
```

Expected: FAIL компиляции — `KeyDeletion` ещё не существует.

- [ ] **Step 3: Реализовать удаление.**

Создайте `src/DitaStudio.Core/Project/KeyDeletion.cs`:

```csharp
using DitaStudio.Core.Model;

namespace DitaStudio.Core.Project;

/// <summary>Снимок владельцев имени до подтверждения пользователя.</summary>
public sealed record KeyDeletionPlan(string Key, IReadOnlyList<KeyOwner> Owners);

/// <summary>Изменённые документы и счётчики для сообщения/отмены.</summary>
public sealed record KeyDeletionResult(
    IReadOnlyList<DitaDocument> ChangedDocuments, int RemovedTokens, int RemovedDefinitions);

/// <summary>Удаляет имя ключа из всех карт текущего проекта, не трогая ссылки.</summary>
public static class KeyDeletion
{
    public static KeyDeletionPlan Plan(DitaProject project, string key) =>
        new(key, KeyDefinitionEditor.FindOwners(project, key));

    public static KeyDeletionResult Apply(KeyDeletionPlan plan)
    {
        var changed = new List<DitaDocument>();
        var removedTokens = 0;
        var removedDefinitions = 0;
        foreach (var group in plan.Owners.GroupBy(owner => owner.Document))
        {
            var any = false;
            // Сначала вложенные узлы: если удаляется опустевший keydef, его потомки уже обработаны.
            foreach (var owner in group.OrderByDescending(owner => owner.Node.Ancestors().Count()).ToList())
            {
                var node = owner.Node;
                if (node.Parent is null)
                {
                    continue;
                }

                var keys = node.GetAttribute("keys");
                if (keys is null || !KeyNames.Tokens(keys).Contains(plan.Key, StringComparer.Ordinal))
                {
                    continue;
                }

                var remaining = KeyNames.RemoveToken(keys, plan.Key);
                removedTokens++;
                any = true;
                if (remaining is not null)
                {
                    node.SetAttribute("keys", remaining);
                }
                else if (node.Name == "keydef")
                {
                    node.RemoveSelf();
                    removedDefinitions++;
                }
                else
                {
                    node.RemoveAttribute("keys");
                }
            }

            if (any)
            {
                changed.Add(group.Key);
            }
        }

        return new KeyDeletionResult(changed, removedTokens, removedDefinitions);
    }
}
```

- [ ] **Step 4: Прогнать тест до зелёного.**

Run:

```pwsh
dotnet test tests\DitaStudio.Tests --filter "FullyQualifiedName~CoreTests.KeyDeletionTests"
```

Expected: PASS.

- [ ] **Step 5: Закоммитить.**

```pwsh
git add src/DitaStudio.Core/Project/KeyDeletion.cs tests/DitaStudio.Tests/KeyDeletionChecks.cs tests/DitaStudio.Tests/CoreTests.cs
git commit -m "feat(keys): удалять имя из карт проекта без потери узлов и метаданных"
```

---

### Task 6: Команда удаления во вкладке «Ключи», подтверждение, undo и headless-проверки

**Files:**
- Modify: `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs` (добавить `DeleteKeyAsync` после `BuildKeydef`)
- Modify: `src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs` (после `EditKey`, строки 267–275)
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml` (вкладка «Ключи», строки 589–619)
- Modify: `src/DitaStudio.Desktop/MainWindow.axaml.cs` (после `OnKeyDoubleTapped`, строка 369)
- Modify: `src/DitaStudio.Core/Resources/Strings.ru.resx` и `src/DitaStudio.Core/Resources/Strings.resx` (новые строки рядом с `Msg_KeyNotAKeydef`)
- Create: `tests/DitaStudio.Desktop.Tests/KeyDeletionTests.cs`

**Interfaces:**
- Consumes: `KeyDeletion.Plan/Apply` и `KeyDeletionResult` из Task 5; `KeyUsage`/`KeyReferenceCounter.Count` из Task 4; `KeyDefinitionEditor.IsInProject` из Task 2; `IDocumentHost.Panes`, `IDocumentView.PushUndo/ReloadViews/Document`, `IWorkspace.NotifyKeysChanged`, `IShellState.StatusText`, `IDialogService.ConfirmAsync/MessageAsync`, `MapViewModel.RebuildTree`.
- Produces:
  - `public async Task MapViewModel.DeleteKeyAsync(KeyDefinition key)`
  - `[RelayCommand] private async Task ProjectViewModel.DeleteKey()`
  - `ProjectPanel.DeleteKeyCommand`
  - кнопка `DeleteKeyButton`, пункт меню `DeleteKeyMenuItem`, обработчик `KeysGrid.KeyDown` для Delete.

- [ ] **Step 1: Написать падающие headless-тесты удаления.**

Создайте `tests/DitaStudio.Desktop.Tests/KeyDeletionTests.cs`:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DitaStudio.Core.Project;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class KeyDeletionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioKeyDelete", Guid.NewGuid().ToString("N"));
    private readonly string _main;
    private readonly string _shared;
    private readonly string _map1;
    private readonly string _map2;
    private readonly string? _recentBackup;
    private readonly string _recentPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DitaStudio", "recent-projects.txt");

    public KeyDeletionTests()
    {
        _recentBackup = File.Exists(_recentPath) ? File.ReadAllText(_recentPath) : null;
        _main = Path.Combine(_root, "Main");
        _shared = Path.Combine(_root, "Shared");
        Directory.CreateDirectory(_main);
        Directory.CreateDirectory(_shared);
        _map1 = Path.Combine(_main, "one.ditamap");
        _map2 = Path.Combine(_main, "two.ditamap");
        File.WriteAllText(_map1, """
            <map><title>Один</title>
            <keydef keys="shared other" href="topic.dita">
              <topicmeta><shortdesc>Описание</shortdesc></topicmeta>
            </keydef>
            <topicref keys="shared nav" href="topic.dita"/>
            </map>
            """);
        File.WriteAllText(_map2, """
            <map><title>Два</title><keydef keys="shared"/></map>
            """);
        File.WriteAllText(Path.Combine(_main, "topic.dita"),
            "<concept id=\"topic\"><title>Тема</title><conbody><p><keyword keyref=\"shared\"/> и <ph conkeyref=\"shared/body\"/></p></conbody></concept>");
        File.WriteAllText(Path.Combine(_shared, "shared.ditamap"), """
            <map><title>Общий</title>
            <keydef keys="shared" href="shared-topic.dita">
              <topicmeta><keywords><keyword>Общее</keyword></keywords></topicmeta>
            </keydef>
            </map>
            """);
        File.WriteAllText(Path.Combine(_shared, "shared-topic.dita"),
            "<concept id=\"s\"><title>S</title><conbody><p>Общее</p></conbody></concept>");
    }

    public void Dispose()
    {
        try
        {
            if (_recentBackup is null) File.Delete(_recentPath);
            else File.WriteAllText(_recentPath, _recentBackup);
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // временные файлы удалятся системой
        }
    }

    private async Task<(MainWindow Window, MainViewModel Vm)> OpenAsync()
    {
        var window = new MainWindow();
        window.Show();
        await window.ViewModel.ProjectPanel.LoadProjectAsync(_main);
        Dispatcher.UIThread.RunJobs();
        return (window, window.ViewModel);
    }

    private static void ClickFirst(Window window, string buttonText)
    {
        var dialog = Assert.Single(window.OwnedWindows);
        dialog.GetLogicalDescendants().OfType<Button>()
            .First(button => button.Content as string == buttonText)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task DeleteKey_RemovesFromAllMaps_ShowsCount_KeepsTopicrefAndUndoesOpenMap()
    {
        var (window, vm) = await OpenAsync();
        vm.OpenDocument!( _map1 );
        Dispatcher.UIThread.RunJobs();
        var pane = vm.Documents.Panes[Path.GetFullPath(_map1)];
        var shared = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");
        vm.ProjectPanel.SelectedKey = shared;

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var confirm = Assert.Single(window.OwnedWindows);
        Assert.Contains(confirm.GetLogicalDescendants().OfType<TextBlock>(),
            block => (block.Text ?? string.Empty).Contains("2", StringComparison.Ordinal));
        ClickFirst(window, "Да");
        await deleting;

        Assert.DoesNotContain(vm.ProjectPanel.Keys, key => key.Key == "shared");
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "other");
        Assert.Contains(vm.ProjectPanel.Keys, key => key.Key == "nav");
        Assert.True(pane.Document.IsDirty);
        Assert.Contains("shared other", File.ReadAllText(_map1));
        var keydef = pane.Document.Root.Descendants().Single(n => n.Name == "keydef");
        Assert.Equal("other", keydef.GetAttribute("keys"));
        Assert.Equal("Описание", keydef.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText);
        var row = pane.Document.Root.Descendants().Single(n => n.Name == "topicref");
        Assert.Equal("nav", row.GetAttribute("keys"));
        Assert.Equal("topic.dita", row.GetAttribute("href"));
        Assert.DoesNotContain("shared", File.ReadAllText(_map2));
        var topicText = File.ReadAllText(Path.Combine(_main, "topic.dita"));
        Assert.Contains("keyref=\"shared\"", topicText);
        Assert.Contains("conkeyref=\"shared/body\"", topicText);
        Assert.Contains("удалён", vm.StatusText, StringComparison.OrdinalIgnoreCase);

        pane.PerformUndo();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("shared other", pane.Document.ToXmlString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteKey_ReportsRemainingSource_AndDoesNotEditConnectedProject()
    {
        var (window, vm) = await OpenAsync();
        vm.Project!.AddReferencedProject(_shared);
        vm.ProjectPanel.RefreshKeysList();
        var sharedFile = Path.Combine(_shared, "shared.ditamap");
        var sharedBefore = File.ReadAllText(sharedFile);
        vm.ProjectPanel.SelectedKey = vm.ProjectPanel.Keys.Single(key => key.Key == "shared");

        var deleting = vm.ProjectPanel.DeleteKeyCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        ClickFirst(window, "Да");
        await deleting;

        Assert.Equal(sharedBefore, File.ReadAllText(sharedFile));
        Assert.Contains(sharedFile, vm.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Общее", vm.Project.ResolveKey("shared")?.KeyText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeleteConnectedKey_ShowsWhereItIsDefined_AndChangesNothing()
    {
        var (window, vm) = await OpenAsync();
        var connectedProject = new DitaProject(_shared);
        connectedProject.Scan();
        var connected = connectedProject.Keys["shared"];
        var mapBefore = File.ReadAllText(_map1);

        var deleting = vm.Map.DeleteKeyAsync(connected);
        Dispatcher.UIThread.RunJobs();
        var message = Assert.Single(window.OwnedWindows);
        Assert.Contains(message.GetLogicalDescendants().OfType<TextBlock>(),
            block => (block.Text ?? string.Empty).Contains(Path.Combine(_shared, "shared.ditamap")));
        ClickFirst(window, "ОК");
        await deleting;

        Assert.Equal(mapBefore, File.ReadAllText(_map1));
        window.Close();
    }
}
```

Если в вашей сборке у окна подтверждения текст кнопки отличается от `"Да"`/`"ОК"`, используйте тот же `Loc.T`-ключ, что и существующие тесты `MainWindowTests` (они уже нажимают «Да» и «ОК»).

- [ ] **Step 2: Убедиться, что тест падает.**

Run:

```pwsh
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeyDeletionTests"
```

Expected: FAIL компиляции — `DeleteKeyCommand` и `MapViewModel.DeleteKeyAsync` ещё не существуют.

- [ ] **Step 3: Добавить команду в `ProjectViewModel`.**

После `EditKey` в `src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs` добавьте:

```csharp
    /// <summary>«Удалить ключ» со вкладки «Ключи»: подтверждение, все карты проекта, undo открытых карт.</summary>
    [RelayCommand]
    private async Task DeleteKey()
    {
        if (SelectedKey is { } key)
        {
            await _map.DeleteKeyAsync(key);
        }
    }
```

`SelectedKey` очистится сам при `NotifyKeysChanged` → `RefreshKeysList`.

- [ ] **Step 4: Реализовать `MapViewModel.DeleteKeyAsync`.**

В конец `src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs` добавьте:

```csharp
    /// <summary>
    /// Удаляет выбранное имя из всех карт текущего проекта. Подключённые источники не правятся;
    /// ссылки не переписываются. Открытые карты получают шаг отмены и остаются несохранёнными,
    /// закрытые пишутся сразу. Индекс ключей перечитывается без сохранения.
    /// </summary>
    public async Task DeleteKeyAsync(KeyDefinition key)
    {
        var project = _workspace.Project;
        if (project is null)
        {
            return;
        }

        if (!KeyDefinitionEditor.IsInProject(project, key.SourceMap))
        {
            await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"),
                Loc.T("Msg_KeyDefinedInConnectedProject", key.Key, key.SourceMap));
            return;
        }

        foreach (var pane in _documents.Panes.Values.ToList())
        {
            if (pane.FilePath is { } path && KeyDefinitionEditor.IsInProject(project, path))
            {
                pane.CommitPendingEdits();
            }
        }

        var plan = KeyDeletion.Plan(project, key.Key);
        if (plan.Owners.Count == 0)
        {
            _shell.StatusText = Loc.T("Msg_KeyNotFoundInProjectMaps", key.Key);
            return;
        }

        var usage = KeyReferenceCounter.Count(project, key);
        var maps = plan.Owners.Select(owner => owner.Document).Distinct().Count();
        var confirmed = await _ui.Dialogs.ConfirmAsync(Loc.T("Msg_DeleteKey"),
            Loc.T("Msg_DeleteKeyConfirm", key.Key, maps, usage.Total, usage.KeyRefCount, usage.ConKeyRefCount));
        if (!confirmed)
        {
            return;
        }

        var openPanes = new Dictionary<DitaDocument, IDocumentView>();
        foreach (var document in plan.Owners.Select(owner => owner.Document).Distinct().ToList())
        {
            var pane = _documents.Panes.Values.FirstOrDefault(candidate => ReferenceEquals(candidate.Document, document));
            if (pane is null)
            {
                continue;
            }

            pane.PushUndo(Loc.T("Msg_DeleteKey"));
            openPanes[document] = pane;
        }

        var result = KeyDeletion.Apply(plan);
        foreach (var document in result.ChangedDocuments)
        {
            if (openPanes.TryGetValue(document, out var pane))
            {
                document.IsDirty = true;
                pane.ReloadViews();
            }
            else if (document.FilePath is { } path)
            {
                try
                {
                    document.Save(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await _ui.Dialogs.MessageAsync(Loc.T("Msg_DeleteKey"), ex.Message);
                }
            }
        }

        project.RebuildKeySpace();
        _documents.RefreshAllTabTitles();
        _workspace.NotifyKeysChanged();
        RebuildTree();
        var remaining = project.ResolveKey(key.Key);
        _shell.StatusText = remaining is not null
            ? Loc.T("Msg_Key0StillDefinedIn1", key.Key, remaining.SourceMap)
            : Loc.T("Msg_Key0Deleted", key.Key);
    }
```

Добавьте `using DitaStudio.Presentation.Services;` уже есть в файле; `DitaDocument`/`IDocumentView` доступны. Не вызывайте `Save` у открытой карты — иначе пропадёт несохранённость и undo-сценарий.

- [ ] **Step 5: Добавить кнопку, контекстное меню и Delete в `MainWindow`.**

В `src/DitaStudio.Desktop/MainWindow.axaml` внутри `StackPanel` вкладки «Ключи» после кнопки `EditKeyButton` добавьте:

```xml
                            <Button Name="DeleteKeyButton" Padding="10,4" Content="{loc:Tr Btn_DeleteKey}"
                                    Command="{Binding ProjectPanel.DeleteKeyCommand}"
                                    IsEnabled="{Binding ProjectPanel.SelectedKey, Converter={x:Static ObjectConverters.IsNotNull}}"
                                    ToolTip.Tip="{loc:Tr Tip_DeleteKey}" />
```

У `KeysGrid` добавьте обработчик клавиатуры и контекстное меню:

```xml
                        <DataGrid Name="KeysGrid" ItemsSource="{Binding ProjectPanel.Keys}"
                                  SelectedItem="{Binding ProjectPanel.SelectedKey}"
                                  DoubleTapped="OnKeyDoubleTapped" KeyDown="OnKeysGridKeyDown">
                            <DataGrid.ContextMenu>
                                <ContextMenu>
                                    <MenuItem Name="DeleteKeyMenuItem" Header="{loc:Tr Btn_DeleteKey}"
                                              Click="OnDeleteKeyMenuClick" />
                                </ContextMenu>
                            </DataGrid.ContextMenu>
```

В `src/DitaStudio.Desktop/MainWindow.axaml.cs` после `OnKeyDoubleTapped` добавьте:

```csharp
    private void OnKeysGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || e.KeyModifiers != KeyModifiers.None || ViewModel.ProjectPanel.SelectedKey is null)
        {
            return;
        }

        ViewModel.ProjectPanel.DeleteKeyCommand.Execute(null);
        e.Handled = true;
    }

    private void OnDeleteKeyMenuClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.ProjectPanel.SelectedKey is not null)
        {
            ViewModel.ProjectPanel.DeleteKeyCommand.Execute(null);
        }
    }
```

Правый клик по строке DataGrid сначала выбирает её штатным поведением; команда меню работает с `SelectedKey`.

- [ ] **Step 6: Добавить строки локализации в оба `.resx`.**

Рядом с `Msg_KeyNotAKeydef` в `Strings.ru.resx` добавьте:

```xml
  <data name="Btn_DeleteKey" xml:space="preserve"><value>Удалить ключ</value></data>
  <data name="Tip_DeleteKey" xml:space="preserve"><value>Удалить выбранный ключ из всех карт проекта (Delete)</value></data>
  <data name="Msg_DeleteKey" xml:space="preserve"><value>Удаление ключа</value></data>
  <data name="Msg_DeleteKeyConfirm" xml:space="preserve"><value>Ключ «{0}» определён в картах проекта: {1}. На него ссылаются {2} (keyref — {3}, conkeyref — {4}). Ссылки в топиках не будут переписаны и станут неразрешёнными. Удалить имя ключа из всех карт проекта?</value></data>
  <data name="Msg_KeyDefinedInConnectedProject" xml:space="preserve"><value>Ключ «{0}» определён в подключённом проекте: {1}. Его определения не редактируются из текущего проекта.</value></data>
  <data name="Msg_KeyNotFoundInProjectMaps" xml:space="preserve"><value>В картах текущего проекта нет определения ключа «{0}».</value></data>
  <data name="Msg_Key0Deleted" xml:space="preserve"><value>Ключ «{0}» удалён из карт проекта.</value></data>
  <data name="Msg_Key0StillDefinedIn1" xml:space="preserve"><value>Ключ «{0}» всё ещё определён другим источником: {1}.</value></data>
```

В `Strings.resx` добавьте те же имена:

```xml
  <data name="Btn_DeleteKey" xml:space="preserve"><value>Delete key</value></data>
  <data name="Tip_DeleteKey" xml:space="preserve"><value>Delete the selected key from all maps of the project (Delete)</value></data>
  <data name="Msg_DeleteKey" xml:space="preserve"><value>Delete key</value></data>
  <data name="Msg_DeleteKeyConfirm" xml:space="preserve"><value>Key “{0}” is defined in {1} map(s) of the project. It has {2} reference(s) (keyref — {3}, conkeyref — {4}). Links in topics will not be rewritten and will become unresolved. Remove the key name from all maps of the project?</value></data>
  <data name="Msg_KeyDefinedInConnectedProject" xml:space="preserve"><value>Key “{0}” is defined in the connected project: {1}. Its definitions cannot be edited from the current project.</value></data>
  <data name="Msg_KeyNotFoundInProjectMaps" xml:space="preserve"><value>The current project maps do not define key “{0}”.</value></data>
  <data name="Msg_Key0Deleted" xml:space="preserve"><value>Key “{0}” was removed from the project maps.</value></data>
  <data name="Msg_Key0StillDefinedIn1" xml:space="preserve"><value>Key “{0}” is still defined by another source: {1}.</value></data>
```

- [ ] **Step 7: Прогнать headless-тест и сборку.**

Run:

```pwsh
dotnet test tests\DitaStudio.Desktop.Tests --filter "FullyQualifiedName~KeyDeletionTests"
dotnet build DitaStudio.sln -c Debug
```

Expected: PASS, сборка без ошибок.

- [ ] **Step 8: Закоммитить.**

```pwsh
git add src/DitaStudio.Presentation/ViewModels/MapViewModel.Keys.cs src/DitaStudio.Presentation/ViewModels/ProjectViewModel.cs src/DitaStudio.Desktop/MainWindow.axaml src/DitaStudio.Desktop/MainWindow.axaml.cs src/DitaStudio.Core/Resources/Strings.ru.resx src/DitaStudio.Core/Resources/Strings.resx tests/DitaStudio.Desktop.Tests/KeyDeletionTests.cs
git commit -m "feat(keys): удалять ключ из вкладки Ключи с подтверждением и undo"
```

---

### Task 7: Документация, удаление старого обещания и общие ворота

**Files:**
- Modify: `USAGE.md` (раздел «Как определить ключ», строки 1064–1112)
- Modify: `docs/KEYS_GUIDE.md` (создание, изменение, новая секция удаления)

**Interfaces:**
- Consumes: поведение Task 1–6, названия кнопок/команд `Создать ключ…`, `Изменить…`, `Удалить ключ`, клавиша Delete.
- Produces: пользовательская документация без обещания нескольких имён через пробел; описание нормализации, сохранения многоимённых `@keys`, удаления и несвязанных ссылок.

- [ ] **Step 1: Исправить `docs/KEYS_GUIDE.md`.**

Замените абзац о поле имени (строки 38–40) на:

```markdown
- **Имя ключа** — одно имя. Пробелы по краям обрезаются, а каждая серия пробелов или
  табуляции внутри заменяется одним `_`: «мой  ключ» становится `мой_ключ`. Регистр,
  кириллица, цифры, дефис и уже набранные `_` сохраняются. Пустое имя не принимается;
  занятое имя в той же области ключей — ошибка, чужой ключ не перезаписывается.
```

После раздела изменения перед `## Использование ключа в тексте` добавьте раздел:

```markdown
## Удаление ключа

Выберите ключ на вкладке **Ключи** и нажмите **Удалить ключ**, клавишу `Delete` или
пункт **Удалить ключ** в контекстном меню списка. Перед удалением программа считает
ссылки `keyref` и `conkeyref` в документах проекта (включая несохранённые правки) и
показывает число ссылок в подтверждении.

После подтверждения имя удаляется из атрибута `keys` во всех картах текущего проекта.
У `topicref`, `glossref` и других элементов узел, `href`, `keyscope` и метаданные
сохраняются; если имён больше нет, удаляется только атрибут `keys`. Опустевший
`keydef` удаляется целиком. Ссылки в топиках не переписываются: после удаления они
остаются в тексте и проверка покажет их неразрешёнными.

Открытые карты становятся несохранёнными, и удаление можно отменить штатной отменой
документа. Закрытые карты сохраняются сразу. Индекс ключей и вкладка **Ключи**
обновляются без сохранения и переоткрытия проекта. Если имя осталось определено в
подключённом проекте-источнике, строка состояния сообщит, где именно; определения
подключённых проектов из текущего проекта не редактируются.

Существующее в чужой карте многоимённое определение `keys="a b"` по-прежнему означает
два ключа. При изменении выбранного имени заменяется только его токен: второе имя и
остальные атрибуты/метаданные узла сохраняются.
```

В разделе «Изменение ключа» после строки о переключении типа добавьте:

```markdown
Если у `keydef` было несколько имён через пробел (например, полученных из внешнего
DITA-документа), поле имени относится к выбранному ключу: при сохранении меняется
только его токен, остальные имена и метаданные узла остаются на месте.
```

- [ ] **Step 2: Исправить `USAGE.md`.**

В разделе «Как определить ключ» замените абзац о создании (строки 1069–1079) на:

```markdown
Создать ключ можно и без правки XML карты: кнопка **«Создать ключ…»** на вкладке **Ключи**
(и пункт **«Добавить ключ…»** в контекстном меню дерева карты) открывает окно, где нужно
указать одно имя, необязательное **«Описание»**, тип (текст, ссылка на топик, внешний адрес,
изображение, термин глоссария) и значение. Поле имени принимает одно имя: пробелы по краям
обрезаются, серии пробелов и табуляции внутри заменяются одним `_` («мой  ключ» →
`мой_ключ`); регистр, кириллица, дефис и существующие `_` сохраняются. Пустое имя не
принимается, а занятое имя в той же области ключей даёт ошибку до изменения карты.
Существующие многоимённые `keys="a b"` из внешних DITA-документов читаются как два имени;
это не повод набирать несколько имён в поле нового ключа.

Описание хранится в карте в `topicmeta/shortdesc` и показывается серым под именем ключа
на вкладке **Ключи** и в окне **«Вставить ключ»** (поиск идёт и по имени, и по описанию).
Кнопка **«Изменить…»** открывает выбранный ключ любого типа с его значениями и описанием;
тип в диалоге можно переключать сколько угодно раз — введённые значения не теряются.
При изменении имени у многоимённого `keydef` заменяется только выбранный токен; остальные
имена, `keyscope`, `id`, `linktext`, `othermeta` и прочие атрибуты/метаданные узла
сохраняются. Готовый `keydef` записывается в карту, выбранную на вкладке **Карта**, —
после выбранной строки или в конец. Новый ключ сразу виден в списке; сохраните карту
(`Ctrl+S`), чтобы он попал в файл.
```

После абзаца с правилами (после строки про необъявленный ключ) замените правило о пересборке
на:

```markdown
- **Добавление, изменение и удаление через вкладку «Ключи» пересобирают индекс сразу.**
  Сохранять карту для появления ключа в списке и предпросмотре не нужно; ручная правка
  XML карты в исходном коде по-прежнему требует сохранения.
```

Добавьте отдельный абзац после списка правил:

```markdown
### Удаление ключа

На вкладке **Ключи** выберите ключ и нажмите **«Удалить ключ»**, клавишу `Delete` или пункт
**«Удалить ключ»** контекстного меню списка. Программа посчитает `keyref`/`conkeyref`,
разрешающиеся в выбранное определение, по всем документам проекта с учётом несохранённых
правок и покажет число ссылок в подтверждении. После подтверждения имя удаляется из `keys`
во всех картах текущего проекта: у `topicref` и других не-`keydef` сохраняются узел,
`href`, `keyscope` и метаданные (при последнем имени удаляется только атрибут `keys`),
опустевший `keydef` удаляется целиком. Ссылки в топиках не переписываются и станут
неразрешёнными. Открытые карты остаются несохранёнными и отменяются штатной отменой;
закрытые сохраняются сразу. Индекс и вкладка обновляются без сохранения. Определения из
подключённых проектов-источников не редактируются — программа покажет, где определён
такой ключ; если после удаления имя осталось у другого источника, строка состояния
сообщит, где именно.
```

- [ ] **Step 3: Проверить отсутствие старого обещания и актуальность ссылок.**

Run:

```pwsh
Select-String -Path USAGE.md,docs\KEYS_GUIDE.md,src\DitaStudio.Core\Resources\Strings*.resx -Pattern 'несколько.*через пробел|several.*separated by spaces|нескольких имён через пробел' -CaseSensitive:$false
```

Expected: нет совпадений. Затем вручную проверьте, что в изменённых разделах нет строки
«Имя ключа — одно имя или несколько через пробел» и что описаны все три входа удаления.

- [ ] **Step 4: Прогнать общие ворота.**

Run:

```pwsh
dotnet build DitaStudio.sln -c Debug
dotnet test tests\DitaStudio.Tests
dotnet test tests\DitaStudio.Desktop.Tests
```

Expected: сборка без ошибок, оба тестовых проекта зелёные. Если полный Desktop-прогон
невозможен из-за среды (например, нет Avalonia-дисплея), до исправления сообщите точную
ошибку и приложите вывод; локальные тесты задач Task 3/6 при этом должны быть зелёными.

- [ ] **Step 5: Закоммитить документацию.**

```pwsh
git add USAGE.md docs/KEYS_GUIDE.md
git commit -m "docs(keys): описать нормализацию имён и удаление ключей"
```

---

## Самопроверка плана перед исполнением

- Нормализация: Task 1 (чистая функция) → Task 3 (диалог, создание, изменение).
- Многоимённые `@keys` и сохранение узла/атрибутов: Task 1 (`Tokens`/`ReplaceToken`) → Task 2 (`RenameToken`/`ApplyEdit`) → Task 3 (`EditKeydefAsync`).
- Коллизия до записи: Task 2 (`FindConflict` с `keyscope`) → Task 3 (форма, `AddKeydef`, повторная проверка перед `ApplyEdit`).
- Подсчёт ссылок с несохранёнными документами: Task 4.
- Удаление во всех картах проекта, сохранение `topicref`/метаданных, удаление пустого `keydef`: Task 5.
- Кнопка/клавиша/меню, подтверждение с числом, сообщение о подключённом проекте, остаток у другого источника, undo открытых карт, немедленный индекс: Task 6.
- Подсказка и документация без старого обещания: Task 3 (`.resx`) и Task 7 (`USAGE.md`, `docs/KEYS_GUIDE.md`).

Все имена методов в задачах согласованы: `KeyNames.Normalize/Tokens/ReplaceToken/RemoveToken`; `KeyDefinitionEditor.IsInProject/FindOwners/FindConflict/RenameToken/ApplyEdit`; `DitaProject.KeyScopeChainOf`; `KeyReferenceCounter.Count`; `KeyDeletion.Plan/Apply`; `MapViewModel.DeleteKeyAsync`; `ProjectPanel.DeleteKeyCommand`.
