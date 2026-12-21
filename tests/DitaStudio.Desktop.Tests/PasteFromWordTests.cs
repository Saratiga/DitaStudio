using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Schema;
using DitaStudio.Core.Validation;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Вставка из Word: HTML из буфера даёт блоки DITA (списки, таблицы с объединёнными ячейками), картинка
/// сохраняется в папку «Рисунки» проекта и вставляется изображением, а в меню картинки есть «Рисунок с нумерацией».</summary>
public sealed class PasteFromWordTests : IDisposable
{
    private readonly string _root;

    public PasteFromWordTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "DitaStudioPaste", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "topic.dita"), "<concept id=\"t\"><title>Т</title><conbody/></concept>");
        File.WriteAllText(Path.Combine(_root, "map.ditamap"), "<map><title>К</title><topicref href=\"topic.dita\"/></map>");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // временные файлы удалятся системой
        }
    }

    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml, string projectRoot)
    {
        var document = DitaDocument.Parse(xml);
        document.FilePath = Path.Combine(projectRoot, "topic.dita");
        var author = new AuthorView { Project = new DitaProject(projectRoot) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private const string Text = "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>";

    /// <summary>HTML из Word с абзацем, нумерованным списком и таблицей: список становится текстом в строке у курсора,
    /// таблица разделяет абзац и сохраняет объединение по высоте.</summary>
    [AvaloniaFact]
    public void PasteHtml_FromWord_FlattensListAndKeepsMergedTableAtCaret()
    {
        var (window, author, document) = Show(Text, _root);
        var body = document.Root.FirstElement("conbody")!;
        author.EditorFor(body.FirstElement("p")!)!.FocusEditor(1);
        Dispatcher.UIThread.RunJobs();

        var html = """
            <!--StartFragment--><p class=MsoNormal>Абзац из Word</p>
            <ol><li>Первый</li><li>Второй</li></ol>
            <table><tr><td rowspan=2>A</td><td>B</td></tr><tr><td>C</td></tr></table><!--EndFragment-->
            """;
        Assert.True(author.PasteHtml(html));
        author.FlushPendingEdits();

        // Списки разворачиваются в текст у курсора, а не в отдельные блоки.
        Assert.DoesNotContain(body.Descendants(), n => n.Name is "ol" or "ul" or "li");
        Assert.Contains(body.ElementChildren(), n => n.Name == "p" &&
            n.InnerText.Contains("Абзац из Word") && n.InnerText.Contains("Первый") && n.InnerText.Contains("Второй"));

        var table = Assert.Single(body.ElementChildren().Where(n => n.Name == "table"));
        var rows = table.Descendants().Where(n => n.Name == "row").ToList();
        Assert.Equal(2, rows.Count); // по строке на строку таблицы, а не по строке на ячейку
        Assert.Equal("1", rows[0].ElementChildren().First().GetAttribute("morerows"));
        Assert.Equal(2, table.FirstElement("tgroup")!.GetAttribute("cols") is "2" ? 2 : 0);

        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document).Where(i => i.Severity == IssueSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.Message)));
        window.Close();
    }

    /// <summary>Текст и список из Word вставляются в строку у курсора, не создавая новых блоков.</summary>
    [AvaloniaFact]
    public void PasteHtml_FromWord_InsertsTextAndFlattenedListAtCaret_NotNewBlocks()
    {
        var (window, author, document) = Show(Text, _root);
        var p = document.Root.Descendants().First(n => n.Name == "p");
        var editor = author.EditorFor(p)!;
        editor.FocusEditor("Начало.".Length);
        Dispatcher.UIThread.RunJobs();

        var html = """
            <!--StartFragment--><p>Первый <b>жирный</b></p>
            <ol><li>Раз</li><li>Два <a href="https://example.com">сайт</a></li></ol><!--EndFragment-->
            """;
        Assert.True(author.PasteHtml(html));
        author.FlushPendingEdits();

        Assert.Single(document.Root.Descendants().Where(n => n.Name == "p"));
        Assert.DoesNotContain(p.Descendants(), n => n.Name is "ol" or "ul" or "li" or "ph");
        Assert.Contains(p.Descendants(), n => n.Name == "b" && n.InnerText == "жирный");
        Assert.Contains(p.Descendants(), n => n.Name == "xref" && n.GetAttribute("href") == "https://example.com");
        Assert.StartsWith("Начало.Первый жирный Раз Два", p.InnerText);
        window.Close();
    }

    /// <summary>Таблица из Word разделяет абзац в позиции курсора: текст до курсора остаётся, после — уходит в новый абзац.</summary>
    [AvaloniaFact]
    public void PasteHtml_FromWord_TableAtCaretSplitsParagraphAtCursor()
    {
        var (window, author, document) = Show("<concept id=\"c\"><title>Т</title><conbody><p>До ПОСЛЕ</p></conbody></concept>", _root);
        var p = document.Root.Descendants().First(n => n.Name == "p");
        author.EditorFor(p)!.FocusEditor(3); // между «До » и «ПОСЛЕ»
        Dispatcher.UIThread.RunJobs();

        var html = "<!--StartFragment--><p>Вставка</p><table><tr><td>A</td></tr></table><!--EndFragment-->";
        Assert.True(author.PasteHtml(html));
        author.FlushPendingEdits();

        var body = document.Root.FirstElement("conbody")!;
        var children = body.ElementChildren().ToList();
        Assert.Equal(new[] { "p", "table", "p" }, children.Select(n => n.Name).ToArray());
        Assert.Contains("До Вставка", children[0].InnerText);
        Assert.Contains("A", children[1].InnerText);
        Assert.Equal("ПОСЛЕ", children[2].InnerText.Trim());
        window.Close();
    }

    /// <summary>Картинка внутри абзаца из Word остаётся изображением в том же абзаце у курсора.</summary>
    [AvaloniaFact]
    public void PasteHtml_FromWord_ImageInsideParagraph_RemainsImageAtCaret()
    {
        var (window, author, document) = Show(Text, _root);
        var p = document.Root.Descendants().First(n => n.Name == "p");
        author.EditorFor(p)!.FocusEditor("Начало.".Length);
        Dispatcher.UIThread.RunJobs();
        var png = Convert.ToBase64String(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        var html = $"<p>Текст <img src=\"data:image/png;base64,{png}\" alt=\"Схема\"> конец</p>";
        Assert.True(author.PasteHtml(html));
        author.FlushPendingEdits();
        Assert.Single(document.Root.Descendants().Where(n => n.Name == "p"));
        Assert.Single(p.Descendants().Where(n => n.Name == "image"));
        Assert.DoesNotContain(p.Descendants(), n => n.Name == "ph");
        Assert.Contains("Текст", p.InnerText);
        window.Close();
    }

    /// <summary>Если фразовый элемент (image) недопустим в блоке курсора (специализация внешнего DTD),
    /// вставка отклоняется без изменения документа.</summary>
    [AvaloniaFact]
    public void PasteHtml_FromWord_InlineNotAllowedInBlock_IsRejectedWithoutMutation()
    {
        // Переопределяем stentry: только текст без фраз — как ограниченная специализация во внешнем DTD.
        var constrained = DitaCatalog.Builtin.WithElements(new[]
        {
            new ElementDef("stentry", "- topic/stentry ", DisplayKind.Table, "(#PCDATA)*",
                new Dictionary<string, AttributeDef>(), "Ячейка только с текстом")
        });
        DitaCatalog.Activate(constrained);
        try
        {
            var (window, author, document) = Show(
                "<concept id=\"c\"><title>Т</title><conbody><simpletable><strow><stentry>Клетка</stentry></strow></simpletable></conbody></concept>", _root);
            var cell = document.Root.Descendants().First(n => n.Name == "stentry");
            author.EditorFor(cell)!.FocusEditor(0);
            Dispatcher.UIThread.RunJobs();

            var png = Convert.ToBase64String(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
            var html = $"<p>Текст <img src=\"data:image/png;base64,{png}\" alt=\"Схема\"></p>";
            Assert.False(author.PasteHtml(html));
            author.FlushPendingEdits();

            Assert.DoesNotContain(document.Root.Descendants(), n => n.Name == "image");
            Assert.Equal("Клетка", cell.InnerText);
            var errors = new DitaValidator { CheckStyleRules = false }.Validate(document).Where(i => i.Severity == IssueSeverity.Error).ToList();
            Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.Message)));
            window.Close();
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    /// <summary>Картинка из буфера: файл появляется в «Рисунки» проекта, а в тексте — изображение со ссылкой на него.</summary>
    [AvaloniaFact]
    public void PasteImage_PutsFileIntoImagesFolder_AndInsertsImage()
    {
        var (window, author, document) = Show(Text, _root);
        var paragraph = document.Root.Descendants().First(n => n.Name == "p");
        author.EditorFor(paragraph)!.FocusEditor(2);
        Dispatcher.UIThread.RunJobs();

        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        Assert.True(author.PasteImage(png));
        author.FlushPendingEdits();

        var image = Assert.Single(document.Root.Descendants().Where(n => n.Name == "image"));
        var href = image.GetAttribute("href")!;
        Assert.StartsWith(AuthorView.ImagesFolder + "/", href);
        var file = Path.Combine(_root, href.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(file), file);
        Assert.Equal(png, File.ReadAllBytes(file));
        window.Close();
    }

    /// <summary>ПКМ по изображению в «Авторе» — пункт «Рисунок с нумерацией» (изображение, вставленное из Word, тоже).</summary>
    [AvaloniaFact]
    public void ImageContextMenu_OffersFigureWithNumbering()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><p>Текст <image href=\"missing.png\"/> и всё.</p></conbody></concept>", _root);
        var paragraph = document.Root.Descendants().First(n => n.Name == "p");
        var editor = author.EditorFor(paragraph)!;
        editor.FocusEditor(6);
        Dispatcher.UIThread.RunJobs();

        var menu = editor.BuildContextMenu(6);
        var items = menu.ItemsSource!.OfType<Control>().Select(Header).Where(h => h is not null).ToList();
        Assert.Contains("Рисунок с нумерацией", items);

        // Без изображения под курсором пункта нет.
        editor.FocusEditor(editor.Text.Length);
        Dispatcher.UIThread.RunJobs();
        var plain = editor.BuildContextMenu(editor.Text.Length).ItemsSource!.OfType<Control>().Select(Header).Where(h => h is not null).ToList();
        Assert.DoesNotContain("Рисунок с нумерацией", plain);
        window.Close();
    }

    private static string? Header(Control item) => item switch
    {
        MenuItem menu => menu.Header as string,
        Separator => "—",
        _ => null
    };
}
