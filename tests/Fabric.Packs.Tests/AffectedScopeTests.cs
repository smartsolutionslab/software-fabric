using System.Text.Json;

namespace Fabric.Packs.Tests;

/// <summary>
/// The scope table of a generated project's <c>.github/scripts/affected.sh</c> (#980), run on real git repositories of
/// rendered projects with two modules, Billing and Shipping, checked out as CI checks out a pull request. What must hold
/// above all: a change never leaves out a job that would have failed, so anything the table does not know, and a diff
/// the script cannot read, is a full run or a failure, never a smaller one.
/// </summary>
public sealed class AffectedScopeTests(ScopedProjects projects) : IClassFixture<ScopedProjects>
{
    private const string Monolith = "saas-standard-react";
    private const string Vue = "saas-standard-vue";
    private const string Services = "saas-services-vue";
    private const string Remotes = "industrial-event-driven-mfe";

    /// <summary>Every module, both flags and the end-to-end tests: what a shared or an unknown path selects.</summary>
    private const string Full = "full backend web e2e Billing Shipping";

    /// <summary>A document of the project's own, which no generated file names.</summary>
    private const string Guide = "docs/billing-guide.md";

    private static readonly string[] Keys = ["scope", "backend", "web", "e2e", "modules", "integration-classes", "e2e-specs", "doc-tests"];

    private static readonly string[] Flags = ["backend", "web", "e2e"];

    /// <summary>One changed path, and the scope, flags and modules it selects.</summary>
    public static TheoryData<string, string, string> Paths => new()
    {
        { Monolith, "src/Modules/Billing/Billing.Domain/Invoice.cs", "partial backend e2e Billing" },
        { Vue, "src/Modules/Billing/Billing.Domain/Invoice.cs", "partial backend e2e Billing" },
        { Services, "src/Modules/Shipping/Shipping.Api/Endpoints/Ship.cs", "partial backend e2e Shipping" },
        { Services, "src/Services/Billing/Host/Program.cs", "partial backend e2e Billing" },
        { Remotes, "src/Modules/Shipping/Shipping.Domain/Shipment.cs", "partial backend e2e Shipping" },
        { Monolith, "tests/Modules/Billing.Tests/InvoiceTests.cs", "partial backend Billing" },
        { Monolith, "tests/Integration.Tests/BillingInvoicesTests.cs", "partial backend" },
        { Monolith, "web/app/src/modules/billing/InvoicesPage.tsx", "partial web e2e Billing" },
        { Vue, "web/app/src/modules/shipping/ShipmentsPage.vue", "partial web e2e Shipping" },
        { Vue, "web/app/e2e/invoices.spec.ts", "partial web e2e" },
        { Vue, "web/app/src/App.vue", "partial web e2e" },
        { Monolith, "web/pnpm-lock.yaml", "partial web e2e" },
        { Remotes, "web/modules/billing/src/BillingPage.tsx", "partial web e2e" },
        { Monolith, "web/app/openapi.json", "partial backend web" },
        { Vue, "web/app/openapi.json", "partial backend web" },
        { Monolith, "README.md", "none" },
        { Services, "README.md", "none" },
        { Remotes, "AGENTS.md", "none" },
        { Vue, Guide, "none" },
        { Monolith, "src/Kernel/Page.cs", Full },
        { Services, "src/Edge/Program.cs", Full },
        { Monolith, "src/Contracts/Billing/InvoicePaidV1.cs", Full },
        { Remotes, "src/AppHost/AppHost.cs", Full },
        { Monolith, "src/Modules/Directory.Build.props", Full },
        { Services, "src/Services/Tax/Host/Program.cs", Full },
        { Monolith, "tests/Modules/Tax.Tests/TaxTests.cs", Full },
        { Monolith, "tests/Architecture.Tests/Rules/Own.cs", Full },
        { Monolith, "tests/Integration.Tests/Helper.cs", Full },
        { Monolith, "tests/Integration.Tests/Billing/InvoicesTests.cs", Full },
        { Monolith, "Directory.Packages.props", Full },
        { Monolith, "global.json", Full },
        { Monolith, "fabric.yaml", Full },
        { Monolith, ".editorconfig", Full },
        { Monolith, ".github/workflows/ci.yml", Full },
        { Monolith, ".github/scripts/format.sh", Full },
        { Monolith, "docs/owners.yml", Full },
        { Monolith, "tools/unknown.sh", Full },
        { Monolith, "notes.txt", Full },
    };

    [Theory]
    [MemberData(nameof(Paths))]
    public void A_changed_path_selects_what_its_row_of_the_table_says(string profile, string path, string expected)
    {
        using var project = projects.Of(profile).PullRequest(project => project.Change(path));

        var run = project.Affected("HEAD^1");

        run.ExitCode.ShouldBe(0, run.ToString());
        Selected(run).ShouldBe(expected, run.ToString());
        run.Error.ShouldContain($"affected.sh: {path}: ", Case.Sensitive, run.ToString());
    }

    [Fact]
    public void It_prints_the_eight_keys_once_each_in_a_fixed_order()
    {
        using var project = projects.Of(Monolith).PullRequest(project => project.Change("src/Modules/Billing/Billing.Domain/Invoice.cs"));

        project.Affected("HEAD^1").Output.ShouldBe(
            """
            scope=partial
            backend=true
            web=false
            e2e=true
            modules=["Billing"]
            integration-classes=[]
            e2e-specs=[]
            doc-tests=[]

            """);
    }

    [Fact]
    public void The_scope_of_several_paths_is_the_union_of_theirs_and_one_full_path_makes_it_full()
    {
        string[] scoped = ["src/Modules/Shipping/Shipping.Domain/A.cs", "web/app/src/modules/billing/A.tsx", "tests/Integration.Tests/ShipTests.cs"];
        using var union = projects.Of(Monolith).PullRequest(project => project.Change(scoped));
        using var full = projects.Of(Monolith).PullRequest(project => project.Change([.. scoped, "src/Kernel/Page.cs"]));

        var unionRun = union.Affected("HEAD^1");
        Selected(unionRun).ShouldBe("partial backend web e2e Billing Shipping", unionRun.ToString());
        unionRun["integration-classes"].ShouldBe("""["ShipTests"]""");
        var fullRun = full.Affected("HEAD^1");
        Selected(fullRun).ShouldBe(Full, fullRun.ToString());
        fullRun["integration-classes"].ShouldBe("[]");
    }

    /// <summary>The spec a change touches, or every one: those in folders and the screenshot specs too.</summary>
    [Fact]
    public void A_spec_selects_itself_and_a_change_of_the_whole_web_app_selects_every_spec()
    {
        using var one = projects.Of(Remotes).PullRequest(project => project.Change("web/app/e2e/invoices.spec.ts"));
        using var every = projects.Of(Remotes).PullRequest(
            project => project.Change("web/app/index.html"),
            onMain: project => project.Change("web/app/e2e/page.screenshot.ts", "web/app/e2e/sign-in-helper.ts"));

        one.Affected("HEAD^1")["e2e-specs"].ShouldBe("""["web/app/e2e/invoices.spec.ts"]""");
        var specs = List(every.Affected("HEAD^1"), "e2e-specs");
        specs.ShouldBe(
            Directory.EnumerateFiles(Path.Combine(every.Root, "web", "app", "e2e"), "*.ts", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(every.Root, path).Replace('\\', '/'))
                .Where(path => path.EndsWith(".spec.ts", StringComparison.Ordinal) || path.EndsWith(".screenshot.ts", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal));
        specs.ShouldContain("web/app/e2e/remotes/billing.spec.ts");
    }

    /// <summary>
    /// A test that reads a changed file runs, wherever the file is and however the test finds it: by its name between
    /// quotes, at the end of a path, or by a pattern (as NoSecretInSettings finds every appsettings file).
    /// </summary>
    [Theory]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "var guide = Path.Combine(root, \"docs\", \"billing-guide.md\");", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "foreach (var file in Directory.EnumerateFiles(docs, \"*.md\"))", "partial backend")]
    [InlineData(Guide, "tests/Own.Tests/Own.Tests.csproj", "<None Include=\"..\\..\\docs\\billing-guide.md\" />", "partial backend")]
    [InlineData(Guide, "web/app/src/guide.test.tsx", "readFileSync('../../docs/billing-guide.md', 'utf8');", "partial web")]
    [InlineData(Guide, "web/app/e2e/guide.spec.ts", "readFileSync(`../../docs/billing-guide.md`, 'utf8');", "partial e2e")]
    [InlineData("web/Dockerfile", "tests/Architecture.Tests/Rules/Own.cs", "Path.Combine(root, \"web\", \"Dockerfile\")", "partial backend web e2e")]
    [InlineData("web/.dockerignore", "tests/Integration.Tests/OwnTests.cs", "\"web/.dockerignore\"", "partial backend web e2e")]
    [InlineData("web/app/openapi.json", "web/app/e2e/contract.spec.ts", "'openapi.json'", "partial backend web e2e")]
    [InlineData("src/Modules/Billing/Billing.Domain/rates.json", "web/app/src/rates.test.tsx", "'../../../src/Modules/Billing/Billing.Domain/rates.json'", "partial backend web e2e Billing")]
    [InlineData("tests/Integration.Tests/RatesTests.cs", "web/app/e2e/rates.spec.ts", "'../../../tests/Integration.Tests/RatesTests.cs'", "partial backend e2e")]
    [InlineData("web/app/src/modules/billing/rates.json", "tests/Modules/Billing.Tests/RatesTests.cs", "\"rates.json\"", "partial backend web e2e Billing")]
    [InlineData("web/app/e2e/rates.spec.ts", "tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(e2e, \"*.spec.ts\")", "partial backend web e2e")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(Path.Combine(root, \"docs\")).Where(path => path.EndsWith(\".md\"))", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "Directory.GetFiles(Path.Combine(root, \"docs\"))", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(root).Where(path => path.EndsWith(\".md\"))", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(root, \"*\", SearchOption.AllDirectories)", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(\n    root,\n    \"*\",\n    SearchOption.AllDirectories)", "partial backend")]
    [InlineData("docs/adr/0001-first.md", "tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(Path.Combine(docs, \"adr\"))", "partial backend")]
    [InlineData(Guide, "web/app/src/guide.test.ts", "readdirSync('../../docs');", "partial web")]
    [InlineData(Guide, "web/app/src/guide.test.ts", "readdirSync('../../docs/').filter((name) => /\\.md$/.test(name));", "partial web")]
    [InlineData(Guide, "web/app/src/guide.test.ts", "import.meta.glob('../../../docs/**/*.{md,mdx}');", "partial web")]
    [InlineData(Guide, "web/app/src/guide.test.ts", "import.meta.glob('../../../docs/**');", "partial web")]
    [InlineData(Guide, "web/app/src/guide.test.ts", "// it's all there\nconst it = 'x'; read('billing-guide.md');", "partial web")]
    [InlineData(Guide, "tests/Own.Tests/Own.Tests.csproj", "<None Include=\"$(Docs)billing-guide.md\" />", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "var guide = $\"{docs}billing-guide.md\";", "partial backend")]
    [InlineData(Guide, "tests/Architecture.Tests/Rules/Own.cs", "var names = $\"{(docs ?? root)}*.md\";", "partial backend")]
    [InlineData(Guide, "web/app/src/guide.test.ts", "readFileSync(`${docs}billing-guide.md`, 'utf8');", "partial web")]
    [InlineData("src/Modules/Billing/codes.json", "web/app/src/codes.ts", "import codes from '../../../src/Modules/Billing/codes.json';", "partial backend web e2e Billing")]
    [InlineData("tests/Modules/Billing.Tests/codes.json", "web/app/src/codes.ts", "import codes from '../../../tests/Modules/Billing.Tests/codes.json';", "partial backend web e2e Billing")]
    [InlineData("web/app/src/assets/logo.svg", "src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\web\\app\\src\\assets\\*.svg\" />", "partial backend web e2e Billing")]
    [InlineData("web/app/src/modules/billing/codes.json", "src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"a.json;../../../../web/app/src/modules/billing/codes.json\" />", "partial backend web e2e Billing")]
    [InlineData("web/app/e2e/rates.spec.ts", "src/Kernel/Own.cs", "\"web/app/e2e/rates.spec.ts\"", "full backend web e2e Billing Shipping")]
    [InlineData("web/app/src/modules/shipping/codes.json", "src/Modules/Billing/Billing.Api/Codes.cs", "\"../web/app/src/modules/shipping/codes.json\"", "partial backend web e2e Billing Shipping")]
    [InlineData("web/app/src/modules/shipping/codes.json", "src/Services/Billing/Host/Codes.cs", "\"../web/app/src/modules/shipping/codes.json\"", "partial backend web e2e Billing Shipping")]
    [InlineData("web/app/src/modules/shipping/codes.json", "src/Host/Codes.cs", "\"../web/app/src/modules/shipping/codes.json\"", "full backend web e2e Billing Shipping")]
    public void A_file_another_job_s_tests_read_runs_them_too(string path, string reader, string source, string expected)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change(path),
            onMain: project => project.Write(reader, source + "\n"));

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe(expected, run.ToString());
        List(run, "doc-tests").Contains(reader).ShouldBe(IsATest(reader), run.ToString());
    }

    [Theory]
    [InlineData("web/app/public/appsettings.json", "partial backend web e2e")]
    [InlineData("web/app/src/modules/billing/appsettings.json", "partial backend web e2e Billing")]
    public void A_settings_file_of_the_web_app_runs_the_generated_rule_that_reads_every_one(string path, string expected)
    {
        using var project = projects.Of(Monolith).PullRequest(project => project.Change(path));

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe(expected, run.ToString());
        List(run, "doc-tests").ShouldContain("tests/Architecture.Tests/Rules/NoSecretInSettings.cs", run.ToString());
    }

    /// <summary>The name is matched as it is written, not as a regular expression, and a mention is no read.</summary>
    [Theory]
    [InlineData("var guide = \"billing-guideXmd\";")]
    [InlineData("// Says what docs/billing-guide.md says.")]
    [InlineData("var guide = \"my-billing-guide.md\";")]
    [InlineData("const text = `Wrote ${images.map(({ size, data }) => `${size}`)} [and ^ (more){,`;")]
    public void A_test_that_reads_another_file_or_only_mentions_this_one_is_not_run(string source)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change(Guide),
            onMain: project => project.Write("tests/Architecture.Tests/Rules/Own.cs", source + "\n"));

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe("none", run.ToString());
    }

    /// <summary>
    /// #1103: a piece of three stars or more is no pattern, an apostrophe or the quote of another string ends no name, and
    /// <c>Path.GetFileName</c> lists no files.
    /// </summary>
    [Theory]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "!pattern.Contains(\"***\", StringComparison.Ordinal)")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "!pattern.Contains(\"****\", StringComparison.Ordinal)")]
    [InlineData("web/app/src/i18n/own.ts", "// German follows docs/billing-guide.md's glossary, where it's written.")]
    [InlineData("web/app/src/i18n/own.ts", "const hint = \"The docs/billing-guide.md' is meant.\";")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "Path.GetFileName(path) == name || path == \"*\"")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "Path.GetFileNameWithoutExtension(path) == name || path == \"*\"")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var names = paths.Select(Path.GetFileName);\nvar comment = new Regex(@\"\\\\\\*\\\\\\*/|\\\\\\*\\\\\\*|\\\\\\*\");")]
    public void A_source_that_does_not_read_the_file_is_no_reader(string file, string source)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change(Guide),
            onMain: project => project.Write(file, source + "\n"));

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe("none", run.ToString());
    }

    /// <summary>Strings that hold another kind of quote, that an earlier line opened, or that a listing's other calls stand before.</summary>
    [Theory]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var guide = \"\"\"\n    docs/billing-guide.md\"\"\";")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var names = \"\"\"\n    it's in 'docs/billing-guide.md\"\"\";")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var command = @\"cat \"\"docs/billing-guide.md\"\" now\";")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var command = \"cat 'docs/billing-guide.md' now\";")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var command = @\"echo \"\"it's\"\"; cat 'docs/billing-guide.md'\";")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "var quote = '\"'; var guide = \"docs/billing-guide.md\";")]
    [InlineData("web/app/src/guide.test.ts", "const command = `\n  it's docs/billing-guide.md`; run(command, 'now');")]
    [InlineData("web/app/src/guide.test.ts", "const command = `cat ${file('docs/billing-guide.md')}`;")]
    [InlineData("web/app/src/guide.test.ts", "const it = 'the \"guide\" of \\'it\\'';read('docs/billing-guide.md');")]
    [InlineData("tests/own.sh", "cat 'first.md\n  docs/billing-guide.md'")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "Directory.GetFiles(root, \"*\")")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "Directory.GetFileSystemEntries(root, \"*\")")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "Directory.EnumerateFiles(\n    Path.GetDirectoryName(Path.GetFileName(path)),\n    \"*\")")]
    [InlineData("tests/Architecture.Tests/Rules/Own.cs", "GetFileNames(root, \"*\")")]
    public void A_name_in_nested_or_unfinished_quotes_and_a_listing_around_other_calls_still_make_a_reader(string file, string source)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change(Guide),
            onMain: project => project.Write(file, source + "\n"));

        var run = project.Affected("HEAD^1");

        List(run, "doc-tests").ShouldBe([file], run.ToString());
    }

    /// <summary>A document in what is built can break any job, so it is no longer only a document.</summary>
    [Theory]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"../../../../docs/billing-guide.md\" />")]
    [InlineData("web/app/src/pages/Guide.tsx", "import guide from '../../../../docs/billing-guide.md?raw';")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\docs\\*.md\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\docs\\**\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\docs\\billing-guide.md;terms.txt\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Guides.cs", "var guides = Directory.GetFiles(Path.Combine(root, \"docs\"));")]
    [InlineData("web/app/src/pages/Guide.tsx", "const guides = import.meta.glob('../../../../docs/*.md', { query: '?raw' });")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"$(Docs)billing-guide.md\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"$(Root)docs\\**\\*\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\docs\\**\\*.*\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\docs\\*.*\" />")]
    [InlineData("web/app/vite.config.ts", "const guide = `${root}billing-guide.md`;")]
    public void A_document_the_code_names_makes_the_run_full(string file, string source)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change(Guide),
            onMain: project => project.Write(file, source + "\n"));

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe(Full, run.ToString());
    }

    [Theory]
    [InlineData("src/Modules/Billing/Billing.Api/Billing.Api.csproj", "<EmbeddedResource Include=\"..\\..\\..\\..\\docs\\help\\*.*\" />")]
    [InlineData("src/Modules/Billing/Billing.Api/Guides.cs", "var guides = Directory.GetFiles(\"../../../../docs/help\");")]
    [InlineData("web/app/vite.config.ts", "cpSync('../../docs/help', 'public/help', { recursive: true });")]
    [InlineData("web/app/vite.config.ts", "cpSync(`${root}docs/help`, 'public/help', { recursive: true });")]
    public void A_document_in_a_folder_of_docs_the_code_names_makes_the_run_full(string file, string source)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change("docs/help/pay.md"),
            onMain: project => project.Write(file, source + "\n"));
        using var elsewhere = projects.Of(Monolith).PullRequest(
            project => project.Change(Guide),
            onMain: project => project.Write(file, source.Replace("*.*", "*.txt", StringComparison.Ordinal) + "\n"));

        var run = project.Affected("HEAD^1");
        Selected(run).ShouldBe(Full, run.ToString());
        var otherRun = elsewhere.Affected("HEAD^1");
        Selected(otherRun).ShouldBe("none", otherRun.ToString());
    }

    [Theory]
    [InlineData("web/app/public/guide.md", "../../../docs/billing-guide.md")]
    [InlineData("src/Modules/Billing/Billing.Api/docs", "../../../../docs")]
    [InlineData("web/app/root", "../..")]
    [InlineData("web/app/root", "../../")]
    [InlineData("root", ".")]
    public void A_document_behind_a_symbolic_link_makes_the_run_full(string link, string target)
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change(Guide),
            onMain: project =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(project.Root, link))!);
                File.CreateSymbolicLink(Path.Combine(project.Root, link), target);
            });

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe(Full, run.ToString());
    }

    /// <summary>A repository that ignores its submodules in <c>git diff</c> still builds another one.</summary>
    [Fact]
    public void A_submodule_moved_to_another_commit_makes_the_run_full_though_git_is_told_to_ignore_it()
    {
        static void Point(ScopedProject project, char commit) =>
            project.Git("update-index", "--add", "--cacheinfo", $"160000,{new string(commit, 40)},vendor/lib");
        using var project = projects.Of(Monolith).PullRequest(
            project =>
            {
                project.Change(Guide);
                Point(project, 'b');
            },
            onMain: project =>
            {
                project.Write(".gitmodules", "[submodule \"lib\"]\n\tpath = vendor/lib\n\turl = ../lib\n\tignore = all\n");
                Directory.CreateDirectory(Path.Combine(project.Root, "vendor", "lib"));
                Point(project, 'a');
            });

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe(Full, run.ToString());
    }

    [Fact]
    public void A_rename_counts_at_both_ends_and_a_deleted_test_runs_its_job_without_being_listed()
    {
        using var moved = projects.Of(Monolith).PullRequest(project => project.Git("mv", "src/Kernel/Page.cs", "src/Modules/Billing/Billing.Domain/Page.cs"));
        using var deleted = projects.Of(Monolith).PullRequest(
            project => project.Git("rm", "--quiet", "web/app/e2e/old.spec.ts", "tests/Integration.Tests/OldTests.cs"),
            onMain: project => project.Change("web/app/e2e/old.spec.ts", "tests/Integration.Tests/OldTests.cs"));

        var movedRun = moved.Affected("HEAD^1");
        Selected(movedRun).ShouldBe(Full, movedRun.ToString());
        var deletedRun = deleted.Affected("HEAD^1");
        Selected(deletedRun).ShouldBe("partial backend web e2e", deletedRun.ToString());
        deletedRun["integration-classes"].ShouldBe("[]");
        deletedRun["e2e-specs"].ShouldBe("[]");
    }

    [Fact]
    public void A_module_that_is_gone_makes_the_run_full_and_a_new_one_is_known_without_being_listed_anywhere()
    {
        using var gone = projects.Of(Monolith).PullRequest(project => project.Git("rm", "-r", "--quiet", "src/Modules/Shipping"));
        using var added = projects.Of(Monolith).PullRequest(project => project.Change("src/Modules/CourseCatalog/A.cs", "web/app/src/modules/course-catalog/A.tsx"));

        var goneRun = gone.Affected("HEAD^1");
        Selected(goneRun).ShouldBe("full backend web e2e Billing", goneRun.ToString());
        var addedRun = added.Affected("HEAD^1");
        Selected(addedRun).ShouldBe("partial backend web e2e CourseCatalog", addedRun.ToString());
    }

    [Fact]
    public void What_the_base_branch_gained_meanwhile_is_not_the_pull_request_s_change()
    {
        using var project = projects.Of(Monolith).PullRequest(
            project => project.Change("src/Modules/Billing/Billing.Domain/Invoice.cs"),
            meanwhile: project => project.Change("src/Kernel/Page.cs"));

        var run = project.Affected("HEAD^1");

        Selected(run).ShouldBe("partial backend e2e Billing", run.ToString());
    }

    /// <summary>A line that starts with <c>::</c> in a job's log is a command to the runner, <c>::add-mask::true</c> one that drops outputs.</summary>
    [Theory]
    [InlineData("docs/a\n::add-mask::true\n.md")]
    [InlineData("docs/a\r::stop-commands::x.md")]
    [InlineData("src/Modules/Billing/\u001b[2J.cs")]
    [InlineData("web/app/src/modules/billing/a\tb.tsx")]
    public void A_path_with_a_control_character_makes_the_run_full_and_never_reaches_the_log_raw(string path)
    {
        using var project = projects.Of(Monolith).PullRequest(project => project.Change(path));

        var run = project.Affected("HEAD^1");

        run.ExitCode.ShouldBe(0, run.ToString());
        Selected(run).ShouldBe(Full, run.ToString());
        (run.Output + run.Error).Where(character => char.IsControl(character) && character != '\n').ShouldBeEmpty(run.ToString());
        run.Error.Split('\n').ShouldAllBe(line => line.Length == 0 || line.StartsWith("affected.sh: ", StringComparison.Ordinal), run.ToString());
    }

    /// <summary>The search for readers splits at these characters, so it never finds a name that holds one.</summary>
    [Theory]
    [InlineData("docs/a\"b.md")]
    [InlineData("docs/it's.md")]
    [InlineData("docs/a`b.md")]
    [InlineData("docs/a\\b.md")]
    [InlineData("docs/why?.md")]
    [InlineData("docs/c#.md")]
    [InlineData("web/app/src/modules/billing/a;b.json")]
    public void A_path_with_a_character_the_search_splits_at_makes_the_run_full(string path)
    {
        using var project = projects.Of(Monolith).PullRequest(project => project.Change(path));

        var run = project.Affected("HEAD^1");

        run.ExitCode.ShouldBe(0, run.ToString());
        Selected(run).ShouldBe(Full, run.ToString());
    }

    [Theory]
    [InlineData("docs/a guide.md", "none")]
    [InlineData("docs/[a]*(b)+.md", "none")]
    [InlineData("docs/Lösung.md", "none")]
    [InlineData("-Dname.md", "none")]
    [InlineData("web/app/src/$(id).ts", "partial web e2e")]
    public void An_unusual_name_is_read_as_the_name_it_is(string path, string expected)
    {
        using var project = projects.Of(Monolith).PullRequest(project => project.Change(path));

        var run = project.Affected("HEAD^1");

        run.ExitCode.ShouldBe(0, run.ToString());
        Selected(run).ShouldBe(expected, run.ToString());
    }

    [Fact]
    public void A_pull_request_without_a_change_and_full_select_everything()
    {
        using var project = projects.Of(Services).PullRequest(_ => { });

        foreach (var argument in new[] { "HEAD^1", "--full" })
        {
            var run = project.Affected(argument);
            run.ExitCode.ShouldBe(0, run.ToString());
            Selected(run).ShouldBe(Full, run.ToString());
        }
    }

    /// <summary>A scope that cannot be computed is no scope: nothing on stdout, which the changes job answers with a full run.</summary>
    [Fact]
    public void Without_a_base_it_can_read_it_fails_and_prints_no_scope()
    {
        using var project = projects.Of(Monolith).PullRequest(project => project.Change(Guide));

        var noCommit = project.Affected("no-such-ref");
        noCommit.ExitCode.ShouldBe(1, noCommit.ToString());
        noCommit.Output.ShouldBeEmpty();
        noCommit.Error.ShouldContain("no-such-ref is not a commit here");
        foreach (string[] arguments in new string[][] { [], ["--fast"], [""], ["HEAD^1", "HEAD"] })
        {
            var run = project.Affected(arguments);
            run.ExitCode.ShouldBe(2, run.ToString());
            run.Output.ShouldBeEmpty();
            run.Error.ShouldContain("Usage: bash .github/scripts/affected.sh <base-ref>");
        }
    }

    private static bool IsATest(string path) =>
        path.StartsWith("tests/", StringComparison.Ordinal) || path.StartsWith("web/app/e2e/", StringComparison.Ordinal) || path.Contains(".test.", StringComparison.Ordinal);

    /// <summary>A scope, the flags it sets and the modules it names, in that order.</summary>
    private static string Selected(ScopeRun run)
    {
        run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('=')[0]).ShouldBe(Keys, run.ToString());
        var flags = Flags.Where(flag => run[flag] switch
        {
            "true" => true,
            "false" => false,
            var other => throw new InvalidOperationException($"{flag}={other}"),
        });
        return string.Join(' ', [run["scope"], .. flags, .. List(run, "modules")]);
    }

    private static string[] List(ScopeRun run, string key) => JsonSerializer.Deserialize<string[]>(run[key])!;
}
