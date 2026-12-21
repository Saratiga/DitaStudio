using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyDialogEditTests()
    {
        Section("Ключи: правка из диалога сохраняет неизменённые поля keydef");
        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var mapPath = Path.Combine(root, "map.ditamap");
            File.WriteAllText(mapPath, """
                <map><title>Тест</title>
                <keydef keys="a b" href="topic.dita" scope="peer" format="dita" id="multi-id" product="p">
                  <topicmeta>
                    <navtitle>Заголовок ссылки</navtitle>
                    <shortdesc>Описание</shortdesc>
                    <keywords><keyword>Текст ключа</keyword></keywords>
                    <linktext>Ссылка</linktext>
                    <othermeta name="custom" content="keep"/>
                  </topicmeta>
                </keydef>
                <keydef keys="ext" href="https://example.org/old" scope="external" format="html">
                  <topicmeta>
                    <navtitle>Заголовок ext</navtitle>
                    <shortdesc>Описание ext</shortdesc>
                    <keywords><keyword>Старый текст</keyword></keywords>
                  </topicmeta>
                </keydef>
                <keydef keys="bare" href="topic.dita" scope="peer" format="dita"/>
                <keydef keys="txt" href="topic.dita" scope="peer" format="dita">
                  <topicmeta>
                    <navtitle>Заголовок txt</navtitle>
                    <shortdesc>Описание txt</shortdesc>
                    <keywords><keyword>Текст txt</keyword></keywords>
                  </topicmeta>
                </keydef>
                <keydef keys="ref" href="topic.dita" scope="peer" format="dita">
                  <topicmeta>
                    <navtitle>Заголовок ref</navtitle>
                    <shortdesc>Описание ref</shortdesc>
                    <keywords><keyword>Текст ref</keyword></keywords>
                  </topicmeta>
                </keydef>
                <keydef keys="img" href="old.png" format="png"/>
                <keydef keys="legacy" href="topic.dita" scope="peer" format="dita">
                  <topicmeta>
                    <navtitle>Отдельный заголовок</navtitle>
                    <keywords><keyword>Текст ключа legacy</keyword></keywords>
                  </topicmeta>
                </keydef>
                <keydef keys="plain"><topicmeta><keywords><keyword>Просто текст</keyword></keywords></topicmeta></keydef>
                </map>
                """);
            File.WriteAllText(Path.Combine(root, "topic.dita"),
                "<concept id=\"t\"><title>Т</title><conbody><p>Текст</p></conbody></concept>");

            var project = new DitaProject(root);
            project.Scan();

            Check(KeyDefinitionEditor.KindOf(project.Keys["a"]) == KeyKind.Topic, "href вне external — тип «Ссылка на топик»");
            Check(KeyDefinitionEditor.KindOf(project.Keys["ext"]) == KeyKind.External, "scope=external — тип «Внешний адрес»");
            Check(KeyDefinitionEditor.KindOf(project.Keys["img"]) == KeyKind.Image, "format=png — тип «Изображение»");
            Check(KeyDefinitionEditor.KindOf(project.Keys["plain"]) == KeyKind.Text, "без href — тип «Текст»");

            var multi = project.Keys["a"];
            KeyDefinitionEditor.ApplyDialogEdit(multi, "renamed", KeyKind.Topic, "topic.dita",
                "Заголовок ссылки", "Описание");
            var multiNode = multi.Source;
            Check(multiNode.GetAttribute("keys") == "renamed b", "переименование меняет только выбранный токен multi");
            Check(multiNode.GetAttribute("href") == "topic.dita" && multiNode.GetAttribute("scope") == "peer"
                  && multiNode.GetAttribute("format") == "dita", "href/scope/format неизменённого топика сохранены");
            Check(multiNode.GetAttribute("id") == "multi-id" && multiNode.GetAttribute("product") == "p",
                "прочие атрибуты keydef сохранены");
            var multiMeta = multiNode.FirstElement("topicmeta")!;
            Check(multiMeta.ElementChildren().Select(n => n.Name)
                    .SequenceEqual(new[] { "navtitle", "shortdesc", "keywords", "linktext", "othermeta" }),
                "все листья topicmeta сохранены и не переставлены");
            Check(multiMeta.FirstElement("navtitle")!.InnerText == "Заголовок ссылки"
                  && multiMeta.FirstElement("shortdesc")!.InnerText == "Описание"
                  && multiMeta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Текст ключа",
                "navtitle/shortdesc/keyword при правке только имени не переписываются");
            Check(multiMeta.FirstElement("linktext")!.InnerText == "Ссылка"
                  && multiMeta.FirstElement("othermeta")!.GetAttribute("content") == "keep",
                "linktext и othermeta сохранены");

            project.RebuildKeySpace();
            Check(project.ResolveKey("a") is null && project.ResolveKey("renamed") is not null,
                "после пересборки старое имя исчезло, новое разрешается");
            Check(project.ResolveKey("b") is not null, "второй токен @keys остался рабочим именем");

            var ext = project.Keys["ext"];
            KeyDefinitionEditor.ApplyDialogEdit(ext, "ext", KeyKind.External, "https://example.org/old",
                "Новый текст", "Описание ext");
            var extNode = ext.Source;
            Check(extNode.GetAttribute("href") == "https://example.org/old" && extNode.GetAttribute("scope") == "external"
                  && extNode.GetAttribute("format") == "html", "неизменённый внешний адрес сохраняет атрибуты");
            var extMeta = extNode.FirstElement("topicmeta")!;
            Check(extMeta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Новый текст",
                "изменённый текст внешнего ключа записан в keyword");
            Check(extMeta.FirstElement("navtitle")!.InnerText == "Заголовок ext",
                "отдельный navtitle внешнего ключа сохранён при правке текста");
            Check(extMeta.FirstElement("shortdesc")!.InnerText == "Описание ext", "shortdesc внешнего ключа не тронут");

            var bare = project.Keys["bare"];
            KeyDefinitionEditor.ApplyDialogEdit(bare, "bare", KeyKind.Topic, "topic.dita",
                "Новый заголовок", "Новое описание");
            var bareNode = bare.Source;
            var bareMeta = bareNode.FirstElement("topicmeta")!;
            Check(bareMeta.ElementChildren().Select(n => n.Name).SequenceEqual(new[] { "navtitle", "shortdesc" }),
                "новые navtitle и shortdesc вставлены по порядку модели topicmeta");
            Check(bareMeta.FirstElement("navtitle")!.InnerText == "Новый заголовок"
                  && bareMeta.FirstElement("shortdesc")!.InnerText == "Новое описание",
                "новые листья topicmeta заполнены");
            Check(DitaCatalog.Builtin.Get("topicmeta")!.Automaton.Validate(DitaCatalog.ChildNames(bareMeta), out _, out _),
                "topicmeta после добавления листьев валиден по модели DITA");
            Check(bareNode.GetAttribute("scope") == "peer" && bareNode.GetAttribute("format") == "dita",
                "scope/format топика сохранены и при появлении topicmeta");

            var refKey = project.Keys["ref"];
            KeyDefinitionEditor.ApplyDialogEdit(refKey, "ref", KeyKind.Topic, "other.dita",
                "Заголовок ref", "Описание ref");
            var refNode = refKey.Source;
            Check(refNode.GetAttribute("href") == "other.dita", "изменённый href записывается");
            Check(refNode.GetAttribute("scope") == "peer" && refNode.GetAttribute("format") == "dita",
                "смена href не сбрасывает scope/format");
            var refMeta = refNode.FirstElement("topicmeta")!;
            Check(refMeta.FirstElement("navtitle")!.InnerText == "Заголовок ref"
                  && refMeta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Текст ref"
                  && refMeta.FirstElement("shortdesc")!.InnerText == "Описание ref",
                "смена href не трогает navtitle/keyword/shortdesc");

            var txt = project.Keys["txt"];
            KeyDefinitionEditor.ApplyDialogEdit(txt, "txt", KeyKind.Text, null, "Новый текст", null);
            var txtNode = txt.Source;
            Check(txtNode.GetAttribute("href") is null && txtNode.GetAttribute("scope") is null
                  && txtNode.GetAttribute("format") is null, "осознанная смена типа на «Текст» снимает атрибуты ссылки");
            var txtMeta = txtNode.FirstElement("topicmeta")!;
            Check(txtMeta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Новый текст",
                "осознанная смена типа записывает keyword");
            Check(txtMeta.FirstElement("navtitle") is null && txtMeta.FirstElement("shortdesc") is null,
                "осознанная смена типа убирает листья прежнего типа");

            var img = project.Keys["img"];
            KeyDefinitionEditor.ApplyDialogEdit(img, "img", KeyKind.Image, "new.jpg", null, null);
            Check(img.Source.GetAttribute("href") == "new.jpg" && img.Source.GetAttribute("format") == "jpg",
                "смена изображения обновляет href и format по расширению");

            var legacy = project.Keys["legacy"];
            KeyDefinitionEditor.ApplyDialogEdit(legacy, "legacy", KeyKind.Topic, "topic.dita",
                "Текст ключа legacy", null);
            var legacyMeta = legacy.Source.FirstElement("topicmeta")!;
            Check(legacyMeta.FirstElement("navtitle")!.InnerText == "Отдельный заголовок",
                "совпадение текста с keyword не переписывает отдельный navtitle");
            Check(legacyMeta.FirstElement("keywords")!.FirstElement("keyword")!.InnerText == "Текст ключа legacy",
                "keyword сохранён рядом с отдельным navtitle");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
