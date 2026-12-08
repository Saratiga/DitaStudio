using DitaStudio.Core.Model;
using DitaStudio.Presentation.Authoring;
using Xunit;

namespace DitaStudio.Desktop.Tests;

public sealed class KeyChipLabelTests
{
    [Fact]
    public void DescribeChip_ResolvesEmptyKeyrefText()
    {
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-model");

        Assert.Equal("СЕ207 R7", InlineContent.DescribeChip(keyword, key => "СЕ207 R7"));
    }

    [Fact]
    public void DescribeChip_UnresolvedKeyrefShowsKeyName()
    {
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "no-such-key");

        Assert.Equal("◆ no-such-key", InlineContent.DescribeChip(keyword, _ => null));
    }

    [Fact]
    public void DescribeChip_NonEmptyElementKeepsItsText()
    {
        var keyword = DitaNode.Element("keyword");
        keyword.SetAttribute("keyref", "product-model");
        keyword.SetText("Свой текст");

        var label = InlineContent.DescribeChip(keyword, key => "СЕ207 R7");
        Assert.Contains("Свой текст", label);
    }
}
