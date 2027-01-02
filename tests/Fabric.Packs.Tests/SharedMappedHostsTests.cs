using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// #926 T2: the rules of a generated project's tests/Architecture.Tests that read a host's services (its endpoint table,
/// its registrations) take it from <c>MappedHosts</c> of base.core, which builds each host once per entry point and
/// environment for the whole run: every endpoint mapped, nothing started. The settings such a host needs present, never
/// reached (the database's and the broker's connection strings, the identity provider's authority), come through the
/// slot <c>tests.architecture.host-settings</c>, filled by the packs that own them, so no rule keeps a copy.
/// </summary>
public sealed class SharedMappedHostsTests
{
    private const string ArchitectureTests = "tests/Architecture.Tests/";

    private const string MappedHostsFile = ArchitectureTests + "MappedHosts.cs";

    private const string HostSettings = "tests.architecture.host-settings";

    /// <summary>
    /// The one rule that builds a host of its own: it serves requests through the web server, with a probe in the
    /// pipeline, which a shared host with nothing started cannot do. Its settings still come from
    /// <c>MappedHosts.Configure</c>.
    /// </summary>
    private const string ServedHostRule = "packs/backend/database/postgres/templates/LostConcurrentWritesAnswer409.cs.sbn";

    /// <summary>
    /// No pack template written into tests/Architecture.Tests, but MappedHosts.cs, builds a host
    /// (<c>WebApplicationFactory</c>) or writes a host setting (<c>UseSetting</c>, an auth pack's
    /// <c>unstarted_host_settings</c>); the served-host rule only builds one, configured by <c>MappedHosts.Configure</c>.
    /// </summary>
    [Fact]
    public void Architecture_rule_templates_build_no_host_and_copy_no_host_settings()
    {
        var root = Repository.Root;
        List<string> ownHost = [];
        List<string> ownSettings = [];
        foreach (var (template, target) in Repository.Packs.Packs.Values
            .SelectMany(pack => pack.Files.Select(file => (
                Template: Path.GetRelativePath(root, Path.Combine(pack.Directory, file.Template)).Replace('\\', '/'),
                file.Target)))
            .Where(file => file.Target.StartsWith(ArchitectureTests, StringComparison.Ordinal) && file.Target.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => file.Target != MappedHostsFile)
            .Distinct()
            .OrderBy(file => file.Template, StringComparer.Ordinal))
        {
            var source = File.ReadAllText(Path.Combine(root, template));
            var buildsHost = source.Contains("WebApplicationFactory<", StringComparison.Ordinal);
            var servesTheSharedHost = template == ServedHostRule && source.Contains("MappedHosts.Configure(", StringComparison.Ordinal);
            if (buildsHost && !servesTheSharedHost)
            {
                ownHost.Add(template);
            }

            if (source.Contains("UseSetting(", StringComparison.Ordinal) || source.Contains("unstarted_host_settings", StringComparison.Ordinal))
            {
                ownSettings.Add(template);
            }
        }

        var findings = string.Join(
            Environment.NewLine,
            [
                $"{ownHost.Count} templates of {ArchitectureTests} build a host themselves; read MappedHosts.Of instead:",
                .. ownHost,
                $"{ownSettings.Count} templates of {ArchitectureTests} write host settings themselves; fill the slot {HostSettings} instead:",
                .. ownSettings,
            ]);
        (ownHost.Count + ownSettings.Count).ShouldBe(0, findings);
    }

    /// <summary>
    /// base.core opens the slot, and the packs whose settings a host needs fill it: each database, each broker and each
    /// identity provider.
    /// </summary>
    [Fact]
    public void The_packs_that_own_a_host_setting_fill_the_host_settings_slot()
    {
        Repository.Packs.Packs["base.core"].DeclaredSlots.Select(slot => slot.Slot).ShouldContain(HostSettings);

        var filling = Repository.Packs.Packs.Values
            .Where(pack => pack.Slots.Any(slot => slot.Slot == HostSettings))
            .Select(pack => pack.Option)
            .Order(StringComparer.Ordinal)
            .ToList();

        filling.ShouldBe(
            [
                "backend.auth.entra-id",
                "backend.auth.generic-oidc",
                "backend.auth.keycloak",
                "backend.bus.transport.azure-service-bus",
                "backend.bus.transport.kafka",
                "backend.bus.transport.rabbitmq",
                "backend.database.postgres",
                "backend.database.sqlserver",
            ]);
    }

    /// <summary>
    /// A generated project's MappedHosts.cs caches its hosts and carries the settings of what was chosen, and nothing
    /// else under tests/Architecture.Tests sets one.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react", new string[0], new[] { "\"ConnectionStrings:database\"", "\"amqp://localhost\"", "\"Authentication:Authority\"" }, new[] { "\"Messaging:Queue\"" })]
    [InlineData("saas-services-vue", new string[0], new[] { "\"ConnectionStrings:database\"", "\"amqp://localhost\"", "\"Messaging:Queue\"", "\"Authentication:Authority\"" }, new string[0])]
    [InlineData("industrial-event-driven-mfe", new string[0], new[] { "\"localhost:9092\"" }, new[] { "\"Messaging:ConsumerGroup\"" })]
    [InlineData("lean-crud", new[] { "backend.auth=none", "backend.database=sqlserver" }, new[] { "\"ConnectionStrings:database\"" }, new[] { "\"ConnectionStrings:messaging\"", "\"Authentication:" })]
    public void A_generated_project_builds_its_hosts_once_with_the_settings_of_its_choices(
        string profile,
        string[] overrides,
        string[] present,
        string[] absent)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);

        files.ContainsKey(MappedHostsFile).ShouldBeTrue($"{profile} has no {MappedHostsFile}");
        var mapped = files[MappedHostsFile];
        mapped.ShouldMatch(@"static\s+class\s+MappedHosts\b");
        mapped.ShouldMatch(@"public\s+static\s+IServiceProvider\s+Of\(");
        mapped.ShouldMatch(@"public\s+static\s+void\s+Configure\(");
        mapped.ShouldContain("Lazy<");
        foreach (var setting in present)
        {
            mapped.ShouldContain(setting, customMessage: $"{profile}: {setting}");
        }

        foreach (var setting in absent)
        {
            mapped.ShouldNotContain(setting, customMessage: $"{profile}: {setting}");
        }

        files.Where(file => file.Key.StartsWith(ArchitectureTests, StringComparison.Ordinal) && file.Key != MappedHostsFile)
            .Where(file => file.Value.Contains("UseSetting(", StringComparison.Ordinal))
            .Select(file => file.Key)
            .ShouldBeEmpty("only MappedHosts.cs writes host settings");
    }

    /// <summary>
    /// In a generated project, asking <c>MappedHosts</c> twice for the same entry point and environment returns the
    /// same host's services; another environment gets a host of its own. A probe rule reports what it saw.
    /// </summary>
    [Fact]
    public void A_host_is_built_once_per_entry_point_and_environment()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.Write(ArchitectureTests + "Rules/MappedHostsProbe.cs", """
            using Microsoft.Extensions.Hosting;

            namespace Shop.Architecture.Tests.Rules;

            public sealed class MappedHostsProbe : IArchitectureRule
            {
                public string Description => "MappedHosts builds a host once.";

                public IEnumerable<string> Violations(ArchitectureModel model)
                {
                    var development = MappedHosts.Of(typeof(Program), Environments.Development);
                    var again = MappedHosts.Of(typeof(Program), Environments.Development);
                    var production = MappedHosts.Of(typeof(Program), Environments.Production);
                    var twice = ReferenceEquals(development, again) ? "one host" : "two hosts";
                    var other = ReferenceEquals(development, production) ? "the same host" : "its own host";
                    return [$"probe: Development twice, {twice}; Production, {other}"];
                }
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests + "Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("probe: Development twice, one host; Production, its own host", customMessage: output);
        output.ShouldNotContain("Rule_holds(rule: \"EveryEndpointDeclaresItsAuthorization\")", customMessage: output);
        output.ShouldNotContain("Rule_holds(rule: \"EveryEndpointPolicyIsRegisteredByItsModule\")", customMessage: output);
    }
}
