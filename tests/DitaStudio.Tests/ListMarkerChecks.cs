using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

// Маркеры маркированного списка: набор классов marker-…, знак в «Авторе», CSS для HTML/PDF и маркер Word в DOCX.
internal static partial class CoreChecks
{
    /// <summary>Свои маркеры маркированного списка (кружок, тире, галочка…) — класс на ul, общий набор для всех выходов.</summary>
    internal static void ListMarkerTests()
    {
        Section("Маркеры маркированного списка");

        Check(ListMarkers.All.Count >= 12, "маркеров не меньше дюжины: " + ListMarkers.All.Count);
        Check(ListMarkers.All.Select(m => m.Token).Distinct(StringComparer.Ordinal).Count() == ListMarkers.All.Count, "классы маркеров уникальны");
        Check(ListMarkers.All.All(m => m.Token.StartsWith(ListMarkers.Prefix, StringComparison.Ordinal)), "классы начинаются с marker-");
        Check(ListMarkers.All.All(m => m.Label.Length > 0), "у каждого маркера есть название для меню");
        Check(ListMarkers.All.Single(m => m.Token == "marker-none").Text.Length == 0, "есть «без маркера»");

        var doc = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody>" +
            "<ul outputclass=\"rev marker-check\"><li>Раз</li></ul><ul><li>Два</li></ul></conbody></concept>");
        var lists = doc.Root.Descendants().Where(n => n.Name == "ul").ToList();
        Check(ListMarkers.For(lists[0])?.Text == "\u2713", "маркер читается из класса рядом с другими классами");
        Check(ListMarkers.For(lists[0])?.Token == "marker-check" && ListMarkers.For(lists[1]) is null, "без класса — обычный маркер");

        Check(Assets.StyleSheet.Contains("ul.marker-check > li::marker"), "CSS публикации: свой знак — через ::marker");
        Check(Assets.StyleSheet.Contains("ul.marker-square > li { list-style-type: square; }"), "CSS публикации: стандартный вид — list-style-type");
        Check(Assets.StyleSheet.Contains("ul.marker-none > li { list-style-type: none; }"), "CSS публикации: «без маркера»");

        WithProject(new Dictionary<string, string>
        {
            ["m.dita"] = "<concept id=\"m\"><title>Маркеры</title><conbody><ul outputclass=\"marker-check\"><li>Проверено</li><li>Ещё</li></ul></conbody></concept>",
            ["guide.ditamap"] = "<map><title>К</title><topicref href=\"m.dita\"/></map>"
        }, (root, project) =>
        {
            var html = new HtmlPublisher(project).Publish(Path.Combine(root, "guide.ditamap"),
                new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true });
            var page = File.ReadAllText(html.EntryFile);
            Check(page.Contains("marker-check"), "HTML: класс маркера попал в разметку списка");

            var outFile = Path.Combine(root, "m.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "guide.ditamap"), new PublishOptions(), outFile);
            CheckValidDocx(outFile, "DOCX с маркером списка");
            using var package = WordprocessingDocument.Open(outFile, false);
            var levels = package.MainDocumentPart!.NumberingDefinitionsPart!.Numbering!
                .Elements<W.AbstractNum>().SelectMany(a => a.Elements<W.Level>()).ToList();
            Check(levels.Any(l => l.LevelText?.Val?.Value == "\u2713"), "DOCX: маркер «✓» стал маркером списка Word: " +
                string.Join(", ", levels.Select(l => l.LevelText?.Val?.Value).Where(v => !string.IsNullOrEmpty(v)).Distinct()));
        });
    }
}
