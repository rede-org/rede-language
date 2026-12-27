using Rede.Language.Semantics;

namespace Rede.Language.Tests;

internal static class Numbers
{
    /// <summary>A number from its text, such as <c>-1</c> or <c>2.5</c>.</summary>
    public static RedeNumber Num(string text) =>
        text[0] == '-' ? RedeNumber.FromSource(text[1..]).Negate() : RedeNumber.FromSource(text);
}

/// <summary>S-NUM-1: a number is exact, of any size, and recorded in its shortest form.</summary>
public class RedeNumberTests
{
    [Theory]
    [InlineData("7", "7")]
    [InlineData("007", "7")]
    [InlineData("2.50", "2.5")]
    [InlineData("1.0", "1")]
    [InlineData("0.0", "0")]
    [InlineData("00.10", "0.1")]
    [InlineData("100", "100")]
    [InlineData("123456789012345678901234567890.000000000000000000000000000000001", "123456789012345678901234567890.000000000000000000000000000000001")]
    public void Is_recorded_in_its_shortest_form(string source, string text)
    {
        Assert.Equal(text, RedeNumber.FromSource(source).Text);
        Assert.Equal(RedeNumber.FromSource(text), RedeNumber.FromSource(source));
    }

    [Fact]
    public void Can_be_negative_except_for_zero()
    {
        Assert.Equal("-2.5", RedeNumber.FromSource("2.5").Negate().Text);
        Assert.Equal("2.5", RedeNumber.FromSource("2.5").Negate().Negate().Text);
        Assert.Equal(RedeNumber.Zero, RedeNumber.FromSource("0").Negate());
    }
}
