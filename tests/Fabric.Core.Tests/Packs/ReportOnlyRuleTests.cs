using System.Reflection;
using Fabric.Core.Catalog;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Core.Tests.Packs;

/// <summary>
/// ADR-0021: a rule existing projects cannot meet at once ships report-only for one minor release, and fails from the
/// release its gate names on.
/// </summary>
public class ReportOnlyRuleTests
{
    private static readonly string GeneratorVersion =
        typeof(PackLoader).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    [Theory]
    [InlineData("0.12.0-dev", "0.13.0", true)]
    [InlineData("0.12.0", "0.13.0", true)]
    [InlineData("0.13.0-dev", "0.13.0", true)]
    [InlineData("0.13.0", "0.13.0", false)]
    [InlineData("0.13.1", "0.13.0", false)]
    [InlineData("0.14.0-dev", "0.13.0", false)]
    [InlineData("1.0.0", "0.13.0", false)]
    [InlineData("0.9.0", "0.13.0", true)]
    public void A_version_is_before_a_release_by_semver_precedence(string version, string release, bool before)
    {
        Releases.IsBefore(version, release).ShouldBe(before);
    }

    [Theory]
    [InlineData("0.14.0", "0.14.0-dev", true)]
    [InlineData("0.15.0", "0.14.0", true)]
    [InlineData("0.15.0-dev", "0.14.0", true)]
    [InlineData("0.14.0-dev", "0.14.0", false)]
    [InlineData("0.14.0", "0.14.0", false)]
    [InlineData("0.9.0", "0.14.0", false)]
    [InlineData("nightly", "0.14.0", false)]
    public void A_release_is_newer_than_its_development_build_and_what_is_no_version_is_never_newer(string version, string other, bool newer)
    {
        Releases.IsNewer(version, other).ShouldBe(newer);
    }

    [Theory]
    [InlineData("0.12.0-dev", "0.13.0")]
    [InlineData("0.12.0", "0.13.0")]
    [InlineData("0.12.3", "0.13.0")]
    [InlineData("1.4.0", "1.5.0")]
    public void The_next_minor_release_of_a_version_is_its_minor_plus_one(string version, string next)
    {
        Releases.NextMinor(version).ShouldBe(next);
    }

    [Fact]
    public void Every_report_only_rule_of_the_repository_packs_fails_from_the_next_minor_release_at_the_latest()
    {
        var catalog = CatalogReader.ReadFile(RepositoryRoot.File("catalog", "catalog.yaml"));
        var packs = PackLoader.Load(RepositoryRoot.File("packs"), catalog).Packs.Values;
        var latest = Releases.NextMinor(GeneratorVersion);

        var heldBack = packs
            .SelectMany(pack => pack.Gates
                .Where(gate => gate.EnforcedFrom is { } release && Releases.IsBefore(latest, release))
                .Select(gate => $"{pack.Option}: {gate.File} is enforced from {gate.EnforcedFrom}"))
            .ToList();

        heldBack.ShouldBeEmpty(
            $"a rule is report-only for one minor release (ADR-0021), so fabric {GeneratorVersion} may hold one back until {latest} at the latest: " +
            string.Join("; ", heldBack));
    }
}
