using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;

namespace DitaStudio.Core.Editing;

/// <summary>Самодостаточное представление фразового выделения для системного буфера: HTML-вариант
/// несёт маркер с фрагментом DITA, плоский текст остаётся читаемым для других приложений.</summary>
public sealed record InlineClipboard(string Html, string PlainText);

/// <summary>
/// Внутренний кодек выделения со сносками. Копирование фразового содержимого с <c>fn</c> кладёт в
/// HTML-вариант буфера собственный маркер <c>data-ditastudio-inline</c> с Base64 (UTF-8) фрагмента DITA,
/// чтобы при вставке сноска, форматирование и ссылки восстанавливались как элементы, а не как текст.
/// Источник истины — HTML-вариант: копию можно вставить и в другом окне DitaStudio без общего LastCopied.
/// </summary>
public static class FootnoteClipboard
{
    /// <summary>Имя собственного атрибута маркера; не пересекается с обычным HTML.</summary>
    private const string MarkerAttribute = "data-ditastudio-inline";

    /// <summary>Служебный корень, в который заворачивается фрагмент при разборе. Фразовый (смешанный) элемент,
    /// чтобы пробелы между фразовыми узлами не терялись при чтении XML.</summary>
    private const string ServiceRoot = "ph";

    private static readonly Regex MarkerRegex = new(
        MarkerAttribute + @"\s*=\s*""([^""]*)""",
        RegexOptions.Compiled);

    /// <summary>Кодирует выделенные фразовые узлы: HTML-вариант с маркером, плоский текст как есть.</summary>
    public static InlineClipboard Encode(IReadOnlyList<DitaNode> inline, string plainText)
    {
        var xml = string.Concat(inline.Select(XmlSerializer.ToXml));
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));
        var visible = WebUtility.HtmlEncode(plainText);
        return new InlineClipboard($"<div {MarkerAttribute}=\"{base64}\">{visible}</div>", plainText);
    }

    /// <summary>
    /// Декодирует HTML-вариант буфера в фразовые узлы DITA. Распознаёт только собственный маркер;
    /// Base64 декодируется строго как UTF-8, фрагмент разбирается безопасным <see cref="DitaDocument.Parse"/>.
    /// Блочный или неизвестный каталогу элемент на фразовом уровне — ошибка, теги не исполняются.
    /// </summary>
    public static bool TryDecode(string? html, out IReadOnlyList<DitaNode> nodes, out string? error)
    {
        nodes = Array.Empty<DitaNode>();
        error = null;

        if (string.IsNullOrWhiteSpace(html))
        {
            return false;
        }

        var match = MarkerRegex.Match(html);
        if (!match.Success)
        {
            return false;
        }

        string xml;
        try
        {
            xml = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(Convert.FromBase64String(match.Groups[1].Value));
        }
        catch (Exception e) when (e is FormatException or DecoderFallbackException)
        {
            error = "Некорректный внутренний маркер DitaStudio: " + e.Message;
            return false;
        }

        DitaDocument document;
        try
        {
            document = DitaDocument.Parse($"<{ServiceRoot}>{xml}</{ServiceRoot}>");
        }
        catch (XmlException e)
        {
            error = "Некорректный фрагмент DITA во внутреннем маркере: " + e.Message;
            return false;
        }

        if (!IsInlineContent(document.Root))
        {
            error = "Во внутреннем маркере есть блочный или неизвестный каталогу элемент";
            return false;
        }

        var result = new List<DitaNode>(document.Root.Children.Count);
        foreach (var child in document.Root.Children)
        {
            result.Add(child.CloneDeep());
        }

        nodes = result;
        return true;
    }

    /// <summary>Есть ли фразовый <c>fn</c> в узле или его потомках.</summary>
    public static bool ContainsFootnote(DitaNode node) =>
        node.DescendantsAndSelf().Any(n => n.Name == "fn");

    /// <summary>Есть ли фразовый <c>fn</c> хотя бы в одном из узлов.</summary>
    public static bool ContainsFootnote(IEnumerable<DitaNode> nodes) =>
        nodes.Any(ContainsFootnote);

    /// <summary>Фразовое содержимое: элементы (кроме <c>fn</c>) и их потомки — только inline из каталога;
    /// тело <c>fn</c> может содержать блоки, поэтому в него не спускаемся.</summary>
    private static bool IsInlineContent(DitaNode container)
    {
        foreach (var child in container.ElementChildren())
        {
            if (child.Name == "fn")
            {
                continue;
            }

            if (!DitaCatalog.Default.IsInline(child.Name))
            {
                return false;
            }

            if (!IsInlineContent(child))
            {
                return false;
            }
        }

        return true;
    }
}
