namespace Fabric.Packs.Tests;

/// <summary>
/// A fake the project writes into <c>tests/Fakes</c> itself is part of the fakes library (#926): with each test framework,
/// a module's tests and <c>tests/Fakes.Tests</c> use it beside the packs' fakes, build, and pass.
/// </summary>
public sealed class FakesLibraryBuildTests
{
    /// <summary>The project's own fake, a stand-in for an exchange-rate service, built on the packs' loopback server.</summary>
    private const string FixedRates = """
        using Microsoft.AspNetCore.Http;

        namespace Shop.Tests.Fakes;

        /// <summary>An exchange-rate service that always quotes the same rate.</summary>
        public static class FixedRates
        {
            public const string Rate = "1.25";

            public static Task<LoopbackHttpServer> StartAsync(CancellationToken cancellationToken) =>
                LoopbackHttpServer.StartAsync(
                    context => context.Response.WriteAsync(
                        Rate,
                        cancellationToken),
                    cancellationToken);
        }
        """;

    /// <summary>A fake of the project's own that it keeps internal to its tests, as it could while each test project compiled it.</summary>
    private const string RecordingAudit = """
        namespace Shop.Tests.Fakes;

        /// <summary>An audit log that keeps what it is given.</summary>
        internal sealed class RecordingAudit
        {
            private readonly List<string> entries = [];

            public IReadOnlyList<string> Entries => entries;

            public void Record(string entry) => entries.Add(entry);
        }
        """;

    /// <summary>A module's test using the project's internal fake.</summary>
    private const string RecordingAuditTest = """
        using Shop.Tests.Fakes;

        namespace Shop.Modules.Billing.Tests;

        public class RecordingAuditTests
        {
            [Fact]
            public void A_modules_test_uses_an_internal_fake_of_the_projects_own()
            {
                var audit = new RecordingAudit();

                audit.Record("invoice issued");

                audit.Entries.Single().ShouldBe("invoice issued");
            }
        }
        """;

    /// <summary>
    /// A test project of the project's own that compiles the fakes' folder, as module tests did before the library, and
    /// does not reference it.
    /// </summary>
    private const string OwnTestsProject = """
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <RootNamespace>Shop.Own.Tests</RootNamespace>
          </PropertyGroup>

          <ItemGroup>
            <FrameworkReference Include="Microsoft.AspNetCore.App" />
            <ProjectReference Include="../../src/BuildingBlocks/BuildingBlocks.csproj" />
            <Compile Include="../Fakes/*.cs" Link="Fakes/%(Filename)%(Extension)" />
          </ItemGroup>

        </Project>
        """;

    public static TheoryData<string> Frameworks { get; } = ["xunit", "nunit", "tunit"];

    [Theory]
    [MemberData(nameof(Frameworks))]
    public void A_fake_the_project_adds_to_tests_fakes_reaches_every_project_that_references_the_library(string framework)
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.email=smtp", $"backend.test.framework={framework}");
        project.AddModule("billing");
        project.Write("tests/Fakes/FixedRates.cs", FixedRates);
        project.Write("tests/Modules/Billing.Tests/FixedRatesTests.cs", ModuleTest(framework));
        project.Write("tests/Fakes.Tests/FixedRatesTests.cs", FakesTest(framework));
        project.Build();

        foreach (var tests in new[] { "tests/Modules/Billing.Tests/Billing.Tests.csproj", "tests/Fakes.Tests/Fakes.Tests.csproj" })
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
            output.ShouldNotContain("succeeded: 0");
        }
    }

    [Fact]
    public void An_internal_fake_the_project_adds_to_tests_fakes_reaches_a_modules_tests()
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.email=smtp", "backend.test.framework=xunit");
        project.AddModule("billing");
        project.Write("tests/Fakes/RecordingAudit.cs", RecordingAudit);
        project.Write("tests/Modules/Billing.Tests/RecordingAuditTests.cs", RecordingAuditTest);
        project.Build("tests/Modules/Billing.Tests");

        ShouldPass(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj");
    }

    [Theory]
    [MemberData(nameof(Frameworks))]
    public void A_fake_in_tests_fakes_uses_the_test_frameworks_types_through_its_implicit_using(string framework)
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.email=smtp", $"backend.test.framework={framework}");
        project.AddModule("billing");
        project.Write("tests/Fakes/TestLog.cs", RunnerFake(framework));
        project.Write("tests/Modules/Billing.Tests/TestLogTests.cs", RunnerFakeTest(framework));
        project.Build("tests/Modules/Billing.Tests");

        ShouldPass(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj");
    }

    [Fact]
    public void A_test_project_that_references_the_library_and_still_compiles_a_fake_of_it_builds()
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.email=smtp", "backend.test.framework=xunit");
        project.AddModule("billing");
        project.Write("tests/Fakes/FixedRates.cs", FixedRates);
        project.Write("tests/Modules/Billing.Tests/FixedRatesTests.cs", ModuleTest("xunit"));
        project.Write("tests/Fakes.Tests/FixedRatesTests.cs", FakesTest("xunit"));
        AddCompile(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj", "../../Fakes/FixedRates.cs");
        AddCompile(project, "tests/Fakes.Tests/Fakes.Tests.csproj", "../Fakes/LoopbackHttpServer.cs");
        project.Build();

        ShouldPass(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj");
        ShouldPass(project, "tests/Fakes.Tests/Fakes.Tests.csproj");
    }

    [Fact]
    public void A_test_project_of_the_projects_own_that_compiles_the_fakes_folder_without_the_library_builds()
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.email=smtp", "backend.test.framework=xunit");
        project.Write("tests/Fakes/FixedRates.cs", FixedRates);
        project.Write("tests/Own.Tests/Own.Tests.csproj", OwnTestsProject);
        project.Write("tests/Own.Tests/FixedRatesTests.cs", FakesTest("xunit").Replace("namespace Shop.Fakes.Tests;", "namespace Shop.Own.Tests;", StringComparison.Ordinal));
        project.Build("tests/Own.Tests");

        ShouldPass(project, "tests/Own.Tests/Own.Tests.csproj");
    }

    [Theory]
    [MemberData(nameof(Frameworks))]
    public void A_modules_tests_build_with_the_awesome_assertions_extensions_beside_the_fakes_library(string framework)
    {
        using var project = new GeneratedProject(
            "saas-standard-react",
            "backend.email=smtp",
            $"backend.test.framework={framework}",
            "backend.test.assertions=awesome-assertions");
        project.AddModule("billing");
        project.Build("tests/Modules/Billing.Tests");

        ShouldPass(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj");
    }

    /// <summary>A module's test using the project's own fake and the e-mail pack's.</summary>
    private static string ModuleTest(string framework) => $$"""
        using Shop.BuildingBlocks.Email;
        using Shop.Tests.Fakes;

        namespace Shop.Modules.Billing.Tests;

        public class FixedRatesTests
        {
            {{Attribute(framework)}}
            public async Task A_modules_test_uses_the_projects_own_fake_beside_the_packs_fakes()
            {
                var cancellationToken = {{CancellationToken(framework)}};
                await using var rates = await FixedRates.StartAsync(cancellationToken);
                using var client = new HttpClient();
                var email = new FakeEmailSender();

                var rate = await client.GetStringAsync(rates.Address, cancellationToken);
                await email.SendAsync(
                    new EmailMessage(
                        "finance@example.com",
                        "Rate",
                        rate),
                    cancellationToken);

                rate.ShouldBe(FixedRates.Rate);
                email.Sent.Single().Body.ShouldBe(FixedRates.Rate);
            }
        }
        """;

    /// <summary>A test of the project's own fake beside the loopback server's tests.</summary>
    private static string FakesTest(string framework) => $$"""
        using Shop.Tests.Fakes;

        namespace Shop.Fakes.Tests;

        public class FixedRatesTests
        {
            {{Attribute(framework)}}
            public async Task The_projects_own_fake_quotes_its_rate()
            {
                var cancellationToken = {{CancellationToken(framework)}};
                await using var rates = await FixedRates.StartAsync(cancellationToken);
                using var client = new HttpClient();

                (await client.GetStringAsync(rates.Address, cancellationToken)).ShouldBe(FixedRates.Rate);
            }
        }
        """;

    private static string Attribute(string framework) => framework == "xunit" ? "[Fact]" : "[Test]";

    private static string CancellationToken(string framework) => framework switch
    {
        "xunit" => "TestContext.Current.CancellationToken",
        "nunit" => "TestContext.CurrentContext.CancellationToken",
        _ => "TestContext.Current!.Execution.CancellationToken",
    };

    private static void ShouldPass(GeneratedProject project, string tests)
    {
        var (exitCode, output) = project.Test(tests);
        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldNotContain("succeeded: 0");
    }

    /// <summary>Adds a project-owned compile of a fake beside the project's generated reference to the library.</summary>
    private static void AddCompile(GeneratedProject project, string csproj, string fake)
    {
        var path = Path.Combine(project.ProjectDirectory, csproj);
        var content = File.ReadAllText(path);
        var reference = $"<ProjectReference Include=\"{fake[..(fake.LastIndexOf('/') + 1)]}Fakes.csproj\" />";
        content.ShouldContain(reference);
        project.Write(csproj, content.Replace(reference, $"{reference}\n    <Compile Include=\"{fake}\" Link=\"Fakes/{Path.GetFileName(fake)}\" />", StringComparison.Ordinal));
    }

    /// <summary>A fake that uses a type of the test framework, which a test project's implicit using brings in.</summary>
    private static string RunnerFake(string framework) => framework switch
    {
        "xunit" => """
            namespace Shop.Tests.Fakes;

            /// <summary>A log that writes to the test's output.</summary>
            public sealed class TestLog(ITestOutputHelper output)
            {
                public int Written { get; private set; }

                public void Write(string line)
                {
                    output.WriteLine(line);
                    Written++;
                }
            }
            """,
        _ => $$"""
            namespace Shop.Tests.Fakes;

            /// <summary>A log that stops with the test it runs in.</summary>
            public sealed class TestLog
            {
                public int Written { get; private set; }

                public CancellationToken Stopping { get; } = {{CancellationToken(framework)}};

                public void Write(string line)
                {
                    Stopping.ThrowIfCancellationRequested();
                    Written++;
                }
            }
            """,
    };

    /// <summary>A module's test using the fake that uses the test framework's types.</summary>
    private static string RunnerFakeTest(string framework) => framework switch
    {
        "xunit" => """
            using Shop.Tests.Fakes;

            namespace Shop.Modules.Billing.Tests;

            public class TestLogTests(ITestOutputHelper output)
            {
                [Fact]
                public void A_fake_writes_to_the_output_of_the_test_using_it()
                {
                    var log = new TestLog(output);

                    log.Write("invoice issued");

                    log.Written.ShouldBe(1);
                }
            }
            """,
        _ => """
            using Shop.Tests.Fakes;

            namespace Shop.Modules.Billing.Tests;

            public class TestLogTests
            {
                [Test]
                public void A_fake_stops_with_the_test_using_it()
                {
                    var log = new TestLog();

                    log.Write("invoice issued");

                    log.Written.ShouldBe(1);
                }
            }
            """,
    };
}
