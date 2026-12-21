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

        KeyReferenceCounterMapScopeTests();
        KeyReferenceCounterNestedMapScopeTests();
        KeyReferenceCounterResourceOnlyAndOrphanTests();
        KeyReferenceCounterSharedTopicTests();
        KeyReferenceCounterSharedTopicOnlyInBranchesTests();
    }

    private static string KeyReferenceCounterRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    // Карта сама ссылается на ключи: keyref/conkeyref в её topicmeta и на строках карты
    // разрешаются в области той ветки, внутри которой стоит узел.
    private static void KeyReferenceCounterMapScopeTests()
    {
        var root = KeyReferenceCounterRoot();

        try
        {
            File.WriteAllText(Path.Combine(root, "root.dita"),
                "<concept id=\"r\"><title>R</title><conbody><p>Корневой топик</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "branch.dita"),
                "<concept id=\"b\"><title>B</title><conbody><p>Ветвевой топик</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "inner.dita"),
                "<concept id=\"i\"><title>I</title><conbody><p>Вложенный топик</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "map.ditamap"), """
                <map><title>Ссылки в карте</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Корень</keyword></keywords></topicmeta></keydef>
                <topicmeta><keywords><keyword keyref="edition"/></keywords></topicmeta>
                <topicref href="root.dita"><topicmeta><keywords><keyword keyref="edition"/></keywords></topicmeta></topicref>
                <topicref keyscope="branch" href="branch.dita">
                  <topicmeta><keywords><keyword keyref="edition"/><keyword conkeyref="edition/body"/></keywords></topicmeta>
                  <keydef keys="edition"><topicmeta><keywords><keyword>Ветка</keyword></keywords></topicmeta></keydef>
                  <topicref href="inner.dita" conkeyref="edition/body"><topicmeta><keywords><keyword keyref="edition"/></keywords></topicmeta></topicref>
                </topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var rootDefinition = project.Keys["edition"];
            var branchDefinition = project.ResolveKey("branch.edition")!;
            var rootUsage = KeyReferenceCounter.Count(project, rootDefinition);
            var branchUsage = KeyReferenceCounter.Count(project, branchDefinition);
            Check(rootUsage.KeyRefCount == 2 && rootUsage.ConKeyRefCount == 0,
                $"keyref/conkeyref самой карты в корневой области: {rootUsage.KeyRefCount}/{rootUsage.ConKeyRefCount}");
            Check(branchUsage.KeyRefCount == 2 && branchUsage.ConKeyRefCount == 2,
                $"keyref/conkeyref самой карты в области branch: {branchUsage.KeyRefCount}/{branchUsage.ConKeyRefCount}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    // Вложенная по mapref карта наследует область mapref и для своих строк, и для узлов
    // верхнего уровня (topicmeta самой карты), и для топиков, на которые она ссылается.
    private static void KeyReferenceCounterNestedMapScopeTests()
    {
        var root = KeyReferenceCounterRoot();

        try
        {
            File.WriteAllText(Path.Combine(root, "root.dita"),
                "<concept id=\"r\"><title>R</title><conbody><p>Корневой топик</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "nested.dita"),
                "<concept id=\"n\"><title>N</title><conbody><p><keyword keyref=\"edition\"/></p><p conkeyref=\"edition/body\"/></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "main.ditamap"), """
                <map><title>Главная карта</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Корень</keyword></keywords></topicmeta></keydef>
                <mapref keyscope="branch" href="sub.ditamap"/>
                <topicref href="root.dita"/>
                </map>
                """);
            File.WriteAllText(Path.Combine(root, "sub.ditamap"), """
                <map><title>Вложенная карта</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Ветка</keyword></keywords></topicmeta></keydef>
                <topicmeta><keywords><keyword keyref="edition"/></keywords></topicmeta>
                <topicref href="nested.dita"><topicmeta><keywords><keyword keyref="edition"/></keywords></topicmeta></topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var branchDefinition = project.ResolveKey("branch.edition")!;
            var branchUsage = KeyReferenceCounter.Count(project, branchDefinition);
            Check(branchUsage.KeyRefCount == 3 && branchUsage.ConKeyRefCount == 1,
                $"ссылки вложенной карты и её топика учтены в области mapref: {branchUsage.KeyRefCount}/{branchUsage.ConKeyRefCount}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    // Топик без вхождения в карту контекста не имеет; resource-only строка и keydef с href —
    // реальные вхождения и дают топику область своей ветки.
    private static void KeyReferenceCounterResourceOnlyAndOrphanTests()
    {
        var root = KeyReferenceCounterRoot();

        try
        {
            const string refs = "<concept id=\"{0}\"><title>{0}</title><conbody><p><keyword keyref=\"edition\"/></p><p conkeyref=\"edition/body\"/></conbody></concept>";
            File.WriteAllText(Path.Combine(root, "orphan.dita"), string.Format(refs, "orphan"));
            File.WriteAllText(Path.Combine(root, "resource-root.dita"), string.Format(refs, "res-root"));
            File.WriteAllText(Path.Combine(root, "resource-branch.dita"), string.Format(refs, "res-branch"));
            File.WriteAllText(Path.Combine(root, "keydef-topic.dita"),
                "<concept id=\"keydef-topic\"><title>KD</title><conbody><p><keyword keyref=\"edition\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "map.ditamap"), """
                <map><title>Ресурсные и осиротевшие</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Корень</keyword></keywords></topicmeta></keydef>
                <topicref processing-role="resource-only" href="resource-root.dita"/>
                <topicref keyscope="branch" processing-role="resource-only" href="resource-branch.dita">
                  <keydef keys="edition"><topicmeta><keywords><keyword>Ветка</keyword></keywords></topicmeta></keydef>
                  <keydef keys="branch-topic" href="keydef-topic.dita"/>
                </topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var rootDefinition = project.Keys["edition"];
            var branchDefinition = project.ResolveKey("branch.edition")!;
            var rootUsage = KeyReferenceCounter.Count(project, rootDefinition);
            var branchUsage = KeyReferenceCounter.Count(project, branchDefinition);
            Check(rootUsage.KeyRefCount == 1 && rootUsage.ConKeyRefCount == 1,
                $"осиротевший топик не засчитан корню, resource-only в корне — засчитан: {rootUsage.KeyRefCount}/{rootUsage.ConKeyRefCount}");
            Check(branchUsage.KeyRefCount == 2 && branchUsage.ConKeyRefCount == 1,
                $"resource-only и keydef-топик в области branch засчитаны ей: {branchUsage.KeyRefCount}/{branchUsage.ConKeyRefCount}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    // Один топик встречается в корне и в ветке: каждому определению его ссылка засчитывается
    // один раз (по реальному вхождению), а не суммой по областям.
    private static void KeyReferenceCounterSharedTopicTests()
    {
        var root = KeyReferenceCounterRoot();

        try
        {
            File.WriteAllText(Path.Combine(root, "shared.dita"),
                "<concept id=\"s\"><title>S</title><conbody><p><keyword keyref=\"edition\"/></p><p conkeyref=\"edition/body\"/></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "map.ditamap"), """
                <map><title>Общий топик</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Корень</keyword></keywords></topicmeta></keydef>
                <topicref href="shared.dita"/>
                <topicref keyscope="branch" href="shared.dita">
                  <keydef keys="edition"><topicmeta><keywords><keyword>Ветка</keyword></keywords></topicmeta></keydef>
                </topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var rootDefinition = project.Keys["edition"];
            var branchDefinition = project.ResolveKey("branch.edition")!;
            var rootUsage = KeyReferenceCounter.Count(project, rootDefinition);
            var branchUsage = KeyReferenceCounter.Count(project, branchDefinition);
            Check(rootUsage.KeyRefCount == 1 && rootUsage.ConKeyRefCount == 1,
                $"топик в корне и ветке засчитан корневому ключу один раз: {rootUsage.KeyRefCount}/{rootUsage.ConKeyRefCount}");
            Check(branchUsage.KeyRefCount == 1 && branchUsage.ConKeyRefCount == 1,
                $"тот же топик в ветке засчитан ключу ветки один раз: {branchUsage.KeyRefCount}/{branchUsage.ConKeyRefCount}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    // Топик встречается только в двух ветках с разными keyscope: корневой ключ он не трогает,
    // а каждому ветвевому определению засчитывается один раз.
    private static void KeyReferenceCounterSharedTopicOnlyInBranchesTests()
    {
        var root = KeyReferenceCounterRoot();

        try
        {
            File.WriteAllText(Path.Combine(root, "shared.dita"),
                "<concept id=\"s\"><title>S</title><conbody><p><keyword keyref=\"edition\"/></p><p conkeyref=\"edition/body\"/></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "map.ditamap"), """
                <map><title>Общий топик в двух ветках</title>
                <keydef keys="edition"><topicmeta><keywords><keyword>Корень</keyword></keywords></topicmeta></keydef>
                <topicref keyscope="left" href="shared.dita">
                  <keydef keys="edition"><topicmeta><keywords><keyword>Левая</keyword></keywords></topicmeta></keydef>
                </topicref>
                <topicref keyscope="right" href="shared.dita">
                  <keydef keys="edition"><topicmeta><keywords><keyword>Правая</keyword></keywords></topicmeta></keydef>
                </topicref>
                </map>
                """);

            var project = new DitaProject(root);
            project.Scan();
            var rootDefinition = project.Keys["edition"];
            var leftDefinition = project.ResolveKey("left.edition")!;
            var rightDefinition = project.ResolveKey("right.edition")!;
            var rootUsage = KeyReferenceCounter.Count(project, rootDefinition);
            var leftUsage = KeyReferenceCounter.Count(project, leftDefinition);
            var rightUsage = KeyReferenceCounter.Count(project, rightDefinition);
            Check(rootUsage.Total == 0,
                $"топик, встречающийся только в ветках, не засчитан корневому ключу: {rootUsage.Total}");
            Check(leftUsage.KeyRefCount == 1 && leftUsage.ConKeyRefCount == 1,
                $"топик в ветках засчитан левому ключу один раз: {leftUsage.KeyRefCount}/{leftUsage.ConKeyRefCount}");
            Check(rightUsage.KeyRefCount == 1 && rightUsage.ConKeyRefCount == 1,
                $"топик в ветках засчитан правому ключу один раз: {rightUsage.KeyRefCount}/{rightUsage.ConKeyRefCount}");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
