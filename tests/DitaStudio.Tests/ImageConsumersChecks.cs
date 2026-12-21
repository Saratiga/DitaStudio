using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;
using DitaStudio.Docx;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void ImageConsumersTests()
    {
        Section("Единый резолвер картинок в HTML, DOCX и проверке");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioImageConsumers", Guid.NewGuid().ToString("N"));
        var concepts = Path.Combine(root, "concepts");
        var pictures = Path.Combine(root, "Рисунки");
        Directory.CreateDirectory(concepts);
        Directory.CreateDirectory(pictures);
        try
        {
            File.WriteAllBytes(Path.Combine(pictures, "pic.png"), BuildMinimalPng(20, 10));
            var docPath = Path.Combine(concepts, "topic.dita");
            File.WriteAllText(docPath,
                "<concept id=\"t\"><title>T</title><conbody><p><image href=\"Рисунки/pic.png\" alt=\"Схема\"/></p></conbody></concept>");
            File.WriteAllText(Path.Combine(root, "guide.ditamap"), "<map><title>K</title><topicref href=\"concepts/topic.dita\"/></map>");
            var project = new DitaProject(root);
            project.Scan();
            var document = project.GetDocument(docPath);

            string? resolvedSource = null;
            var expectedImage = Path.GetFullPath(Path.Combine(pictures, "pic.png"));
            var expectedSrc = expectedImage.Replace('\\', '/');
            var html = new HtmlRenderer(project, new RenderOptions
            {
                MarkMissingImages = true,
                ImageSource = absolute =>
                {
                    resolvedSource = absolute;
                    return absolute.Replace('\\', '/');
                }
            }).RenderTopic(document, document.Root);
            Check(!html.Contains("Картинка не найдена"),
                "HTML находит старую ссылку от корня проекта и не рисует «Картинка не найдена»");
            Check(resolvedSource is not null &&
                  string.Equals(Path.GetFullPath(resolvedSource), expectedImage, StringComparison.OrdinalIgnoreCase),
                "HTML передаёт в ImageSource фактический абсолютный путь картинки: " + (resolvedSource ?? "null"));
            Check(html.Contains("src=\"" + expectedSrc + "\"", StringComparison.Ordinal),
                "HTML выводит в src разрешённый абсолютный путь через ImageSource: " + html);
            Check(!html.Contains("src=\"Рисунки/pic.png\"", StringComparison.Ordinal),
                "HTML не оставляет старый root-относительный href как src");

            var issues = RefResolver.ValidateReferences(project, document);
            Check(issues.Count == 0,
                "проверка ссылок не считает старую root-относительную картинку отсутствующей: " +
                string.Join("; ", issues.Select(i => i.Message)));

            const string conceptWithImage =
                "<concept id=\"u\"><title>U</title><conbody><p><image href=\"{0}\"/></p></conbody></concept>";
            foreach (var (label, href) in new[]
                     {
                         ("data:", "data:image/png;base64,AAAA"),
                         ("file:", new Uri(Path.Combine(pictures, "pic.png")).AbsoluteUri),
                         ("другой абсолютный URI", "urn:example:pic")
                     })
            {
                var uriDoc = DitaDocument.Parse(string.Format(conceptWithImage, href));
                uriDoc.FilePath = docPath;
                var uriIssues = RefResolver.ValidateReferences(project, uriDoc);
                Check(uriIssues.Count == 0,
                    $"нелокальный источник картинки {label} не считается отсутствующим файлом: " +
                    string.Join("; ", uriIssues.Select(i => i.Message)));
            }

            var missingDoc = DitaDocument.Parse(string.Format(conceptWithImage, "missing.png"));
            missingDoc.FilePath = docPath;
            var missingIssues = RefResolver.ValidateReferences(project, missingDoc);
            Check(missingIssues.Any(i => i.Severity == IssueSeverity.Error &&
                                         i.Message.Contains("missing.png", StringComparison.OrdinalIgnoreCase)),
                "локальная отсутствующая картинка по-прежнему даёт ошибку проверки ссылок");

            var outFile = Path.Combine(root, "out.docx");
            var result = new DocxPublisher(project).Publish(Path.Combine(root, "guide.ditamap"),
                new PublishOptions { Language = "ru" }, outFile);
            Check(result.Warnings.Count == 0, "DOCX публикует старую картинку без предупреждения: " + string.Join("; ", result.Warnings));
            using (var word = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(outFile, false))
            {
                var drawings = word.MainDocumentPart!.Document.Body!
                    .Descendants<DocumentFormat.OpenXml.Drawing.Wordprocessing.Inline>().ToList();
                Check(drawings.Count == 1, "картинка встроена в DOCX через общий резолвер");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
