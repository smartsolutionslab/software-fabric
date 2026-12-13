namespace Fabric.Packs.Tests;

/// <summary>
/// The four code-style rules of the base's architecture tests (#914): extension members in extension blocks, declared
/// parameters one per line, the arguments of a long call one per line, and a guard on one line without braces while
/// every other body keeps them. The generated code follows them, and each rule fails on a probe that breaks it.
/// </summary>
public sealed class StyleRulesTests
{
    private const string Profile = "lean-crud";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probes = "src/Modules/Billing/Billing.Domain";

    private static readonly string[] RuleNames =
    [
        "ExtensionMembersAreDeclaredInExtensionBlocks",
        "DeclaredParametersAreOnePerLine",
        "ArgumentsOfALongCallAreOnePerLine",
        "GuardClausesStandOnOneLine",
        "OnlyGuardsGoWithoutBraces",
    ];

    [Fact]
    public void A_generated_project_follows_the_style_rules()
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        foreach (var rule in RuleNames)
        {
            File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{rule}.cs")).ShouldBeTrue(rule);
        }

        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// The rules that count characters (a long call, a guard on one line) hold for a project whose name and namespace are as
    /// long as smartsolutionslab/pharma-training's, with its choices: services, roles, Azure OpenAI with agents, RAG and evals,
    /// and the AG-UI panel. A line holding the project's name crosses 120 characters sooner than it does for <c>shop</c>.
    /// </summary>
    [Fact]
    public void A_project_with_a_long_name_and_namespace_follows_the_style_rules()
    {
        using var project = GeneratedProject.Named(
            "saas-services-vue",
            "pharma-training",
            "SmartSolutionsLab.PharmaTraining",
            "backend.authorization=roles",
            "backend.llm=azure-openai",
            "backend.llm.agents=agent-framework",
            "backend.llm.extras=rag,evals",
            "backend.llm.embeddings=azure-openai",
            "frontend.agent-ui=ag-ui");
        project.AddModule("certification");
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// No call's length may depend on a generated name (#994): a project's name has no upper bound, so a call that holds
    /// the project's name, its namespace or a module's name puts its arguments on lines of their own whatever their length.
    /// The names here are longer than pharma-training's and put each such line past 120 characters: the realm's URIs of the
    /// integration tests (a name of 16 characters), the assembly patterns of the architecture tests (a namespace of 35
    /// and 37), a module's role and claim tests (a module name of 24), its unit of work without a broker (28) and its
    /// sample's not-found error in each module style (31).
    /// </summary>
    [Theory]
    [InlineData("lean-crud", "backend.authorization=roles,claims")]
    [InlineData("saas-services-vue", "backend.authorization=roles")]
    [InlineData("industrial-event-driven-mfe", "backend.authorization=roles")]
    public void A_project_whose_names_outgrow_a_line_follows_the_style_rules(string profile, string authorization)
    {
        using var project = GeneratedProject.Named(
            profile,
            "pharma-training-and-certification",
            "SmartSolutionsLab.PharmaTrainingAndCertification",
            authorization);
        project.AddModule("certification-management-records");
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    [Fact]
    public void Each_style_rule_fails_on_a_probe_that_breaks_it_naming_the_line()
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        project.Write($"{Probes}/ProbeExtensions.cs", """
            namespace Shop.Modules.Billing.Domain;

            public static class ProbeExtensions
            {
                public static int Twice(this int value) => value * 2;
            }
            """);
        project.Write($"{Probes}/ProbeParameters.cs", """
            namespace Shop.Modules.Billing.Domain;

            public static class ProbeParameters
            {
                public static int Add(int left, int right) => left + right;
            }
            """);
        project.Write($"{Probes}/ProbeLongCall.cs", """
            namespace Shop.Modules.Billing.Domain;

            public static class ProbeLongCall
            {
                public static string Joined() => string.Join(", ", "a first argument of some length", "a second one that runs past");
            }
            """);
        project.Write($"{Probes}/ProbeBracedGuard.cs", """
            namespace Shop.Modules.Billing.Domain;

            public static class ProbeBracedGuard
            {
                public static int Positive(int value)
                {
                    if (value < 0)
                    {
                        return -value;
                    }

                    return value;
                }
            }
            """);
        project.Write($"{Probes}/ProbeUnbracedBody.cs", """
            namespace Shop.Modules.Billing.Domain;

            public static class ProbeUnbracedBody
            {
                public static int Sum(int[] values)
                {
                    var sum = 0;
                    foreach (var value in values) sum += value;

                    return sum;
                }
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain($"{Probes}/ProbeExtensions.cs:5: Twice is an extension method with a this parameter", Case.Sensitive, output);
        output.ShouldContain($"{Probes}/ProbeParameters.cs:5: Add declares 2 parameters without each on a line of its own", Case.Sensitive, output);
        output.ShouldContain($"{Probes}/ProbeLongCall.cs:5: the line is 121 characters long and passes 3 arguments on it", Case.Sensitive, output);
        output.ShouldContain($"{Probes}/ProbeBracedGuard.cs:7: a guard keeps braces it does not need. Write it on one line: if (value < 0) return -value;", Case.Sensitive, output);
        output.ShouldContain($"{Probes}/ProbeUnbracedBody.cs:8: the body of this foreach has no braces", Case.Sensitive, output);
        output.ShouldContain("failed: 5", Case.Sensitive, output);
    }
}
