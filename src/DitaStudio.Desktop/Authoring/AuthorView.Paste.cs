using System.Globalization;
using Avalonia.Media.Imaging;
using DitaStudio.Core.Editing;
using DitaStudio.Core.IO;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;

namespace DitaStudio.Desktop.Authoring;

// Вставка из Word и картинок из буфера обмена: HTML → блоки DITA (абзацы, списки, таблицы), картинка → файл в «Рисунки».
public sealed partial class AuthorView
{
    /// <summary>Папка для картинок, вставленных из буфера обмена (в корне проекта).</summary>
    public const string ImagesFolder = "Рисунки";

    /// <summary>
    /// Вставка блоков из HTML буфера обмена (Word, Writer, браузер): абзацы, списки с вложенностью, таблицы с объединёнными
    /// ячейками, оформление текста. Картинки сохраняются в «Рисунки» проекта и вставляются ссылками.
    /// false — вставлять некуда (нет документа или места после текущего блока).
    /// </summary>
    public bool PasteHtml(string html)
    {
        if (Document is null || CurrentNode is not { } current)
        {
            return false;
        }

        var blocks = HtmlToDita.Convert(html, SaveImageSource);
        if (blocks.Count == 0)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
            return false;
        }

        if (BlockClipboard.FindInsertion(current, blocks) is not { } place)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        BlockClipboard.MakeIdsUnique(Document, blocks);
        ClearOutline();
        if (!Surface.InsertBlocks(place.Parent, place.Index, blocks))
        {
            return false;
        }

        SelectSpan(new BlockSpan(place.Parent, place.Index, place.Index + blocks.Count - 1), focus: true);
        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count));
        return true;
    }

    /// <summary>
    /// Вставка картинки из буфера обмена: файл сохраняется в «Рисунки» проекта, а в текст встаёт <c>image</c> (у курсора —
    /// в строку, без курсора в тексте — абзацем после текущего блока). «Рисунок с нумерацией» — в контекстном меню картинки.
    /// </summary>
    public bool PasteImage(byte[] png, string extension = ".png")
    {
        if (Document is null || CurrentNode is not { } current)
        {
            return false;
        }

        if (SaveImageBytes(png, extension) is not { Length: > 0 } href)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_ImageFolderIsNotAvailable"));
            return false;
        }

        var image = DitaNode.Element("image");
        image.SetAttribute("href", href);
        if (Surface.InsertInlineNode(image))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_ImagePasted0", href));
            return true;
        }

        var paragraph = DitaNode.Element("p");
        paragraph.Add(image);
        if (BlockClipboard.FindInsertion(current, new[] { paragraph }) is not { } place ||
            !Surface.InsertBlocks(place.Parent, place.Index, new[] { paragraph }))
        {
            return false;
        }

        SelectSpan(new BlockSpan(place.Parent, place.Index, place.Index), focus: true);
        StatusRequested?.Invoke(this, Loc.T("Author_ImagePasted0", href));
        return true;
    }

    /// <summary>Локальный путь из адреса картинки: <c>file:///C:/…</c> или обычный абсолютный путь; иначе null.</summary>
    private static string? LocalPathOf(string src)
    {
        if (src.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.TryCreate(src, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : null;
        }

        return Path.IsPathRooted(src) ? src : null;
    }
    /// <summary>Картинка из HTML буфера: <c>data:</c>-адрес превращается в файл в «Рисунки», обычный путь остаётся как есть.</summary>
    private string? SaveImageSource(string src)
    {
        // Word в HTML ссылается на временный файл (file:///C:/…png) — копируем его в «Рисунки» проекта, как и data:-адрес.
        if (LocalPathOf(src) is { } local && File.Exists(local))
        {
            try
            {
                return SaveImageBytes(File.ReadAllBytes(local), Path.GetExtension(local).ToLowerInvariant() is { Length: > 0 } ext ? ext : ".png");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        if (!src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return src;
        }

        var comma = src.IndexOf(',');
        if (comma < 0)
        {
            return null;
        }

        var meta = src[5..comma];
        if (!meta.Contains("base64", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var extension = meta.Contains("jpeg", StringComparison.OrdinalIgnoreCase) ? ".jpg"
            : meta.Contains("gif", StringComparison.OrdinalIgnoreCase) ? ".gif"
            : meta.Contains("bmp", StringComparison.OrdinalIgnoreCase) ? ".bmp"
            : ".png";
        try
        {
            return SaveImageBytes(Convert.FromBase64String(src[(comma + 1)..]), extension);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Сохраняет картинку в папку «Рисунки» проекта и возвращает путь для <c>href</c> (относительно проекта).
    /// Имя — по дате и времени, чтобы не затирать уже вставленные картинки; null — проекта нет или записать не удалось.
    /// </summary>
    private string? SaveImageBytes(byte[] bytes, string extension)
    {
        if (Project is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var folder = Path.Combine(Project.RootPath, ImagesFolder);
            Directory.CreateDirectory(folder);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var name = "risunok-" + stamp + extension;
            for (var attempt = 1; File.Exists(Path.Combine(folder, name)); attempt++)
            {
                name = "risunok-" + stamp + "-" + attempt.ToString(CultureInfo.InvariantCulture) + extension;
            }

            AtomicFile.Write(Path.Combine(folder, name), stream => stream.Write(bytes, 0, bytes.Length));
            return ImagesFolder + "/" + name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
