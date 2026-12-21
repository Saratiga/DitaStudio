using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void ImagePathsTests()
    {
        Section("Пути изображений: запись, чтение старого пути и conref");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioImagePaths", Guid.NewGuid().ToString("N"));
        var concepts = Path.Combine(root, "concepts");
        var reuse = Path.Combine(root, "reuse");
        Directory.CreateDirectory(concepts);
        Directory.CreateDirectory(reuse);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        var doc = Path.Combine(concepts, "topic.dita");
        File.WriteAllText(doc, "<concept id=\"t\"><title>T</title><conbody/></concept>");

        try
        {
            var href = ImagePaths.SaveClipboardImage(root, doc, png, ".png");
            Check(href is not null && href.StartsWith("../Рисунки/risunok-") && href.EndsWith(".png"),
                "новый файл в корне/Рисунки получает href относительно документа: " + href);
            var full = ImagePaths.Resolve(doc, root, href!);
            Check(full is not null && File.Exists(full) && File.ReadAllBytes(full).SequenceEqual(png),
                "записанный файл находится по полученному href");

            Check(ImagePaths.SaveClipboardImage(root, null, png, ".png") is null,
                "без FilePath документа картинка не записывается и не даёт неразрешимую ссылку");

            var plainExtHref = ImagePaths.SaveClipboardImage(root, doc, png, "png");
            Check(plainExtHref is not null && plainExtHref.StartsWith("../Рисунки/risunok-") && plainExtHref.EndsWith(".png"),
                "расширение без точки png нормализуется в .png: " + plainExtHref);
            var plainExtFull = ImagePaths.Resolve(doc, root, plainExtHref!);
            Check(plainExtFull is not null && File.Exists(plainExtFull) && File.ReadAllBytes(plainExtFull).SequenceEqual(png),
                "файл с расширением png записан и находится по полученному href");

            var filesBefore = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            var badExtensions = new[]
            {
                ".png/../../outside",
                ".png\\..\\..\\outside",
                "../outside",
                ".png:stream",
                Path.Combine(root, "absolute.png")
            };
            var badResults = badExtensions.Select(ext => ImagePaths.SaveClipboardImage(root, doc, png, ext)).ToList();
            Check(badResults.All(r => r is null),
                "недопустимое расширение отклоняется: " + string.Join(" | ", badResults));
            var filesAfter = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            Check(filesAfter.SequenceEqual(filesBefore), "недопустимое расширение не создаёт файлов вне папки Рисунки");

            var old = Path.Combine(root, "old.png");
            File.WriteAllBytes(old, png);
            var compactDoc = Path.Combine(concepts, "old-topic.dita");
            File.WriteAllText(compactDoc, "<concept id=\"o\"><title>O</title><conbody/></concept>");
            Check(ImagePaths.Resolve(compactDoc, root, "old.png") == old,
                "старый путь от корня проекта находится, если от документа файла нет");
            Check(ImagePaths.Resolve(compactDoc, root, "нет-такого.png") is { } missing && !File.Exists(missing),
                "без файла и без fallback возвращается штатный отсутствующий путь, а не null");
            Check(ImagePaths.Resolve(compactDoc, root, "https://example.com/a.png") is null &&
                  ImagePaths.Resolve(compactDoc, root, "data:image/png;base64,AAAA") is null,
                "URL и data: не подменяются путём проекта");

            var outside = Path.Combine(Directory.GetParent(root)!.FullName, "outside-" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(outside, png);
            try
            {
                var escapeDoc = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "a")).FullName, "b.dita");
                var escaped = ImagePaths.Resolve(escapeDoc, root, "../" + Path.GetFileName(outside));
                Check(escaped is null || !Path.GetFullPath(escaped).Equals(Path.GetFullPath(outside), StringComparison.OrdinalIgnoreCase),
                    "fallback не выходит за корень проекта к чужому файлу");
            }
            finally
            {
                File.Delete(outside);
            }

            var source = Path.Combine(reuse, "source.dita");
            File.WriteAllText(source, "<concept id=\"s\"><title>S</title><conbody/></concept>");
            var deepDir = Directory.CreateDirectory(Path.Combine(concepts, "deep")).FullName;
            var deepDoc = Path.Combine(deepDir, "topic.dita");
            File.WriteAllText(deepDoc, "<concept id=\"d\"><title>D</title><conbody/></concept>");
            Directory.CreateDirectory(Path.Combine(root, ImagePaths.FolderName));
            File.WriteAllBytes(Path.Combine(root, ImagePaths.FolderName, "a.png"), png);
            var legacyHref = ImagePaths.Resolve(compactDoc, root, "old.png?v=2#icon");
            Check(legacyHref == old,
                "Resolve отбрасывает query и fragment при поиске существующего старого пути: " + legacyHref);
            var toTarget = ImagePaths.Rebase("../Рисунки/a.png", source, deepDoc, root);
            Check(toTarget == "../../Рисунки/a.png",
                "Rebase пересчитывает путь из reuse/source.dita в concepts/deep/topic.dita: " + toTarget);
            var missingLexical = ImagePaths.Rebase("missing.png", source, deepDoc, root);
            Check(missingLexical == "../../reuse/missing.png",
                "Rebase лексически пересчитывает отсутствующий относительный href: " + missingLexical);
            var missingLegacy = ImagePaths.Rebase("Рисунки/missing.png", source, deepDoc, root);
            Check(missingLegacy == "../../reuse/Рисунки/missing.png",
                "отсутствующий путь не подменяется fallback-путём от корня: " + missingLegacy);
            File.WriteAllBytes(Path.Combine(reuse, "pic.png"), png);
            var queryRebase = ImagePaths.Rebase("pic.png?v=2", source, deepDoc, root);
            Check(queryRebase == "../../reuse/pic.png?v=2",
                "Rebase сохраняет query существующей картинки: " + queryRebase);
            File.WriteAllBytes(Path.Combine(reuse, "sprite.svg"), png);
            var fragmentRebase = ImagePaths.Rebase("sprite.svg#icon", source, deepDoc, root);
            Check(fragmentRebase == "../../reuse/sprite.svg#icon",
                "Rebase сохраняет fragment SVG: " + fragmentRebase);
            var missingSuffix = ImagePaths.Rebase("img/missing.png?v=2#view", source, deepDoc, root);
            Check(missingSuffix == "../../reuse/img/missing.png?v=2#view",
                "Rebase сохраняет query/fragment и у отсутствующей картинки: " + missingSuffix);
            var legacyRebase = ImagePaths.Rebase("old.png", compactDoc, deepDoc, root);
            Check(legacyRebase == "../../old.png",
                "Rebase находит существующий старый путь от корня проекта: " + legacyRebase);
            var legacyWithSuffix = ImagePaths.Rebase("old.png?v=2#icon", compactDoc, deepDoc, root);
            Check(legacyWithSuffix == "../../old.png?v=2#icon",
                "Rebase сохраняет query/fragment существующего старого пути: " + legacyWithSuffix);

            File.WriteAllBytes(Path.Combine(root, ImagePaths.FolderName, "from-source.png"), png);
            File.WriteAllText(source,
                "<concept id=\"s\"><title>S</title><conbody><p><image id=\"image\" href=\"../Рисунки/from-source.png\"/></p></conbody></concept>");
            File.WriteAllText(deepDoc,
                "<concept id=\"d\"><title>D</title><conbody><p><image conref=\"../../reuse/source.dita#s/image\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "guide.ditamap"),
                "<map><title>K</title><topicref href=\"concepts/deep/topic.dita\"/><topicref href=\"reuse/source.dita\"/></map>");

            var project = new DitaProject(root);
            project.Scan();
            var document = project.GetDocument(deepDoc);
            var expanded = RefResolver.ExpandConrefs(project, document);
            var image = expanded.Root.Descendants().First(n => n.Name == "image");
            Check(image.GetAttribute("href") == "../../Рисунки/from-source.png",
                "href картинки из conref пересчитан относительно документа-получателя: " + image.GetAttribute("href"));
            Check(document.Root.Descendants().First(n => n.Name == "image").GetAttribute("href") is null,
                "исходный документ и его узлы не изменены");
            var again = RefResolver.ExpandConrefs(project, expanded);
            Check(again.Root.Descendants().First(n => n.Name == "image").GetAttribute("href") == image.GetAttribute("href"),
                "повторное раскрытие уже раскрытого документа не пересчитывает путь дважды");

            var absoluteImage = Path.Combine(root, "old.png");
            Check(ImagePaths.Rebase("https://example.com/a.png", source, deepDoc, root) == "https://example.com/a.png" &&
                  ImagePaths.Rebase("data:image/png;base64,AAAA", source, deepDoc, root) == "data:image/png;base64,AAAA" &&
                  ImagePaths.Rebase(absoluteImage, source, deepDoc, root) == absoluteImage,
                "Rebase не меняет внешние, data: и абсолютные пути");

            // Вложенный conref: путь картинки считается от своего targetDoc, а не от корневого источника.
            var chain = Path.Combine(root, "chain");
            var leafDir = Directory.CreateDirectory(Path.Combine(chain, "a", "b")).FullName;
            var midDir = Directory.CreateDirectory(Path.Combine(chain, "mid")).FullName;
            var leafDoc = Path.Combine(leafDir, "leaf.dita");
            var midDoc = Path.Combine(midDir, "middle.dita");
            var recipientDoc = Path.Combine(chain, "recipient.dita");
            File.WriteAllText(leafDoc,
                "<concept id=\"leaf\"><title>L</title><conbody><image id=\"leaf-image\" href=\"../../../Рисунки/leaf.png\"/></conbody></concept>");
            File.WriteAllText(midDoc,
                "<concept id=\"mid\"><title>M</title><conbody><p id=\"borrowed\"><image conref=\"../a/b/leaf.dita#leaf/leaf-image\"/><image href=\"../../Рисунки/mid.png\"/></p></conbody></concept>");
            File.WriteAllText(recipientDoc,
                "<concept id=\"r\"><title>R</title><conbody><p conref=\"mid/middle.dita#mid/borrowed\"/></conbody></concept>");
            File.WriteAllBytes(Path.Combine(root, ImagePaths.FolderName, "leaf.png"), png);
            File.WriteAllBytes(Path.Combine(root, ImagePaths.FolderName, "mid.png"), png);
            File.WriteAllText(Path.Combine(root, "guide.ditamap"),
                "<map><title>K</title><keydef keys=\"src-image\" href=\"reuse/source.dita\"/><topicref href=\"concepts/deep/topic.dita\"/><topicref href=\"reuse/source.dita\"/><topicref href=\"chain/recipient.dita\"/></map>");

            var nestedProject = new DitaProject(root);
            nestedProject.Scan();
            var nestedDoc = nestedProject.GetDocument(recipientDoc);
            var nestedExpanded = RefResolver.ExpandConrefs(nestedProject, nestedDoc);
            var nestedImages = nestedExpanded.Root.Descendants().Where(n => n.Name == "image").ToList();
            Check(nestedImages.Count == 2 &&
                  nestedImages[0].GetAttribute("href") == "../Рисунки/leaf.png" &&
                  nestedImages[1].GetAttribute("href") == "../Рисунки/mid.png",
                "вложенный conref пересчитывает картинки от своего документа-источника: " +
                string.Join(", ", nestedImages.Select(n => n.GetAttribute("href"))));
            var nestedAgain = RefResolver.ExpandConrefs(nestedProject, nestedExpanded);
            Check(nestedAgain.Root.Descendants().Where(n => n.Name == "image").Select(n => n.GetAttribute("href"))
                      .SequenceEqual(nestedImages.Select(n => n.GetAttribute("href"))),
                "повторное раскрытие вложенного conref не пересчитывает пути дважды");

            // conkeyref и локальный href на элементе с conref: локальный атрибут побеждает и остаётся
            // относительно документа-получателя, а не пересчитывается как заимствованный.
            var keyDoc = Path.Combine(deepDir, "key-topic.dita");
            File.WriteAllText(keyDoc,
                "<concept id=\"k\"><title>K</title><conbody><image conkeyref=\"src-image/image\"/><image conref=\"../../reuse/source.dita#s/image\" href=\"local.png\"/></conbody></concept>");
            var keyProject = new DitaProject(root);
            keyProject.Scan();
            var keyExpanded = RefResolver.ExpandConrefs(keyProject, keyProject.GetDocument(keyDoc));
            var keyImages = keyExpanded.Root.Descendants().Where(n => n.Name == "image").ToList();
            Check(keyImages.Count == 2 && keyImages[0].GetAttribute("href") == "../../Рисунки/from-source.png",
                "conkeyref пересчитывает href картинки от целевого документа: " + keyImages.FirstOrDefault()?.GetAttribute("href"));
            Check(keyImages.Count == 2 && keyImages[1].GetAttribute("href") == "local.png",
                "локальный href на элементе с conref побеждает заимствованный и не пересчитывается: " +
                keyImages.Skip(1).FirstOrDefault()?.GetAttribute("href"));

            // Отсутствующая картинка всё равно переносится из пространства имён исходного документа
            // в пространство документа-получателя; query и fragment сохраняются без изменений.
            var missingSource = Path.Combine(reuse, "missing-source.dita");
            var missingRecipient = Path.Combine(deepDir, "missing-recipient.dita");
            File.WriteAllText(missingSource,
                "<concept id=\"ms\"><title>M</title><conbody><p id=\"missing\">" +
                "<image href=\"img/missing.png?v=2#view\"/></p></conbody></concept>");
            File.WriteAllText(missingRecipient,
                "<concept id=\"mr\"><title>R</title><conbody><p>" +
                "<image conref=\"../../reuse/missing-source.dita#ms/missing\"/></p></conbody></concept>");
            var missingProject = new DitaProject(root);
            missingProject.Scan();
            var missingExpanded = RefResolver.ExpandConrefs(missingProject, missingProject.GetDocument(missingRecipient));
            var missingImage = missingExpanded.Root.Descendants().First(n => n.Name == "image");
            Check(missingImage.GetAttribute("href") == "../../reuse/img/missing.png?v=2#view",
                "conref пересчитывает отсутствующую картинку и сохраняет query/fragment: " +
                missingImage.GetAttribute("href"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
