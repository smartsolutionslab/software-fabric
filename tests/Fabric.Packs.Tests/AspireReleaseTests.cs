using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// Generated projects take Aspire 17.0.2 (#562, #895, #1135): every Aspire package and the Aspire CLI that sets up its
/// bundle, in the packs and in this repository's own workflows, which set the bundle up for the projects they generate.
/// The AppHost is a plain <c>Microsoft.NET.Sdk</c> project that references <c>Aspire.Hosting.AppHost</c> and
/// <c>Aspire.Hosting.Dotnet</c>; Aspire 17 makes the AppHost SDK obsolete. Community Toolkit integrations are versioned
/// on their own and are not Aspire's: they take 17.0.2, the newest stable (#1135). Every Microsoft.Extensions
/// package takes 11.1.0 (#574, #1135), the AI packages included; the one exception is the EF Core health check, which moves
/// with EF Core (see <see cref="GeneratedDotNetTests"/>).
/// </summary>
public sealed partial class AspireReleaseTests
{
    private const string Aspire = "17.0.2";
    private const string CommunityToolkit = "17.0.2";
    private const string Extensions = "11.1.0";
    private const string EfCoreHealthCheck = "Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore";
    private const string EfCore = "11.0.1";

    private static readonly string[] ExtensionsPackages =
    [
        "Microsoft.Extensions.Http.Resilience",
        "Microsoft.Extensions.ServiceDiscovery",
        "Microsoft.Extensions.TimeProvider.Testing",
    ];

    private static readonly string[] Scanned = ["packs", ".github"];

    public static TheoryData<string> Profiles => [.. Repository.Catalog.Profiles.Keys];

    [Fact]
    public void No_pack_or_workflow_names_an_Aspire_version_other_than_17_0_2()
    {
        var others = Scanned
            .SelectMany(directory => Directory.EnumerateFiles(Path.Combine(Repository.Root, directory), "*", SearchOption.AllDirectories))
            .SelectMany(path => AspireVersion().Matches(File.ReadAllText(path))
                .Where(match => match.Groups["version"].Value != Aspire)
                .Select(match => $"{Path.GetRelativePath(Repository.Root, path)}: {match.Value}"))
            .ToList();

        others.ShouldBeEmpty();
    }

    [Fact]
    public void No_pack_pins_a_Microsoft_Extensions_package_at_a_version_other_than_11_1_0_or_EF_Cores()
    {
        var others = Directory.EnumerateFiles(Path.Combine(Repository.Root, "packs"), "*", SearchOption.AllDirectories)
            .SelectMany(path => ExtensionsVersion().Matches(File.ReadAllText(path))
                .Where(match => match.Groups["version"].Value != (match.Groups["id"].Value == EfCoreHealthCheck ? EfCore : Extensions))
                .Select(match => $"{Path.GetRelativePath(Repository.Root, path)}: {match.Value}"))
            .ToList();

        others.ShouldBeEmpty();
    }

    [Fact]
    public void No_pack_pins_a_Community_Toolkit_integration_at_a_version_other_than_17_0_2()
    {
        var packages = Directory.EnumerateFiles(Path.Combine(Repository.Root, "packs"), "*", SearchOption.AllDirectories)
            .SelectMany(path => CommunityToolkitVersion().Matches(File.ReadAllText(path))
                .Select(match => (Path: Path.GetRelativePath(Repository.Root, path), Match: match)))
            .ToList();

        packages.ShouldNotBeEmpty();
        packages.Where(package => package.Match.Groups["version"].Value != CommunityToolkit)
            .Select(package => $"{package.Path}: {package.Match.Value}")
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Every_profile_takes_Aspire_17_0_2_the_Community_Toolkit_17_0_2_and_Microsoft_Extensions_11_1_0(string profile)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, []);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);
        var versions = PackageVersion().Matches(files["Directory.Packages.props"])
            .ToDictionary(match => match.Groups["id"].Value, match => match.Groups["version"].Value);

        foreach (var package in ExtensionsPackages)
        {
            versions[package].ShouldBe(Extensions, package);
        }

        versions.Where(version => version.Key.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))
            .ShouldAllBe(version => version.Value == (version.Key == EfCoreHealthCheck ? EfCore : Extensions));

        versions.Where(version => version.Key.StartsWith("Aspire.", StringComparison.Ordinal))
            .ShouldAllBe(version => version.Value == Aspire);
        versions.Where(version => version.Key.StartsWith("CommunityToolkit.Aspire.", StringComparison.Ordinal))
            .ShouldAllBe(version => version.Value == CommunityToolkit);
        versions["Aspire.Hosting.AppHost"].ShouldBe(Aspire);
        versions["Aspire.Hosting.Dotnet"].ShouldBe(Aspire);

        var appHost = files["src/AppHost/AppHost.csproj"];
        appHost.ShouldStartWith("<Project Sdk=\"Microsoft.NET.Sdk\">");
        appHost.ShouldContain("<PackageReference Include=\"Aspire.Hosting.AppHost\" />");
        appHost.ShouldContain("<PackageReference Include=\"Aspire.Hosting.Dotnet\" />");
        files[".github/workflows/ci.yml"].ShouldContain($"aspire.cli@{Aspire} ");
    }

    [GeneratedRegex("""<PackageVersion Include="(?<id>[^"]+)" Version="(?<version>[^"]+)" />""")]
    private static partial Regex PackageVersion();

    [GeneratedRegex("""(?<![\w.])(?:Aspire\.[A-Za-z.]+" Version="|Aspire\.AppHost\.Sdk/|aspire\.cli@)(?<version>[0-9][^"\s]*)""")]
    private static partial Regex AspireVersion();

    [GeneratedRegex("""Include="CommunityToolkit\.Aspire\.[A-Za-z.]+" Version="(?<version>[^"]+)""")]
    private static partial Regex CommunityToolkitVersion();

    [GeneratedRegex("""(?:Include="(?<id>Microsoft\.Extensions\.[A-Za-z.]+)" Version="|"microsoft\.extensions\.[a-z.]+": \{\s*"version": ")(?<version>[0-9][^"]*)""")]
    private static partial Regex ExtensionsVersion();
}
