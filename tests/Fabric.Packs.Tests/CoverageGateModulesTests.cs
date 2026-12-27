namespace Fabric.Packs.Tests;

/// <summary>
/// Which modules the coverage gate checks. MSBuild reads every environment variable as a property, whatever its case, so a
/// step's <c>MODULES</c> was the gate's <c>$(Modules)</c> and no assembly matched it (#1102). The gate is the real one, over
/// reports written here.
/// </summary>
public sealed class CoverageGateModulesTests : IDisposable
{
    private const string BelowThreshold = "Shop.Kernel: 0.0 % line coverage, below the Kernel threshold of 90 %";

    /// <summary><c>dotnet test</c> leaves the prepared report where test.sh asks for one; anything else is the real dotnet.</summary>
    private const string StandIn = """
        #!/usr/bin/env bash
        [ "$1" = test ] || exec "$REAL_DOTNET" "$@"
        while [ "$#" -gt 0 ]; do
          [ "$1" != --coverage-output ] || cp "$REPORT" "$2"
          shift
        done
        """;

    private readonly GeneratedProject project = new("lean-crud");
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory("fabric-coverage-modules-");

    public CoverageGateModulesTests()
    {
        project.AddModule("billing");
        project.AddModule("shipping");
        var bin = work.CreateSubdirectory("bin").FullName;
        File.WriteAllText(Path.Combine(bin, "dotnet"), StandIn + "\n");
        Shell.Run(bin, "chmod", "+x", "dotnet").ExitCode.ShouldBe(0);
    }

    [Fact]
    public void A_full_run_checks_every_assembly_whatever_the_environment_calls_modules()
    {
        Report(Assembly("Shop.Kernel", 0), Assembly("Shop.Modules.Billing.Domain", 1));

        foreach (var modules in new[] { "", "[\"Billing\"]", "Billing" })
        {
            var (exitCode, output) = Test(modules);

            exitCode.ShouldNotBe(0, $"MODULES={modules}: {output}");
            output.ShouldContain(BelowThreshold);
            output.ShouldContain("Shop.Modules.Billing.Domain: 100.0 %");
        }
    }

    /// <summary>The CI's test step itself, with everything it puts into the environment.</summary>
    [Fact]
    public void The_backend_job_checks_every_assembly_when_the_change_reaches_everything()
    {
        Report(Assembly("Shop.Kernel", 0), Assembly("Shop.Modules.Billing.Domain", 1));
        var ci = new CiWorkflow(File.ReadAllText(Path.Combine(project.ProjectDirectory, CiWorkflow.File)));
        var step = ci.Steps("backend").Where(step => CiWorkflow.Scalar(step, "name") == "Test").ShouldHaveSingleItem();
        var context = new Dictionary<string, string>
        {
            ["needs.changes.outputs.scope"] = "full",
            ["needs.changes.outputs.modules"] = "[\"Billing\",\"Shipping\"]",
            ["needs.changes.outputs.integration-classes"] = "[]",
            ["needs.changes.outputs.doc-tests"] = "[]",
        };

        var (exitCode, output) = CiWorkflow.Run(step, project.ProjectDirectory, context, Environment());

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain(BelowThreshold);
    }

    [Fact]
    public void A_module_no_report_names_fails_the_gate_and_one_with_nothing_to_check_does_not()
    {
        // Shipping's Domain and Application have no executable line, so they are in no report or in one without lines.
        Report(
            Assembly("Shop.Kernel", 0),
            Assembly("Shop.Modules.Billing.Domain", 1),
            Assembly("Shop.Modules.Shipping.Domain"),
            Assembly("Shop.Modules.Shipping.Infrastructure", 0));

        var (exitCode, output) = Test("", "--modules", "Billing,Shipping");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Shop.Modules.Billing.Domain: 100.0 %");
        output.ShouldNotContain("Shop.Kernel: ");

        // Its test project alone says nothing about the module's own code.
        Report(Assembly("Shop.Modules.Billing.Domain", 1), Assembly("Shop.Modules.Shipping.Tests", 1));

        var (missingExitCode, missing) = Test("", "--modules", "Billing,Shipping");

        missingExitCode.ShouldNotBe(0, missing);
        missing.ShouldContain("No coverage report has an assembly of the module 'Shipping'");
        missing.ShouldNotContain("module 'Billing'");
    }

    public void Dispose()
    {
        project.Dispose();
        work.Delete(recursive: true);
    }

    private (int ExitCode, string Output) Test(string modules, params string[] arguments)
    {
        var environment = Environment();
        if (modules.Length > 0)
        {
            environment["MODULES"] = modules;
        }

        return Shell.Run(project.ProjectDirectory, environment, "bash", [".github/scripts/test.sh", .. arguments]);
    }

    private Dictionary<string, string> Environment()
    {
        var path = System.Environment.GetEnvironmentVariable("PATH")!;
        return new Dictionary<string, string>
        {
            ["PATH"] = $"{Path.Combine(work.FullName, "bin")}:{path}",
            ["REAL_DOTNET"] = path.Split(':').Select(directory => Path.Combine(directory, "dotnet")).First(File.Exists),
            ["REPORT"] = Path.Combine(work.FullName, "report.xml"),
        };
    }

    private void Report(params string[] assemblies) =>
        File.WriteAllText(
            Path.Combine(work.FullName, "report.xml"),
            $"<coverage><packages>{string.Concat(assemblies)}</packages></coverage>");

    /// <summary>An assembly in a cobertura report: a line per number, which is how often it ran.</summary>
    private static string Assembly(string name, params int[] hits)
    {
        var lines = string.Concat(hits.Select((count, index) => $"<line number=\"{index + 1}\" hits=\"{count}\" />"));
        return $"<package name=\"{name}\"><classes><class filename=\"{name}/Code.cs\"><lines>{lines}</lines></class></classes></package>";
    }
}
