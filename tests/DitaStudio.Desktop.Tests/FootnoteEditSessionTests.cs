using DitaStudio.Core.Model;
using DitaStudio.Presentation.Services;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class FootnoteEditSessionTests
{
    [Fact]
    public void Commit_IsDeferred_AndSurfacesTheErrorMessage()
    {
        var draft = DitaNode.Element("fn");
        draft.SetText("Текст");
        var calls = 0;
        var session = new FootnoteEditSession(draft, () =>
        {
            calls++;
            return calls == 1 ? "fn здесь не допускается" : null;
        });

        Assert.Same(draft, session.Draft);
        Assert.Equal(0, calls);
        Assert.Equal("fn здесь не допускается", session.Commit());
        Assert.Equal(1, calls);
        Assert.Null(session.Commit());
        Assert.Equal(2, calls);
        Assert.Equal("Текст", draft.InnerText);
    }

    [Fact]
    public void Commit_Success_IsNotRepeatedByRetry()
    {
        var calls = 0;
        var session = new FootnoteEditSession(DitaNode.Element("fn"), () =>
        {
            calls++;
            return null;
        });

        Assert.Null(session.Commit());
        Assert.Null(session.Commit());

        Assert.Equal(1, calls);
    }
}
