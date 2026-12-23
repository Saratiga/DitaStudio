using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;
using DitaStudio.Docx;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void FirstLineFormattingTests()
    {
        Section("Первая строка: first-line-1_5 для всех p/title");
        var document = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="keep first-line-12">Тема</title>
              <shortdesc outputclass="first-line-12">Лид</shortdesc>
              <conbody>
                <p id="p1" product="A" outputclass="keep first-line-0_5 tail">Один.</p>
                <note><p>Два.</p></note>
                <ul><li><p outputclass="first-line-2">Три.</p></li></ul>
                <table>
                  <title outputclass="first-line-3">Таблица</title>
                  <tgroup cols="1"><colspec colname="c1"/><tbody><row><entry><p>Четыре.</p></entry></row></tbody></tgroup>
                </table>
                <fig><title>Рисунок</title><image href="a.png"/></fig>
                <p outputclass="first-line-x">Пятый.</p>
                <p outputclass="first-line-1_5">Уже с нужным.</p>
              </conbody>
            </concept>
            """);
        var root = document.Root;
        var p1 = root.Descendants().Single(n => n.GetAttribute("id") == "p1");
        var shortdesc = root.FirstElement("shortdesc")!;
        var all = root.DescendantsAndSelf().Where(n => n.Kind == NodeKind.Element && (n.Name == "p" || n.Name == "title")).ToList();
        var targets = ParagraphFormatting.FirstLineTargets(document, ParagraphFormatting.FirstLine15Pt);

        Check(ParagraphFormatting.MakeToken(ParagraphFormatting.FirstLinePrefix, 1.5) == "first-line-1_5" &&
              ParagraphFormatting.FirstLine15Token == "first-line-1_5",
            "1,5 пт кодируется токеном first-line-1_5");
        Check(ParagraphFormatting.ClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt" &&
              TextFormatting.CustomClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt",
            "токен даёт text-indent: 1.5pt общим путём HTML/PDF");
        Check(targets.Count == 8 && targets.All(n => n.Name is "p" or "title") &&
              targets.All(n => !ReferenceEquals(n, shortdesc)) && targets.Contains(p1),
            "цели — все p/title, кроме уже имеющего ровно first-line-1_5; shortdesc не входит");
        Check(shortdesc.GetAttribute("outputclass") == "first-line-12", "shortdesc с first-line-* не является целью");
        Check(document.IsDirty == false, "чистая операция сама не поднимает флаг изменений");

        Check(ParagraphFormatting.ApplyFirstLineToAll(document, ParagraphFormatting.FirstLine15Pt),
            "первый вызов сообщает об изменении");
        Check(all.All(n => ParagraphFormatting.FirstLineOf(n) == 1.5),
            "все p и title, включая вложенные и корневой title, получили 1,5");
        Check(shortdesc.GetAttribute("outputclass") == "first-line-12", "shortdesc не переформатирован");
        var classes = p1.GetAttribute("outputclass")!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Check(classes.Contains("keep") && classes.Contains("tail") &&
              classes.Count(t => t.StartsWith("first-line-", StringComparison.Ordinal)) == 1 &&
              ParagraphFormatting.FirstLineOf(p1) == 1.5,
            "прежний first-line-* заменён, прочие токены сохранены");
        Check(p1.GetAttribute("id") == "p1" && p1.GetAttribute("product") == "A",
            "чужие атрибуты не тронуты");
        Check(!document.IsDirty, "ApplyFirstLineToAll не меняет IsDirty — это работа команды");
        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(i => i.Severity == IssueSeverity.Error).ToList();
        Check(errors.Count == 0, "после замены токенов документ валиден: " + string.Join("; ", errors.Select(e => e.Message)));

        var afterFirst = XmlSerializer.ToXml(root);
        Check(ParagraphFormatting.FirstLineTargets(document, ParagraphFormatting.FirstLine15Pt).Count == 0,
            "после операции целей больше нет");
        Check(!ParagraphFormatting.ApplyFirstLineToAll(document, ParagraphFormatting.FirstLine15Pt) &&
              XmlSerializer.ToXml(root) == afterFirst && !document.IsDirty,
            "повтор ничего не меняет: XML, флаг и история не тронуты");
    }

    internal static void FirstLineInheritanceTests()
    {
        Section("Первая строка: наследование новыми p/title");
        var uniform = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="first-line-1_5">Тема</title>
              <conbody><p outputclass="first-line-1_5">Один.</p><p outputclass="first-line-1_5">Два.</p></conbody>
            </concept>
            """);
        var uniformBody = uniform.Root.FirstElement("conbody")!;
        var attached = DitaNode.Element("p");
        uniformBody.Add(attached);
        Check(ParagraphFormatting.WithDocumentDefault(uniform, attached, anchor: null) &&
              ParagraphFormatting.FirstLineOf(attached) == 1.5,
            "при едином значении новый p получает его и без якоря");
        var detached = DitaNode.Element("p");
        Check(ParagraphFormatting.WithDocumentDefault(uniform, detached, anchor: null) &&
              ParagraphFormatting.FirstLineOf(detached) == 1.5,
            "единое значение не требует позиции узла в документе");
        var batch1 = DitaNode.Element("p");
        var batch2 = DitaNode.Element("p");
        uniformBody.Add(batch1);
        uniformBody.Add(batch2);
        Check(ParagraphFormatting.WithDocumentDefaults(uniform, new[] { batch1, batch2 }) == 2 &&
              ParagraphFormatting.FirstLineOf(batch1) == 1.5 && ParagraphFormatting.FirstLineOf(batch2) == 1.5,
            "пакет видит снимок старых элементов и не портит вывод первым новым");

        var mixed = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="first-line-12">Тема</title>
              <conbody>
                <p id="p1" outputclass="first-line-1_5">Один.</p>
                <p id="plain">Без значения.</p>
                <p id="p2" outputclass="first-line-6">Два.</p>
              </conbody>
            </concept>
            """);
        var body = mixed.Root.FirstElement("conbody")!;
        var p1 = mixed.Root.Descendants().Single(n => n.GetAttribute("id") == "p1");
        var plain = mixed.Root.Descendants().Single(n => n.GetAttribute("id") == "plain");
        var p2 = mixed.Root.Descendants().Single(n => n.GetAttribute("id") == "p2");
        var anchored = DitaNode.Element("p");
        body.Insert(body.IndexOf(plain), anchored);
        Check(ParagraphFormatting.WithDocumentDefault(mixed, anchored, p1) &&
              ParagraphFormatting.FirstLineOf(anchored) == 1.5,
            "при разнородных значениях новый p берёт значение якоря p1");
        var atPlain = DitaNode.Element("p");
        body.Add(atPlain);
        Check(!ParagraphFormatting.WithDocumentDefault(mixed, atPlain, plain) &&
              ParagraphFormatting.FirstLineOf(atPlain) is null,
            "якорь без first-line-* не даёт новому элементу отступ");
        var atP2 = DitaNode.Element("p");
        body.Add(atP2);
        Check(ParagraphFormatting.WithDocumentDefault(mixed, atP2, p2) &&
              ParagraphFormatting.FirstLineOf(atP2) == 6,
            "явный якорь важнее соседей с другим значением");
        Check(ParagraphFormatting.FirstLineOf(plain) is null && ParagraphFormatting.FirstLineOf(p1) == 1.5,
            "создание нового элемента не переформатирует существующие");

        var fallbackBefore = DitaDocument.Parse("""
            <concept id="c">
              <conbody>
                <p outputclass="first-line-9">До.</p>
                <p outputclass="first-line-6">После.</p>
              </conbody>
            </concept>
            """);
        var fallbackBody = fallbackBefore.Root.FirstElement("conbody")!;
        var last = DitaNode.Element("p");
        fallbackBody.Add(last);
        Check(ParagraphFormatting.WithDocumentDefault(fallbackBefore, last) &&
              ParagraphFormatting.FirstLineOf(last) == 6,
            "без якоря берётся ближайший существующий p перед позицией");
        var first = DitaNode.Element("p");
        fallbackBody.Insert(0, first);
        Check(ParagraphFormatting.WithDocumentDefault(fallbackBefore, first) &&
              ParagraphFormatting.FirstLineOf(first) == 9,
            "если ближайший p перед позицией отсутствует, берётся ближайший p после неё");

        var noHidden = DitaDocument.Parse(
            "<concept id=\"c\"><title>Тема</title><conbody><p>Текст.</p></conbody></concept>");
        ParagraphFormatting.ApplyFirstLineToAll(noHidden, ParagraphFormatting.FirstLine15Pt);
        foreach (var node in noHidden.Root.DescendantsAndSelf().Where(n => n.Name is "p" or "title"))
        {
            TextFormatting.SetToken(node, ParagraphFormatting.FirstLinePrefix, null);
        }
        var afterReset = DitaNode.Element("p");
        noHidden.Root.FirstElement("conbody")!.Add(afterReset);
        Check(!ParagraphFormatting.WithDocumentDefault(noHidden, afterReset) &&
              ParagraphFormatting.FirstLineOf(afterReset) is null,
            "после снятия токенов со всех p/title новый элемент не наследует отменённое значение");

        var noOld = DitaDocument.Parse("<concept id=\"c\"><conbody/></concept>");
        var only = DitaNode.Element("p");
        noOld.Root.FirstElement("conbody")!.Add(only);
        Check(!ParagraphFormatting.WithDocumentDefault(noOld, only) &&
              ParagraphFormatting.FirstLineOf(only) is null,
            "документ без старых p/title не падает и не назначает значение");

        var retagUniform = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="first-line-1_5">Тема</title>
              <conbody><p id="node" outputclass="keep first-line-3_0">Текст.</p></conbody>
            </concept>
            """);
        var uniformNode = retagUniform.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
        Check(ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagUniform, uniformNode) &&
              ParagraphFormatting.FirstLineOf(uniformNode) == 1.5,
            "retag: единое непустое значение остальных p/title заменяет прежний 3_0");

        var retagMixed = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="first-line-1_5">Тема</title>
              <conbody>
                <p id="node" outputclass="first-line-3_0">Был note.</p>
                <p outputclass="first-line-12">Сосед.</p>
              </conbody>
            </concept>
            """);
        var mixedNode = retagMixed.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
        Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagMixed, mixedNode) &&
              ParagraphFormatting.FirstLineOf(mixedNode) == 3,
            "retag: при разнородных остальных p/title прежний first-line-* сохраняется");

        var retagMixedWithoutToken = DitaDocument.Parse("""
            <concept id="c">
              <title outputclass="first-line-1_5">Тема</title>
              <conbody>
                <p id="node">Был note.</p>
                <p outputclass="first-line-12">Сосед.</p>
              </conbody>
            </concept>
            """);
        var withoutToken = retagMixedWithoutToken.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
        Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagMixedWithoutToken, withoutToken) &&
              ParagraphFormatting.FirstLineOf(withoutToken) is null,
            "retag: при разнородных остальных p/title элемент без токена не получает отступ");

        var retagAlone = DitaDocument.Parse("<p outputclass=\"first-line-3_0\">Единственный.</p>");
        Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagAlone, retagAlone.Root) &&
              ParagraphFormatting.FirstLineOf(retagAlone.Root) == 3,
            "retag: без других p/title уже имеющийся first-line-* сохраняется");

        var retagUniformlyEmpty = DitaDocument.Parse("""
            <concept id="c">
              <title>Тема без отступа</title>
              <conbody><p id="node" outputclass="first-line-3_0">Текст.</p></conbody>
            </concept>
            """);
        var keptNode = retagUniformlyEmpty.Root.Descendants().Single(n => n.GetAttribute("id") == "node");
        Check(!ParagraphFormatting.ApplyDocumentDefaultToRetagged(retagUniformlyEmpty, keptNode) &&
              ParagraphFormatting.FirstLineOf(keptNode) == 3,
            "retag: отсутствие токена у всех остальных не снимает уже имеющийся first-line-*");
    }

    internal static void FirstLinePublishingTests()
    {
        Section("Первая строка 1,5 пт: HTML/PDF-стиль и DOCX");
        Check(ParagraphFormatting.ClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt" &&
              TextFormatting.CustomClassCss(ParagraphFormatting.FirstLine15Token) == "text-indent: 1.5pt",
            "общий путь HTML/PDF отдаёт text-indent: 1.5pt для first-line-1_5");

        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = """
                <concept id="t">
                  <title outputclass="first-line-1_5">Заголовок с отступом</title>
                  <conbody><p outputclass="first-line-1_5">Абзац с отступом.</p></conbody>
                </concept>
                """,
            ["m.ditamap"] = "<map><title>M</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            var htmlPath = new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"),
                new PublishOptions { OutputDirectory = Path.Combine(root, "out"), SingleFile = true }).EntryFile;
            var html = File.ReadAllText(htmlPath);

            // Проверяем объявление именно у элементов с классом, а не где-то в CSS:
            // имя и порядок атрибутов тега могут меняться, смысл — нет.
            // Заголовок DITA выводится как h1…h6, а не как <title>.
            var openTags = Regex.Matches(html, "<(p|h[1-6])\\b[^>]*>", RegexOptions.IgnoreCase).Cast<Match>().Select(m => m.Value).ToList();
            bool HasIndent(string tag) => Regex.IsMatch(tag, "class\\s*=\\s*\"[^\"]*\\bfirst-line-1_5\\b", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(tag, "style\\s*=\\s*\"[^\"]*text-indent:\\s*1\\.5pt", RegexOptions.IgnoreCase);
            var indentedP = openTags.Where(t => Regex.IsMatch(t, "^<p\\b", RegexOptions.IgnoreCase) && HasIndent(t)).ToList();
            var indentedTitle = openTags.Where(t => Regex.IsMatch(t, "^<h[1-6]\\b", RegexOptions.IgnoreCase) && HasIndent(t)).ToList();
            Check(indentedP.Count >= 1 && indentedTitle.Count >= 1,
                "HTML: у p и заголовка (h1…h6) с классом first-line-1_5 есть text-indent: 1.5pt в style");
            Check(html.Contains("first-line-1_5"), "HTML: класс first-line-1_5 остаётся в разметке");

            var docx = Path.Combine(root, "first-line.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), new PublishOptions { Language = "ru" }, docx);
            CheckValidDocx(docx, "first-line-1_5");
            using var package = WordprocessingDocument.Open(docx, false);
            var styles = package.MainDocumentPart!.StyleDefinitionsPart!.Styles!
                .Elements<Style>().Where(s => s.StyleId?.Value is not null)
                .ToDictionary(s => s.StyleId!.Value!, s => s);
            var body = package.MainDocumentPart.Document.Body!;
            string? FirstLine(Paragraph paragraph)
            {
                var direct = paragraph.ParagraphProperties?.Indentation?.FirstLine?.Value;
                if (direct is not null)
                {
                    return direct;
                }

                var id = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                return id is not null && styles.TryGetValue(id, out var style)
                    ? style.StyleParagraphProperties?.Indentation?.FirstLine?.Value
                    : null;
            }

            // Оглавление тоже содержит текст заголовка (стили TOC*), поэтому его строки не берём.
            bool NotToc(Paragraph p) => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value is not { } id ||
                !id.StartsWith("TOC", StringComparison.Ordinal);
            var bodyParagraph = body.Descendants<Paragraph>().First(p => NotToc(p) && p.InnerText.Contains("Абзац с отступом"));
            var titleParagraph = body.Descendants<Paragraph>().First(p => NotToc(p) && p.InnerText.Contains("Заголовок с отступом"));
            Check(FirstLine(bodyParagraph) == "30" && FirstLine(titleParagraph) == "30",
                "DOCX: w:firstLine=30 twips у абзаца и заголовка (напрямую или в pStyle)");
        });
    }
}
