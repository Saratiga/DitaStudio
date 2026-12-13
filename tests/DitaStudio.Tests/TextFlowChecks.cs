using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;

namespace DitaStudio.Tests;

// Неразрывный пробел (U+00A0, Ctrl+Shift+Пробел): слова не должны разрываться при переносе ни в Word, ни в HTML/PDF.
internal static partial class CoreChecks
{
    /// <summary>Неразрывный пробел доходит до DOCX и HTML как U+00A0, а не как обычный пробел.</summary>
    internal static void NonBreakingSpaceTests()
    {
        Section("Неразрывный пробел");

        WithProject(new Dictionary<string, string>
        {
            ["n.dita"] = "<concept id=\"n\"><title>Установка</title><conbody>" +
                         "<p>установить\u00A0программу и 10\u00A0м кабеля</p></conbody></concept>",
            ["guide.ditamap"] = "<map><title>К</title><topicref href=\"n.dita\"/></map>"
        }, (root, project) =>
        {
            var outFile = Path.Combine(root, "n.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "guide.ditamap"), new PublishOptions(), outFile);
            CheckValidDocx(outFile, "DOCX с неразрывным пробелом");
            using (var package = WordprocessingDocument.Open(outFile, false))
            {
                var text = package.MainDocumentPart!.Document.Body!.InnerText;
                Check(text.Contains("установить\u00A0программу") && text.Contains("10\u00A0м"),
                    "DOCX: неразрывный пробел сохранён — слова не разрываются при переносе: " +
                    text.Replace('\u00A0', '·'));
                Check(!text.Contains("установить программу"), "DOCX: неразрывный пробел не стал обычным пробелом");
            }

            var html = new HtmlPublisher(project).Publish(Path.Combine(root, "guide.ditamap"),
                new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true });
            var page = File.ReadAllText(html.EntryFile);
            Check(page.Contains("установить\u00A0программу"), "HTML/PDF: неразрывный пробел на месте");
        });
    }
}
