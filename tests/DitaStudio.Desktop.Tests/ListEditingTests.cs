using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DitaStudio.Core.Model;
using DitaStudio.Desktop.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>Правки списков: Backspace во вложенном пункте поднимает на уровень, Enter в конце пункта с подсписком
/// продолжает список на том же уровне (подсписок не уезжает в новый пункт), пустой пункт с подсписком можно заполнить.</summary>
public sealed class ListEditingTests
{
    private static (Window Window, AuthorView Author, DitaDocument Document) Show(string xml)
    {
        var document = DitaDocument.Parse(xml);
        var author = new AuthorView();
        author.Load(document);
        var window = new Window { Width = 900, Height = 700, Content = author };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, author, document);
    }

    private const string Nested =
        "<concept id=\"c\"><title>Т</title><conbody><ul id=\"outer\"><li>Раз</li><li>Два<ul id=\"inner\"><li>Три</li><li>Четыре</li></ul></li></ul><p>После.</p></conbody></concept>";

    private static DitaNode List(DitaDocument document, string id) => document.Root.Descendants().First(n => n.GetAttribute("id") == id);

    /// <summary>Свой текст пункта без вложенного списка (InnerText подхватывает и его).</summary>
    private static string DirectText(DitaNode item) =>
        string.Concat(item.Children.Where(c => c.Kind == DitaStudio.Core.Model.NodeKind.Text).Select(c => c.Value));

    /// <summary>Backspace в начале пункта вложенного списка — на уровень выше (как Shift+Tab), текст остаётся.</summary>
    [AvaloniaFact]
    public void Backspace_AtStartOfNestedItem_OutdentsOneLevel()
    {
        var (window, author, document) = Show(Nested);
        var inner = List(document, "inner");
        var three = inner.ElementChildren().First();
        var editor = author.EditorFor(three)!;
        editor.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Dispatcher.UIThread.RunJobs();
        author.FlushPendingEdits();

        var outer = List(document, "outer");
        Assert.Equal(new[] { "Раз", "Два", "Три" }, outer.ElementChildren().Select(DirectText).ToArray());
        Assert.Same(outer, three.Parent);
        Assert.Equal("Три", three.InnerText);
        window.Close();
    }

    /// <summary>Enter в конце пункта с подсписком продолжает список на том же уровне: подсписок остаётся в исходном
    /// пункте, а не уезжает в новый пустой.</summary>
    [AvaloniaFact]
    public void Enter_AtEndOfItemWithSublist_ContinuesLevelSublistStays()
    {
        var (window, author, document) = Show(Nested);
        var two = List(document, "outer").ElementChildren().ElementAt(1);
        var editor = author.EditorFor(two)!;
        editor.FocusEditor("Два".Length);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        author.Suggestions?.Apply(); // в списке Enter делит пункт сразу; подсказка бывает у блоков без раздела
        Dispatcher.UIThread.RunJobs();
        author.FlushPendingEdits();

        var outer = List(document, "outer");
        Assert.Equal(3, outer.ElementChildren().Count());
        Assert.Equal(new[] { "Раз", "Два", "" }, outer.ElementChildren().Select(DirectText).ToArray());
        Assert.Equal("inner", two.ElementChildren().First(n => n.Name == "ul").GetAttribute("id")); // подсписок остался у «Два»
        Assert.Empty(outer.ElementChildren().ElementAt(2).ElementChildren().Where(n => n.Name == "ul"));
        window.Close();
    }

    /// <summary>У пункта, в котором только вложенный список, есть поле ввода — его можно заполнить текстом.</summary>
    [AvaloniaFact]
    public void EmptyItemWithSublist_HasEditorAndCanBeFilled()
    {
        var (window, author, document) = Show(
            "<concept id=\"c\"><title>Т</title><conbody><ul id=\"outer\"><li><ul id=\"inner\"><li>Вложенный</li></ul></li></ul></conbody></concept>");
        var outerItem = List(document, "outer").ElementChildren().First();

        var editor = author.EditorFor(outerItem);
        Assert.NotNull(editor); // поле ввода перед вложенным списком
        editor!.FocusEditor(0);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("Пункт");
        Dispatcher.UIThread.RunJobs();
        author.FlushPendingEdits();

        Assert.Equal("Пункт", editor.Text);
        Assert.True(outerItem.InnerText.StartsWith("Пункт"), outerItem.InnerText);
        window.Close();
    }
}
