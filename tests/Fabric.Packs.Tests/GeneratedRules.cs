using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fabric.Packs.Tests;

/// <summary>
/// Architecture rules of a generated project that read nothing but its C# sources, compiled from the rules' own files and
/// run in this process: what a rule finds in a project, without building it.
/// </summary>
internal static class GeneratedRules
{
    private static readonly string[] SourceFolders = ["src", "tests"];

    /// <summary>What a rule needs of its project besides its own files: the sources to read, a scope, a probe and a guard.</summary>
    private const string Surroundings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using Shop.Kernel;

        namespace Shop.Kernel
        {
            public static class Ensure
            {
                public static Subject That(object? value) => new(value);

                public sealed record Subject(object? Value)
                {
                    public void IsNotNull() => _ = Value ?? throw new ArgumentException("null");
                }
            }
        }

        namespace Shop.Architecture.Tests
        {
            public sealed class ArchitectureModel
            {
                public IReadOnlyList<Microsoft.CodeAnalysis.SyntaxTree> Sources => Tests.Sources.All;
            }

            public sealed class RuleProbe
            {
                public static RuleProbe Undeclared { get; } = new();

                public static RuleProbe Pending { get; } = new();

                public static RuleProbe Planting(string path, string content) => new();
            }

            public sealed class RuleScope
            {
                public static RuleScope Undeclared { get; } = new();

                public static RuleScope Of<T>(string what, IEnumerable<T> searched) => new();
            }

            public static class Sources
            {
                public static IReadOnlyList<Microsoft.CodeAnalysis.SyntaxTree> All { get; set; } = [];
            }
        }
        """;

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    /// <summary>
    /// The project's rule, compiled from the files it consists of and those of the rules it names, as a function of the
    /// sources it reads.
    /// </summary>
    public static Func<IReadOnlyList<(string Path, string Source)>, IReadOnlyList<string>> Of(
        GeneratedProject project,
        string rule,
        params string[] named)
    {
        const string RulesNamespace = ".Architecture.Tests.Rules;";
        var directory = Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests");
        var rootNamespace = File.ReadLines(Path.Combine(directory, "Rules", $"{rule}.cs"))
            .Single(line => line.StartsWith("namespace ", StringComparison.Ordinal) && line.EndsWith(RulesNamespace, StringComparison.Ordinal))
            ["namespace ".Length..^RulesNamespace.Length];
        var trees = named.Prepend(rule)
            .Select(name => $"Rules/{name}.cs")
            .Concat(["GeneratedCode.cs", "IArchitectureRule.cs"])
            .Select(file => File.ReadAllText(Path.Combine(directory, file)))
            .Append(Surroundings.Replace("Shop.", $"{rootNamespace}.", StringComparison.Ordinal))
            .Select(source => CSharpSyntaxTree.ParseText(source, ParseOptions));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            $"{rule}-{Guid.NewGuid():N}",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        emitted.Success.ShouldBeTrue(string.Join(Environment.NewLine, emitted.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));

        var assembly = Assembly.Load(image.ToArray());
        var instance = Activator.CreateInstance(assembly.GetType($"{rootNamespace}.Architecture.Tests.Rules.{rule}", throwOnError: true)!)!;
        var all = assembly.GetType($"{rootNamespace}.Architecture.Tests.Sources", throwOnError: true)!.GetProperty("All")!;
        var model = Activator.CreateInstance(assembly.GetType($"{rootNamespace}.Architecture.Tests.ArchitectureModel", throwOnError: true)!);
        return sources =>
        {
            lock (instance)
            {
                all.SetValue(null, sources.Select(file => CSharpSyntaxTree.ParseText(file.Source, ParseOptions, file.Path)).ToList());
                return [.. (IEnumerable<string>)instance.GetType().GetMethod("Violations", [model!.GetType()])!.Invoke(instance, [model])!];
            }
        };
    }

    /// <summary>The project's own C# sources, by their path in the project.</summary>
    public static IReadOnlyList<(string Path, string Source)> SourcesOf(GeneratedProject project) =>
    [
        .. SourceFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path: Path.GetRelativePath(project.ProjectDirectory, path).Replace('\\', '/'), Source: File.ReadAllText(path)))
            .OrderBy(file => file.Path, StringComparer.Ordinal),
    ];
}
