namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.mediator.hand-rolled</c>: a handler that throws before it returns a task (one that is not <c>async</c>)
/// throws through the dispatcher as itself, so the host's exception handlers still see a <c>GuardException</c> (400) or a
/// unique violation (409), not a <c>TargetInvocationException</c> they answer with 500 (#916).
/// </summary>
public sealed class HandRolledDispatcherTests
{
    private const string Command = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.RenameInvoice;

        public sealed record RenameInvoice(string Name) : ICommand<Result<string, ApiError>>;

        public sealed class RenameInvoiceHandler : ICommandHandler<RenameInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(RenameInvoice command, CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                Ensure.That(command.Name).IsNotNullOrWhiteSpace();
                return Task.FromResult(Result<string, ApiError>.Success(command.Name));
            }
        }
        """;

    private const string Query = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Queries.FindInvoice;

        public sealed record FindInvoice(string Number) : IQuery<Result<string, ApiError>>;

        public sealed class FindInvoiceHandler : IQueryHandler<FindInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(FindInvoice query, CancellationToken cancellationToken)
            {
                Ensure.That(query).IsNotNull();
                Ensure.That(query.Number).IsNotNullOrWhiteSpace();
                return Task.FromResult(Result<string, ApiError>.Success(query.Number));
            }
        }
        """;

    private const string DispatcherTests = """
        using Microsoft.Extensions.DependencyInjection;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Commands.RenameInvoice;
        using Shop.Modules.Billing.Application.Queries.FindInvoice;
        using Shouldly;
        using Xunit;

        namespace Shop.Modules.Billing.Tests.Dispatching;

        public sealed class DispatcherTests
        {
            [Fact]
            public async Task A_command_handler_that_throws_before_returning_a_task_throws_its_own_exception()
            {
                using var services = Services();
                var dispatcher = new Dispatcher(services.GetRequiredService);

                var exception = await Should.ThrowAsync<GuardException>(() =>
                    dispatcher.SendAsync(new RenameInvoice(" "), TestContext.Current.CancellationToken));

                exception.StackTrace.ShouldNotBeNull().ShouldContain(nameof(RenameInvoiceHandler));
            }

            [Fact]
            public async Task A_query_handler_that_throws_before_returning_a_task_throws_its_own_exception()
            {
                using var services = Services();
                var dispatcher = new Dispatcher(services.GetRequiredService);

                var exception = await Should.ThrowAsync<GuardException>(() =>
                    dispatcher.QueryAsync(new FindInvoice(" "), TestContext.Current.CancellationToken));

                exception.StackTrace.ShouldNotBeNull().ShouldContain(nameof(FindInvoiceHandler));
            }

            [Fact]
            public async Task A_command_and_a_query_still_reach_their_handlers_every_time()
            {
                using var services = Services();
                var dispatcher = new Dispatcher(services.GetRequiredService);

                for (var attempt = 0; attempt < 2; attempt++)
                {
                    var renamed = await dispatcher.SendAsync(new RenameInvoice("March"), TestContext.Current.CancellationToken);
                    var found = await dispatcher.QueryAsync(new FindInvoice("2026-001"), TestContext.Current.CancellationToken);

                    renamed.Value.ShouldBe("March");
                    found.Value.ShouldBe("2026-001");
                }
            }

            private static ServiceProvider Services() =>
                new ServiceCollection()
                    .AddScoped<ICommandHandler<RenameInvoice, Result<string, ApiError>>, RenameInvoiceHandler>()
                    .AddScoped<IQueryHandler<FindInvoice, Result<string, ApiError>>, FindInvoiceHandler>()
                    .BuildServiceProvider();
        }
        """;

    [Fact]
    public void A_handler_that_throws_before_returning_a_task_throws_through_the_dispatcher_unwrapped()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/RenameInvoice", Command);
        project.WriteTypes("src/Modules/Billing/Billing.Application/Queries/FindInvoice", Query);
        project.Write("tests/Modules/Billing.Tests/Dispatching/DispatcherTests.cs", DispatcherTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }
}
