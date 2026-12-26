using System.Text.RegularExpressions;
using Fabric.Core.Rendering;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Upgrade;

/// <summary>
/// The callers an upgrade does not add (ADR-0030 D4): fabric writes <c>&lt;Module&gt;Caller</c> into every module's Api
/// project, and a project may have a type of that name in the module already. At the same path the two would conflict,
/// and anywhere else fabric's could take the name's place in the project's endpoints or make it ambiguous. The upgrade
/// leaves fabric's out there, with its test, and the summary names it (ADR-0016 D1).
/// </summary>
internal static partial class ModuleCallers
{
    /// <summary>
    /// The callers in <paramref name="theirs"/> whose module declares a type of that name of the project's own, ordered.
    /// One the recorded generator wrote already, in <paramref name="baseTree"/>, is merged as any other file.
    /// </summary>
    public static IReadOnlyList<string> Skipped(
        IReadOnlyList<RenderedFile> theirs,
        GitRepository repository,
        string projectDirectory,
        string baseTree)
    {
        List<string> skipped = [];
        foreach (var file in theirs)
        {
            if (!IsCaller(file.Path) || repository.Has(baseTree, file.Path))
            {
                continue;
            }

            var module = Caller().Match(file.Path).Groups["module"].Value;
            if (Declares(repository, projectDirectory, module))
            {
                skipped.Add(file.Path);
            }
        }

        return [.. skipped.Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether the path is where fabric writes a module's caller.</summary>
    public static bool IsCaller(string path) => Caller().IsMatch(path);

    /// <summary>The test fabric writes for the caller at <paramref name="path"/>, which goes with it.</summary>
    public static string TestOf(string path)
    {
        var module = Caller().Match(path).Groups["module"].Value;
        return $"tests/Modules/{module}.Tests/{module}CallerBindingTests.cs";
    }

    /// <summary>Whether a source of the module, in any of its projects or its tests, declares <c>&lt;Module&gt;Caller</c>.</summary>
    private static bool Declares(GitRepository repository, string projectDirectory, string module)
    {
        var name = $"{module}Caller";
        return repository.IndexedFiles($"src/Modules/{module}", $"tests/Modules/{module}.Tests")
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal))
            .Select(path => new FileInfo(Path.Combine(projectDirectory, path)))
            .Where(file => file.Exists)
            .Select(file => File.ReadAllText(file.FullName))
            .Any(source => source.Contains(name, StringComparison.Ordinal) && Declared(source).Contains(name, StringComparer.Ordinal));
    }

    private static IEnumerable<string> Declared(string source) =>
        CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot()
            .DescendantNodes()
            .Select(node => node switch
            {
                BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
                DelegateDeclarationSyntax type => type.Identifier.ValueText,
                _ => null,
            })
            .OfType<string>();

    [GeneratedRegex(@"^src/Modules/(?<module>[^/]+)/\k<module>\.Api/\k<module>Caller\.cs$")]
    private static partial Regex Caller();
}
