using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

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
    }
}
