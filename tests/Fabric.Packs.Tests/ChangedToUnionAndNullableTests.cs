namespace Fabric.Packs.Tests;

/// <summary>
/// The upgrade test ADR-0016 D6 asks of an edited project, for C5's transition: a project with code of its own on
/// <c>typed-outcomes</c> and <c>option</c> is moved with <c>fabric change</c>, builds and passes its tests at once, and does
/// so again after <c>fabric codemod</c>.
/// </summary>
public sealed class ChangedToUnionAndNullableTests
{
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    [Fact]
    public void An_edited_project_builds_and_passes_its_tests_after_the_change_and_after_the_codemod()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        OldApiCode.WriteTo(project);
        project.Commit("our own code");
        Passes(project);

        project.Change("backend.result-style=union", "backend.absence=nullable").ShouldNotContain("conflict");
        Passes(project);
        project.Commit("change");

        project.Codemod().ShouldStartWith("rewrote ");
        Passes(project);
    }

    private static void Passes(GeneratedProject project)
    {
        project.Build();
        foreach (var tests in new[] { OldApiCode.BillingTests, ArchitectureTests })
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, output);
        }
    }
}
