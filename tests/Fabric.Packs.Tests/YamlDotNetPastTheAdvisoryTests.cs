using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// #1025: YamlDotNet up to 18.1.1 has a known high-severity vulnerability (GHSA-r5w3-c3gf-w53h), and a generated
/// project's restore fails on it (NU1903 as an error). Aspire.Hosting 17.0.x still depends on 18.1.0, so the AppHost
/// references YamlDotNet itself: the pinned 18.1.2 then wins in the AppHost and in every test project that references
/// it, as the nearer reference.
/// </summary>
public sealed class YamlDotNetPastTheAdvisoryTests
{
    private const string Pin = "<PackageVersion Include=\"YamlDotNet\" Version=\"18.1.2\" />";

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-services-vue")]
    [InlineData("lean-crud")]
    public void A_generated_project_pins_YamlDotNet_past_the_advisory_and_its_AppHost_references_it(string profile)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, []);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);

        files["Directory.Packages.props"].ShouldContain(Pin);
        files["src/AppHost/AppHost.csproj"].ShouldContain("<PackageReference Include=\"YamlDotNet\" />");
    }

    [Fact]
    public void The_generator_pins_YamlDotNet_past_the_advisory()
    {
        File.ReadAllText(Path.Combine(Repository.Root, "Directory.Packages.props")).ShouldContain(Pin);
    }
}
