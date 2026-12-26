namespace Fabric.Cli.Tests;

/// <summary>
/// The upgrade that gives every module its <c>&lt;Module&gt;Caller</c> (ADR-0030 D4). A project that never had one takes
/// it without conflict; where a module already has a type of that name, wherever it is and whatever its shape, the
/// project's stays as it is, fabric's is left out with its test, and the summary says so. The old generator is this
/// build with the real packs minus the caller's files.
/// </summary>
public sealed class ModuleCallerUpgradeTests : IDisposable
{
    private const string OldVersion = "0.13.0";

    private const string Caller = "src/Modules/Billing/Billing.Api/BillingCaller.cs";

    private const string CallerTests = "tests/Modules/Billing.Tests/BillingCallerBindingTests.cs";

    private const string OrdersCaller = "src/Modules/Orders/Orders.Api/OrdersCaller.cs";

    /// <summary>What names the caller's files in the base pack's manifest.</summary>
    private static readonly string[] OfTheCaller = ["templates/Modules/Caller", "NotFromJson", "OnlyTheTokenNamesTheCaller"];

    private const string OwnCaller = """
        using System.Security.Claims;

        namespace Shop.Modules.Billing.Api;

        /// <summary>The project's own: who calls, read by hand.</summary>
        public static class BillingCaller
        {
            public static string? NameOf(ClaimsPrincipal user) => user.FindFirst("name")?.Value;
        }

        """;

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-caller-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public ModuleCallerUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyWithoutTheCaller(Paths.RepositoryPacks, oldPacks);
        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_project_without_a_caller_gets_one_per_module_and_the_summary_says_what_it_is_for()
    {
        Generate("--profile", "saas-standard-react");
        File.Exists(Path.Combine(project, Caller)).ShouldBeFalse();

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        run.Output.ShouldContain($"  A {Caller}");
        run.Output.ShouldContain($"  A {CallerTests}");
        run.Output.ShouldContain($"  A {OrdersCaller}");
        run.Output.ShouldContain("- that the project's endpoints take the caller fabric now writes for every module");
        run.Output.ShouldNotContain("is added: the project's module has a type of that name");
    }

    /// <summary>A static class at the very path, as pharma-training has, and a record inside another file and folder.</summary>
    [Theory]
    [InlineData(Caller, OwnCaller)]
    [InlineData("src/Modules/Billing/Billing.Application/Identity.cs", "namespace Shop.Modules.Billing.Application;\n\npublic sealed record Person(Guid Id);\n\ninternal sealed\n    record\n    BillingCaller(Person Person);\n")]
    public void A_module_with_a_caller_of_its_own_keeps_it_and_fabrics_is_left_out_and_named(string path, string source)
    {
        Generate("--profile", "saas-standard-react");
        Write(path, source);
        Git.Commit(project, "a caller of the project's own");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        File.ReadAllText(Path.Combine(project, path)).ShouldBe(source);
        run.Output.ShouldContain($"- that {Caller} is added: the project's module has a type of that name");
        File.Exists(Path.Combine(project, CallerTests)).ShouldBeFalse();
        Directory.EnumerateFiles(project, "BillingCaller.cs", SearchOption.AllDirectories).Count().ShouldBe(path == Caller ? 1 : 0);
        File.Exists(Path.Combine(project, OrdersCaller)).ShouldBeTrue();
    }

    /// <summary>A name in a comment, a string or another module is no type of this module's.</summary>
    [Fact]
    public void A_mention_of_the_name_that_declares_no_type_in_the_module_leaves_nothing_out()
    {
        Generate("--profile", "saas-standard-react");
        Write("src/Modules/Billing/Billing.Api/Notes.cs", "namespace Shop.Modules.Billing.Api;\n\n// class BillingCaller goes here one day.\ninternal static class Notes\n{\n    public const string Text = \"record BillingCaller\";\n}\n");
        Write("src/Modules/Orders/Orders.Api/BillingCaller.cs", "namespace Shop.Modules.Orders.Api;\n\npublic sealed record BillingCaller(Guid Id);\n");
        Git.Commit(project, "mentions");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain($"  A {Caller}");
        run.Output.ShouldNotContain("is added: the project's module has a type of that name");
    }

    [Fact]
    public void A_project_without_sign_in_gets_no_caller_and_hears_nothing_of_it()
    {
        Generate("--profile", "lean-crud", "--set", "backend.auth=none");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("Caller.cs");
        run.Output.ShouldNotContain("take the caller fabric now writes");
    }

    private void Generate(params string[] choices)
    {
        Run(["new", project, .. choices]);
        Run(["add-module", "billing", "--project", project]);
        Run(["add-module", "orders", "--project", project]);
        Git.Run(project, "init", "-q");
        Git.Commit(project, $"generate with fabric {OldVersion}");
    }

    private void Write(string path, string source)
    {
        var file = Path.Combine(project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, source);
    }

    private CliRun Upgrade() =>
        CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    private void Run(string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(oldFabric, root, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private static void CopyWithoutTheCaller(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            if (Path.GetFileName(file) != "pack.yaml")
            {
                File.Copy(file, copy);
                continue;
            }

            File.WriteAllLines(copy, File.ReadAllLines(file).Where(line => !OfTheCaller.Any(line.Contains)));
        }
    }
}
