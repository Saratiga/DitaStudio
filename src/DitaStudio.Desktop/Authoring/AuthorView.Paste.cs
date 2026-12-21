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

        var head = editor.Node;
        var insertion = rest.Count > 0 ? PlaceAfterSplit(head, rest) : (BlockPlacement?)null;
        if (rest.Count > 0 && insertion is null)
        {
            // Место для rest ищем по будущему разделению: для li>p новый абзац окажется в новом li,
            // поэтому проверка старого родителя head не годится. Ничего ещё не изменено.
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Msg_PasteBlocks0", blocks.Count));

        DitaNode? createdBlock = null;
        var caretAfterPaste = editor.CaretOffset;
        if (rest.Count > 0)
        {
            BlockClipboard.MakeIdsUnique(Document!, rest);
            if (leading.Count > 0 && !editor.TextArea.Selection.IsEmpty)
            {
                // Ведущий текст вставляется вместо выделения — как и при обычной вставке в строку.
                var segment = editor.TextArea.Selection.SurroundingSegment;
                editor.Document.Remove(segment.Offset, segment.Length);
            }

            var caret = editor.CaretOffset;
            editor.Flush();
            // PlaceAfterSplit проверил условия разделения и место для rest до снимка отмены;
            // после успешной предпроверки разделение уже не может не состояться.
            createdBlock = BlockOperations.SplitBlock(head, caret)
                ?? throw new InvalidOperationException("Разделение блока после предпроверки вставки не удалось.");
            caretAfterPaste = caret;
        }

        if (leading.Count > 0)
        {
            if (createdBlock is not null)
            {
                // Разделение укоротило head в модели — редактор перечитывает его и дописывает ведущий текст
                // в конец (курсор остаётся в конце вставленного текста).
                editor.Reload();
            }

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

            if (createdBlock is not null)
            {
                // Ведущий текст дописан в укороченный head — записываем его до перестройки представления.
                editor.Flush();
                caretAfterPaste = editor.CaretOffset;
            }

            editor.TextArea.Focus();
        }

        if (createdBlock is not null)
        {
            Surface.InsertBlocks(insertion!.Value.Parent,
                EditCommands.ChildIndexForElementIndex(insertion.Value.Parent, insertion.Value.ElementIndex),
                rest, pushUndo: false);

            // head укорочен разделением: пересобрать его представление, иначе старый редактор показывал бы хвост дважды.
            // Курсор — в конце вставленного ведущего текста (или на месте разреза), а не на хвосте: иначе
            // следующий ввод ушёл бы в новый хвостовой блок.
            RefreshChildren(createdBlock.Parent!, new[] { head }, head, caretAfterPaste);
        }

        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count));
        return true;
    }

    /// <summary>
    /// Вставляет готовое содержимое буфера в активную точку вставки: вид выбирает общий классификатор, а место —
    /// <see cref="InsertionPlanner"/> по точному слоту. false — черты нет, вид не вставляется или контент-модель
    /// не допускает блоки здесь и выше; в этом случае документ, отмена и сама черта не меняются.
    /// </summary>
    public Task<bool> PastePayloadAsync(ClipboardPayload payload)
    {
        if (Document is null || CurrentInsertPoint is null)
        {
            return Task.FromResult(false);
        }

        bool pasted;
        switch (ClipboardClassifier.Kind(payload))
        {
            case ClipboardKind.Html:
                pasted = PasteHtmlAtInsertPoint(payload.Html!);
                break;
            case ClipboardKind.Image:
                if (payload.Image is not { Length: > 0 } image)
                {
                    StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                    return Task.FromResult(false);
                }

                pasted = PasteImage(image, payload.ImageExtension);
                break;
            case ClipboardKind.DitaBlocks:
                pasted = PasteDitaBlocksAtInsertPoint(payload.Text!);
                break;
            case ClipboardKind.Table:
                pasted = PasteTableAtInsertPoint(payload.Text!);
                break;
            case ClipboardKind.Text:
                var text = string.Join(" ", payload.Text!.Replace(InlineContent.ChipChar.ToString(), string.Empty)
                    .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)).Trim();
                if (text.Length == 0)
                {
                    return Task.FromResult(false); // пробельный текст не создаёт пустой блок
                }

                pasted = TypeAtInsertPoint(text);
                if (!pasted)
                {
                    StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                }

                break;
            default:
                return Task.FromResult(false);
        }

        return Task.FromResult(pasted);
    }

    /// <summary>Блоки из HTML — в точный слот: таблица остаётся таблицей, ссылка — xref, картинка — image.</summary>
    private bool PasteHtmlAtInsertPoint(string html)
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

        var place = InsertionPlanner.PlaceBlocks(current, blocks, CurrentInsertPoint);
        if (place is null)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        BlockClipboard.MakeIdsUnique(Document, blocks);
        ClearOutline();
        if (!Surface.InsertBlocks(blocks))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        var childIndex = EditCommands.ChildIndexForElementIndex(place.Value.Parent, place.Value.ElementIndex);
        SelectSpan(new BlockSpan(place.Value.Parent, childIndex, childIndex + blocks.Count - 1), focus: true);
        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count));
        return true;
    }

    /// <summary>Собственные блоки DITA из буфера — в точный слот; повторяющиеся id получают новые имена.</summary>
    private bool PasteDitaBlocksAtInsertPoint(string text)
    {
        if (Document is null || CurrentNode is not { } current)
        {
            return false;
        }

        if (BlockClipboard.Parse(text) is not { } blocks)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
            return false;
        }

        var place = InsertionPlanner.PlaceBlocks(current, blocks, CurrentInsertPoint);
        if (place is null)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        var renamed = BlockClipboard.MakeIdsUnique(Document, blocks);
        ClearOutline();
        if (!Surface.InsertBlocks(blocks))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        var childIndex = EditCommands.ChildIndexForElementIndex(place.Value.Parent, place.Value.ElementIndex);
        SelectSpan(new BlockSpan(place.Value.Parent, childIndex, childIndex + blocks.Count - 1), focus: true);
        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count) +
            (renamed > 0 ? Loc.T("Author_DuplicateIdsReplaced0", renamed) : "."));
        return true;
    }

    /// <summary>Табличный текст — таблицей в точный слот (или выше по контент-модели); не текст с табуляциями.</summary>
    private bool PasteTableAtInsertPoint(string text)
    {
        if (!Surface.PasteAsTable(text))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        return true;
    }

    /// <summary>
    /// Место для <paramref name="rest"/> после разделения <paramref name="block"/> по курсору: пробный
    /// элемент того же вида (или новый li для li>p) временно ставится туда, куда его поставит
    /// <see cref="BlockOperations.SplitBlock"/>, и <see cref="InsertionPlanner.PlaceBlocks"/> ищет место.
    /// Модель после проверки не изменена; null — разделение невозможно или места для блоков нет.
    /// </summary>
    private static BlockPlacement? PlaceAfterSplit(DitaNode block, IReadOnlyList<DitaNode> rest)
    {
        if (InsertionPlanner.NextListItem(block) is { } next)
        {
            var item = DitaNode.Element("li");
            var paragraph = DitaNode.Element("p");
            item.Add(paragraph);
            next.Parent.Insert(EditCommands.ChildIndexForElementIndex(next.Parent, next.ElementIndex), item);
            try
            {
                // Хвост окажется в новом li; следующие блоки встают относительно него, а не
                // относительно старого пункта: таблица уйдёт после внешнего списка, а не внутрь li.
                return InsertionPlanner.PlaceBlocks(item, rest);
            }
            finally
            {
                item.RemoveSelf();
            }
        }

        if (block.Parent is not { } parent ||
            !DitaCatalog.Default.CanInsert(parent, block.Name, EditCommands.ElementIndexOf(parent, block) + 1))
        {
            return null;
        }

        var probe = DitaNode.Element(block.Name);
        parent.Insert(parent.IndexOf(block) + 1, probe);
        try
        {
            // Обычное разделение: новые блоки встают на место разреза — после головы и перед
            // хвостом (явный слот перед пробным хвостом); если слот недопустим, планировщик
            // поднимается выше по предкам.
            var beforeTail = new InsertPoint(probe, parent, EditCommands.ElementIndexOf(parent, probe), Before: true);
            return InsertionPlanner.PlaceBlocks(probe, rest, beforeTail);
        }
        finally
        {
            probe.RemoveSelf();
        }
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

        StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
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
