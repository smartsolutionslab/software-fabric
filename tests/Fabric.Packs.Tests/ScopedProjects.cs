namespace Fabric.Packs.Tests;

/// <summary>Projects with the modules billing and shipping, generated once for each profile a test class asks for.</summary>
public sealed class ScopedProjects : IDisposable
{
    private readonly Dictionary<string, GeneratedProject> projects = [];

    /// <summary>A repository of the profile's project, for one test.</summary>
    internal ScopedProject Of(string profile)
    {
        if (!projects.TryGetValue(profile, out var project))
        {
            project = new GeneratedProject(profile);
            project.AddModule("billing");
            project.AddModule("shipping");
            projects.Add(profile, project);
        }

        return new ScopedProject(project.ProjectDirectory);
    }

    public void Dispose()
    {
        foreach (var project in projects.Values)
        {
            project.Dispose();
        }
    }
}
