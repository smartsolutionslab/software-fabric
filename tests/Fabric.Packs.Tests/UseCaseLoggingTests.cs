using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// Every use case is logged once, by the dispatcher and the consumers, without personal data (#923): one structured
/// entry and one Activity per command, query or consumer run, at the level its outcome has, and a value classified as
/// personal data erased from every entry. Each case writes probe requests or consumers into a generated module and a
/// test that reads the entries through a logger provider of its own, then builds the project and runs that test.
/// </summary>
public sealed class UseCaseLoggingTests
{
    private const string InvoiceRefused = """
        using System.Net;

        namespace Shop.Modules.Billing.Application;

        public sealed record InvoiceRefused(int StatusCode)
            : ApiError($"billing.refused-{StatusCode}", "The invoice was refused.", (HttpStatusCode)StatusCode);
        """;

    private const string RenameInvoice = """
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

    private const string RefuseInvoice = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.RefuseInvoice;

        public sealed record RefuseInvoice(int StatusCode) : ICommand<Result<string, ApiError>>;

        public sealed class RefuseInvoiceHandler : ICommandHandler<RefuseInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(RefuseInvoice command, CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                return Task.FromResult(Result<string, ApiError>.Failure(new InvoiceRefused(command.StatusCode)));
            }
        }
        """;

    private const string ForgetInvoice = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.ForgetInvoice;

        /// <summary>A command whose handler answers with a result it never set.</summary>
        public sealed record ForgetInvoice : ICommand<Result<string, ApiError>>;

        public sealed class ForgetInvoiceHandler : ICommandHandler<ForgetInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(ForgetInvoice command, CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                var results = new Result<string, ApiError>[1];
                return Task.FromResult(results[0]);
            }
        }
        """;

    /// <summary>The union's own result, <c>Result&lt;T&gt;</c>, which a handler of a union project returns.</summary>
    private const string SettleInvoice = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.SettleInvoice;

        /// <summary>A command that succeeds (0), answers with a result it never set (-1) or fails with the given status.</summary>
        public sealed record SettleInvoice(int StatusCode) : ICommand<Result<string>>;

        public sealed class SettleInvoiceHandler : ICommandHandler<SettleInvoice, Result<string>>
        {
            public Task<Result<string>> HandleAsync(SettleInvoice command, CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                return Task.FromResult(command.StatusCode switch
                {
                    0 => "settled",
                    -1 => default(Result<string>),
                    _ => new InvoiceRefused(command.StatusCode),
                });
            }
        }
        """;

    private const string UnionEntryTests = """
        using System.Diagnostics;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Commands.SettleInvoice;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>The entry of a handler that returns the union, <c>Result&lt;T&gt;</c>.</summary>
        public sealed class UnionEntryTests
        {
            private const string Settle = "Shop.Modules.Billing.Application.Commands.SettleInvoice.SettleInvoice";

            [Theory]
            [InlineData(0, LogLevel.Information, "Succeeded", null, null)]
            [InlineData(409, LogLevel.Information, "Failed", "billing.refused-409", "409")]
            [InlineData(403, LogLevel.Warning, "Failed", "billing.refused-403", "403")]
            [InlineData(503, LogLevel.Error, "Failed", "billing.refused-503", "503")]
            [InlineData(-1, LogLevel.Error, "Failed", "unset-result", "500")]
            public async Task A_union_result_is_logged_by_the_case_it_holds_and_one_nobody_set_as_the_500_the_host_answers(
                int statusCode,
                LogLevel level,
                string outcome,
                string? code,
                string? status)
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new SettleInvoice(statusCode), TestContext.Current.CancellationToken);

                var entry = recorder.UseCaseEntries(Settle).ShouldHaveSingleItem();
                entry.Level.ShouldBe(level);
                entry.Field("Outcome").ShouldBe(outcome);
                entry.Field("ErrorCode").ShouldBe(code);
                entry.Field("Status").ShouldBe(status);
                activities.Of(Settle).ShouldHaveSingleItem().Status
                    .ShouldBe(level == LogLevel.Error ? ActivityStatusCode.Error : ActivityStatusCode.Unset);
            }
        }
        """;

    private const string BreakInvoice = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.BreakInvoice;

        /// <summary>A command whose handler throws the given exception, as a handler's own code or its database would.</summary>
        public sealed record BreakInvoice(Exception Failure) : ICommand<Result<string, ApiError>>;

        public sealed class BreakInvoiceHandler : ICommandHandler<BreakInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(BreakInvoice command, CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                throw command.Failure;
            }
        }
        """;

    private const string HoldInvoice = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Commands.HoldInvoice;

        public sealed record HoldInvoice(string Number) : ICommand<Result<string, ApiError>>;

        public sealed class HoldInvoiceHandler : ICommandHandler<HoldInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(HoldInvoice command, CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(Result<string, ApiError>.Success(command.Number));
            }
        }
        """;

    private const string FindInvoice = """
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Queries.FindInvoice;

        public sealed record FindInvoice(string Number) : IQuery<Result<string, ApiError>>;

        public sealed class FindInvoiceHandler : IQueryHandler<FindInvoice, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(FindInvoice query, CancellationToken cancellationToken)
            {
                Ensure.That(query).IsNotNull();
                return Task.FromResult(query.Number == "missing"
                    ? Result<string, ApiError>.Failure(new InvoiceRefused(404))
                    : Result<string, ApiError>.Success(query.Number));
            }
        }
        """;

    private const string RecordedEntry = """
        using Microsoft.Extensions.Logging;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>
        /// One log entry as a logger provider received it: its level, its structured fields as text, its message and its
        /// exception. The fields are read while the entry is written, since a logger may reuse its state afterwards.
        /// </summary>
        public sealed record RecordedEntry(LogLevel Level, IReadOnlyDictionary<string, string?> Fields, string Message, Exception? Exception)
        {
            /// <summary>A field's value as text, or null when the entry has no such field or its value is null.</summary>
            public string? Field(string name) => Fields.GetValueOrDefault(name);

            /// <summary>Whether the text appears anywhere in the entry: its message or any field's value.</summary>
            public bool Mentions(string text) =>
                Message.Contains(text, StringComparison.Ordinal)
                || Fields.Values.Any(value => value?.Contains(text, StringComparison.Ordinal) == true);
        }
        """;

    private const string LogRecorder = """
        using System.Collections.Concurrent;
        using System.Globalization;
        using Microsoft.Extensions.Logging;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>A logger provider that keeps every entry written through it, at every level.</summary>
        public sealed class LogRecorder : ILoggerProvider
        {
            private readonly ConcurrentQueue<RecordedEntry> entries = [];

            public IReadOnlyList<RecordedEntry> Entries => [.. entries];

            /// <summary>The use-case entries written for one use case, named as the entry names it.</summary>
            public IReadOnlyList<RecordedEntry> UseCaseEntries(string useCase) =>
                [.. entries.Where(entry => entry.Field("UseCase") == useCase)];

            /// <summary>Waits until the entries meet the condition; fails with what was written when they do not within 30 seconds.</summary>
            public async Task WaitForAsync(Func<IReadOnlyList<RecordedEntry>, bool> condition)
            {
                for (var attempt = 0; attempt < 300 && !condition(Entries); attempt++)
                {
                    await Task.Delay(100);
                }

                condition(Entries).ShouldBeTrue(string.Join(Environment.NewLine, Entries.Select(entry => entry.Message)));
            }

            public ILogger CreateLogger(string categoryName) => new Logger(entries);

            public void Dispose()
            {
            }

            private sealed class Logger(ConcurrentQueue<RecordedEntry> entries) : ILogger
            {
                public IDisposable? BeginScope<TState>(TState state)
                    where TState : notnull => null;

                public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                {
                    // Every provider drops this level, which switches an entry off.
                    if (logLevel == LogLevel.None) return;

                    Dictionary<string, string?> fields = [];
                    if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                    {
                        foreach (var (key, value) in pairs)
                        {
                            fields[key] = value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
                        }
                    }

                    entries.Enqueue(new RecordedEntry(logLevel, fields, formatter(state, exception), exception));
                }
            }
        }
        """;

    private const string ActivityRecorder = """
        using System.Collections.Concurrent;
        using System.Diagnostics;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>Every Activity the use cases' source starts while it listens.</summary>
        public sealed class ActivityRecorder : IDisposable
        {
            public const string Source = "Shop.UseCases";

            private readonly ConcurrentQueue<Activity> activities = [];
            private readonly ActivityListener listener;

            public ActivityRecorder()
            {
                listener = new ActivityListener
                {
                    ShouldListenTo = source => source.Name == Source,
                    Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
                    ActivityStopped = activities.Enqueue,
                };
                ActivitySource.AddActivityListener(listener);
            }

            /// <summary>The finished Activities of one use case, by the type its <c>use_case.type</c> tag names.</summary>
            public IReadOnlyList<Activity> Of(string useCase) =>
                [.. activities.Where(activity => activity.GetTagItem("use_case.type") as string == useCase)];

            /// <summary>The finished Activities of one kind of use case, by their <c>use_case.kind</c> tag.</summary>
            public IReadOnlyList<Activity> OfKind(string kind) =>
                [.. activities.Where(activity => activity.GetTagItem("use_case.kind") as string == kind)];

            public void Dispose() => listener.Dispose();
        }
        """;

    private const string UseCaseEntryTests = """
        using System.Diagnostics;
        using System.Globalization;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Npgsql;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Commands.BreakInvoice;
        using Shop.Modules.Billing.Application.Commands.ForgetInvoice;
        using Shop.Modules.Billing.Application.Commands.HoldInvoice;
        using Shop.Modules.Billing.Application.Commands.RefuseInvoice;
        using Shop.Modules.Billing.Application.Commands.RenameInvoice;
        using Shop.Modules.Billing.Application.Queries.FindInvoice;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>
        /// Every command and query sent through the dispatcher writes one entry when it ends, at the level its outcome has,
        /// and one Activity on the use cases' source.
        /// </summary>
        public sealed class UseCaseEntryTests
        {
            private const string Rename = "Shop.Modules.Billing.Application.Commands.RenameInvoice.RenameInvoice";
            private const string Refuse = "Shop.Modules.Billing.Application.Commands.RefuseInvoice.RefuseInvoice";
            private const string Break = "Shop.Modules.Billing.Application.Commands.BreakInvoice.BreakInvoice";
            private const string Forget = "Shop.Modules.Billing.Application.Commands.ForgetInvoice.ForgetInvoice";
            private const string Hold = "Shop.Modules.Billing.Application.Commands.HoldInvoice.HoldInvoice";
            private const string Person = "jane.doe@example.com";
            private const string Find = "Shop.Modules.Billing.Application.Queries.FindInvoice.FindInvoice";

            [Fact]
            public async Task A_command_writes_one_entry_at_information_and_one_activity()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                var renamed = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new RenameInvoice("March"), TestContext.Current.CancellationToken);

                renamed.Value.ShouldBe("March");
                var entry = recorder.UseCaseEntries(Rename).ShouldHaveSingleItem();
                entry.Level.ShouldBe(LogLevel.Information);
                entry.Field("UseCaseKind").ShouldBe("Command");
                entry.Field("Outcome").ShouldBe("Succeeded");
                entry.Field("ErrorCode").ShouldBeNullOrEmpty();
                entry.Field("ElapsedMilliseconds").ShouldNotBeNullOrEmpty();
                entry.Exception.ShouldBeNull();
                entry.Mentions("March").ShouldBeFalse("The entry names the use case, never the request's members.");

                var activity = activities.Of(Rename).ShouldHaveSingleItem();
                activity.DisplayName.ShouldBe("Command RenameInvoice");
                activity.GetTagItem("use_case.kind").ShouldBe("Command");
                activity.GetTagItem("use_case.outcome").ShouldBe("Succeeded");
                activity.Status.ShouldBe(ActivityStatusCode.Unset);
            }

            [Fact]
            public async Task A_successful_query_writes_one_entry_at_debug_and_a_failed_one_at_the_level_of_its_status()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

                (await dispatcher.QueryAsync(new FindInvoice("2026-001"), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
                (await dispatcher.QueryAsync(new FindInvoice("missing"), TestContext.Current.CancellationToken)).IsSuccess.ShouldBeFalse();

                var entries = recorder.UseCaseEntries(Find);
                entries.Count.ShouldBe(2);
                entries[0].Level.ShouldBe(LogLevel.Debug);
                entries[0].Field("UseCaseKind").ShouldBe("Query");
                entries[0].Field("Outcome").ShouldBe("Succeeded");
                entries[1].Level.ShouldBe(LogLevel.Information);
                entries[1].Field("UseCaseKind").ShouldBe("Query");
                entries[1].Field("Outcome").ShouldBe("Failed");
                entries[1].Field("ErrorCode").ShouldBe("billing.refused-404");
                entries[1].Field("Status").ShouldBe("404");
                activities.Of(Find).Count.ShouldBe(2);
            }

            [Theory]
            [InlineData(400, LogLevel.Information)]
            [InlineData(401, LogLevel.Warning)]
            [InlineData(403, LogLevel.Warning)]
            [InlineData(404, LogLevel.Information)]
            [InlineData(409, LogLevel.Information)]
            [InlineData(422, LogLevel.Information)]
            [InlineData(429, LogLevel.Warning)]
            [InlineData(500, LogLevel.Error)]
            [InlineData(503, LogLevel.Error)]
            public async Task A_failed_result_logs_401_403_and_429_at_warning_other_4xx_at_information_and_5xx_at_error_with_its_code(int status, LogLevel level)
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                var refused = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new RefuseInvoice(status), TestContext.Current.CancellationToken);

                refused.IsSuccess.ShouldBeFalse();
                var code = $"billing.refused-{status}";
                var entry = recorder.UseCaseEntries(Refuse).ShouldHaveSingleItem();
                entry.Level.ShouldBe(level);
                entry.Field("UseCaseKind").ShouldBe("Command");
                entry.Field("Outcome").ShouldBe("Failed");
                entry.Field("ErrorCode").ShouldBe(code);
                entry.Field("Status").ShouldBe(status.ToString(CultureInfo.InvariantCulture));
                entry.Exception.ShouldBeNull();

                var activity = activities.Of(Refuse).ShouldHaveSingleItem();
                activity.GetTagItem("use_case.outcome").ShouldBe("Failed");
                activity.GetTagItem("error.type").ShouldBe(code);
                activity.Status.ShouldBe(status >= 500 ? ActivityStatusCode.Error : ActivityStatusCode.Unset);
            }

            [Theory]
            [InlineData("guard", LogLevel.Information, "400")]
            [InlineData("unique-violation", LogLevel.Information, "409")]
            [InlineData("unique-violation-on-save", LogLevel.Information, "409")]
            [InlineData("concurrency-conflict", LogLevel.Information, "409")]
            [InlineData("deadlock-on-save", LogLevel.Information, "409")]
            [InlineData("foreign-key-violation", LogLevel.Error, null)]
            [InlineData("invalid-operation", LogLevel.Error, null)]
            public async Task A_handler_that_throws_writes_one_entry_at_the_level_of_the_status_the_host_answers_and_the_caller_gets_the_exception_unwrapped(string kind, LogLevel level, string? status)
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();
                var failure = Failure(kind);

                var thrown = await Should.ThrowAsync<Exception>(() => scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new BreakInvoice(failure), TestContext.Current.CancellationToken));

                thrown.ShouldBeSameAs(failure);
                thrown.StackTrace.ShouldNotBeNull().ShouldContain(nameof(BreakInvoiceHandler));
                var entry = recorder.UseCaseEntries(Break).ShouldHaveSingleItem();
                entry.Level.ShouldBe(level);
                entry.Field("UseCaseKind").ShouldBe("Command");
                entry.Field("Outcome").ShouldBe("Threw");
                entry.Field("ErrorCode").ShouldBe(failure.GetType().FullName);
                entry.Field("Status").ShouldBe(status);

                var activity = activities.Of(Break).ShouldHaveSingleItem();
                activity.GetTagItem("use_case.outcome").ShouldBe("Threw");
                if (level == LogLevel.Error)
                {
                    entry.Exception.ShouldBeSameAs(failure);
                    activity.Status.ShouldBe(ActivityStatusCode.Error);
                }
                else
                {
                    // An exception the host answers with a status is the caller's failure; its message can quote the
                    // caller's input, a duplicate key say, so the entry carries its type and never the exception.
                    entry.Exception.ShouldBeNull();
                }
            }

            [Fact]
            public async Task A_result_nobody_set_is_logged_as_the_500_the_host_answers_and_not_as_a_success()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new ForgetInvoice(), TestContext.Current.CancellationToken);

                var entry = recorder.UseCaseEntries(Forget).ShouldHaveSingleItem();
                entry.Level.ShouldBe(LogLevel.Error);
                entry.Field("Outcome").ShouldBe("Failed");
                entry.Field("ErrorCode").ShouldBe("unset-result");
                entry.Field("Status").ShouldBe("500");
                var activity = activities.Of(Forget).ShouldHaveSingleItem();
                activity.Status.ShouldBe(ActivityStatusCode.Error);
                activity.GetTagItem("error.type").ShouldBe("unset-result");
            }

            /// <summary>
            /// Every entry at every level, the mediator's own included, not only the use case's: none holds a member of the
            /// request, whichever way it ended. The exception a guard throws is attached to none, since its message can quote the
            /// request; ADR-0025 says which exception is.
            /// </summary>
            [Fact]
            public async Task No_entry_of_any_logger_holds_a_member_of_the_request()
            {
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

                await dispatcher.SendAsync(new RenameInvoice(Person), TestContext.Current.CancellationToken);
                await dispatcher.QueryAsync(new FindInvoice(Person), TestContext.Current.CancellationToken);
                await Should.ThrowAsync<GuardException>(() => dispatcher.SendAsync(
                    new BreakInvoice(new GuardException($"value must be a number; got {Person}.")),
                    TestContext.Current.CancellationToken));
                await Should.ThrowAsync<InvalidOperationException>(() => dispatcher.SendAsync(
                    new BreakInvoice(new InvalidOperationException($"{Person} has no ledger.")),
                    TestContext.Current.CancellationToken));

                recorder.Entries.ShouldNotBeEmpty();
                recorder.Entries.Where(entry => entry.Mentions(Person)).ShouldBeEmpty();
                recorder.Entries.Where(entry => entry.Exception is GuardException).ShouldBeEmpty();
            }

            [Fact]
            public async Task A_request_the_caller_cancelled_writes_one_entry_at_information_and_one_a_handler_cancelled_itself_at_error()
            {
                using var recorder = new LogRecorder();
                await using var services = ProbeServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                await cancellation.CancelAsync();

                await Should.ThrowAsync<OperationCanceledException>(() => dispatcher.SendAsync(new HoldInvoice("2026-001"), cancellation.Token));
                await Should.ThrowAsync<OperationCanceledException>(() => dispatcher.SendAsync(
                    new BreakInvoice(new OperationCanceledException("The payment provider timed out.")),
                    TestContext.Current.CancellationToken));

                var byTheCaller = recorder.UseCaseEntries(Hold).ShouldHaveSingleItem();
                byTheCaller.Level.ShouldBe(LogLevel.Information);
                byTheCaller.Field("Outcome").ShouldBe("Threw");
                byTheCaller.Exception.ShouldBeNull();
                var notByTheCaller = recorder.UseCaseEntries(Break).ShouldHaveSingleItem();
                notByTheCaller.Level.ShouldBe(LogLevel.Error);
                notByTheCaller.Field("Outcome").ShouldBe("Threw");
                notByTheCaller.Exception.ShouldBeAssignableTo<OperationCanceledException>();
            }

            private static Exception Failure(string kind) => kind switch
            {
                "guard" => new GuardException("The name is empty."),
                "unique-violation" => UniqueViolation(),
                "unique-violation-on-save" => new DbUpdateException("An error occurred while saving the entity changes.", UniqueViolation()),
                "concurrency-conflict" => new PostgresException("could not serialize access due to concurrent update", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure),
                "deadlock-on-save" => new DbUpdateException("An error occurred while saving the entity changes.", new PostgresException("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected)),
                "foreign-key-violation" => new PostgresException("insert or update violates foreign key constraint", "ERROR", "ERROR", PostgresErrorCodes.ForeignKeyViolation),
                "invalid-operation" => new InvalidOperationException("The ledger is closed."),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No such failure."),
            };

            private static PostgresException UniqueViolation() =>
                new("duplicate key value violates unique constraint", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation);
        }
        """;

    private const string HandRolledServices = """
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Shop.Modules.Billing.Api;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>The dispatcher and the module's handlers, logging into the recorder at every level.</summary>
        internal static class ProbeServices
        {
            public static ServiceProvider Build(LogRecorder recorder) =>
                new ServiceCollection()
                    .AddLogging(logging => logging.AddProvider(recorder).SetMinimumLevel(LogLevel.Trace))
                    .AddDispatcher()
                    .AddModuleHandlers(typeof(BillingModule))
                    .BuildServiceProvider();
        }
        """;

    private const string WolverineServices = """
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using Microsoft.Extensions.Logging;
        using Shop.BuildingBlocks.Modules;
        using Shop.Modules.Billing.Api;
        using Wolverine;
        using Wolverine.Runtime;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>The dispatcher and the module's handlers on Wolverine, started in process, logging into the recorder at every level.</summary>
        internal static class ProbeServices
        {
            public static ServiceProvider Build(LogRecorder recorder)
            {
                var services = new ServiceCollection()
                    .AddLogging(logging => logging.AddProvider(recorder).SetMinimumLevel(LogLevel.Trace))
                    .AddDispatcher()
                    .AddModuleHandlers(typeof(BillingModule));
                services.AddWolverine(options =>
                {
                    options.Durability.Mode = DurabilityMode.MediatorOnly;
                    options.Discovery.DisableConventionalDiscovery();
                    options.Discovery.IncludeAssembly(ModuleAssemblies.Of<BillingModule>("Application"));
                    options.DiscoverRequestHandlers();
                });
                var provider = services.BuildServiceProvider();

                // Wolverine's runtime is the hosted service a host would start.
                ((IHostedService)provider.GetRequiredService<IWolverineRuntime>()).StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                return provider;
            }
        }
        """;

    private const string InvoicePaid = """
        namespace Shop.Contracts.Billing;

        public sealed record InvoicePaidV1(string Number) : IntegrationEvent;
        """;

    private const string PaymentAttempts = """
        using System.Collections.Concurrent;

        namespace Shop.Modules.Billing.Application.Consumers;

        /// <summary>Every invoice number a consumer was handed, once per attempt.</summary>
        public sealed class PaymentAttempts
        {
            private readonly ConcurrentQueue<string> numbers = [];

            public void Record(string number) => numbers.Enqueue(number);

            public int Of(string number) => numbers.Count(recorded => recorded == number);
        }
        """;

    private const string ThrowingInvoicePaidConsumer = """
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Billing.Application.Consumers;

        public sealed class InvoicePaidConsumer(PaymentAttempts attempts)
        {
            public Task HandleAsync(InvoicePaidV1 message, CancellationToken cancellationToken)
            {
                Ensure.That(message).IsNotNull();

                attempts.Record(message.Number);
                Ensure.That(message.Number).Satisfies(number => number != "refused", "The number refused is refused.");
                return message.Number == "unpayable"
                    ? throw new InvalidOperationException("The payment provider is down.")
                    : Task.CompletedTask;
            }
        }
        """;

    private const string InvoiceSettled = """
        namespace Shop.Contracts.Billing;

        public sealed record InvoiceSettledV1(string Number) : IntegrationEvent;
        """;

    /// <summary>A consumer whose work, and whose failure, come after its first await.</summary>
    private const string InvoiceSettledConsumer = """
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Billing.Application.Consumers;

        public sealed class InvoiceSettledConsumer(PaymentAttempts attempts)
        {
            public const int DelayMilliseconds = 100;

            public async Task HandleAsync(InvoiceSettledV1 message, CancellationToken cancellationToken)
            {
                Ensure.That(message).IsNotNull();

                await Task.Delay(DelayMilliseconds, cancellationToken);
                attempts.Record(message.Number);
                if (message.Number == "unpayable")
                {
                    throw new InvalidOperationException("The payment provider is down.");
                }
            }
        }
        """;

    private const string ConsumerServices = """
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using Microsoft.Extensions.Logging;
        using Shop.BuildingBlocks.Modules;
        using Shop.Modules.Billing.Api;
        using Shop.Modules.Billing.Application.Consumers;
        using Wolverine;
        using Wolverine.ErrorHandling;
        using Wolverine.Runtime;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>
        /// Wolverine started in process with the module's consumers found as the host finds them, and their entries switched
        /// on as the host's messaging does, logging into the recorder at every level.
        /// </summary>
        internal static class ConsumerServices
        {
            public const int Retries = 2;

            public static ServiceProvider Build(
                LogRecorder recorder,
                DurabilityMode mode = DurabilityMode.MediatorOnly)
            {
                var services = new ServiceCollection()
                    .AddLogging(logging => logging.AddProvider(recorder).SetMinimumLevel(LogLevel.Trace))
                    .AddSingleton<PaymentAttempts>()
                    .AddDispatcher()
                    .AddModuleHandlers(typeof(BillingModule));
                services.AddWolverine(options =>
                {
                    options.Durability.Mode = mode;
                    options.Discovery.DisableConventionalDiscovery();
                    options.Discovery.CustomizeHandlerDiscovery(query => query.Includes.WithNameSuffix("Consumer"));
                    options.Discovery.IncludeAssembly(ModuleAssemblies.Of<BillingModule>("Application"));
                    options.DiscoverRequestHandlers();
                    options.OnAnyException().RetryTimes(Retries);
                    options.LogConsumers();
                });
                var provider = services.BuildServiceProvider();

                // Wolverine's runtime is the hosted service a host would start.
                ((IHostedService)provider.GetRequiredService<IWolverineRuntime>()).StartAsync(CancellationToken.None).GetAwaiter().GetResult();
                return provider;
            }
        }
        """;

    private const string ConsumerEntryTests = """
        using System.Diagnostics;
        using System.Globalization;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Contracts.Billing;
        using Shop.Modules.Billing.Application.Commands.RenameInvoice;
        using Shop.Modules.Billing.Application.Consumers;
        using Wolverine;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>
        /// Every consumer run Wolverine makes writes one entry and one Activity, and a consumer that throws still throws to
        /// Wolverine, which retries it.
        /// </summary>
        public sealed class ConsumerEntryTests
        {
            private const string Consumer = "Shop.Modules.Billing.Application.Consumers.InvoicePaidConsumer.HandleAsync(InvoicePaidV1)";
            private const string Rename = "Shop.Modules.Billing.Application.Commands.RenameInvoice.RenameInvoice";
            private const string Settled = "Shop.Modules.Billing.Application.Consumers.InvoiceSettledConsumer.HandleAsync(InvoiceSettledV1)";

            [Fact]
            public async Task A_consumer_writes_one_entry_at_information_and_one_activity()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .InvokeAsync(new InvoicePaidV1("2026-001"), TestContext.Current.CancellationToken);

                services.GetRequiredService<PaymentAttempts>().Of("2026-001").ShouldBe(1);
                var entry = recorder.UseCaseEntries(Consumer).ShouldHaveSingleItem();
                entry.Level.ShouldBe(LogLevel.Information);
                entry.Field("UseCaseKind").ShouldBe("Consumer");
                entry.Field("Outcome").ShouldBe("Succeeded");
                entry.Exception.ShouldBeNull();
                entry.Mentions("2026-001").ShouldBeFalse("The entry names the consumer, never the event's members.");

                var activity = activities.OfKind("Consumer").ShouldHaveSingleItem();
                activity.GetTagItem("use_case.kind").ShouldBe("Consumer");
                activity.GetTagItem("use_case.outcome").ShouldBe("Succeeded");
                activity.Status.ShouldBe(ActivityStatusCode.Unset);
            }

            [Fact]
            public async Task A_consumer_that_throws_writes_one_entry_at_error_per_run_and_wolverine_still_retries_it()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .InvokeAsync(new InvoicePaidV1("unpayable"), TestContext.Current.CancellationToken));

                var runs = services.GetRequiredService<PaymentAttempts>().Of("unpayable");
                runs.ShouldBe(ConsumerServices.Retries + 1);
                var entries = recorder.UseCaseEntries(Consumer);
                entries.Count.ShouldBe(runs);
                foreach (var entry in entries)
                {
                    entry.Level.ShouldBe(LogLevel.Error);
                    entry.Field("UseCaseKind").ShouldBe("Consumer");
                    entry.Field("Outcome").ShouldBe("Threw");
                    entry.Field("ErrorCode").ShouldBe(typeof(InvalidOperationException).FullName);
                    entry.Exception.ShouldBeOfType<InvalidOperationException>();
                }

                var consumerActivities = activities.OfKind("Consumer");
                consumerActivities.Count.ShouldBe(runs);
                consumerActivities.ShouldAllBe(activity => activity.Status == ActivityStatusCode.Error);
            }

            /// <summary>
            /// The host would answer a guard's exception with 400, but a consumer has no caller to answer: the run failed. The
            /// exception is not attached, since its message can quote the event.
            /// </summary>
            [Fact]
            public async Task A_consumer_that_throws_an_exception_mapped_to_a_status_writes_its_entry_at_error_with_the_status_and_without_the_exception()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await Should.ThrowAsync<GuardException>(() => scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .InvokeAsync(new InvoicePaidV1("refused"), TestContext.Current.CancellationToken));

                var entries = recorder.UseCaseEntries(Consumer);
                entries.Count.ShouldBe(ConsumerServices.Retries + 1);
                foreach (var entry in entries)
                {
                    entry.Level.ShouldBe(LogLevel.Error);
                    entry.Field("Outcome").ShouldBe("Threw");
                    entry.Field("ErrorCode").ShouldBe(typeof(GuardException).FullName);
                    entry.Field("Status").ShouldBe("400");
                    entry.Exception.ShouldBeNull();
                }

                activities.OfKind("Consumer").ShouldAllBe(activity => activity.Status == ActivityStatusCode.Error);
            }

            /// <summary>
            /// Every entry at every level, Wolverine's own included, for an event published to a queue as the host does: none
            /// holds a member of the event, whether its consumer ends, is retried or its message is given up on.
            /// </summary>
            [Fact]
            public async Task No_entry_of_any_logger_holds_a_member_of_a_published_event()
            {
                const string Person = "jane.doe@example.com";
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder, DurabilityMode.Solo);
                await using var scope = services.CreateAsyncScope();
                var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

                await bus.PublishAsync(new InvoicePaidV1(Person));
                await bus.PublishAsync(new InvoicePaidV1("unpayable"));

                await recorder.WaitForAsync(entries =>
                    entries.Any(entry => entry.Message.Contains("error queue", StringComparison.Ordinal))
                    && entries.Any(entry => entry.Field("UseCase") == Consumer && entry.Field("Outcome") == "Succeeded"));
                services.GetRequiredService<PaymentAttempts>().Of("unpayable").ShouldBe(ConsumerServices.Retries + 1);
                recorder.Entries.Where(entry => entry.Mentions(Person) || entry.Mentions("unpayable")).ShouldBeEmpty();
            }

            [Fact]
            public async Task A_consumer_that_awaits_writes_its_entry_and_ends_its_activity_after_its_work_has_completed()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .InvokeAsync(new InvoiceSettledV1("2026-001"), TestContext.Current.CancellationToken);

                services.GetRequiredService<PaymentAttempts>().Of("2026-001").ShouldBe(1);
                var entry = recorder.UseCaseEntries(Settled).ShouldHaveSingleItem();
                entry.Level.ShouldBe(LogLevel.Information);
                entry.Field("Outcome").ShouldBe("Succeeded");

                // Task.Delay is timer-driven and can end a fraction of a millisecond before a Stopwatch says it should
                // (99.87 ms for 100 ms, seen in CI), so the entry is checked against half the delay: an entry written
                // before the consumer's work ran would take about 0 ms.
                var afterItsWork = InvoiceSettledConsumer.DelayMilliseconds / 2.0;
                double.Parse(entry.Field("ElapsedMilliseconds").ShouldNotBeNull(), CultureInfo.InvariantCulture)
                    .ShouldBeGreaterThanOrEqualTo(afterItsWork);
                activities.OfKind("Consumer").ShouldHaveSingleItem().Duration
                    .ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(afterItsWork));
            }

            [Fact]
            public async Task A_consumer_that_throws_after_awaiting_writes_one_entry_at_error_per_run_and_wolverine_still_retries_it()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IMessageBus>()
                    .InvokeAsync(new InvoiceSettledV1("unpayable"), TestContext.Current.CancellationToken));

                var runs = services.GetRequiredService<PaymentAttempts>().Of("unpayable");
                runs.ShouldBe(ConsumerServices.Retries + 1);
                var entries = recorder.UseCaseEntries(Settled);
                entries.Count.ShouldBe(runs);
                foreach (var entry in entries)
                {
                    entry.Level.ShouldBe(LogLevel.Error);
                    entry.Field("Outcome").ShouldBe("Threw");
                    entry.Field("ErrorCode").ShouldBe(typeof(InvalidOperationException).FullName);
                    entry.Exception.ShouldBeOfType<InvalidOperationException>();
                }

                var consumerActivities = activities.OfKind("Consumer");
                consumerActivities.Count.ShouldBe(runs);
                consumerActivities.ShouldAllBe(activity => activity.Status == ActivityStatusCode.Error);
            }

            [Fact]
            public async Task A_request_through_wolverine_is_logged_once_and_not_also_as_a_consumer()
            {
                using var recorder = new LogRecorder();
                await using var services = ConsumerServices.Build(recorder);
                await using var scope = services.CreateAsyncScope();

                await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new RenameInvoice("March"), TestContext.Current.CancellationToken);

                recorder.Entries.Where(entry => entry.Field("UseCaseKind") is not null).ShouldHaveSingleItem().Field("UseCase").ShouldBe(Rename);
            }
        }
        """;

    private const string InvoiceVoided = """
        namespace Shop.Contracts.Billing;

        public sealed record InvoiceVoidedV1(string Number) : IntegrationEvent;
        """;

    private const string InvoicePaidConsumer = """
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Billing.Application.Consumers;

        public sealed class InvoicePaidConsumer
        {
            public static Task HandleAsync(InvoicePaidV1 message, CancellationToken cancellationToken)
            {
                Ensure.That(message).IsNotNull();
                return Task.CompletedTask;
            }
        }
        """;

    private const string ReceiptConsumer = """
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Billing.Application.Consumers;

        public sealed class ReceiptConsumer
        {
            public static void Handle(InvoicePaidV1 message) => Ensure.That(message).IsNotNull();
        }
        """;

    private const string InvoiceVoidedConsumer = """
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Billing.Application.Consumers;

        public sealed class InvoiceVoidedConsumer
        {
            public static Task HandleAsync(InvoiceVoidedV1 message, CancellationToken cancellationToken)
            {
                Ensure.That(message).IsNotNull();
                Ensure.That(message.Number).Satisfies(number => number != "refused", "The number refused is refused.");
                throw new InvalidOperationException("The carrier is down.");
            }
        }
        """;

    private const string DeliveredEventEntryTests = """
        using System.Diagnostics;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Contracts.Billing;
        using Shop.Modules.Billing.Application.Consumers;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>
        /// The in-process dispatcher writes one entry and one Activity for every consumer it hands an event to, and a consumer
        /// that throws still throws to the outbox, which keeps the message to try it again.
        /// </summary>
        public sealed class DeliveredEventEntryTests
        {
            private const string Paid = "Shop.Modules.Billing.Application.Consumers.InvoicePaidConsumer.HandleAsync(InvoicePaidV1)";
            private const string Receipt = "Shop.Modules.Billing.Application.Consumers.ReceiptConsumer.Handle(InvoicePaidV1)";
            private const string Voided = "Shop.Modules.Billing.Application.Consumers.InvoiceVoidedConsumer.HandleAsync(InvoiceVoidedV1)";

            private readonly IntegrationEventConsumers consumers = new([typeof(InvoicePaidConsumer).Assembly]);

            [Fact]
            public async Task A_delivered_event_writes_one_entry_at_information_and_one_activity_per_consumer()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = Services(recorder);

                await consumers.DeliverAsync(new InvoicePaidV1("2026-001"), services.GetRequiredService<IServiceScopeFactory>(), TestContext.Current.CancellationToken);

                foreach (var consumer in new[] { Paid, Receipt })
                {
                    var entry = recorder.UseCaseEntries(consumer).ShouldHaveSingleItem();
                    entry.Level.ShouldBe(LogLevel.Information);
                    entry.Field("UseCaseKind").ShouldBe("Consumer");
                    entry.Field("Outcome").ShouldBe("Succeeded");
                    entry.Exception.ShouldBeNull();
                    entry.Mentions("2026-001").ShouldBeFalse("The entry names the consumer, never the event's members.");
                }

                var consumerActivities = activities.OfKind("Consumer");
                consumerActivities.Count.ShouldBe(2);
                consumerActivities.ShouldAllBe(activity => activity.GetTagItem("use_case.outcome") as string == "Succeeded");
            }

            [Fact]
            public async Task A_consumer_that_throws_writes_one_entry_at_error_and_the_exception_still_reaches_the_outbox()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = Services(recorder);

                var thrown = await Should.ThrowAsync<InvalidOperationException>(() => consumers.DeliverAsync(
                    new InvoiceVoidedV1("2026-002"), services.GetRequiredService<IServiceScopeFactory>(), TestContext.Current.CancellationToken));

                thrown.StackTrace.ShouldNotBeNull().ShouldContain(nameof(InvoiceVoidedConsumer));
                var entry = recorder.UseCaseEntries(Voided).ShouldHaveSingleItem();
                entry.Level.ShouldBe(LogLevel.Error);
                entry.Field("UseCaseKind").ShouldBe("Consumer");
                entry.Field("Outcome").ShouldBe("Threw");
                entry.Field("ErrorCode").ShouldBe(typeof(InvalidOperationException).FullName);
                entry.Exception.ShouldBeSameAs(thrown);
                activities.OfKind("Consumer").ShouldHaveSingleItem().Status.ShouldBe(ActivityStatusCode.Error);
            }

            [Fact]
            public async Task A_consumer_that_throws_an_exception_mapped_to_a_status_writes_its_entry_at_error_with_the_status_and_without_the_exception()
            {
                using var activities = new ActivityRecorder();
                using var recorder = new LogRecorder();
                await using var services = Services(recorder);

                await Should.ThrowAsync<GuardException>(() => consumers.DeliverAsync(
                    new InvoiceVoidedV1("refused"), services.GetRequiredService<IServiceScopeFactory>(), TestContext.Current.CancellationToken));

                var entry = recorder.UseCaseEntries(Voided).ShouldHaveSingleItem();
                entry.Level.ShouldBe(LogLevel.Error);
                entry.Field("ErrorCode").ShouldBe(typeof(GuardException).FullName);
                entry.Field("Status").ShouldBe("400");
                entry.Exception.ShouldBeNull();
                activities.OfKind("Consumer").ShouldHaveSingleItem().Status.ShouldBe(ActivityStatusCode.Error);
            }

            private static ServiceProvider Services(LogRecorder recorder) =>
                new ServiceCollection()
                    .AddLogging(logging => logging.AddProvider(recorder).SetMinimumLevel(LogLevel.Trace))
                    .BuildServiceProvider();
        }
        """;

    private const string CustomerRegistered = """
        using Shop.DataClassification;

        namespace Shop.Contracts.Billing;

        public sealed record CustomerRegisteredV1(string CustomerNumber, [property: PersonalData] string Email) : IntegrationEvent;
        """;

    private const string InvoiceMail = """
        using Shop.DataClassification;

        namespace Shop.Modules.Billing.Application.Mailing;

        public sealed record InvoiceMail(string Number, [property: PersonalData] string Recipient);
        """;

    private const string InvoiceMailLog = """
        using Microsoft.Extensions.Logging;
        using Shop.DataClassification;

        namespace Shop.Modules.Billing.Application.Mailing;

        public static partial class InvoiceMailLog
        {
            [LoggerMessage(Level = LogLevel.Information, Message = "Mailed invoice {Number} to {Recipient}")]
            public static partial void Mailed(ILogger logger, string number, [PersonalData] string recipient);

            [LoggerMessage(Level = LogLevel.Information, Message = "Queued an invoice mail")]
            public static partial void Queued(ILogger logger, [LogProperties] InvoiceMail mail);
        }
        """;

    private const string PersonalDataTests = """
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using Microsoft.Extensions.Logging;
        using Shop.Modules.Billing.Application.Mailing;

        namespace Shop.Modules.Billing.Tests.UseCaseLogging;

        /// <summary>A value classified as personal data is erased from every entry logged through the service defaults, in every environment.</summary>
        public sealed class PersonalDataTests
        {
            private const string Recipient = "jane.doe@example.com";

            [Theory]
            [InlineData("Development")]
            [InlineData("Production")]
            public void A_personal_data_parameter_is_erased_and_the_rest_of_the_entry_kept(string environment)
            {
                using var recorder = new LogRecorder();
                using var host = Host(environment, recorder);
                var logger = host.Services.GetRequiredService<ILogger<PersonalDataTests>>();

                InvoiceMailLog.Mailed(logger, "2026-001", Recipient);

                var entry = recorder.Entries.ShouldHaveSingleItem();
                entry.Mentions(Recipient).ShouldBeFalse(entry.Message);
                entry.Mentions("2026-001").ShouldBeTrue(entry.Message);
            }

            [Theory]
            [InlineData("Development")]
            [InlineData("Production")]
            public void A_personal_data_member_of_a_logged_object_is_erased_and_the_rest_of_it_kept(string environment)
            {
                using var recorder = new LogRecorder();
                using var host = Host(environment, recorder);
                var logger = host.Services.GetRequiredService<ILogger<PersonalDataTests>>();
                var mail = new InvoiceMail("2026-001", Recipient);

                InvoiceMailLog.Queued(logger, mail);

                var entry = recorder.Entries.ShouldHaveSingleItem();
                entry.Mentions(Recipient).ShouldBeFalse(entry.Message);
                entry.Mentions("2026-001").ShouldBeTrue(entry.Message);
            }

            /// <summary>A host as the generated hosts build it, with the service defaults, logging into the recorder.</summary>
            private static IHost Host(string environment, LogRecorder recorder)
            {
                var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment });
                builder.AddServiceDefaults();
                builder.Logging.AddProvider(recorder).SetMinimumLevel(LogLevel.Trace);
                return builder.Build();
            }
        }
        """;

    /// <summary>
    /// Three configurations of Wolverine in one file: the first calls <c>LogConsumers()</c>, the second leaves it to a
    /// method of the file, the third does not call it.
    /// </summary>
    private const string MoreMessaging = """
        using Wolverine;

        namespace Microsoft.Extensions.DependencyInjection;

        public static class MoreMessaging
        {
            extension(IServiceCollection services)
            {
                /// <summary>Logged in place.</summary>
                public IServiceCollection AddLoggedMessaging() =>
                    services.AddWolverine(options =>
                    {
                        options.ServiceName = "logged";
                        options.LogConsumers();
                    });

                public IServiceCollection AddHandedOnMessaging() => services.AddWolverine(Configure);

                public IServiceCollection AddUnloggedMessaging() =>
                    services.AddWolverine(options => options.ServiceName = "unlogged");
            }

            private static void Configure(WolverineOptions options) => options.LogConsumers();
        }
        """;

    /// <summary>
    /// Configurations of Wolverine that turn conventional discovery off, none of them calling <c>LogConsumers()</c>: the
    /// first two include nothing, so no consumer can run there; each of the others can run one.
    /// </summary>
    private const string QuietMessaging = """
        using Shop.Modules.Billing.Application.Consumers;
        using Wolverine;

        namespace Microsoft.Extensions.DependencyInjection;

        public static class QuietMessaging
        {
            extension(IServiceCollection services)
            {
                public IServiceCollection AddStorageAlone() =>
                    services.AddWolverine(options =>
                    {
                        options.Discovery.DisableConventionalDiscovery();
                        options.NameTheStorage();
                    });

                public IServiceCollection AddQuietMessaging() => services.AddWolverine(KeepQuiet);

                public IServiceCollection AddOneConsumer() =>
                    services.AddWolverine(options =>
                        options.Discovery.DisableConventionalDiscovery().IncludeType<InvoicePaidConsumer>());

                public IServiceCollection AddConsumersElsewhere() =>
                    services.AddWolverine(options =>
                    {
                        options.Discovery.DisableConventionalDiscovery();
                        options.IncludeTheConsumers();
                    });

                public IServiceCollection AddEveryConsumer() =>
                    services.AddWolverine(options => options.Discovery.DisableConventionalDiscovery(false));

                public IServiceCollection AddMessagingWith(Action<WolverineOptions> configure) =>
                    services.AddWolverine(options =>
                    {
                        options.Discovery.DisableConventionalDiscovery();
                        configure(options);
                    });
            }

            private static void KeepQuiet(WolverineOptions options) => options.Discovery.DisableConventionalDiscovery();
        }
        """;

    /// <summary>What <see cref="QuietMessaging"/> hands its options to, in a file of its own: one method includes consumers, one does not.</summary>
    private const string MessagingParts = """
        using Shop.Modules.Billing.Application.Consumers;
        using Wolverine;

        namespace Microsoft.Extensions.DependencyInjection;

        public static class MessagingParts
        {
            extension(WolverineOptions options)
            {
                public void NameTheStorage() => options.ServiceName = "storage";

                public void IncludeTheConsumers() => options.Discovery.IncludeAssembly(typeof(InvoicePaidConsumer).Assembly);
            }
        }
        """;

    private const string CurrentUserTextTests = """
        using Shop.Host;

        namespace Shop.Architecture.Tests;

        public sealed class CurrentUserTextTests
        {
            [Fact]
            public void The_callers_text_leaves_their_name_out() =>
                new CurrentUser("jane.doe").ToString().ShouldBe("CurrentUser");
        }
        """;

    /// <summary>A file that names a module by an alias above its file-scoped namespace, which an enclosing namespace of that name would hide.</summary>
    private const string ComplianceAliasTests = """
        using Compliance = Shop.Modules.Compliance.Domain.Samples;

        namespace Shop.Architecture.Tests;

        public sealed class ComplianceAliasTests
        {
            [Fact]
            public void The_alias_names_the_modules_type() =>
                typeof(Compliance.Sample).Namespace.ShouldBe("Shop.Modules.Compliance.Domain.Samples");
        }
        """;

    private const string RecordersDirectory = "tests/Modules/Billing.Tests/UseCaseLogging";

    /// <summary>
    /// A generated project keeps its kernel dependency-free: the personal-data classification lives in a project of its own
    /// (owner decision 3), and the service defaults trace the use cases' source.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("lean-crud")]
    public void A_generated_project_classifies_personal_data_in_a_project_beside_a_kernel_without_dependencies(string profile)
    {
        using var project = new GeneratedProject(profile);

        File.Exists(Path.Combine(project.ProjectDirectory, "src", "DataClassification", "DataClassification.csproj")).ShouldBeTrue();
        File.ReadAllText(Path.Combine(project.ProjectDirectory, "Solution.slnx")).ShouldContain("src/DataClassification/DataClassification.csproj");
        var kernel = File.ReadAllText(Path.Combine(project.ProjectDirectory, "src", "Kernel", "Kernel.csproj"));
        kernel.ShouldNotContain("<PackageReference");
        kernel.ShouldNotContain("<ProjectReference");
        File.ReadAllText(Path.Combine(project.ProjectDirectory, "src", "ServiceDefaults", "Wiring", "Extensions.cs")).ShouldContain("\"Shop.UseCases\"");
    }

    /// <summary>No project of the generator's is named like a module a project may well have (#1093).</summary>
    [Fact]
    public void A_project_with_a_module_named_compliance_compiles_a_file_that_names_it_by_an_alias()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("compliance");
        project.Write("tests/Architecture.Tests/ComplianceAliasTests.cs", ComplianceAliasTests);

        project.Build("tests/Architecture.Tests");
    }

    /// <summary>
    /// <c>backend.mediator.hand-rolled</c>: every command and query writes one entry at the level its outcome has (owner
    /// decisions of 2026-12-09) and one Activity, and a handler's exception still reaches the caller as itself.
    /// </summary>
    [Fact]
    public void With_the_hand_rolled_mediator_every_command_and_query_writes_one_entry_at_its_level_and_one_activity()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        WriteRequests(project);
        project.Write($"{RecordersDirectory}/ProbeServices.cs", HandRolledServices);
        project.Write($"{RecordersDirectory}/UseCaseEntryTests.cs", UseCaseEntryTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// <c>backend.result-style.union</c>: every command and query writes the entry the case its result holds has, and a
    /// result nobody set the one of the 500 the host answers.
    /// </summary>
    [Fact]
    public void With_union_results_every_command_and_query_writes_the_entry_the_case_it_answers_with_has()
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.result-style=union");
        project.AddModule("billing");
        WriteRequests(project, InUnion);
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/SettleInvoice", SettleInvoice);
        project.Write($"{RecordersDirectory}/ProbeServices.cs", HandRolledServices);
        project.Write($"{RecordersDirectory}/UseCaseEntryTests.cs", InUnion(UseCaseEntryTests));
        project.Write($"{RecordersDirectory}/UnionEntryTests.cs", UnionEntryTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// The gate <c>UseCasesAreLoggedOnce</c> of both mediators reads what ADR-0025 puts on an Activity, not only that there
    /// is one; and <c>ConsumersAreLoggedOnce</c> reads the same and checks each configuration of Wolverine by itself.
    /// </summary>
    [Theory]
    [InlineData("backend.mediator=hand-rolled")]
    [InlineData("backend.mediator=wolverine")]
    public void The_gates_fail_on_an_activity_that_says_something_else_and_on_a_wolverine_configuration_without_logged_consumers(string mediator)
    {
        using var project = new GeneratedProject("saas-standard-react", mediator);
        var log = Path.Combine(project.ProjectDirectory, "src", "BuildingBlocks", "Messaging", "UseCaseLog.cs");
        File.WriteAllText(log, Replaced(
            File.ReadAllText(log),
            ("activity?.SetStatus(ActivityStatusCode.Error);", "activity?.SetTag(\"use_case.level\", level);"),
            ("activity?.SetTag(\"error.type\", code);", "activity?.SetTag(\"error.type\", \"unknown\");"),
            ("activity?.SetTag(\"use_case.outcome\", outcome);", "activity?.SetTag(\"use_case.outcome\", \"Ended\");"),
            ("activity?.SetTag(\"use_case.kind\", kind.ToString());", "activity?.SetTag(\"use_case.kind\", \"Request\");"),
            ("ThrewOutcome, code, status, ", "ThrewOutcome, code, null, ")));
        project.Write("src/Host/Wiring/MoreMessaging.cs", MoreMessaging);
        var onWolverine = mediator == "backend.mediator=wolverine";
        if (onWolverine)
        {
            var discovery = Path.Combine(project.ProjectDirectory, "src", "BuildingBlocks", "Messaging", "Wiring", "RequestHandlerDiscovery.cs");
            File.WriteAllText(discovery, Replaced(File.ReadAllText(discovery), ("LogLevel.None", "LogLevel.Error")));
        }

        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("A command whose handler throws: its Activity's status is Unset; expected Error.");
        output.ShouldContain("A command whose handler throws: its Activity's error.type is unknown; expected System.InvalidOperationException.");
        output.ShouldContain("A command whose handler throws: its Activity's use_case.outcome is Ended; expected Threw.");
        output.ShouldContain("A command whose handler throws: its Activity's use_case.kind is Request; expected Command.");
        output.ShouldContain("A query that succeeds: its Activity's use_case.kind is Request; expected Query.");
        output.ShouldContain("A command that fails with 404: its Activity's error.type is unknown; expected probe.refused.");
        output.ShouldContain("A command that fails with 500: its Activity's status is Unset; expected Error.");
        output.ShouldContain("answered with 409: the entry has no Status; the host answers the exception with one, so the entry carries it.");
        output.ShouldContain("answered with 409: its Activity's error.type is unknown; expected Npgsql.PostgresException.");
        if (onWolverine)
        {
            output.ShouldContain("A command whose handler throws wrote the request itself into an entry, with every member it has");
        }

        output.ShouldContain("A consumer run that throws: its Activity's status is Unset; expected Error.");
        output.ShouldContain("src/Host/Wiring/MoreMessaging.cs:20: AddWolverine starts Wolverine without LogConsumers()");
        output.ShouldNotContain("src/Host/Wiring/MoreMessaging.cs:11:");
        output.ShouldNotContain("src/Host/Wiring/MoreMessaging.cs:17:");
        output.ShouldNotContain("src/Host/Wiring/Messaging.cs");
    }

    /// <summary>
    /// <c>ConsumersAreLoggedOnce</c> asks no <c>LogConsumers()</c> of a configuration that can run no consumer (#1097): one
    /// that turns conventional discovery off and includes nothing, itself or in a method it hands its options to.
    /// </summary>
    [Fact]
    public void A_wolverine_configuration_that_can_run_no_consumer_needs_no_logged_consumers_and_one_that_includes_a_type_does()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Write("src/Contracts/Billing/InvoicePaidV1.cs", InvoicePaid);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/InvoicePaidConsumer.cs", InvoicePaidConsumer);
        project.Write("src/Host/Wiring/QuietMessaging.cs", QuietMessaging);
        project.Write("src/Host/Wiring/MessagingParts.cs", MessagingParts);
        project.Build("tests/Architecture.Tests");

        var (_, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        const string file = "src/Host/Wiring/QuietMessaging.cs";
        const string unlogged = "AddWolverine starts Wolverine without LogConsumers()";
        output.ShouldContain($"{file}:20: {unlogged}");
        output.ShouldContain($"{file}:24: {unlogged}");
        output.ShouldContain($"{file}:31: {unlogged}");
        output.ShouldContain($"{file}:34: {unlogged}");
        output.ShouldNotContain($"{file}:11: ");
        output.ShouldNotContain($"{file}:17: ");
    }

    /// <summary>
    /// <c>backend.mediator.wolverine</c>, with minimal results: the same entries and Activities for requests Wolverine
    /// invokes, read from the other result style.
    /// </summary>
    [Fact]
    public void With_the_wolverine_mediator_and_minimal_results_every_command_and_query_writes_one_entry_at_its_level_and_one_activity()
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.mediator=wolverine", "backend.result-style=minimal");
        project.AddModule("billing");
        WriteRequests(project);
        project.Write($"{RecordersDirectory}/ProbeServices.cs", WolverineServices);
        project.Write($"{RecordersDirectory}/UseCaseEntryTests.cs", UseCaseEntryTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// <c>backend.bus.library.wolverine</c>: every consumer run writes one entry (owner decision 1: Information) and one
    /// Activity; a consumer that throws writes one at Error per run and Wolverine still retries it; and a request Wolverine
    /// invokes for the mediator is logged once, not also as a consumer.
    /// </summary>
    [Fact]
    public void With_wolverine_messaging_every_consumer_run_writes_one_entry_and_a_consumer_that_throws_is_still_retried()
    {
        using var project = new GeneratedProject("saas-standard-react", "backend.mediator=wolverine");
        project.AddModule("billing");
        project.Write("src/Contracts/Billing/InvoicePaidV1.cs", InvoicePaid);
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/RenameInvoice", RenameInvoice);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/PaymentAttempts.cs", PaymentAttempts);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/InvoicePaidConsumer.cs", ThrowingInvoicePaidConsumer);
        project.Write("src/Contracts/Billing/InvoiceSettledV1.cs", InvoiceSettled);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/InvoiceSettledConsumer.cs", InvoiceSettledConsumer);
        WriteRecorders(project);
        project.Write($"{RecordersDirectory}/ConsumerServices.cs", ConsumerServices);
        project.Write($"{RecordersDirectory}/ConsumerEntryTests.cs", ConsumerEntryTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// <c>backend.bus.transport.none</c>: the in-process dispatcher writes one entry per consumer it hands an event to, and
    /// a consumer's exception still fails the delivery, so the outbox keeps the message to try again.
    /// </summary>
    [Fact]
    public void Without_a_broker_every_consumer_an_event_is_delivered_to_writes_one_entry_and_a_consumer_that_throws_still_fails_the_delivery()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Write("src/Contracts/Billing/InvoicePaidV1.cs", InvoicePaid);
        project.Write("src/Contracts/Billing/InvoiceVoidedV1.cs", InvoiceVoided);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/InvoicePaidConsumer.cs", InvoicePaidConsumer);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/ReceiptConsumer.cs", ReceiptConsumer);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/InvoiceVoidedConsumer.cs", InvoiceVoidedConsumer);
        WriteRecorders(project);
        project.Write($"{RecordersDirectory}/DeliveredEventEntryTests.cs", DeliveredEventEntryTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>
    /// <c>base.core</c>: a parameter or a logged object's member classified as personal data, in a module's Application,
    /// is erased from every entry logged through the service defaults, in every environment; Contracts can classify an
    /// event's member too.
    /// </summary>
    [Fact]
    public void A_value_classified_as_personal_data_is_erased_from_the_log_in_every_environment()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Write("src/Contracts/Billing/CustomerRegisteredV1.cs", CustomerRegistered);
        project.Write("src/Modules/Billing/Billing.Application/Mailing/InvoiceMail.cs", InvoiceMail);
        project.Write("src/Modules/Billing/Billing.Application/Mailing/InvoiceMailLog.cs", InvoiceMailLog);
        WriteRecorders(project);
        project.Write($"{RecordersDirectory}/PersonalDataTests.cs", PersonalDataTests);

        // The module's tests build a host with the service defaults, as the Host does.
        var tests = Path.Combine(project.ProjectDirectory, "tests", "Modules", "Billing.Tests", "Billing.Tests.csproj");
        var reference = """    <ProjectReference Include="../../../src/Modules/Billing/Billing.Api/Billing.Api.csproj" />""";
        var csproj = File.ReadAllText(tests);
        csproj.ShouldContain(reference);
        File.WriteAllText(tests, csproj.Replace(
            reference,
            reference + "\n" + """    <ProjectReference Include="../../../src/ServiceDefaults/ServiceDefaults.csproj" />""",
            StringComparison.Ordinal));
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary><c>base.core</c>: what <c>/me</c> answers names a person, so its text, which any log could take, does not.</summary>
    [Fact]
    public void The_text_of_the_current_user_leaves_the_name_out()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.Write("tests/Architecture.Tests/CurrentUserTextTests.cs", CurrentUserTextTests);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldBe(0, output);
    }

    private static string Replaced(string source, params (string Old, string New)[] edits)
    {
        foreach (var (old, @new) in edits)
        {
            source.ShouldContain(old);
            source = source.Replace(old, @new, StringComparison.Ordinal);
        }

        return source;
    }

    private static void WriteRequests(GeneratedProject project, Func<string, string>? style = null)
    {
        const string Application = "src/Modules/Billing/Billing.Application";
        project.Write($"{Application}/InvoiceRefused.cs", InvoiceRefused);
        foreach (var (folder, types) in new[]
        {
            ("Commands/RenameInvoice", RenameInvoice),
            ("Commands/RefuseInvoice", RefuseInvoice),
            ("Commands/BreakInvoice", BreakInvoice),
            ("Commands/HoldInvoice", HoldInvoice),
            ("Commands/ForgetInvoice", ForgetInvoice),
            ("Queries/FindInvoice", FindInvoice),
        })
        {
            project.WriteTypes($"{Application}/{folder}", style?.Invoke(types) ?? types);
        }

        WriteRecorders(project);
    }

    /// <summary>The requests and their tests as a union project writes them: a result is its value or its error, without a factory.</summary>
    private static string InUnion(string source) =>
        Regex.Replace(source, @"Result<string, ApiError>\.(?:Success|Failure)\(((?:[^()]|\([^()]*\))*)\)", "$1")
            .Replace("Task.FromResult(", "Task.FromResult<Result<string>>(", StringComparison.Ordinal)
            .Replace("Result<string, ApiError>", "Result<string>", StringComparison.Ordinal)
            .Replace(".IsSuccess.ShouldBeTrue()", ".Value.ShouldBeOfType<string>()", StringComparison.Ordinal)
            .Replace(".IsSuccess.ShouldBeFalse()", ".Value.ShouldBeAssignableTo<ApiError>()", StringComparison.Ordinal);

    /// <summary>A logger provider and an Activity listener in the module's tests, so they read what the use cases write.</summary>
    private static void WriteRecorders(GeneratedProject project)
    {
        project.Write($"{RecordersDirectory}/RecordedEntry.cs", RecordedEntry);
        project.Write($"{RecordersDirectory}/LogRecorder.cs", LogRecorder);
        project.Write($"{RecordersDirectory}/ActivityRecorder.cs", ActivityRecorder);
    }
}
