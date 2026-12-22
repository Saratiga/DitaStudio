using DitaStudio.Core.Project;
using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Общий поставщик подсказки для строки карты: причина «битой» ссылки или
/// краткое описание целевого топика. Проверяется на временном проекте,
/// собранном реальным <c>MapTree.Build</c>.
/// </summary>
public sealed class TopicHintTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioHintTests", Guid.NewGuid().ToString("N"));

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

    private (DitaProject Project, MapTree Tree) Build(string mapXml, params (string File, string Xml)[] files)
    {
        Directory.CreateDirectory(_root);
        foreach (var (file, xml) in files)
        {
            var full = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, xml);
        }

        File.WriteAllText(Path.Combine(_root, "map.ditamap"), mapXml);
        var project = new DitaProject(_root);
        var tree = MapTree.Build(project, Path.Combine(_root, "map.ditamap"));
        return (project, tree);
    }

    private static MapItem Topic(MapTree tree, string suffix) =>
        tree.Items.Single(i => i.TargetPath?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true);

    [Fact]
    public void HintFor_ReturnsShortDescOfTargetTopic()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        Assert.Equal("Исходное описание.", new TopicHintProvider(project).HintFor(item));
    }

    [Fact]
    public void HintFor_SeesUnsavedShortDescEdit()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        var provider = new TopicHintProvider(project);

        var doc = project.GetDocument(item.TargetPath!);
        doc.Root.FirstElement("shortdesc")!.SetText("Новое описание.");

        Assert.Equal("Новое описание.", provider.HintFor(item));
    }

    [Fact]
    public void HintFor_RemovedShortDesc_ReturnsNull()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        var provider = new TopicHintProvider(project);

        project.GetDocument(item.TargetPath!).Root.FirstElement("shortdesc")!.RemoveSelf();

        Assert.Null(provider.HintFor(item));
    }

    [Fact]
    public void HintFor_WhitespaceOnlyShortDesc_ReturnsNull()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/a.dita\"/></map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>   \n  </shortdesc><conbody><p>Текст.</p></conbody></concept>"));

        var item = Topic(tree, "a.dita");
        Assert.Null(new TopicHintProvider(project).HintFor(item));
    }

    [Fact]
    public void HintFor_BrokenItem_ReturnsBrokenReason()
    {
        var (project, tree) = Build("<map><title>M</title><topicref href=\"topics/missing.dita\"/></map>");

        var item = tree.Items.Single(i => i.Href == "topics/missing.dita");
        Assert.True(item.IsBroken);

        var hint = new TopicHintProvider(project).HintFor(item);
        Assert.Equal(item.BrokenReason, hint);
        Assert.Contains("missing.dita", hint);
    }

    [Fact]
    public void HintFor_NonTopicRows_ReturnNull()
    {
        var (project, tree) = Build(
            "<map><title>M</title>" +
            "<topichead navtitle=\"Раздел\"><topicref href=\"topics/a.dita\"/></topichead>" +
            "<keydef keys=\"k\" href=\"topics/a.dita\"/>" +
            "<mapref href=\"sub.ditamap\"/>" +
            "</map>",
            ("topics/a.dita", "<concept id=\"a\"><title>Заголовок</title><shortdesc>Исходное описание.</shortdesc><conbody><p>Текст.</p></conbody></concept>"),
            ("sub.ditamap", "<map><title>Sub</title><topicref href=\"topics/a.dita\"/></map>"));

        var provider = new TopicHintProvider(project);

        Assert.Null(provider.HintFor(tree.Items.Single(i => i.ElementName == "topichead")));
        Assert.Null(provider.HintFor(tree.Items.Single(i => i.ElementName == "keydef")));
        Assert.Null(provider.HintFor(tree.Items.Single(i => i.ElementName == "mapref")));
    }

    [Fact]
    public void HintFor_MultiTopicFragment_ReturnsSecondTopicShortDesc()
    {
        var (project, tree) = Build(
            "<map><title>M</title><topicref href=\"topics/multi.dita#second\"/></map>",
            ("topics/multi.dita",
                "<concept id=\"first\"><title>Первый</title><shortdesc>Первое описание.</shortdesc><conbody>" +
                "<concept id=\"second\"><title>Второй</title><shortdesc>Второе описание.</shortdesc><conbody><p>x</p></conbody></concept>" +
                "</conbody></concept>"));

        var item = tree.Items.Single(i => i.Href == "topics/multi.dita#second");
        Assert.Equal("second", item.TargetTopicId);
        Assert.Equal("Второе описание.", new TopicHintProvider(project).HintFor(item));
    }
}
