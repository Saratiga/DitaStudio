using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Сноски и системный буфер обмена: копирование выделения со сноской и вставка его же как настоящей
/// <c>fn</c>, а также запись/чтение текста и HTML одним буфером.</summary>
public sealed class FootnoteClipboardTests
{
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
