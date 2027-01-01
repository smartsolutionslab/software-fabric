namespace Fabric.Packs.Tests;

/// <summary>
/// The rule GuardBanReachesEveryProject asks MSBuild about every project of a generated project. A process each, 24 with
/// one module, took more than half of every run of the architecture tests (#1146).
/// </summary>
public class GuardBanEvaluationTests
{
    private const string ArchitectureTests = "tests/Architecture.Tests";

    [Fact]
    public void Every_project_that_reads_the_guard_ban_list_is_evaluated_by_one_msbuild_process()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Build(ArchitectureTests);

        var (exitCode, output, commands) = Evaluate(project);

        exitCode.ShouldBe(0, output);
        commands.Length.ShouldBe(1, string.Join('\n', commands));
    }

    /// <summary>The shared process only ever confirms: what it does not is judged by an evaluation of its own.</summary>
    [Fact]
    public void A_project_the_shared_process_does_not_confirm_is_evaluated_by_itself_and_named()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Build(ArchitectureTests);
        project.Write("tools/Unread/Unread.csproj", "<Project />");

        var (unreadExitCode, unreadOutput, commands) = Evaluate(project);

        unreadExitCode.ShouldNotBe(0, unreadOutput);
        unreadOutput.ShouldContain("tools/Unread/Unread.csproj does not read build/guards/BannedSymbols.txt");
        unreadOutput.ShouldNotContain("Billing.Domain.csproj");
        commands.Length.ShouldBe(2, string.Join('\n', commands));
        commands[1].ShouldContain("tools/Unread/Unread.csproj");

        // MSBuild cannot load this one, which fails the shared process: every project is evaluated by itself.
        project.Write("tools/Broken/Broken.csproj", "<Project><Import Project=\"missing.props\" /></Project>");

        var (brokenExitCode, brokenOutput, _) = Evaluate(project);

        brokenExitCode.ShouldNotBe(0, brokenOutput);
        brokenOutput.ShouldContain("tools/Broken/Broken.csproj could not be evaluated (dotnet msbuild exited with 1)");
        brokenOutput.ShouldContain("tools/Unread/Unread.csproj does not read build/guards/BannedSymbols.txt");
        brokenOutput.ShouldNotContain("Billing.Domain.csproj");
    }

    /// <summary>
    /// A project may use MSBuild's own extension points. The shared process must leave them in place, or it confirms a
    /// project that drops the list there.
    /// </summary>
    [Fact]
    public void A_project_that_drops_the_guard_ban_list_in_its_custom_targets_is_named()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Build(ArchitectureTests);
        project.Write("tools/Hooked/Hooked.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <CustomAfterMicrosoftCommonTargets>$(MSBuildThisFileDirectory)dropped.targets</CustomAfterMicrosoftCommonTargets>
              </PropertyGroup>
            </Project>
            """);
        project.Write("tools/Hooked/dropped.targets", """
            <Project>
              <ItemGroup>
                <AdditionalFiles Remove="@(AdditionalFiles)" />
              </ItemGroup>
            </Project>
            """);

        var (exitCode, output, commands) = Evaluate(project);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("tools/Hooked/Hooked.csproj does not read build/guards/BannedSymbols.txt");
        commands.Length.ShouldBe(2, string.Join('\n', commands));
    }

    /// <summary>
    /// MSBuild takes a relative path in another project's answer from the directory it runs in, so the projects answer with
    /// full paths: a list of the same name in a project's own directory is not the guards' list, wherever it is asked.
    /// </summary>
    [Fact]
    public void The_shared_process_reports_a_relative_path_from_the_projects_own_directory()
    {
        using var project = new GeneratedProject("lean-crud");
        project.Write("tools/Own/Own.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <AdditionalFiles Remove="@(AdditionalFiles)" />
                <AdditionalFiles Include="BannedSymbols.txt" />
              </ItemGroup>
            </Project>
            """);
        var guards = Path.Combine(project.ProjectDirectory, "build", "guards");
        var own = Path.Combine(project.ProjectDirectory, "tools", "Own");
        Dictionary<string, string> environment = new() { ["ProjectsToRead"] = Path.Combine(own, "Own.csproj") };

        var (exitCode, output) = DotNet.Run(guards, environment, "msbuild", "AdditionalFiles.proj", "-getTargetResult:AdditionalFilesOfEveryProject", "-nologo");

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"\"FullPath\": \"{Path.Combine(own, "BannedSymbols.txt")}\"");
        output.ShouldNotContain($"\"FullPath\": \"{Path.Combine(guards, "BannedSymbols.txt")}\"");
    }

    /// <summary>Runs the architecture tests with a dotnet before the real one that writes down what it is asked.</summary>
    private static (int ExitCode, string Output, string[] Commands) Evaluate(GeneratedProject project)
    {
        var log = Path.Combine(project.ProjectDirectory, "dotnet-commands.txt");
        project.Write("dotnet-logged", "#!/usr/bin/env bash\necho \"$*\" >> \"$COMMANDS\"\nexec dotnet \"$@\"\n");
        var logged = Path.Combine(project.ProjectDirectory, "dotnet-logged");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(logged, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Dictionary<string, string> environment = new() { ["DOTNET_HOST_PATH"] = logged, ["COMMANDS"] = log };
        var assembly = Path.Combine(ArchitectureTests, "bin", "Release", GeneratedProject.TargetFramework, "Architecture.Tests.dll");

        var (exitCode, output) = project.DotNetCommand(environment, assembly, "-noColor");

        // The rule's probe has a project of its own, outside this one.
        return (exitCode, output, [.. File.ReadAllLines(log).Where(command => command.StartsWith($"msbuild {project.ProjectDirectory}", StringComparison.Ordinal))]);
    }
}
