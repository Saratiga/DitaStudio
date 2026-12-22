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

        KeyDeletionNestedDefinitionsTests();
    }

    // Удаление опустевшего keydef не должно уносить вложенные map-ref: они поднимаются
    // в родителя на место контейнера в исходном порядке, вместе со своими метаданными.
    private static void KeyDeletionNestedDefinitionsTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var mapPath = Path.Combine(root, "map.ditamap");
            File.WriteAllText(Path.Combine(root, "topic.dita"),
                "<concept id=\"t\"><title>Т</title><conbody><p>Текст</p></conbody></concept>");
            File.WriteAllText(mapPath, """
                <map><title>Вложенные определения</title>
                <topicref href="topic.dita" id="before"/>
                <keydef keys="shared" id="outer">
                  <topicmeta><keywords><keyword>Внешний</keyword></keywords></topicmeta>
                  <keydef keys="other" id="inner" href="topic.dita">
                    <topicmeta><navtitle>Другой</navtitle><linktext>Ссылка на другой</linktext></topicmeta>
                  </keydef>
                  <keydef keys="shared second" id="inner-shared" href="topic.dita">
                    <topicmeta><shortdesc>Второй</shortdesc></topicmeta>
                  </keydef>
                  <topicref keys="third" id="third" href="topic.dita" outputclass="nested">
                    <topicmeta><shortdesc>Вложенная строка</shortdesc></topicmeta>
                  </topicref>
                  <topicgroup id="group">
                    <topicref keys="grand" id="grand" href="topic.dita">
                      <topicmeta><navtitle>Внук</navtitle></topicmeta>
                    </topicref>
                  </topicgroup>
                  <topicref href="topic.dita" id="plain-child"/>
                </keydef>
                <keydef keys="after-key" id="after-key" href="topic.dita"/>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var doc = project.TryGetDocument(mapPath)!;
            DitaNode ById(string id) => doc.Root.Descendants().Single(n => n.GetAttribute("id") == id);
            var outer = ById("outer");
            var inner = ById("inner");
            var innerShared = ById("inner-shared");
            var third = ById("third");
            var group = ById("group");
            var grand = ById("grand");
            var plain = ById("plain-child");
            var afterKey = ById("after-key");

            var plan = KeyDeletion.Plan(project, "shared");
            Check(plan.Owners.Count == 2 && plan.Owners.Any(owner => ReferenceEquals(owner.Node, outer))
                  && plan.Owners.Any(owner => ReferenceEquals(owner.Node, innerShared)),
                $"в план вошли внешний и вложенный keydef с shared: {plan.Owners.Count}");

            var result = KeyDeletion.Apply(plan);
            Check(result.ChangedDocuments.Count == 1 && ReferenceEquals(result.ChangedDocuments[0], doc),
                "изменена карта с вложенными определениями");
            Check(result.RemovedTokens == 2 && result.RemovedDefinitions == 1,
                $"снято два токена shared и удалён только внешний пустой keydef: {result.RemovedTokens}/{result.RemovedDefinitions}");

            var order = doc.Root.Children.Where(n => n.Kind == NodeKind.Element)
                .Select(n => n.GetAttribute("id") ?? n.Name).ToList();
            Check(order.SequenceEqual(new[] { "title", "before", "inner", "inner-shared", "third", "group", "plain-child", "after-key" }),
                $"вложенные map-ref подняты в карту на место keydef в исходном порядке: {string.Join(", ", order)}");

            Check(ReferenceEquals(inner.Parent, doc.Root) && inner.GetAttribute("keys") == "other"
                  && inner.GetAttribute("href") == "topic.dita"
                  && inner.FirstElement("topicmeta")?.FirstElement("navtitle")?.InnerText == "Другой"
                  && inner.FirstElement("topicmeta")?.FirstElement("linktext")?.InnerText == "Ссылка на другой",
                "вложенный keydef other пережит удаление с именами, href и метаданными");
            Check(ReferenceEquals(innerShared.Parent, doc.Root) && innerShared.GetAttribute("keys") == "second"
                  && innerShared.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Второй",
                "вложенный keydef с shared second остался с second и метаданными");
            Check(ReferenceEquals(third.Parent, doc.Root) && third.GetAttribute("keys") == "third"
                  && third.GetAttribute("href") == "topic.dita" && third.GetAttribute("outputclass") == "nested"
                  && third.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Вложенная строка",
                "вложенный topicref с ключом и метаданными пережит удаление");
            Check(ReferenceEquals(group.Parent, doc.Root) && ReferenceEquals(grand.Parent, group)
                  && grand.GetAttribute("keys") == "grand"
                  && grand.FirstElement("topicmeta")?.FirstElement("navtitle")?.InnerText == "Внук",
                "вложенная группа поднята целиком, её потомок остался внутри");
            Check(ReferenceEquals(plain.Parent, doc.Root) && plain.GetAttribute("href") == "topic.dita"
                  && plain.GetAttribute("keys") is null,
                "вложенный topicref без ключа тоже сохранён");
            Check(ReferenceEquals(afterKey.Parent, doc.Root) && afterKey.GetAttribute("keys") == "after-key",
                "следующий за keydef сосед не задет");
            Check(!doc.Root.DescendantsAndSelf().Any(n => ReferenceEquals(n, outer))
                  && doc.Root.DescendantsAndSelf().Count(n => n.GetAttribute("id") == "outer") == 0,
                "опустевший внешний keydef удалён");
            Check(!doc.Root.DescendantsAndSelf().Any(n => n.Name == "keyword" && n.InnerText == "Внешний")
                  && doc.Root.FirstElement("topicmeta") is null,
                "метаданные удалённого keydef не подняты и не потеряли владельца");

            project.RebuildKeySpace();
            Check(ReferenceEquals(project.ResolveKey("other")?.Source, inner)
                  && ReferenceEquals(project.ResolveKey("second")?.Source, innerShared)
                  && ReferenceEquals(project.ResolveKey("third")?.Source, third)
                  && ReferenceEquals(project.ResolveKey("grand")?.Source, grand)
                  && project.ResolveKey("shared") is null,
                "после пересборки индекса поднятые ключи принадлежат прежним узлам, shared исчез");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        KeyDeletionNestedDefinitionsInTopicrefTests();
    }

    private static void KeyDeletionNestedDefinitionsInTopicrefTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var mapPath = Path.Combine(root, "branch.ditamap");
            File.WriteAllText(Path.Combine(root, "topic.dita"),
                "<concept id=\"t\"><title>Т</title><conbody><p>Ветка</p></conbody></concept>");
            File.WriteAllText(mapPath, """
                <map><title>Ветка</title>
                <topicref href="topic.dita" keyscope="branch" id="branch">
                  <topicref href="topic.dita" id="before-branch"/>
                  <keydef keys="shared" id="outer-branch">
                    <keydef keys="other-branch" id="inner-branch" href="topic.dita">
                      <topicmeta><navtitle>Другой в ветке</navtitle></topicmeta>
                    </keydef>
                    <topicref keys="third-branch" id="third-branch" href="topic.dita"/>
                  </keydef>
                  <topicref href="topic.dita" id="after-branch"/>
                </topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var doc = project.TryGetDocument(mapPath)!;
            DitaNode ById(string id) => doc.Root.Descendants().Single(n => n.GetAttribute("id") == id);
            var branch = ById("branch");
            var inner = ById("inner-branch");
            var third = ById("third-branch");

            var plan = KeyDeletion.Plan(project, "shared");
            Check(plan.Owners.Count == 1 && ReferenceEquals(plan.Owners[0].Node, ById("outer-branch")),
                "в план вошёл keydef внутри ветки topicref");
            var result = KeyDeletion.Apply(plan);
            Check(result.RemovedTokens == 1 && result.RemovedDefinitions == 1 && result.ChangedDocuments.Count == 1,
                $"удалён один keydef, счётчики: {result.RemovedTokens}/{result.RemovedDefinitions}/{result.ChangedDocuments.Count}");

            var order = branch.Children.Where(n => n.Kind == NodeKind.Element)
                .Select(n => n.GetAttribute("id") ?? n.Name).ToList();
            Check(order.SequenceEqual(new[] { "before-branch", "inner-branch", "third-branch", "after-branch" }),
                $"дети подняты в topicref-родителя на место keydef в исходном порядке: {string.Join(", ", order)}");
            Check(branch.GetAttribute("keyscope") == "branch" && branch.GetAttribute("href") == "topic.dita",
                "keyscope и href родительского topicref сохранены");
            Check(ReferenceEquals(inner.Parent, branch) && inner.GetAttribute("keys") == "other-branch"
                  && inner.FirstElement("topicmeta")?.FirstElement("navtitle")?.InnerText == "Другой в ветке",
                "вложенный keydef пережит удаление в ветке с метаданными");
            Check(ReferenceEquals(third.Parent, branch) && third.GetAttribute("keys") == "third-branch",
                "вложенный topicref пережит удаление в ветке");

            project.RebuildKeySpace();
            Check(ReferenceEquals(project.ResolveKey("branch.other-branch")?.Source, inner)
                  && ReferenceEquals(project.ResolveKey("branch.third-branch")?.Source, third)
                  && project.ResolveKey("shared") is null,
                "поднятые ключи остались в области branch, shared исчез");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
