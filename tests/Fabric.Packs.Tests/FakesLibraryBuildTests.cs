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
}
