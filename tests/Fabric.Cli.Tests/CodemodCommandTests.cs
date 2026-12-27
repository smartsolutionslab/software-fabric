using System.Text;

namespace Fabric.Cli.Tests;

/// <summary>
/// <c>fabric codemod</c> (ADR-0016 C5, #921): in a project this fabric wrote with <c>union</c> and <c>nullable</c>, the
/// project's own code that still uses the API of <c>typed-outcomes</c> and <c>option</c> is rewritten in the working
/// tree, and nothing else: not what a tool wrote, not what fabric wrote, not what a link leads to outside.
/// </summary>
public sealed class CodemodCommandTests : IDisposable
{
    private const string FindInvoice = "src/Modules/Billing/Billing.Application/FindInvoice.cs";

    private const string Transition = "src/Kernel/ResultTransition.cs";

    private const string Migration = "src/Modules/Billing/Billing.Infrastructure/Migrations/20270101000000_Ours.cs";

    /// <summary>The old API as the transition release keeps it, cut to what this test's code calls.</summary>
    private const string OldApi = """
        namespace Shop.Kernel;

        public static class ResultTransition
        {
            public static TValue Success<TValue>(TValue value)
                where TValue : notnull => value;

            public static TError Failure<TError>(TError error)
                where TError : notnull => error;
        }
        """;

    private const string Old = """
        using static Shop.Kernel.ResultTransition;

        namespace Shop.Modules.Billing.Application;

        public static class FindInvoice
        {
            public static Result<int> Total(Result<int> found)
            {
                if (found.IsFailure) return Failure(found.Error);

                return Success(1);
            }

            public static bool Failed(Result<int> found) => found.IsFailure;
        }
        """;

    private const string New = """
        using static Shop.Kernel.ResultTransition;

        namespace Shop.Modules.Billing.Application;

        public static class FindInvoice
        {
            public static Result<int> Total(Result<int> found)
            {
                if (found is ApiError error) return error;

                return 1;
            }

            public static bool Failed(Result<int> found) => found.IsFailure;
        }
        """;

    private readonly string root = Directory.CreateTempSubdirectory("fabric-codemod-").FullName;

    private readonly string project;

    public CodemodCommandTests() => project = Path.Combine(root, "shop");

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void Rewrites_the_projects_own_code_names_what_it_leaves_and_commits_nothing()
    {
        Generate("union", "nullable");
        Write(Transition, OldApi);
        Write(FindInvoice, Old);
        Write(Migration, Old.Replace("FindInvoice", "Ours", StringComparison.Ordinal));
        Git.Commit(project, "our code, from before the change");

        var run = Codemod();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldStartWith("rewrote 1 file of shop; nothing is committed.\n");
        run.Output.ShouldContain($"  M {FindInvoice}\n");
        run.Output.ShouldContain($"  {FindInvoice}:14: `found.IsFailure` ");
        Read(FindInvoice).ShouldBe(New);
        Git.Run(project, "status", "--porcelain", "--untracked-files=all").ShouldBe($" M {FindInvoice}\n");
    }

    [Fact]
    public void A_static_using_of_one_project_does_not_decide_what_a_name_means_in_another()
    {
        const string contracts = "src/Modules/Billing/Billing.Api/Notes.cs";
        const string notes = "namespace Shop.Modules.Billing.Api;\n\npublic static class Notes\n{\n    public static object Run() => Success(1);\n}\n";
        Generate("union", "nullable");
        Write(Transition, OldApi);
        Write("src/Kernel/Log.cs", "namespace Shop.Kernel;\n\npublic static class Log\n{\n    public static object Success(object value) => value;\n}\n");
        Using("src/Modules/Billing/Billing.Application/Billing.Application.csproj", "Shop.Kernel.ResultTransition");
        Using("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "Shop.Kernel.Log");
        Write(FindInvoice, Old.Replace("using static Shop.Kernel.ResultTransition;\n\n", string.Empty, StringComparison.Ordinal));
        Write(contracts, notes);
        Git.Commit(project, "our code, from before the change");

        var run = Codemod();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldStartWith("rewrote 1 file of shop; nothing is committed.\n");
        Read(contracts).ShouldBe(notes);
        run.Output.ShouldContain($"  {contracts}:5: `Success` ");
    }

    [Fact]
    public void An_assertion_of_the_library_the_project_records_asserts_on_the_case_the_result_holds()
    {
        const string test = "tests/Modules/Billing.Tests/FindInvoiceTests.cs";
        const string old = "namespace Shop.Modules.Billing.Tests;\n\npublic static class FindInvoiceTests\n{\n    public static void Succeeds(Result<int> found)\n    {\n        found.IsSuccess.ShouldBeTrue(\"why\");\n    }\n}\n";
        Generate("union", "nullable");
        Write(Transition, "namespace Shop.Kernel;\n\npublic static class ResultTransition\n{\n    extension<TValue>(Result<TValue> result)\n        where TValue : notnull\n    {\n        public bool IsSuccess => result is not ApiError;\n    }\n}\n");
        Write(test, old);
        Git.Commit(project, "our code, from before the change");

        var run = Codemod();

        run.ExitCode.ShouldBe(0, run.Error);
        Read(test).ShouldBe(old.Replace("found.IsSuccess.ShouldBeTrue(", "found.Value.ShouldBeOfType<int>(", StringComparison.Ordinal));
    }

    [Fact]
    public void A_second_run_rewrites_nothing_and_names_the_same_places()
    {
        Generate("union", "nullable");
        Write(Transition, OldApi);
        Write(FindInvoice, Old);
        Git.Commit(project, "our code, from before the change");
        var first = Codemod();
        Git.Commit(project, "codemod");

        var second = Codemod();

        second.ExitCode.ShouldBe(0, second.Error);
        second.Output.ShouldStartWith("shop has nothing to rewrite.\n");
        second.Output.ShouldContain($"  {FindInvoice}:14: `found.IsFailure` ");
        first.Output.ShouldContain($"  {FindInvoice}:14: `found.IsFailure` ");
        Git.Run(project, "status", "--porcelain", "--untracked-files=all").ShouldBeEmpty();
    }

    [Fact]
    public void Keeps_a_files_byte_order_mark_and_line_endings_and_follows_no_link_out_of_the_project()
    {
        Generate("union", "nullable");
        Write(Transition, OldApi);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Old.Replace("\n", "\r\n", StringComparison.Ordinal))).ToArray();
        Write(FindInvoice, string.Empty);
        File.WriteAllBytes(Path.Combine(project, FindInvoice), bytes);
        var outside = Path.Combine(root, "Outside.cs");
        File.WriteAllText(outside, Old.Replace("FindInvoice", "Outside", StringComparison.Ordinal));
        File.CreateSymbolicLink(Path.Combine(project, "src/Modules/Billing/Billing.Application/Outside.cs"), outside);
        Git.Commit(project, "our code, from before the change");

        var run = Codemod();

        run.ExitCode.ShouldBe(0, run.Error);
        File.ReadAllBytes(Path.Combine(project, FindInvoice))
            .ShouldBe(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(New.Replace("\n", "\r\n", StringComparison.Ordinal))));
        File.ReadAllText(outside).ShouldBe(Old.Replace("FindInvoice", "Outside", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    [InlineData("utf-32")]
    public void What_a_file_in_another_encoding_declares_counts_and_the_file_stays_as_it_is(string encoding)
    {
        const string declares = "src/Modules/Billing/Billing.Application/FindInvoice.Own.cs";
        const string calls = "using static Shop.Kernel.ResultTransition;\n\nnamespace Shop.Modules.Billing.Application;\n\npublic static partial class FindInvoice\n{\n    public static object Run() => Success(1);\n}\n";
        var written = Encoding.GetEncoding(encoding);
        byte[] bytes = [.. written.GetPreamble(), .. written.GetBytes("namespace Shop.Modules.Billing.Application;\n\npublic static partial class FindInvoice\n{\n    private static object Success(int value) => -value;\n}\n")];
        Generate("union", "nullable");
        Write(Transition, OldApi);
        Write(FindInvoice, calls);
        Write(declares, string.Empty);
        File.WriteAllBytes(Path.Combine(project, declares), bytes);
        Git.Commit(project, "our code, from before the change");

        var run = Codemod();

        run.ExitCode.ShouldBe(0, run.Error);
        Read(FindInvoice).ShouldBe(calls);
        File.ReadAllBytes(Path.Combine(project, declares)).ShouldBe(bytes);
    }

    [Theory]
    [InlineData(Transition, OldApi)]
    [InlineData("src/Kernel/Option.cs", "namespace Shop.Kernel;\n\npublic readonly struct Option<T>\n    where T : notnull;\n")]
    public void A_project_that_has_the_old_api_of_results_or_of_absence_and_uses_none_of_it_has_nothing_to_rewrite(
        string path,
        string content)
    {
        Generate("union", "nullable");
        Write(path, content);
        Git.Commit(project, "generate");

        var run = Codemod();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldBe("shop has nothing to rewrite.\n");
    }

    [Fact]
    public void A_project_without_the_old_api_is_refused_since_nothing_tells_what_its_code_means()
    {
        Generate("union", "nullable");
        Write(FindInvoice, """
            namespace Shop.Modules.Billing.Application;

            public static class FindInvoice
            {
                public static Result<string, ApiError> Find(string text) => Success(text);

                public static Option<string> Maybe() => Option<string>.None;
            }
            """);
        Git.Commit(project, "code on the old API, after the upgrade that removed it");

        var run = Codemod();

        run.ExitCode.ShouldBe(1, run.Output);
        run.Output.ShouldBeEmpty();
        run.Error.ShouldContain("shop has neither src/Kernel/ResultTransition.cs nor src/Kernel/Option.cs");
        run.Error.ShouldContain("fabric 0.14.0 removed");
        run.Error.ShouldContain("go back to the commit before the upgrade, run the codemod of fabric 0.13.0 there, then upgrade");
        Git.Run(project, "status", "--porcelain", "--untracked-files=all").ShouldBeEmpty();
    }

    [Fact]
    public void A_project_that_did_not_move_is_refused_with_the_fabric_that_moves_it()
    {
        Generate("typed-outcomes", "option");
        Git.Commit(project, "generate");

        var run = Codemod();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml records neither backend.result-style=union nor backend.absence=nullable");
        run.Error.ShouldContain("fabric 0.13.0 alone changes a project to them");
    }

    [Fact]
    public void Uncommitted_changes_and_another_fabrics_project_are_refused()
    {
        Generate("union", "nullable");
        Git.Commit(project, "generate");
        Write("README.md", Read("README.md") + "Ours.\n");

        Codemod().Error.ShouldContain("has uncommitted changes");

        var generator = Read("fabric.yaml").Split('\n').Single(line => line.StartsWith("generator: ", StringComparison.Ordinal));
        Write("fabric.yaml", Read("fabric.yaml").Replace(generator, "generator: 0.0.1", StringComparison.Ordinal));
        Git.Commit(project, "as if written by fabric 0.0.1");

        var run = Codemod();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml was written by fabric 0.0.1");
        run.Error.ShouldContain("run fabric upgrade first");
        run.Error.ShouldContain("with the codemod of fabric 0.13.0");
    }

    [Fact]
    public void A_project_a_newer_fabric_wrote_is_refused_with_the_version_to_install()
    {
        Generate("union", "nullable");
        var generatorLine = Read("fabric.yaml").Split('\n').Single(line => line.StartsWith("generator: ", StringComparison.Ordinal));
        Write("fabric.yaml", Read("fabric.yaml").Replace(generatorLine, "generator: 99.0.0", StringComparison.Ordinal));
        Git.Commit(project, "as if written by fabric 99.0.0");
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = Codemod();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml was written by fabric 99.0.0, newer than this fabric ");
        run.Error.ShouldContain("; install fabric 99.0.0 or later");
        run.Error.ShouldNotContain("run fabric upgrade first");
        Git.Run(project, "status", "--porcelain", "--untracked-files=all").ShouldBeEmpty();
        Git.Run(project, "rev-parse", "HEAD").ShouldBe(head);
    }

    private void Generate(string resultStyle, string absence)
    {
        var generated = CliRun.Of(
            "new", project, "--profile", "lean-crud", "--set", $"backend.result-style={resultStyle}", "--set", $"backend.absence={absence}", "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);
        generated.ExitCode.ShouldBe(0, generated.Error);
        var added = CliRun.Of("add-module", "billing", "--project", project, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);
        added.ExitCode.ShouldBe(0, added.Error);
        Git.Run(project, "init", "-q");
    }

    private CliRun Codemod() => CliRun.Of("codemod", "--project", project, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    private void Using(string projectFile, string type) =>
        Write(projectFile, Read(projectFile).Replace("</Project>", $"  <ItemGroup>\n    <Using Include=\"{type}\" Static=\"true\" />\n  </ItemGroup>\n</Project>", StringComparison.Ordinal));

    private string Read(string path) => File.ReadAllText(Path.Combine(project, path));

    private void Write(string path, string content)
    {
        var file = Path.Combine(project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }
}
