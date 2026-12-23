using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Schema;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Сноски и системный буфер обмена: копирование выделения со сноской и вставка его же как настоящей
/// <c>fn</c>, а также запись/чтение текста и HTML одним буфером.</summary>
public sealed class FootnoteClipboardTests
{
    private const string Doc =
        "<concept id=\"c\"><title>Т</title><conbody>" +
        "<p>До <fn id=\"f1\"><p>Текст сноски</p></fn> после.</p>" +
        "<p>Приёмник.</p></conbody></concept>";

    private static (Window Window, AuthorView Author, DitaDocument Document, List<string> Undo) Show(
        string xml, UndoStack? history = null)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) =>
        {
            undo.Add(description);
            if (history is not null)
            {
                author.FlushPendingEdits();
                history.Push(document, description);
            }
        };
        if (history is not null)
        {
            // Как DocumentView.OnTextChanging: снимок делается ДО записи правки в модель — обычная отмена текста.
            author.TextChanging += (_, _) => history.Push(document, "Ввод текста");
        }

        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document, undo);
    }

    private static async Task PutInlineClipboard(AuthorView author, IReadOnlyList<DitaNode> nodes, string text)
    {
        var encoded = FootnoteClipboard.Encode(nodes, text);
        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await ClipboardContent.WriteRichAsync(clipboard, encoded.PlainText, encoded.Html);
    }

    /// <summary>Нажатие клавиши с физической клавишей QWERTY — как настоящая клавиатура.</summary>
    private static void Press(Window window, Key key, RawInputModifiers modifiers)
    {
        var physical = key switch
        {
            Key.C => PhysicalKey.C,
            Key.X => PhysicalKey.X,
            Key.V => PhysicalKey.V,
            _ => PhysicalKey.None
        };
        window.KeyPress(key, modifiers, physical, null);
    }

    /// <summary>Ждёт условие, прокручивая очередь диспетчера: продолжение асинхронной записи в буфер идёт на UI-потоке.</summary>
    private static async Task WaitForAsync(Func<bool> condition, string because, int attempts = 200)
    {
        for (var i = 0; i < attempts; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), because);
    }

    /// <summary>Ждёт, пока реальное нажатие Ctrl+C/X запишет в системный буфер самодостаточный DitaInline.</summary>
    private static async Task<ClipboardPayload> WaitForInlineClipboardAsync(IClipboard clipboard, int attempts = 200)
    {
        ClipboardPayload? payload = null;
        for (var i = 0; i < attempts; i++)
        {
            Dispatcher.UIThread.RunJobs();
            payload = await ClipboardContent.ReadPayloadAsync(clipboard);
            if (ClipboardClassifier.Kind(payload) == ClipboardKind.DitaInline)
            {
                return payload;
            }

            await Task.Delay(10);
        }

        Assert.Fail("в системном буфере нет DitaInline: " +
            (payload is null ? "нет данных" : ClipboardClassifier.Kind(payload).ToString()));
        return payload!;
    }

    private static DitaNode SampleFootnote()
    {
        var fn = DitaNode.Element("fn");
        var paragraph = DitaNode.Element("p");
        paragraph.Add(DitaNode.Text("Текст сноски"));
        fn.Add(paragraph);
        return fn;
    }

    [AvaloniaFact]
    public async Task RichClipboard_KeepsHtmlAndPlainText()
    {
        var author = new AuthorView();
        var window = new Window { Width = 500, Height = 300, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await ClipboardContent.WriteRichAsync(clipboard, "Текст 1", "<p>Текст <sup>1</sup></p>");

        // Плоский текст читается другими приложениями без HTML.
        Assert.Equal("Текст 1", await clipboard.TryGetTextAsync());

        // HTML читается тем же путём, что и при вставке; разметка сохранена.
        var html = await ClipboardContent.ReadHtmlAsync(clipboard);
        Assert.NotNull(html);
        Assert.Contains("Текст", html);
        Assert.Contains("<sup>1</sup>", html);

        window.Close();
    }

    [Fact]
    public void BuildCfHtml_OffsetsSliceTheUtf8FragmentExactly()
    {
        // Многобайтовая кириллица: смещения обязаны быть байтовыми (UTF-8), а не символьными.
        const string html = "<p>Сноска <b>один</b> и «ёлка»</p>";
        var cfHtml = ClipboardContent.BuildCfHtml(html);

        // Заголовок CF_HTML и обёртка <html>…</html> с маркерами фрагмента на месте.
        Assert.StartsWith("Version:0.9\r\nStartHTML:", cfHtml);
        Assert.Contains("<html><body>\r\n<!--StartFragment-->", cfHtml);
        Assert.Contains("<!--EndFragment-->\r\n</body></html>", cfHtml);

        var bytes = System.Text.Encoding.UTF8.GetBytes(cfHtml);
        var startHtml = ParseCfHtmlOffset(cfHtml, "StartHTML");
        var endHtml = ParseCfHtmlOffset(cfHtml, "EndHTML");
        var startFragment = ParseCfHtmlOffset(cfHtml, "StartFragment");
        var endFragment = ParseCfHtmlOffset(cfHtml, "EndFragment");

        // Контекст от StartHTML до EndHTML — это <html>…</html> целиком.
        var context = System.Text.Encoding.UTF8.GetString(bytes, startHtml, endHtml - startHtml);
        Assert.StartsWith("<html>", context);
        Assert.EndsWith("</html>", context);

        // Фрагмент между смещениями — ровно исходный HTML: это проверяет именно байтовые смещения.
        var fragment = System.Text.Encoding.UTF8.GetString(bytes, startFragment, endFragment - startFragment);
        Assert.Equal(html, fragment);
    }

    // ---------------------------------------------------------------- копирование/вставка выделения со сноской

    [AvaloniaFact]
    public async Task RealCtrlC_CopiesFootnoteToSystemClipboard_AndRealCtrlVPastesIntoAnotherEditor()
    {
        var (window, author, document, undo) = Show(Doc);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);

        var firstEditor = author.EditorFor(first)!;
        firstEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        firstEditor.Select(0, firstEditor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Assert.False(firstEditor.TextArea.Selection.IsEmpty);

        // Буфер до нажатия — заведомо не DitaInline, чтобы не принять его за результат.
        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("сброс");
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        Press(window, Key.C, RawInputModifiers.Control);

        // Реальный Ctrl+C: результат в системном буфере (не LastCopied), плоский текст читаем, маркер DitaInline на месте.
        var payload = await WaitForInlineClipboardAsync(clipboard);
        Assert.Equal(ClipboardKind.DitaInline, ClipboardClassifier.Kind(payload));
        var plain = await clipboard.TryGetTextAsync();
        Assert.NotNull(plain);
        Assert.Equal(payload.Text, plain);
        Assert.Contains("До", plain);
        Assert.Contains("после.", plain);
        Assert.DoesNotContain("Текст сноски", plain);
        Assert.Contains(first.Descendants(), n => n.Name == "fn"); // копирование не меняет источник
        Assert.Empty(undo);

        // Реальный Ctrl+V в другой редактор вставляет настоящую сноску, а не символ-плашку и не текст.
        var secondEditor = author.EditorFor(second)!;
        secondEditor.FocusEditor(secondEditor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Press(window, Key.V, RawInputModifiers.Control);
        await WaitForAsync(() => second.Descendants().Any(n => n.Name == "fn"), "Ctrl+V не вставил сноску");
        author.FlushPendingEdits();

        var fn = Assert.Single(second.Descendants().Where(n => n.Name == "fn"));
        Assert.Equal("Текст сноски", fn.InnerText);
        Assert.NotEqual("f1", fn.GetAttribute("id"));
        Assert.DoesNotContain('\uFFFC', second.InnerText);
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task RealCtrlX_CutsAndCopiesFootnote_OneUndoRestoresIt_AndCtrlVPastesIntoAnotherEditor()
    {
        var history = new UndoStack();
        var (window, author, document, undo) = Show(Doc, history);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var original = XmlSerializer.ToXml(document.Root);

        var firstEditor = author.EditorFor(first)!;
        firstEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        firstEditor.Select(0, firstEditor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Assert.False(firstEditor.TextArea.Selection.IsEmpty);

        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("сброс");
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        Press(window, Key.X, RawInputModifiers.Control);

        // Реальный Ctrl+X: выделение (вместе со сноской) уходит из исходного абзаца, модели и редактора.
        await WaitForAsync(
            () =>
            {
                author.FlushPendingEdits();
                return !first.Descendants().Any(n => n.Name == "fn");
            },
            "Ctrl+X не удалил сноску из исходного абзаца");
        Assert.Equal(string.Empty, firstEditor.Text);
        Assert.Equal(string.Empty, first.InnerText);

        // В системном буфере — самодостаточный DitaInline с читаемым плоским текстом.
        var payload = await WaitForInlineClipboardAsync(clipboard);
        Assert.Equal(ClipboardKind.DitaInline, ClipboardClassifier.Kind(payload));
        var plain = await clipboard.TryGetTextAsync();
        Assert.NotNull(plain);
        Assert.Equal(payload.Text, plain);
        Assert.Contains("До", plain);
        Assert.Contains("после.", plain);

        // Обычная отмена текста (снимок до правки, как в DocumentView.OnTextChanging): одного шага хватает.
        Assert.True(history.CanUndo);
        Assert.True(history.Undo(document));
        author.Rebuild();
        author.FlushPendingEdits();
        Assert.False(history.CanUndo);
        Assert.Equal(original, XmlSerializer.ToXml(document.Root));
        var restoredBody = document.Root.FirstElement("conbody")!;
        var restoredFirst = restoredBody.ElementChildren().First();
        var restoredSecond = restoredBody.ElementChildren().ElementAt(1);
        Assert.Contains(restoredFirst.Descendants(), n => n.Name == "fn");
        Assert.Contains('\uFFFC', author.EditorFor(restoredFirst)!.Text);

        // Вырезанное вставляется в другой редактор настоящей сноской со своим id.
        Dispatcher.UIThread.RunJobs(); // раскладка новых редакторов после перестройки — до фокуса
        var secondEditor = author.EditorFor(restoredSecond)!;
        secondEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.True(secondEditor.TextArea.IsFocused);
        Press(window, Key.V, RawInputModifiers.Control);
        await WaitForAsync(() => restoredSecond.Descendants().Any(n => n.Name == "fn"),
            "Ctrl+V не вставил вырезанную сноску");
        author.FlushPendingEdits();

        var fn = Assert.Single(restoredSecond.Descendants().Where(n => n.Name == "fn"));
        Assert.Equal("Текст сноски", fn.InnerText);
        Assert.NotEqual("f1", fn.GetAttribute("id"));
        Assert.DoesNotContain('\uFFFC', restoredSecond.InnerText);
        Assert.Single(undo);
        window.Close();
    }

    // ---------------------------------------------------------------- контекстное меню

    private static MenuItem ContextMenuItem(BlockEditor editor, string header, int? offset = 0) =>
        editor.BuildContextMenu(offset).ItemsSource!.OfType<MenuItem>().Single(i => Equals(i.Header, header));

    private static void ClickMenuItem(MenuItem item) =>
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));

    [AvaloniaFact]
    public async Task ContextMenuCopy_OnFootnoteSelection_CopiesDitaInlineWithFootnote_FromCurrentSelection()
    {
        var (window, author, document, undo) = Show(Doc);
        var first = document.Root.FirstElement("conbody")!.ElementChildren().First();
        var editor = author.EditorFor(first)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select(0, editor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Assert.False(editor.TextArea.Selection.IsEmpty);

        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("сброс");
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        // Меню построено с offset=0, а выделение — весь абзац: пункт обязан взять текущее выделение.
        var copy = ContextMenuItem(editor, "Копировать");
        Assert.True(copy.IsEnabled);
        ClickMenuItem(copy);

        var payload = await WaitForInlineClipboardAsync(clipboard);
        Assert.Equal(ClipboardKind.DitaInline, ClipboardClassifier.Kind(payload));
        Assert.True(FootnoteClipboard.TryDecode(payload.Html, out var nodes, out var decodeError));
        Assert.Null(decodeError);
        Assert.Contains(nodes, n => n.Name == "fn");
        Assert.Equal("Текст сноски", nodes.Single(n => n.Name == "fn").InnerText);

        var plain = await clipboard.TryGetTextAsync();
        Assert.NotNull(plain);
        Assert.Equal(payload.Text, plain);
        Assert.Contains("До", plain);
        Assert.Contains("после.", plain);
        Assert.DoesNotContain("Текст сноски", plain);
        Assert.Contains(first.Descendants(), n => n.Name == "fn"); // копирование не меняет источник
        Assert.Empty(undo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ContextMenuCut_OnFootnoteSelection_CutsAndCopiesDitaInline_OneUndoRestores()
    {
        var history = new UndoStack();
        var (window, author, document, undo) = Show(Doc, history);
        var first = document.Root.FirstElement("conbody")!.ElementChildren().First();
        var original = XmlSerializer.ToXml(document.Root);
        var editor = author.EditorFor(first)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select(0, editor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();

        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("сброс");
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        var cut = ContextMenuItem(editor, "Вырезать");
        Assert.True(cut.IsEnabled);
        ClickMenuItem(cut);

        await WaitForAsync(
            () =>
            {
                author.FlushPendingEdits();
                return !first.Descendants().Any(n => n.Name == "fn");
            },
            "пункт меню «Вырезать» не удалил сноску из исходного абзаца");
        Assert.Equal(string.Empty, editor.Text);
        Assert.Equal(string.Empty, first.InnerText);

        // Без богатого представления в буфере вырезание разрушило бы сноску; здесь она в DitaInline.
        var payload = await WaitForInlineClipboardAsync(clipboard);
        Assert.Equal(ClipboardKind.DitaInline, ClipboardClassifier.Kind(payload));
        Assert.True(FootnoteClipboard.TryDecode(payload.Html, out var nodes, out var decodeError));
        Assert.Null(decodeError);
        Assert.Equal("Текст сноски", nodes.Single(n => n.Name == "fn").InnerText);
        var plain = await clipboard.TryGetTextAsync();
        Assert.NotNull(plain);
        Assert.Equal(payload.Text, plain);
        Assert.Contains("До", plain);
        Assert.Contains("после.", plain);

        // Обычная отмена текста (снимок до правки): одного шага хватает, сноска возвращается.
        Assert.True(history.CanUndo);
        Assert.True(history.Undo(document));
        author.Rebuild();
        author.FlushPendingEdits();
        Assert.False(history.CanUndo);
        Assert.Equal(original, XmlSerializer.ToXml(document.Root));
        var restoredFirst = document.Root.FirstElement("conbody")!.ElementChildren().First();
        Assert.Contains(restoredFirst.Descendants(), n => n.Name == "fn");
        Assert.Empty(undo); // вырезание — обычная правка текста, без структурной обёртки BeforeStructuralEdit
        window.Close();
    }

    [AvaloniaFact]
    public async Task ContextMenuCopyCut_WithoutFootnote_KeepsNativeTextBehavior_AndDisabledWithoutSelection()
    {
        var (window, author, document, _) = Show(Doc);
        var second = document.Root.FirstElement("conbody")!.ElementChildren().ElementAt(1);
        var editor = author.EditorFor(second)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        // Без выделения пункты неактивны — как и раньше.
        Assert.True(editor.TextArea.Selection.IsEmpty);
        var emptyItems = editor.BuildContextMenu(0).ItemsSource!.OfType<MenuItem>().ToList();
        Assert.False(emptyItems.Single(i => Equals(i.Header, "Копировать")).IsEnabled);
        Assert.False(emptyItems.Single(i => Equals(i.Header, "Вырезать")).IsEnabled);

        editor.Select(2, 3); // «иём» в середине «Приёмник.»
        Dispatcher.UIThread.RunJobs();
        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        await clipboard.SetTextAsync("сброс");
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        var copy = ContextMenuItem(editor, "Копировать");
        Assert.True(copy.IsEnabled);
        ClickMenuItem(copy);

        string? copied = null;
        for (var i = 0; i < 100 && copied != "иём"; i++)
        {
            Dispatcher.UIThread.RunJobs();
            copied = await clipboard.TryGetTextAsync();
            if (copied != "иём")
            {
                await Task.Delay(10);
            }
        }

        Assert.Equal("иём", copied);
        var payload = await ClipboardContent.ReadPayloadAsync(clipboard);
        Assert.Equal(ClipboardKind.Text, ClipboardClassifier.Kind(payload)); // без маркера DitaInline
        Assert.Equal("Приёмник.", second.InnerText);

        // Вырезание без сноски — обычное: выделенный текст уходит из модели.
        editor.Select(0, editor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        var cut = ContextMenuItem(editor, "Вырезать");
        Assert.True(cut.IsEnabled);
        ClickMenuItem(cut);
        author.FlushPendingEdits();
        Assert.Equal(string.Empty, second.InnerText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CopySelection_WithFootnote_PasteIntoAnotherParagraph_WithoutLastCopied()
    {
        var (window, author, document, undo) = Show(Doc);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);

        var firstEditor = author.EditorFor(first)!;
        firstEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        firstEditor.Select(0, firstEditor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();

        Assert.True(await firstEditor.CopyRichSelectionAsync(cut: false));

        // Источник истины — системный буфер, а не LastCopied процесса.
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        var secondEditor = author.EditorFor(second)!;
        secondEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        Assert.True(await secondEditor.PastePlainTextAsync());
        author.FlushPendingEdits();

        // fn вставлена настоящей сноской, а не символом U+FFFC и не текстом определения.
        var fn = Assert.Single(second.Descendants().Where(n => n.Name == "fn"));
        Assert.Equal("Текст сноски", fn.InnerText);
        Assert.NotEqual("f1", fn.GetAttribute("id"));
        Assert.DoesNotContain('\uFFFC', second.InnerText);
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Paste_OverSelection_ReplacesOnlySelectedText()
    {
        var (window, author, document, undo) = Show(Doc);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var second = body.ElementChildren().ElementAt(1);

        var firstEditor = author.EditorFor(first)!;
        firstEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        firstEditor.Select(0, firstEditor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Assert.True(await firstEditor.CopyRichSelectionAsync(cut: false));
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        var secondEditor = author.EditorFor(second)!;
        secondEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        secondEditor.Select(3, 4); // «ёмни» в середине «Приёмник.»
        Dispatcher.UIThread.RunJobs();

        Assert.True(await secondEditor.PastePlainTextAsync());
        author.FlushPendingEdits();

        // Заменены только выделенные знаки; соседние «При» и «к.» остались на месте.
        Assert.StartsWith("При", second.InnerText);
        Assert.EndsWith("к.", second.InnerText);
        Assert.Contains(second.Descendants(), n => n.Name == "fn");
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Cut_RemovesSelection_AndFreshWindowPastesFootnote()
    {
        var (windowA, authorA, documentA, _) = Show(Doc);
        var bodyA = documentA.Root.FirstElement("conbody")!;
        var first = bodyA.ElementChildren().First();

        var editorA = authorA.EditorFor(first)!;
        editorA.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editorA.Select(0, editorA.PlainTextLength);
        Dispatcher.UIThread.RunJobs();

        Assert.True(await editorA.CopyRichSelectionAsync(cut: true));
        authorA.FlushPendingEdits();

        // Вырезать: исходное выделение удалено (сноски больше нет).
        Assert.DoesNotContain(first.Descendants(), n => n.Name == "fn");

        // Буфер самодостаточен: классифицируется как внутреннее фразовое выделение со сноской.
        var clipboardA = TopLevel.GetTopLevel(authorA)!.Clipboard!;
        var payload = await ClipboardContent.ReadPayloadAsync(clipboardA);
        Assert.Equal(ClipboardKind.DitaInline, ClipboardClassifier.Kind(payload));
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        // «Другое окно»: отдельный документ вставляет из того же содержимого без общего LastCopied.
        var (windowB, authorB, documentB, undoB) = Show(
            "<concept id=\"c2\"><title>Т</title><conbody><p>Приёмник.</p></conbody></concept>");
        var target = documentB.Root.FirstElement("conbody")!.ElementChildren().First();
        var editorB = authorB.EditorFor(target)!;
        editorB.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        var clipboardB = TopLevel.GetTopLevel(authorB)!.Clipboard!;
        await ClipboardContent.WriteRichAsync(clipboardB, payload.Text!, payload.Html!);

        Assert.True(await editorB.PastePlainTextAsync());
        authorB.FlushPendingEdits();

        var fn = Assert.Single(target.Descendants().Where(n => n.Name == "fn"));
        Assert.Equal("Текст сноски", fn.InnerText);
        Assert.Single(undoB);

        windowA.Close();
        windowB.Close();
    }

    [AvaloniaFact]
    public async Task Paste_IntoCodePh_Refuses_WithoutMutationOrUndo()
    {
        // codeph с ограниченной моделью (без fn) — позиция, где сноска запрещена по каталогу.
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("codeph", "+ topic/ph pr-d/codeph ", DisplayKind.Inline, "(#PCDATA|b|i|u|ph)*",
                new Dictionary<string, AttributeDef>(), "Фрагмент кода в строке без сносок")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>До <codeph>КОД</codeph> после.</p></conbody></concept>");
            var p = document.Root.Descendants().First(n => n.Name == "p");
            var editor = author.EditorFor(p)!;
            // Курсор внутри фразового codeph (смещение 4 — внутри «КОД»), где fn запрещён по каталогу.
            editor.FocusEditor(4);
            Dispatcher.UIThread.RunJobs();

            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            var before = XmlSerializer.ToXml(document.Root);

            await PutInlineClipboard(author, new DitaNode[] { SampleFootnote() }, " ");
            BlockClipboard.LastCopiedText = null;
            TableClipboard.LastCopied = null;

            Assert.False(await editor.PastePlainTextAsync());
            author.FlushPendingEdits();

            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Empty(undo);
            Assert.NotEmpty(status);
            Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "fn");
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    [AvaloniaFact]
    public async Task Paste_IntoTableCellEditor_InsertsFootnote()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<p>До <fn id=\"f1\"><p>Текст сноски</p></fn> после.</p>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry><p>Ячейка.</p></entry></row></tbody></tgroup></table>" +
            "</conbody></concept>");
        var source = document.Root.FirstElement("conbody")!.ElementChildren().First();
        var cellParagraph = document.Root.Descendants().First(n => n.Name == "entry")!.FirstElement("p")!;

        var sourceEditor = author.EditorFor(source)!;
        sourceEditor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        sourceEditor.Select(0, sourceEditor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Assert.True(await sourceEditor.CopyRichSelectionAsync(cut: false));
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        var cellEditor = author.EditorFor(cellParagraph)!;
        cellEditor.FocusEditor("Ячейка.".Length);
        Dispatcher.UIThread.RunJobs();

        Assert.True(await cellEditor.PastePlainTextAsync());
        author.FlushPendingEdits();

        Assert.Contains(cellParagraph.Descendants(), n => n.Name == "fn");
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Paste_DitaInline_AtInsertionSlot_CreatesParagraphWithFootnote()
    {
        var (window, author, document, undo) = Show(Doc);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();

        var editor = author.EditorFor(first)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        editor.Select(0, editor.PlainTextLength);
        Dispatcher.UIThread.RunJobs();
        Assert.True(await editor.CopyRichSelectionAsync(cut: false));
        BlockClipboard.LastCopiedText = null;
        TableClipboard.LastCopied = null;

        // Точный слот между абзацами: фразовые узлы оборачиваются в p ровно в слоте.
        Assert.True(author.PlaceInsertPointBefore(body.ElementChildren().ElementAt(1)));
        var clipboard = TopLevel.GetTopLevel(author)!.Clipboard!;
        var payload = await ClipboardContent.ReadPayloadAsync(clipboard);
        Assert.True(await author.PastePayloadAsync(payload));
        author.FlushPendingEdits();

        Assert.Equal(new[] { "p", "p", "p" }, body.ElementChildren().Select(n => n.Name).ToArray());
        var inserted = body.ElementChildren().ElementAt(1);
        var fn = Assert.Single(inserted.Descendants().Where(n => n.Name == "fn"));
        Assert.Equal("f1-копия", fn.GetAttribute("id"));
        Assert.Single(undo);
        Assert.Null(author.CurrentInsertPoint);
        window.Close();
    }

    [AvaloniaFact]
    public void WordHtml_WithFootnote_PasteAtCaret_InsertsFootnote()
    {
        var (window, author, document, undo) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>");
        var p = document.Root.Descendants().First(n => n.Name == "p");
        author.EditorFor(p)!.FocusEditor("Начало.".Length);
        Dispatcher.UIThread.RunJobs();

        var html = """
            <!--StartFragment--><p>Текст<sup><a href="#_ftn1">[1]</a></sup>.</p>
            <div style='mso-element:footnote' id=ftn1><p class=MsoFootnoteText><a href="#_ftnref1">[1]</a> Сноска один.</p></div><!--EndFragment-->
            """;
        Assert.True(author.PasteHtml(html));
        author.FlushPendingEdits();

        var fn = Assert.Single(p.Descendants().Where(n => n.Name == "fn"));
        Assert.Contains("Сноска один", fn.InnerText);
        Assert.DoesNotContain(fn.Descendants(), n => n.Name == "xref");
        Assert.Single(undo);
        window.Close();
    }

    [AvaloniaFact]
    public void WordHtml_WithFootnote_AtRestrictedCodePh_Refuses_WithoutMutationOrUndo()
    {
        // Как и для DitaInline: codeph с ограниченной моделью (без fn) — позиция, где сноска запрещена.
        var catalog = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("codeph", "+ topic/ph pr-d/codeph ", DisplayKind.Inline, "(#PCDATA|b|i|u|ph)*",
                new Dictionary<string, AttributeDef>(), "Фрагмент кода в строке без сносок")
        });
        DitaCatalog.Activate(catalog);
        try
        {
            var (window, author, document, undo) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><p>До <codeph>КОД</codeph> после.</p></conbody></concept>");
            var p = document.Root.Descendants().First(n => n.Name == "p");
            var editor = author.EditorFor(p)!;
            editor.FocusEditor(4); // внутри «КОД» — фразовый предок codeph не допускает fn
            Dispatcher.UIThread.RunJobs();

            var status = new List<string>();
            author.StatusRequested += (_, message) => status.Add(message);
            var before = XmlSerializer.ToXml(document.Root);

            var html = """
                <!--StartFragment--><p>Текст<sup><a href="#_ftn1">[1]</a></sup>.</p>
                <div style='mso-element:footnote' id=ftn1><p class=MsoFootnoteText><a href="#_ftnref1">[1]</a> Сноска один.</p></div><!--EndFragment-->
                """;
            Assert.False(author.PasteHtml(html));
            author.FlushPendingEdits();

            // Отказ до правки: документ, история и текст (без отката к простому тексту) не тронуты.
            Assert.Equal(before, XmlSerializer.ToXml(document.Root));
            Assert.Empty(undo);
            Assert.NotEmpty(status);
            Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "fn");
            Assert.Equal("До КОД после.", p.InnerText);
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    private static int ParseCfHtmlOffset(string cfHtml, string name)
    {
        var prefix = name + ":";
        var start = cfHtml.IndexOf(prefix, StringComparison.Ordinal);
        Assert.True(start >= 0, "нет поля " + name);
        start += prefix.Length;
        var end = cfHtml.IndexOf("\r\n", start, StringComparison.Ordinal);
        return int.Parse(cfHtml[start..end], System.Globalization.CultureInfo.InvariantCulture);
    }
}
