using Falcam.Core.Text;
using Xunit;

namespace Falcam.Core.Tests.Library;

public class NumberTextTests
{
    [Theory]
    [InlineData("47,5", 47.5)] [InlineData("47.5", 47.5)] [InlineData(" -3 ", -3)] [InlineData("+3", 3)] [InlineData(".5", 0.5)] [InlineData("7,", 7)]
    [InlineData("+=2", 62)] [InlineData("-=0,5", 59.5)] [InlineData("+= -2", 58)]
    public void NumbersAreReadEitherWay(string typed, double expected) => Assert.All(Culture.Several, c => Culture.With(c, () =>
    {
        Assert.True(NumberText.TryRead(typed, 60, out double value));
        Assert.Equal(expected, value, 9);
    }));

    [Theory]
    [InlineData("")] [InlineData("abc")] [InlineData("1.000,5")] [InlineData("1,000,000")] [InlineData("NaN")] [InlineData("1e999")] [InlineData("-")] [InlineData(".")] [InlineData("+=")] [InlineData("١٢")]
    public void OtherTextIsRefused(string typed)
    {
        Assert.False(NumberText.TryRead(typed, 60, out double value));
        Assert.Equal(60, value);
    }

    [Theory]
    [InlineData(47.5, "47.5")] [InlineData(60, "60")] [InlineData(-0.00001, "0")] [InlineData(1.23456, "1.2346")] [InlineData(-180, "-180")]
    public void NumbersAreShownPlainly(double value, string text) =>
        Assert.All(Culture.Several, c => Culture.With(c, () => Assert.Equal(text, NumberText.Show(value))));
}
