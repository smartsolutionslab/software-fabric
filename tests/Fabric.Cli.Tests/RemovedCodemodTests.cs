namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0016 C5: <c>fabric codemod</c> is gone since 0.15.0 (#1108). Fabric 0.13.0 is the version that has it, and whoever
/// still types the command is told so instead of that it is unknown.
/// </summary>
public sealed class RemovedCodemodTests
{
    [Theory]
    [InlineData]
    [InlineData("--help")]
    [InlineData("--project", "shop", "--catalog", "none.yaml", "--packs", "none")]
    public void Whoever_still_runs_it_is_sent_to_the_fabric_that_has_it(params string[] arguments)
    {
        var run = CliRun.Of(["codemod", .. arguments]);

        run.ExitCode.ShouldBe(1);
        run.Output.ShouldBeEmpty();
        run.Error.ShouldContain("fabric codemod was removed in 0.15.0; fabric 0.13.0 has it.");
        run.Error.ShouldContain("before the upgrade to 0.14.0");
    }

    [Fact]
    public void The_tool_no_longer_lists_it()
    {
        var run = CliRun.Of("--help");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("remove-sample");
        run.Output.ShouldNotContain("codemod");
    }
}
