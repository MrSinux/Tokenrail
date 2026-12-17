using ClaudeUsageMeter.Core;
using ClaudeUsageMeter.Core.Secrets;

namespace ClaudeUsageMeter.Tests;

/// <summary>What the settings panel accepts before anything is saved. All keys here are made up.</summary>
public class SettingsInputTests
{
    private const string A = AdminKeys.AnthropicId, O = AdminKeys.OpenAIId;

    [Theory]
    [InlineData(A, "sk-ant-admin01-FAKE-test-key-not-real")]
    [InlineData(A, "  sk-ant-admin01-FAKE-test-key-not-real \r\n")]
    [InlineData(O, "sk-admin-FAKE-test-key-not-real-0000")]
    public void Admin_keys_are_accepted_and_trimmed(string source, string input)
    {
        var check = AdminKeys.Check(source, input);
        Assert.True(check.Ok);
        Assert.Equal(input.Trim(), check.Key);
        Assert.Null(check.Problem);
    }

    [Theory]
    [InlineData(A, "")]
    [InlineData(A, "   ")]
    [InlineData(O, null)]
    public void An_empty_box_means_no_change(string source, string? input)
    {
        Assert.Same(KeyCheck.Empty, AdminKeys.Check(source, input));
    }

    [Theory]
    [InlineData(A, "sk-ant-api03-FAKE-regular-key-not-real", "regular API key")]
    [InlineData(A, "sk-ant-oat01-FAKE-sign-in-token-not-real", "isn't an Admin key")]
    [InlineData(A, "sk-admin-FAKE-test-key-not-real-0000", "OpenAI key")]
    [InlineData(A, "hello-this-is-not-a-key-at-all", "doesn't look like")]
    [InlineData(O, "sk-proj-FAKE-regular-key-not-real-000", "regular API key")]
    [InlineData(O, "sk-svcacct-FAKE-regular-key-not-real", "regular API key")]
    [InlineData(O, "sk-ant-admin01-FAKE-test-key-not-real", "Anthropic key")]
    [InlineData(O, "sk-admin-FAKE key-with-a-space-inside", "no spaces")]
    [InlineData(O, "sk-admin-short", "too short")]
    [InlineData(O, "sk-admin-FAKE-ünïcödé-not-a-real-key", "doesn't look like a key")]
    public void Wrong_keys_are_refused_with_a_reason(string source, string input, string reason)
    {
        var check = AdminKeys.Check(source, input);
        Assert.False(check.Ok);
        Assert.Null(check.Key);
        Assert.Contains(reason, check.Problem);
        Assert.DoesNotContain(input.Trim(), check.Problem!);   // the key itself never appears in a message
        Assert.DoesNotContain("—", check.Problem!);
    }

    [Fact]
    public void Each_source_has_its_own_credential()
    {
        Assert.Equal(SecretNames.AnthropicAdminKey, AdminKeys.SecretNameFor(A));
        Assert.Equal(SecretNames.OpenAIAdminKey, AdminKeys.SecretNameFor(O));
    }

    [Theory]
    [InlineData("20", 20)]
    [InlineData("20.50", 20.5)]
    [InlineData("$ 20", 20)]
    [InlineData("US$12.5", 12.5)]
    [InlineData("RM 4.45", 4.45)]
    [InlineData("4,45", 4.45)]
    [InlineData("1,000", 1000)]
    [InlineData("1,000,000", 1000000)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("0.33333", 0.3333)]
    public void Amounts_parse_in_common_shapes(string text, double expected)
    {
        Assert.True(AmountInput.TryParse(text, 1_000_000, out var value, out var problem));
        Assert.Null(problem);
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("$")]
    [InlineData("0")]
    [InlineData("0.00")]
    public void Empty_or_zero_means_not_set(string text)
    {
        Assert.True(AmountInput.TryParse(text, 100, out var value, out var problem));
        Assert.Null(value);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("abc", "Type a number")]
    [InlineData("-5", "Type a number")]
    [InlineData("20 dollars", "Type a number")]
    [InlineData("101", "more than 100")]
    public void Bad_amounts_say_why(string text, string reason)
    {
        Assert.False(AmountInput.TryParse(text, 100, out var value, out var problem));
        Assert.Null(value);
        Assert.Contains(reason, problem);
    }

    [Fact]
    public void Amounts_show_without_trailing_zeros()
    {
        Assert.Equal("20", AmountInput.Format(20.00m));
        Assert.Equal("4.45", AmountInput.Format(4.4500m));
        Assert.Equal("", AmountInput.Format(null));
    }
}
