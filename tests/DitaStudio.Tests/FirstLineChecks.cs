using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;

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
}
