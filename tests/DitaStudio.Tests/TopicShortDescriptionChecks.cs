using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

// Краткое описание топика для подсказки: чистый текст shortdesc с нормализованными пробелами.
internal static partial class CoreChecks
{
    internal static void TopicShortDescriptionTests()
    {
        Section("Краткое описание топика для подсказки");

        var doc = DitaDocument.Parse(
            "<concept id=\"first\"><title>Первый</title><shortdesc>Описание <b>первого</b>.</shortdesc>" +
            "<conbody><p>x</p></conbody>" +
            "<concept id=\"second\"><title>Второй</title><shortdesc>Второе <i>описание</i>.</shortdesc>" +
            "<conbody><p>y</p></conbody></concept></concept>");
        Check(TopicShortDescription.Read(doc, "first") == "Описание первого.",
            "фразовая разметка снята, пробел между словами сохранён");
        Check(TopicShortDescription.Read(doc, "second") == "Второе описание.",
            "выбран топик по TargetTopicId, а не первый");
        Check(TopicShortDescription.Read(doc) == "Описание первого.",
            "без id берётся корневой топик");

        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc>  строка\n\t вторая  </shortdesc><conbody><p>x</p></conbody></concept>"))
            == "строка вторая", "пробелы и переносы нормализованы");
        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc> </shortdesc><conbody><p>x</p></conbody></concept>")) is null,
            "пробельное описание равно отсутствию");

        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc>Первое.</shortdesc><shortdesc>Второе.</shortdesc><conbody><p>x</p></conbody></concept>"))
            == "Первое.", "несколько shortdesc: берётся первый");
        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"parent\"><title>P</title><conbody><p>x</p></conbody>" +
            "<concept id=\"child\"><title>C</title><shortdesc>Внутри.</shortdesc><conbody><p>y</p></conbody></concept></concept>"))
            is null, "shortdesc вложенного топика не подставляется родителю без описания");
        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc>Начало<p>абзац</p>Конец</shortdesc><conbody><p>x</p></conbody></concept>"))
            == "Начало абзац Конец", "границы блочных элементов разделены пробелом");
        Check(TopicShortDescription.Read(DitaDocument.Parse(
            "<concept id=\"c\"><title>T</title><shortdesc>До<!-- секрет --> После</shortdesc><conbody><p>x</p></conbody></concept>"))
            == "До После", "комментарий XML не попадает в результат");
        Check(TopicShortDescription.Read(doc, "missing") is null,
            "топик с отсутствующим id возвращает null");
    }
}
