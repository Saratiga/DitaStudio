using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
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
        var author = new AuthorView { Project = new DitaProject(projectRoot) };
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private const string Text = "<concept id=\"c\"><title>Т</title><conbody><p>Начало.</p></conbody></concept>";

    /// <summary>HTML из Word: абзац, нумерованный список и таблица с объединённой по высоте ячейкой — блоками DITA.</summary>
    [AvaloniaFact]
    public void PasteHtml_FromWord_InsertsParagraphsNumberedListAndMergedTable()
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

        Assert.Contains(body.ElementChildren(), n => n.Name == "p" && n.InnerText == "Абзац из Word");
        var list = Assert.Single(body.ElementChildren().Where(n => n.Name == "ol"));
        Assert.Equal(new[] { "Первый", "Второй" }, list.ElementChildren().Select(n => n.InnerText).ToArray());

        var table = Assert.Single(body.ElementChildren().Where(n => n.Name == "table"));
        var rows = table.Descendants().Where(n => n.Name == "row").ToList();
        Assert.Equal(2, rows.Count); // по строке на строку таблицы, а не по строке на ячейку
        Assert.Equal("1", rows[0].ElementChildren().First().GetAttribute("morerows"));
        Assert.Equal(2, table.FirstElement("tgroup")!.GetAttribute("cols") is "2" ? 2 : 0);

        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document).Where(i => i.Severity == IssueSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.Message)));
        window.Close();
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
