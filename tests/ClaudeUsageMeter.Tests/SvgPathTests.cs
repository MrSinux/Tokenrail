using ClaudeUsageMeter.Core;

namespace ClaudeUsageMeter.Tests;

public class SvgPathTests
{
    [Fact]
    public void Splits_compact_numbers()
    {
        Assert.Equal("F1 M 4.709 15.955 l 4.72 -2.647 l 0.08 -0.23 l -0.08 -0.128",
            SvgPath.ToWpf("M4.709 15.955l4.72-2.647.08-.23-.08-.128", evenOdd: false));
    }

    [Fact]
    public void Reads_double_dot_numbers_as_two()
    {
        Assert.Equal("F0 M 1.5 0.5 L 2 3", SvgPath.ToWpf("M1.5.5L2,3", evenOdd: true));
    }

    [Fact]
    public void Splits_joined_arc_flags()
    {
        Assert.Equal("F0 M 0 0 a 2.97 2.97 0 0 1 -0.104 -0.729 z",
            SvgPath.ToWpf("M0 0a2.97 2.97 0 01-.104-.729z", evenOdd: true));
    }

    [Fact]
    public void Repeats_the_command_for_each_segment()
    {
        Assert.Equal("F0 M 0 0 h 5 h 6 v 1 Z", SvgPath.ToWpf("M0 0h5 6v1Z", evenOdd: true));
    }

    [Fact]
    public void Extra_pairs_after_moveto_become_linetos()
    {
        Assert.Equal("F0 m 1 1 l 2 2 l 3 3", SvgPath.ToWpf("m1 1 2 2 3 3", evenOdd: true));
        Assert.Equal("F0 M 1 1 L 2 2", SvgPath.ToWpf("M1 1 2 2", evenOdd: true));
    }

    [Fact]
    public void Keeps_exponents()
    {
        Assert.Equal("F0 M 0.001 200 Z", SvgPath.ToWpf("M1e-3 2E2Z", evenOdd: true));
    }

    [Theory]
    [InlineData("1 2")]
    [InlineData("M1 2 Q")]
    [InlineData("M0 0 X1 2")]
    public void Rejects_malformed_paths(string d)
    {
        Assert.Throws<FormatException>(() => SvgPath.ToWpf(d, evenOdd: true));
    }
}
