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

    /// <summary>Переносимый HTML («text/html»). Пишется байтами UTF-8: чтение в <see cref="ReadHtmlAsync"/> идёт через
    /// <c>IClipboard.GetDataAsync</c>, который достаёт нестандартные форматы как массив байтов, а не строку.</summary>
    private static readonly DataFormat<byte[]> HtmlFormat = DataFormat.CreateBytesPlatformFormat("text/html");

    /// <summary>«HTML Format» на Windows — CF_HTML-обёртка с корректными смещениями, байтами UTF-8.</summary>
    private static readonly DataFormat<byte[]> CfHtmlFormat = DataFormat.CreateBytesPlatformFormat("HTML Format");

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
    /// Пишет в системный буфер плоский текст и HTML одной операцией (а не двумя подряд, чтобы не было гонки с чужим
    /// чтением). HTML кладётся отдельным форматом, а не в текст, поэтому плоский текст остаётся читаемым для других
    /// приложений. На Windows дополнительно пишется «HTML Format» с CF_HTML-обёрткой (Version:0.9, смещения
    /// StartHTML/EndHTML/StartFragment/EndFragment в байтах UTF-8) — так разметку видят Word и другие приложения.
    /// Если платформа не умеет писать HTML, сохраняется хотя бы текст, и команда копирования не падает.
    /// </summary>
    public static async Task WriteRichAsync(IClipboard clipboard, string text, string html)
    {
        try
        {
            var item = new DataTransferItem();
            item.SetText(text);
            item.Set(HtmlFormat, System.Text.Encoding.UTF8.GetBytes(html));
            if (OperatingSystem.IsWindows())
            {
                item.Set(CfHtmlFormat, System.Text.Encoding.UTF8.GetBytes(BuildCfHtml(html)));
            }

            var transfer = new DataTransfer();
            transfer.Add(item);
            await clipboard.SetDataAsync(transfer);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // Платформа не умеет записать HTML — остаётся хотя бы плоский текст.
            await clipboard.SetTextAsync(text);
        }
    }

    /// <summary>CF_HTML-обёртка для «HTML Format»: заголовок с десятичными смещениями в байтах UTF-8 и фрагмент
    /// между маркерами StartFragment/EndFragment. Вынесена internal, чтобы тест проверял корректность смещений
    /// независимо от платформенного пути записи (в CI Desktop-тесты идут на Linux, где ветка «HTML Format» не пишется).</summary>
    internal static string BuildCfHtml(string fragment)
    {
        const string headerFormat =
            "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        var body = "<html><body>\r\n<!--StartFragment-->" + fragment + "<!--EndFragment-->\r\n</body></html>";

        // Ширина каждого смещения фиксирована (10 цифр), поэтому длина заголовка не зависит от самих значений.
        var headerLength = System.Text.Encoding.UTF8.GetByteCount(string.Format(headerFormat, 0, 0, 0, 0));
        var startFragment = headerLength + System.Text.Encoding.UTF8.GetByteCount("<html><body>\r\n<!--StartFragment-->");
        var endFragment = startFragment + System.Text.Encoding.UTF8.GetByteCount(fragment);
        var endHtml = headerLength + System.Text.Encoding.UTF8.GetByteCount(body);

        return string.Format(headerFormat, headerLength, endHtml, startFragment, endFragment) + body;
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
