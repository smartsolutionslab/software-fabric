using Fabric.Core.Upgrade;

namespace Fabric.Core.Tests.Upgrade;

/// <summary>
/// What the upgrade summary names in a project's own AppHost and test code (#900): the API for .NET projects Aspire 17
/// drops (#895), found outside comments, as labels in a fixed order.
/// </summary>
public sealed class LegacyAspireCodeTests
{
    [Theory]
    [InlineData("""builder.AddProject<Projects.Shop_Host>("host");""", new[] { "AddProject", "Projects.<type>" })]
    [InlineData("""builder.AddProject("host", "../Host/Host.csproj");""", new[] { "AddProject" })]
    [InlineData("""builder.AddProject ("host", "../Host/Host.csproj");""", new[] { "AddProject" })]
    [InlineData("""builder.AddCSharpApp("worker", "../Worker");""", new[] { "AddCSharpApp" })]
    [InlineData("""builder.AddCSharpApp<Worker>("worker");""", new[] { "AddCSharpApp" })]
    [InlineData("""builder.AddBuiltProject("host", "Host");""", new[] { "AddBuiltProject" })]
    [InlineData("public static IResourceBuilder<ProjectResource> WithOurs(this IResourceBuilder<ProjectResource> project) => project;", new[] { "ProjectResource" })]
    [InlineData("var projects = model.Resources.OfType<ProjectResource>();", new[] { "ProjectResource" })]
    [InlineData("var projects = model.Resources.OfType<Aspire.Hosting.ApplicationModel.ProjectResource>();", new[] { "ProjectResource" })]
    [InlineData("var metadata = new Projects.Shop_Host();", new[] { "Projects.<type>" })]
    [InlineData("var metadata = new global::Projects.Shop_Host();", new[] { "Projects.<type>" })]
    [InlineData("var type = typeof(Projects._Worker);", new[] { "Projects.<type>" })]
    [InlineData("""var message = $"Type: {typeof(Projects.Shop_Host)}";""", new[] { "Projects.<type>" })]
    [InlineData("""var message = $@"Host: {builder.AddProject<Projects.Shop_Host>("host")}";""", new[] { "AddProject", "Projects.<type>" })]
    [InlineData("""var s = $"{(ready ? "//" : "b")}"; builder.AddProject("a", "../A/A.csproj");""", new[] { "AddProject" })]
    [InlineData("var s = $\"\"\"Type: {typeof(Projects.Shop_Host)}\"\"\";", new[] { "Projects.<type>" })]
    [InlineData("var s = $$\"\"\"{literal} {{typeof(Projects.Shop_Host)}}\"\"\";", new[] { "Projects.<type>" })]
    [InlineData("""var s = $"{/* } */ typeof(Projects.Shop_Host)}";""", new[] { "Projects.<type>" })]
    [InlineData("""var s = $"{(ready ? typeof(Projects.Shop_Host) : null)}";""", new[] { "Projects.<type>" })]
    public void Names_each_use_of_the_api_aspire_17_drops(string source, string[] usages) =>
        LegacyAspireCode.Usages(source).ShouldBe(usages);

    [Fact]
    public void Names_each_label_once_in_a_fixed_order_whatever_order_the_code_uses_them_in()
    {
        const string source = """
            var model = app.Services.GetRequiredService<DistributedApplicationModel>();
            var found = model.Resources.OfType<ProjectResource>();
            var typed = new Projects.Shop_Worker();
            builder.AddBuiltProject("built", "Built");
            builder.AddCSharpApp("app", "../App");
            builder.AddProject<Projects.Shop_Host>("host");
            builder.AddProject("other", "../Other/Other.csproj");
            IResourceBuilder<ProjectResource> again = null!;
            """;

        LegacyAspireCode.Usages(source).ShouldBe(["AddProject", "AddCSharpApp", "AddBuiltProject", "ProjectResource", "Projects.<type>"]);
    }

    [Theory]
    [InlineData("""var host = builder.AddDotnetProject("host", "../Host/Host.csproj");""")]
    [InlineData("public static IResourceBuilder<DotnetProjectResource> WithOurs(this IResourceBuilder<DotnetProjectResource> project) => project;")]
    [InlineData("var projects = model.GetProjectResources();")]
    [InlineData("ProjectResourceBuilderExtensions.WithReplicas(project, 2);")]
    [InlineData("using Aspire.Hosting.Dotnet;")]
    [InlineData("var builder = DistributedApplicationTestingBuilder.CreateAsync<Projects.AppHost>();")]
    [InlineData("var builder = DistributedApplicationTestingBuilder.CreateAsync<global::Projects.AppHost>();")]
    [InlineData("var type = typeof(Shop.Projects.Catalog);")]
    [InlineData("var name = OurProjects.Host;")]
    [InlineData("namespace Projects.Architecture.Tests;")]
    [InlineData("namespace Projects;")]
    [InlineData("namespace Projects.Modules.Billing { }")]
    [InlineData("namespace Projects.Integration { public class Example { } }")]
    [InlineData("""var s = $"{1 /* ProjectResource */}";""")]
    [InlineData("""var s = $"{1:ProjectResource}";""")]
    [InlineData("var s = $\"\"\"Text with AddProject( and Projects.Modules.X but {count}\"\"\";")]
    [InlineData("var s = $$\"\"\"{ProjectResource} is text, {{count}} is code\"\"\";")]
    [InlineData("""var message = $"{{literal braces}} Projects.Modules.Billing and AddProject( in text";""")]
    [InlineData("using Projects.Modules.Billing.Domain;")]
    [InlineData("global using Projects.BuildingBlocks;")]
    [InlineData("using static Projects.Architecture.Tests.Rules;")]
    [InlineData("using Billing = Projects.Modules.Billing;")]
    [InlineData("var type = typeof(Projects.Integration.Tests.AspireFixture);")]
    [InlineData("""var name = "Projects.Modules.Billing.Domain.Sample";""")]
    [InlineData("""var message = $"call AddProject( or ProjectResource, {count} times";""")]
    [InlineData("""var path = @"Projects\Host\AddProject(";""")]
    [InlineData("builder.AddProjectReference(path); builder.AddProjects(all); builder.AddCSharpAppHost();")]
    [InlineData("// builder.AddProject<Projects.Old>(\"old\");")]
    [InlineData("/// <see cref=\"ProjectResource\"/> is what AddProject(name, path) returned before Aspire 17.")]
    [InlineData("/* ProjectResource */ var host = builder.AddDotnetProject(\"host\", \"../Host/Host.csproj\");")]
    [InlineData("/*\n * builder.AddCSharpApp(\"worker\", \"../Worker\");\n * builder.AddBuiltProject(\"host\", \"Host\");\n * new Projects.Shop_Host();\n */")]
    [InlineData("")]
    public void Names_nothing_in_code_that_uses_aspire_17s_api_or_mentions_the_old_one_in_comments(string source) =>
        LegacyAspireCode.Usages(source).ShouldBeEmpty();

    [Fact]
    public void Names_the_code_after_a_comment_on_the_same_line_and_after_a_block_comment_ends()
    {
        LegacyAspireCode.Usages("/* old */ builder.AddProject(\"host\", \"../Host/Host.csproj\");").ShouldBe(["AddProject"]);
        LegacyAspireCode.Usages("/*\n old\n*/\nIResourceBuilder<ProjectResource> project = null!; // AddCSharpApp(").ShouldBe(["ProjectResource"]);
    }
}
