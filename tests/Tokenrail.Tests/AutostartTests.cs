using Tokenrail.Core;

namespace Tokenrail.Tests;

/// <summary>An enabled "Start with Windows" follows the exe when it is moved or updated.</summary>
public class AutostartTests
{
    private const string Current = @"C:\Apps\Tokenrail\Tokenrail.exe";

    [Fact]
    public void Command_is_the_quoted_path()
    {
        Assert.Equal("\"" + Current + "\"", AutostartEntry.CommandFor(Current));
    }

    [Fact]
    public void Off_stays_off()
    {
        Assert.Null(AutostartEntry.Repair(null, Current));
        Assert.Null(AutostartEntry.Repair("", Current));
    }

    [Theory]
    [InlineData("\"C:\\Apps\\Tokenrail\\Tokenrail.exe\"")]
    [InlineData("\"c:\\apps\\tokenrail\\TOKENRAIL.EXE\"")]
    [InlineData("C:\\Apps\\Tokenrail\\Tokenrail.exe")]
    [InlineData("  \"C:\\Apps\\Tokenrail\\Tokenrail.exe\"  ")]
    public void Matching_entry_is_left_alone(string registered)
    {
        Assert.True(AutostartEntry.Matches(registered, Current));
        Assert.Null(AutostartEntry.Repair(registered, Current));
    }

    [Theory]
    [InlineData("\"C:\\Users\\you\\Downloads\\Tokenrail.exe\"")]
    [InlineData("\"C:\\dev\\src\\Tokenrail\\bin\\Debug\\net8.0-windows\\Tokenrail.exe\"")]
    public void Moved_or_old_entry_is_pointed_at_this_exe(string registered)
    {
        Assert.False(AutostartEntry.Matches(registered, Current));
        Assert.Equal("\"" + Current + "\"", AutostartEntry.Repair(registered, Current));
    }

    [Fact]
    public void Not_repaired_when_hosted_by_dotnet()
    {
        Assert.Null(AutostartEntry.Repair("\"C:\\Old\\Tokenrail.exe\"", @"C:\Program Files\dotnet\dotnet.exe"));
        Assert.Null(AutostartEntry.Repair("\"C:\\Old\\Tokenrail.exe\"", null));
    }

    private const string V1 = "\"C:\\Users\\you\\AppData\\Local\\Programs\\Tokenrail\\ClaudeUsageMeter.exe\"";

    [Fact]
    public void Claude_Usage_Meter_entry_moves_over()
    {
        var plan = AutostartEntry.Migrate(null, V1, Current);
        Assert.Equal("\"" + Current + "\"", plan.Write);
        Assert.True(plan.RemoveLegacy);
        // Unquoted, with an argument: still 1.x's.
        Assert.True(AutostartEntry.Migrate(null, @"C:\Old\ClaudeUsageMeter.exe --popup", Current).RemoveLegacy);
    }

    [Fact]
    public void Legacy_entry_goes_even_when_Tokenrail_already_starts()
    {
        var plan = AutostartEntry.Migrate("\"" + Current + "\"", V1, Current);
        Assert.Null(plan.Write);
        Assert.True(plan.RemoveLegacy);
    }

    [Fact]
    public void Without_a_legacy_entry_the_usual_rules_apply()
    {
        Assert.Equal(new AutostartEntry.Plan(null, false), AutostartEntry.Migrate(null, null, Current));
        Assert.Equal(new AutostartEntry.Plan("\"" + Current + "\"", false), AutostartEntry.Migrate("\"C:\\Old\\Tokenrail.exe\"", null, Current));
    }

    [Fact]
    public void Someone_elses_entry_with_that_name_is_left_alone()
    {
        Assert.Equal(new AutostartEntry.Plan(null, false), AutostartEntry.Migrate(null, "\"C:\\Tools\\other.exe\"", Current));
    }

    [Fact]
    public void Nothing_changes_when_hosted_by_dotnet()
    {
        Assert.Equal(new AutostartEntry.Plan(null, false), AutostartEntry.Migrate(null, V1, @"C:\Program Files\dotnet\dotnet.exe"));
    }
}
