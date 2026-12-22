using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void WordColorTests()
    {
        Section("Цвет текста Word: канонический color-rrggbb");
        Check(TextFormatting.ColorToken("#12aB34") == "color-12ab34" &&
              TextFormatting.ColorToken("#C00000") == "color-red" &&
              TextFormatting.ColorToken("#12") is null && TextFormatting.ColorToken("red") is null,
            "свой цвет — color-rrggbb; именованный RGB получает именованный класс; мусор — null");
        Check(TextFormatting.ParseColorToken("color-12ab34") == "#12AB34" &&
              TextFormatting.ParseColorToken("color-red") == "#C00000" &&
              TextFormatting.ParseColorToken("color-12AB34") is null &&
              TextFormatting.ParseColorToken("color-abc") is null &&
              TextFormatting.ParseColorToken("mark-12ab34") is null,
            "разбирается именованный и канонический нижний hex; верхний и неполный — не класс");
        Check(TextFormatting.IsCustomColor("color-12ab34") && !TextFormatting.IsCustomColor("color-red") &&
              TextFormatting.CustomColorCss("color-12ab34") == "color: #12AB34" &&
              TextFormatting.CustomClassCss("color-12ab34") == "color: #12AB34" &&
              TextFormatting.CustomClassCss("color-red") is null,
            "методы публикации узнают только новый цвет; именованному хватает встроенного CSS");

        var node = DitaNode.Element("ph");
        node.SetAttribute("outputclass", "color-red size-14");
        Check(TextFormatting.ColorOf(node) == "#C00000" &&
              TextFormatting.SetToken(node, TextFormatting.ColorPrefix, TextFormatting.ColorToken("#12ab34")!) &&
              TextFormatting.ColorOf(node) == "#12AB34" && TextFormatting.SizeOf(node) == 14,
            "новый класс заменяет именованный и не трогает размер");
        Check(TextFormatting.SetToken(node, TextFormatting.ColorPrefix, TextFormatting.ColorToken("#C00000")!) &&
              node.GetAttribute("outputclass") == "size-14 color-red",
            "именованный класс так же заменяет hex-класс");

        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = """
                <topic id="t"><title>Т</title><body>
                <p>Цвет: <ph outputclass="color-12ab34">свой</ph>, <ph outputclass="color-red">имя</ph>.</p>
                </body></topic>
                """,
            ["m.ditamap"] = "<map><title>М</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            var map = Path.Combine(root, "m.ditamap");
            var html = File.ReadAllText(new HtmlPublisher(project).Publish(
                map, new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true }).EntryFile);
            Check(html.Contains("color-12ab34") && html.Contains("style=\"color: #12AB34\""),
                "HTML: свой цвет остаётся классом и получает значение в style");

            var docx = Path.Combine(root, "d.docx");
            new DocxPublisher(project).Publish(map, new PublishOptions { Language = "ru" }, docx);
            CheckValidDocx(docx, "цвет текста color-rrggbb");
            using var document = WordprocessingDocument.Open(docx, false);
            var styles = document.MainDocumentPart!.StyleDefinitionsPart!.Styles!.Elements<Style>().ToList();
            var run = document.MainDocumentPart.Document.Body!.Descendants<W.Run>().First(r => r.InnerText == "свой");
            var style = styles.FirstOrDefault(s => s.StyleId?.Value == run.RunProperties?.RunStyle?.Val?.Value);
            Check(style?.StyleRunProperties?.Color?.Val?.Value == "12AB34",
                "DOCX: производный стиль знаков несёт цвет 12AB34");
        });
    }
}
