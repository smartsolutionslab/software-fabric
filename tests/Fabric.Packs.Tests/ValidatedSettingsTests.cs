using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// The base gives <c>AddValidatedSettings&lt;TSettings&gt;(configuration, section)</c> (#928): limits and durations bound
/// from a configuration section, checked against the settings class's data annotations with <c>ValidateOnStart</c>, so
/// a host with a missing or wrong value does not start. The generated <c>tests/Settings.Tests</c> start hosts with and
/// without good values.
/// </summary>
public sealed class ValidatedSettingsTests
{
    private const string Profile = "saas-standard-react";

    [Fact]
    public void The_base_gives_validated_settings_their_tests_and_their_agent_rule()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, []);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);

        files["src/BuildingBlocks/Settings/Wiring/SettingsRegistration.cs"].ShouldContain("ValidateOnStart()");
        files["Solution.slnx"].ShouldContain("<Project Path=\"tests/Settings.Tests/Settings.Tests.csproj\" />");
        files["AGENTS.md"].ShouldContain("AddValidatedSettings");
    }

    [Fact]
    public void The_generated_settings_tests_pass()
    {
        using var project = new GeneratedProject(Profile);
        project.Build();

        var (exitCode, output) = project.Test("tests/Settings.Tests/Settings.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 51");
    }

    /// <summary>
    /// With NUnit, whose <c>[Range]</c> every test project imports, the new building blocks' tests still build and pass
    /// (#928): the settings class names the data annotation's <c>[Range]</c> unambiguously.
    /// </summary>
    [Fact]
    public void The_building_blocks_tests_build_and_pass_with_nunit()
    {
        using var project = new GeneratedProject(Profile, "backend.test.framework=nunit");
        project.Build();

        foreach (var (testProject, count) in new[] { ("tests/Settings.Tests/Settings.Tests.csproj", 51), ("tests/Identity.Tests/Identity.Tests.csproj", 11), ("tests/Fakes.Tests/Fakes.Tests.csproj", 8) })
        {
            var (exitCode, output) = project.Test(testProject);
            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
            output.ShouldContain($"succeeded: {count}");
        }
    }
}
