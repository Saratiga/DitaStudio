using Avalonia.Input;
using Avalonia.Input.Platform;
using DitaStudio.Core.Editing;

namespace DitaStudio.Desktop.Authoring;

/// <summary>
/// Что лежит в системном буфере обмена сверх текста: HTML (Word, Writer, браузер вставляют структуру, а не строки) и
/// картинка. Форматы платформы ищутся через <see cref="DataFormat"/>: по имени «PNG» на Windows лежит не всё, что умеет
/// отдать Word, а текстовый вид картинки — строка «OBJ», её вставлять в документ нельзя.
/// </summary>
internal static class ClipboardContent
{
    /// <summary>Форматы HTML в буфере: Windows («HTML Format»), X11 и macOS.</summary>
    private static readonly string[] HtmlFormats = { "HTML Format", "text/html", "public.html" };

    /// <summary>Форматы картинки: PNG напрямую и прочие, которые умеет отдавать Word и браузеры.</summary>
    private static readonly string[] ImageFormats =
    {
        "PNG", "image/png", "public.png", "JFIF", "image/jpeg", "GIF", "image/gif", "DeviceIndependentBitmap", "Bitmap"
    };

    /// <summary>HTML из буфера или null: Word кладёт разметку с <c>StartFragment</c> в «HTML Format».</summary>
    public static async Task<string?> ReadHtmlAsync(IClipboard clipboard)
    {
        foreach (var format in HtmlFormats)
        {
            try
            {
                if (await clipboard.GetDataAsync(format) is { } data && AsText(data) is { Length: > 0 } html)
                {
                    return html;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                // Формата нет на этой платформе — пробуем следующий.
            }
        }

        return null;
    }

    /// <summary>
    /// Картинка из буфера в виде файла (PNG или то, что отдала платформа) или null. Сначала смотрим форматы через
    /// <see cref="DataFormat"/> (так на Windows видны «PNG», «JFIF», DIB от Word), затем — по именам.
    /// </summary>
    public static async Task<ClipboardImage?> ReadImageAsync(IClipboard clipboard)
    {
        if (await TryReadTransferAsync(clipboard) is { } fromTransfer)
        {
            return fromTransfer;
        }

        foreach (var format in ImageFormats)
        {
            try
            {
                if (await clipboard.GetDataAsync(format) is { } data && AsBytes(data) is { Length: > 0 } bytes)
                {
                    return new ClipboardImage(bytes, ExtensionFor(format, bytes));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                // Формата нет — пробуем следующий.
            }
        }

        return null;
    }

    /// <summary>
    /// В буфере есть картинка (даже если её формат мы не умеем разобрать). Тогда текстовый вид буфера («OBJ» у Word)
    /// вставлять нельзя — иначе вместо рисунка в документ попадёт слово.
    /// </summary>
    public static async Task<bool> HasImageAsync(IClipboard clipboard)
    {
        foreach (var format in ImageFormats)
        {
            try
            {
                if (await clipboard.GetDataAsync(format) is not null)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                // Формата нет.
            }
        }

        return false;
    }

    /// <summary>
    /// Одно чтение всего, что лежит в буфере: HTML, картинка, текст и последние собственные блоки/ячейки «Автора».
    /// Решение о том, что именно вставлять, принимает общий <see cref="ClipboardClassifier"/>.
    /// </summary>
    public static async Task<ClipboardPayload> ReadPayloadAsync(IClipboard clipboard)
    {
        var html = await ReadHtmlAsync(clipboard);
        var picture = await ReadImageAsync(clipboard);
        var hasImage = picture is not null || await HasImageAsync(clipboard);
        var text = await clipboard.TryGetTextAsync();
        return new ClipboardPayload(
            Html: html,
            Image: picture?.Bytes,
            ImageExtension: picture?.Extension ?? ".png",
            HasImage: hasImage,
            Text: text,
            OwnBlocks: BlockClipboard.LastCopiedText,
            OwnTable: TableClipboard.LastCopied?.Text);
    }

    private static async Task<ClipboardImage?> TryReadTransferAsync(IClipboard clipboard)
    {
        IAsyncDataTransfer? transfer;
        try
        {
            transfer = await clipboard.TryGetDataAsync();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }

        if (transfer is null)
        {
            return null;
        }

        foreach (var name in ImageFormats)
        {
            var format = DataFormat.CreateBytesPlatformFormat(name);
            try
            {
                if (!transfer.Contains(format))
                {
                    continue;
                }

                if (await transfer.TryGetValueAsync(format) is { Length: > 0 } bytes)
                {
                    return new ClipboardImage(bytes, ExtensionFor(name, bytes));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                // Значение этого формата недоступно — пробуем следующий.
            }
        }
        return null;
    }

    /// <summary>Расширение по формату (и по сигнатуре файла — Word может отдать PNG под именем «Bitmap»).</summary>
    private static string ExtensionFor(string format, byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            return ".jpg";
        }

        if (bytes.Length >= 3 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
        {
            return ".gif";
        }

        var lower = format.ToLowerInvariant();
        return lower.Contains("png") ? ".png"
            : lower.Contains("jpeg") || lower.Contains("jpg") || lower.Contains("jfif") ? ".jpg"
            : lower.Contains("gif") ? ".gif"
            : ".png";
    }

    private static string? AsText(object data) => data switch
    {
        string text => text,
        byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
        Stream stream => new StreamReader(stream, System.Text.Encoding.UTF8).ReadToEnd(),
        _ => null
    };

    private static byte[]? AsBytes(object data)
    {
        switch (data)
        {
            case byte[] bytes:
                return bytes;
            case Stream stream:
            {
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return memory.ToArray();
            }

            case Avalonia.Media.Imaging.Bitmap bitmap:
            {
                using var memory = new MemoryStream();
                bitmap.Save(memory);
                return memory.ToArray();
            }

            default:
                return null;
        }
    }
}

/// <summary>Картинка из буфера: байты и расширение для имени файла.</summary>
internal sealed record ClipboardImage(byte[] Bytes, string Extension);

/// <summary>В буфере обмена HTML: оболочка вставляет из него блоки (абзацы, списки, таблицы).</summary>
public sealed class HtmlPasteEventArgs(string html) : EventArgs
{
    public string Html { get; } = html;

    /// <summary>Оболочка вставила блоки — простым текстом вставлять не нужно.</summary>
    public bool Handled { get; set; }
}

/// <summary>В буфере обмена картинка: оболочка сохраняет её в проект и вставляет изображение.</summary>
public sealed class ImagePasteEventArgs(byte[] png, string extension = ".png") : EventArgs
{
    public byte[] Png { get; } = png;

    /// <summary>Расширение файла для сохранения (png, jpg, gif).</summary>
    public string Extension { get; } = extension;

    public bool Handled { get; set; }
}
