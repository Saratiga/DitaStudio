using System.Globalization;
using DitaStudio.Core.IO;

namespace DitaStudio.Core.Project;

/// <summary>
/// Пути изображений проекта: запись картинки из буфера, поиск файла по href
/// (с поддержкой старых путей от корня проекта) и пересчёт href между документами.
/// </summary>
public static class ImagePaths
{
    public const string FolderName = "Рисунки";

    /// <summary>
    /// Сохраняет картинку в папку «Рисунки» у корня проекта и возвращает href относительно документа.
    /// Без пути документа относительную ссылку не построить — null.
    /// </summary>
    public static string? SaveClipboardImage(string projectRoot, string? documentPath, byte[] bytes, string extension)
    {
        if (string.IsNullOrWhiteSpace(projectRoot) || string.IsNullOrWhiteSpace(documentPath) || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var folder = Path.Combine(projectRoot, FolderName);
            Directory.CreateDirectory(folder);
            var ext = string.IsNullOrWhiteSpace(extension) ? ".png" : extension.Trim();
            if (!ext.StartsWith('.'))
            {
                ext = "." + ext;
            }

            ext = ext.ToLowerInvariant();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var name = "risunok-" + stamp + ext;
            for (var attempt = 1; File.Exists(Path.Combine(folder, name)); attempt++)
            {
                name = "risunok-" + stamp + "-" + attempt.ToString(CultureInfo.InvariantCulture) + ext;
            }

            var full = Path.Combine(folder, name);
            AtomicFile.Write(full, stream => stream.Write(bytes, 0, bytes.Length));
            return RefResolver.MakeRelative(documentPath, full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // Ошибка записи не должна ронять вставку: вызывающий получит null и сообщит пользователю.
            return null;
        }
    }

    /// <summary>Сначала штатный путь от документа; затем — старый путь от корня проекта, только если файл там есть.</summary>
    public static string? Resolve(string? documentPath, string? projectRoot, string href)
    {
        if (string.IsNullOrWhiteSpace(href) || RefResolver.IsExternal(href) ||
            href.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            href.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Path.IsPathRooted(href))
        {
            return File.Exists(href) ? Path.GetFullPath(href) : null;
        }

        // Прочие абсолютные URI (urn:, custom: и т. п.) не подменяются путём проекта.
        if (Uri.TryCreate(href, UriKind.Absolute, out _))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return null;
        }

        var normal = RefResolver.ResolvePath(documentPath, href);
        if (normal is not null && File.Exists(normal))
        {
            return normal;
        }

        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            var file = href.Split('#')[0];
            try
            {
                var fromRoot = Path.GetFullPath(Path.Combine(projectRoot, Uri.UnescapeDataString(file)));
                if (Inside(projectRoot, fromRoot) && File.Exists(fromRoot))
                {
                    return fromRoot;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Некорректный относительный путь — остаётся штатный путь от документа.
            }
        }

        return normal;
    }

    /// <summary>
    /// Пересчитывает относительный href изображения из документа-источника в документ-получатель.
    /// Внешние ссылки, data: и абсолютные пути/URI остаются как есть.
    /// </summary>
    public static string Rebase(string href, string fromDocumentPath, string toDocumentPath, string projectRoot)
    {
        if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(fromDocumentPath) ||
            string.IsNullOrWhiteSpace(toDocumentPath) ||
            RefResolver.IsExternal(href) || href.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            href.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(href) ||
            Uri.TryCreate(href, UriKind.Absolute, out _))
        {
            return href;
        }

        var source = Resolve(fromDocumentPath, projectRoot, href);
        return source is null ? href : RefResolver.MakeRelative(toDocumentPath, source);
    }

    private static bool Inside(string root, string path)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }
}
