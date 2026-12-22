using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class BlockEditorPlaceholderTests
{
    private const string Hint = "Текст сноски";

    private static (Window Window, BlockEditor Editor, DitaNode Fn) Show()
    {
        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><p>Текст<fn/></p></conbody></concept>");
        var fn = document.Root.Descendants().Single(n => n.Name == "fn");
        var editor = new BlockEditor(InlineContent.FromNode(fn)) { PlaceholderText = Hint };
        var window = new Window { Width = 500, Height = 120, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, editor, fn);
    }

    [AvaloniaFact]
    public void Placeholder_IsBackgroundOnly_AndReturnsAfterClearing()
    {
        var (window, editor, fn) = Show();

        Assert.Equal(string.Empty, editor.Text);
        Assert.True(editor.IsPlaceholderVisible);
        Assert.Equal("<fn/>", XmlSerializer.ToXml(fn));
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == Hint);
        Assert.True(window.TryFindResource("TextMuted", window.ActualThemeVariant, out var muted));
        Assert.Equal(((ISolidColorBrush)muted!).Color, ((ISolidColorBrush)editor.PlaceholderBrush!).Color);

        // Подсказка не является текстом документа: выделить и скопировать её нельзя.
        editor.SelectAll();
        Assert.Equal(string.Empty, editor.SelectedText);

        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("Пояснение");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Пояснение", editor.Text);
        Assert.False(editor.IsPlaceholderVisible);
        editor.Flush();
        Assert.Equal("Пояснение", fn.InnerText);

        editor.Select(0, editor.Text.Length);
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Dispatcher.UIThread.RunJobs();
        editor.Flush();

        Assert.Equal(string.Empty, editor.Text);
        Assert.True(editor.IsPlaceholderVisible);
        Assert.Empty(fn.Children);
        window.Close();
    }
}
