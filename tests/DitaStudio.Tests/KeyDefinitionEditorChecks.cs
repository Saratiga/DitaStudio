using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;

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
            var multiMeta = multi.FirstElement("topicmeta")!;
            Check(multiMeta.ElementChildren().Select(n => n.Name)
                    .SequenceEqual(new[] { "shortdesc", "keywords", "othermeta" }),
                "новый keywords поставлен перед othermeta по модели topicmeta");
            var topicMetaModel = DitaCatalog.Builtin.Get("topicmeta")!.Automaton;
            Check(topicMetaModel.Validate(DitaCatalog.ChildNames(multiMeta), out _, out _),
                "topicmeta multi с добавленным keywords валиден по модели DITA");

            KeyDefinitionEditor.ApplyEdit(multi, mapPath, "мой_ключ", "мой_ключ",
                KeyKind.Topic, "topic.dita", "Заголовок", "Описание");
            Check(multiMeta.ElementChildren().Select(n => n.Name)
                    .SequenceEqual(new[] { "navtitle", "shortdesc", "othermeta" }),
                "новый navtitle поставлен перед shortdesc и othermeta по модели topicmeta");
            Check(topicMetaModel.Validate(DitaCatalog.ChildNames(multiMeta), out _, out _),
                "topicmeta multi с добавленным navtitle валиден по модели DITA");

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
