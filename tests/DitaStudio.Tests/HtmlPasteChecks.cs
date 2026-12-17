using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

// Вставка из Word: HTML из буфера обмена → блоки DITA (абзацы, списки, таблицы с объединёнными ячейками, оформление).
internal static partial class CoreChecks
{
    /// <summary>Разбор HTML-буфера Word: абзацы, оформление, списки с вложенностью, таблица с объединениями, картинка.</summary>
    internal static void HtmlPasteTests()
    {
        Section("Вставка из Word (HTML → DITA)");

        Check(HtmlToDita.LooksLikeHtml("<!--StartFragment--><p>Текст</p>") && HtmlToDita.LooksLikeHtml("<table><tr><td>1</td></tr></table>"),
            "HTML в буфере распознаётся");
        Check(!HtmlToDita.LooksLikeHtml("просто текст") && !HtmlToDita.LooksLikeHtml("") && !HtmlToDita.LooksLikeHtml(null),
            "обычный текст HTML не считается");

        // --- Абзацы и оформление: служебные теги Word пропускаются, стиль span переводится в фразовые элементы.
        var word = """
            <html xmlns:o="urn:schemas-microsoft-com:office:office"><head><style>p.MsoNormal{margin:0}</style></head><body>
            <!--StartFragment--><p class=MsoNormal>Первый <b>жирный</b>, <span style='font-style:italic'>курсив</span>
            и <span style='text-decoration:underline'>подчёркнутый</span>.<o:p></o:p></p>
            <p class=MsoNormal>установить&nbsp;программу</p><!--EndFragment--></body></html>
            """;
        var blocks = HtmlToDita.Convert(word);
        Check(blocks.Count == 2 && blocks.All(b => b.Name == "p"),
            "два абзаца: " + string.Join(" | ", blocks.Select(b => b.Name + ":" + XmlSerializer.ToXml(b))));
        Check(blocks[0].Children.OfType<DitaNode>().Any(n => n.Name == "b" && n.InnerText == "жирный"), "жирный текст — <b>");
        Check(blocks[0].Children.OfType<DitaNode>().Any(n => n.Name == "i" && n.InnerText == "курсив"), "курсив из стиля — <i>");
        Check(blocks[0].Children.OfType<DitaNode>().Any(n => n.Name == "u" && n.InnerText == "подчёркнутый"), "подчёркивание из стиля — <u>");
        Check(!blocks[0].InnerText.Contains("o:p") && !blocks[0].InnerText.Contains('<'), "служебные теги Word не попали в текст");
        Check(blocks[1].InnerText.Contains("установить\u00A0программу"), "&nbsp; стал неразрывным пробелом: " + blocks[1].InnerText);

        // --- Списки: нумерованный и маркированный с вложенностью.
        var lists = HtmlToDita.Convert(
            "<ol><li>Первый</li><li>Второй<ul><li>Вложенный</li></ul></li></ol><ul><li>Маркер</li></ul>");
        var ordered = lists.FirstOrDefault(n => n.Name == "ol");
        Check(ordered is not null && ordered.ElementChildren().Count() == 2, "нумерованный список — <ol> с двумя пунктами");
        Check(ordered is not null && ordered.ElementChildren().All(n => n.Name == "li"), "пункты нумерованного списка — <li>");
        var nested = ordered?.ElementChildren().ElementAt(1).ElementChildren().FirstOrDefault(n => n.Name == "ul");
        Check(nested?.InnerText == "Вложенный", "вложенный список — <ul> внутри второго пункта");
        Check(lists.Any(n => n.Name == "ul" && n.InnerText == "Маркер"), "маркированный список отдельным блоком");

        // --- Таблица Word с объединениями: горизонтальное и вертикальное.
        var table = HtmlToDita.Convert("""
            <table class=MsoTableGrid><tr><td colspan=2>Шапка</td></tr>
            <tr><td rowspan=2>A</td><td>B</td></tr><tr><td>C</td></tr></table>
            """).FirstOrDefault(n => n.Name == "table");
        Check(table is not null, "таблица разобрана");
        var tgroup = table!.FirstElement("tgroup")!;
        Check(tgroup.GetAttribute("cols") == "2" && tgroup.ElementChildren().Count(n => n.Name == "colspec") == 2,
            "два столбца и colspec на каждый: " + tgroup.GetAttribute("cols"));
        var rows = tgroup.FirstElement("tbody")!.ElementChildren().Where(n => n.Name == "row").ToList();
        Check(rows.Count == 3, "три строки, а не по строке на каждую ячейку: " + rows.Count);
        Check(rows[0].ElementChildren().Count() == 1 &&
              rows[0].ElementChildren().First().GetAttribute("namest") == "c1" &&
              rows[0].ElementChildren().First().GetAttribute("nameend") == "c2",
            "объединение по ширине — namest/nameend: " + XmlSerializer.ToXml(rows[0]));
        Check(rows[1].ElementChildren().Count() == 2 && rows[1].ElementChildren().First().GetAttribute("morerows") == "1",
            "объединение по высоте — morerows=1: " + XmlSerializer.ToXml(rows[1]));
        Check(rows[2].ElementChildren().Count() == 1 && rows[2].InnerText == "C",
            "в третьей строке только C — место занятой ячейки не дублируется: " + XmlSerializer.ToXml(rows[2]));

        // --- Картинка из буфера: адрес подставляет вызывающий (файл в папке проекта).
        var withImage = HtmlToDita.Convert("<p>До <img src=\"data:image/png;base64,AAAA\" alt=\"Схема\"> после</p>",
            _ => "Рисунки/risunok-1.png");
        var image = withImage[0].Descendants().FirstOrDefault(n => n.Name == "image");
        Check(image is { } img && img.GetAttribute("href") == "Рисунки/risunok-1.png" && img.GetAttribute("alt") == "Схема",
            "картинка вставлена ссылкой на сохранённый файл");
        var skipped = HtmlToDita.Convert("<p><img src=\"x.png\"></p>", _ => null);
        Check(skipped.Count == 0, "картинка не сохранилась — пустой блок не создаётся: " + skipped.Count);

        // --- Списки Word стилем mso-list: нумерованный, маркированный и вложенный уровень.
        var mso = HtmlToDita.Convert("""
            <p class=MsoListParagraphCxSpFirst style='mso-list:l0 level1 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>1.<span>&nbsp;&nbsp;</span></span><![endif]>Первый пункт</p>
            <p class=MsoListParagraphCxSpMiddle style='mso-list:l0 level1 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>2.<span>&nbsp;&nbsp;</span></span><![endif]>Второй пункт</p>
            <p class=MsoListParagraphCxSpMiddle style='mso-list:l0 level2 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>1.<span>&nbsp;&nbsp;</span></span><![endif]>Вложенный пункт</p>
            <p class=MsoListParagraphCxSpLast style='mso-list:l0 level1 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>•<span>&nbsp;&nbsp;</span></span><![endif]>Маркер</p>
            """);
        var msoOrdered = mso.FirstOrDefault(n => n.Name == "ol");
        Check(msoOrdered is not null, "mso-list с номерами стал <ol>, а не абзацами: " + string.Join(",", mso.Select(n => n.Name)));
        Check(msoOrdered!.ElementChildren().Count() == 2, "два пункта верхнего уровня: " + msoOrdered.ElementChildren().Count());
        Check(msoOrdered.ElementChildren().Select(n => n.InnerText).First() == "Первый пункт", "маркер «1.» не попал в текст пункта");
        var msoNested = msoOrdered.ElementChildren().ElementAt(1).ElementChildren().FirstOrDefault(n => n.Name is "ul" or "ol");
        Check(msoNested?.InnerText == "Вложенный пункт", "вложенный уровень списка Word — вложенный список у второго пункта");
        Check(mso.Any(n => n.Name == "ul" && n.InnerText == "Маркер"), "маркер «•» начал отдельный маркированный список");

        // --- Результат разбора остаётся допустимым DITA в теле топика.
        var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        foreach (var block in HtmlToDita.Convert(word + "<table><tr><td rowspan=2>A</td><td>B</td></tr><tr><td>C</td></tr></table>"))
        {
            body.Add(block);
        }

        foreach (var list in lists)
        {
            body.Add(list);
        }

        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document)
            .Where(issue => issue.Severity == IssueSeverity.Error).ToList();
        Check(errors.Count == 0, "вставленные блоки допустимы в теле топика: " + string.Join("; ", errors.Select(e => e.Message)));
    }

    internal static void HtmlPasteFlattenTests()
    {
        Section("Вставка из Word: списки превращаются в обычные абзацы");

        var html = """
            <p>До списка</p>
            <ol><li>Первый <b>жирный</b></li><li>Второй<ul><li>Вложенный</li></ul></li></ol>
            <ul><li>Маркер</li></ul>
            <p>После списка</p>
            """;
        var blocks = HtmlToDita.Convert(html, options: new HtmlToDitaOptions(FlattenLists: true));
        Check(blocks.All(b => b.Name == "p"),
            "ни ul/ol/li не осталось: " + string.Join(",", blocks.Select(b => b.Name)));
        Check(blocks.Select(b => b.InnerText).SequenceEqual(new[]
            { "До списка", "Первый жирный", "Второй", "Вложенный", "Маркер", "После списка" }),
            "тексты пунктов сохранены в порядке чтения: " + string.Join(" | ", blocks.Select(b => b.InnerText)));
        Check(blocks[1].Descendants().Any(n => n.Name == "b" && n.InnerText == "жирный"),
            "оформление внутри пункта сохранено");

        var split = HtmlToDita.Convert("<ul><li>a<ul><li>b</li></ul>c</li></ul>",
            options: new HtmlToDitaOptions(FlattenLists: true));
        Check(split.Select(b => b.InnerText).SequenceEqual(new[] { "a", "b", "c" }) &&
              split.Count == 3 && !ReferenceEquals(split[0], split[2]),
            "текст до и после вложенного списка — разные абзацы без дублирования: " + string.Join(" | ", split.Select(b => b.InnerText)));

        var linked = HtmlToDita.Convert(
            "<p>См. <a href=\"https://example.com/docs\">документацию</a> и <a name=\"anchor\">якорь</a></p>",
            options: new HtmlToDitaOptions(FlattenLists: true))[0];
        var xref = linked.Descendants().FirstOrDefault(n => n.Name == "xref");
        Check(xref is not null && xref.GetAttribute("href") == "https://example.com/docs" &&
              xref.GetAttribute("scope") == "external" && xref.GetAttribute("format") == "html" &&
              xref.InnerText == "документацию",
            "ссылка Word становится xref с href/scope/format и текстом");
        Check(!linked.Descendants().Any(n => n.Name == "xref" && n.InnerText == "якорь"),
            "a без href остаётся обычным текстом");

        var bold = HtmlToDita.Convert("<p><b><a name=\"x\">foo</a>bar</b></p>")[0];
        var boldEl = bold.Descendants().FirstOrDefault(n => n.Name == "b");
        Check(boldEl is not null && boldEl.InnerText == "foobar" && !bold.Descendants().Any(n => n.Name == "xref"),
            "<a> без href внутри оформления не ломает обёртку — foo и bar внутри <b>");

        var boldLink = HtmlToDita.Convert("<p><b><a href=\"https://x.test\">go</a></b></p>")[0];
        var nestedXref = boldLink.Descendants().FirstOrDefault(n => n.Name == "xref");
        Check(nestedXref is not null && nestedXref.GetAttribute("href") == "https://x.test" &&
              nestedXref.GetAttribute("scope") == "external" && nestedXref.Closest("b") is not null,
            "<a href> внутри оформления по-прежнему даёт xref с атрибутами");

        var table = HtmlToDita.Convert(
            "<table><tr><td><ul><li>В ячейке</li></ul></td></tr></table>",
            options: new HtmlToDitaOptions(FlattenLists: true))[0];
        var entry = table.Descendants().First(n => n.Name == "entry");
        Check(entry.ElementChildren().All(n => n.Name == "p") &&
              entry.ElementChildren().Single().InnerText == "В ячейке",
            "список внутри ячейки тоже стал обычным абзацем");

        var normal = HtmlToDita.Convert("<ul><li>Пункт</li></ul>");
        Check(normal.Count == 1 && normal[0].Name == "ul", "режим по умолчанию сохраняет список");
    }
}
