namespace DitaStudio.Core.Editing;

/// <summary>
/// Содержимое системного буфера обмена в тех видах, которые различает «Автор». Байты картинки могут отсутствовать
/// (<see cref="HasImage"/>): платформа тогда сообщает только сам факт картинки, а её текстовый вид («OBJ») вставлять нельзя.
/// <see cref="OwnBlocks"/> и <see cref="OwnTable"/> — последние данные, скопированные самим редактором: им верим, только пока
/// текст буфера совпадает с ними.
/// </summary>
public sealed record ClipboardPayload(
    string? Html = null,
    byte[]? Image = null,
    string ImageExtension = ".png",
    bool HasImage = false,
    string? Text = null,
    string? OwnBlocks = null,
    string? OwnTable = null);

/// <summary>Вид содержимого буфера в порядке приоритета классификатора.</summary>
public enum ClipboardKind { Empty, DitaInline, Html, Image, DitaBlocks, Table, Text }

/// <summary>
/// Один разбор буфера для редактора блока и вставки в точную точку: HTML (даже если в нём нет ни одного блока DITA),
/// картинка (в том числе нечитаемая), собственные блоки DITA, табличный текст, обычный текст.
/// </summary>
public static class ClipboardClassifier
{
    public static ClipboardKind Kind(ClipboardPayload payload)
    {
        if (FootnoteClipboard.TryDecode(payload.Html, out _, out _))
        {
            return ClipboardKind.DitaInline;
        }

        if (!string.IsNullOrWhiteSpace(payload.Html) && HtmlToDita.LooksLikeHtml(payload.Html))
        {
            return ClipboardKind.Html;
        }

        if (payload.Image is { Length: > 0 } || payload.HasImage)
        {
            return ClipboardKind.Image;
        }

        if (string.IsNullOrEmpty(payload.Text))
        {
            return ClipboardKind.Empty;
        }

        if (payload.OwnBlocks == payload.Text && BlockClipboard.Parse(payload.Text) is not null)
        {
            return ClipboardKind.DitaBlocks;
        }

        if (TableClipboard.LooksTabular(payload.Text) || payload.OwnTable == payload.Text)
        {
            return ClipboardKind.Table;
        }

        return ClipboardKind.Text;
    }
}
