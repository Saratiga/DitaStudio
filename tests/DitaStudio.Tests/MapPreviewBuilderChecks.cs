using System.Text.RegularExpressions;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Tests;

// Задача 12: единый построитель HTML издания в памяти — RenderMapPreviewInMemory, заголовки карты и топика для навигации.
internal static partial class CoreChecks
{
    internal static void MapPreviewBuilderTests()
    {
        Section("Предпросмотр карты строится из того же тела, что единый HTML");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "a.dita"),
                "<concept id=\"a\"><title>Первый</title><conbody><p>Текст A</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "b.dita"),
                "<concept id=\"b\"><title>Второй</title><conbody><p>Текст B</p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "m.ditamap"),
                "<map><title>Книга</title><topicref href=\"a.dita\"/><topicref href=\"b.dita\"/></map>");
            var project = new DitaProject(root);
            project.Scan();

            var publisher = new HtmlPublisher(project);
            var mapPath = Path.Combine(root, "m.ditamap");

            // Построитель в памяти и заголовки ничего не пишут на диск.
            var filesBefore = new HashSet<string>(Directory.GetFiles(root), StringComparer.OrdinalIgnoreCase);
            var preview = publisher.RenderMapPreviewInMemory(mapPath);
            var headings = publisher.GetMapPreviewHeadings(mapPath);
            Check(new HashSet<string>(Directory.GetFiles(root), StringComparer.OrdinalIgnoreCase).SetEquals(filesBefore),
                "RenderMapPreviewInMemory и GetMapPreviewHeadings не создают файлов в проекте");

            Check(preview.Contains("<title>Книга</title>", StringComparison.Ordinal), "HTML-предпросмотр содержит заголовок карты");
            Check(preview.Contains("Текст A", StringComparison.Ordinal) && preview.Contains("Текст B", StringComparison.Ordinal),
                "HTML-предпросмотр содержит все топики издания");
            Check(preview.Contains("toc-inline", StringComparison.Ordinal), "оглавление издания есть в предпросмотре");
            Check(preview.Contains("href=\"#", StringComparison.Ordinal), "ссылки оглавления — внутренние якоря");
            Check(headings.Count >= 2 && headings.Any(h => h.Title == "Первый") &&
                  headings.All(h => !string.IsNullOrWhiteSpace(h.Id)),
                "заголовки карты для навигации содержат названия и якоря");
            Check(headings.Select(h => h.Title).SequenceEqual(new[] { "Первый", "Второй" }) &&
                  headings.Select(h => h.Id).SequenceEqual(new[] { "a--a", "b--b" }),
                "якоря заголовков карты совпадают с якорями оглавления: " + string.Join(", ", headings.Select(h => h.Id)));

            // Файловая обёртка RenderMapPreview: ровно один HTML, без style.css и без копий картинок (media/).
            var mapviewDir = Path.Combine(root, "mapview");
            var entry = publisher.RenderMapPreview(mapPath, mapviewDir);
            var written = Directory.GetFiles(mapviewDir);
            Check(File.Exists(entry) && string.Equals(Path.GetFileName(entry), "m.html", StringComparison.OrdinalIgnoreCase),
                "RenderMapPreview возвращает путь к единственному файлу SafeFileName(имяФайлаКарты).html");
            Check(written.Length == 1 && string.Equals(Path.GetFileName(written[0]), "m.html", StringComparison.OrdinalIgnoreCase),
                "в каталоге предпросмотра ровно один файл — m.html: " + string.Join(", ", written.Select(Path.GetFileName)));
            Check(!Directory.Exists(Path.Combine(mapviewDir, "media")), "RenderMapPreview не копирует картинки в media/");
            Check(!written.Any(f => string.Equals(Path.GetFileName(f), "style.css", StringComparison.OrdinalIgnoreCase)),
                "RenderMapPreview не пишет style.css");

            var outDir = Path.Combine(root, "out");
            var exported = publisher.Publish(Path.Combine(root, "m.ditamap"),
                new PublishOptions { OutputDirectory = outDir, SingleFile = true }).EntryFile;
            var exportedHtml = File.ReadAllText(exported);
            static string Main(string html) =>
                Regex.Match(html, "<main>(.*?)</main>", RegexOptions.Singleline).Groups[1].Value;
            var previewMain = Regex.Replace(Main(preview), "src=\"[^\"]+\"", "src=\"_\"");
            var exportMain = Regex.Replace(Main(exportedHtml), "src=\"[^\"]+\"", "src=\"_\"");
            Check(previewMain == exportMain, "тело предпросмотра совпадает с телом единого HTML-экспорта");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }

        // Заголовки карты: строка-заголовок (topichead) получает якорь «head-N», как в оглавлении BuildSingleFileBody.
        WithProject(new Dictionary<string, string>
        {
            ["a.dita"] = "<topic id=\"a\"><title>Тема А</title><body><p>А</p></body></topic>",
            ["b.dita"] = "<topic id=\"b\"><title>Тема Б</title><body><p>Б</p></body></topic>",
            ["m.ditamap"] = "<map><title>Книга</title><topichead navtitle=\"Раздел\"><topicref href=\"a.dita\"/></topichead><topicref href=\"b.dita\"/></map>"
        }, (root, project) =>
        {
            var publisher = new HtmlPublisher(project);
            var headings = publisher.GetMapPreviewHeadings(Path.Combine(root, "m.ditamap"));
            Check(headings.Select(h => h.Title).SequenceEqual(new[] { "Раздел", "Тема А", "Тема Б" }),
                "заголовки карты: раздел-заголовок и его топик в порядке обхода: " + string.Join(" | ", headings.Select(h => h.Title)));
            Check(headings.Select(h => h.Id).SequenceEqual(new[] { "head-1", "a--a", "b--b" }),
                "якоря карты: «head-1» у раздела, «имя--id» у топиков: " + string.Join(" | ", headings.Select(h => h.Id)));
            Check(headings[0].Level == 1 && headings[1].Level == 2 && headings[2].Level == 1, "уровни заголовков — глубина в карте");

            var html = publisher.RenderMapPreviewInMemory(Path.Combine(root, "m.ditamap"));
            Check(html.Contains("id=\"head-1\"") && html.Contains("href=\"#head-1\""), "якорь «head-1» есть и в теле, и в оглавлении");
            Check(html.Contains("id=\"a--a\"") && html.Contains("id=\"b--b\""), "якоря топиков в теле издания совпадают с заголовками навигации");
        });

        // Заголовки одного топика: корневой title и title вложенных section/sectiondiv с id; без id — пропускается.
        var docRoot = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(docRoot);
        try
        {
            File.WriteAllText(Path.Combine(docRoot, "t.dita"),
                "<topic id=\"root\"><title>Корень</title><body>" +
                "<section id=\"s1\"><title>Раздел один</title><p>x</p>" +
                "<sectiondiv id=\"d1\"><title>Блок</title><section id=\"s2\"><title>Вложенный</title><p>y</p></section></sectiondiv>" +
                "</section>" +
                "<section><title>Без id</title><p>z</p></section>" +
                "<section id=\"s3\"><title>Раздел три</title><p>w</p></section>" +
                "</body></topic>");
            var project = new DitaProject(docRoot);
            project.Scan();
            var publisher = new HtmlPublisher(project);
            var document = project.GetDocument(Path.Combine(docRoot, "t.dita"));
            var headings = publisher.GetTopicPreviewHeadings(document);
            Check(headings.Select(h => (h.Id, h.Title, h.Level)).SequenceEqual(new[]
                {
                    ("root", "Корень", 1),
                    ("s1", "Раздел один", 2),
                    ("d1", "Блок", 3),
                    ("s2", "Вложенный", 4),
                    ("s3", "Раздел три", 2)
                }),
                "заголовки топика: корень (уровень 1) и вложенные разделы с id по глубине, без id пропущен: " +
                string.Join(" | ", headings.Select(h => $"{h.Title}@{h.Id}#{h.Level}")));

            var html = publisher.RenderPreview(document);
            Check(html.Contains("id=\"root\"") && html.Contains("id=\"s1\"") && html.Contains("id=\"d1\"") && html.Contains("id=\"s2\"") && html.Contains("id=\"s3\""),
                "якоря заголовков топика совпадают с id в предпросмотре (SingleFileAnchors выключен — без префиксов)");
        }
        finally
        {
            try { Directory.Delete(docRoot, true); } catch { }
        }
    }
}
