using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using DitaStudio.Core.Project;
using DitaStudio.Desktop.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class KeyDialogFormTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioKeyForm", Guid.NewGuid().ToString("N"));

    public KeyDialogFormTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "map.ditamap"), """
            <map><title>К</title>
            <keydef keys="topic" href="topic.dita"><topicmeta><shortdesc>Существующее описание</shortdesc></topicmeta></keydef>
            </map>
            """);
        File.WriteAllText(Path.Combine(_root, "topic.dita"),
            "<concept id=\"t\"><title>Т</title><conbody><p>Текст</p></conbody></concept>");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public void Switching_Kind_Twice_DoesNotReparentOrThrow_AndKeepsValues()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var form = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));

        form.SelectKind(KeyKind.Topic);
        var path = Named<TextBox>(form.Root, "TopicPathBox");
        path.Text = "topic.dita";
        Named<TextBox>(form.Root, "KeyNameBox").Text = "newkey";

        form.SelectKind(KeyKind.Text);
        form.SelectKind(KeyKind.Topic);

        Assert.Same(path, Named<TextBox>(form.Root, "TopicPathBox"));
        Assert.Equal("topic.dita", Named<TextBox>(form.Root, "TopicPathBox").Text);
        Assert.True(form.TryBuild(out var result));
        Assert.Equal(KeyKind.Topic, result!.Kind);
        Assert.Equal("topic.dita", result.Href);
    }

    [AvaloniaFact]
    public void EditingNonTextKey_KeepsValues_Description_AndGlossaryHint()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var existing = project.ResolveKey("topic")!;
        var form = new KeyDialogForm(project, existing, (_, _, _) => Task.FromResult<string?>(null));

        form.SelectKind(KeyKind.External);
        form.SelectKind(KeyKind.Topic);
        Assert.Equal("topic.dita", Named<TextBox>(form.Root, "TopicPathBox").Text);
        Assert.Equal("Существующее описание", Named<TextBox>(form.Root, "KeyDescriptionBox").Text);

        form.SelectKind(KeyKind.Glossary);
        Assert.True(form.GlossaryHint.IsVisible);
        Assert.Contains("глоссар", form.GlossaryHint.Text, StringComparison.OrdinalIgnoreCase);
        form.SelectKind(KeyKind.Text);
        Assert.False(form.GlossaryHint.IsVisible);
    }

    [AvaloniaFact]
    public void Description_IsReturnedInResult_AndEmptyDescriptionIsOmitted()
    {
        var project = new DitaProject(_root);
        var form = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(form.Root, "KeyNameBox").Text = "textkey";
        Named<TextBox>(form.Root, "KeyDescriptionBox").Text = "Пояснение";
        form.SelectKind(KeyKind.Text);
        Named<TextBox>(form.Root, "KeyValueBox").Text = "Значение";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("Пояснение", result!.Description);
    }

    [AvaloniaFact]
    public void Name_NormalizesWhitespaceToOneName_AndShowsCollision()
    {
        var project = new DitaProject(_root);
        project.Scan();

        var form = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(form.Root, "KeyNameBox").Text = "  Мой   ключ  ";
        form.SelectKind(KeyKind.Text);
        Named<TextBox>(form.Root, "KeyValueBox").Text = "Значение";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("Мой_ключ", result!.Keys);
        Assert.Equal("Мой_ключ", Named<TextBox>(form.Root, "KeyNameBox").Text);

        var collision = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(collision.Root, "KeyNameBox").Text = "  topic  ";
        collision.SelectKind(KeyKind.Text);
        Named<TextBox>(collision.Root, "KeyValueBox").Text = "Значение";
        Assert.False(collision.TryBuild(out var blocked));
        Assert.Null(blocked);
        Assert.True(collision.Error.IsVisible);
        Assert.Contains("topic", collision.Error.Text);

        var empty = new KeyDialogForm(project, null, (_, _, _) => Task.FromResult<string?>(null));
        Named<TextBox>(empty.Root, "KeyNameBox").Text = " \t ";
        Assert.False(empty.TryBuild(out _));
        Assert.True(empty.Error.IsVisible);
    }

    [AvaloniaFact]
    public void ExistingKey_MayKeepItsNormalizedName()
    {
        var project = new DitaProject(_root);
        project.Scan();
        var existing = project.ResolveKey("topic")!;
        var form = new KeyDialogForm(project, existing, (_, _, _) => Task.FromResult<string?>(null));

        Named<TextBox>(form.Root, "KeyNameBox").Text = "  topic  ";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("topic", result!.Keys);
        Assert.Equal("topic.dita", result.Href);
    }

    [AvaloniaFact]
    public void ExistingTopicKey_WithPeerScopeAndKeyword_LoadsNavTitle_AndRenameKeepsSemantics()
    {
        File.WriteAllText(Path.Combine(_root, "map.ditamap"), """
            <map><title>К</title>
            <keydef keys="a b" href="topic.dita" scope="peer" format="dita">
              <topicmeta>
                <navtitle>Заголовок ссылки</navtitle>
                <shortdesc>Описание</shortdesc>
                <keywords><keyword>Текст ключа</keyword></keywords>
              </topicmeta>
            </keydef>
            </map>
            """);
        var project = new DitaProject(_root);
        project.Scan();
        var existing = project.ResolveKey("a")!;
        var form = new KeyDialogForm(project, existing, (_, _, _) => Task.FromResult<string?>(null));

        Assert.Equal("Заголовок ссылки", Named<TextBox>(form.Root, "LinkTextBox").Text);
        Named<TextBox>(form.Root, "KeyNameBox").Text = "renamed";
        Assert.True(form.TryBuild(out var result));
        Assert.Equal("renamed", result!.Keys);
        Assert.Equal(KeyKind.Topic, result.Kind);
        Assert.Equal("topic.dita", result.Href);
        Assert.Equal("Заголовок ссылки", result.Text);
        Assert.Equal("Описание", result.Description);
    }
}
