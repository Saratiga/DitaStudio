using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Model;
using DitaStudio.Core.Validation;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Размер картинки мышью за маркер в любом блоке: ячейка таблицы, примечание, пункт списка, рисунок в ячейке.</summary>
public sealed class ImageResizeAnywhereTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJ0lEQVR4nGM8oaHBMBCAaUBsHbV41OJRi0ctHrV41OJRi0ctHhAAABx5AUDfR9jWAAAAAElFTkSuQmCC";

    [AvaloniaTheory]
    [InlineData("<table><tgroup cols=\"2\"><colspec colname=\"c1\"/><colspec colname=\"c2\"/><tbody><row><entry>Схема <image href=\"pic.png\"/></entry><entry>b</entry></row></tbody></tgroup></table>")]
    [InlineData("<note><p>Схема <image href=\"pic.png\"/></p></note>")]
    [InlineData("<ul><li>Пункт <image href=\"pic.png\"/><ul><li>вложенный</li></ul></li></ul>")]
    [InlineData("<table><tgroup cols=\"1\"><colspec colname=\"c1\"/><tbody><row><entry><fig><title>Рис</title><image href=\"pic.png\"/></fig></entry></row></tbody></tgroup></table>")]
    public void DragThumb_ChangesWidth(string body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioImageTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(Png));
        var path = Path.Combine(dir, "topic.dita");
        File.WriteAllText(path, "<concept id=\"c\"><title>Картинки</title><conbody>" + body + "</conbody></concept>");
        var document = DitaDocument.Load(path);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picture = Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
        var before = picture.ShownWidth;
        window.CaptureRenderedFrame();
        window.MouseMove(new Point(1, 1), RawInputModifiers.None);
        window.MouseMove(picture.TranslatePoint(new Point(5, 5), window)!.Value, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var thumb = picture.Children.OfType<Border>().Single();
        Assert.True(thumb.IsVisible);
        var corner = thumb.TranslatePoint(new Point(5, 5), window)!.Value;
        window.MouseDown(corner, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(corner + new Vector(40, 0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(corner + new Vector(40, 0), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var image = document.Root.Descendants().First(n => n.Name == "image");
        Assert.True(Math.Abs(picture.ShownWidth - before - 40) < 1, $"показанная ширина {picture.ShownWidth} (была {before})");
        Assert.True(Math.Abs(picture.ShownWidth - before - 40) < 1, $"показанная ширина {picture.ShownWidth} (была {before}), меню: {author.ChipEditor is not null}");
        Assert.Equal($"{Math.Round(before + 40)}px", image.GetAttribute("width"));
        Assert.Null(author.SelectedCells); // протаскивание маркера не выделяет ячейки
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("<p>Текст <image href=\"pic.png\"/></p>")]
    [InlineData("<fig><title>Рис</title><image href=\"pic.png\"/></fig>")]
    public void DragThumb_LeftWithVerticalJitter_Shrinks(string body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioImageTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(Png));
        var path = Path.Combine(dir, "topic.dita");
        File.WriteAllText(path, "<concept id=\"c\"><title>Картинки</title><conbody>" + body + "</conbody></concept>");
        var document = DitaDocument.Load(path);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picture = Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
        var before = picture.ShownWidth;
        window.CaptureRenderedFrame();
        window.MouseMove(new Point(1, 1), RawInputModifiers.None);
        window.MouseMove(picture.TranslatePoint(new Point(5, 5), window)!.Value, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var thumb = picture.Children.OfType<Border>().Single();
        Assert.True(thumb.IsVisible);
        var corner = thumb.TranslatePoint(new Point(5, 5), window)!.Value;
        window.MouseDown(corner, MouseButton.Left, RawInputModifiers.None);
        // Тянем влево и немного вниз: уменьшение не должно превращаться в рост из-за вертикальной составляющей,
        // а inline-картинка не должна «убегать» от указателя.
        window.MouseMove(corner + new Vector(-20, 8), RawInputModifiers.LeftMouseButton);
        window.MouseUp(corner + new Vector(-20, 8), MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(picture.ShownWidth < before - 10,
            $"картинка должна уменьшиться: было {before}, стало {picture.ShownWidth}");
        Assert.True(Math.Abs(picture.ShownWidth - (before - 20)) < 2,
            $"ширина уменьшилась не на движение указателя: было {before}, стало {picture.ShownWidth}");
        window.Close();
    }

    [AvaloniaFact]
    public void ImageInCell_ResizedWider_GrowsColumnWidth()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJ0lEQVR4nGM8oaHBMBCAaUBsHbV41OJRi0ctHrV41OJRi0ctHhAAABx5AUDfR9jWAAAAAElFTkSuQmCC";
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioImageCellTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(png));
        var path = Path.Combine(dir, "topic.dita");
        File.WriteAllText(path, "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"2\"><colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"1*\"/>" +
            "<tbody><row><entry><image href=\"pic.png\" width=\"20px\"/></entry><entry>справа</entry></row></tbody></tgroup></table>" +
            "</conbody></concept>");
        var document = DitaDocument.Load(path);
        var author = new AuthorView();
        var undo = new List<string>();
        author.BeforeStructuralEdit += (_, description) => undo.Add(description);
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picture = author.GetVisualDescendants().OfType<ResizableImage>().Single();
        var image = document.Root.Descendants().First(n => n.Name == "image");

        // 800 px шире первого столбца таблицы (~половина окна) — столбец должен вырасти.
        picture.ResizeTo(800);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("800px", image.GetAttribute("width"));
        var colspecs = document.Root.Descendants().Where(n => n.Name == "colspec").ToList();
        var first = double.Parse(colspecs[0].GetAttribute("colwidth")!.TrimEnd('*'), System.Globalization.CultureInfo.InvariantCulture);
        var second = double.Parse(colspecs[1].GetAttribute("colwidth")!.TrimEnd('*'), System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(first > second, "первый столбец (с картинкой) стал шире второго");
        window.Close();
    }

    [AvaloniaFact]
    public void PartialColspecs_ImageInColumnWithoutColspec_RendersAllColumns_AndGrowsWithoutThrow()
    {
        var dir = Path.Combine(Path.GetTempPath(), "DitaStudioImageCellTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "pic.png"), Convert.FromBase64String(Png));
        var path = Path.Combine(dir, "topic.dita");
        File.WriteAllText(path,
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<table><tgroup cols=\"4\">" +
            "<colspec colname=\"c1\" colwidth=\"1*\"/><colspec colname=\"c2\" colwidth=\"3*\"/>" +
            "<tbody><row><entry>a</entry><entry>b</entry><entry><image href=\"pic.png\" width=\"20px\"/></entry><entry>d</entry></row></tbody>" +
            "</tgroup></table></conbody></concept>");
        var document = DitaDocument.Load(path);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // Сетка «Автора» строится по полному числу колонок, даже если colspec только два:
        // все 4 колонки отрисованы, ручки-разделители — у трёх границ, и ячейка «d» стоит в 4-й колонке.
        var columnHandles = author.GetVisualDescendants().OfType<Border>().Where(b => b.Tag is "column-handle").ToList();
        Assert.Equal(3, columnHandles.Count);
        var tableGrid = Assert.IsType<Grid>(columnHandles[0].Parent);
        Assert.Equal(4, tableGrid.ColumnDefinitions.Count);
        Assert.Equal(new[] { 0, 1, 2 }, columnHandles.Select(Grid.GetColumn).OrderBy(column => column).ToArray());
        var dEntry = document.Root.Descendants().Single(n => n.Name == "entry" && n.InnerText == "d");
        Control? dCell = author.EditorFor(dEntry);
        Assert.NotNull(dCell);
        while (dCell is not null && !ReferenceEquals(dCell.Parent, tableGrid))
        {
            dCell = dCell.Parent as Control;
        }

        Assert.NotNull(dCell);
        Assert.Equal(3, Grid.GetColumn(dCell!));

        // Картинка в колонке 2 (индекс 2, без своего colspec) растягивается шире ячейки: столбец растёт,
        // недостающие colspec дописываются, падения IndexOutOfRangeException нет.
        var picture = Assert.Single(author.GetVisualDescendants().OfType<ResizableImage>());
        picture.ResizeTo(800);
        Dispatcher.UIThread.RunJobs();

        var image = document.Root.Descendants().First(n => n.Name == "image");
        Assert.Equal("800px", image.GetAttribute("width"));
        var colspecs = document.Root.Descendants().Where(n => n.Name == "colspec").ToList();
        Assert.Equal(4, colspecs.Count);
        var names = colspecs.Select(c => c.GetAttribute("colname")).ToArray();
        Assert.All(names, n => Assert.False(string.IsNullOrEmpty(n)));
        Assert.Equal(4, names.Distinct().Count());
        var percents = colspecs.Select(c => double.Parse(c.GetAttribute("colwidth")!.TrimEnd('*'), CultureInfo.InvariantCulture)).ToArray();
        Assert.InRange(percents.Sum(), 99.99, 100.01);
        Assert.All(percents, p => Assert.True(p > 0, $"ненулевая доля: {p}"));
        Assert.True(percents[2] > 100d / 6 + 1, $"целевая колонка 2 выросла с 1/6: {string.Join(", ", percents)}");
        var errors = new DitaValidator { CheckStyleRules = false }.Validate(document).Count(i => i.Severity == IssueSeverity.Error);
        Assert.Equal(0, errors);
        window.Close();
    }
}
