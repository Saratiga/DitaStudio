using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

// Сноски Word из буфера обмена: пара «ссылка — определение», связанная по якорю, становится фразовым fn.
internal static partial class CoreChecks
{
    private const string WordFootnotes = """
        <html><body>
        <!--StartFragment-->
        <p class=MsoNormal>Первый<sup><a href="#_ftn1" name="_ftnref1">[1]</a></sup> и второй<sup><a href="#_ftn2">[2]</a></sup>.</p>
        <div style='mso-element:footnote-list'>
          <div style='mso-element:footnote' id=ftn1>
            <p class=MsoFootnoteText><a href="#_ftnref1" name="_ftnref1">[1]</a> Сноска <b>один</b>.</p>
          </div>
          <div style='mso-element:footnote' id=ftn2>
            <p class=MsoFootnoteText><a href="#_ftnref2">[2]</a> Сноска два.</p>
          </div>
        </div>
        <!--EndFragment-->
        </body></html>
        """;

    internal static void FootnoteTests()
    {
        Section("Сноски Word в буфере обмена");

        var converted = FootnoteHtml.Convert(WordFootnotes);
        Check(converted.Error is null && converted.HadFootnotes, "Word-разметка распознана без ошибки");
        Check(converted.Blocks.Count == 1, "один абзац в результате: " + converted.Blocks.Count);
        var paragraph = converted.Blocks.Single();
        var fns = paragraph.Descendants().Where(n => n.Name == "fn").ToList();
        Check(paragraph.Name == "p" && fns.Count == 2, "два определения стали двумя fn в абзаце");
        Check(paragraph.ElementChildren().Count(n => n.Name == "p") == 0, "определения сносок не остались отдельными абзацами");
        var firstFn = fns[0];
        Check(firstFn.InnerText.Contains("Сноска один") && !firstFn.InnerText.Contains("[1]"),
            "содержимое сноски перенесено, номер и обратная ссылка убраны");
        Check(firstFn.Descendants().Any(n => n.Name == "b" && n.InnerText == "один"), "оформление внутри сноски сохранено");
        Check(!fns.SelectMany(f => f.DescendantsAndSelf()).Any(n => n.Name == "xref"), "обратная ссылка не стала xref");
        Check(paragraph.InnerText.Contains("Первый") && paragraph.InnerText.Contains("и второй"), "текст вокруг сносок сохранён");

        // --- Обычная ссылка остаётся xref, обратная ссылка определения — нет.
        var mixed = FootnoteHtml.Convert(
            "<p>См. <a href=\"https://example.com/docs\">документацию</a> и <sup><a href=\"#_ftn1\">[1]</a></sup>.</p>" +
            "<div style='mso-element:footnote' id=ftn1><p class=MsoFootnoteText><a href=\"#_ftnref1\">[1]</a> Пояснение.</p></div>");
        Check(mixed.Error is null && mixed.HadFootnotes, "обычная ссылка со сноской — без ошибки");
        var mixedParagraph = mixed.Blocks.Single();
        var xref = mixedParagraph.Descendants().FirstOrDefault(n => n.Name == "xref");
        Check(xref is not null && xref.GetAttribute("href") == "https://example.com/docs" &&
              xref.GetAttribute("scope") == "external" && xref.GetAttribute("format") == "html" &&
              xref.InnerText == "документацию", "обычная ссылка осталась xref с атрибутами");
        var mixedFn = mixedParagraph.Descendants().Single(n => n.Name == "fn");
        Check(mixedFn.InnerText.Contains("Пояснение") && !mixedFn.DescendantsAndSelf().Any(n => n.Name == "xref"),
            "обратная ссылка в определении не стала xref");

        // --- Повторная ссылка на одно определение — вторая fn с тем же текстом (копия).
        var repeated = FootnoteHtml.Convert(
            "<p>Раз<sup><a href=\"#_ftn1\">[1]</a></sup> и два<sup><a href=\"#_ftn1\">[1]</a></sup>.</p>" +
            "<div style='mso-element:footnote' id=ftn1><p><a href=\"#_ftnref1\">[1]</a> Общая сноска.</p></div>");
        Check(repeated.Error is null && repeated.HadFootnotes, "повторная ссылка — без ошибки");
        var repeatedFns = repeated.Blocks.Single().Descendants().Where(n => n.Name == "fn").ToList();
        Check(repeatedFns.Count == 2, "повторная ссылка даёт вторую fn: " + repeatedFns.Count);
        Check(repeatedFns.All(f => f.InnerText.Contains("Общая сноска")) && !ReferenceEquals(repeatedFns[0], repeatedFns[1]),
            "обе fn с тем же текстом, это копии");

        // --- Ссылка на отсутствующее определение — ошибка, а не обычная гиперссылка.
        var missing = FootnoteHtml.Convert("<p>Текст<sup><a href=\"#_ftn99\">[99]</a></sup>.</p>");
        Check(missing.HadFootnotes && missing.Error is not null && missing.Blocks.Count == 0,
            "ссылка на отсутствующее определение — ошибка: " + missing.Error);

        // --- Определение без ссылки — ошибка.
        var orphan = FootnoteHtml.Convert("<p>Текст.</p><div style='mso-element:footnote' id=ftn1><p>Лишняя.</p></div>");
        Check(orphan.HadFootnotes && orphan.Error is not null && orphan.Blocks.Count == 0,
            "определение без ссылки — ошибка: " + orphan.Error);

        // --- Ссылка внутри распознанного определения — пересекающиеся диапазоны: ошибка, а не исключение.
        var refInsideDef = FootnoteHtml.Convert(
            "<p>Текст<sup><a href=\"#_ftn1\">[1]</a></sup>.</p>" +
            "<div style='mso-element:footnote' id=ftn1><p>Определение со ссылкой <a href=\"#_ftn2\">[2]</a>.</p></div>" +
            "<div style='mso-element:footnote' id=ftn2><p>Вторая.</p></div>");
        Check(refInsideDef.HadFootnotes && refInsideDef.Error is not null && refInsideDef.Blocks.Count == 0,
            "ссылка внутри определения сноски — ошибка без исключения: " + refInsideDef.Error);

        // --- Вложенные распознанные определения — пересекающиеся диапазоны: ошибка, а не исключение.
        var nestedDefs = FootnoteHtml.Convert(
            "<p>Текст<sup><a href=\"#_ftn1\">[1]</a></sup> и <sup><a href=\"#_ftn2\">[2]</a></sup>.</p>" +
            "<div style='mso-element:footnote' id=ftn1><p>Внешняя." +
            "<div style='mso-element:footnote' id=ftn2><p>Вложенная.</p></div></p></div>");
        Check(nestedDefs.HadFootnotes && nestedDefs.Error is not null && nestedDefs.Blocks.Count == 0,
            "вложенные определения сносок — ошибка без исключения: " + nestedDefs.Error);

        // --- Несколько абзацев в определении.
        var multi = FootnoteHtml.Convert(
            "<p>Текст<sup><a href=\"#_ftn1\">[1]</a></sup>.</p>" +
            "<div style='mso-element:footnote' id=ftn1><p>Первый абзац сноски.</p><p>Второй абзац <b>сноски</b>.</p></div>");
        Check(multi.Error is null && multi.HadFootnotes, "несколько абзацев в определении — без ошибки");
        var multiFn = multi.Blocks.Single().Descendants().Single(n => n.Name == "fn");
        Check(multiFn.ElementChildren().Count(n => n.Name == "p") == 2, "два абзаца остались в fn: " + multiFn.ElementChildren().Count());
        Check(multiFn.Descendants().Any(n => n.Name == "b" && n.InnerText == "сноски"), "оформление во втором абзаце сноски сохранено");

        // --- Обычный HTML без сносок — не трогаем.
        var plain = FootnoteHtml.Convert("<p>Обычный <b>текст</b> без сносок и <a href=\"https://x.test\">ссылка</a>.</p>");
        Check(plain.Error is null && !plain.HadFootnotes, "без сносок — HadFootnotes=false");
        Check(plain.Blocks.Count == 1 && plain.Blocks[0].Name == "p" && plain.Blocks[0].Descendants().Any(n => n.Name == "xref"),
            "обычный HTML прошёл как есть, ссылка осталась xref");
        Check(!plain.Blocks[0].Descendants().Any(n => n.Name == "fn"), "сносок не появилось");

        var bookmark = FootnoteHtml.Convert("<p>Текст<a name=\"anchor\">якорь</a> и <a href=\"#section\">раздел</a>.</p>");
        Check(bookmark.Error is null && !bookmark.HadFootnotes && !bookmark.Blocks[0].Descendants().Any(n => n.Name == "fn"),
            "якорь и внутренняя ссылка — не сноски");
        Check(bookmark.Blocks[0].Descendants().Any(n => n.Name == "xref" && n.GetAttribute("href") == "#section"),
            "обычная внутренняя ссылка не затронута");

        // --- Результат проходит валидатор без ошибок.
        var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        foreach (var block in converted.Blocks)
        {
            body.Add(block);
        }

        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(issue => issue.Severity == IssueSeverity.Error).ToList();
        Check(errors.Count == 0, "результат проходит валидатор: " + string.Join("; ", errors.Select(e => e.Message)));
    }
}
