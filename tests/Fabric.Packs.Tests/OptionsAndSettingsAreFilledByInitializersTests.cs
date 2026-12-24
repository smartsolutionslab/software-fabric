using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// #937: an options or settings type (<c>*Options</c>, <c>*Settings</c>) under <c>src/</c> takes no constructor
/// parameters and sets its properties with <c>init</c>, never <c>set</c>: an object initializer fills it. The base's
/// architecture rule <c>OptionsAndSettingsAreFilledByInitializers</c> names each one that does not, report-only until
/// fabric 0.13.0 like <c>ConstructorsThatOnlyAssignArePrimary</c> (ADR-0021). What the generator writes meets it; the
/// templates are checked by <see cref="ConstructorsThatOnlyAssignArePrimaryTests"/>.
/// </summary>
public sealed class OptionsAndSettingsAreFilledByInitializersTests
{
    private const string Rule = "OptionsAndSettingsAreFilledByInitializers";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probes = "src/Modules/Billing/Billing.Domain/Probes";

    [Fact]
    public void The_rule_is_report_only_until_the_next_minor_release()
    {
        var gate = Repository.Packs.Packs["base.core"].Gates
            .Where(gate => gate.File == $"templates/tests/{Rule}.cs.sbn")
            .ShouldHaveSingleItem();

        gate.Kind.ShouldBe(Core.Packs.GateKind.ArchitectureTest);
        gate.EnforcedFrom.ShouldBe("0.13.0");
    }

    [Fact]
    public void AGENTS_md_names_the_rule()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", []);
        generated.Errors.ShouldBeEmpty();

        generated.Files.Single(file => file.Path == "AGENTS.md").Content.ShouldContain(Rule);
    }

    /// <summary>
    /// The gate is tested by breaking its rule in a generated project: an options record with parameters, a settings
    /// class with a constructor that takes them, one with a <c>set</c> accessor, one with a get-only auto-property
    /// without an initializer and one whose init property is neither required nor defaulted are reported, as a skipped
    /// test until 0.13.0, and fail the run once <c>fabric.yaml</c> records that release; a settings type of
    /// <c>required</c> and defaulted <c>init</c> properties, a fixed or computed property and a type of another name are
    /// never named.
    /// </summary>
    [Fact]
    public void The_rule_reports_an_options_or_settings_type_not_filled_by_an_initializer_and_fails_from_the_release_that_enforces_it()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Write($"{Probes}/ProbeOptions.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed record ProbeOptions(string Name);

            """);
        project.Write($"{Probes}/ProbeConstructedSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeConstructedSettings
            {
                public ProbeConstructedSettings(string name)
                {
                    Name = name.Trim();
                }

                public string Name { get; }
            }

            """);
        project.Write($"{Probes}/ProbeMutableSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeMutableSettings
            {
                public string Name { get; set; } = string.Empty;
            }

            """);
        project.Write($"{Probes}/ProbeFixedSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeFixedSettings
            {
                public int Port { get; }

                public string Section { get; } = "Probe";

                public string Shouted => Section.ToUpperInvariant();
            }

            """);
        project.Write($"{Probes}/ProbeOptionalSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeOptionalSettings
            {
                public int Port { get; init; }
            }

            """);
        project.Write($"{Probes}/ProbeCheckedSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeCheckedSettings
            {
                public int Port { get; init => field = Math.Max(0, value); }
            }

            """);
        project.Write($"{Probes}/ProbeBackedSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeBackedSettings
            {
                private readonly int port = 25;

                public int Port
                {
                    get => port;
                    init => port = Math.Max(1, value);
                }
            }

            """);
        project.Write($"{Probes}/IProbeRetrySettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public interface IProbeRetrySettings
            {
                int Retries { get; init; }

                int Limit { get; }
            }

            """);
        project.Write($"{Probes}/ProbeConfigurationBase.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public abstract class ProbeConfigurationBase
            {
                public int Retries { get; set; } = 3;
            }

            """);
        project.Write($"{Probes}/ProbeDerivedSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeDerivedSettings : ProbeConfigurationBase, IProbeRetrySettings
            {
                public int Limit { get; init; } = 5;

                int IProbeRetrySettings.Retries { get => Retries; init => Retries = value; }
            }

            """);
        project.Write($"{Probes}/IProbeDefaults.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public abstract class IProbeDefaults
            {
                public int Timeout { get; set; } = 30;
            }

            """);
        project.Write($"{Probes}/ProbeDefaultedSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeDefaultedSettings : IProbeDefaults
            {
            }

            """);
        project.Write($"{Probes}/IProbeClock.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public interface IProbeClock
            {
                DateTimeOffset Now { get; }
            }

            """);
        project.Write("src/Modules/Billing/Billing.Application/Probes/IProbeClock.cs", """
            namespace Shop.Modules.Billing.Application.Probes;

            public abstract class IProbeClock
            {
            }

            """);
        project.Write($"{Probes}/ProbeClockSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeClockSettings : IProbeClock
            {
                public DateTimeOffset Now { get; init; } = DateTimeOffset.UnixEpoch;
            }

            """);
        project.Write($"{Probes}/ProbeAliasedSettings.cs", """
            using Contract = Shop.Modules.Billing.Domain.Probes.IProbeClock;

            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeAliasedSettings : Contract
            {
                public DateTimeOffset Now { get; init; } = DateTimeOffset.UnixEpoch;
            }

            """);
        project.Write($"{Probes}/ProbeInitSettings.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeInitSettings
            {
                public required string Name { get; init; }

                public int Retries { get; init; } = 3;

                public string? Proxy { get; init; }

                public System.Nullable<int> Timeout { get; init; }
            }

            """);
        project.Write($"{Probes}/ProbeMutable.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeMutable
            {
                public string Name { get; set; } = string.Empty;
            }

            """);
        project.Build();

        RecordGenerator(project, "generator: 0.12.0");
        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: output);
        string[] findings =
        [
            $"{Probes}/ProbeOptions.cs:3: ProbeOptions takes its values as constructor parameters",
            $"{Probes}/ProbeConstructedSettings.cs:3: ProbeConstructedSettings takes its values as constructor parameters",
            $"{Probes}/ProbeMutableSettings.cs:3: ProbeMutableSettings.Name has a set accessor",
            $"{Probes}/ProbeFixedSettings.cs:3: ProbeFixedSettings.Port has no init accessor",
            $"{Probes}/ProbeOptionalSettings.cs:3: ProbeOptionalSettings.Port is neither required nor given a default",
            $"{Probes}/ProbeCheckedSettings.cs:3: ProbeCheckedSettings.Port is neither required nor given a default",
            $"{Probes}/ProbeDerivedSettings.cs:3: ProbeDerivedSettings derives from ProbeConfigurationBase",
            $"{Probes}/ProbeDefaultedSettings.cs:3: ProbeDefaultedSettings derives from IProbeDefaults",
        ];
        foreach (var finding in findings)
        {
            output.ShouldContain(finding, customMessage: output);
        }

        output.ShouldNotContain("ProbeInitSettings.cs", customMessage: output);
        output.ShouldNotContain("ProbeClockSettings.cs", customMessage: output);
        output.ShouldNotContain("ProbeAliasedSettings.cs", customMessage: output);
        output.ShouldNotContain("IProbeRetrySettings", customMessage: output);
        output.ShouldNotContain("ProbeBackedSettings.cs", customMessage: output);
        output.ShouldNotContain("ProbeFixedSettings.Section", customMessage: output);
        output.ShouldNotContain("ProbeFixedSettings.Shouted", customMessage: output);
        output.ShouldNotContain("ProbeMutable.cs", customMessage: output);

        RecordGenerator(project, "generator: 0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain(findings[0], customMessage: enforced);
    }

    /// <summary>The generated rule finds nothing in what the generator writes, with each option that writes such a type.</summary>
    [Theory]
    [InlineData("saas-standard-react", "backend.email=smtp")]
    [InlineData("saas-ai-react", "")]
    public void A_generated_project_meets_the_rule_without_a_report(
        string profile,
        string overrides)
    {
        using var project = new GeneratedProject(profile, overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        project.AddModule("billing");
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldNotContain($"Rule_holds(rule: \"{Rule}\")", customMessage: output);
    }

    private static void RecordGenerator(
        GeneratedProject project,
        string line)
    {
        var path = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        var lines = File.ReadAllLines(path);
        lines.Count(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal) ? line : recorded));
    }
}
