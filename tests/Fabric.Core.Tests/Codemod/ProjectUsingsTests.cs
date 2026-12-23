using Fabric.Core.Codemod;

namespace Fabric.Core.Tests.Codemod;

/// <summary>
/// Which global usings surely apply to a file, read from the MSBuild files without evaluating them: what is not certain
/// (a condition, a property, a Remove) only may apply (#921).
/// </summary>
public sealed class ProjectUsingsTests
{
    private const string Root = """
        <Project>
          <PropertyGroup><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
          <ItemGroup Condition="'$(MSBuildProjectName)' != 'Kernel' And '$(MSBuildProjectName)' != 'AppHost'">
            <Using Include="Shop.Kernel" />
            <Using Include="Shop.Kernel.ResultTransition" Static="true" />
          </ItemGroup>
        </Project>
        """;

    private const string ImportsParent = """<Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />""";

    private static readonly string[] Sources = ["src/A/One.cs", "src/A/Deep/One.cs", "src/A/Shared/Two.cs", "src/B/Two.cs", "src/AppHost/Two.cs"];

    [Fact]
    public void A_using_of_the_folders_above_applies_to_the_projects_its_condition_names()
    {
        var usings = Read([("Directory.Build.props", Root), ("src/A/A.csproj", "<Project />"), ("src/AppHost/AppHost.csproj", "<Project />")]);

        Certain(usings, "src/A/Deep/One.cs").ShouldBe(["Shop.Kernel", "static Shop.Kernel.ResultTransition"]);
        Certain(usings, "src/AppHost/Two.cs").ShouldBeEmpty();
    }

    [Fact]
    public void A_using_of_one_project_applies_to_no_other()
    {
        var usings = Read([
            ("Directory.Build.props", Root),
            ("src/A/A.csproj", """<Project><ItemGroup><Using Include="Shop.Log;Shop.More" /><Using Include="Shop.Logs" Alias="L" /></ItemGroup></Project>"""),
            ("src/B/B.csproj", "<Project />")]);

        Certain(usings, "src/A/One.cs").ShouldBe(["L = Shop.Logs", "Shop.Kernel", "Shop.Log", "Shop.More", "static Shop.Kernel.ResultTransition"]);
        Certain(usings, "src/B/Two.cs").ShouldBe(["Shop.Kernel", "static Shop.Kernel.ResultTransition"]);
        usings.All.ShouldContain("Shop.Log");
    }

    [Theory]
    [InlineData("<Project />", new string[0])]
    [InlineData("<Project>" + ImportsParent + "</Project>", new[] { "Shop.Kernel", "static Shop.Kernel.ResultTransition" })]
    [InlineData("""<Project><Import Project="../Directory.Build.props" /></Project>""", new[] { "Shop.Kernel", "static Shop.Kernel.ResultTransition" })]
    [InlineData("""<Project><Import Project="$(MSBuildThisFileDirectory)..\Directory.Build.props" /></Project>""", new[] { "Shop.Kernel", "static Shop.Kernel.ResultTransition" })]
    [InlineData("""<Project><Import Project="$([MSBuild]::GetDirectoryNameOfFileAbove($(MSBuildThisFileDirectory).., Directory.Build.props))/Directory.Build.props" /></Project>""", new[] { "Shop.Kernel", "static Shop.Kernel.ResultTransition" })]
    [InlineData("""<Project><Import Project="../CustomDirectory.Build.props" /></Project>""", new string[0])]
    [InlineData("""<Project><Import Project="CustomDirectory.Build.props" /></Project>""", new string[0])]
    [InlineData("""<Project><Import Project="../Our.Directory.Build.props" /></Project>""", new string[0])]
    [InlineData("""<Project><Import Project="../Directory.Build.props.user" /></Project>""", new string[0])]
    [InlineData("""<Project><Import Project="../build/Directory.Build.props" /></Project>""", new string[0])]
    [InlineData("""<Project><Import Project="$([MSBuild]::GetPathOfFileAbove('CustomDirectory.Build.props', '$(MSBuildThisFileDirectory)../'))" /></Project>""", new string[0])]
    public void Only_the_nearest_folder_counts_unless_it_imports_the_one_above(string nearest, string[] expected)
    {
        var usings = Read([("Directory.Build.props", Root), ("src/Directory.Build.props", nearest), ("src/A/A.csproj", "<Project />")]);

        Certain(usings, "src/A/One.cs").ShouldBe(expected);
    }

    [Theory]
    [InlineData("""<ItemGroup Condition="'$(Configuration)' == 'Debug'"><Using Include="Shop.Log" /></ItemGroup>""")]
    [InlineData("""<ItemGroup><Using Include="Shop.Log" Condition="'$(X)' == ''" /></ItemGroup>""")]
    [InlineData("""<ItemGroup><Using Include="Shop.Log" /><Using Remove="Shop.Log" /></ItemGroup>""")]
    [InlineData("""<Choose><When Condition="'$(X)' == ''"><ItemGroup><Using Include="Shop.Log" /></ItemGroup></When></Choose>""")]
    [InlineData("""<Target Name="T"><ItemGroup><Using Include="Shop.Log" /></ItemGroup></Target>""")]
    public void What_the_file_alone_does_not_decide_only_may_apply(string items)
    {
        var usings = Read([("src/A/A.csproj", $"<Project>{items}</Project>")]);

        Certain(usings, "src/A/One.cs").ShouldNotContain("Shop.Log");
        usings.All.ShouldContain("Shop.Log");
    }

    [Fact]
    public void A_file_that_several_projects_compile_has_what_all_of_them_have()
    {
        var usings = Read([
            ("src/A/A.csproj", """<Project><ItemGroup><Using Include="Shop.Log" /><Using Include="Shop.Both" /></ItemGroup></Project>"""),
            ("src/B/B.csproj", """<Project><ItemGroup><Using Include="Shop.Both" /><Compile Include="../A/Shared/**/*.cs" /></ItemGroup></Project>""")]);

        Certain(usings, "src/A/One.cs").ShouldBe(["Shop.Both", "Shop.Log"]);
        Certain(usings, "src/A/Shared/Two.cs").ShouldBe(["Shop.Both"]);
    }

    [Fact]
    public void A_global_using_in_code_applies_to_its_own_project()
    {
        SourceFile[] files = [
            new("src/A/Usings.cs", "global using static Shop.Log;", Editable: true), new("src/A/One.cs", "", Editable: true), new("src/B/Two.cs", "", Editable: true),
            new("src/B/Usings.cs", "#if DEBUG\nglobal using Shop.Debugging;\n#endif", Editable: true)];

        var usings = ProjectUsings.Read([("src/A/A.csproj", "<Project />"), ("src/B/B.csproj", "<Project />")], files);

        Certain(usings, "src/A/One.cs").ShouldBe(["static Shop.Log"]);
        Certain(usings, "src/B/Two.cs").ShouldBeEmpty();
        usings.All.ShouldContain("Shop.Debugging");
    }

    private static ProjectUsings Read((string Path, string Text)[] buildFiles) =>
        ProjectUsings.Read(buildFiles, [.. Sources.Select(path => new SourceFile(path, "", Editable: true))]);

    /// <summary>The certain usings that a build file or the code names, without the SDK's own.</summary>
    private static IEnumerable<string> Certain(ProjectUsings usings, string path) =>
        usings.Files.Single(file => file.Path == path).CertainUsings!.Where(name => !name.StartsWith("System", StringComparison.Ordinal));
}
