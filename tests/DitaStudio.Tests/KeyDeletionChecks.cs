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
