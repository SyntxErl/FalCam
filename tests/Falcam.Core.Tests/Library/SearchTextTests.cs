using Falcam.Core.Text;
using Xunit;

namespace Falcam.Core.Tests.Library;

public class SearchTextTests
{
    [Theory]
    [InlineData("F-16CM-50", "f16", true)]
    [InlineData("F-16CM-50", "f16 50", true)]
    [InlineData("F-16CM-50", "F-16CM-50", true)]
    [InlineData("F/A-18D", "fa18", true)]
    [InlineData("Işık sol kanat", "isik", true)]
    [InlineData("İNİŞ takımı", "inis", true)]
    [InlineData("isik", "IŞIK", true)]
    [InlineData("왼쪽 날개", "날개", true)]
    [InlineData("Any", "", true)]
    [InlineData("Any", "  - ", true)]
    [InlineData("F-15C", "f16", false)]
    [InlineData("F-16CM-50", "f16 52", false)]
    public void Search(string text, string typed, bool found) => Assert.All(Culture.Several, c =>
        Culture.With(c, () => Assert.Equal(found, SearchText.Matches(text, typed))));
}
