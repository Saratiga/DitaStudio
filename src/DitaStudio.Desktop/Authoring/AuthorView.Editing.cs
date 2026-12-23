using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Authoring;

// Структурные правки по клавишам (Enter, Backspace, Delete, Tab) и переходы между блоками.
public sealed partial class AuthorView
{
    private void OnStructureRequested(object? sender, StructureRequestEventArgs e)
    {
        if (Document is null)
        {
            return;
        }

        if (sender is not BlockEditor editor)
        {
            return;
        }

        e.Handled = e.Request switch
        {
            StructureRequest.Split => HandleSplit(editor, e.CaretOffset),
            StructureRequest.MergeWithPrevious => HandleMerge(e.Node),
            StructureRequest.DeleteForward => HandleDeleteForward(e.Node),
            StructureRequest.Indent => HandleIndent(e.Node, outdent: false),
            StructureRequest.Outdent => HandleIndent(e.Node, outdent: true),
            StructureRequest.NextBlock => MoveFocus(editor, 1),
            StructureRequest.PreviousBlock => MoveFocus(editor, -1),
            StructureRequest.InsertAfterBlock => ShowInsertMenuAfter(editor),
            StructureRequest.RemoveEmptyBlockAfterBackspace => HandleRemoveEmptyBlockAfterBackspace(e.Node),
            _ => false
        };
    }

    /// <summary>Правка детей <paramref name="parent"/>; <paramref name="changed"/> — блоки с новым содержимым.</summary>
    private void Edited(string description, DitaNode parent, DitaNode[] changed, Func<DitaNode?> edit, Func<DitaNode, int>? caret = null)
    {
        BeforeStructuralEdit?.Invoke(this, description);
        var focus = edit();
        Modified();
        RefreshChildren(parent, changed, focus, focus is null || caret is null ? 0 : caret(focus));
    }

    /// <summary>Подсказка по Enter в конце блока включена («Структура → Подсказка по Enter»).</summary>
    public static bool EnterSuggestionsEnabled { get; set; } = true;

    /// <summary>Открытая сейчас подсказка по Enter (или null).</summary>
    public ElementSuggestions? Suggestions { get; private set; }

    private bool HandleSplit(BlockEditor editor, int caretOffset)
    {
        if (editor.Node.Name == "fn")
        {
            return true; // текст сноски — один абзац: Enter в нём ничего не делает
        }

        if (EnterSuggestionsEnabled && caretOffset >= editor.Content.Length && editor.Content.IsLastSegment)
        {
            ShowSuggestions(editor);
            return true;
        }

        return SplitNow(editor, caretOffset);
    }

    /// <summary>
    /// Подсказка по Enter: первой строкой — прежнее действие Enter, дальше элементы, допустимые
    /// после текущего блока, и (если блок последний в родителе) — после родителя.
    /// </summary>
    private void ShowSuggestions(BlockEditor editor)
    {
        var node = editor.Node;
        var catalog = DitaCatalog.Default;
        var items = new List<ElementSuggestion>();
        var slots = new Dictionary<ElementSuggestion, BlockPlacement>();
        var paragraphPlace = InsertionPlanner.PlaceBlock(node, "p");
        var defaultTitle = node.Name == "cmd" && node.Parent is { Name: "step" or "substep" }
            ? Loc.T("Author_NextStep")
            : node.Name == "entry" ? Loc.T("Author_NewParagraphInTheCell") : Describe(node.Name);
        items.Add(new ElementSuggestion(null, defaultTitle + Loc.T("Author_AsUsual"),
            Loc.T("Author_WhatEnterDidWithoutTheHint")));

        // В ячейке таблицы (текст прямо в entry) блоки вставляются внутрь ячейки — как в любом блоке вне таблицы.
        var insideCell = new Dictionary<ElementSuggestion, DitaNode>();
        if (node.Name == "entry")
        {
            foreach (var def in catalog.InsertableAt(node, node.ElementChildren().Count())
                         .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty))
                         .DistinctBy(d => d.Name)
                         .OrderBy(d => string.IsNullOrEmpty(d.Description) ? d.Name : d.Description, StringComparer.CurrentCulture))
            {
                var item = new ElementSuggestion(def.Name, Loc.T("Author_01InTheCell", Describe(def.Name), def.Name),
                    Loc.T("Author_01Content2", def.Name, def.Description, def.ModelText));
                items.Add(item);
                insideCell[item] = node;
            }
        }

        var anchor = node;
        for (var level = 0; level < 6 && anchor.Parent is { } parent; level++)
        {
            var where = level == 0 ? string.Empty : Loc.T("Author_After0", anchor.Name);
            var slotIndex = EditCommands.ElementIndexOf(parent, anchor) + 1;
            // Строки, ячейки и секции таблицы не предлагаются: «соседняя ячейка» — не то, что ждут от Enter;
            // выйти из таблицы можно выше по цепочке (после самой таблицы) или по Ctrl+Enter.
            foreach (var def in TablePartParents.Contains(parent.Name)
                         ? Enumerable.Empty<ElementDef>()
                         : catalog.InsertableAt(parent, slotIndex)
                             .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty))
                             .DistinctBy(d => d.Name)
                             .OrderBy(d => string.IsNullOrEmpty(d.Description) ? d.Name : d.Description, StringComparer.CurrentCulture))
            {
                // Обычный абзац в li не предлагаем: он встанет после внешнего списка отдельным пунктом ниже.
                if (def.Name == "p" &&
                    !(paragraphPlace is { } paragraphSlot &&
                      ReferenceEquals(paragraphSlot.Parent, parent) &&
                      paragraphSlot.ElementIndex == slotIndex))
                {
                    continue;
                }

                var item = new ElementSuggestion(def.Name, $"{Describe(def.Name)}  <{def.Name}>{where}",
                    Loc.T("Author_01Content2", def.Name, def.Description, def.ModelText));
                items.Add(item);
                slots[item] = new BlockPlacement(parent, slotIndex);
            }

            // Выше поднимаемся, только если блок — последний в родителе (конец списка, раздела).
            if (EditCommands.NextElement(anchor) is not null || catalog.Get(parent.Name)?.IsTopicType == true)
            {
                break;
            }

            anchor = parent;
        }

        // Один Enter в любом блоке должен оставлять возможность добавить абзац: в пункте списка, шаге, разделе
        // абзац встанет после ближайшего предка, в который <p> допустим (например, после списка).
        if (!items.Any(i => i.Element == "p") && paragraphPlace is { } place)
        {
            var def = catalog.Get("p");
            var anchorNode = place.ElementIndex > 0
                ? place.Parent.ElementChildren().ElementAt(place.ElementIndex - 1)
                : place.Parent;
            var where = ReferenceEquals(anchorNode, node) ? string.Empty : Loc.T("Author_After0", anchorNode.Name);
            var item = new ElementSuggestion("p", $"{Describe("p")}  <p>{where}",
                Loc.T("Author_01Content2", "p", def?.Description ?? string.Empty, def?.ModelText ?? string.Empty));
            items.Add(item);
            slots[item] = place;
        }

        var caret = editor.TextArea.Caret.CalculateCaretRectangle();
        var textView = editor.TextArea.TextView;
        var rect = new Rect(caret.X - textView.ScrollOffset.X, caret.Y - textView.ScrollOffset.Y, 1, caret.Height);
        var popup = new ElementSuggestions(textView, rect, items, chosen =>
        {
            if (chosen.Element is null)
            {
                SplitNow(editor, editor.Content.Length);
            }
            else if (insideCell.TryGetValue(chosen, out var cell))
            {
                InsertIntoCell(cell, chosen.Element);
            }
            else if (slots.TryGetValue(chosen, out var place))
            {
                Surface.InsertElementAt(place.Parent, place.ElementIndex, chosen.Element, allowInsideListItem: chosen.Element == "p");
            }
        });
        popup.Cancelled += (_, _) => editor.FocusEditor(editor.CaretOffset);
        popup.Closed += (_, _) =>
        {
            _root.Children.Remove(popup);
            Suggestions = null;
        };
        _root.Children.Add(popup);
        Suggestions = popup;
        popup.IsOpen = true;
    }

    // ---- «Вставить после блока»: Ctrl+Enter и двойной щелчок по свободному месту

    /// <summary>Предки, внутри которых нового блока не бывает: строки и ячейки таблицы предлагать не нужно —
    /// выход из таблицы делается по самой таблице.</summary>
    private static readonly HashSet<string> TablePartParents = new() { "tgroup", "tbody", "thead", "row", "strow", "sthead" };

    private sealed record InsertSlot(DitaNode Parent, int Index, bool Inside, DitaNode Anchor);

    /// <summary>Открытое сейчас меню «вставить после блока» (или null).</summary>
    public ElementSuggestions? InsertMenu => Suggestions;

    private bool ShowInsertMenuAfter(BlockEditor editor)
    {
        var caret = editor.TextArea.Caret.CalculateCaretRectangle();
        var textView = editor.TextArea.TextView;
        var rect = new Rect(caret.X - textView.ScrollOffset.X, caret.Y - textView.ScrollOffset.Y, 1, caret.Height);
        return OpenInsertMenu(editor.Node, null, textView, rect, () => editor.FocusEditor(editor.CaretOffset));
    }

    /// <summary>
    /// Двойной щелчок по свободному месту (под последним блоком, между блоками, в пустом контейнере):
    /// то же меню допустимых элементов, что и по Enter, для места после ближайшего блока над точкой.
    /// <paramref name="point"/> — в координатах панели документа. false — вставлять некуда.
    /// </summary>
    public bool ShowInsertMenuAt(Point point)
    {
        if (Document is null || _order.Count == 0)
        {
            return false;
        }

        // Пустой контейнер (div без содержимого): меню предлагает вставить внутрь.
        DitaNode? emptyContainer = null;
        var smallest = double.MaxValue;
        foreach (var (node, view) in _views)
        {
            if (node.ElementChildren().Any() || !string.IsNullOrWhiteSpace(node.InnerText) || view.GetVisualRoot() is null || DitaCatalog.Default.Get(node.Name) is null ||
                view.TranslatePoint(new Point(0, 0), _panel) is not { } origin)
            {
                continue;
            }

            var bounds = new Rect(origin, view.Bounds.Size);
            if (bounds.Contains(point) && bounds.Width * bounds.Height < smallest)
            {
                smallest = bounds.Width * bounds.Height;
                emptyContainer = node;
            }
        }

        // Ближайший блок над точкой (а если точка выше всех — первый).
        BlockEditor? above = null;
        var aboveTop = double.MinValue;
        foreach (var editor in _order)
        {
            if (editor.GetVisualRoot() is null || editor.Node.Name == "fn" || editor.TranslatePoint(new Point(0, 0), _panel) is not { } top)
            {
                continue;
            }

            if (top.Y <= point.Y && top.Y >= aboveTop)
            {
                above = editor;
                aboveTop = top.Y;
            }
        }

        above ??= _order.FirstOrDefault(e => e.Node.Name != "fn");
        if (above is null && emptyContainer is null)
        {
            return false;
        }

        return OpenInsertMenu(above?.Node, emptyContainer, _panel, new Rect(point, new Size(1, 1)), () => above?.FocusEditor(above.CaretOffset));
    }

    private bool OpenInsertMenu(DitaNode? anchor, DitaNode? emptyContainer, Control target, Rect rect, Action cancelled,
        (DitaNode Parent, int Index)? before = null)
    {
        var catalog = DitaCatalog.Default;
        var items = new List<ElementSuggestion>();
        var slots = new Dictionary<ElementSuggestion, InsertSlot>();

        void Offer(DitaNode parent, int index, string where, bool inside)
        {
            foreach (var def in catalog.InsertableAt(parent, index)
                         .Where(d => d.Display is not (DisplayKind.Inline or DisplayKind.Empty))
                         .DistinctBy(d => d.Name)
                         .OrderBy(d => string.IsNullOrEmpty(d.Description) ? d.Name : d.Description, StringComparer.CurrentCulture))
            {
                var item = new ElementSuggestion(def.Name, $"{Describe(def.Name)}  <{def.Name}> — {where}",
                    Loc.T("Author_01Content2", def.Name, def.Description, def.ModelText));
                items.Add(item);
                slots[item] = new InsertSlot(parent, index, inside, anchor ?? emptyContainer ?? parent);
            }
        }

        if (emptyContainer is not null)
        {
            Offer(emptyContainer, 0, Loc.T("Author_Inside0", emptyContainer.Name), inside: true);
        }

        if (before is var (beforeParent, beforeIndex))
        {
            Offer(beforeParent, beforeIndex, Loc.T("Author_BeforeThisBlock"), inside: false);
        }

        var level = anchor;
        for (var depth = 0; depth < 6 && level?.Parent is { } parent; depth++)
        {
            if (!TablePartParents.Contains(parent.Name))
            {
                Offer(parent, EditCommands.ElementIndexOf(parent, level) + 1, depth == 0 ? Loc.T("Author_AfterThisBlock") : Loc.T("Author_After02", level.Name), inside: false);
            }

            if (catalog.Get(parent.Name)?.IsTopicType == true)
            {
                break;
            }

            level = parent;
        }

        if (items.Count == 0)
        {
            return false;
        }

        var popup = new ElementSuggestions(target, rect, items, chosen =>
        {
            if (chosen.Element is not null && slots.TryGetValue(chosen, out var slot))
            {
                InsertAtSlot(slot, chosen.Element);
            }
        });
        popup.Cancelled += (_, _) => cancelled();
        popup.Closed += (_, _) =>
        {
            _root.Children.Remove(popup);
            Suggestions = null;
        };
        _root.Children.Add(popup);
        Suggestions = popup;
        popup.IsOpen = true;
        return true;
    }

    private void InsertAtSlot(InsertSlot slot, string element)
    {
        // Явный выбор из меню — единственное место, где разрешён второй p внутри li.
        // Меню двойного щелчка по свободному месту открывается без курсора в тексте:
        // якорем для планировщика становится блок, относительно которого выбрано место.
        if (CurrentNode is null)
        {
            CurrentNode = slot.Anchor;
        }

        Surface.InsertElementAt(slot.Parent, slot.Index, element, allowInsideListItem: true);
    }

    private void OnScrollPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_panel).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // Двойной щелчок в тексте блока выделяет слово — меню только по свободному месту.
        for (var source = e.Source as Avalonia.Visual; source is not null; source = Avalonia.VisualTree.VisualExtensions.GetVisualParent(source))
        {
            if (source is BlockEditor or Avalonia.Controls.Primitives.ScrollBar or Avalonia.Controls.Primitives.Popup)
            {
                return;
            }
        }

        // Поле слева от блоков — полоса выделения: блок на этой высоте выделяется целиком.
        if (e.ClickCount == 1 && e.GetPosition(_panel).X < 0 && SelectFromMargin(e.GetPosition(_panel), e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift)))
        {
            e.Handled = true;
            return;
        }

        // Щелчок по свободному месту снимает выделение (рамку выбранного блока и выделенный текст) и ставит
        // точку вставки — черту после блока над щелчком: туда пойдёт ввод, Enter-меню, вставка и палитра.
        if (e.ClickCount == 1)
        {
            Deselect();
            if (PlaceInsertPointAt(e.GetPosition(_panel)))
            {
                e.Handled = true;
            }

            return;
        }

        if (e.ClickCount == 2 && ShowInsertMenuAt(e.GetPosition(_panel)))
        {
            e.Handled = true;
        }
    }

    /// <summary>Снимает выделение: подсветку рамки выбранного блока и выделенный текст во всех редакторах;
    /// текущим остаётся блок, в котором стоит курсор.</summary>
    public void Deselect()
    {
        ClearHighlight();
        foreach (var editor in _order)
        {
            if (!editor.TextArea.Selection.IsEmpty)
            {
                editor.TextArea.ClearSelection();
            }
        }

        CurrentNode = _activeEditor is not null && _order.Contains(_activeEditor) ? _activeEditor.Node : null;
        if (_activeEditor is not null)
        {
            HighlightEditor(_activeEditor);
        }
    }

    /// <summary>Узел, чья рамка подсвечена как выбранная (для тестов).</summary>
    public DitaNode? HighlightedNode => _currentBorder?.Tag as DitaNode;

    private static string Describe(string name) =>
        DitaCatalog.Default.Get(name)?.Description is { Length: > 0 } description ? description : name;

    /// <summary>Новый блок после <paramref name="anchor"/>, курсор — в его первое текстовое место.</summary>
    private void InsertAfterBlock(DitaNode anchor, string element)
    {
        if (InsertionPlanner.PlaceBlock(anchor, element) is null)
        {
            return;
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_Insert0", element));
        if (InsertionPlanner.InsertBlock(anchor, element) is not { } created)
        {
            return;
        }

        ParagraphFormatting.WithDocumentDefaults(Document!, new[] { created }, anchor);
        Modified();
        var focus = created.DescendantsAndSelf().FirstOrDefault(n => n.Kind == NodeKind.Element &&
            DitaCatalog.Default.Get(n.Name) is { IsMixed: true }) ?? created;
        RefreshChildren(created.Parent!, Array.Empty<DitaNode>(), focus);
    }

    /// <summary>Очищает ячейку таблицы (Delete у выделенной ячейки): текст и блоки уходят, сама ячейка остаётся.</summary>
    private void ClearCell(DitaNode cell)
    {
        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_ClearCell"));
        foreach (var child in cell.Children.ToList())
        {
            child.RemoveSelf();
        }

        Modified();
        RebuildAround(cell, cell);
    }

    /// <summary>Блок внутрь ячейки таблицы — после её текста.</summary>
    private void InsertIntoCell(DitaNode cell, string element)
    {
        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_Insert0InCell", element));
        if (EditCommands.Append(cell, element) is not { } created)
        {
            return;
        }

        ParagraphFormatting.WithDocumentDefaults(Document!, new[] { created }, CurrentNode);
        Modified();
        var focus = created.DescendantsAndSelf().FirstOrDefault(n => n.Kind == NodeKind.Element && DitaCatalog.Default.Get(n.Name) is { IsMixed: true }) ?? created;
        RebuildAround(cell, focus);
    }

    /// <summary>
    /// Enter в тексте ячейки: ячейка не делится на две (это сломало бы строку таблицы), а текст раскладывается по
    /// абзацам внутри неё — до курсора и после. Дальше Enter работает в этих абзацах как обычно.
    /// </summary>
    private bool SplitCell(BlockEditor editor, int caretOffset)
    {
        var cell = editor.Node;
        if (cell.ElementChildren().Any(child => DitaCatalog.Default.Get(child.Name) is { IsInline: false }) ||
            !DitaCatalog.Default.CanInsert(cell, "p", 0))
        {
            // В ячейке уже есть блоки (абзацы, списки) — новый абзац встаёт после них.
            BeforeStructuralEdit?.Invoke(this, Loc.T("Author_NewParagraphInTheCell"));
            if (EditCommands.Append(cell, "p") is not { } appended)
            {
                return true;
            }

            ParagraphFormatting.WithDocumentDefault(Document!, appended);
            Modified();
            RebuildAround(cell, appended);
            return true;
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_NewParagraphInTheCell"));
        var tail = DitaNode.Element("p");
        if (!editor.Content.SplitInto(caretOffset, tail))
        {
            return true;
        }

        var head = DitaNode.Element("p");
        foreach (var child in cell.Children.ToList())
        {
            cell.Remove(child);
            head.Add(child);
        }

        cell.Add(head);
        cell.Add(tail);
        ParagraphFormatting.WithDocumentDefaults(Document!, new[] { head, tail });
        Modified();
        RebuildAround(cell, tail);
        return true;
    }

    private bool SplitNow(BlockEditor editor, int caretOffset)
    {
        var node = editor.Node;
        if (node.Name == "entry")
        {
            return SplitCell(editor, caretOffset);
        }

        if (node.Name == "stentry")
        {
            return true; // ячейка простой таблицы — только текст: Enter в ней ничего не делает
        }

        // В шаге Enter создаёт следующий шаг, а не второй cmd.
        if (node.Name == "cmd" && node.Parent is { Name: "step" or "substep" } step)
        {
            BeforeStructuralEdit?.Invoke(this, Loc.T("Author_NewStep"));
            if (EditCommands.InsertAfter(step, step.Name) is not { } createdStep)
            {
                return false;
            }

            Modified();
            RebuildAround(step.Parent!, createdStep.FirstElement("cmd") ?? createdStep);
            return true;
        }

        if (node.Parent is not { } parent)
        {
            return false;
        }

        BeforeStructuralEdit?.Invoke(this, Loc.T("Author_SplitBlock"));
        if (BlockOperations.SplitBlock(editor.Content, caretOffset, Document) is not { } created)
        {
            return false;
        }

        Modified();
        RefreshChildren(parent, new[] { node }, created);
        return true;
    }

    private bool HandleMerge(DitaNode node)
    {
        if (node.Name == "fn")
        {
            return false; // Backspace в начале текста сноски не сливает её с соседями
        }

        // Backspace в начале пункта вложенного списка — на уровень выше (как Shift+Tab): пункт не «становится первым уровнем»
        // и не сливается с внешним пунктом, а его подсписок едет с ним.
        if (BlockOperations.ListItemFor(node) is { } nested && nested.Parent?.Parent is { Name: "li" or "step" or "substep" })
        {
            return HandleIndent(node, outdent: true);
        }

        // Backspace перед текстом нумерованного абзаца «стирает» его «№»: абзац становится обычным (слияния с предыдущим не будет).
        if (node.Name == "p" && HeadingNumbering.TokenOf(node) is { } numbered)
        {
            BeforeStructuralEdit?.Invoke(this, Loc.T("Msg_ChangeOutputFormatting"));
            EditCommands.ToggleOutputClassToken(node, numbered);
            Modified();
            RefreshChildren(node.Parent!, new[] { node }, node);
            StatusRequested?.Invoke(this, Loc.T("Msg_TheParagraphIsNoLongerNumbered"));
            return true;
        }

        if (EditCommands.PreviousElement(node) is not { } previous)
        {
            return false;
        }

        var offset = InlineContent.FromNode(previous).Length;
        if (previous.Name != node.Name)
        {
            // Пустой блок после элемента другого типа просто удаляется.
            if (InlineContent.FromNode(node).Length > 0)
            {
                return false;
            }

            Edited(Loc.T("Author_DeleteEmptyBlock"), node.Parent!, new[] { node }, () => EditCommands.Delete(node) ? previous : node, focus => ReferenceEquals(focus, previous) ? offset : 0);
            return true;
        }

        Edited(Loc.T("Author_MergeBlocks"), node.Parent!, new[] { previous, node }, () => EditCommands.MergeWithPrevious(node), _ => offset);
        return true;
    }

    /// <summary>Delete в конце блока — присоединяет следующий блок того же типа.</summary>
    private bool HandleDeleteForward(DitaNode node)
    {
        if (EditCommands.NextElement(node) is not { } next || next.Name != node.Name)
        {
            return false;
        }

        var offset = InlineContent.FromNode(node).Length;
        Edited(Loc.T("Author_MergeBlocks"), next.Parent!, new[] { node, next }, () => EditCommands.MergeWithPrevious(next), _ => offset);
        return true;
    }

    /// <summary>
    /// Backspace стёр последний знак текстового блока — блок удаляется целиком, если это допустимо по контент-модели
    /// и не оставляет родителя без блока. Снимок отмены не делается: удаление текста уже вошло в шаг ввода
    /// (DocumentView.OnTextChanging), отдельный структурный шаг дал бы лишний пункт отмены.
    /// </summary>
    private bool HandleRemoveEmptyBlockAfterBackspace(DitaNode node)
    {
        if (node.Parent is not { } parent || node.Name == "title" || !VisibleContent.IsEmptyTextBlock(node))
        {
            return false;
        }

        // Нельзя удалять единственный обязательный/последний блок: пользователю некуда будет поставить курсор.
        var previous = EditCommands.PreviousElement(node);
        var next = EditCommands.NextElement(node);
        if (previous is null && next is null)
        {
            return false;
        }

        var names = DitaCatalog.ChildNames(parent);
        var index = EditCommands.ElementIndexOf(parent, node);
        var parentDef = DitaCatalog.Default.Get(parent.Name);
        if (parentDef is null || !parentDef.Automaton.CanRemoveAt(names, index))
        {
            return false; // удаление нарушило бы контент-модель
        }

        node.RemoveSelf();
        Modified();
        var focus = previous ?? next;
        RefreshChildren(parent, new[] { node }, focus, focus == previous ? InlineContent.FromNode(focus).Length : 0);
        return true;
    }

    // Идёт удаление пустого краткого описания: повторный вызов из обработчика записи текста не нужен.
    private bool _droppingEmptyShortdesc;

    /// <summary>Первое место в поддереве, перед которым можно поставить точку вставки (сам узел или его первый блочный потомок).</summary>
    private static DitaNode? FirstPlaceableDescendant(DitaNode node) =>
        node.DescendantsAndSelf().FirstOrDefault(n => n.Parent is not null && CanHoldInsertPoint(n, before: true));

    /// <summary>
    /// Стерли весь текст краткого описания — элемент уходит целиком: пустой <c>shortdesc</c> остаётся блоком под заголовком
    /// (со своей подписью), и ни курсор туда не поставить, ни абзац вставить. Курсор — в следующий блок или к родителю.
    /// </summary>
    private void DropEmptyShortdesc(DitaNode node)
    {
        if (_droppingEmptyShortdesc || node.Name != "shortdesc" || node.Parent is not { } parent)
        {
            return;
        }

        _droppingEmptyShortdesc = true;
        try
        {
            var hasEditor = _editors.TryGetValue(node, out var editor);
            var hadFocus = hasEditor && editor!.TextArea.IsKeyboardFocusWithin;
            if (editor is not null)
            {
                // Текст ещё в редакторе, а не в модели: пустой он там окажется только после записи.
                if (editor.Content.Length > 0)
                {
                    return;
                }

                editor.Flush();
            }

            if (node.ElementChildren().Any() || node.InnerText.Trim().Length > 0)
            {
                return;
            }

            var focus = EditCommands.NextElement(node) ?? parent;
            BeforeStructuralEdit?.Invoke(this, Loc.T("Author_DeleteEmptyBlock"));
            EditCommands.Delete(node);
            Modified();
            RebuildAround(parent, focus);
            if (hadFocus && FirstPlaceableDescendant(focus) is { } anchor)
            {
                // Курсор был в стёртом описании — под заголовком остаётся курсор-черта: печатание создаёт там абзац.
                PlaceInsertPointBefore(anchor);
            }

            StatusRequested?.Invoke(this, Loc.T("Author_DeleteEmptyBlock"));
        }
        finally
        {
            _droppingEmptyShortdesc = false;
        }
    }

    private bool HandleIndent(DitaNode node, bool outdent)
    {
        if (BlockOperations.ListItemFor(node) is not { } item)
        {
            return false;
        }

        // Затрагивается список пункта (Tab) или внешний список (Shift+Tab).
        var changed = outdent ? item.Parent?.Parent?.Parent ?? item : item.Parent!;
        BeforeStructuralEdit?.Invoke(this, outdent ? Loc.T("Author_DecreaseLevel") : Loc.T("Author_IncreaseLevel"));
        if (!(outdent ? BlockOperations.OutdentItem(item) : BlockOperations.IndentItem(item)))
        {
            return false;
        }

        Modified();
        RebuildAround(changed, ReferenceEquals(item, node) ? node : item.FirstElement("cmd") ?? node);
        return true;
    }

    private bool MoveFocus(BlockEditor editor, int direction)
    {
        var index = _order.IndexOf(editor) + direction;
        if (index < 0 || index >= _order.Count)
        {
            return false;
        }

        var next = _order[index];
        next.FocusEditor(direction > 0 ? 0 : next.PlainTextLength);
        next.BringIntoView();
        return true;
    }
}
