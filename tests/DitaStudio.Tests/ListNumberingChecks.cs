using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

// Библиотека нумерации нумерованного списка: класс number-… на ol — свой формат чисел для «Автора», CSS и DOCX.
internal static partial class CoreChecks
{
    internal static void ListNumberingTests()
    {
        Section("Нумерация нумерованного списка");

        Check(ListNumberings.All.Count == 8, "в библиотеке восемь вариантов, как в Word: " + ListNumberings.All.Count);
        Check(ListNumberings.All.Select(s => s.Token).Distinct(StringComparer.Ordinal).Count() == ListNumberings.All.Count, "классы уникальны");
        Check(ListNumberings.All.All(s => s.Token.StartsWith(ListNumberings.Prefix, StringComparison.Ordinal)), "классы начинаются с number-");
        Check(ListNumberings.All.All(s => s.Label.Length > 0), "у каждого варианта есть название для меню");
        Check(ListNumberings.All.Select(s => s.Text).SequenceEqual(new[] { "", "1.", "1)", "I.", "A.", "a)", "a.", "i." }),
            "варианты как на картинке: нет, 1., 1), I., A., a), a., i.");

        var doc = DitaDocument.Parse("<topic id=\"t\"><title>T</title><body>" +
            "<ol outputclass=\"rev number-upper-roman\"><li>Раз</li></ol><ol><li>Два</li></ol></body></topic>");
        var lists = doc.Root.Descendants().Where(n => n.Name == "ol").ToList();
        Check(ListNumberings.For(lists[0])?.Token == "number-upper-roman" && ListNumberings.For(lists[1]) is null,
            "вид нумерации читается из класса рядом с другими классами, без класса — обычная");
        Check(ListNumberings.FormatNumber(3, ListNumberings.For(lists[0])) == "III.", "римские: 3 → III.");
        Check(ListNumberings.FormatNumber(3, null) == "3.", "без класса — обычная нумерация 3.");
        Check(ListNumberings.FormatNumber(2, ListNumberings.All.First(s => s.Token == "number-lower-alpha-paren")) == "b)",
            "буквы в скобках: 2 → b)");
        Check(ListNumberings.FormatNumber(1, ListNumberings.All.First(s => s.Token == "number-none")) == string.Empty,
            "«нет» — номер не выводится");

        Check(Assets.StyleSheet.Contains("ol.number-decimal > li { list-style-type: decimal; }"),
            "CSS публикации: 1. — десятичная");
        Check(Assets.StyleSheet.Contains("@counter-style dita-decimal-paren") && Assets.StyleSheet.Contains("suffix: \") \";"),
            "CSS публикации: 1) — свой счётчик со скобкой");
        Check(Assets.StyleSheet.Contains("ol.number-upper-roman > li { list-style-type: upper-roman; }"),
            "CSS публикации: I. — римские");
        Check(Assets.StyleSheet.Contains("ol.number-none > li { list-style-type: none; }"),
            "CSS публикации: «нет» — без номера");

        WithProject(new Dictionary<string, string>
        {
            ["m.dita"] = "<concept id=\"m\"><title>Нумерация</title><conbody>" +
                         "<ol outputclass=\"number-upper-roman\"><li>Первый</li><li>Второй</li></ol>" +
                         "<ol outputclass=\"number-none\"><li>Без номера</li></ol></conbody></concept>",
            ["guide.ditamap"] = "<map><title>К</title><topicref href=\"m.dita\"/></map>"
        }, (root, project) =>
        {
            var html = new HtmlPublisher(project).Publish(Path.Combine(root, "guide.ditamap"),
                new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true });
            var page = File.ReadAllText(html.EntryFile);
            Check(page.Contains("number-upper-roman") && page.Contains("number-none"), "HTML: классы нумерации попали в разметку");

            var outFile = Path.Combine(root, "m.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "guide.ditamap"), new PublishOptions(), outFile);
            CheckValidDocx(outFile, "DOCX с библиотекой нумерации");
            using var package = WordprocessingDocument.Open(outFile, false);
            var abstracts = package.MainDocumentPart!.NumberingDefinitionsPart!.Numbering!.Elements<W.AbstractNum>().ToList();
            Check(abstracts.Any(a => a.Elements<W.Level>().Any(l =>
                    l.NumberingFormat?.Val?.Value == W.NumberFormatValues.UpperRoman && l.LevelText?.Val?.Value == "%1.")),
                "DOCX: I., II. — формат upperRoman и текст «%1.»");
            Check(abstracts.Any(a => a.Elements<W.Level>().Any(l => l.NumberingFormat?.Val?.Value == W.NumberFormatValues.None)),
                "DOCX: «нет» — без номера");
        });
    }
}
