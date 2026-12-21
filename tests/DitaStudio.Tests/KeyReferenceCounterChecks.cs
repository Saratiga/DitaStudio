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
