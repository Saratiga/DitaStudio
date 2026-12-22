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
}
