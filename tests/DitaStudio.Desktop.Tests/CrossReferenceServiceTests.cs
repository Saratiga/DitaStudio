using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class CrossReferenceServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DitaStudioXrefTests", Guid.NewGuid().ToString("N"));

    public CrossReferenceServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class Host : IDocumentHost
    {
        public IDocumentView? Current => null;
        public Dictionary<string, IDocumentView> Panes { get; } = new();
        public IDocumentView? OpenDocument(string path) => null;
        public void RefreshAllTabTitles() { }
        public void ApplyRefactorResult(RefactorResult result) { }
        public event Action<string>? DocumentSettled { add { } remove { } }
        public event Action<DitaProject?>? ProjectSettled { add { } remove { } }
        public event Action<IDocumentView>? RootTitleCommitted { add { } remove { } }
    }

    private (DitaProject Project, CrossReferenceService Service, string TargetPath, DitaDocument Target, XrefTarget[] Figures) Arrange()
    {
        var targetPath = Path.Combine(_root, "target.dita");
        File.WriteAllText(targetPath,
            "<concept id=\"t\"><title>Цель</title><conbody>" +
            "<fig><title>Схема 1</title></fig><fig><title>Схема 2</title></fig>" +
            "</conbody></concept>");
        var project = new DitaProject(_root);
        var service = new CrossReferenceService(project, new Host(), _ => { });
        var target = service.DocumentFor(targetPath)!;
        return (project, service, targetPath, target, XrefTargets.In(target, XrefTargetKind.Figure).ToArray());
    }

    [Fact]
    public void DraftTransaction_DefersIdsAndSave_ReusesReservation_AndLeavesFileUntilApply()
    {
        var (_, service, targetPath, target, figures) = Arrange();
        var before = File.ReadAllText(targetPath);
        var source = Path.Combine(_root, "source.dita");
        var tx = service.BeginTransaction();

        var first = tx.Create(source, new CrossReferenceChoice(targetPath, figures[0], XrefForm.Default, ""));
        var again = tx.Create(source, new CrossReferenceChoice(targetPath, figures[0], XrefForm.Default, ""));
        var second = tx.Create(source, new CrossReferenceChoice(targetPath, figures[1], XrefForm.Default, ""));

        Assert.NotNull(first);
        Assert.NotNull(again);
        Assert.NotNull(second);
        Assert.Equal(first!.GetAttribute("href"), again!.GetAttribute("href"));
        Assert.EndsWith("#t/fig_1", first.GetAttribute("href"));
        Assert.EndsWith("#t/fig_2", second!.GetAttribute("href"));
        Assert.Null(figures[0].Node.GetAttribute("id"));
        Assert.Null(figures[1].Node.GetAttribute("id"));
        Assert.Equal(before, File.ReadAllText(targetPath));

        tx.ApplyPending();

        Assert.Equal("fig_1", figures[0].Node.GetAttribute("id"));
        Assert.Equal("fig_2", figures[1].Node.GetAttribute("id"));
        Assert.Contains("id=\"fig_1\"", File.ReadAllText(targetPath));
        // Отклонение от плана: закрытый документ пишется штатным Save(), который снимает признак изменённости.
        Assert.False(target.IsDirty);
    }

    [Fact]
    public void ImmediateCreate_StillWritesTargetIdAndRetainsTextAndFormat()
    {
        var (_, service, targetPath, _, figures) = Arrange();
        var xref = service.Create(Path.Combine(_root, "source.dita"),
            new CrossReferenceChoice(targetPath, figures[0], XrefForm.Full, "  См. схему  "));

        Assert.NotNull(xref);
        Assert.Equal("dita", xref!.GetAttribute("format"));
        Assert.Equal("xref-full", xref.GetAttribute("outputclass"));
        Assert.Equal("См. схему", xref.InnerText);
        Assert.Equal("fig_1", figures[0].Node.GetAttribute("id"));
        Assert.Contains("id=\"fig_1\"", File.ReadAllText(targetPath));
    }
}
