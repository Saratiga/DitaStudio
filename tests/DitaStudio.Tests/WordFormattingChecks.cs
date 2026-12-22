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
    }
}
