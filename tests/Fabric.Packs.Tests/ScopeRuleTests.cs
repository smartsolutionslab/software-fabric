namespace Fabric.Packs.Tests;

/// <summary>
/// The generated rule <c>BackendFailsWithoutAScope</c> (#980): a project that edits its ci.yml so that <c>backend</c> can
/// pass without a computed scope fails its own architecture tests.
/// </summary>
public sealed class ScopeRuleTests
{
    private const string Workflow = CiWorkflow.File;

    [Fact]
    public void The_generated_ci_passes_the_rule_and_one_whose_backend_can_pass_without_a_scope_fails_it()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Build();
        var generated = File.ReadAllText(Path.Combine(project.ProjectDirectory, Workflow));
        var guard = generated[generated.IndexOf("      - name: The change's scope is known\n", StringComparison.Ordinal)..];
        guard = guard[..(guard.IndexOf("          done\n", StringComparison.Ordinal) + "          done\n".Length)];

        Test(project).ExitCode.ShouldBe(0);
        foreach (var (piece, replacement, expected) in new[]
        {
            ("    if: ${{ always() }}\n", "", "ci.yml: backend has no `if: ${{ always() }}`"),
            (guard, "", "ci.yml: no step of backend reads needs.changes.result"),
            ("- name: The change's scope is known\n", "- name: The change's scope is known\n        if: needs.changes.outputs.backend == 'true'\n", "runs only if: needs.changes.outputs.backend == 'true'"),
        })
        {
            var edited = generated.Replace(piece, replacement, StringComparison.Ordinal);
            edited.ShouldNotBe(generated, expected);
            File.WriteAllText(Path.Combine(project.ProjectDirectory, Workflow), edited);

            var (exitCode, output) = Test(project);

            exitCode.ShouldNotBe(0, output);
            output.ShouldContain(expected);
        }
    }

    private static (int ExitCode, string Output) Test(GeneratedProject project) =>
        project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
}
