namespace Fabric.Packs.Tests;

/// <summary>
/// Every profile, and the combinations whose packs bring their own packages, restores as CI restores it: NuGet audit
/// on, warnings as errors (#975). The restore alone can pass while nuget.org's audit data lags its package metadata, so
/// <c>dotnet list package --vulnerable</c> asks the metadata too: no project may resolve a package with an advisory.
/// </summary>
public sealed class NuGetAuditTests
{
    public static TheoryData<string, string> Projects
    {
        get
        {
            var projects = new TheoryData<string, string>();
            foreach (var profile in Repository.Catalog.Profiles.Keys)
            {
                projects.Add(profile, string.Empty);
            }

            projects.Add("lean-crud", "backend.database=sqlserver");
            projects.Add("lean-crud", "backend.database=sqlserver backend.auth=none");
            projects.Add("lean-crud", "backend.auth=entra-id");
            projects.Add("saas-standard-react", "backend.auth=generic-oidc backend.authorization=roles,claims frontend.realtime=signalr");
            projects.Add("saas-standard-react", "backend.topology=services backend.tenancy=none backend.mcp=server");
            projects.Add(
                "saas-standard-react",
                "backend.topology=services backend.tenancy=none backend.llm=anthropic backend.llm.agents=agent-framework frontend.agent-ui=ag-ui");
            projects.Add("industrial-event-driven-mfe", "frontend.state=redux-toolkit frontend.api-client=rtk-query-codegen");
            projects.Add("saas-standard-react", "backend.bus.transport=azure-service-bus");
            projects.Add("saas-standard-react", "backend.topology=services backend.tenancy=none backend.bus.transport=azure-service-bus");
            projects.Add("saas-standard-react", "backend.bus.transport=azure-service-bus backend.auth=none backend.tenancy=none");
            projects.Add("saas-standard-react", "backend.bus.transport=azure-service-bus backend.auth=none backend.tenancy=none backend.database=sqlserver");
            return projects;
        }
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void The_project_restores_with_NuGet_audit_and_resolves_no_vulnerable_package(string profile, string overrides)
    {
        using var project = new GeneratedProject(profile, overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var none = new Dictionary<string, string>();

        var (restoreExitCode, restoreOutput) = project.DotNetCommand(none, "restore", "build.proj", "-p:Configuration=Release");
        restoreExitCode.ShouldBe(0, restoreOutput);

        var (listExitCode, listOutput) = project.DotNetCommand(none, "list", "Solution.slnx", "package", "--vulnerable", "--include-transitive");
        listExitCode.ShouldBe(0, listOutput);
        listOutput.ShouldNotContain("has the following vulnerable packages", Case.Sensitive, listOutput);
    }
}
