using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void WordStyleRulesTests()
    {
        Section("Word HTML: каскад эффективного оформления");
        var rules = WordStyleRules.Parse("""
            <style>
            /* служебное правило Word с невыразимым шрифтом не должно ломать разбор */
            p.MsoNormal { font-family:"Arial"; font-size:11pt; color:#112233; }
            .word-bold { font-weight:bold; text-align:center; }
            span.normal { font-weight:normal; text-decoration:none; }
            p.later { color:#445566; }
            p.later { color:#778899; }
            @media print { .word-bold { color:#ff0000; } }
            </style>
            """);
        var root = WordComputedStyle.Default;
        var paragraph = rules.Resolve("p", " class=MsoNormal style='font-style:italic'", root);
        Check(paragraph.Text.Color == "#112233" && paragraph.Text.SizePt == 11 &&
              paragraph.Text.Italic && !paragraph.Text.Bold,
            "класс с тегом даёт цвет и размер, inline style дополняет курсив");
        var bold = rules.Resolve("span", " class=word-bold", paragraph);
        Check(bold.Text.Bold && bold.Text.Align == "center" && bold.Text.Color == "#112233" &&
              bold.Text.Italic && bold.Text.SizePt == 11,
            "текстовые свойства и text-align наследуются, класс применяет жирный и центр");
        var reset = rules.Resolve("span", " class=normal style='font-weight:normal'", bold);
        Check(!reset.Text.Bold && reset.Text.Italic && !reset.Text.Underline && !reset.Text.Strike,
            "font-weight:normal снимает жирный, а text-decoration:none — обе линии, наследованный курсив остаётся у предка");

        var later = rules.Resolve("p", " class=\"later\"", root);
        var important = rules.Resolve("p", " style='color:#010203 !important'", later);
        Check(later.Text.Color == "#778899" && important.Text.Color == "#010203",
            "порядок правил решает при равной специфичности, inline !important главнее");
        var listed = rules.Resolve("strong", " class=word-bold", root);
        Check(listed.Text.Bold && listed.Text.Align == "center",
            "семантический strong жирный по умолчанию, а класс с тегом учитывается");
        var comma = WordStyleRules.Parse("<style>p.first, strong.second { font-style:italic; }</style>");
        Check(comma.Resolve("p", " class=first", root).Text.Italic &&
              comma.Resolve("strong", " class=second", root).Text.Italic,
            "список простых селекторов через запятую применяется к каждому тегу с классом");
        var priorities = WordStyleRules.Parse("<style>.word { color:#222222 } p { color:#111111 }</style>");
        Check(priorities.Resolve("p", " class=word", root).Text.Color == "#222222",
            "класс сильнее тега, даже если правило тега идёт в таблице стилей позже");

        Check(rules.Resolve("i", "", root).Text.Italic && rules.Resolve("u", "", root).Text.Underline &&
              rules.Resolve("s", "", root).Text.Strike && rules.Resolve("del", "", root).Text.Strike &&
              rules.Resolve("sup", "", root).Text.Vertical == "sup" &&
              rules.Resolve("sub", "", root).Text.Vertical == "sub",
            "дефолты semantic-тегов: i, u, s/del, sup, sub");
        var th = rules.Resolve("th", "", root);
        Check(th.Text.Bold && th.Text.Align == "center", "th по умолчанию жирный и по центру");
        var thNormal = rules.Resolve("th", " style='font-weight:normal;text-align:left'", root);
        Check(!thNormal.Text.Bold && thNormal.Text.Align == "left", "явный сброс сильнее дефолта th");

        var cell = rules.Resolve("td", " align=right valign=bottom style='font-size:13.5pt;color:rgb(10, 20, 30)'", root);
        Check(cell.Text.Align == "right" && cell.CellValign == "bottom" &&
              cell.Text.SizePt == 13.5 && cell.Text.Color == "#0A141E",
            "презентационные align/valign и CSS-единицы дают CALS-выравнивание, пункты и #RRGGBB");
        var font = rules.Resolve("font", " color='#abc' size=5", root);
        Check(font.Text.Color == "#AABBCC" && font.Text.SizePt == 18,
            "font color/size: короткий hex раскрыт, размер HTML 5 равен 18 пт");
        var ignored = rules.Resolve("span",
            " style='font-weight:bold;background-image:url(javascript:alert(1));behavior:expression(1);font-size:larger'", root);
        Check(ignored.Text.Bold && ignored.Text.SizePt is null && ignored.Text.Color is null,
            "поддерживаемое сохраняется, неизвестные и опасные свойства игнорируются");
        var noSheet = WordStyleRules.Parse("<p style='color:#123456'>x</p>");
        Check(noSheet.Resolve("p", " style='color:#123456'", root).Text.Color == "#123456",
            "без встроенного style inline-стиль всё равно работает");
        var noRules = WordStyleRules.Empty.Resolve("span", "", root);
        Check(!noRules.Text.Bold && noRules.Text.Color is null, "пустой набор правил ничего не навязывает");

        // Классический Word оборачивает содержимое style в HTML-комментарий: <!-- ... -->.
        var wordSheet = WordStyleRules.Parse("""
            <style>
            <!--
            @font-face
                {font-family:"Cambria Math";}
             p.MsoNormal, li.MsoNormal, div.MsoNormal
                {margin:0cm;font-size:11.0pt;font-family:"Calibri",sans-serif;color:#112233;}
            p.MyStyle
                {mso-style-name:"My Style";font-weight:bold;color:#AA0000;font-size:14.0pt;text-align:center;}
            -->
            </style>
            """);
        var wordNormal = wordSheet.Resolve("p", " class=MsoNormal", root);
        Check(wordNormal.Text.Color == "#112233" && wordNormal.Text.SizePt == 11,
            "comment-wrapped style Word: p.MsoNormal из группы селекторов получает цвет и размер");
        var wordMine = wordSheet.Resolve("p", " class=MyStyle", root);
        Check(wordMine.Text.Bold && wordMine.Text.Color == "#AA0000" &&
              wordMine.Text.SizePt == 14 && wordMine.Text.Align == "center",
            "comment-wrapped style Word: одиночный p.MyStyle даёт жирный, цвет, размер и центр");
        var wordOnly = WordStyleRules.Parse("<style><!-- p.Only { color:#010203; } --></style>");
        Check(wordOnly.Resolve("p", " class=Only", root).Text.Color == "#010203",
            "comment-wrapped style Word: единственное правило p.Only не теряется");
    }

    internal static void WordInlineFormattingTests()
    {
        Section("Word HTML → DITA: эффективное оформление текста");
        var styled = HtmlToDita.Convert("""
            <style>
              .WordBold { font-weight: bold; }
              .NoPrint { font-style: italic; }
            </style>
            <p class=MsoNormal style='font-weight:bold;font-style:italic;text-decoration:underline line-through;
                 vertical-align:super;color:#123456;font-size:14pt'>Стиль</p>
            """).Single();
        Check(styled.Descendants().Any(n => n.Name == "b" && n.InnerText == "Стиль") &&
              styled.Descendants().Any(n => n.Name == "i" && n.InnerText == "Стиль") &&
              styled.Descendants().Any(n => n.Name == "u" && n.InnerText == "Стиль") &&
              styled.Descendants().Any(n => n.Name == "line-through" && n.InnerText == "Стиль") &&
              styled.Descendants().Any(n => n.Name == "sup" && n.InnerText == "Стиль"),
            "style на p применяется ко всему прогону: b/i/u/line-through/sup, а не только к span");
        var styledPh = styled.Descendants().First(n => n.Name == "ph" && n.InnerText == "Стиль");
        Check(TextFormatting.ColorOf(styledPh) == "#123456" && TextFormatting.SizeOf(styledPh) == 14,
            "произвольный цвет и размер с p стоят на ph прогона");

        var reset = HtmlToDita.Convert(
            "<p style='font-weight:bold;color:#112233'><span style='font-weight:normal;color:#445566'>Обычный</span> жирный</p>")[0];
        var ordinary = reset.Descendants().First(n => n.Name == "ph" && n.InnerText == "Обычный");
        Check(ordinary.Closest("b") is null && TextFormatting.ColorOf(ordinary) == "#445566",
            "font-weight:normal и цвет потомка отменяют наследование жирного и цвета");
        var boldPart = reset.Descendants().First(n => n.Name == "b" && n.InnerText == "жирный");
        Check(boldPart.Descendants().Any(n => n.Name == "ph" && TextFormatting.ColorOf(n) == "#112233"),
            "следующий за сбросом текст снова получает оформление родителя");

        var semantic = HtmlToDita.Convert(
            "<p><strong>Ж</strong> <em>К</em> <u>Ч</u> <sup>В</sup> <sub>Н</sub> <del>З</del></p>")[0];
        Check(new[] { "b", "i", "u", "sup", "sub", "line-through" }
                .All(name => semantic.Descendants().Any(n => n.Name == name)),
            "дефолты semantic-тегов дают штатные фразовые элементы DITA");

        var font = HtmlToDita.Convert(
            "<p><font color='#c00000' size=5>Имя</font> <span style='font-size:1pt'>Мало</span> " +
            "<span style='font-size:999pt'>Много</span></p>")[0];
        var named = font.Descendants().First(n => n.Name == "ph" && n.InnerText == "Имя");
        Check(named.GetAttribute("outputclass") == "size-18 color-red",
            "именованный RGB из Word остаётся color-red; font size=5 даёт size-18");
        var small = font.Descendants().First(n => n.Name == "ph" && n.InnerText == "Мало");
        var large = font.Descendants().First(n => n.Name == "ph" && n.InnerText == "Много");
        Check(TextFormatting.SizeOf(small) == TextFormatting.MinCustomSize &&
              TextFormatting.SizeOf(large) == TextFormatting.MaxCustomSize,
            "размеры вне 4–200 пт прижаты к границам без потери текста");

        var unsafeStyle = HtmlToDita.Convert(
            "<p style='position:absolute;background-image:url(javascript:alert(1));font-weight:bold'>Текст</p>")[0];
        Check(unsafeStyle.InnerText == "Текст" && unsafeStyle.Descendants().Any(n => n.Name == "b") &&
              !XmlSerializer.ToXml(unsafeStyle).Contains("javascript") &&
              !XmlSerializer.ToXml(unsafeStyle).Contains("background"),
            "опасные и неизвестные свойства не попадают в XML, поддерживаемый жирный и текст сохранены");

        var flat = HtmlToDita.Convert(
            "<ul><li><span style='font-weight:bold;color:#123456'>Пункт</span></li></ul>",
            options: new HtmlToDitaOptions(FlattenLists: true))[0];
        Check(flat.Name == "p" &&
              flat.Descendants().Any(n => n.Name == "b" && n.InnerText == "Пункт") &&
              flat.Descendants().Any(n => n.Name == "ph" && TextFormatting.ColorOf(n) == "#123456"),
            "flatten-режим разворачивает список, но не теряет эффективное оформление пункта");

        var merged = HtmlToDita.Convert("<p><b><a name=x>foo</a>bar</b></p>")[0];
        Check(merged.Descendants().Count(n => n.Name == "b") == 1 &&
              merged.Descendants().Single(n => n.Name == "b").InnerText == "foobar",
            "соседние одинаково оформленные прогоны склеиваются, как до появления каскада");

        var wrapped = HtmlToDita.Convert("""
            <style>
            <!--
             p.MsoNormal, li.MsoNormal, div.MsoNormal
                {color:#112233;font-size:11pt;}
            p.MyStyle
                {font-weight:bold;color:#AA0000;font-size:14pt;text-align:center;}
            -->
            </style>
            <p class=MsoNormal>Обычный</p>
            <p class=MyStyle>Свой</p>
            """);
        var wrappedNormal = wrapped.Count > 0 ? wrapped[0] : null;
        var wrappedNormalPh = wrappedNormal?.Descendants().FirstOrDefault(n => n.Name == "ph");
        Check(wrapped.Count == 2 && wrappedNormalPh is not null &&
              TextFormatting.ColorOf(wrappedNormalPh) == "#112233" && TextFormatting.SizeOf(wrappedNormalPh) == 11,
            "comment-wrapped style Word в DITA: p.MsoNormal из группы селекторов даёт цвет и размер");
        var wrappedOwn = wrapped.Count > 1 ? wrapped[1] : null;
        var wrappedOwnPh = wrappedOwn?.Descendants().FirstOrDefault(n => n.Name == "ph");
        Check(wrappedOwn is not null && wrappedOwnPh is not null &&
              TextFormatting.ColorOf(wrappedOwnPh) == "#AA0000" && TextFormatting.SizeOf(wrappedOwnPh) == 14 &&
              wrappedOwn.Descendants().Any(n => n.Name == "b" && n.InnerText == "Свой") &&
              TextFormatting.Token(wrappedOwn, TextFormatting.AlignPrefix) == "align-center",
            "comment-wrapped style Word в DITA: p.MyStyle даёт жирный, цвет, размер и центр");

        var implicitBlock = HtmlToDita.Convert(
            "<p style='text-align:center;font-weight:bold'>Первый<p>Второй");
        Check(implicitBlock.Count == 2 &&
              TextFormatting.Token(implicitBlock[0], TextFormatting.AlignPrefix) == "align-center" &&
              implicitBlock[0].Descendants().Any(n => n.Name == "b" && n.InnerText == "Первый") &&
              TextFormatting.Token(implicitBlock[1], TextFormatting.AlignPrefix) is null &&
              !implicitBlock[1].ElementChildren().Any() && implicitBlock[1].InnerText == "Второй",
            "незакрытый p — граница оформления: второй абзац не наследует центр и жирный первого");

        var unbalanced = HtmlToDita.Convert("<p><b>Жирный<i>оба</b>обычный</p><p>Следующий</p>");
        Check(unbalanced.Count == 2 &&
              unbalanced[0].InnerText == "Жирныйобаобычный" &&
              !unbalanced[0].Descendants().Any(n =>
                  n.Kind == NodeKind.Element && n.InnerText.Contains("обычный")) &&
              !unbalanced[1].ElementChildren().Any() && unbalanced[1].InnerText == "Следующий",
            "несбалансированный </b> снимает и вложенный <i>, а следующий абзац остаётся без оформления");

        var linked = HtmlToDita.Convert(
            "<p><a href='https://example.test'><img src='x.png' alt='Pic'></a></p>",
            src => src == "x.png" ? "images/x.png" : null);
        var linkedBlock = linked.FirstOrDefault();
        var linkedImage = linkedBlock?.Descendants().FirstOrDefault(n => n.Name == "image");
        var linkedXref = linkedImage?.Parent is { Name: "xref" } parent ? parent : null;
        Check(linkedXref is not null && linkedImage is not null &&
              linkedXref.GetAttribute("href") == "https://example.test" &&
              linkedXref.GetAttribute("scope") == "external" &&
              linkedXref.GetAttribute("format") == "html" &&
              linkedImage.GetAttribute("href") == "images/x.png" &&
              linkedImage.GetAttribute("alt") == "Pic",
            "картинка внутри <a href> остаётся в xref с теми же атрибутами ссылки, что и текст");

        var selfClosedStyle = HtmlToDita.Convert("<p>До<style/>После</p>");
        Check(selfClosedStyle.Count == 1 && selfClosedStyle[0].InnerText == "ДоПосле",
            "самозакрывающийся <style/> не съедает остаток вставляемого фрагмента");
    }

    internal static void WordTableFormattingTests()
    {
        Section("Word HTML → DITA: выравнивание и CALS-шапка");
        var table = HtmlToDita.Convert("""
            <style>td.CellCenter { text-align:center; vertical-align:middle; }</style>
            <table>
              <thead><tr><th>Заголовок</th></tr></thead>
              <tbody><tr><td class=CellCenter><p>Ячейка</p></td></tr></tbody>
            </table>
            """).First(n => n.Name == "table");
        var group = table.FirstElement("tgroup")!;
        var head = group.FirstElement("thead");
        var body = group.FirstElement("tbody")!;
        Check(head is not null && head.ElementChildren().Single(n => n.Name == "row").InnerText == "Заголовок" &&
              body.ElementChildren().Count(n => n.Name == "row") == 1,
            "thead из Word стал настоящим thead, строка тела осталась в tbody");
        Check(head!.Descendants().Any(n => n.Name == "b" && n.InnerText == "Заголовок"),
            "th по умолчанию даёт жирный текст шапки");
        var entry = body.Descendants().Single(n => n.Name == "entry");
        var paragraph = entry.ElementChildren().Single(n => n.Name == "p");
        Check(entry.GetAttribute("align") == "center" && entry.GetAttribute("valign") == "middle" &&
              TextFormatting.Token(paragraph, TextFormatting.AlignPrefix) is null,
            "одинаковое выравнивание всех абзацев ячейки ушло в entry/@align, вертикальное — в @valign");

        var implicitHead = HtmlToDita.Convert(
            "<table><tr><th>A</th><th>B</th></tr><tr><td>1</td><td>2</td></tr></table>")[0];
        var implicitGroup = implicitHead.FirstElement("tgroup")!;
        Check(implicitGroup.FirstElement("thead") is not null &&
              implicitGroup.FirstElement("thead")!.InnerText == "AB" &&
              implicitGroup.FirstElement("tbody")!.ElementChildren().Count(n => n.Name == "row") == 1 &&
              implicitGroup.ElementChildren().Select(n => n.Name).SequenceEqual(new[] { "colspec", "colspec", "thead", "tbody" }),
            "строка только из th стала первой строкой thead, порядок CALS colspec/thead/tbody сохранён");

        var mixed = HtmlToDita.Convert("""
            <table align=center>
            <tr>
              <td style='text-align:center'><p>Центр</p><p style='text-align:left'>Слева</p></td>
              <td style='text-align:center'><p>Весь центр</p></td>
              <td valign=bottom><p>Низ</p></td>
            </tr>
            </table>
            """)[0];
        var entries = mixed.Descendants().Where(n => n.Name == "entry").ToList();
        var mixedParagraphs = entries[0].ElementChildren().Where(n => n.Name == "p").ToList();
        Check(entries[0].GetAttribute("align") is null &&
              TextFormatting.Token(mixedParagraphs[0], TextFormatting.AlignPrefix) == "align-center" &&
              TextFormatting.Token(mixedParagraphs[1], TextFormatting.AlignPrefix) == "align-left",
            "разное выравнивание абзацев ячейки остаётся классами каждого абзаца, entry/@align не ставится");
        Check(entries[1].GetAttribute("align") == "center" &&
              entries[1].ElementChildren().Single(n => n.Name == "p").GetAttribute("outputclass") is null,
            "одинаковый центр ячейки удалён с абзаца и записан один раз в entry/@align");
        Check(entries[2].GetAttribute("valign") == "bottom" &&
              entries[2].GetAttribute("align") == "center" &&
              TextFormatting.Token(entries[2].ElementChildren().Single(n => n.Name == "p"),
                  TextFormatting.AlignPrefix) is null,
            "valign=bottom даёт @valign, а наследуемый от table align=center остаётся @align");

        var onlyHeads = HtmlToDita.Convert("<table><tr><th>A</th></tr><tr><th>B</th></tr></table>")[0];
        var onlyHeadGroup = onlyHeads.FirstElement("tgroup")!;
        Check(onlyHeadGroup.FirstElement("thead")?.ElementChildren().Count(n => n.Name == "row") == 1 &&
              onlyHeadGroup.FirstElement("tbody")?.ElementChildren().Count(n => n.Name == "row") == 1,
            "если все строки размечены th, таблица остаётся валидной: последняя строка нужна tbody");
        var document = DitaDocument.Parse("<concept id=\"c\"><title>Т</title><conbody/></concept>");
        document.Root.FirstElement("conbody")!.Add(onlyHeads);
        Check(new DitaValidator { CheckStyleRules = false }.Validate(document)
                .All(i => i.Severity != IssueSeverity.Error),
            "таблица только из th проходит контент-модель DITA");
    }

    internal static void LeadingFormatTransferTests()
    {
        Section("Ведущий абзац Word при вставке в строку");
        static DitaNode P(string? outputclass = null)
        {
            var node = DitaNode.Element("p");
            if (outputclass is not null) node.SetAttribute("outputclass", outputclass);
            return node;
        }

        var protectedTarget = P("align-right size-14");
        Check(!LeadingFormatTransfer.TryApply(protectedTarget, new[] { P("align-center") }, hasTextOutsideSelection: true) &&
              protectedTarget.GetAttribute("outputclass") == "align-right size-14",
            "посреди строки центр вставки не переформатирует существующий абзац справа");
        var empty = P("color-red");
        Check(LeadingFormatTransfer.TryApply(empty, new[] { P("align-center") }, hasTextOutsideSelection: false) &&
              TextFormatting.Token(empty, TextFormatting.AlignPrefix) == "align-center" &&
              TextFormatting.Token(empty, TextFormatting.ColorPrefix) == "color-red",
            "пустой или полностью заменяемый абзац получает центр, прочие его классы сохраняются");
        var mixed = P();
        Check(!LeadingFormatTransfer.TryApply(mixed, new[] { P("align-center"), P("align-right") }, false) &&
              mixed.GetAttribute("outputclass") is null,
            "разные стили ведущих абзацев не выбираются наугад и не меняют целевой абзац");
        var plain = P();
        Check(!LeadingFormatTransfer.TryApply(plain, new[] { P(), P("align-center") }, false) &&
              plain.GetAttribute("outputclass") is null,
            "если хотя бы часть вставки без выравнивания, атрибут целевого абзаца не меняется");
        Check(!LeadingFormatTransfer.TryApply(P(), new[] { DitaNode.Element("ul") }, false),
            "не-абзац не участвует в переносе");
        var same = P("align-center");
        Check(!LeadingFormatTransfer.TryApply(same, new[] { P("align-center") }, true) &&
              same.GetAttribute("outputclass") == "align-center",
            "совпадающее оформление уже достигнуто и не считается изменением");
    }
}
