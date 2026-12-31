using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Fabric.Core.Choices;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// Generated projects are .NET 11 projects (#550): SDK 11.0.101, net11.0, and the 11.0.1 release of every ASP.NET
/// Core and EF Core package (#1135). A PostgreSQL project takes Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0 and EF Core
/// 11.0.1 like every other project, and no generated project depends on a prerelease package (#551).
/// </summary>
public sealed partial class GeneratedDotNetTests
{
    private const string Release = "11.0.1";
    private const string Npgsql = "11.0.0";

    private static readonly string[] EfCore =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.EntityFrameworkCore.Design",
        "Microsoft.EntityFrameworkCore.Relational",
        "Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore",
    ];

    public static TheoryData<string> Profiles => [.. Repository.Catalog.Profiles.Keys];

    public static TheoryData<string> PostgresProfiles => [.. Repository.ProfilesChoosing("backend.database", "postgres")];

    /// <summary>
    /// The PostgreSQL profiles whose modules have an EF Core migration: every one but an event-sourced module with physical
    /// CQRS, whose state is its event stream (the ef-core pack's sample migration is not written for it).
    /// </summary>
    public static TheoryData<string> PostgresProfilesWithMigrations => [.. Repository.ProfilesChoosing("backend.database", "postgres")
        .Where(profile => !(ModuleDefault(profile, "module.style") == "event-sourced" && ModuleDefault(profile, "module.cqrs") == "physical"))];

    public static TheoryData<string, string[]> AuthenticationPackages => new()
    {
        { "keycloak", ["Microsoft.AspNetCore.Authentication.JwtBearer", "Microsoft.AspNetCore.Mvc.Testing"] },
        { "entra-id", ["Microsoft.AspNetCore.Authentication.JwtBearer", "Microsoft.AspNetCore.Mvc.Testing"] },
        { "generic-oidc", ["Microsoft.AspNetCore.Authentication.JwtBearer", "Microsoft.AspNetCore.Mvc.Testing"] },
        { "none", ["Microsoft.AspNetCore.Mvc.Testing"] },
    };

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Every_profile_pins_SDK_11_and_targets_net11_0(string profile)
    {
        var files = Files(profile);

        ((string?)JsonNode.Parse(files["global.json"])!["sdk"]?["version"]).ShouldBe("11.0.101");
        files["README.md"].ShouldContain("- The .NET SDK 11.0.101 or a later 11.0 SDK (`global.json`)");
        files["Directory.Build.props"].ShouldContain("<TargetFramework>net11.0</TargetFramework>");
    }

    [Fact]
    public void No_pack_template_names_a_target_framework_other_than_net11_0()
    {
        var others = Directory.EnumerateFiles(Path.Combine(Repository.Root, "packs"), "*", SearchOption.AllDirectories)
            .SelectMany(path => TargetFrameworkName().Matches(File.ReadAllText(path))
                .Where(match => match.Value != "net11.0")
                .Select(match => $"{Path.GetRelativePath(Repository.Root, path)}: {match.Value}"))
            .ToList();

        others.ShouldBeEmpty();
    }

    [Fact]
    public void No_pack_runs_a_generated_project_in_a_dotnet_image_other_than_11_0()
    {
        var others = Directory.EnumerateFiles(Path.Combine(Repository.Root, "packs"), "*", SearchOption.AllDirectories)
            .SelectMany(path => DotNetImage().Matches(File.ReadAllText(path))
                .Where(match => match.Groups["tag"].Value != "11.0")
                .Select(match => $"{Path.GetRelativePath(Repository.Root, path)}: {match.Value}"))
            .ToList();

        others.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(PostgresProfiles))]
    public void A_postgres_profile_takes_Npgsql_11_0_0_and_EF_Core_11_0_1(string profile)
    {
        var versions = PackageVersions(Files(profile));

        versions["Npgsql.EntityFrameworkCore.PostgreSQL"].ShouldBe(Npgsql);
        foreach (var package in EfCore)
        {
            versions[package].ShouldBe(Release, package);
        }

        versions["Microsoft.AspNetCore.OpenApi"].ShouldBe(Release);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void No_profile_depends_on_a_prerelease_package(string profile)
    {
        PackageVersions(Files(profile))
            .Where(package => package.Value.Contains('-', StringComparison.Ordinal))
            .Select(package => $"{package.Key} {package.Value}")
            .ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(PostgresProfilesWithMigrations))]
    public void A_postgres_modules_migration_records_EF_Core_11_0_1(string profile)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule("billing");

        var recorded = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, "src", "Modules", "Billing"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Select(source => ProductVersion().Match(source))
            .Where(match => match.Success)
            .Select(match => match.Groups["version"].Value)
            .ToList();

        recorded.Count.ShouldBe(2, "the module's migration and its model snapshot");
        recorded.ShouldAllBe(version => version == Release);
    }

    [Fact]
    public void A_SQL_Server_project_takes_EF_Core_11_0_1()
    {
        var versions = PackageVersions(Files("lean-crud", "backend.database=sqlserver"));

        versions.ShouldNotContainKey("Npgsql.EntityFrameworkCore.PostgreSQL");
        foreach (var package in EfCore.Append("Microsoft.EntityFrameworkCore.SqlServer"))
        {
            versions[package].ShouldBe(Release, package);
        }
    }

    /// <summary>
    /// On net11.0, System.Security.Cryptography.Pkcs is part of the ASP.NET Core shared framework. BuildingBlocks
    /// references that framework, so the vulnerable copy SQL Server's provider asks for is pruned, and a reference to the
    /// package fails its build (NU1510). The AppHost does not reference that framework and keeps its override.
    /// </summary>
    [Fact]
    public void A_SQL_Server_project_overrides_System_Security_Cryptography_Pkcs_in_the_AppHost_alone()
    {
        var files = Files("lean-crud", "backend.database=sqlserver");

        PackageVersions(files)["System.Security.Cryptography.Pkcs"].ShouldBe(Release);
        files.Where(file => file.Key.EndsWith(".csproj", StringComparison.Ordinal) && file.Value.Contains("System.Security.Cryptography.Pkcs", StringComparison.Ordinal))
            .Select(file => file.Key)
            .ShouldBe(["src/AppHost/AppHost.csproj"]);
    }

    [Theory]
    [MemberData(nameof(AuthenticationPackages))]
    public void Every_authentication_option_takes_the_ASP_NET_Core_11_0_1_packages(string auth, string[] packages)
    {
        var versions = PackageVersions(Files("lean-crud", $"backend.auth={auth}"));

        foreach (var package in packages)
        {
            versions[package].ShouldBe(Release, package);
        }
    }

    [Fact]
    public void The_SignalR_client_is_the_11_0_1_release()
    {
        PackageVersions(Files("lean-crud", "frontend.realtime=signalr"))["Microsoft.AspNetCore.SignalR.Client"].ShouldBe(Release);
    }

    [Fact]
    public void The_dotnet_ef_tool_is_the_11_0_1_release_in_a_postgres_project_too()
    {
        var tools = JsonNode.Parse(Files("lean-crud")[".config/dotnet-tools.json"])!;

        ((string?)tools["tools"]?["dotnet-ef"]?["version"]).ShouldBe(Release);
    }

    private static string? ModuleDefault(string profile, string dimension) =>
        ChoiceResolver.Resolve(Repository.Catalog, profile, []).Choices!.ModuleDefaults.TryGetValue(dimension, out var options) ? options.Single() : null;

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }

    private static Dictionary<string, string> PackageVersions(Dictionary<string, string> files) =>
        PackageVersion().Matches(files["Directory.Packages.props"]).ToDictionary(match => match.Groups["id"].Value, match => match.Groups["version"].Value);

    [GeneratedRegex("""<PackageVersion Include="(?<id>[^"]+)" Version="(?<version>[^"]+)" />""")]
    private static partial Regex PackageVersion();

    [GeneratedRegex(@"\.HasAnnotation\(""ProductVersion"", ""(?<version>[^""]+)""\)")]
    private static partial Regex ProductVersion();

    [GeneratedRegex(@"mcr\.microsoft\.com/dotnet/[a-z-]+:(?<tag>[0-9][^""\s]*)")]
    private static partial Regex DotNetImage();

    [GeneratedRegex(@"\bnet\d+\.\d+\b")]
    private static partial Regex TargetFrameworkName();
}
