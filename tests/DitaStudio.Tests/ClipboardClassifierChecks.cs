using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void ClipboardClassifierTests()
    {
        Section("Общий классификатор содержимого буфера");

        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "<table><tr><td>A</td></tr></table>")) == ClipboardKind.Html,
            "валидный HTML имеет приоритет над текстом");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "просто текст", Text: "просто текст")) == ClipboardKind.Text,
            "строка без HTML-разметки не считается HTML");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: "<p>x</p>", Image: new byte[] { 1 })) == ClipboardKind.Html,
            "HTML важнее картинки, как было у редактора");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Image: new byte[] { 1 }, Text: "OBJ")) == ClipboardKind.Image,
            "картинка важнее текста OBJ");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(HasImage: true, Text: "OBJ")) == ClipboardKind.Image,
            "нечитаемая картинка тоже подавляет текстовый вид буфера");

        var blocks = "<note><p>Из буфера.</p></note>";
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: blocks, OwnBlocks: blocks)) == ClipboardKind.DitaBlocks,
            "собственные блоки DITA распознаются только по совпадению LastCopiedText");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: blocks)) == ClipboardKind.Text,
            "чужой XML-текст не считается блоками, которые копировал Автор");
        var rows = "A\tB\r\nC\tD";
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: rows)) == ClipboardKind.Table, "TSV — таблица");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: "Обычный текст.")) == ClipboardKind.Text, "остальное — текст");
        Check(ClipboardClassifier.Kind(new ClipboardPayload()) == ClipboardKind.Empty, "пустой буфер — Empty");

        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: "Другой текст", OwnBlocks: blocks)) == ClipboardKind.Text,
            "свои блоки не подменяют изменившийся текст буфера");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: "<не блок>", OwnBlocks: "<не блок>")) == ClipboardKind.Text,
            "совпадение с LastCopiedText без разбора блоков — обычный текст");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Image: Array.Empty<byte>(), Text: "Текст")) == ClipboardKind.Text,
            "пустой массив картинки без HasImage не подавляет текст");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: "A", OwnTable: "A")) == ClipboardKind.Table,
            "своя ячейка таблицы распознаётся по совпадению с LastCopied");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Text: "A", OwnTable: "B")) == ClipboardKind.Text,
            "несовпавшая своя таблица не делает текст таблицей");

        // --- Внутреннее выделение со сноской распознаётся раньше общего HTML.
        var fn = DitaNode.Element("fn");
        fn.Add(DitaNode.Element("p"));
        fn.Children[0].Add(DitaNode.Text("Сноска"));
        var encodedInline = FootnoteClipboard.Encode(new DitaNode[] { fn }, "Сноска");
        Check(ClipboardClassifier.Kind(new ClipboardPayload(Html: encodedInline.Html, Text: encodedInline.PlainText)) == ClipboardKind.DitaInline,
            "внутреннее выделение со сноской распознаётся как DitaInline раньше общего HTML");
    }
}
