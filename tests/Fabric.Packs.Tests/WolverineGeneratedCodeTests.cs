using System.Net;

namespace Fabric.Packs.Tests;

/// <summary>
/// backend.bus.library.wolverine (#925): outside development the host loads Wolverine's handler code pre-generated and
/// committed (<c>TypeLoadMode.Static</c>) instead of compiling it at startup, and CI fails while that code is missing
/// or stale, as it does for web/app/openapi.json. <c>.github/scripts/codegen.sh</c> writes it.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class WolverineGeneratedCodeTests
{
    private const string Profile = "saas-standard-react";
    private const string DatabasePassword = "fabric-tests";
    private const string GeneratedCode = "src/Host/Internal/Generated";

    private const string Command = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.Shout;

        public sealed record Shout(string Text) : ICommand<Result<string, ApiError>>;

        public sealed class ShoutHandler : ICommandHandler<Shout, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(
                Shout command,
                CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                return Task.FromResult(Result<string, ApiError>.Success(command.Text.ToUpperInvariant()));
            }
        }
        """;

    private const string Endpoints = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Commands.Shout;

        namespace Shop.Modules.Billing.Api;

        public sealed class Shouts : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapPost("/shouts/{text}", async (string text, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new Shout(text), cancellationToken)).ToHttpResult()).AllowAnonymous();
        }
        """;

    [Fact]
    public async Task Outside_development_the_host_runs_only_the_committed_generated_code_and_ci_fails_while_it_is_missing_or_stale()
    {
        using var project = new GeneratedProject(Profile, "backend.mediator=wolverine");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/Shout", Command);
        project.Write("src/Modules/Billing/Billing.Api/Shouts.cs", Endpoints);
        project.Build();
        BoardProject.Git(project.ProjectDirectory, "init", "--quiet", "--initial-branch=main");
        BoardProject.Git(project.ProjectDirectory, "add", "--all");
        BoardProject.Git(project.ProjectDirectory, "commit", "--quiet", "--message", "generated");

        using var postgres = Container.Postgres(DatabasePassword);
        using var rabbitMq = Container.RabbitMq();
        var environment = ProductionEnvironment(postgres, rabbitMq);
        Migrate(project, environment);

        // Nothing generated yet: in production the host compiles nothing, so it refuses to start without the code.
        using (var host = project.StartHost(environment))
        {
            var output = await host.OutputOnceExitedAsync();
            output.ShouldContain("TypeLoadMode.Static");
        }

        var (missingExitCode, missingOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh", "--verify-no-changes");
        missingExitCode.ShouldNotBe(0, missingOutput);
        missingOutput.ShouldContain(GeneratedCode);

        var (writeExitCode, writeOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");
        writeExitCode.ShouldBe(0, writeOutput);
        Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, GeneratedCode), "*.cs", SearchOption.AllDirectories).ShouldNotBeEmpty();
        BoardProject.Git(project.ProjectDirectory, "add", "--all");
        BoardProject.Git(project.ProjectDirectory, "commit", "--quiet", "--message", "Wolverine's generated code");

        var (currentExitCode, currentOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh", "--verify-no-changes");
        currentExitCode.ShouldBe(0, currentOutput);

        // With the code committed and built, the same host runs the command from it.
        project.Build();
        using (var host = project.StartHost(environment))
        {
            await ShoutsAsync(host);
        }

        // A new handler makes the committed code stale, and CI says so.
        project.Write("src/Modules/Billing/Billing.Application/Commands/Shout/Whisper.cs", """
            using Shop.BuildingBlocks.Messaging;

            namespace Shop.Modules.Billing.Application.Commands.Shout;

            public sealed record Whisper(string Text) : ICommand<Result<string, ApiError>>;
            """);
        project.Write("src/Modules/Billing/Billing.Application/Commands/Shout/WhisperHandler.cs", """
            using Shop.BuildingBlocks.Messaging;

            namespace Shop.Modules.Billing.Application.Commands.Shout;

            public sealed class WhisperHandler : ICommandHandler<Whisper, Result<string, ApiError>>
            {
                public Task<Result<string, ApiError>> HandleAsync(
                    Whisper command,
                    CancellationToken cancellationToken)
                {
                    Ensure.That(command).IsNotNull();
                    return Task.FromResult(Result<string, ApiError>.Success(command.Text.ToLowerInvariant()));
                }
            }
            """);
        project.Build();
        var (staleExitCode, staleOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh", "--verify-no-changes");
        staleExitCode.ShouldNotBe(0, staleOutput);
        staleOutput.ShouldContain(GeneratedCode);
    }

    /// <summary>
    /// With an event-sourced module, Marten is registered first, from BuildingBlocks. The host still loads its handler code
    /// from its own assembly, where codegen.sh wrote it (#1044): it starts as Production and runs a command from that code.
    /// </summary>
    [Fact]
    public async Task Outside_development_a_modular_monolith_with_an_event_sourced_module_runs_the_committed_code_of_its_own_assembly()
    {
        using var project = EventSourcedProject();
        project.Build("src/MigrationRunner");
        project.Build("src/Host");

        using var postgres = Container.Postgres(DatabasePassword);
        using var rabbitMq = Container.RabbitMq();
        var environment = ProductionEnvironment(postgres, rabbitMq);
        Migrate(project, environment);

        using var host = project.StartHost(environment);
        await ShoutsAsync(host);
    }

    /// <summary>
    /// The same with <c>backend.topology: services</c>, whose service hosts compile the same wiring, and the edge beside
    /// them: it is on the broker without an event store, and starts as Production from its own committed code too.
    /// </summary>
    [Fact]
    public async Task Outside_development_a_service_with_an_event_sourced_module_and_the_edge_run_the_committed_code_of_their_own_assemblies()
    {
        using var project = EventSourcedProject("backend.topology=services", "frontend.realtime=sse");
        project.Build("src/MigrationRunner");
        project.Build("src/Services/Billing/Host");
        project.Build("src/Edge");

        using var postgres = Container.Postgres(DatabasePassword);
        using var rabbitMq = Container.RabbitMq();
        var environment = ProductionEnvironment(postgres, rabbitMq);
        environment["Migrations__Module"] = "billing";
        Migrate(project, environment);

        environment["Messaging__Queue"] = "host";
        using (var edge = project.StartHost(environment, "src/Edge"))
        {
            using var answer = await edge.PostOnceListeningAsync("/no-such-endpoint");
            answer.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        environment["Messaging__Queue"] = "billing";
        using var service = project.StartHost(environment, "src/Services/Billing/Host", "Shop.Services.Billing.Host");
        await ShoutsAsync(service);
    }

    [Theory]
    [InlineData("generic-oidc")]
    [InlineData("entra-id")]
    public void The_script_writes_the_code_with_the_settings_the_chosen_identity_provider_requires(string auth)
    {
        using var project = new GeneratedProject(Profile, "backend.mediator=wolverine", $"backend.auth={auth}");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/Shout", Command);
        project.Build();

        var (exitCode, output) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");

        exitCode.ShouldBe(0, output);
        Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, GeneratedCode), "*.cs", SearchOption.AllDirectories).ShouldNotBeEmpty();
    }

    [Fact]
    public void After_a_handler_is_renamed_the_script_writes_the_code_of_the_current_handlers_and_the_project_builds_again()
    {
        using var project = new GeneratedProject(Profile, "backend.mediator=wolverine");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/Shout", Command);
        project.Build();
        var (writeExitCode, writeOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");
        writeExitCode.ShouldBe(0, writeOutput);
        project.Build();

        // The committed code names ShoutHandler; renaming it leaves that code referring to a type that is gone.
        var commands = Path.Combine(project.ProjectDirectory, "src/Modules/Billing/Billing.Application/Commands/Shout");
        File.Delete(Path.Combine(commands, "ShoutHandler.cs"));
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/Shout", Command.Replace("ShoutHandler", "YellHandler", StringComparison.Ordinal).Replace("public sealed record Shout(string Text) : ICommand<Result<string, ApiError>>;", string.Empty, StringComparison.Ordinal));

        var (exitCode, output) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");

        exitCode.ShouldBe(0, output);
        var generated = string.Join('\n', Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, GeneratedCode), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
        generated.ShouldContain("YellHandler");

        // Wolverine names its generated class after the message, Shout, so only the old handler's full name is stale.
        generated.ShouldNotContain("Commands.Shout.ShoutHandler");
        project.Build();
    }

    [Fact]
    public void When_a_host_does_not_compile_the_script_fails_with_the_compilers_errors()
    {
        using var project = new GeneratedProject(Profile, "backend.mediator=wolverine");
        project.AddModule("billing");
        project.Write(
            "src/Modules/Billing/Billing.Application/Broken.cs",
            "namespace Shop.Modules.Billing.Application;\n\npublic sealed class Broken\n{\n    public int Value => ;\n}\n");

        var (exitCode, output) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Broken.cs", Case.Sensitive, output);
        output.ShouldContain("error CS", Case.Sensitive, output);
    }

    /// <summary>
    /// The code codegen.sh writes is a tool's, like EF Core's migrations: the style rules of the generated project leave
    /// it alone, so a services project with a consumer and its committed handler code passes them.
    /// </summary>
    [Fact]
    public void The_style_rules_leave_the_committed_wolverine_code_alone()
    {
        using var project = new GeneratedProject("saas-services-vue");
        project.AddModule("billing");
        project.AddModule("shipping");
        project.Write(
            "src/Contracts/Billing/InvoicePaidV1.cs",
            "namespace Shop.Contracts.Billing;\n\npublic sealed record InvoicePaidV1(Guid InvoiceId) : IntegrationEvent;\n");
        project.Write(
            "src/Modules/Shipping/Shipping.Application/InvoicePaidConsumer.cs",
            """
            using Shop.BuildingBlocks.Messaging;
            using Shop.Contracts.Billing;

            namespace Shop.Modules.Shipping.Application;

            /// <summary>
            /// Consumes the billing service's <see cref="InvoicePaidV1"/> on the shipping service's own queue and dispatches a command
            /// that records it in the shipping service's own database, as a sample named after the invoice, which the services'
            /// end-to-end test reads back.
            /// </summary>
            public sealed class InvoicePaidConsumer(IDispatcher dispatcher)
            {
                public async Task HandleAsync(
                    InvoicePaidV1 message,
                    CancellationToken cancellationToken)
                {
                    Ensure.That(message).IsNotNull();

                    var created = await dispatcher.SendAsync(
                        message.ToCreateSample(),
                        cancellationToken);
                    if (created.IsFailure)
                    {
                        // Thrown, so Wolverine retries the event and dead-letters it in the end, rather than losing it.
                        throw new InvalidOperationException($"Invoice {message.InvoiceId} was not recorded: {created.Error.Code}.");
                    }
                }
            }
            """);
        project.Write(
            "src/Modules/Shipping/Shipping.Application/InvoicePaidV1Mappings.cs",
            """
            using Shop.Contracts.Billing;
            using Shop.Modules.Shipping.Application.Commands.CreateSample;
            using Shop.Modules.Shipping.Domain.Samples;

            namespace Shop.Modules.Shipping.Application;

            /// <summary>The event as the command that records it: a sample named after the invoice.</summary>
            public static class InvoicePaidV1Mappings
            {
                extension(InvoicePaidV1 message)
                {
                    public CreateSample ToCreateSample() => new(SampleName.From($"Invoice {message.InvoiceId} paid"));
                }
            }
            """);
        var (writeExitCode, writeOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");
        writeExitCode.ShouldBe(0, writeOutput);
        Directory.EnumerateFiles(
            Path.Combine(project.ProjectDirectory, "src/Services/Shipping/Host/Internal/Generated"),
            "*.cs",
            SearchOption.AllDirectories).ShouldNotBeEmpty();
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// A project generated without a module yet (with services, no service host; the edge where it is on the broker) can
    /// already run the script and pass CI's check of it.
    /// </summary>
    [Theory]
    [InlineData("saas-services-vue")]
    [InlineData("saas-standard-react")]
    public void Before_any_module_is_added_the_script_writes_what_there_is_and_its_check_passes(string profile)
    {
        using var project = new GeneratedProject(profile);
        File.Exists(Path.Combine(project.ProjectDirectory, ".github/scripts/codegen.sh")).ShouldBeTrue();
        BoardProject.Git(project.ProjectDirectory, "init", "--quiet", "--initial-branch=main");

        var (writeExitCode, writeOutput) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");
        writeExitCode.ShouldBe(0, writeOutput);
        BoardProject.Git(project.ProjectDirectory, "add", "--all");
        BoardProject.Git(project.ProjectDirectory, "commit", "--quiet", "--allow-empty", "--message", "Wolverine's generated code");

        var (exitCode, output) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh", "--verify-no-changes");
        exitCode.ShouldBe(0, output);
    }

    /// <summary>A project whose module billing is event-sourced on Marten, with the handler code codegen.sh wrote for its hosts.</summary>
    private static GeneratedProject EventSourcedProject(params string[] overrides)
    {
        var project = new GeneratedProject(
            Profile,
            [
                "backend.mediator=wolverine",
                "backend.tenancy=none",
                "backend.authorization=roles",
                "module.style=event-sourced",
                "module.event-store=marten",
                .. overrides,
            ]);
        try
        {
            project.AddModule("billing");
            project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/Shout", Command);
            project.Write("src/Modules/Billing/Billing.Api/Shouts.cs", Endpoints);
            var (exitCode, output) = Shell.Run(project.ProjectDirectory, "bash", ".github/scripts/codegen.sh");
            exitCode.ShouldBe(0, output);
            return project;
        }
        catch
        {
            project.Dispose();
            throw;
        }
    }

    private static Dictionary<string, string> ProductionEnvironment(Container postgres, Container rabbitMq) => new()
    {
        ["ConnectionStrings__database"] = $"Host=127.0.0.1;Port={postgres.Port};Database=postgres;Username=postgres;Password={DatabasePassword}",
        ["ConnectionStrings__messaging"] = $"amqp://guest:guest@127.0.0.1:{rabbitMq.Port}",
        // Outside development the authority must be HTTPS; nothing here signs in, so it is never asked.
        ["Authentication__Authority"] = "https://127.0.0.1:1/realms/shop",
        ["ASPNETCORE_ENVIRONMENT"] = "Production",
    };

    private static void Migrate(GeneratedProject project, Dictionary<string, string> environment)
    {
        var (exitCode, output) = project.DotNetCommand(environment, $"src/MigrationRunner/bin/Release/{GeneratedProject.TargetFramework}/MigrationRunner.dll");
        exitCode.ShouldBe(0, output);
    }

    /// <summary>The host runs the command Shout, whose handler Wolverine invokes through the generated code.</summary>
    private static async Task ShoutsAsync(RunningHost host)
    {
        using var shouted = await host.PostOnceListeningAsync("/billing/shouts/fabric");
        var body = await shouted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        shouted.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        body.ShouldBe("\"FABRIC\"");
    }
}
