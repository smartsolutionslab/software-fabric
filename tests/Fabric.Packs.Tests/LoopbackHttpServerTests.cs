using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// Both integration packs give <c>tests/Fakes/LoopbackHttpServer.cs</c> (#928): a server for tests on 127.0.0.1 that
/// binds port 0 itself, so no other process can take the port between choosing and binding it, answers through the
/// test's handler, and reports the handler's exceptions when it is disposed. Every module's tests compile it with the
/// other fakes; the generated <c>tests/Fakes.Tests</c> prove it.
/// </summary>
public sealed class LoopbackHttpServerTests
{
    private const string Profile = "saas-standard-react";

    /// <summary>A module's test standing in for an outside service with the server, as the module's fakes are compiled in.</summary>
    private const string StandInTests = """
        using Microsoft.AspNetCore.Http;
        using Shop.Tests.Fakes;

        namespace Shop.Modules.Billing.Tests;

        public sealed class StandInTests
        {
            [Fact]
            public async Task A_modules_test_stands_in_for_a_service_with_the_loopback_server()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var server = await LoopbackHttpServer.StartAsync(context => context.Response.WriteAsync("rates", cancellationToken), cancellationToken);
                using var client = new HttpClient();

                (await client.GetStringAsync(server.Address, cancellationToken)).ShouldBe("rates");
            }
        }
        """;

    [Fact]
    public void Both_integration_options_give_the_same_server_its_tests_and_its_agent_rule()
    {
        var aspire = Files("backend.test.integration=aspire-fixture");
        var containers = Files("backend.test.integration=testcontainers");

        containers["tests/Fakes/LoopbackHttpServer.cs"].ShouldBe(aspire["tests/Fakes/LoopbackHttpServer.cs"]);
        foreach (var files in new[] { aspire, containers })
        {
            files.ShouldContainKey("tests/Fakes.Tests/LoopbackHttpServerTests.cs");
            files["Solution.slnx"].ShouldContain("<Project Path=\"tests/Fakes.Tests/Fakes.Tests.csproj\" />");
            files["AGENTS.md"].ShouldContain("LoopbackHttpServer");
        }
    }

    [Fact]
    public void The_generated_server_tests_pass_and_a_modules_tests_compile_the_server()
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        project.Write("tests/Modules/Billing.Tests/StandInTests.cs", StandInTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Fakes.Tests/Fakes.Tests.csproj");
        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 8");

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");
        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");
    }

    private static Dictionary<string, string> Files(params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
