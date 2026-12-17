using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void VisibleContentTests()
    {
        Section("Пустые строки не попадают в конвертацию и предпросмотр");

        var empty = DitaNode.Element("p");
        empty.Add(DitaNode.Text("   "));
        var withImage = DitaNode.Element("p");
        var image = DitaNode.Element("image");
        image.SetAttribute("href", "a.png");
        withImage.Add(image);
        var pre = DitaNode.Element("pre");
        pre.Add(DitaNode.Text("  \n\n  "));
        var table = DitaNode.Element("table");
        var tgroup = DitaNode.Element("tgroup");
        var tbody = DitaNode.Element("tbody");
        var row = DitaNode.Element("row");
        var cell = DitaNode.Element("entry");
        row.Add(cell);
        tbody.Add(row);
        tgroup.Add(tbody);
        table.Add(tgroup);

        Check(VisibleContent.IsEmptyTextBlock(empty), "p из пробелов — пустой текстовый блок");
        Check(!VisibleContent.IsEmptyTextBlock(withImage), "p с image не пуст");
        Check(VisibleContent.IsSkippable(empty), "пустой p пропускается рендерером");
        Check(!VisibleContent.IsSkippable(withImage), "p с картинкой не пропускается");
        Check(!VisibleContent.IsSkippable(pre), "pre с пробелами/пустыми строками кода сохраняется");
        Check(!VisibleContent.IsSkippable(table), "таблица сохраняет структуру, даже если ячейки пустые");
        Check(!VisibleContent.IsEmptyTextBlock(cell), "ячейка таблицы — не «пустая строка»");

        var root = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // Минимальный PNG 1×1 — чтобы абзац с картинкой не оставался пустым (файла нет — картинка не рисуется).
            File.WriteAllBytes(Path.Combine(root, "a.png"), Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="));
            File.WriteAllText(Path.Combine(root, "t.dita"), """
                <concept id="t"><title>T</title><conbody>
                <p></p><p>   </p><p><image href="a.png"/></p>
                <pre>  </pre>
                <table><tgroup cols="1"><tbody><row><entry></entry></row></tbody></tgroup></table>
                </conbody></concept>
                """);
            var project = new DitaProject(root);
            project.Scan();
            var doc = project.TryGetDocument(Path.Combine(root, "t.dita"))!;

            var html = new HtmlPublisher(project).RenderPreview(doc);
            Check(!html.Contains("<p></p>", StringComparison.Ordinal) &&
                  !html.Contains("<p>   </p>", StringComparison.Ordinal),
                "HTML-предпросмотр не выводит пустые p");
            Check(html.Contains("<pre", StringComparison.Ordinal), "HTML сохраняет pre");

            var docxPath = Path.Combine(root, "t.docx");
            File.WriteAllText(Path.Combine(root, "m.ditamap"), "<map><title>M</title><topicref href=\"t.dita\"/></map>");
            project.Scan();
            // Без титула и оглавления — чтобы их служебные абзацы-разделители не мешали проверке пустых строк.
            project.SetDocxLayout(new DocxLayout { TitlePage = false, TableOfContents = false });
            new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), new PublishOptions { Language = "ru" }, docxPath);
            using var docx = WordprocessingDocument.Open(docxPath, false);
            var body = docx.MainDocumentPart!.Document.Body!;
            var paragraphs = body.Elements<W.Paragraph>().ToList();
            Check(!paragraphs.Any(p => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value == "BodyText" &&
                                      string.IsNullOrWhiteSpace(p.InnerText) &&
                                      !p.Descendants<W.Drawing>().Any() &&
                                      !p.Descendants<W.FootnoteReference>().Any()),
                "DOCX не содержит отдельных пустых абзацев BodyText (пустые p пропущены)");
            Check(paragraphs.Any(p => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value == "CodeBlock"),
                "DOCX сохраняет pre");
            Check(body.Elements<W.Table>().Any(), "DOCX сохраняет таблицу");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
