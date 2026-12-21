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

        var ext = NormalizeExtension(extension);
        if (ext is null)
        {
            // Недопустимое расширение не должно выводить запись за пределы папки «Рисунки».
            return null;
        }

        try
        {
            var folder = Path.GetFullPath(Path.Combine(projectRoot, FolderName));
            Directory.CreateDirectory(folder);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var name = "risunok-" + stamp + ext;
            for (var attempt = 1; File.Exists(Path.Combine(folder, name)); attempt++)
            {
                name = "risunok-" + stamp + "-" + attempt.ToString(CultureInfo.InvariantCulture) + ext;
            }

            var full = Path.GetFullPath(Path.Combine(folder, name));
            if (!string.Equals(Path.GetDirectoryName(full), folder, StringComparison.OrdinalIgnoreCase))
            {
                // Дополнительная проверка: запись разрешена только прямо в папку «Рисунки».
                return null;
            }

            AtomicFile.Write(full, stream => stream.Write(bytes, 0, bytes.Length));
            return RefResolver.MakeRelative(documentPath, full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // Ошибка записи не должна ронять вставку: вызывающий получит null и сообщит пользователю.
            return null;
        }
    }

    /// <summary>
    /// Оставляет одно безопасное расширение: буквы/цифры (1–16) с необязательной ведущей точкой.
    /// Пустое значение даёт .png; разделители пути, «..», двоеточие (ADS), точки внутри и прочее — null.
    /// </summary>
    private static string? NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return ".png";
        }

        var trimmed = extension.Trim();
        var body = trimmed.StartsWith('.') ? trimmed[1..] : trimmed;
        if (body.Length is < 1 or > 16 || !body.All(char.IsAsciiLetterOrDigit))
        {
            return null;
        }

        return "." + body.ToLowerInvariant();
    }

    /// <summary>
    /// Сначала штатный путь от документа; затем — старый путь от корня проекта, только если файл там есть.
    /// Query и fragment идентифицируют ресурс внутри файла и в путь файловой системы не входят.
    /// </summary>
    public static string? Resolve(string? documentPath, string? projectRoot, string href)
    {
        if (string.IsNullOrWhiteSpace(href) || RefResolver.IsExternal(href) ||
            href.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            href.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = PathPart(href);
        if (Path.IsPathRooted(path))
        {
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }

        // Прочие абсолютные URI (urn:, custom: и т. п.) не подменяются путём проекта.
        if (Uri.TryCreate(path, UriKind.Absolute, out _))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return null;
        }

        if (path.Length == 0)
        {
            return Path.GetFullPath(documentPath);
        }

        var normal = RefResolver.ResolvePath(documentPath, path);
        if (normal is not null && File.Exists(normal))
        {
            return normal;
        }

        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            try
            {
                var fromRoot = Path.GetFullPath(Path.Combine(projectRoot, Uri.UnescapeDataString(path)));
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
    /// Пересчитывает путь относительного href из документа-источника в документ-получатель.
    /// Путь пересчитывается лексически, даже если файла на диске нет; существующий старый путь от корня
    /// проекта побеждает только как fallback. Query и fragment переносятся без изменений.
    /// Внешние ссылки, data:, абсолютные пути/URI остаются как есть.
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

        var path = PathPart(href, out var suffix);
        if (path.Length == 0)
        {
            return href;
        }

        var source = Resolve(fromDocumentPath, projectRoot, path);
        return source is null
            ? href
            : RefResolver.MakeRelative(toDocumentPath, source) + suffix;
    }

    /// <summary>Путь href без query и fragment; суффикс начиная с первого «?» или «#» сохраняется как есть.</summary>
    private static string PathPart(string href) => PathPart(href, out _);

    private static string PathPart(string href, out string suffix)
    {
        var end = href.IndexOfAny(new[] { '?', '#' });
        if (end < 0)
        {
            suffix = string.Empty;
            return href;
        }

        suffix = href[end..];
        return href[..end];
    }

    private static bool Inside(string root, string path)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }
}
