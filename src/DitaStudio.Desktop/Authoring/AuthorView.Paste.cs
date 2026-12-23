using Avalonia.Media.Imaging;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;

namespace DitaStudio.Desktop.Authoring;

// Вставка из Word и картинок из буфера обмена: HTML → блоки DITA (абзацы, списки, таблицы), картинка → файл в «Рисунки».
public sealed partial class AuthorView
{
    /// <summary>Папка для картинок, вставленных из буфера обмена (в корне проекта).</summary>
    public const string ImagesFolder = ImagePaths.FolderName;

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

        var options = new HtmlToDitaOptions(FlattenLists: true);

        // Сначала только разбор без записи на диск и проверка места: отказ не должен оставлять файлы картинок.
        var previewWrites = new ImageWriteSet { DryRun = true };
        var (preview, previewError) = ConvertClipboardHtml(html, src => SaveImageSource(src, previewWrites), options);
        if (previewError is not null)
        {
            // Распознанная сноска Word повреждена: молча превращать её в текст или ссылку нельзя.
            StatusRequested?.Invoke(this, Loc.T("Author_ClipboardFootnoteMalformed", previewError));
            return false;
        }

        if (previewWrites.SaveFailed)
        {
            // Картинку из HTML нужно сохранить, а пути документа (или проекта) нет — молча её не теряем.
            StatusRequested?.Invoke(this, Loc.T("Author_ImageFolderIsNotAvailable"));
            return false;
        }

        if (preview.Count == 0)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
            return false;
        }

        // Курсор в тексте — вставляем по месту: абзацы в строку, блоки после — разделением текущего блока.
        var editor = _activeEditor is { } active && ReferenceEquals(active.Node, CurrentNode) && _order.Contains(active) ? active : null;
        if (editor is not null && !CanPasteHtmlAtCaret(editor, preview))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        if (editor is null && BlockClipboard.FindInsertion(current, preview) is null)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        var writes = new ImageWriteSet();
        try
        {
            var (blocks, blockError) = ConvertClipboardHtml(html, src => SaveImageSource(src, writes), options);
            if (blockError is not null)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_ClipboardFootnoteMalformed", blockError));
                return false;
            }

            if (writes.SaveFailed)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_ImageFolderIsNotAvailable"));
                return false;
            }

            if (blocks.Count == 0)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
                return false;
            }

            if (editor is not null)
            {
                if (!CanPasteHtmlAtCaret(editor, blocks))
                {
                    writes.Rollback(Document);
                    StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                    return false;
                }

                var pasted = PasteHtmlAtCaret(editor, blocks, writes);
                if (!pasted)
                {
                    writes.Rollback(Document);
                }

                return pasted;
            }

            // Курсора в тексте нет — прежняя блочная вставка после текущего блока (списки уже стали абзацами).
            if (BlockClipboard.FindInsertion(current, blocks) is not { } place)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                return false;
            }

            BlockClipboard.MakeIdsUnique(Document, blocks);
            ClearOutline();
            if (!Surface.InsertBlocks(place.Parent, place.Index, blocks))
            {
                writes.Rollback(Document);
                return false;
            }

            writes.Commit(blocks);
            SelectSpan(new BlockSpan(place.Parent, place.Index, place.Index + blocks.Count - 1), focus: true);
            StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", blocks.Count));
            return true;
        }
        catch
        {
            // После вставки узлы уже ссылаются на картинки — Rollback закрепит их и не тронет нужные файлы.
            writes.Rollback(Document);
            throw;
        }
    }

    /// <summary>
    /// Предварительная проверка вставки HTML в позицию курсора без изменения документа: фразы ведущих
    /// абзацев допустимы в текущем блоке, а для остальных блоков находится место после разделения.
    /// </summary>
    private static bool CanPasteHtmlAtCaret(BlockEditor editor, IReadOnlyList<DitaNode> blocks)
    {
        var leading = blocks.TakeWhile(b => b.Name == "p").ToList();
        if (!LeadingHtmlFitsAtCaret(editor, leading))
        {
            return false;
        }

        var rest = blocks.Skip(leading.Count).ToList();
        return rest.Count == 0 || PlaceAfterSplit(editor.Node, rest) is not null;
    }

    /// <summary>
    /// Пробная вставка фразового содержимого ведущих абзацев HTML в реальную позицию курсора (с заменой
    /// выделения): копия текущего блока, вставка детей абзацев в его inline-участок и проверка всей
    /// получившейся модели. Так fn внутри codeph (или иной фразовый предок, не допускающий элемент)
    /// отсекается до правки, а не только по модели самого блока. Документ не меняется.
    /// </summary>
    private static bool LeadingHtmlFitsAtCaret(BlockEditor editor, IReadOnlyList<DitaNode> leading)
    {
        if (leading.Count == 0)
        {
            return true;
        }

        // То же содержимое, что вставит PasteHtmlAtCaret: дети ведущих абзацев через пробел.
        var inline = new List<DitaNode>();
        for (var i = 0; i < leading.Count; i++)
        {
            if (i > 0)
            {
                inline.Add(DitaNode.Text(" "));
            }

            inline.AddRange(leading[i].Children);
        }

        var selection = editor.TextArea.Selection;
        var offset = selection.IsEmpty ? editor.CaretOffset : selection.SurroundingSegment.Offset;
        var length = selection.IsEmpty ? 0 : selection.SurroundingSegment.Length;
        return InlinePasteFits(editor.Content, offset, length, inline);
    }

    /// <summary>
    /// Вставка HTML в позицию курсора в тексте одним шагом отмены: ведущие абзацы сливаются в строку у курсора
    /// (между абзацами — пробел), оставшиеся блоки (таблица и пр.) ставятся после текущего блока, который делится
    /// по позиции после вставленного текста — хвост уходит в новый соседний блок.
    /// </summary>
    private bool PasteHtmlAtCaret(BlockEditor editor, IReadOnlyList<DitaNode> blocks, ImageWriteSet writes)
    {
        var leading = blocks.TakeWhile(b => b.Name == "p").ToList();
        var rest = blocks.Skip(leading.Count).ToList();

        // Фразовое содержимое ведущих абзацев должно быть допустимо в позиции курсора (с заменой выделения):
        // проверяем пробной вставкой в копию блока до снимка отмены и первой записи в документ.
        if (!LeadingHtmlFitsAtCaret(editor, leading))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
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

        // Абзацное оформление Word переносим на целевой абзац до первой записи текста и уже после
        // снимка отмены: изменение выравнивания входит в тот же шаг отмены, что и сама вставка.
        if (leading.Count > 0)
        {
            var selection = editor.TextArea.Selection;
            var start = selection.IsEmpty ? editor.CaretOffset : selection.SurroundingSegment.Offset;
            var end = selection.IsEmpty ? editor.CaretOffset : start + selection.SurroundingSegment.Length;
            if (LeadingFormatTransfer.TryApply(editor.Node, leading, start > 0 || end < editor.Document.TextLength))
            {
                ApplyBlockFormat(editor, editor.Node);
            }
        }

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
            createdBlock = BlockOperations.SplitBlock(head, caret, Document)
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
                writes.Commit(child); // узел уже в редакторе/модели — его файл удалять нельзя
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
            var restInserted = Surface.InsertBlocks(insertion!.Value.Parent,
                EditCommands.ChildIndexForElementIndex(insertion.Value.Parent, insertion.Value.ElementIndex),
                rest, pushUndo: false);
            if (restInserted)
            {
                writes.Commit(rest);
            }
            else
            {
                writes.Rollback(Document); // блоки не вставлены — их новые файлы не нужны, ведущие уже закреплены
            }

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
            case ClipboardKind.DitaInline:
                if (!FootnoteClipboard.TryDecode(payload.Html, out var inlineNodes, out var inlineError))
                {
                    StatusRequested?.Invoke(this, Loc.T("Author_ClipboardFootnoteMalformed", inlineError ?? string.Empty));
                    return Task.FromResult(false);
                }

                pasted = PasteInlineAtInsertPoint(inlineNodes);
                break;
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
                pasted = PasteTableAtInsertPoint(payload);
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

    /// <summary>
    /// Внутреннее фразовое выделение со сноской — в точный слот: фразовые узлы оборачиваются в <c>p</c>, который
    /// встаёт ровно в слот (или в допустимое место выше по контент-модели). Один шаг отмены; до него — пробная
    /// проверка места и содержимого без изменения документа.
    /// </summary>
    private bool PasteInlineAtInsertPoint(IReadOnlyList<DitaNode> nodes)
    {
        if (Document is null || CurrentNode is null || CurrentInsertPoint is null || nodes.Count == 0)
        {
            return false;
        }

        var paragraph = DitaNode.Element("p");
        foreach (var node in nodes)
        {
            paragraph.Add(node.CloneDeep());
        }

        // Проверка содержимого и места до изменения документа (и до переименования id).
        if (!FitsDraftSubtree(paragraph) ||
            InsertionPlanner.PlaceBlocks(CurrentNode, new[] { paragraph }, CurrentInsertPoint) is null)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        BlockClipboard.MakeIdsUnique(Document, new[] { paragraph });
        if (!Surface.InsertBlocks(new[] { paragraph }))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", 1));
        return true;
    }

    /// <summary>
    /// Вставка внутреннего фразового выделения (со сноской) в позицию курсора активного редактора: выделение
    /// заменяется, фразовые узлы вставляются по порядку, <c>id</c> уникализируются. Вся операция — один шаг
    /// отмены; до него — пробная проверка контент-модели без изменения документа.
    /// </summary>
    private bool PasteInline(BlockEditor editor, IReadOnlyList<DitaNode> nodes)
    {
        if (Document is null || nodes.Count == 0)
        {
            return false;
        }

        var content = editor.Content;
        var selection = editor.TextArea.Selection;
        var offset = selection.IsEmpty ? editor.CaretOffset : selection.SurroundingSegment.Offset;
        var length = selection.IsEmpty ? 0 : selection.SurroundingSegment.Length;

        if (!InlinePasteFits(content, offset, length, nodes))
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        BlockClipboard.MakeIdsUnique(Document, nodes);
        FlushPendingEdits();
        BeforeStructuralEdit?.Invoke(this, Loc.T("Msg_PasteBlocks0", nodes.Count));

        if (!selection.IsEmpty)
        {
            var segment = selection.SurroundingSegment;
            editor.Document.Remove(segment.Offset, segment.Length);
        }

        foreach (var node in nodes)
        {
            if (node.Kind == NodeKind.Text)
            {
                editor.InsertTyped(node.Value);
            }
            else
            {
                editor.InsertFragment(node);
            }
        }

        var caret = editor.CaretOffset;
        editor.Flush();
        editor.TextArea.Focus();
        RebuildAround(editor.Node, editor.Node, caret);
        StatusRequested?.Invoke(this, Loc.T("Author_BlocksPasted0", nodes.Count));
        return true;
    }

    /// <summary>
    /// Пробная вставка фразовых узлов в позицию курсора без изменения документа: копия блока, вставка узлов в
    /// его участок и проверка всей получившейся модели по контент-модели каталога.
    /// </summary>
    private static bool InlinePasteFits(InlineContent content, int offset, int length, IReadOnlyList<DitaNode> nodes)
    {
        if (DitaCatalog.Default.Get(content.Node.Name) is not { IsMixed: true })
        {
            return false;
        }

        var afterIndex = content.After is null ? -1 : content.Node.IndexOf(content.After);
        var beforeIndex = content.Before is null ? -1 : content.Node.IndexOf(content.Before);
        if (content.After is not null && afterIndex < 0 || content.Before is not null && beforeIndex < 0)
        {
            return false;
        }

        var host = content.Node.CloneDeep();
        var probe = InlineContent.Segment(
            host,
            afterIndex >= 0 ? host.Children[afterIndex] : null,
            beforeIndex >= 0 ? host.Children[beforeIndex] : null);

        offset = Math.Clamp(offset, 0, probe.Length);
        length = Math.Clamp(length, 0, probe.Length - offset);
        probe.Replace(offset, length, string.Empty);

        var at = offset;
        foreach (var node in nodes)
        {
            if (node.Kind == NodeKind.Text)
            {
                probe.Replace(at, 0, node.Value);
                at += node.Value.Length;
                continue;
            }

            at += probe.InsertFragment(at, node.CloneDeep());
        }

        probe.WriteBack();
        return FitsDraftSubtree(host);
    }

    /// <summary>
    /// HTML из буфера в блоки DITA: сноски Word проходят через <see cref="FootnoteHtml"/>, иначе возвращается обычный
    /// результат <see cref="HtmlToDita"/>. Обычный HTML (таблицы, картинки, списки) не проверяется валидатором сносок —
    /// он не должен менять прежнее поведение вставки под ограниченным каталогом. <paramref name="error"/> —
    /// распознанная, но повреждённая сноска Word.
    /// </summary>
    private static (IReadOnlyList<DitaNode> Blocks, string? Error) ConvertClipboardHtml(
        string html, Func<string, string?> imageResolver, HtmlToDitaOptions options)
    {
        if (!LooksLikeWordFootnotes(html))
        {
            return (HtmlToDita.Convert(html, imageResolver, options), null);
        }

        var footnote = FootnoteHtml.Convert(html, imageResolver, options);
        return footnote.Error is not null
            ? (Array.Empty<DitaNode>(), footnote.Error)
            : (footnote.Blocks, null);
    }

    /// <summary>Похоже ли на HTML Word со сносками: ссылка на определение <c>#_ftn…</c> или определение
    /// <c>mso-element:footnote</c>. Без этих маркеров обычный HTML идёт прежним путём <see cref="HtmlToDita"/>.</summary>
    private static bool LooksLikeWordFootnotes(string html) =>
        html.Contains("#_ftn", StringComparison.Ordinal) ||
        html.Contains("mso-element:footnote", StringComparison.OrdinalIgnoreCase);

    /// <summary>Блоки из HTML — в точный слот: таблица остаётся таблицей, ссылка — xref, картинка — image.</summary>
    private bool PasteHtmlAtInsertPoint(string html)
    {
        if (Document is null || CurrentNode is not { } current)
        {
            return false;
        }

        var options = new HtmlToDitaOptions(FlattenLists: true);

        // Сначала — только разбор и проверка места: картинки из HTML пока не сохраняются на диск.
        var previewWrites = new ImageWriteSet { DryRun = true };
        var (preview, previewError) = ConvertClipboardHtml(html, src => SaveImageSource(src, previewWrites), options);
        if (previewError is not null)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_ClipboardFootnoteMalformed", previewError));
            return false;
        }

        if (previewWrites.SaveFailed)
        {
            // Картинку из HTML нужно сохранить, а пути документа (или проекта) нет — молча её не теряем.
            StatusRequested?.Invoke(this, Loc.T("Author_ImageFolderIsNotAvailable"));
            return false;
        }

        if (preview.Count == 0)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
            return false;
        }

        if (InsertionPlanner.PlaceBlocks(current, preview, CurrentInsertPoint) is null)
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        var writes = new ImageWriteSet();
        BlockPlacement placement;
        IReadOnlyList<DitaNode> blocks;
        try
        {
            (blocks, var blockError) = ConvertClipboardHtml(html, src => SaveImageSource(src, writes), options);
            if (blockError is not null)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_ClipboardFootnoteMalformed", blockError));
                return false;
            }

            if (writes.SaveFailed)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_ImageFolderIsNotAvailable"));
                return false;
            }

            if (blocks.Count == 0)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_TheClipboardHasNoDITABlocks"));
                return false;
            }

            // Если сохранить часть картинок не удалось, набор блоков мог измениться: проверяем его снова.
            if (InsertionPlanner.PlaceBlocks(current, blocks, CurrentInsertPoint) is not { } actual)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                return false;
            }

            placement = actual;
            BlockClipboard.MakeIdsUnique(Document, blocks);
            ClearOutline();
            if (!Surface.InsertBlocks(blocks))
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
                return false;
            }

            writes.Commit(blocks);
        }
        catch
        {
            // Rollback закрепит файлы, на которые уже ссылаются вставленные узлы; осиротевшие до вставки уберёт.
            writes.Rollback(Document);
            throw;
        }

        var childIndex = EditCommands.ChildIndexForElementIndex(placement.Parent, placement.ElementIndex);
        SelectSpan(new BlockSpan(placement.Parent, childIndex, childIndex + blocks.Count - 1), focus: true);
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

    /// <summary>
    /// Табличный текст — таблицей в точный слот (или выше по контент-модели); не текст с табуляциями.
    /// Своя таблица «Автора» вставляет запомненные строки с разметкой ячеек, в том числе одну ячейку без табуляций
    /// и перевода строки: классификатор не должен превращать прежде работавшую вставку в отказ.
    /// </summary>
    private bool PasteTableAtInsertPoint(ClipboardPayload payload)
    {
        var text = payload.Text!;
        IReadOnlyList<IReadOnlyList<PastedCell>>? rows = null;
        if (TableClipboard.LastCopied is { } owned && owned.Text == text && owned.Rows.Count > 0)
        {
            rows = owned.Rows;
        }
        else if (TableClipboard.Parse(text) is { } parsed)
        {
            rows = parsed;
        }
        else if (payload.OwnTable == text)
        {
            // Своя таблица без запомненных строк (например, готовый payload): одна ячейка остаётся ячейкой.
            rows = new List<IReadOnlyList<PastedCell>>
            {
                new List<PastedCell> { new(text) }
            };
        }

        if (rows is null || !Surface.PasteAsTableRows(rows))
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

        // Сначала проверяем место: при отказе файл в «Рисунках» не создаётся вовсе.
        if (!Surface.CanInsertUnnumberedImage())
        {
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }

        var writes = new ImageWriteSet();
        try
        {
            if (SaveImageBytes(png, extension, writes) is not { Length: > 0 } href)
            {
                writes.Rollback(Document);
                StatusRequested?.Invoke(this, Loc.T("Author_ImageFolderIsNotAvailable"));
                return false;
            }

            var image = DitaNode.Element("image");
            image.SetAttribute("href", href);
            if (Surface.InsertUnnumberedImage(image))
            {
                writes.CommitAll();
                StatusRequested?.Invoke(this, Loc.T("Author_ImagePasted0", href));
                return true;
            }

            // Место проверили заранее; сюда попадаем только при неожиданном отказе — файл не оставляем.
            writes.Rollback(Document);
            StatusRequested?.Invoke(this, Loc.T("Author_TheseBlocksCannotBePastedHere"));
            return false;
        }
        catch
        {
            // До вставки узла исключение оставляет файл осиротевшим — убираем; после вставки Rollback
            // закрепит файл по ссылке в документе и не удалит его.
            writes.Rollback(Document);
            throw;
        }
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
    private string? SaveImageSource(string src) => SaveImageSource(src, writes: null);

    /// <summary>
    /// То же с записью созданных файлов в <paramref name="writes"/>; при <see cref="ImageWriteSet.DryRun"/>
    /// адреса только вычисляются, а каталог и файлы не создаются — для предварительной проверки места.
    /// </summary>
    private string? SaveImageSource(string src, ImageWriteSet? writes)
    {
        // Word в HTML ссылается на временный файл (file:///C:/…png) — копируем его в «Рисунки» проекта, как и data:-адрес.
        if (LocalPathOf(src) is { } local && File.Exists(local))
        {
            try
            {
                return SaveImageBytes(File.ReadAllBytes(local), Path.GetExtension(local).ToLowerInvariant() is { Length: > 0 } ext ? ext : ".png", writes);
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
            return SaveImageBytes(Convert.FromBase64String(src[(comma + 1)..]), extension, writes);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Сохраняет картинку в папку «Рисунки» проекта через общий <see cref="ImagePaths"/> и возвращает
    /// <c>href</c> относительно документа. Для <see cref="ImageWriteSet.DryRun"/> адрес только вычисляется
    /// (пробное имя, без записи): предварительной проверке места достаточно формы ссылки.
    /// null — проекта или пути документа нет либо записать не удалось.
    /// </summary>
    private string? SaveImageBytes(byte[] bytes, string extension, ImageWriteSet? writes = null)
    {
        if (Project is null || bytes.Length == 0)
        {
            if (writes is not null)
            {
                writes.SaveFailed = true;
            }

            return null;
        }

        if (writes is { DryRun: true })
        {
            // Предварительная проверка места не пишет на диск: годится любой будущий адрес в «Рисунки».
            var previewDocument = Document?.FilePath;
            if (string.IsNullOrWhiteSpace(previewDocument) || string.IsNullOrWhiteSpace(Project.RootPath))
            {
                writes.SaveFailed = true;
                return null;
            }

            return RefResolver.MakeRelative(previewDocument!,
                Path.Combine(Project.RootPath, ImagePaths.FolderName, "risunok-preview.png"));
        }

        var folder = Path.Combine(Project.RootPath, ImagePaths.FolderName);
        var folderExisted = Directory.Exists(folder);
        if (!folderExisted)
        {
            // Учитываем каталог заранее: он должен исчезнуть при отказе или исключении, как и в прежнем пути.
            writes?.Directories.Add(folder);
        }

        var href = ImagePaths.SaveClipboardImage(Project.RootPath, Document?.FilePath, bytes, extension);
        if (href is null)
        {
            if (writes is not null)
            {
                writes.SaveFailed = true;
            }

            // Каталог «Рисунки» создали сами, а файл записать не вышло — пустой каталог тоже убираем.
            if (!folderExisted && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                try
                {
                    Directory.Delete(folder);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // Уберёт откат вставки или пользователь; маска ошибок — чтобы не подменить причину отказа.
                }
            }

            return null;
        }

        // ImageWriteSet сверяет href узлов и удаляет файл по фактическому полному пути:
        // href теперь относителен документа, а не корня проекта.
        if (writes is not null && ImagePaths.Resolve(Document?.FilePath, Project.RootPath, href) is { } fullPath)
        {
            writes.Add(href, fullPath);
        }

        return href;
    }

    /// <summary>
    /// Созданные одной попыткой вставки файлы и каталоги «Рисунки». <see cref="DryRun"/> только вычисляет адреса
    /// для предварительной проверки места. <see cref="Commit(DitaNode?)"/> помечает файлы, на которые уже
    /// ссылаются вставленные узлы (их удалять нельзя); <see cref="Rollback"/> убирает только непомеченное созданное
    /// этой попыткой — при отказе или исключении до появления ссылок в документе.
    /// </summary>
    private sealed class ImageWriteSet
    {
        private readonly List<ImageWrite> _writes = new();

        public bool DryRun { get; init; }

        /// <summary>
        /// Картинку из HTML нужно было сохранить, но <see cref="SaveImageBytes"/> вернул null:
        /// нет проекта или пути документа, недопустимое расширение либо запись не удалась.
        /// Такую вставку нельзя завершать молча с потерей картинки.
        /// </summary>
        public bool SaveFailed { get; set; }

        public List<string> Directories { get; } = new();

        public void Add(string href, string fullPath) => _writes.Add(new ImageWrite(href, fullPath));

        /// <summary>Помечает как нужные файлы, на которые ссылается поддерево <paramref name="node"/>.</summary>
        public void Commit(DitaNode? node)
        {
            if (node is null)
            {
                return;
            }

            var hrefs = HrefsIn(node);
            if (hrefs.Count == 0)
            {
                return;
            }

            foreach (var write in _writes)
            {
                if (hrefs.Contains(write.Href))
                {
                    write.Kept = true;
                }
            }
        }

        /// <summary>Помечает файлы, на которые ссылаются любые узлы из <paramref name="nodes"/>.</summary>
        public void Commit(IEnumerable<DitaNode> nodes)
        {
            var hrefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in nodes)
            {
                hrefs.UnionWith(HrefsIn(node));
            }

            if (hrefs.Count == 0)
            {
                return;
            }

            foreach (var write in _writes)
            {
                if (hrefs.Contains(write.Href))
                {
                    write.Kept = true;
                }
            }
        }

        public void CommitAll()
        {
            foreach (var write in _writes)
            {
                write.Kept = true;
            }
        }

        /// <summary>
        /// Убирает незакреплённые файлы и опустевшие созданные каталоги. Если передан документ, сначала
        /// закрепляются файлы, на которые в нём уже есть ссылки: исключение после вставки узлов не должно
        /// удалять нужные им картинки.
        /// </summary>
        public void Rollback(DitaDocument? document = null)
        {
            if (document is not null)
            {
                Commit(document.Root);
            }

            for (var i = _writes.Count - 1; i >= 0; i--)
            {
                var write = _writes[i];
                if (write.Kept)
                {
                    continue;
                }

                try
                {
                    if (File.Exists(write.Path))
                    {
                        File.Delete(write.Path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // Не удалось убрать созданный файл — не маскируем исходную ошибку вставки.
                }
            }

            _writes.Clear();
            for (var i = Directories.Count - 1; i >= 0; i--)
            {
                try
                {
                    var directory = Directories[i];
                    if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // В каталоге уже что-то есть или он занят — не трогаем чужое содержимое.
                }
            }

            Directories.Clear();
        }

        private static HashSet<string> HrefsIn(DitaNode node)
        {
            var hrefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in node.DescendantsAndSelf())
            {
                if (candidate.Kind == NodeKind.Element && candidate.GetAttribute("href") is { Length: > 0 } href)
                {
                    hrefs.Add(href);
                }
            }

            return hrefs;
        }

        private sealed class ImageWrite(string href, string fullPath)
        {
            public string Href { get; } = href;

            public string Path { get; } = fullPath;

            public bool Kept { get; set; }
        }
    }
}
