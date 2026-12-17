using System.Text.RegularExpressions;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void TextPresentationTests()
    {
        Section("Выравнивание по ширине: основной текст и исключения");

        var p = DitaNode.Element("p");
        var li = DitaNode.Element("li");
        var shortdesc = DitaNode.Element("shortdesc");
        var title = DitaNode.Element("title");
        var pre = DitaNode.Element("pre");
        var table = DitaNode.Element("table");
        var tgroup = DitaNode.Element("tgroup");
        var entry = DitaNode.Element("entry");
        table.Add(tgroup);
        tgroup.Add(entry);

        Check(TextPresentationRules.ShouldJustify(p, null), "p выравнивается по ширине по умолчанию");
        Check(TextPresentationRules.ShouldJustify(li, null), "li выравнивается по ширине");
        Check(TextPresentationRules.ShouldJustify(shortdesc, null), "shortdesc выравнивается по ширине");
        Check(!TextPresentationRules.ShouldJustify(title, null), "заголовок не растягивается");
        Check(!TextPresentationRules.ShouldJustify(pre, null), "код/листинг не растягивается");
        Check(!TextPresentationRules.ShouldJustify(entry, null), "ячейка таблицы не растягивается по ширине абзаца");
        Check(!TextPresentationRules.ShouldJustify(p, "align-left"), "явное align-left сильнее правила");
        Check(!TextPresentationRules.ShouldJustify(p, "align-center"), "явное align-center сильнее правила");
        Check(TextPresentationRules.ShouldJustify(p, "align-justify"), "явное align-justify оставляет выравнивание");

        Check(Assets.StyleSheet.Contains("text-align: justify", StringComparison.Ordinal),
            "базовый CSS публикации содержит выравнивание по ширине");
        Check(Assets.StyleSheet.Contains("main table", StringComparison.Ordinal),
            "базовый CSS явно исключает таблицы из общего правила");

        BodyTextJustificationCssChecks();
        BodyTextJustificationExportChecks();
    }

    private static string CssSelectorTextOfRule(string css, string declaration, string selectorPart)
    {
        var withoutComments = Regex.Replace(css, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        foreach (Match match in Regex.Matches(withoutComments, @"(?s)([^{}]+)\{([^{}]*)\}"))
        {
            var selectors = match.Groups[1].Value;
            var declarations = match.Groups[2].Value;
            if (selectors.Contains(selectorPart, StringComparison.Ordinal) &&
                declarations.Contains(declaration, StringComparison.Ordinal))
            {
                return selectors;
            }
        }

        return string.Empty;
    }

    private static void BodyTextJustificationCssChecks()
    {
        var justify = CssSelectorTextOfRule(Assets.StyleSheet, "text-align: justify", "main .note");
        Check(justify.Length > 0,
            "базовый CSS: правило justify включает примечания и другие блочные контейнеры основного текста");

        foreach (var selector in new[] { "main p", "main li", "main dd", "main dt", "main section", "main blockquote" })
        {
            Check(justify.Contains(selector, StringComparison.Ordinal), "базовый CSS: justify для " + selector);
        }

        var classSelectors = new[]
        {
            "main .shortdesc", "main .cmd", "main .note", "main .abstract",
            "main .info", "main .stepxmp", "main .stepresult", "main .steptroubleshooting", "main .tutorialinfo",
            "main .div", "main .bodydiv", "main .conbodydiv", "main .refbodydiv", "main .sectiondiv", "main .itemgroup",
            "main .hazard .typeofhazard", "main .hazard .consequence", "main .hazard .howtoavoid"
        };
        var whereAt = justify.IndexOf(":where(", StringComparison.Ordinal);
        foreach (var selector in classSelectors)
        {
            Check(justify.Contains(selector, StringComparison.Ordinal), "базовый CSS: justify для " + selector);
        }

        Check(whereAt >= 0 && classSelectors.All(selector => justify.IndexOf(selector, StringComparison.Ordinal) > whereAt),
            "базовый CSS: классовые селекторы justify внутри :where — нулевая специфичность, align-* и CSS проекта перекрывают");
        Check(!justify.Contains("!important", StringComparison.Ordinal), "базовый CSS: justify без !important");
        Check(!Regex.IsMatch(justify, @"\bmain div\b"),
            "базовый CSS: нет общего main div — только классы конкретных блочных контейнеров");
        foreach (var excluded in new[]
                 {
                     "main .table-title", "main .generated-title", "main .draft-comment", "main .equation-block",
                     "main figcaption", "main pre"
                 })
        {
            Check(!justify.Contains(excluded, StringComparison.Ordinal), "базовый CSS: justify не задевает " + excluded);
        }

        var left = CssSelectorTextOfRule(Assets.StyleSheet, "text-align: left", "main table");
        Check(left.Length > 0,
            "базовый CSS: сброс выравнивания для заголовков, таблиц, кода и служебных блоков остался");
        foreach (var selector in new[]
                 {
                     "main h1", "main .title", "main figcaption", "main table *", "main pre", "main .codeblock",
                     "main .screen", "main .msgblock", "main .toc", "main .toc *", "main .related-links",
                     "main .related-links *", "main .index-terms", "main .index-terms *"
                 })
        {
            Check(left.Contains(selector, StringComparison.Ordinal), "базовый CSS: сброс влево для " + selector);
        }

        Check(Assets.StyleSheet.IndexOf(justify, StringComparison.Ordinal) <
              Assets.StyleSheet.IndexOf(left, StringComparison.Ordinal),
            "базовый CSS: сброс стоит после правила justify и перекрывает его потомком (table *, .toc * и т. п.)");

        var combined = Assets.StyleSheet + "\n" + TextFormatting.Css;
        Check(combined.IndexOf(".align-left { text-align: left; }", StringComparison.Ordinal) >
              combined.IndexOf(justify, StringComparison.Ordinal),
            "базовый CSS: встроенный класс align-left подключается после justify");
    }

    private static void BodyTextJustificationExportChecks()
    {
        WithProject(new Dictionary<string, string>
        {
            ["concept.dita"] = """
<concept id="c"><title>Концепт</title>
<shortdesc>Краткое описание.</shortdesc>
<conbody>
<p>Обычный абзац для проверки.</p>
<p outputclass="align-right">Абзац справа.</p>
<p>Текст со сноской<fn>Содержимое сноски.</fn>.</p>
<note>Текст примечания.</note>
<note outputclass="align-left">Примечание слева.</note>
<lq>Текст цитаты.</lq>
<lq outputclass="align-center">Цитата по центру.</lq>
<section><title>Раздел</title>Текст раздела.</section>
<div>Текст группы.</div>
<dl><dlentry><dt>Термин списка.</dt><dd>Толкование списка.</dd></dlentry></dl>
<ul><li>Пункт списка.</li></ul>
<table><title>Подпись таблицы.</title><tgroup cols="1"><tbody><row><entry>Ячейка таблицы.</entry></row></tbody></tgroup></table>
<pre>строка кода</pre>
</conbody></concept>
""",
            ["task.dita"] = """
<task id="t"><title>Задача</title><taskbody><steps><step><cmd>Команда шага.</cmd><info>Пояснение к шагу.</info><stepxmp>Пример к шагу.</stepxmp><stepresult>Результат шага.</stepresult></step></steps></taskbody></task>
""",
            ["glossary.dita"] = """
<glossentry id="g"><glossterm>Термин глоссария</glossterm><glossdef>Текст определения.</glossdef></glossentry>
""",
            ["map.ditamap"] = """
<map><title>Книга</title><topicref href="concept.dita"/><topicref href="task.dita"/><topicref href="glossary.dita"/></map>
"""
        }, (root, project) =>
        {
            var publisher = new HtmlPublisher(project);
            var conceptHtml = publisher.RenderPreview(project.TryGetDocument(Path.Combine(root, "concept.dita"))!);
            Check(conceptHtml.Contains("<p class=\"shortdesc\">Краткое описание.</p>", StringComparison.Ordinal),
                "HTML: shortdesc — p.shortdesc");
            Check(conceptHtml.Contains("<div class=\"note note\">", StringComparison.Ordinal),
                "HTML: note — div.note");
            Check(conceptHtml.Contains("<blockquote>Текст цитаты.</blockquote>", StringComparison.Ordinal),
                "HTML: lq — blockquote");
            Check(conceptHtml.Contains("<section class=\"section\">", StringComparison.Ordinal),
                "HTML: section — section.section");
            Check(conceptHtml.Contains("<div class=\"div\">Текст группы.</div>", StringComparison.Ordinal),
                "HTML: div — div.div");

            var taskHtml = publisher.RenderPreview(project.TryGetDocument(Path.Combine(root, "task.dita"))!);
            Check(taskHtml.Contains("<div class=\"cmd\">Команда шага.</div>", StringComparison.Ordinal),
                "HTML: cmd — div.cmd");
            Check(taskHtml.Contains("<div class=\"info\">Пояснение к шагу.</div>", StringComparison.Ordinal),
                "HTML: info — div.info");
            Check(taskHtml.Contains("<div class=\"stepxmp\">Пример к шагу.</div>", StringComparison.Ordinal),
                "HTML: stepxmp — div.stepxmp");
            Check(taskHtml.Contains("<div class=\"stepresult\">Результат шага.</div>", StringComparison.Ordinal),
                "HTML: stepresult — div.stepresult");

            var glossaryHtml = publisher.RenderPreview(project.TryGetDocument(Path.Combine(root, "glossary.dita"))!);
            Check(glossaryHtml.Contains("<div class=\"abstract\">Текст определения.</div>", StringComparison.Ordinal),
                "HTML: glossdef — div.abstract");

            project.SetDocxLayout(new DocxLayout { TitlePage = false, TableOfContents = false });
            var mapPath = Path.Combine(root, "map.ditamap");
            var outFile = Path.Combine(root, "body.docx");
            var result = new DocxPublisher(project).Publish(mapPath, new PublishOptions { Language = "ru" }, outFile);
            Check(result.Warnings.Count == 0,
                "DOCX: выравнивание основного текста без предупреждений: " + string.Join("; ", result.Warnings));
            CheckValidDocx(outFile, "выравнивание основного текста");

            using (var package = WordprocessingDocument.Open(outFile, false))
            {
                var body = package.MainDocumentPart!.Document.Body!;
                foreach (var (text, category) in new[]
                         {
                             ("Обычный абзац для проверки.", "p"),
                             ("Краткое описание.", "shortdesc"),
                             ("Текст примечания.", "note"),
                             ("Текст цитаты.", "lq"),
                             ("Текст раздела.", "section"),
                             ("Текст группы.", "div"),
                             ("Термин списка.", "dt"),
                             ("Толкование списка.", "dd"),
                             ("Пункт списка.", "li"),
                             ("Команда шага.", "cmd"),
                             ("Пояснение к шагу.", "info"),
                             ("Пример к шагу.", "stepxmp"),
                             ("Результат шага.", "stepresult"),
                             ("Текст определения.", "glossdef")
                         })
                {
                    var paragraph = DocxParagraph(body, text);
                    Check(DocxJustification(package, paragraph) == "both",
                        $"DOCX: {category} по умолчанию по ширине (получено {DocxJustification(package, paragraph) ?? "null"})");
                }

                var footnote = package.MainDocumentPart.FootnotesPart?.Footnotes?.Descendants<W.Paragraph>()
                    .FirstOrDefault(p => p.InnerText.Contains("Содержимое сноски.", StringComparison.Ordinal));
                Check(footnote is not null && DocxJustification(package, footnote) == "both",
                    "DOCX: текст сноски (fn) по умолчанию по ширине");

                Check(DocxJustification(package, DocxParagraph(body, "Концепт")) is not "both",
                    "DOCX: заголовок не выравнивается по ширине");
                Check(DocxJustification(package, DocxParagraph(body, "Подпись таблицы.")) is not "both",
                    "DOCX: подпись таблицы не выравнивается по ширине");
                Check(DocxJustification(package, DocxParagraph(body, "строка кода")) is not "both",
                    "DOCX: блок кода не выравнивается по ширине");
                Check(DocxJustification(package, DocxParagraph(body, "Ячейка таблицы.")) is not "both",
                    "DOCX: ячейка таблицы не выравнивается по ширине");

                Check(DocxJustification(package, DocxParagraph(body, "Абзац справа.")) == "right",
                    "DOCX: align-right сильнее правила по умолчанию");
                Check(DocxJustification(package, DocxParagraph(body, "Примечание слева.")) == "left",
                    "DOCX: align-left сильнее правила по умолчанию для примечания");
                Check(DocxJustification(package, DocxParagraph(body, "Цитата по центру.")) == "center",
                    "DOCX: align-center сильнее правила по умолчанию для цитаты");
            }

            File.WriteAllText(Path.Combine(root, "custom.css"), ".info { text-align: left; }\n.note { text-align: center; }\n");
            project.SetCustomCssPath("custom.css");
            var styledFile = Path.Combine(root, "styled.docx");
            var styled = new DocxPublisher(project).Publish(mapPath, new PublishOptions { Language = "ru" }, styledFile);
            Check(styled.Warnings.Count == 0,
                "DOCX: CSS проекта с text-align для info/note без предупреждений: " + string.Join("; ", styled.Warnings));
            CheckValidDocx(styledFile, "выравнивание из CSS проекта");
            using (var package = WordprocessingDocument.Open(styledFile, false))
            {
                var body = package.MainDocumentPart!.Document.Body!;
                Check(DocxJustification(package, DocxParagraph(body, "Пояснение к шагу.")) == "left",
                    "DOCX: CSS проекта .info { text-align: left } сильнее правила по умолчанию");
                Check(DocxJustification(package, DocxParagraph(body, "Текст примечания.")) == "center",
                    "DOCX: CSS проекта .note { text-align: center } сильнее правила по умолчанию");
                Check(DocxJustification(package, DocxParagraph(body, "Примечание слева.")) == "left",
                    "DOCX: align-left сильнее CSS проекта .note");
                Check(DocxJustification(package, DocxParagraph(body, "Обычный абзац для проверки.")) == "both",
                    "DOCX: CSS проекта для note не меняет выравнивание остальных абзацев");
            }
        });
    }
}
