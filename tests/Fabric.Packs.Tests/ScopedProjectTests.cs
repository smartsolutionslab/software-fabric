namespace Fabric.Packs.Tests;

public sealed class ScopedProjectTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("fabric-scoped-project-");

    public void Dispose()
    {
        foreach (var file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        directory.Delete(recursive: true);
    }

    [Fact]
    public void Disposing_a_project_deletes_it_and_leaves_what_its_symbolic_links_point_to_as_it_was()
    {
        var origin = directory.CreateSubdirectory("origin");
        File.WriteAllText(Path.Combine(origin.FullName, "README.md"), "a project\n");
        var outside = directory.CreateSubdirectory("outside");
        var kept = Path.Combine(outside.FullName, "kept.txt");
        File.WriteAllText(kept, "not the project's\n");
        File.SetAttributes(kept, FileAttributes.ReadOnly);

        var project = new ScopedProject(origin.FullName);
        File.CreateSymbolicLink(Path.Combine(project.Root, "round"), ".");
        File.CreateSymbolicLink(Path.Combine(project.Root, "outside"), outside.FullName);
        project.Dispose();

        Directory.Exists(project.Root).ShouldBeFalse();
        File.GetAttributes(kept).HasFlag(FileAttributes.ReadOnly).ShouldBeTrue("the cleanup followed a link out of the project");
    }
}
