using Fabric.Core.Upgrade;

namespace Fabric.Core.Tests.Upgrade;

/// <summary>
/// Which packages a merge lists twice in a project file (#1171): those of which one entry is the project's and another the
/// generator's, and never what one side lists more than once by itself.
/// </summary>
public class DuplicatePackagesTests
{
    private const string Path = "Directory.Packages.props";

    private const string Ours = """<PackageVersion Include="MailKit" Version="4.0.0" />""";

    private const string Theirs = """<PackageVersion Include="MailKit" Version="5.2.1" />""";

    private const string Other = """<PackageVersion Include="Npgsql" Version="10.0.0" />""";

    [Theory]
    [InlineData("Directory.Packages.props", true)]
    [InlineData("src/Host/Host.csproj", true)]
    [InlineData("tests/Directory.Build.targets", true)]
    [InlineData("src/Host/Program.cs", false)]
    [InlineData("web/app/package.json", false)]
    public void Project_files_are_those_msbuild_reads(string path, bool expected) =>
        DuplicatePackages.IsProjectFile(path).ShouldBe(expected);

    [Fact]
    public void An_entry_of_each_side_is_a_duplicate_with_both_versions_and_lines()
    {
        var duplicate = Found(Items(Ours, Other), Items(Other, Theirs), Items(Ours, Other, Theirs)).ShouldHaveSingleItem();

        duplicate.Path.ShouldBe(Path);
        duplicate.Entries.Select(entry => (entry.Item, entry.Package, entry.Metadata, entry.Line))
            .ShouldBe([("PackageVersion", "MailKit", "Version=4.0.0", 3), ("PackageVersion", "MailKit", "Version=5.2.1", 5)]);
    }

    [Fact]
    public void Names_are_compared_as_nuget_does_and_a_list_of_packages_is_read_as_its_packages()
    {
        const string list = """<PackageReference Include="Npgsql; mailkit" />""";
        const string single = """<PackageReference Include="MailKit"><PrivateAssets>all</PrivateAssets></PackageReference>""";

        var duplicate = Found(Items(list), Items(single), Items(list, single)).ShouldHaveSingleItem();

        duplicate.Entries.Select(entry => (entry.Package, entry.Metadata)).ShouldBe([("mailkit", ""), ("MailKit", "PrivateAssets=all")]);
        duplicate.Entries.Select(entry => string.Join(", ", entry.ListedWith)).ShouldBe(["Npgsql", ""]);
    }

    [Fact]
    public void A_version_and_a_reference_of_one_package_are_no_duplicate()
    {
        const string reference = """<PackageReference Include="MailKit" />""";

        Found(Items(reference), Items(Theirs), Items(reference, Theirs)).ShouldBeEmpty();
    }

    [Fact]
    public void What_one_side_lists_twice_itself_is_left_alone()
    {
        Found(Items(Ours, Ours), Items(Other), Items(Ours, Ours, Other)).ShouldBeEmpty();
        Found(Items(Other), Items(Theirs, Theirs), Items(Other, Theirs, Theirs)).ShouldBeEmpty();

        var conditional = When("'$(Legacy)' == 'true'", Ours);
        Found(Items(Theirs, conditional), Items(Theirs, Other), Items(Theirs, conditional, Other)).ShouldBeEmpty();
    }

    [Fact]
    public void Entries_under_different_conditions_are_left_alone()
    {
        var net10 = """<PackageVersion Include="MailKit" Version="4.0.0" Condition="'$(TargetFramework)' == 'net10.0'" />""";
        var net11 = """<PackageVersion Include="MailKit" Version="5.2.1" Condition="'$(TargetFramework)' == 'net11.0'" />""";

        Found(Items(net10), Items(net11), Items(net10, net11)).ShouldBeEmpty();
    }

    [Fact]
    public void The_branches_of_a_choose_are_different_conditions()
    {
        var choose = $"""<Choose><When Condition="'$(Old)' == 'true'"><ItemGroup>{Ours}</ItemGroup></When><Otherwise><ItemGroup>{Theirs}</ItemGroup></Otherwise></Choose>""";

        Found(Project(""), Project(""), Project(choose)).ShouldBeEmpty();
    }

    [Fact]
    public void An_entry_without_a_condition_overlaps_one_under_a_condition_and_so_does_one_under_the_same()
    {
        var conditional = When("'$(Legacy)' == 'true'", Ours);

        var overlapping = Found(Items(conditional), Items(Theirs), Items(conditional, Theirs)).ShouldHaveSingleItem();
        overlapping.Entries.Select(entry => string.Join(" and ", entry.Conditions)).ShouldBe(["'$(Legacy)' == 'true'", ""]);

        var same = When("'$(Legacy)' == 'true'", Theirs);
        Found(Items(conditional), Items(same), Items(conditional, same)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_third_entry_beside_two_the_project_lists_on_purpose_is_a_duplicate()
    {
        var first = When("'$(TargetFramework)' == 'net10.0'", Ours);
        var second = When("'$(TargetFramework)' == 'net11.0'", Ours);

        Found(Items(first, second), Items(Theirs), Items(first, second, Theirs)).ShouldHaveSingleItem().Entries.Count.ShouldBe(3);
    }

    [Fact]
    public void Two_sides_of_one_conflict_are_the_conflict_and_no_duplicate()
    {
        Found(Items(Ours), Items(Theirs), Items(Conflict(Ours, Theirs))).ShouldBeEmpty();
    }

    [Fact]
    public void An_entry_in_a_conflict_duplicates_one_outside_it_or_in_another()
    {
        const string changed = """<PackageVersion Include="Npgsql" Version="11.0.0" />""";

        var outside = Found(Items(Other, Ours), Items(changed, Theirs), Items(Conflict(Other, changed + "\n" + Theirs), Ours)).ShouldHaveSingleItem();
        outside.Entries.Select(entry => (entry.Metadata, entry.Line, entry.Conflict)).ShouldBe([("Version=5.2.1", 8, 1), ("Version=4.0.0", 10, 0)]);

        var crossed = Found(Items(Other, Ours), Items(Theirs, changed), Items(Conflict(Other, Theirs), Conflict(Ours, changed)));
        crossed.Select(duplicate => duplicate.Entries[0].Package).ShouldBe(["Npgsql", "MailKit"]);
        crossed.ShouldAllBe(duplicate => duplicate.Entries[0].Conflict == 1 && duplicate.Entries[1].Conflict == 2);
    }

    [Fact]
    public void A_conflict_over_one_of_two_entries_both_sides_list_makes_no_third()
    {
        const string bumped = """<PackageVersion Include="MailKit" Version="4.1.0" />""";

        Found(Items(bumped, Other, Ours), Items(Theirs, Other, Ours), Items(Conflict(bumped, Theirs), Other, Ours)).ShouldBeEmpty();
    }

    [Fact]
    public void A_conflict_over_the_condition_around_an_entry_counts_with_either_condition()
    {
        static string Group(string framework) => $"<ItemGroup Condition=\"'$(TargetFramework)' == '{framework}'\">";

        var own = When("'$(TargetFramework)' == 'net11.0'", Ours);
        string Merged(string group) => Project($"{group}\n{Theirs}\n</ItemGroup>\n<ItemGroup>\n{own}\n</ItemGroup>");

        var duplicate = Found(Merged(Group("net10.0")), Items(Theirs), Merged(Conflict(Group("net10.0"), Group("net11.0")))).ShouldHaveSingleItem();

        duplicate.Entries.Select(entry => (entry.Metadata, entry.Line, entry.Conflict, entry.FromTheirs))
            .ShouldBe([("Version=5.2.1", 8, 1, true), ("Version=4.0.0", 11, 0, false)]);
    }

    [Fact]
    public void A_conflict_inside_an_entry_makes_no_second_one()
    {
        static string Nested(string version) => $"<PackageVersion Include=\"MailKit\">\n{version}\n</PackageVersion>";
        const string own = "<Version>4.1.0</Version>";
        const string bumped = "<Version>5.2.1</Version>";

        Found(Items(Nested(own)), Items(Nested(bumped)), Items(Nested(Conflict(own, bumped)))).ShouldBeEmpty();
    }

    [Fact]
    public void Entries_whose_versions_have_conditions_of_their_own_are_not_the_same()
    {
        static string Versioned(string framework) =>
            $"""<PackageReference Include="MailKit"><Version Condition="'$(TargetFramework)' == '{framework}'">4.0.0</Version></PackageReference>""";

        var duplicate = Found(Items(Versioned("net10.0")), Items(Versioned("net11.0")), Items(Versioned("net10.0"), Versioned("net11.0"))).ShouldHaveSingleItem();

        duplicate.Entries.Select(entry => entry.Metadata).ShouldBe(
            ["Version=4.0.0 [Condition='$(TargetFramework)' == 'net10.0']", "Version=4.0.0 [Condition='$(TargetFramework)' == 'net11.0']"]);
    }

    [Fact]
    public void Windows_line_endings_and_a_byte_order_mark_change_nothing()
    {
        static string Windows(string text) => "\uFEFF" + text.Replace("\n", "\r\n", StringComparison.Ordinal);

        Found(Windows(Items(Ours, Other)), Windows(Items(Other, Theirs)), Windows(Items(Ours, Other, Theirs)))
            .ShouldHaveSingleItem().Entries.Select(entry => entry.Line).ShouldBe([3, 5]);
    }

    [Fact]
    public void A_file_that_is_no_xml_after_the_merge_is_not_called_free_of_duplicates()
    {
        DuplicatePackages.Find(Path, Items(Ours), Items(Theirs), "<Project><ItemGroup></Project>").ShouldBeNull();
    }

    private static IReadOnlyList<DuplicatePackage> Found(string project, string theirs, string merged) =>
        DuplicatePackages.Find(Path, project, theirs, merged).ShouldNotBeNull();

    private static string Project(string content) => $"<Project>\n{content}\n</Project>\n";

    private static string Items(params string[] lines) => Project($"<ItemGroup>\n{string.Join('\n', lines)}\n</ItemGroup>");

    private static string When(string condition, string entry) => entry.Replace("<PackageVersion ", $"<PackageVersion Condition=\"{condition}\" ", StringComparison.Ordinal);

    private static string Conflict(string project, string theirs) =>
        $"<<<<<<< project\n{project}\n||||||| backend.email=none\n=======\n{theirs}\n>>>>>>> backend.email=smtp";
}
