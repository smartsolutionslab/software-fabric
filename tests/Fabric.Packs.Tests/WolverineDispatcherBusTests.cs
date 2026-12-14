using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// With <c>backend.mediator.wolverine</c> the dispatcher takes Wolverine's bus as a required constructor dependency
/// (#936, ADR-0028): a container that registers the dispatcher and no bus fails when it is validated, at start-up,
/// not when the first request is sent. The Wolverine mediator needs the Wolverine messaging library, so there is
/// always a broker; every module's own test gets the bus from what the host provides.
/// </summary>
public sealed class WolverineDispatcherBusTests
{
    private const string Mediator = "backend.mediator=wolverine";

    private const string DispatcherBusTests = """
        using Microsoft.Extensions.DependencyInjection;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Tests;

        public class DispatcherBusTests
        {
            [Fact]
            public void A_container_with_the_dispatcher_and_no_bus_fails_when_it_is_built()
            {
                var services = new ServiceCollection().AddDispatcher();
                var options = new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true };

                var failure = Should.Throw<AggregateException>(() => services.BuildServiceProvider(options).Dispose());

                failure.ToString().ShouldContain("Unable to resolve service for type 'Wolverine.IMessageBus'");
            }

            [Fact]
            public void The_dispatcher_cannot_be_created_without_a_bus()
            {
                var parameter = typeof(Dispatcher).GetConstructors().ShouldHaveSingleItem().GetParameters().ShouldHaveSingleItem();

                parameter.ParameterType.FullName.ShouldBe("Wolverine.IMessageBus");
                parameter.HasDefaultValue.ShouldBeFalse();
            }
        }
        """;

    /// <summary>Every profile with a broker, so every module style and transport the Wolverine dispatcher is generated for.</summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-standard-vue")]
    [InlineData("saas-strict-react")]
    [InlineData("saas-services-vue")]
    [InlineData("saas-ai-react")]
    [InlineData("industrial-event-driven-mfe")]
    public void The_dispatcher_takes_the_bus_as_a_required_constructor_dependency(string profile)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, [Mediator]);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);

        var dispatcher = files["src/BuildingBlocks/Messaging/Dispatcher.cs"];
        dispatcher.ShouldContain("public sealed class Dispatcher(IMessageBus bus) : IDispatcher");
        dispatcher.ShouldNotContain("IMessageBus?");
        dispatcher.ShouldNotContain("= null");
        dispatcher.ShouldNotContain("No Wolverine bus is registered");

        // Nothing generated creates the dispatcher without a bus, or asks the container for a bus that may be missing.
        foreach (var (path, content) in files.Where(file => file.Key.EndsWith(".cs", StringComparison.Ordinal)))
        {
            content.ShouldNotContain("new Dispatcher()", customMessage: path);
            content.ShouldNotContain("GetService<IMessageBus>()", customMessage: path);
        }
    }

    [Fact]
    public void Without_a_broker_the_wolverine_mediator_cannot_be_chosen_so_no_dispatcher_goes_without_a_bus()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", [Mediator]);

        generated.Errors.ShouldNotBeEmpty();
    }

    /// <summary>
    /// A domain-driven module with agents, whose module tests register the dispatcher, and an event-sourced one on
    /// Marten: a container with the dispatcher and no bus fails when it is built, and each module's own test, which
    /// validates every registration against what the host provides, has the bus.
    /// </summary>
    [Theory]
    [InlineData("saas-ai-react", "tests/Agents.Tests/Agents.Tests.csproj")]
    [InlineData("industrial-event-driven-mfe", null)]
    public void A_missing_bus_fails_when_the_container_is_built_and_every_generated_test_provides_one(
        string profile,
        string? further)
    {
        using var project = new GeneratedProject(profile, Mediator);
        project.AddModule("billing");
        project.Write("tests/Modules/Billing.Tests/DispatcherBusTests.cs", DispatcherBusTests);
        project.Build();

        string?[] projects =
        [
            "tests/Modules/Billing.Tests/Billing.Tests.csproj",
            "tests/Architecture.Tests/Architecture.Tests.csproj",
            further,
        ];
        foreach (var tests in projects.OfType<string>())
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, $"{tests}\n{output}");
            output.ShouldContain("failed: 0", customMessage: tests);
        }
    }
}
