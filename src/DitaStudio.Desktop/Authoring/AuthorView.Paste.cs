using System.Globalization;
using Avalonia.Media.Imaging;
using DitaStudio.Core.Editing;
using DitaStudio.Core.IO;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;

namespace DitaStudio.Desktop.Authoring;

// Вставка из Word и картинок из буфера обмена: HTML → блоки DITA (абзацы, списки, таблицы), картинка → файл в «Рисунки».
public sealed partial class AuthorView
{
    /// <summary>Папка для картинок, вставленных из буфера обмена (в корне проекта).</summary>
    public const string ImagesFolder = "Рисунки";

    /// <summary>
    /// Вставка блоков из HTML буфера обмена (Word, Writer, браузер): абзацы, списки с вложенностью, таблицы с объединёнными
    /// ячейками, оформление текста. Картинки сохраняются в «Рисунки» проекта и вставляются ссылками.
    /// Списки из Word разворачиваются в обычные абзацы, а текст вставляется в строку у курсора; таблицы и прочие блоки
    /// ставятся после текущего блока с его разделением по курсору. false — вставлять некуда.
    /// </summary>
    public bool PasteHtml(string html)
    {
        if (Document is null || CurrentNode is not { } current)
        {
            return false;
        }

        var blocks = HtmlToDita.Convert(html, SaveImageSource, new HtmlToDitaOptions(FlattenLists: true));
        if (blocks.Count == 0)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
            return false;
        }

        // Курсор в тексте — вставляем по месту: абзацы в строку, блоки после — разделением текущего блока.
        var editor = _activeEditor is { } active && ReferenceEquals(active.Node, CurrentNode) && _order.Contains(active) ? active : null;
        if (editor is not null)
        {
            return PasteHtmlAtCaret(editor, blocks);
        }

        // Курсора в тексте нет — прежняя блочная вставка после текущего блока (списки уже стали абзацами).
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
    /// Вставка HTML в позицию курсора в тексте одним шагом отмены: ведущие абзацы сливаются в строку у курсора
    /// (между абзацами — пробел), оставшиеся блоки (таблица и пр.) ставятся после текущего блока, который делится
    /// по позиции после вставленного текста — хвост уходит в новый соседний блок.
    /// </summary>
    private bool PasteHtmlAtCaret(BlockEditor editor, IReadOnlyList<DitaNode> blocks)
    {
        var leading = blocks.TakeWhile(b => b.Name == "p").ToList();
        var rest = blocks.Skip(leading.Count).ToList();

        // Прежде чем менять документ — убедиться, что разделение и вставка блоков здесь допустимы по контент-модели.
        if (rest.Count > 0)
        {
            var head = editor.Node;
            if (head.Parent is not { } parent ||
                !DitaCatalog.Default.CanInsert(parent, head.Name, EditCommands.ElementIndexOf(parent, head) + 1) ||
                !BlockClipboard.Accepts(parent, head.IndexInParent + 1, rest))
            {
                StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                return false;
            }

            BlockClipboard.MakeIdsUnique(Document, rest);
        }

        // Фразовое содержимое ведущих абзацев (b, i, u, xref, image…) должно быть допустимо в текущем блоке:
        // встроенный каталог разрешает его в любом смешанном блоке, внешние DTD могут ограничивать.
        if (leading.Count > 0)
        {
            foreach (var name in leading.SelectMany(p => p.Descendants())
                                       .Where(n => n.Kind == NodeKind.Element)
                                       .Select(n => n.Name)
                                       .Distinct())
            {
                if (!DitaCatalog.Default.CanInsert(editor.Node, name, editor.Node.ElementChildren().Count()))
                {
                    StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                    return false;
                }
            }
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Msg_PasteBlocks0", blocks.Count));

        if (leading.Count > 0)
        {
            // Вставляем содержимое ведущих абзацев по одному без обёртки ph (иначе фраза осталась бы в модели).
            var inline = new List<DitaNode>();
            for (var i = 0; i < leading.Count; i++)
            {
                if (i > 0)
                {
                    inline.Add(DitaNode.Text(" "));
                }

                foreach (var child in leading[i].Children.ToList())
                {
                    leading[i].Remove(child);
                    inline.Add(child);
                }
            }

            foreach (var child in inline)
            {
                editor.InsertFragment(child); // выделение заменяется один раз, дальше — вставка у курсора
            }

            editor.TextArea.Focus();
        }

        if (rest.Count > 0)
        {
            var caret = editor.CaretOffset;
            editor.Flush();
            var head = editor.Node;
            var parent = head.Parent!;
            if (BlockOperations.SplitBlock(head, caret) is null)
            {
                return false; // уже проверено выше; на всякий случай
            }

            var index = head.IndexInParent + 1;
            Surface.InsertBlocks(parent, index, rest, pushUndo: false);

            // head укорочен разделением: пересобрать его представление, иначе старый редактор показывал бы хвост дважды.
            RefreshChildren(parent, new[] { head }, head);
        }

        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count));
        return true;
    }

    /// <summary>
    /// Вставка картинки из буфера обмена: файл сохраняется в «Рисунки» проекта, а в текст встаёт <c>image</c> (у курсора —
    /// в строку, без курсора в тексте — абзацем после текущего блока). «Рисунок с нумерацией» — в контекстном меню картинки.
    /// </summary>
    public bool PasteImage(byte[] png, string extension = ".png")
    {
        if (Document is null || CurrentNode is null)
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
        if (Surface.InsertUnnumberedImage(image))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_ImagePasted0", href));
            return true;
        }

        return false;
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
