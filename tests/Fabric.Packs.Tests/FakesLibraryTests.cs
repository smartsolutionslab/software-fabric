using System.Text.Json;
using System.Text.RegularExpressions;
using Fabric.Core.Choices;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// <c>tests/Fakes</c> is a class library, <c>tests/Fakes/Fakes.csproj</c>, in the namespace <c>&lt;ns&gt;.Tests.Fakes</c>
/// (#926): a project generated with a fake has it, every project using a fake references it instead of compiling the
/// fakes' files itself, and the test framework's runner stays out of it, since it is no test project.
/// </summary>
public sealed partial class FakesLibraryTests
{
    private const string Library = "tests/Fakes/Fakes.csproj";

    private const string Fakes = "tests/Fakes/";

    private const string Module = "billing";

    private const string IsNoTestProject = "Condition=\"'$(IsTestProject)' != 'false'\"";

    /// <summary>Every profile and every combination of the matrix, each with a module, generated once for the tests that look at all of them.</summary>
    private static readonly Lazy<List<(string Name, Dictionary<string, string> Files)>> Domain = new(Generate);

    public static TheoryData<string, string> RunnerItems { get; } = new()
    {
        { "xunit", "<PackageReference Include=\"xunit.v3\" " + IsNoTestProject + " />" },
        { "xunit", "<Using Include=\"Xunit\" " + IsNoTestProject + " />" },
        { "nunit", "<PackageReference Include=\"NUnit3TestAdapter\" " + IsNoTestProject + " />" },
        { "nunit", "<Using Include=\"NUnit.Framework\" " + IsNoTestProject + " />" },
        { "tunit", "<PackageReference Include=\"TUnit.Engine\" " + IsNoTestProject + " />" },
        { "tunit", "<Using Include=\"TUnit.Core\" " + IsNoTestProject + " />" },
    };

    [Fact]
    public void Both_integration_options_give_the_same_fakes_library_in_the_tests_namespace()
    {
        var aspire = Files("saas-standard-react", "backend.test.integration=aspire-fixture");
        var containers = Files("saas-standard-react", "backend.test.integration=testcontainers");

        aspire.ShouldContainKey(Library);
        containers.ShouldContainKey(Library);
        containers[Library].ShouldBe(aspire[Library]);
        var library = aspire[Library];
        library.ShouldContain("<RootNamespace>Shop.Tests.Fakes</RootNamespace>");
        library.ShouldContain("<OutputType>Library</OutputType>");
        library.ShouldContain("<IsTestProject>false</IsTestProject>");
        library.ShouldContain("<FrameworkReference Include=\"Microsoft.AspNetCore.App\" />");
        library.ShouldContain("<ProjectReference Include=\"../../src/BuildingBlocks/BuildingBlocks.csproj\" />");
        library.ShouldNotContain("<Compile");
        foreach (var files in new[] { aspire, containers })
        {
            files["Solution.slnx"].ShouldContain($"<Project Path=\"{Library}\" />");
            files["tests/Fakes.Tests/Fakes.Tests.csproj"].ShouldContain("<ProjectReference Include=\"../Fakes/Fakes.csproj\" />");
        }
    }

    [Fact]
    public void The_fakes_library_exists_exactly_when_a_fake_is_written()
    {
        List<string> wrong = [];
        foreach (var (name, files) in Domain.Value)
        {
            var fakes = files.Keys.Where(path => path.StartsWith(Fakes, StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.Ordinal)).ToList();
            var hasLibrary = files.ContainsKey(Library);
            if (hasLibrary != fakes.Count > 0)
            {
                wrong.Add($"{name}: {(hasLibrary ? "a library without a fake" : $"no library for {string.Join(", ", fakes)}")}");
            }
        }

        wrong.ShouldBeEmpty();
    }

    [Fact]
    public void No_project_compiles_a_fake_and_every_project_using_one_references_the_library()
    {
        var everyFakeWriter = Files("saas-ai-react", "backend.email=smtp");
        List<string> wrong = [];
        foreach (var (name, files) in Domain.Value.Append(("saas-ai-react with backend.email=smtp", everyFakeWriter)))
        {
            wrong.AddRange(FakesMisused(files).Select(problem => $"{name}: {problem}"));
        }

        wrong.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(RunnerItems))]
    public void Test_framework_runner_packages_stay_out_of_a_project_that_is_no_test_project(string framework, string item)
    {
        var properties = Files("saas-standard-react", $"backend.test.framework={framework}")["tests/Directory.Build.props"];

        properties.ShouldContain(item);
    }

    /// <summary>A project file compiling a file of <c>tests/Fakes</c>, and one beside code using a fake that does not reference the library.</summary>
    private static IEnumerable<string> FakesMisused(Dictionary<string, string> files)
    {
        var projects = files.Keys.Where(path => path.EndsWith(".csproj", StringComparison.Ordinal) && path != Library).ToList();
        foreach (var project in projects)
        {
            foreach (var include in CompileInclude().Matches(files[project]).Select(match => Resolve(project, match.Groups[1].Value)))
            {
                if (include.StartsWith(Fakes, StringComparison.Ordinal))
                {
                    yield return $"{project} compiles {include}";
                }
            }
        }

        var users = files
            .Where(file => file.Key.EndsWith(".cs", StringComparison.Ordinal) && file.Value.Contains("Shop.Tests.Fakes", StringComparison.Ordinal))
            .Select(file => Owner(projects, file.Key))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        foreach (var user in users)
        {
            if (!ProjectReference().Matches(files[user]).Any(match => Resolve(user, match.Groups[1].Value) == Library))
            {
                yield return $"{user} uses a fake and does not reference {Library}";
            }
        }
    }

    /// <summary>The project a source file belongs to: the nearest project file above it; none for a file of the library's own.</summary>
    private static string? Owner(IEnumerable<string> projects, string file) =>
        projects
            .Where(project => file.StartsWith(FolderOf(project) + "/", StringComparison.Ordinal))
            .OrderByDescending(project => FolderOf(project).Length)
            .FirstOrDefault();

    private static string FolderOf(string project) => project[..project.LastIndexOf('/')];

    /// <summary>A path a project file names, relative to the project's root.</summary>
    private static string Resolve(string project, string include)
    {
        List<string> segments = [.. FolderOf(project).Split('/')];
        foreach (var segment in include.Replace('\\', '/').Split('/'))
        {
            if (segment == "..")
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else if (segment != ".")
            {
                segments.Add(segment);
            }
        }

        return string.Join('/', segments);
    }

    private static List<(string Name, Dictionary<string, string> Files)> Generate()
    {
        List<(string Name, Dictionary<string, string> Files)> domain = [.. Repository.Catalog.Profiles.Keys.Select(profile => (profile, Files(profile)))];
        using var matrix = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "build", "matrix.json")));
        foreach (var combination in matrix.RootElement.GetProperty("combinations").EnumerateArray())
        {
            var choices = ChoiceSetFile.Read(combination.GetProperty("choices").GetRawText(), "matrix.json");
            choices.Errors.ShouldBeEmpty();
            domain.Add((combination.GetProperty("name").GetString()!, WithModule(null, choices.Overrides)));
        }

        return domain;
    }

    private static Dictionary<string, string> Files(string profile, params string[] overrides) => WithModule(profile, overrides);

    /// <summary>The project with the module billing added to it.</summary>
    private static Dictionary<string, string> WithModule(string? profile, IReadOnlyList<string> overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);
        var record = FabricFile.Read(new StringReader(files[FabricFile.FileName]), FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, Module, []);
        addition.Errors.ShouldBeEmpty();
        if (addition.Project is { } whole)
        {
            return whole.ToDictionary(file => file.Path, file => file.Content);
        }

        foreach (var file in addition.Created)
        {
            files[file.Path] = file.Content;
        }

        return files;
    }

    [GeneratedRegex("<Compile\\s+Include=\"([^\"]+)\"")]
    private static partial Regex CompileInclude();

    [GeneratedRegex("<ProjectReference\\s+Include=\"([^\"]+)\"")]
    private static partial Regex ProjectReference();
}
