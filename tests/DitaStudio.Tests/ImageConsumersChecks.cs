using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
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

            var html = new HtmlRenderer(project, new RenderOptions
            {
                MarkMissingImages = true,
                ImageSource = absolute => absolute.Replace('\\', '/')
            }).RenderTopic(document, document.Root);
            Check(!html.Contains("Картинка не найдена") && html.Contains("pic.png"),
                "HTML находит старую ссылку от корня проекта и не рисует «Картинка не найдена»");

            var issues = RefResolver.ValidateReferences(project, document);
            Check(!issues.Any(i => i.Message.Contains("pic.png", StringComparison.OrdinalIgnoreCase)),
                "проверка ссылок не считает старую root-относительную картинку отсутствующей: " +
                string.Join("; ", issues.Select(i => i.Message)));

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
