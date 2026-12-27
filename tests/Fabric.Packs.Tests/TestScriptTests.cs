using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// The generated <c>test.sh</c> (#982): which test projects it runs for a selection, how many at once, and what it says
/// when one fails. The project is restored, so what it references is real; <c>dotnet test</c> is a stand-in on
/// <c>PATH</c> that writes down when each project starts and ends.
/// </summary>
public sealed class TestScriptTests(RestoredProject restored) : IClassFixture<RestoredProject>
{
    private const string Architecture = "Architecture.Tests";
    private const string Billing = "Billing.Tests";
    private const string Integration = "Integration.Tests";
    private const string Shipping = "Shipping.Tests";

    [Fact]
    public void Without_arguments_every_project_runs_once_and_what_starts_the_application_runs_alone_after_the_others()
    {
        var run = restored.Test([]);

        run.ExitCode.ShouldBe(0, run.Output);
        run.Tested.Order(StringComparer.Ordinal).ShouldBe(restored.TestProjects.Order(StringComparer.Ordinal));
        run.Tested[^1].ShouldBe(Integration);
        run.Gate.ShouldNotBeNull(run.Output).ShouldContain("-p:Modules= ");
        run.AtOnce("Rag.Tests").ShouldBe(1, "it starts the AppHost's database");
        run.AtOnce(Integration).ShouldBe(1);
    }

    [Fact]
    public void One_module_runs_its_tests_every_project_that_can_reach_it_and_the_gate_over_it_alone()
    {
        var run = restored.Test(["--modules", "Billing"]);

        run.ExitCode.ShouldBe(0, run.Output);
        run.Tested.ShouldContain(Billing);
        run.Tested.ShouldContain(Architecture);
        run.Tested.ShouldContain(Integration);
        run.Tested.ShouldContain("Rag.Tests", "it references every module's Infrastructure");
        run.Tested.ShouldContain("Evals.Tests", "it references Billing through tests/Evals");
        run.Tested.ShouldNotContain(Shipping);
        run.Tested.ShouldNotContain("Paging.Tests");
        run.Gate.ShouldNotBeNull(run.Output).ShouldContain("-p:Modules=Billing");
    }

    [Fact]
    public void Two_modules_run_both_and_a_name_that_is_no_module_or_no_file_fails()
    {
        var both = restored.Test(["--modules", "Billing,Shipping"]);
        var unknown = restored.Test(["--modules", "Billing,Invoicing"]);
        var missing = restored.Test(["--source", "tests/Kernel/NoSuchTests.cs"]);
        var mixed = restored.Test(["--modules", "Billing", "tests/Architecture.Tests/Architecture.Tests.csproj"]);

        both.ExitCode.ShouldBe(0, both.Output);
        both.Tested.ShouldContain(Billing);
        both.Tested.ShouldContain(Shipping);
        both.Gate.ShouldNotBeNull(both.Output).ShouldContain("-p:Modules=Billing%3BShipping");
        unknown.ExitCode.ShouldBe(2, unknown.Output);
        unknown.Output.ShouldContain("no module 'Invoicing' under src/Modules");
        missing.ExitCode.ShouldBe(2, missing.Output);
        mixed.ExitCode.ShouldBe(2, mixed.Output);
        unknown.Tested.ShouldBeEmpty();
        missing.Tested.ShouldBeEmpty();
        mixed.Tested.ShouldBeEmpty();
    }

    [Fact]
    public void A_test_source_runs_the_project_it_belongs_to_and_no_gate_and_one_of_no_test_project_runs_everything()
    {
        var architecture = restored.Test(["--source", "tests/Architecture.Tests/ArchitectureRulesTests.cs"]);
        var module = restored.Test(["--source", "tests/Modules/Shipping.Tests/ShippingModuleTests.cs"]);
        var shared = restored.Test(["--source", "tests/Fakes/FakeChatClient.cs"]);

        architecture.ExitCode.ShouldBe(0, architecture.Output);
        architecture.Tested.ShouldBe([Architecture]);
        architecture.Gate.ShouldBeNull(architecture.Output);
        module.Tested.Order(StringComparer.Ordinal).ShouldBe([Architecture, Shipping]);
        module.Gate.ShouldBeNull(module.Output);
        shared.Tested.Order(StringComparer.Ordinal).ShouldBe(restored.TestProjects.Order(StringComparer.Ordinal));
        shared.Gate.ShouldNotBeNull(shared.Output).ShouldContain("-p:Modules= ");
    }

    /// <summary>
    /// Of the integration tests a selection runs the classes tagged with its modules or All (#984), and with a test source
    /// the classes tagged as it is. A helper has no tag, and one untagged class could need the change unseen: both run all.
    /// </summary>
    [Fact]
    public void The_integration_tests_run_the_classes_tagged_with_the_modules_and_every_class_when_a_tag_is_missing()
    {
        const string Host = "tests/Integration.Tests/HostTests.cs";
        const string Untagged = "public class OwnTests\n{\n    [Fact]\n    public void Runs() => 1.ShouldBe(1);\n}\n";
        const string Platform = "[Trait(\"Scope\", \"Platform\")]\n" + Untagged;
        const string Own = "tests/Integration.Tests/OwnTests.cs";

        restored.Test([]).Traits.ShouldBeEmpty();
        restored.Test(["--modules", "Billing"]).Traits.ShouldBe(["Module=All", "Module=Billing"]);
        restored.Test(["--modules", "Billing,Shipping"]).Traits.ShouldBe(["Module=All", "Module=Billing", "Module=Shipping"]);
        restored.Test(["--source", Host]).Traits.ShouldBe(["Module=All"]);
        restored.Test(["--source", "tests/Integration.Tests/AspireFixture.cs"]).Traits.ShouldBeEmpty();
        restored.Test(["--modules", "Billing", "--source", "tests/Integration.Tests/AspireFixture.cs"]).Traits.ShouldBeEmpty();
        restored.TestWith("OwnTests.cs", Platform, "--modules", "Billing", "--source", Own)
            .Traits.ShouldBe(["Module=All", "Module=Billing", "Scope=Platform"]);
        restored.TestWith("OwnTests.cs", Platform, "--modules", "Billing").Traits.ShouldBe(["Module=All", "Module=Billing"]);

        var untagged = restored.TestWith("OwnTests.cs", Untagged, "--modules", "Billing");

        untagged.ExitCode.ShouldBe(0, untagged.Output);
        untagged.Traits.ShouldBeEmpty();
        untagged.Output.ShouldContain($"test.sh: {Own} has no tag, so every integration test runs.");
    }

    [Fact]
    public void No_more_projects_run_at_once_than_asked_and_each_one_s_output_stands_together()
    {
        var two = restored.Test(["--parallel", "2"]);
        var one = restored.Test(["--parallel", "1"]);

        two.ExitCode.ShouldBe(0, two.Output);
        two.Most.ShouldBe(2, two.Output);
        one.Most.ShouldBe(1, one.Output);
        foreach (var project in two.Tested)
        {
            two.Output.ShouldContain($"{project} line 1\n{project} line 2\n{project} line 3\n", Case.Sensitive, two.Output);
        }

        restored.Test(["--parallel", "0"]).ExitCode.ShouldBe(2);
        restored.Test(["--parallel", "many"]).ExitCode.ShouldBe(2);
    }

    [Fact]
    public void A_failing_project_among_others_is_named_and_fails_the_run_without_stopping_them()
    {
        var run = restored.Test(["--parallel", "3"], failing: Billing);

        run.ExitCode.ShouldBe(1, run.Output);
        run.Tested.Order(StringComparer.Ordinal).ShouldBe(restored.TestProjects.Order(StringComparer.Ordinal));
        run.Output.ShouldContain("Failed: tests/Modules/Billing.Tests/Billing.Tests.csproj");
        run.Output.ShouldContain($"{Billing} line 3");
        run.Gate.ShouldBeNull("the coverage of a failed run says nothing");
    }

    /// <summary>
    /// The CI's test step, with the outputs of the changes job. Everything runs unless the scope is partial and says what
    /// to run: a deleted test, for one, selects the backend and names nothing.
    /// </summary>
    [Theory]
    [InlineData("full", "[\"Billing\",\"Shipping\"]", "[]", "[]", "everything")]
    [InlineData("", "", "", "", "everything")]
    [InlineData("partial", "[]", "[]", "[]", "everything")]
    [InlineData("partial", "[]", "[]", "[\"tests/Architecture.Tests/ArchitectureRulesTests.cs\"]", "Architecture.Tests")]
    [InlineData("partial", "[]", "[\"HostTests\"]", "[]", "Architecture.Tests Integration.Tests")]
    [InlineData("partial", "[\"Billing\"]", "[]", "[\"tests/Kernel/Paging.Tests/PagingTests.cs\",\"web/app/src/screens.test.ts\"]", "Billing and Paging.Tests")]
    public void The_backend_job_runs_what_the_change_reaches(
        string scope,
        string modules,
        string classes,
        string docTests,
        string expected)
    {
        var context = new Dictionary<string, string>
        {
            ["needs.changes.outputs.scope"] = scope,
            ["needs.changes.outputs.modules"] = modules,
            ["needs.changes.outputs.integration-classes"] = classes,
            ["needs.changes.outputs.doc-tests"] = docTests,
        };

        var run = restored.TestStep(context);

        run.ExitCode.ShouldBe(0, run.Output);
        string[] tested = expected switch
        {
            "everything" => [.. restored.TestProjects],
            "Billing and Paging.Tests" => [.. restored.Test(["--modules", "Billing"]).Tested, "Paging.Tests"],
            _ => expected.Split(' '),
        };
        run.Tested.Order(StringComparer.Ordinal).ShouldBe(tested.Order(StringComparer.Ordinal), run.Output);
    }

    /// <summary>
    /// Built and run for real, without the integration tests, which need Docker and Keycloak: the architecture tests
    /// load Shipping too, whose code nothing here covers, and it does not fail Billing's change.
    /// </summary>
    [Fact]
    public void The_gate_of_one_module_leaves_the_others_and_the_kernel_alone()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.AddModule("shipping");
        Directory.Delete(Path.Combine(project.ProjectDirectory, "tests", "Integration.Tests"), recursive: true);
        project.Build();

        var (exitCode, output) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/test.sh", "--modules", "Billing");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Shop.Modules.Billing.Domain: ");
        output.ShouldContain("Shop.Modules.Billing.Application: ");
        output.ShouldNotContain("Shop.Modules.Shipping.Domain: ");
        output.ShouldNotContain("Shop.Kernel: ");
    }
}
